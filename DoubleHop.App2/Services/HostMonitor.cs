using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using DoubleHop.App2.ViewModels;
using DoubleHop.Core2.Enums;
using DoubleHop.Core2.Models;
using DoubleHop.Core2.Ssh;

namespace DoubleHop.App2.Services;

/// <summary>
/// Опрос узлов схемы: TCP-подключение к SSH-порту узла, результат — в
/// <see cref="AbstractProtocolViewModels.State"/> и <see cref="AbstractProtocolViewModels.HealthTimeout"/>.
/// </summary>
/// <remarks>
/// <para>
/// Проверяется именно транспорт до узла: успешное TCP-подключение подтверждает, что хост жив
/// и порт SSH слушает, а время до подключения — это отклик. ICMP не используется намеренно:
/// публичные VPS часто режут ICMP, и такой узел выглядел бы вечно недоступным.
/// </para>
/// <para>
/// Адрес берётся как у SSH: <see cref="SshAccess.Host"/>, а если он пуст —
/// <see cref="VpsViewModels.PublicAddress"/>. Адрес может быть и именем (DDNS),
/// и «хост:порт» — порт из строки важнее <see cref="SshAccess.Port"/>.
/// Узлы без адреса не опрашиваются и остаются <see cref="HealthState.Unknown"/>.
/// </para>
/// <para>
/// Обновление модели всегда идёт через диспетчер: свойства узлов привязаны к карточкам,
/// и <c>PropertyChanged</c> не из потока UI уронил бы биндинги.
/// </para>
/// </remarks>
public sealed class HostMonitor : IDisposable
{
    /// <summary>Сколько подключений одновременно держим: не заваливаем сеть и не ждём по очереди.</summary>
    private const int MaxParallel = 8;

    private readonly Func<IEnumerable<VpsViewModels>> _hosts;
    private readonly ConfigModel _config;
    private readonly Dispatcher _dispatcher;

    private CancellationTokenSource? _loopCancellation;
    private Task? _loop;

    /// <param name="hosts">Откуда брать узлы для опроса (читается на каждом круге — проект может смениться).</param>
    /// <param name="config">Настройки интервала и таймаута.</param>
    /// <param name="dispatcher">Диспетчер UI; по умолчанию — текущий.</param>
    public HostMonitor(
        Func<IEnumerable<VpsViewModels>> hosts,
        ConfigModel? config = null,
        Dispatcher? dispatcher = null)
    {
        _hosts = hosts;
        _config = config ?? ConfigModel.Instance;
        _dispatcher = dispatcher ?? Dispatcher.CurrentDispatcher;
    }

    /// <summary>Идёт ли сейчас цикл опроса.</summary>
    public bool IsRunning => _loop is { IsCompleted: false };

    /// <summary>Запускает цикл: первый опрос сразу, дальше — с интервалом из настроек.</summary>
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
    }

    private async Task RunAsync(CancellationToken token)
    {
        try
        {
            // Первый круг — сразу: до первого интервала индикаторы висели бы серыми.
            await ProbeOnceAsync(token).ConfigureAwait(false);

            while (true)
            {
                await Task.Delay(Interval, token).ConfigureAwait(false);
                await ProbeOnceAsync(token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Штатная остановка.
        }
    }

    /// <summary>Интервал из настроек: некорректное значение не должно крутить цикл в бешеном темпе.</summary>
    private TimeSpan Interval =>
        _config.PingInterval > TimeSpan.Zero ? _config.PingInterval : TimeSpan.FromSeconds(10);

    private TimeSpan Timeout =>
        _config.PingTimeout > TimeSpan.Zero ? _config.PingTimeout : TimeSpan.FromSeconds(3);

    /// <summary>Один круг опроса всех узлов с адресом.</summary>
    /// <remarks>Открыт для тестов: круг можно прогнать вручную, не дожидаясь таймера.</remarks>
    public async Task ProbeOnceAsync(CancellationToken token = default)
    {
        var nodes = _hosts().ToArray();
        if (nodes.Length == 0)
            return;

        using var limit = new SemaphoreSlim(MaxParallel);

        var probes = nodes.Select(async node =>
        {
            await limit.WaitAsync(token).ConfigureAwait(false);

            try
            {
                var result = await ProbeAsync(node, token).ConfigureAwait(false);
                if (result is { } measured)
                    await PublishAsync(node, measured).ConfigureAwait(false);
            }
            finally
            {
                limit.Release();
            }
        });

        await Task.WhenAll(probes).ConfigureAwait(false);
    }

    /// <summary>
    /// Одно подключение к узлу. <c>null</c> — результат не нужен (опрос прерван остановкой).
    /// </summary>
    private async Task<ProbeResult?> ProbeAsync(VpsViewModels node, CancellationToken token)
    {
        if (!TryResolve(node, out var host, out var port))
            return ProbeResult.Unknown;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(Timeout);

        var stopwatch = Stopwatch.StartNew();

        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);
            stopwatch.Stop();

            var latency = stopwatch.Elapsed;
            var state = latency > _config.PingDegradedThreshold ? HealthState.Degraded : HealthState.Online;

            return new ProbeResult(state, latency);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Прервали опрос целиком: писать в модель «недоступен» нельзя, это не про узел.
            return null;
        }
        catch (Exception exception) when (exception is SocketException or OperationCanceledException or IOException or ArgumentException)
        {
            // Таймаут ожидания тоже сюда: узел не ответил за отведённое время.
            return ProbeResult.Offline;
        }
    }

    /// <summary>Пишет результат в модель на потоке UI.</summary>
    private Task PublishAsync(VpsViewModels node, ProbeResult result)
    {
        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
            return Task.CompletedTask;

        return _dispatcher.InvokeAsync(() =>
        {
            node.State = result.State;
            node.HealthTimeout = result.Latency;
        }).Task;
    }

    /// <summary>
    /// Адрес и порт узла. <c>false</c> — адреса нет (узел ещё не настроен) либо он не разбирается.
    /// </summary>
    /// <remarks>
    /// Правило берём общее с SSH-сессией (<see cref="SshEndpoint.TryFrom"/>): «жив ли узел»
    /// и «можно ли на него зайти» должны отвечать про один и тот же адрес и порт.
    /// </remarks>
    private static bool TryResolve(VpsViewModels node, out string host, out int port)
    {
        var resolved = SshEndpoint.TryFrom(node, out var endpoint);

        host = endpoint.Host;
        port = endpoint.Port;

        return resolved;
    }

    /// <summary>Итог одного подключения: состояние узла и отклик (null — отклик неизвестен).</summary>
    private readonly record struct ProbeResult(HealthState State, TimeSpan? Latency)
    {
        public static ProbeResult Offline => new(HealthState.Offline, null);

        public static ProbeResult Unknown => new(HealthState.Unknown, null);
    }
}
