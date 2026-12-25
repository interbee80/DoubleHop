using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment.Awg;
using DoubleHop.Core.Deployment.Docker;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Deployment.Validation;
using DoubleHop.Core.Models;
using DoubleHop.Core.Ssh;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Steps;

/// <summary>
/// Поднимает туннель AmneziaWG между узлами A и B контейнером на образе amneziawg-go.
/// </summary>
/// <remarks>
/// <para>
/// Роли сторон заданы конфигами: <b>B — сервер</b> (слушает порт туннеля), <b>A — клиент</b>
/// (ходит на публичный адрес B). Поэтому сервер поднимается первым, а клиент — после него.
/// </para>
/// <para>
/// Один интерфейс — один контейнер и свой каталог: файл лежит в
/// <c>{DirectoryRoot}/{iface}/{iface}.conf</c>, каталог монтируется в родной путь образа
/// (<see cref="AwgContainerStepOptions.ContainerConfigDirectory"/>). Поэтому туннель и
/// сервисы на AmneziaWG не делят ни каталог, ни контейнер.
/// </para>
/// <para>
/// Механика контейнера (образ, файлы, состояние, compose) — общая, из
/// <see cref="ContainerRun"/>: туннель отличается только тем, что сторон две и что успех
/// проверяется по handshake.
/// </para>
/// <para>
/// Успех — не «контейнер запущен», а <b>handshake</b>: контейнер может работать, а пакеты
/// не доходить (файрвол, неверный Endpoint). Поэтому после подъёма шаг ждёт handshake
/// с обеих сторон и падает, если его нет.
/// </para>
/// </remarks>
public sealed class TunnelSetupStep : AbstractPipeStep
{
    private readonly TunnelViewModels _tunnel;
    private readonly ISshSessions _sessions;
    private readonly TunnelStepOptions _options;

    /// <param name="clientSubnets">
    /// Клиентские подсети сервисов, живущих за стороной A: их разрешает <c>AllowedIPs</c>
    /// на стороне B, иначе B выбросит трафик клиентов как чужой.
    /// </param>
    public TunnelSetupStep(
        TunnelViewModels tunnel,
        ISshSessions sessions,
        TunnelStepOptions? options = null,
        IReadOnlyList<string>? clientSubnets = null)
    {
        _tunnel = tunnel ?? throw new ArgumentNullException(nameof(tunnel));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _options = options ?? new TunnelStepOptions();
        _clientSubnets = clientSubnets ?? [];
    }

    /// <summary>Клиентские подсети, которые приходят со стороны A.</summary>
    private readonly IReadOnlyList<string> _clientSubnets;

    public override string Title => Localizer.F("Steps.TunnelSetup.Title", ("tunnel", _tunnel.Title));

    /// <summary>Итог: что сделали и чем закончилось.</summary>
    public string? Result { get; private set; }

    /// <summary>Время последнего handshake по сторонам (unix), 0 — не было.</summary>
    public long HandshakeA { get; private set; }

    public long HandshakeB { get; private set; }

    /// <summary>Порт, который интерфейс реально слушает на стороне A.</summary>
    public ushort? ListenPortA { get; private set; }

