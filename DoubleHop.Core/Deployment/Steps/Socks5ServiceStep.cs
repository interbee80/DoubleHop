using System;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment.Docker;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Socks5;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Ssh;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Steps;

/// <summary>
/// Поднимает SOCKS5 (3proxy) на узле B: образ, конфиг, контейнер и ссылка.
/// </summary>
/// <remarks>
/// <para>
/// Прокси живёт в контейнере на B в сети узла, поэтому порт слушает сам процесс: правила ufw
/// из <see cref="PortForwardStep"/> продолжают действовать, а снаружи порт виден только
/// с узла A. Клиент приходит на публичный порт узла A.
/// </para>
/// <para>
/// Ключи Telegram этому сервису не нужны: он не связан с дата-центрами Telegram.
/// </para>
/// </remarks>
public sealed class Socks5ServiceStep : AbstractPipeStep
{
    private readonly Sock5ServiceViewModels _service;
    private readonly VpsViewModels _node;
    private readonly ISshSessions _sessions;
    private readonly Socks5StepOptions _options;

    public Socks5ServiceStep(
        Sock5ServiceViewModels service,
        VpsViewModels node,
        ISshSessions sessions,
        Socks5StepOptions? options = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _node = node ?? throw new ArgumentNullException(nameof(node));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _options = options ?? new Socks5StepOptions();
    }

    public override string Title => Localizer.F("Steps.Socks5Service.Title", ("service", _service.Title), ("node", _node.Title));

    /// <summary>Ссылка для клиента: та же, что уходит в шаринг.</summary>
    public string? PublicLink { get; private set; }

    public string? Result { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    /// <summary>Скачивали ли образ в этом прогоне.</summary>
    public bool Pulled { get; private set; }

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        var plan = Socks5ConfigBuilder.Build(_service, _options.DirectoryRoot);
        var container = _service.ContainerName;

        var session = await Task
            .Run(() => _sessions.Session(_node), cancellationToken)
            .ConfigureAwait(false);

        var docker = new ContainerRun(session, _node.Title, _options.CommandTimeout);

        Pulled = await docker.EnsureImageAsync(_options.Image, _options.PullTimeout, cancellationToken)
            .ConfigureAwait(false);

        await docker.RunAsync($"mkdir -p {RemotePath.Quote(plan.DataDirectory)}",
            _options.CommandTimeout, Localizer.T("Steps.Error.DirFailed"), cancellationToken).ConfigureAwait(false);

        var filesUpdated = await docker.WriteFilesAsync(plan.Files, cancellationToken).ConfigureAwait(false);

        var spec = Socks5ConfigBuilder.ComposeSpec(plan, _options.Image, container);
        var state = await docker.ProbeAsync(container, plan.ComposePath, cancellationToken).ConfigureAwait(false);
        var recreated = false;

        if (!state.IsReady(ContainerRun.Hash(spec)))
        {
            recreated = await docker.ApplyAsync(container, plan.ComposePath, spec, state, cancellationToken)
                .ConfigureAwait(false);

            var after = await docker.ProbeAsync(container, plan.ComposePath, cancellationToken).ConfigureAwait(false);

            if (!after.Running)
            {
                var logs = await docker.ReadLogsAsync(container, cancellationToken).ConfigureAwait(false);

                throw new DeploymentException(
                    Localizer.F("Steps.Socks5Service.ContainerExited", ("container", container), ("node", _node.Title), ("logs", logs.Length > 0 ? ": " + logs : ". " + Localizer.T("Steps.Error.NoLogs"))) + Localizer.F("Steps.Socks5Service.ContainerExitedHint", ("config", plan.ConfigPath)));
            }
        }

        PublicLink = plan.PublicLink;

        var applied = Localizer.F("Steps.Socks5Service.Applied", ("containerPort", plan.ContainerPort), ("entryPort", plan.EntryPort), ("user", plan.User));

        if (Pulled)
            applied += Localizer.T("Steps.Common.ImagePulled");

        if (filesUpdated)
            applied += Localizer.T("Steps.Common.ConfigUpdated");

        if (recreated)
            applied += Localizer.T("Steps.Common.ContainerRecreated");

        Result = Localizer.F("Steps.Socks5Service.Result", ("node", _node.Title), ("applied", applied));
    }
}
