using System.Diagnostics;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Models;
using DoubleHop.Core.Monitoring;

namespace DoubleHop.Mobile.Services;

/// <summary>
/// Итог одного замера: загрузка либо причина, по которой её нет.
/// </summary>
/// <param name="Node">Узел, к которому относится результат.</param>
/// <param name="Resources">Загрузка; <c>null</c> — замер не удался.</param>
/// <param name="Problem">Почему замер не удался; пусто при успехе.</param>
/// <remarks>
/// Неудачу публикуем наравне с успехом: иначе на экране «узел не отвечает» и «ещё не мерили»
/// выглядят одинаково — пустой строкой под адресом, и пользователь не узнает, что замер
/// не придёт вовсе.
/// </remarks>
public sealed record NodeMeasure(VpsViewModels Node, NodeResources? Resources, string Problem)
{
    /// <summary>Замер удался.</summary>
    public bool Success => Problem.Length == 0 && Resources is not null;
}

/// <summary>
/// Периодический опрос загрузки узлов для мобильного экрана.
/// </summary>
/// <remarks>
/// <para>
/// Сам замер живёт в <see cref="ResourcePoller"/> (Core) и покрыт тестами — здесь только
/// расписание и публикация результата. Так же устроен опрос в настольном приложении,
/// и расходиться в поведении они не будут.
/// </para>
/// <para>
/// <b>Цикл не запускается в вызывающем потоке.</b> <see cref="Start"/> уводит работу
/// в <see cref="Task.Run(Func{Task})"/>: замер — блокирующий SSH-вызов с таймаутами 10 и 15 с,
/// и если начать цикл прямо в <c>OnAppearing</c>, первый круг по нескольким недоступным узлам
/// заблокирует поток интерфейса на десятки секунд (Android покажет ANR).
/// </para>
/// <para>
/// Узлы опрашиваются параллельно: они независимы, а <see cref="ResourcePoller"/> хранит
/// прошлые замеры в потокобезопасном словаре. Ограничение параллелизма не даёт устроить
/// десяток одновременных SSH-подключений с телефона.
/// </para>
/// <para>
/// Токен передаётся внутрь замера: <see cref="StopAsync"/> не должен ждать до 25 с на узел,
/// когда пользователь уже ушёл с экрана.
/// </para>
/// <para>
/// <b>Опрос замирает вместе с приложением.</b> Android замораживает процесс не мгновенно:
/// между сворачиванием и Doze проходит время, и всё оно тратится на SSH-подключения, которых
/// пользователь не видит. Поэтому вызывающий может приостановить цикл
/// (<see cref="PauseAsync"/>) на время фона — это не остановка: расписание и подписки
/// сохраняются, возобновление не пересоздаёт цикл и не сбрасывает таймер интервала.
/// </para>
/// </remarks>
public sealed class NodeMonitor : IAsyncDisposable
{
    /// <summary>Интервал по умолчанию — как в настройках настольного приложения.</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(20);

    /// <summary>Сколько узлов опрашиваем одновременно: SSH дороже TCP, чем меньше — тем мягче.</summary>
    private const int MaxParallel = 3;

    private readonly ResourcePoller _poller;

    private CancellationTokenSource? _cancellation;
    private Task? _loop;

    /// <summary>
    /// Сигнал «можно работать»: пока снят, цикл ждёт, а не опрашивает.
    /// </summary>
    /// <remarks>
    /// Сам затвор живёт в ядре (<see cref="PauseGate"/>): только так его поведение
    /// проверяется тестами — мобильный проект собирается под Android, и тестовый проект
    /// на него сослаться не может.
    /// </remarks>
    private readonly PauseGate _gate = new();