    /// <summary>Порт, который интерфейс реально слушает на стороне B.</summary>
    public ushort? ListenPortB { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        var problems = TunnelConfigBuilder.Validate(_tunnel);

        if (problems.Count > 0)
            throw new DeploymentException(Localizer.T("Steps.TunnelSetup.NotConfigured") + string.Join("; ", problems));

        var plan = TunnelConfigBuilder.Build(_tunnel, _options.DirectoryRoot, _clientSubnets);

        var sessionA = await Task.Run(() => _sessions.Session(_tunnel.VpsA!), cancellationToken)
            .ConfigureAwait(false);
        var sessionB = await Task.Run(() => _sessions.Session(_tunnel.VpsB!), cancellationToken)
            .ConfigureAwait(false);

        var dockerA = new ContainerRun(sessionA, _tunnel.VpsA!.Title, _options.CommandTimeout);
        var dockerB = new ContainerRun(sessionB, _tunnel.VpsB!.Title, _options.CommandTimeout);

        var container = ContainerName(plan.Interface);
        var specPath = ComposeFiles.SpecPath(plan.Directory, _options.ComposeFileName);

        // Описания сторон различаются командой контейнера: у A она дополнительно расширяет
        // AllowedIPs пира B, иначе клиентский трафик в туннель не уходит.
        var specA = ComposeSpec(plan, container, TunnelSide.A);
        var specB = ComposeSpec(plan, container, TunnelSide.B);
        var hashA = ContainerRun.Hash(specA);
        var hashB = ContainerRun.Hash(specB);

        // 1. Что уже есть на сторонах: одна команда на сторону.
        var probeA = await ProbeAsync(dockerA, container, plan, TunnelSide.A, specPath, cancellationToken)
            .ConfigureAwait(false);
        var probeB = await ProbeAsync(dockerB, container, plan, TunnelSide.B, specPath, cancellationToken)
            .ConfigureAwait(false);

        EnsureCompose(probeA, _tunnel.VpsA!.Title);
        EnsureCompose(probeB, _tunnel.VpsB!.Title);

        if (IsReady(probeA, plan.SideA, hashA) && IsReady(probeB, plan.SideB, hashB) &&
            Handshake(probeA) > 0 && Handshake(probeB) > 0)
        {
            HandshakeA = Handshake(probeA);
            HandshakeB = Handshake(probeB);
            Result = Localizer.F("Steps.TunnelSetup.AlreadyUp", ("interface", plan.Interface), ("ago", Ago(HandshakeB)), ("summary", DefinitionSummary(plan)));
            return;
        }

        // 2. Каталог и конфиг на обеих сторонах: файл один и тот же по пути, отличаются роли.
        var configUpdated = false;

        configUpdated |= await PrepareAsync(dockerA, plan, TunnelSide.A, cancellationToken).ConfigureAwait(false);
        configUpdated |= await PrepareAsync(dockerB, plan, TunnelSide.B, cancellationToken).ConfigureAwait(false);

        // 3. Сервер первым: клиенту нужно, чтобы порт уже слушала сторона B.
        var recreatedB = await dockerB.ApplyAsync(container, specPath, specB, probeB.State, cancellationToken)
            .ConfigureAwait(false);
        await EnsureRunningAsync(dockerB, container, plan, TunnelSide.B, specPath, cancellationToken)
            .ConfigureAwait(false);

        var recreatedA = await dockerA.ApplyAsync(container, specPath, specA, probeA.State, cancellationToken)
            .ConfigureAwait(false);
        await EnsureRunningAsync(dockerA, container, plan, TunnelSide.A, specPath, cancellationToken)
            .ConfigureAwait(false);

        // 4. Ждём handshake: без него туннеля нет, даже если контейнеры «running».
        var (ready, lastA, lastB) = await WaitHandshakeAsync(dockerA, dockerB, container, plan, specPath,
            cancellationToken).ConfigureAwait(false);

        HandshakeA = lastA;
        HandshakeB = lastB;

        if (!ready)
        {
            // Журналы обеих сторон: без них «handshake не прошёл» не отличить от «конфиг
            // не прочитан», «интерфейс не поднялся» и «порт закрыт».
            var logsA = await dockerA.ReadLogsAsync(container, cancellationToken).ConfigureAwait(false);
            var logsB = await dockerB.ReadLogsAsync(container, cancellationToken).ConfigureAwait(false);

            var secondsToWait = (_options.HandshakeAttempts * _options.HandshakeDelay.TotalSeconds).ToString("F0");
            var logA = logsA.Length > 0 ? logsA : Localizer.T("Steps.Error.LogEmpty");
            var logB = logsB.Length > 0 ? logsB : Localizer.T("Steps.Error.LogEmpty");

            throw new DeploymentException(
                Localizer.F("Steps.TunnelSetup.HandshakeTimeout",
                    ("interface", plan.Interface),
                    ("seconds", secondsToWait),
                    ("logsA", logA),
                    ("logsB", logB),
                    ("port", plan.ListenPort)));
        }

        var applied = DefinitionSummary(plan);

        if (configUpdated)
            applied += Localizer.T("Steps.Common.ConfigUpdated");

        if (recreatedA || recreatedB)
            applied += Localizer.T("Steps.Common.ContainerRecreated");

        // Реально занятый порт интерфейса: у B он должен совпасть с настройкой, у A это
        // эфемерный порт, по которому клиент принимает ответы. Значение из конфига
        // и значение в интерфейсе — разные вещи, и видеть нужно именно второе.
        var portA = await ReadListenPortAsync(sessionA, container, plan, cancellationToken).ConfigureAwait(false);
        var portB = await ReadListenPortAsync(sessionB, container, plan, cancellationToken).ConfigureAwait(false);

        ListenPortA = portA;
        ListenPortB = portB;

        Result = Localizer.F("Steps.TunnelSetup.Result", ("interface", plan.Interface), ("handshakeA", Ago(lastA)), ("handshakeB", Ago(lastB)), ("applied", applied), ("portA", Port(portA)), ("portB", Port(portB)));
    }

