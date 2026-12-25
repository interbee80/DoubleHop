using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment.Awg;
using DoubleHop.Core.Deployment.Docker;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Ssh;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Steps;

/// <summary>
/// Поднимает AWG-сервис на узле A: интерфейс, на который подключаются клиенты.
/// </summary>
/// <remarks>
/// <para>
/// Шаг делает ровно одно: каталог интерфейса, конфиг, файл compose и контейнер. Трафик
/// клиентов в туннель заворачивает отдельный шаг маршрутизации — здесь не место правилам
/// iptables, иначе причину «не работает» пришлось бы искать в двух местах.
/// </para>
/// <para>
/// Контейнер устроен так же, как у туннеля: сеть хоста, <c>NET_ADMIN</c>, TUN и
/// <c>awg-quick up</c> по смонтированному конфигу. Механика (образ, файлы, состояние,
/// запуск) — общая, из <see cref="ContainerRun"/>.
/// </para>
/// </remarks>
public sealed class AwgServiceStep : AbstractPipeStep
{
    private readonly AmneziaAwgServiceViewModels _service;
    private readonly VpsViewModels _node;
    private readonly ISshSessions _sessions;
    private readonly AwgContainerStepOptions _options;

    public AwgServiceStep(
        AmneziaAwgServiceViewModels service,
        VpsViewModels node,
        ISshSessions sessions,
        AwgContainerStepOptions? options = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _node = node ?? throw new ArgumentNullException(nameof(node));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _options = options ?? new AwgContainerStepOptions();
    }

    public override string Title => Localizer.F("Steps.AwgService.Title", ("service", _service.Title), ("node", _node.Title));

    /// <summary>Интерфейс сервиса на узле.</summary>
    public string? Interface { get; private set; }

    /// <summary>Клиентская подсеть сервиса: её получает туннель и маршрут на A.</summary>
    public string? Subnet { get; private set; }

    /// <summary>Сколько пиров попало в конфиг.</summary>
    public int Peers { get; private set; }

    public string? Result { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        var config = AwgServiceConfigBuilder.Build(_service, _options.DirectoryRoot);

        Interface = config.Interface;
        Subnet = config.Subnet;
        Peers = _service.Peers.Count;

        var session = await Task
            .Run(() => _sessions.Session(_node), cancellationToken)
            .ConfigureAwait(false);

        var docker = new ContainerRun(session, _node.Title, _options.CommandTimeout);

        var container = _service.ContainerName;
        var specPath = ComposeFiles.SpecPath(config.Directory);
        var spec = ComposeSpec(config, container);
        var specHash = ContainerRun.Hash(spec);

        var probe = await docker
            .ProbeWithAsync(container, specPath, [HashCommand(config.Path), ComposeCommand], cancellationToken)
            .ConfigureAwait(false);

        EnsureCompose(probe);

        await docker.RunAsync($"mkdir -p {RemotePath.Quote(config.Directory)}", _options.CommandTimeout,
            Localizer.T("Steps.Error.DirFailed"), cancellationToken).ConfigureAwait(false);

        var configUpdated = await docker
            .WriteIfChangedAsync(config.Path, Encoding.UTF8.GetBytes(config.Content), cancellationToken)
            .ConfigureAwait(false);

        var recreated = false;

        if (!IsReady(probe, config.Hash, specHash))
        {
            recreated = await docker.ApplyAsync(container, specPath, spec, probe.State, cancellationToken)
                .ConfigureAwait(false);

            var after = await docker
                .ProbeAsync(container, specPath, cancellationToken)
                .ConfigureAwait(false);

            if (!after.Running)
            {
                var logs = await docker.ReadLogsAsync(container, cancellationToken).ConfigureAwait(false);

                throw new DeploymentException(
                    Localizer.F("Steps.AwgService.ContainerExited", ("container", container), ("node", _node.Title), ("logs", logs.Length > 0 ? ": " + logs : ". " + Localizer.T("Steps.Error.NoLogs"))) + Localizer.F("Steps.AwgService.ContainerExitedHint", ("spec", specPath), ("config", config.Path)));
            }
        }

        var applied = Localizer.Plural("Steps.AwgService.Peers", _service.Peers.Count, ("port", _service.PublicPort), ("mtu", _service.AmneziaConfig.Mtu));

        if (configUpdated)
            applied += Localizer.T("Steps.Common.ConfigUpdated");

        if (recreated)
            applied += Localizer.T("Steps.Common.ContainerRecreated");

        Result = Localizer.F("Steps.AwgService.Result", ("interface", config.Interface), ("node", _node.Title), ("subnet", config.Subnet), ("applied", applied));
    }

    /// <summary>Всё уже так, как надо: контейнер жив, описание и конфиг совпадают.</summary>
    private static bool IsReady(ContainerProbe probe, string configHash, string specHash) =>
        probe.State.IsReady(specHash) && probe.Value("HASH") == configHash;

    /// <summary>Внятная ошибка вместо «docker: unknown command» в середине прогона.</summary>
    private void EnsureCompose(ContainerProbe probe)
    {
        if (probe.Value("COMPOSE") is null)
        {
            throw new DeploymentException(
                Localizer.F("Steps.AwgService.ComposeMissing", ("node", _node.Title)));
        }
    }

    /// <summary>Хеш конфига на узле — тем же способом, что и у остальных сервисов.</summary>
    private static string HashCommand(string path) =>
        $"echo HASH=$(sha256sum {RemotePath.Quote(path)} 2>/dev/null | cut -d' ' -f1)";

    /// <summary>Версия compose: её отсутствие означает, что поднимать нечем.</summary>
    private const string ComposeCommand = "echo COMPOSE=$(docker compose version --short 2>/dev/null)";

    /// <summary>Описание контейнера сервиса для compose.</summary>
    /// <remarks>
    /// Журнал с ротацией: <c>awg-quick</c> пишет ошибки поднятия интерфейса только в stdout,
    /// и без журнала шаг не смог бы объяснить, почему контейнер завершился.
    /// </remarks>
    private string ComposeSpec(AwgServiceConfig config, string container) =>
        ComposeFiles.Spec(new ComposeContainer
        {
            ServiceName = "service",
            Image = _options.Image,
            ContainerName = container,
            NetworkMode = "host",
            CapAdd = ["NET_ADMIN"],
            Volumes = [$"{config.Directory}:{_options.ContainerConfigDirectory}"],
            TunDevice = _options.TunDevice,
            Command = _options.Command
                .Replace("{interface}", config.Interface, StringComparison.Ordinal)
                .Replace("{config}", config.ContainerConfigPath, StringComparison.Ordinal),
            Logging = ComposeLogging.Rotated,
        });
}
