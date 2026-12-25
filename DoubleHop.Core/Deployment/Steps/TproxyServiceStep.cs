using System;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment.Docker;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Deployment.Tproxy;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Ssh;
using DoubleHop.Core.Deployment.Telegram;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Steps;

/// <summary>
/// Поднимает Telegram WebProxy (tproxy) на узле B: образ, файлы данных, контейнер и ссылка.
/// </summary>
/// <remarks>
/// <para>
/// В образе <c>amneziavpn/tproxy</c> уже есть всё нужное: mtproto-proxy, tproxy-server и
/// Caddy. Мы не собираем образ, а подкладываем свой <c>start.sh</c> монтированием — тот,
/// что в образе, только «висит» и ждёт настройки.
/// </para>
/// <para>
/// Ключи Telegram (<c>proxy-secret</c>, <c>proxy-multi.conf</c>) приходят значением от
/// <see cref="TelegramKeysStep"/>: тот добывает их каскадом (рабочая машина → узел B → узел A)
/// и проверяет содержимое. Здесь они только записываются в каталог сервиса — там их ждёт
/// <c>start.sh</c>.
/// </para>
/// <para>
/// Проброс портов 443 и 80 с узла A — отдельный шаг: клиенты приходят на A, а сюда трафик
/// доезжает по туннелю.
/// </para>
/// </remarks>
public sealed class TproxyServiceStep : AbstractPipeStep
{
    private readonly TgWebProxyServiceViewModels _service;
    private readonly VpsViewModels _node;
    private readonly TelegramKeysStep _keys;
    private readonly ISshSessions _sessions;
    private readonly TproxyStepOptions _options;

    /// <summary>Порт статистики mtproto-proxy на этом узле (его раздаёт сборщик пайпа).</summary>
    private readonly ushort _statsPort;

    /// <param name="statsPort">
    /// Порт статистики mtproto-proxy на этом узле: его раздаёт сборщик пайпа, потому что
    /// в сети узла порт один на все прокси Telegram. 0 — значение по умолчанию из
    /// <see cref="Consts.Network.TelegramStatsPortBase"/>.
    /// </param>
    public TproxyServiceStep(
        TgWebProxyServiceViewModels service,
        VpsViewModels node,
        TelegramKeysStep keys,
        ISshSessions sessions,
        TproxyStepOptions? options = null,
        ushort statsPort = 0)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _node = node ?? throw new ArgumentNullException(nameof(node));
        _keys = keys ?? throw new ArgumentNullException(nameof(keys));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _options = options ?? new TproxyStepOptions();
        _statsPort = statsPort > 0 ? statsPort : Consts.Network.TelegramStatsPortBase;
    }

    public override string Title => Localizer.F("Steps.TproxyService.Title", ("service", _service.Title), ("node", _node.Title));

    /// <summary>Ссылка для клиента: та же, что уходит в шаринг.</summary>
    public string? PublicLink { get; private set; }

    public string? Result { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    /// <summary>Скачивали ли образ в этом прогоне.</summary>
    public bool Pulled { get; private set; }

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        var plan = TproxyConfigBuilder.Build(_service, _options.DirectoryRoot, _statsPort);
        var container = _service.ContainerName;

        var session = await Task
            .Run(() => _sessions.Session(_node), cancellationToken)
            .ConfigureAwait(false);

        var docker = new ContainerRun(session, _node.Title, _options.CommandTimeout);

        Pulled = await docker.EnsureImageAsync(_options.Image, _options.PullTimeout, cancellationToken)
            .ConfigureAwait(false);

        await docker.RunAsync(
            $"mkdir -p {RemotePath.Quote(plan.DataDirectory)} {RemotePath.Quote($"{plan.DataDirectory}/site")}",
            _options.CommandTimeout, Localizer.T("Steps.Error.DirFailed"), cancellationToken).ConfigureAwait(false);

        // Файлы конфигурации пишем, только когда содержимое отличается: их немного,
        // а расхождение с моделью — самая частая причина «почему не так, как настроено».
        var filesUpdated = await docker.WriteFilesAsync(plan.Files, cancellationToken).ConfigureAwait(false);
        var keysUpdated = await WriteKeysAsync(docker, plan, cancellationToken).ConfigureAwait(false);

        var spec = TproxyConfigBuilder.ComposeSpec(plan, _options.Image, container, PublicAddressOfNode());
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
                    Localizer.F("Steps.Common.ContainerExited", ("container", container), ("node", _node.Title), ("logs", logs.Length > 0 ? ": " + logs : ". " + Localizer.T("Steps.Error.NoLogs"))) + Localizer.F("Steps.TproxyService.ContainerExitedHint", ("dir", plan.DataDirectory)));
            }
        }

        // Ссылку собирает модель: она знает и домен, и секрет в том виде, в каком он идёт
        // клиенту. Копия в плане разошлась бы с ней при первой же правке формата ссылки.
        PublicLink = string.IsNullOrWhiteSpace(_service.PublicLink) ? null : _service.PublicLink;

        // Прямой режим портов не пробрасывает: контейнер в сети узла слушает 443 и 80 сам,
        // и это единственные порты, которые видит клиент (и проверка домена).
        var applied = plan.Direct
            ? Localizer.F("Steps.TproxyService.AppliedDirect",
                ("hostname", plan.Hostname), ("httpsPort", plan.HttpsPort), ("httpPort", plan.HttpPort))
            : Localizer.F("Steps.TproxyService.AppliedTunnel",
                ("hostname", plan.Hostname),
                ("httpsPort", plan.HttpsPort), ("httpsTargetPort", plan.HttpsTargetPort),
                ("httpPort", plan.HttpPort), ("httpTargetPort", plan.HttpTargetPort));

        if (Pulled)
            applied += Localizer.T("Steps.Common.ImagePulled");

        if (filesUpdated || keysUpdated)
            applied += Localizer.T("Steps.Common.ConfigUpdated");

        if (recreated)
            applied += Localizer.T("Steps.Common.ContainerRecreated");

        Result = Localizer.F("Steps.TproxyService.Result", ("node", _node.Title), ("applied", applied));
    }

    /// <summary>Публичный адрес узла: нужен mtproto-proxy для регистрации за NAT.</summary>
    private string PublicAddressOfNode()
    {
        var address = _node.PublicAddress?.Trim();

        return string.IsNullOrWhiteSpace(address) ? "" : address;
    }

    /// <summary>
    /// Записывает ключи Telegram в каталог сервиса: там их ждёт <c>start.sh</c>.
    /// </summary>
    /// <returns>true — файлы обновлены.</returns>
    /// <remarks>
    /// Ключи приходят значением от <see cref="TelegramKeysStep"/>, а не скачиваются здесь:
    /// источник у них один на узел и один на пайп. <c>proxy-secret</c> двоичный, поэтому
    /// пишется как файл, а не текстом.
    /// </remarks>
    private async Task<bool> WriteKeysAsync(
        ContainerRun docker,
        TproxyPlan plan,
        CancellationToken cancellationToken)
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
