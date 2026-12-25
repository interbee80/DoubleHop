using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Deployment.Validation;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Ssh;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Steps;

/// <summary>
/// Пробрасывает публичный порт сервиса с узла A в контейнер сервиса на узле B.
/// </summary>
/// <remarks>
/// <para>
/// Клиент подключается к A (там публичный порт), а сам прокси живёт на B. Поэтому на A
/// пакеты перенаправляются в туннельный адрес B, а обратный трафик заворачивается в NAT:
/// без этого B ответил бы «из ниоткуда» и соединение не установилось бы.
/// </para>
/// <para>
/// На B порт сервиса открывается только для туннельного адреса A: снаружи он не нужен,
/// туда ходят через A.
/// </para>
/// <para>
/// Правила идемпотентны: перед добавлением проверяем наличие (<c>iptables -C</c>), а свои
/// прежние правила помечаем комментарием и снимаем — иначе смена порта оставляла бы старые.
/// </para>
/// </remarks>
public sealed class PortForwardStep : AbstractPipeStep
{
    private readonly PortForwardServiceViewModels _service;
    private readonly TunnelViewModels _tunnel;
    private readonly IReadOnlyList<PortForwardRule> _rules;
    private readonly ISshSessions _sessions;
    private readonly PortForwardStepOptions _options;

    /// <param name="service">Сервис, чей порт пробрасываем.</param>
    /// <param name="tunnel">Туннель, через который идёт трафик.</param>
    /// <param name="rules">
    /// Что пробрасывать: обычно один порт, но у веб-прокси их два — HTTPS и HTTP
    /// для выдачи сертификата.
    /// </param>
    /// <param name="sessions">Сессии на узлах.</param>
    /// <param name="options">Пометка правил и таймауты.</param>
    public PortForwardStep(
        PortForwardServiceViewModels service,
        TunnelViewModels tunnel,
        IReadOnlyList<PortForwardRule> rules,
        ISshSessions sessions,
        PortForwardStepOptions? options = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _tunnel = tunnel ?? throw new ArgumentNullException(nameof(tunnel));
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _options = options ?? new PortForwardStepOptions();
    }

    public override string Title => Localizer.F("Steps.PortForward.Title", ("service", _service.Title));

    public string? Result { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        if (_tunnel.VpsA is null || _tunnel.VpsB is null)
            throw new DeploymentException("у туннеля не заданы стороны: пробрасывать некуда");

        if (!TryGetAddresses(out var addressOfA, out var addressOfB))
        {
            throw new DeploymentException(
                "у сторон туннеля некорректные адреса: проброс строится по туннельным адресам A и B");
        }

        if (_rules.Count == 0 || _rules.Any(rule => rule.PublicPort == 0 || rule.TargetPort == 0))
            throw new DeploymentException("у сервиса не заданы порты для проброса");

        var sessionA = await Task.Run(() => _sessions.Session(_tunnel.VpsA!), cancellationToken)
            .ConfigureAwait(false);

        var sessionB = await Task.Run(() => _sessions.Session(_tunnel.VpsB!), cancellationToken)
            .ConfigureAwait(false);

        await RunAsync(sessionA, ClientSideCommand(_rules, addressOfB, _tunnel, _options), _tunnel.VpsA.Title,
            "не удалось настроить проброс порта на стороне A", cancellationToken).ConfigureAwait(false);

        await RunAsync(sessionB, ServerSideCommand(_rules, addressOfA, _options), _tunnel.VpsB.Title,
            "не удалось открыть порт сервиса на стороне B", cancellationToken).ConfigureAwait(false);

        var described = string.Join(", ",
            _rules.Select(rule => $"{rule.PublicPort} → {addressOfB}:{rule.TargetPort}"));

        Result = $"A: {described}; B: порты {string.Join(", ", _rules.Select(rule => rule.TargetPort))} " +
                 $"открыты для {addressOfA}";
    }

    /// <summary>Туннельные адреса сторон без масок: по ним идёт проброс.</summary>
    private bool TryGetAddresses(out string addressOfA, out string addressOfB)
    {
        addressOfA = Network.HostOf(_tunnel.PeerA.Address);
        addressOfB = Network.HostOf(_tunnel.PeerB.Address);

        return addressOfA.Length > 0 && addressOfB.Length > 0;
    }

