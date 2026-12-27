using System.Diagnostics;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Models;
using DoubleHop.Core.Monitoring;

namespace DoubleHop.Mobile.Services;

/// <summary>
/// Периодический опрос загрузки узлов для мобильного экрана.
/// </summary>
/// <remarks>
/// <para>
/// Сам замер живёт в <see cref="ResourcePoller"/> (Core) и покрыт тестами — здесь только
/// расписание и публикация результата в поток интерфейса. Так же устроен опрос в настольном
/// приложении, и расходиться в поведении они не будут.
/// </para>
/// <para>
/// Опрос выключён, пока экран не открыт, и останавливается при уходе с него: <c>PeriodicTimer</c>
/// тикает только пока идёт цикл, а Android при сворачивании приложения всё равно усыпит процесс.
/// </para>
/// </remarks>
public sealed class NodeMonitor : IAsyncDisposable
{
    /// <summary>Интервал по умолчанию — как в настройках настольного приложения.</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(20);

    private readonly ResourcePoller _poller;

    private CancellationTokenSource? _cancellation;
    private Task? _loop;

    public NodeMonitor()
        : this(new ResourcePoller(
            new SshSessions(new SshSessionsOptions(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15)))))
    {
    }

    public NodeMonitor(ResourcePoller poller) => _poller = poller;

    /// <summary>Идёт ли опрос прямо сейчас.</summary>
    public bool IsRunning => _loop is { IsCompleted: false };

    /// <summary>Запускает цикл: первый замер сразу, дальше — по интервалу.</summary>
    public void Start(Func<IReadOnlyList<VpsViewModels>> nodes, Func<VpsViewModels, NodeResources, Task> publish, TimeSpan? interval = null)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(publish);

        if (IsRunning)
            return;

        _cancellation = new CancellationTokenSource();
        _loop = RunAsync(nodes, publish, interval ?? DefaultInterval, _cancellation.Token);
    }

    /// <summary>Останавливает опрос и ждёт, пока текущий круг прервётся.</summary>
    public async Task StopAsync()
    {
        if (_cancellation is { } cancellation)
        {
            await cancellation.CancelAsync().ConfigureAwait(false);
            _cancellation.Dispose();
            _cancellation = null;
        }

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

    private async Task RunAsync(
        Func<IReadOnlyList<VpsViewModels>> nodes,
        Func<VpsViewModels, NodeResources, Task> publish,
        TimeSpan interval,
        CancellationToken token)
    {
        using var timer = new PeriodicTimer(interval <= TimeSpan.Zero ? DefaultInterval : interval);

        try
        {
            do
            {
                foreach (var node in nodes())
                {
                    token.ThrowIfCancellationRequested();

                    var resources = _poller.Measure(node, LogError);

                    if (resources is not null)
                        await publish(node, resources).ConfigureAwait(false);
                }
            }
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // Экран закрыли или приложение свернули.
        }
    }

    /// <summary>
    /// Недоступный узел — обычное дело на телефоне: пишем в отладочный вывод и продолжаем.
    /// </summary>
    private static void LogError(VpsViewModels node, Exception exception) =>
        Debug.WriteLine($"[resources] {node.Title}: {exception.Message}");
}
