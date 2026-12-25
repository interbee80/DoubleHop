using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using DoubleHop.App.ViewModels;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Monitoring;
using DoubleHop.Core.Models;
using DoubleHop.Core.Ssh;

namespace DoubleHop.App.Services;

/// <summary>
/// Опрос загрузки узлов: процессор, память и диск — отдельно от проверки доступности.
/// </summary>
/// <remarks>
/// <para>
/// Почему отдельный цикл, а не продолжение <see cref="HostMonitor"/>: проверка доступности —
/// это TCP-подключение к порту SSH, оно дешёвое и идёт каждые несколько секунд. Замер загрузки —
/// это полноценная SSH-команда, и её частота настраивается отдельно (по умолчанию 20 секунд).
/// Смешать их значило бы либо частить с SSH, либо редить проверку доступности.
/// </para>
/// <para>
/// Опрос включается галочкой в настройках. Пока она снята, цикл только ждёт и ничего не делает;
/// включение подхватывается на ближайшем круге, перезапускать приложение не нужно.
/// </para>
/// <para>
/// Загрузка процессора считается по приращению между двумя замерами, поэтому предыдущий замер
/// хранится для каждого узла отдельно. Первый круг загрузки не даёт — на карточке её просто
/// не будет, вместо выдуманного нуля.
/// </para>
/// <para>
/// Ошибки одного узла (нет доступа, узел выключен, команда не ответила) не должны ломать
/// опрос остальных: они глушатся, а последнее удачное значение остаётся на карточке.
/// </para>
/// </remarks>
public sealed class ResourceMonitor : IDisposable
{
    /// <summary>Сколько узлов опрашиваем одновременно: SSH дороже TCP, чем меньше — тем мягче.</summary>
    private const int MaxParallel = 4;

    /// <summary>Как часто перечитывать настройки, пока опрос выключен.</summary>
    private static readonly TimeSpan IdleInterval = TimeSpan.FromSeconds(1);

    /// <summary>Нижняя граница интервала: чаще бить SSH-командой по узлу бессмысленно.</summary>
    private static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(5);

    /// <summary>Таймаут одной команды замера: столько же, сколько у остальных шагов.</summary>
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(15);

    private readonly Func<IEnumerable<VpsViewModels>> _hosts;
    private readonly ConfigModel _config;
    private readonly Dispatcher _dispatcher;
    private readonly ISshSessions _sessions;

    /// <summary>Предыдущий замер по каждому узлу: из него считается загрузка процессора.</summary>
    private readonly Dictionary<Guid, ResourceSample> _previous = new();

    private CancellationTokenSource? _loopCancellation;
    private Task? _loop;

    /// <param name="hosts">Откуда брать узлы (читается на каждом круге — проект может смениться).</param>
    /// <param name="config">Настройки: включён ли опрос и с каким интервалом.</param>
    /// <param name="dispatcher">Диспетчер UI: свойства узлов привязаны к карточкам.</param>
    /// <param name="sessions">
    /// Реестр SSH-сессий; по умолчанию свой с короткими таймаутами — сессии пайпа сюда
    /// не годятся, у них таймауты на минуты.
    /// </param>
    public ResourceMonitor(
        Func<IEnumerable<VpsViewModels>> hosts,
        ConfigModel? config = null,
        Dispatcher? dispatcher = null,
        ISshSessions? sessions = null)
    {
        _hosts = hosts;
        _config = config ?? ConfigModel.Instance;
        _dispatcher = dispatcher ?? Dispatcher.CurrentDispatcher;
        _sessions = sessions ?? new SshSessions(
            new SshSessionsOptions(TimeSpan.FromSeconds(10), CommandTimeout));
    }

    /// <summary>Идёт ли сейчас цикл опроса.</summary>
    public bool IsRunning => _loop is { IsCompleted: false };

    /// <summary>Запускает цикл: при включённом опросе первый замер идёт сразу.</summary>
    public void Start()
    {
        if (IsRunning)
            return;

        _loopCancellation = new CancellationTokenSource();
        _loop = RunAsync(_loopCancellation.Token);
    }