    /// <summary>
    /// Сторона A: перенаправление публичного порта в туннель, NAT обратного трафика
    /// и разрешение пересылки в ufw.
    /// </summary>
    /// <remarks>
    /// <para>
    /// DNAT меняет адрес назначения уже после того, как пакет попал в узел, поэтому дальше
    /// он идёт через FORWARD. <c>DEFAULT_FORWARD_POLICY="DROP"</c> у ufw режет его молча,
    /// и снаружи это выглядит как «порт открыт, а соединение не устанавливается».
    /// </para>
    /// <para>
    /// <b>Правило привязано к входному интерфейсу</b> (<c>-i "$WAN"</c>). Без этого
    /// <c>PREROUTING</c> перехватывает вообще все пакеты с этим портом — в том числе
    /// идущие из туннеля от клиентов AWG. Клиент, открывающий https-сайт, попадал бы
    /// в контейнер прокси и получал <c>ERR_SSL_PROTOCOL_ERROR</c>: ping и DNS при этом
    /// работают, и поломка выглядит как «интернета нет» при живом туннеле.
    /// </para>
    /// <para>
    /// Правило разрешает пересылку только в наш туннель и только к нашему адресу с портом
    /// сервиса, а не «весь форвард»: узел может быть общим.
    /// </para>
    /// </remarks>
    internal static string ClientSideCommand(
        IReadOnlyList<PortForwardRule> rules,
        string addressOfB,
        TunnelViewModels tunnel,
        PortForwardStepOptions options)
    {
        var tunnelInterface = tunnel.AmneziaConfig.Interface.Trim();

        var commands = new List<string>
        {
            "sysctl -qw net.ipv4.ip_forward=1",

            // Имя внешнего интерфейса — из маршрута по умолчанию: по нему приходят клиенты
            // снаружи, и только его пакеты можно перенаправлять в туннель.
            "WAN=$(ip route show default | awk '{print $5; exit}')",

            // Пустой WAN дал бы правило `-i ""` — синтаксическую ошибку вместо «нет WAN».
            "[ -n \"$WAN\" ] || { echo 'нет маршрута по умолчанию: непонятно, чьи пакеты перенаправлять' >&2; exit 1; }",

            RemoveOwnRulesCommand(options),
        };

        foreach (var rule in rules)
        {
            commands.Add(
                $"iptables -t nat -C PREROUTING -i \"$WAN\" -p tcp --dport {rule.PublicPort}" +
                $" -m comment --comment {RemotePath.Quote(options.RuleComment)}" +
                $" -j DNAT --to-destination {addressOfB}:{rule.TargetPort} 2>/dev/null || " +
                $"iptables -t nat -A PREROUTING -i \"$WAN\" -p tcp --dport {rule.PublicPort}" +
                $" -m comment --comment {RemotePath.Quote(options.RuleComment)}" +
                $" -j DNAT --to-destination {addressOfB}:{rule.TargetPort}");

            commands.Add(
                $"iptables -t nat -C POSTROUTING -d {addressOfB} -p tcp --dport {rule.TargetPort}" +
                $" -m comment --comment {RemotePath.Quote(options.RuleComment)} -j MASQUERADE 2>/dev/null || " +
                $"iptables -t nat -A POSTROUTING -d {addressOfB} -p tcp --dport {rule.TargetPort}" +
                $" -m comment --comment {RemotePath.Quote(options.RuleComment)} -j MASQUERADE");

            commands.Add(
                $"command -v ufw >/dev/null 2>&1 && {{ ufw route allow out on " +
                $"{RemotePath.Quote(tunnelInterface)} to {addressOfB} port {rule.TargetPort} proto tcp " +
                ">/dev/null 2>&1 || true; }");
        }

        commands.Add("true");

        return string.Join("; ", commands);
    }

    /// <summary>Сторона B: порт сервиса открыт только для туннельного адреса A.</summary>
    internal static string ServerSideCommand(
        IReadOnlyList<PortForwardRule> rules,
        string addressOfA,
        PortForwardStepOptions options)
    {
        var commands = rules
            .Select(rule =>
                $"ufw allow from {RemotePath.Quote(addressOfA)} to any port {rule.TargetPort} proto tcp" +
                $" comment {RemotePath.Quote(options.RuleComment)} 2>/dev/null")
            .ToList();

        commands.Add("true");

        return string.Join("; ", commands);
    }

    /// <summary>
    /// Снимает свои прежние правила по пометке в комментарии.
    /// </summary>
    /// <remarks>
    /// Номера строк в выводе <c>iptables -L</c> съезжают после каждого удаления, поэтому
    /// удаляем в обратном порядке.
    /// </remarks>
    private static string RemoveOwnRulesCommand(PortForwardStepOptions options) =>
        $"for chain in PREROUTING POSTROUTING; do " +
        $"for n in $(iptables -t nat -L \"$chain\" --line-numbers -n 2>/dev/null | grep -F {RemotePath.Quote(options.RuleComment)} | awk '{{print $1}}' | sort -rn); do " +
        $"iptables -t nat -D \"$chain\" \"$n\" 2>/dev/null; done; done";

    private async Task RunAsync(
        IRemoteSession session,
        string command,
        string node,
        string failure,
        CancellationToken cancellationToken)
    {
        var result = await Task
            .Run(() => session.Run(command, _options.CommandTimeout), cancellationToken)
            .ConfigureAwait(false);

        if (result.Success)
            return;

        throw new DeploymentException(RemoteProblem.Describe(failure, node, result));
    }
}