    public NodeMonitor()
        : this(new ResourcePoller(
            new SshSessions(new SshSessionsOptions(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15)))))
    {
    }

    public NodeMonitor(ResourcePoller poller) => _poller = poller;

    /// <summary>Идёт ли опрос прямо сейчас.</summary>
    public bool IsRunning => _loop is { IsCompleted: false };

    /// <summary>Цикл приостановлен: приложение свёрнуто.</summary>
    public bool IsPaused => _gate.IsPaused;

    /// <summary>
    /// Запускает цикл: первый замер сразу, дальше — по интервалу.
    /// </summary>
    /// <remarks>
    /// Возвращает управление немедленно: работа уходит на пул потоков. Вызывающий
    /// (обычно <c>OnAppearing</c>) не ждёт ни подключений, ни команд.
    /// </remarks>
    public void Start(Func<IReadOnlyList<VpsViewModels>> nodes, Func<NodeMeasure, Task> publish, TimeSpan? interval = null)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(publish);

        if (IsRunning)
            return;

        var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;

        _loop = Task.Run(
            () => RunAsync(nodes, publish, interval ?? DefaultInterval, cancellation.Token),
            cancellation.Token);
    }

    /// <summary>
    /// Приостанавливает опрос: приложение ушло в фон.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ждёт, пока текущий круг договорит: незавершённый замер уже открыл SSH-соединение,
    /// и оборвать его посреди команды значит оставить на узле полуоткрытый канал. Ожидание
    /// ограничено таймаутами сессии и происходит в фоне — пользователь ничего не ждёт.
    /// </para>
    /// <para>
    /// Повторный вызов безопасен: Android может прислать сворачивание дважды.
    /// </para>
    /// </remarks>
    public async Task PauseAsync() => await _gate.PauseAsync().ConfigureAwait(false);

    /// <summary>Возобновляет опрос: приложение вернулось на экран.</summary>
    /// <remarks>
    /// Сразу поднимает цикл, не дожидаясь остатка интервала: пользователь ждёт свежих данных,
    /// а не «через двадцать секунд после возврата».
    /// </remarks>
    public void Resume() => _gate.Resume();

    /// <summary>Останавливает опрос и ждёт, пока текущий круг прервётся.</summary>
    /// <remarks>
    /// Ждать приходится, но недолго: токен проверяется и перед каждым подключением, поэтому
    /// идущий замер уже не начнётся, а текущий прервётся по таймауту сессии.
    /// </remarks>
    public async Task StopAsync()
    {
        if (_cancellation is { } cancellation)
        {
            await cancellation.CancelAsync().ConfigureAwait(false);
            _cancellation = null;

            cancellation.Dispose();
        }

        // Свёрнутый цикл стоит на затворе: без отпускания он не увидел бы отмену
        // и StopAsync ждал бы вечно.
        _gate.ForceOpen();

        if (_loop is { } loop)
        {
            try
            {
                await loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Штатная остановка.
            }

            _loop = null;
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    /// <summary>
    /// Забывает прошлые замеры всех узлов.
    /// </summary>
    /// <remarks>
    /// Нужно при смене проекта: база прошлых замеров относится к узлам прежнего, и приращение
    /// счётчиков между разными узлами дало бы неверную загрузку процессора.
    /// </remarks>
    public void ForgetAll() => _poller.ForgetAll();

    private async Task RunAsync(
        Func<IReadOnlyList<VpsViewModels>> nodes,
        Func<NodeMeasure, Task> publish,
        TimeSpan interval,
        CancellationToken token)
    {
        using var timer = new PeriodicTimer(interval <= TimeSpan.Zero ? DefaultInterval : interval);

        try
        {
            do
            {
                // Пока приложение свёрнуто, здесь стоим: ни замера, ни тика таймера.
                await _gate.WaitAsync(token).ConfigureAwait(false);

                if (!_gate.TryEnter())
                    continue;

                try
                {
                    await ProbeOnceAsync(nodes, publish, token).ConfigureAwait(false);
                }
                finally
                {
                    // Работа закончена: пауза, ждущая её, теперь может закрыть затвор.
                    _gate.Exit();
                }
            }
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // Экран закрыли или приложение свернули.
        }
    }

    /// <summary>Один круг опроса всех узлов.</summary>
    /// <remarks>
    /// Открыт для тестов: круг можно прогнать вручную, не дожидаясь таймера.
    /// </remarks>
    public async Task ProbeOnceAsync(
        Func<IReadOnlyList<VpsViewModels>> nodes,
        Func<NodeMeasure, Task> publish,
        CancellationToken token = default)
    {
        var list = nodes();
        if (list.Count == 0)
            return;

        using var limit = new SemaphoreSlim(MaxParallel);

        var probes = list.Select(async node =>
        {
            await limit.WaitAsync(token).ConfigureAwait(false);

            try
            {
                // Токен проверяется до подключения: после отмены новые SSH-сеансы не открываются.
                token.ThrowIfCancellationRequested();

                var measure = Measure(node, token);
                await publish(measure).ConfigureAwait(false);
            }
            finally
            {
                limit.Release();
            }
        });

        await Task.WhenAll(probes).ConfigureAwait(false);
    }

    /// <summary>
    /// Один замер узла: загрузка либо причина, по которой её нет.
    /// </summary>
    /// <remarks>
    /// Недоступный узел — обычное дело на телефоне, поэтому причина возвращается данными,
    /// а не исключением: она нужна экрану, а не журналу.
    /// </remarks>
    private NodeMeasure Measure(VpsViewModels node, CancellationToken token)
    {
        try
        {
            var resources = _poller.Measure(node, LogError, token);

            return resources is not null
                ? new NodeMeasure(node, resources, "")
                : new NodeMeasure(node, null, LocalizerUnreachable());
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Отмену не выдаём за «узел не ответил»: экран уже закрыт, а публикация
            // чужой ошибки только сбила бы с толку.
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogError(node, exception);
            return new NodeMeasure(node, null, exception.Message);
        }
    }

    private static string LocalizerUnreachable() =>
        Core.Localization.Localizer.T("Mobile.Node.Unreachable");

    /// <summary>
    /// Недоступный узел — обычное дело на телефоне: пишем в отладочный вывод и продолжаем.
    /// </summary>
    private static void LogError(VpsViewModels node, Exception exception) =>
        Debug.WriteLine($"[resources] {node.Title}: {exception.Message}");
}
