using System;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment.Docker;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Deployment.Vless;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Ssh;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Steps;

/// <summary>
/// Поднимает VLESS + Reality (Xray) на узле B: образ, конфиг, контейнер и ссылка.
/// </summary>
/// <remarks>
/// <para>
/// Reality обходится без домена и сертификата: сервер притворяется настоящим сайтом,
/// а доступ даёт UUID плюс пара ключей X25519. Поэтому здесь нет ни ACME, ни проброса
/// порта 80 — только публичный порт на A и порт контейнера на B.
/// </para>
/// <para>
/// Ключи Telegram этому сервису не нужны: он не связан с дата-центрами Telegram.
/// </para>
/// </remarks>
public sealed class VlessServiceStep : AbstractPipeStep
{
    private readonly VlessProxyServiceViewModels _service;
    private readonly VpsViewModels _node;
    private readonly ISshSessions _sessions;
    private readonly VlessStepOptions _options;

    public VlessServiceStep(
        VlessProxyServiceViewModels service,
        VpsViewModels node,
        ISshSessions sessions,
        VlessStepOptions? options = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _node = node ?? throw new ArgumentNullException(nameof(node));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _options = options ?? new VlessStepOptions();
    }

    public override string Title => Localizer.F("Steps.VlessService.Title", ("service", _service.Title), ("node", _node.Title));

    /// <summary>Ссылка для клиента: та же, что уходит в шаринг.</summary>
    public string? PublicLink { get; private set; }

    public string? Result { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    /// <summary>Скачивали ли образ в этом прогоне.</summary>
    public bool Pulled { get; private set; }

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        var plan = VlessConfigBuilder.Build(_service, _options.DirectoryRoot);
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

        var spec = VlessConfigBuilder.ComposeSpec(plan, _options.Image, container);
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
                    Localizer.F("Steps.Common.ContainerExited", ("container", container), ("node", _node.Title), ("logs", logs.Length > 0 ? ": " + logs : ". " + Localizer.T("Steps.Error.NoLogs"))) + Localizer.F("Steps.VlessService.ContainerExitedHint", ("config", plan.ConfigPath)));
            }
        }

        // Ссылку собирает модель: она знает и адрес узла A, и параметры Reality.
        PublicLink = string.IsNullOrWhiteSpace(_service.PublicLink) ? null : _service.PublicLink;

        var applied = Localizer.F("Steps.VlessService.Applied", ("containerPort", plan.ContainerPort), ("entryPort", _service.PublicPort), ("dest", plan.Dest), ("sni", string.Join(", ", plan.ServerNames)));

        if (Pulled)
            applied += Localizer.T("Steps.Common.ImagePulled");

        if (filesUpdated)
            applied += Localizer.T("Steps.Common.ConfigUpdated");

        if (recreated)
            applied += Localizer.T("Steps.Common.ContainerRecreated");

        Result = Localizer.F("Steps.VlessService.Result", ("node", _node.Title), ("applied", applied));
    }
}