    /// <summary>Каталог и конфиг стороны. true — конфиг переписали.</summary>
    private async Task<bool> PrepareAsync(
        ContainerRun docker,
        TunnelConfigPlan plan,
        TunnelSide side,
        CancellationToken cancellationToken)
    {
        var config = plan[side];

        // Каталог создаём всегда: он идемпотентен, а в нём лежат и конфиг, и файл compose.
        await docker.RunAsync($"mkdir -p {RemotePath.Quote(plan.Directory)}", _options.CommandTimeout,
            Localizer.T("Steps.TunnelSetup.DirFailed"), cancellationToken).ConfigureAwait(false);

        return await docker
            .WriteIfChangedAsync(config.Path, Encoding.UTF8.GetBytes(config.Content), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>После запуска проверяет, что контейнер действительно живёт.</summary>
    /// <remarks>
    /// <c>compose up</c> возвращает успех, даже если команда внутри сразу упала (неверный путь
    /// к конфигу, нет прав, нет модуля). Смотрим на состояние и показываем вывод — иначе
    /// причина не видна ниоткуда.
    /// </remarks>
    private async Task EnsureRunningAsync(
        ContainerRun docker,
        string container,
        TunnelConfigPlan plan,
        TunnelSide side,
        string specPath,
        CancellationToken cancellationToken)
    {
        var started = await docker.ProbeAsync(container, specPath, cancellationToken).ConfigureAwait(false);

        if (started.Running)
            return;

        var logs = await docker.ReadLogsAsync(container, cancellationToken).ConfigureAwait(false);
        var mounted = await InspectMountAsync(docker, plan, cancellationToken).ConfigureAwait(false);

        var mountedText = mounted.Length > 0 ? mounted : Localizer.T("Steps.TunnelSetup.MountEmpty");

        throw new DeploymentException(
            Localizer.F("Steps.TunnelSetup.ContainerExited",
                ("container", container),
                ("side", side),
                ("logs", logs.Length > 0 ? ": " + logs : ". " + Localizer.T("Steps.Error.NoLogs")),
                ("dir", _options.ContainerConfigDirectory),
                ("mounted", mountedText),
                ("spec", specPath),
                ("command", ContainerCommand(_tunnel, plan, _options, side))));
    }

    /// <summary>Всё уже так, как надо: контейнер жив, описание и конфиг совпадают.</summary>
    private static bool IsReady(ContainerProbe probe, TunnelSideConfig config, string specHash) =>
        probe.State.IsReady(specHash) && probe.Value("HASH") == config.Hash;

    /// <summary>Внятная ошибка вместо «docker: unknown command» в середине прогона.</summary>
    private static void EnsureCompose(ContainerProbe probe, string title)
    {
        if (probe.Value("COMPOSE") is not null)
            return;

        throw new DeploymentException(
            Localizer.F("Steps.TunnelSetup.ComposeMissing", ("node", title)));
    }

    /// <summary>Состояние стороны одной командой: контейнер, хеш конфига, handshake, compose.</summary>
    private async Task<ContainerProbe> ProbeAsync(
        ContainerRun docker,
        string container,
        TunnelConfigPlan plan,
        TunnelSide side,
        string specPath,
        CancellationToken cancellationToken)
    {
        var config = plan[side];

        return await docker.ProbeWithAsync(container, specPath,
            [
                $"echo HASH=$(sha256sum {RemotePath.Quote(config.Path)} 2>/dev/null | cut -d' ' -f1)",
                ComposeCommand,
                $"echo HS=$(docker exec {RemotePath.Quote(container)} awg show {plan.Interface} " +
                "latest-handshakes 2>/dev/null | awk '{{print $2}}' | sort -nr | head -n1)",
            ], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Версия compose: её отсутствие означает, что поднимать нечем.</summary>
    private const string ComposeCommand = "echo COMPOSE=$(docker compose version --short 2>/dev/null)";

    /// <summary>Последний handshake стороны; 0 — его не было.</summary>
    private static long Handshake(ContainerProbe probe) =>
        long.TryParse(probe.Value("HS"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
            ? seconds
            : 0;

    /// <summary>Ждёт handshake с обеих сторон.</summary>
    private async Task<(bool Ready, long LastA, long LastB)> WaitHandshakeAsync(
        ContainerRun dockerA,
        ContainerRun dockerB,
        string container,
        TunnelConfigPlan plan,
        string specPath,
        CancellationToken cancellationToken)
    {
        long lastA = 0;
        long lastB = 0;

        for (var attempt = 0; attempt < _options.HandshakeAttempts; attempt++)
        {
            var probeA = await ProbeAsync(dockerA, container, plan, TunnelSide.A, specPath, cancellationToken)
                .ConfigureAwait(false);
            var probeB = await ProbeAsync(dockerB, container, plan, TunnelSide.B, specPath, cancellationToken)
                .ConfigureAwait(false);

            lastA = Handshake(probeA);
            lastB = Handshake(probeB);

            if (lastA > 0 && lastB > 0)
                return (true, lastA, lastB);

            await Task.Delay(_options.HandshakeDelay, cancellationToken).ConfigureAwait(false);
        }

        return (false, lastA, lastB);
    }

    /// <summary>
    /// Читает фактический порт интерфейса: <c>awg show &lt;iface&gt; listen-port</c>.
    /// </summary>
    /// <remarks>
    /// Именно это значение отвечает на «слушает ли B нужный порт»: конфиг мог не примениться,
    /// а порт при этом занят эфемерным сокетом — тогда handshake не сойдётся, хотя файлы
    /// на месте и контейнеры запущены.
    /// </remarks>
    private async Task<ushort?> ReadListenPortAsync(
        IRemoteSession session,
        string container,
        TunnelConfigPlan plan,
        CancellationToken cancellationToken)
    {
        var command = $"docker exec {RemotePath.Quote(container)} " +
                      $"awg show {plan.Interface} listen-port 2>/dev/null";

        var result = await Task
            .Run(() => session.Run(command, _options.CommandTimeout), cancellationToken)
            .ConfigureAwait(false);

        return ushort.TryParse(result.TrimmedOutput.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture,
            out var port)
            ? port
            : null;
    }

    /// <summary>
    /// Что видно по пути конфига изнутри контейнера с тем же монтированием.
    /// </summary>
    /// <remarks>
    /// Запускается только при падении: это ещё один короткоживущий контейнер, и в обычном
    /// прогоне он не нужен.
    /// </remarks>
    private async Task<string> InspectMountAsync(
        ContainerRun docker,
        TunnelConfigPlan plan,
        CancellationToken cancellationToken)
    {
        // Спецификация тома цитируется целиком: в ней двоеточие, а путь на узле может
        // содержать пробелы — иначе docker примет хвост за второй аргумент.
        var mount = RemotePath.Quote($"{plan.Directory}:{_options.ContainerConfigDirectory}");

        var command = $"docker run --rm -v {mount} " +
                      $"{RemotePath.Quote(_options.Image)} ls -l {RemotePath.Quote(_options.ContainerConfigDirectory)}";

        var result = await docker
            .TryRunAsync(command, _options.CommandTimeout, cancellationToken)
            .ConfigureAwait(false);

        return result.Success ? result.TrimmedOutput : result.TrimmedError;
    }

    /// <summary>Что именно уехало и как собран контейнер — для карточки шага.</summary>
    private string DefinitionSummary(TunnelConfigPlan plan) =>
        Localizer.F("Steps.TunnelSetup.DefinitionSummary", ("mtu", _tunnel.AmneziaConfig.Mtu), ("port", plan.ListenPort), ("dir", _options.ContainerConfigDirectory));

    /// <summary>Описание контейнера туннеля для compose.</summary>
    /// <remarks>
    /// <para>
    /// Сеть хоста обязательна — иначе интерфейс окажется в сети контейнера, и маршруты узла
    /// через туннель не пойдут. Портов не публикуем: в этом режиме публикация игнорируется.
    /// </para>
    /// <para>
    /// Команда отличается по сторонам: у A она расширяет <c>AllowedIPs</c> пира B, потому что
    /// именно за A стоят клиенты, чей трафик идёт в интернет через туннель.
    /// </para>
    /// </remarks>
    private string ComposeSpec(TunnelConfigPlan plan, string container, TunnelSide side) =>
        ComposeFiles.Spec(new ComposeContainer
        {
            ServiceName = _options.ComposeServiceName,
            Image = _options.Image,
            ContainerName = container,
            Comment = $"# Сгенерировано DoubleHop для интерфейса {plan.Interface} (сторона {side}).",
            NetworkMode = "host",
            CapAdd = ["NET_ADMIN"],
            Volumes = [$"{plan.Directory}:{_options.ContainerConfigDirectory}"],
            TunDevice = _options.TunDevice,
            Command = ContainerCommand(_tunnel, plan, _options, side),
        });

    /// <summary>
    /// Команда внутри контейнера с подставленными путём конфига, интерфейсом и ключом пира.
    /// </summary>
    /// <remarks>
    /// Открыта сборке тестов: главное свойство — сторона A обязана расширить
    /// <c>AllowedIPs</c> пира B, иначе WireGuard выбрасывает пакеты клиентов, адресованные
    /// в интернет (маршрут их уже отправил в туннель, а шифровать нечем).
    /// </remarks>
    internal static string ContainerCommand(
        TunnelViewModels tunnel,
        TunnelConfigPlan plan,
        TunnelStepOptions options,
        TunnelSide side)
    {
        ArgumentNullException.ThrowIfNull(tunnel);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(options);

        var template = side == TunnelSide.B ? options.Command : options.ClientCommand;
        var config = $"{options.ContainerConfigDirectory.TrimEnd('/')}/{plan.Interface}.conf";
        var allowed = $"{Network.HostOf(tunnel.PeerB.Address)}/32,{Consts.Network.AllowedAllIpv4}";

        return template
            .Replace("{interface}", plan.Interface, StringComparison.Ordinal)
            .Replace("{config}", config, StringComparison.Ordinal)
            .Replace("{peer}", tunnel.PeerB.PublicKey.Trim(), StringComparison.Ordinal)
            .Replace("{allowed}", allowed, StringComparison.Ordinal);
    }

    /// <summary>
    /// Имя контейнера туннеля — считается в <see cref="Consts.Markers"/>, в одном месте
    /// с проверкой конфигурации: разойтись они не могут.
    /// </summary>
    private static string ContainerName(string interfaceName) =>
        Consts.Markers.TunnelContainer(interfaceName);

    /// <summary>Порт для карточки: число или прочерк, если прочитать не удалось.</summary>
    private static string Port(ushort? port) =>
        port?.ToString(CultureInfo.InvariantCulture) ?? "?";

    /// <summary>«12 с назад» — время handshake для отчёта.</summary>
    private static string Ago(long unixSeconds)
    {
        if (unixSeconds <= 0)
            return Localizer.T("Steps.TunnelSetup.NoHandshake");

        var age = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(unixSeconds);

        return age.TotalMinutes < 1
            ? Localizer.F("Steps.TunnelSetup.AgoSeconds", ("seconds", Math.Max(0, age.TotalSeconds).ToString("F0")))
            : Localizer.F("Steps.TunnelSetup.AgoMinutes", ("minutes", age.TotalMinutes.ToString("F0")));
    }
}
