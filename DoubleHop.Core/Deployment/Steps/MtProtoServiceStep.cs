using System;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment.Docker;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Deployment.Mtproto;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Ssh;
using DoubleHop.Core.Deployment.Telegram;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Steps;

/// <summary>
/// Поднимает Telegram MTProxy на узле B: образ, файлы, ключи, контейнер и ссылка.
/// </summary>
/// <remarks>
/// <para>
/// Внутри <c>amneziavpn/mtproxy</c> лежит официальный <c>mtproto-proxy</c>. Мы не собираем
/// образ, а монтируем свой <c>start.sh</c> и задаём точку входа в compose: так работает
/// любой образ с бинарём, независимо от того, что в нём прописано.
/// </para>
/// <para>
/// Ключи Telegram приходят значением от <see cref="TelegramKeysStep"/> — того же шага,
/// что кормит веб-прокси на этом узле: файлы одни и те же, второй раз их качать незачем.
/// </para>
/// <para>
/// Публичный порт открыт на узле A, а контейнер слушает порт на B — проброс делает
/// <see cref="PortForwardStep"/>, поэтому здесь только контейнер и ссылка.
/// </para>
/// </remarks>
public sealed class MtProtoServiceStep : AbstractPipeStep
{
    private readonly MtProtoServiceViewModels _service;
    private readonly VpsViewModels _node;
    private readonly TelegramKeysStep _keys;
    private readonly ISshSessions _sessions;
    private readonly MtprotoStepOptions _options;
    private readonly ushort _statsPort;

    /// <param name="statsPort">
    /// Порт статистики mtproto-proxy на этом узле: его раздаёт сборщик пайпа, потому что
    /// в сети узла порт один на все прокси Telegram. 0 — значение по умолчанию из
    /// <see cref="Consts.Network.TelegramStatsPortBase"/>.
    /// </param>
    public MtProtoServiceStep(
        MtProtoServiceViewModels service,
        VpsViewModels node,
        TelegramKeysStep keys,
        ISshSessions sessions,
        MtprotoStepOptions? options = null,
        ushort statsPort = 0)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _node = node ?? throw new ArgumentNullException(nameof(node));
        _keys = keys ?? throw new ArgumentNullException(nameof(keys));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _options = options ?? new MtprotoStepOptions();
        _statsPort = statsPort > 0 ? statsPort : Consts.Network.TelegramStatsPortBase;
    }

    public override string Title => Localizer.F("Steps.MtProtoService.Title", ("service", _service.Title), ("node", _node.Title));

    /// <summary>Ссылка для клиента: та же, что уходит в шаринг.</summary>
    public string? PublicLink { get; private set; }

    public string? Result { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    /// <summary>Скачивали ли образ в этом прогоне.</summary>
    public bool Pulled { get; private set; }

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        var plan = MtprotoConfigBuilder.Build(_service, _options.DirectoryRoot);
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
        var keysUpdated = await WriteKeysAsync(docker, plan, cancellationToken).ConfigureAwait(false);

        var spec = MtprotoConfigBuilder.ComposeSpec(plan, _options.Image, container, PublicAddressOfNode(),
            _statsPort);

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
                    Localizer.F("Steps.Common.ContainerExited", ("container", container), ("node", _node.Title), ("logs", logs.Length > 0 ? ": " + logs : ". " + Localizer.T("Steps.Error.NoLogs"))) + Localizer.F("Steps.MtProtoService.ContainerExitedHint", ("dir", plan.DataDirectory)));
            }
        }

        // Ссылку собирает модель: она знает и адрес узла, и секрет в том виде (dd или ee),
        // в каком он идёт клиенту. Копия в плане разошлась бы при первой же правке формата.
        PublicLink = string.IsNullOrWhiteSpace(_service.PublicLink) ? null : _service.PublicLink;

        var applied = Localizer.F("Steps.MtProtoService.Applied", ("containerPort", plan.ContainerPort), ("entryPort", plan.EntryPort), ("masking", plan.FakeTls ? Localizer.F("Steps.MtProtoService.FakeTls", ("domain", plan.FakeTlsDomain)) : Localizer.T("Steps.MtProtoService.NoMasking")));

        if (plan.AdditionalSecrets.Count > 0)
            applied += Localizer.F("Steps.MtProtoService.AdditionalSecrets", ("count", plan.AdditionalSecrets.Count));

        if (Pulled)
            applied += Localizer.T("Steps.Common.ImagePulled");

        if (filesUpdated || keysUpdated)
            applied += Localizer.T("Steps.Common.ConfigUpdated");

        if (recreated)
            applied += Localizer.T("Steps.Common.ContainerRecreated");

        Result = Localizer.F("Steps.MtProtoService.Result", ("node", _node.Title), ("applied", applied));
    }

    /// <summary>Публичный адрес узла: нужен mtproto-proxy для регистрации за NAT.</summary>
    private string PublicAddressOfNode()
    {
        var address = _node.PublicAddress?.Trim();

        return string.IsNullOrWhiteSpace(address) ? "" : address;
    }

    /// <summary>
    /// Кладёт ключи Telegram в каталог сервиса: там их ждёт <c>start.sh</c>.
    /// </summary>
    /// <returns>true — файлы обновлены.</returns>
    private async Task<bool> WriteKeysAsync(ContainerRun docker, MtprotoPlan plan, CancellationToken cancellationToken)
    {
        var keys = _keys.Keys ?? throw new DeploymentException(
            Localizer.T("Steps.Error.KeysMissing"));

        var secret = await docker
            .WriteIfChangedAsync($"{plan.DataDirectory}/{Consts.Files.ProxySecret}", keys.Secret, cancellationToken)
            .ConfigureAwait(false);

        var config = await docker
            .WriteIfChangedAsync($"{plan.DataDirectory}/{Consts.Files.ProxyConfig}", keys.Config, cancellationToken)
            .ConfigureAwait(false);

        return secret || config;
    }
}
