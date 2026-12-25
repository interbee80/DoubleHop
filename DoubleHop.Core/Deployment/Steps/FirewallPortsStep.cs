using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DoubleHop.Core.Enums;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Deployment.Firewall;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Ssh;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Steps;

/// <summary>
/// Открывает в брандмауэре порт туннеля: на сервере B только для адреса клиента A.
/// </summary>
/// <remarks>
/// <para>
/// Правило одно и узкое: <c>ufw allow from &lt;адрес A&gt; to any port &lt;порт&gt; proto udp</c>.
/// Открывать порт «для всех» нельзя: UDP-порт AmneziaWG без ограничения по адресу виден
/// сканерам, а пользоваться им должен только один клиент.
/// </para>
/// <para>
/// Сторона A входящих соединений не принимает — она клиент, — поэтому на ней шаг ничего
/// не открывает: исходящие ufw разрешает по умолчанию.
/// </para>
/// <para>
/// Свои правила шаг помечает комментарием и снимает прежние перед добавлением. Иначе после
/// смены адреса A или порта на узле остались бы старые разрешения, которые никто уже
/// не использует, а окно открыто.
/// </para>
/// </remarks>
public sealed class FirewallPortsStep : AbstractPipeStep
{
    private readonly TunnelViewModels _tunnel;
    private readonly ISshSessions _sessions;
    private readonly FirewallPortsStepOptions _options;

    public FirewallPortsStep(
        TunnelViewModels tunnel,
        IReadOnlyList<AbstractServiceViewModels> services,
        ISshSessions sessions,
        FirewallPortsStepOptions? options = null)
    {
        _tunnel = tunnel ?? throw new ArgumentNullException(nameof(tunnel));
        _services = services ?? [];
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _options = options ?? new FirewallPortsStepOptions();
    }

    /// <summary>Сервисы этого туннеля: их публичные порты открываются на стороне A.</summary>
    private readonly IReadOnlyList<AbstractServiceViewModels> _services;

    public override string Title => Localizer.F("Steps.FirewallPorts.Title", ("tunnel", _tunnel.Title));

    public string? Result { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_tunnel.VpsB is null)
            throw new DeploymentException(Localizer.T("Steps.FirewallPorts.TunnelSideBMissing"));

        var addressOfA = _tunnel.VpsA?.PublicAddress?.Trim();

        if (string.IsNullOrWhiteSpace(addressOfA))
        {
            throw new DeploymentException(
                Localizer.T("Steps.FirewallPorts.PublicAddressMissing"));
        }

        var port = _tunnel.ListenPort;

        if (port == 0)
            throw new DeploymentException(Localizer.T("Steps.FirewallPorts.TunnelPortMissing"));

        var sessionB = await Task.Run(() => _sessions.Session(_tunnel.VpsB!), cancellationToken)
            .ConfigureAwait(false);

        await RunAsync(sessionB, OpenCommand(addressOfA, port), _options.CommandTimeout,
            Localizer.F("Steps.FirewallPorts.OpenPortFailed", ("port", port), ("address", addressOfA)), cancellationToken).ConfigureAwait(false);

        await RunAsync(sessionB, VerifyCommand(addressOfA, port), _options.CommandTimeout,
            Localizer.F("Steps.FirewallPorts.RuleNotAppeared", ("port", port), ("address", addressOfA)), cancellationToken)
            .ConfigureAwait(false);

        // Порты сервисов открываются на A: клиенты приходят именно туда, поэтому правило
        // без ограничения по адресу — иначе с телефона из чужой сети не подключиться.
        var opened = new List<string> { Localizer.F("Steps.FirewallPorts.OpenedB", ("port", port), ("address", addressOfA)) };

        if (_services.Count > 0)
        {
            if (_tunnel.VpsA is null)
                throw new DeploymentException(Localizer.T("Steps.FirewallPorts.TunnelSideAMissing"));

            var sessionA = await Task.Run(() => _sessions.Session(_tunnel.VpsA!), cancellationToken)
                .ConfigureAwait(false);

            foreach (var service in _services.Where(service => service.PublicPort > 0))
            {
                var transport = UfwRules.TransportOf(service.Protocol);

                await RunAsync(sessionA, AllowServiceCommand(service.PublicPort, transport), _options.CommandTimeout,
                    Localizer.F("Steps.FirewallPorts.ServicePortFailed", ("port", service.PublicPort), ("transport", transport), ("service", service.Title)),
                    cancellationToken).ConfigureAwait(false);

                opened.Add($"A: {transport.ToUpperInvariant()} {service.PublicPort} («{service.Title}»)");
            }
        }

        Result = Localizer.T("Steps.FirewallPorts.OpenedPrefix") + string.Join("; ", opened);
    }

    #region Команды

    /// <summary>
    /// Снимает свои прежние правила туннеля и добавляет актуальное.
    /// </summary>
    /// <remarks>
    /// Удаляем по номерам в обратном порядке: номера в <c>ufw status numbered</c> съезжают
    /// после каждого удаления. <c>true</c> в конце — чтобы отсутствие правил не считалось
    /// ошибкой: на первом прогоне снимать нечего.
    /// </remarks>
    private string OpenCommand(string addressOfA, ushort port) =>
        RemoveOldRulesCommand + "; " + AllowCommand(addressOfA, port);

    /// <summary>Номера строк с нашей пометкой, по убыванию, и удаление каждой.</summary>
    private string RemoveOldRulesCommand => UfwRules.RemoveOldRules(_options.RuleComment);

    /// <summary>Правило «порт только с адреса A».</summary>
    private string AllowCommand(string addressOfA, ushort port) =>
        "ufw allow from " + RemotePath.Quote(addressOfA) +
        " to any port " + port.ToString(CultureInfo.InvariantCulture) +
        " proto udp comment " + RemotePath.Quote(_options.RuleComment);

    /// <summary>Проверяет, что правило видно в состоянии брандмауэра.</summary>
    private static string VerifyCommand(string addressOfA, ushort port) =>
        "ufw status 2>/dev/null | grep -F " + RemotePath.Quote($"{port}/udp") +
        " | grep -F " + RemotePath.Quote(addressOfA);

    /// <summary>Порт сервиса на A: клиенты приходят с любых адресов.</summary>
    private string AllowServiceCommand(ushort port, string transport) =>
        UfwRules.AllowPort(port, transport, _options.RuleComment);

    #endregion

    private async Task RunAsync(
        IRemoteSession session,
        string command,
        TimeSpan timeout,
        string failure,
        CancellationToken cancellationToken)
    {
        var result = await Task.Run(() => session.Run(command, timeout), cancellationToken).ConfigureAwait(false);

        if (result.Success)
            return;

        throw new DeploymentException(RemoteProblem.Describe(failure, _tunnel.Title, result));
    }
}
