using System;
using System.Threading;
using System.Threading.Tasks;

namespace DoubleHop.Core.Monitoring;

/// <summary>
/// Затвор расписания: пока закрыт, цикл ждёт; пока открыт — работает.
/// </summary>
/// <remarks>
/// <para>
/// Нужен там, где периодическая работа должна замирать, не теряя расписания: опрос узлов
/// на телефоне останавливается, когда приложение свёрнуто, потому что между сворачиванием
/// и заморозкой процесса проходит время, и всё оно уходило бы на SSH-подключения.
/// </para>
/// <para>
/// Почему не флаг в цикле: флаг заставил бы цикл крутиться вхолостую, а <c>PeriodicTimer</c>
/// продолжал бы будить процесс. Здесь ожидание настоящее, без тиков.
/// </para>
/// <para>
/// Живёт в Core, а не в мобильном проекте, по единственной причине: только так поведение
/// проверяется тестами. Мобильный проект собирается под Android, и тестовый проект
/// (net10.0-windows) на него сослаться не может.
/// </para>
/// </remarks>
public sealed class PauseGate : IDisposable
{
    private readonly object _sync = new();

    /// <summary>Сигнал «открыто»; сбрасывается при паузе.</summary>
    /// <remarks>
    /// Создаётся один раз и пересоздаётся при паузе: ожидающие держат именно тот экземпляр,
    /// который был снят, поэтому возобновление будит всех сразу.
    /// </remarks>
    private TaskCompletionSource? _opened;

    /// <summary>Сколько работ выполняется прямо сейчас.</summary>
    private int _active;

    private volatile bool _paused;

    /// <summary>Затвор закрыт: работа приостановлена.</summary>
    public bool IsPaused => _paused;

    /// <summary>
    /// Ждёт, пока работа разрешена. Возвращается сразу, если паузы нет.
    /// </summary>
    /// <remarks>
    /// Отмена обязательна: без неё остановка свёрнутого цикла ждала бы вечно — он стоит
    /// именно здесь, и другого шанса увидеть отмену у него нет.
    /// </remarks>
    public async Task WaitAsync(CancellationToken token)
    {
        while (true)
        {
            Task? wait;

            lock (_sync)
            {
                if (!_paused)
                    return;

                wait = _opened?.Task;
            }

            token.ThrowIfCancellationRequested();

            if (wait is null)
                return;

            var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            await using (token.Register(() => cancelled.TrySetResult()))
                await Task.WhenAny(wait, cancelled.Task).ConfigureAwait(false);

            token.ThrowIfCancellationRequested();

            // Проверяем условие заново: пауза могла начаться снова сразу после возобновления.
        }
    }

    /// <summary>
    /// Отмечает начало работы; <c>false</c> — затвор закрыт, начинать нельзя.
    /// </summary>
    /// <remarks>
    /// Счётчик увеличивается только при открытом затворе: иначе работа, начатая в щель
    /// между проверкой и закрытием, продлила бы паузу на целый круг опроса.
    /// </remarks>
    public bool TryEnter()
    {
        lock (_sync)
        {
            if (_paused)
                return false;

            ++_active;
            return true;
        }
    }

    /// <summary>Отмечает окончание работы.</summary>
    public void Exit()
    {
        lock (_sync)
        {
            if (_active > 0)
                --_active;
        }
    }

    /// <summary>
    /// Закрывает затвор и ждёт, пока текущая работа договорит.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ждём, а не рвём: у опроса уже открыто SSH-соединение, и оборвать его посреди команды
    /// значит оставить на узле полуоткрытый канал. Ожидание ограничено таймаутами сессии
    /// и происходит в фоне — пользователь ничего не ждёт.
    /// </para>
    /// <para>
    /// Повторный вызов безопасен: события жизненного цикла могут прийти дважды.
    /// </para>
    /// </remarks>
    public async Task PauseAsync()
    {
        bool alreadyPaused;

        lock (_sync)
        {
            alreadyPaused = _paused;
            _paused = true;

            // Те, кто придёт в WaitAsync после этой строки, увидят снятый сигнал.
            _opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        if (alreadyPaused)
            return;

        // Даём текущей работе закончить: соединение уже открыто, рвать его нельзя.
        while (true)
        {
            lock (_sync)
            {
                if (_active == 0)
                    return;
            }

            await Task.Delay(20).ConfigureAwait(false);
        }
    }

    /// <summary>Открывает затвор: работа продолжается немедленно, без остатка интервала.</summary>
    /// <remarks>
    /// Будим всех ожидающих сразу: сколько их — заранее неизвестно и не важно.
    /// </remarks>
    public void Resume()
    {
        TaskCompletionSource? opened;

        lock (_sync)
        {
            _paused = false;

            opened = _opened;
            _opened = null;
        }

        opened?.TrySetResult();
    }

    /// <summary>
    /// Открывает затвор принудительно — для остановки цикла.
    /// </summary>
    /// <remarks>
    /// Нужно потому, что свёрнутый цикл стоит в <see cref="WaitAsync"/>: без открытия он
    /// не увидел бы отмену и остановка ждала бы вечно.
    /// </remarks>
    public void ForceOpen() => Resume();

    /// <summary>Освобождает ожидающих: после уничтожения затвора ждать нечего.</summary>
    public void Dispose() => ForceOpen();
}