    /// <summary>Останавливает цикл и ждёт, пока текущий круг прервётся.</summary>
    public async Task StopAsync()
    {
        if (_loopCancellation is { } cancellation)
        {
            cancellation.Cancel();
            _loopCancellation = null;
        }

        if (_loop is { } loop)
        {
            try
            {
                await loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Остановка — это и есть ожидаемый исход.
            }

            _loop = null;
        }
    }

    /// <summary>Останавливает опрос, не дожидаясь текущего круга (закрытие окна).</summary>
    public void Dispose()
    {
        _loopCancellation?.Cancel();
        _loopCancellation?.Dispose();
        _loopCancellation = null;
        _loop = null;
        (_sessions as IDisposable)?.Dispose();
    }

    private async Task RunAsync(CancellationToken token)
    {
        try
        {
            while (true)
            {
                if (_config.ResourceMonitoringEnabled)
                {
                    await ProbeOnceAsync(token).ConfigureAwait(false);
                    await Task.Delay(Interval, token).ConfigureAwait(false);
                }
                else
                {
                    // Выключено: ждём коротко, чтобы включение в настройках подхватилось сразу.
                    await Task.Delay(IdleInterval, token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Штатная остановка.
        }
    }

    /// <summary>Интервал из настроек; слишком частое значение поднимается до разумного минимума.</summary>
    private TimeSpan Interval
    {
        get
        {
            var configured = _config.ResourceInterval;

            return configured <= TimeSpan.Zero
                ? TimeSpan.FromSeconds(ConfigModel.DefaultResourceIntervalSeconds)
                : configured < MinInterval ? MinInterval : configured;
        }
    }

    /// <summary>Один круг опроса всех узлов с адресом.</summary>
    /// <remarks>Открыт для тестов: круг можно прогнать вручную, не дожидаясь таймера.</remarks>
    public async Task ProbeOnceAsync(CancellationToken token = default)
    {
        var nodes = _hosts().Where(node => SshEndpoint.TryFrom(node, out _)).ToArray();
        if (nodes.Length == 0)
            return;

        using var limit = new SemaphoreSlim(MaxParallel);

        var probes = nodes.Select(async node =>
        {
            await limit.WaitAsync(token).ConfigureAwait(false);

            try
            {
                await ProbeAsync(node, token).ConfigureAwait(false);
            }
            finally
            {
                limit.Release();
            }
        });

        await Task.WhenAll(probes).ConfigureAwait(false);
    }

    /// <summary>Замер одного узла; <c>null</c> — померить не удалось, значение на карточке не трогаем.</summary>
    private async Task ProbeAsync(VpsViewModels node, CancellationToken token)
    {
        try
        {
            var sample = await Task.Run(() => Measure(node), token).ConfigureAwait(false);

            if (sample is not { } measured)
                return;

            _previous.TryGetValue(node.Id, out var previous);
            _previous[node.Id] = measured;

            // previous == null на первом круге: загрузку процессора считать не из чего.
            var resources = ResourceProbe.Combine(previous, measured);

            await PublishAsync(node, resources).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // Узел не пустил, не ответил или ответ не разобрался: карточка продолжает
            // показывать последнее удачное значение, остальные узлы опрашиваются дальше.
            Trace.WriteLine($"[resources] {node.Title}: {exception.Message}");
        }
    }

    /// <summary>Синхронный замер по SSH: одна команда, один отдельный разговор с узлом.</summary>
    private ResourceSample? Measure(VpsViewModels node)
    {
        using var session = _sessions.Connect(node);

        var result = session.Run(ResourceProbe.Command, CommandTimeout);

        return result.Success && ResourceProbe.TryParse(result.Output, out var sample) ? sample : null;
    }

    /// <summary>Пишет замер в модель на потоке UI.</summary>
    private Task PublishAsync(VpsViewModels node, NodeResources resources)
    {
        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
            return Task.CompletedTask;

        return _dispatcher.InvokeAsync(() => node.Resources = resources).Task;
    }
}
