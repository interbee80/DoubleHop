using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Models;
using DoubleHop.Core.Ssh;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Steps;

/// <summary>
/// Пропускает клиентский трафик AWG-сервисов через туннель: маршрут на A, NAT и пересылка на B.
/// </summary>
/// <remarks>
/// <para>
/// На <b>A</b> клиентские подсети уходят в интерфейс туннеля, но не «как весь трафик узла»:
/// правило policy-routing выбирает маршрут только для пакетов из этих подсетей. Иначе
/// служебный трафик самого A (обновления, DNS, наши же SSH-сессии) тоже ушёл бы в туннель.
/// </para>
/// <para>
/// На <b>B</b> — <c>MASQUERADE</c> для тех же подсетей в интерфейс, через который узел
/// выходит в интернет. NAT именно там: клиенты должны видеть интернет с адреса B,
/// а B должен уметь ответить в клиентскую подсеть через туннель (это разрешает
/// <c>AllowedIPs</c> в конфиге туннеля).
/// </para>
/// <para>
/// <b>Пересылка разрешается в ufw отдельно.</b> Сами по себе ни <c>ip_forward</c>, ни NAT
/// не помогают: ufw ставит политику <c>DEFAULT_FORWARD_POLICY="DROP"</c>, и пакеты
/// «клиент → туннель» и «туннель → интернет» молча выбрасываются на цепочке FORWARD.
/// Поэтому на обеих сторонах добавляется <c>ufw route allow from &lt;клиентская подсеть&gt;</c>:
/// правило узкое (только наши клиенты), идемпотентное и переживает перезагрузку —
/// в отличие от ручных <c>iptables -I FORWARD</c>, которые снимаются первым же
/// <c>ufw reload</c>.
/// </para>
/// <para>
/// Шаг идемпотентный: правила маршрутизации перекладываются, NAT проверяется через
/// <c>iptables -C</c> перед добавлением, а ufw сам пропускает повторы.
/// </para>
/// </remarks>
public sealed class TunnelRoutingStep : AbstractPipeStep
{
    private readonly TunnelViewModels _tunnel;
    private readonly IReadOnlyList<string> _clientSubnets;
    private readonly ISshSessions _sessions;
    private readonly TunnelRoutingStepOptions _options;

    public TunnelRoutingStep(
        TunnelViewModels tunnel,
        IReadOnlyList<string> clientSubnets,
        ISshSessions sessions,
        TunnelRoutingStepOptions? options = null)
    {
        _tunnel = tunnel ?? throw new ArgumentNullException(nameof(tunnel));
        _clientSubnets = clientSubnets ?? throw new ArgumentNullException(nameof(clientSubnets));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _options = options ?? new TunnelRoutingStepOptions();
    }

    public override string Title => Localizer.F("Steps.TunnelRouting.Title", ("tunnel", _tunnel.Title));

    public string? Result { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        if (_clientSubnets.Count == 0)
        {
            Result = "клиентских подсетей нет — маршрутизировать нечего";
            return;
        }

        if (_tunnel.VpsA is null || _tunnel.VpsB is null)
            throw new DeploymentException("у туннеля не заданы стороны: маршрутизировать некуда");

        var tunnelInterface = _tunnel.AmneziaConfig.Interface.Trim();

        var sessionA = await Task.Run(() => _sessions.Session(_tunnel.VpsA!), cancellationToken)
            .ConfigureAwait(false);

        var sessionB = await Task.Run(() => _sessions.Session(_tunnel.VpsB!), cancellationToken)
            .ConfigureAwait(false);

        await RunAsync(sessionA, ClientSideCommand(_clientSubnets, tunnelInterface, _options), _tunnel.VpsA.Title,
            "не удалось завернуть клиентский трафик в туннель", cancellationToken).ConfigureAwait(false);

        await RunAsync(sessionB, ServerSideCommand(_clientSubnets), _tunnel.VpsB.Title,
            "не удалось включить NAT и пересылку для клиентских подсетей", cancellationToken)
            .ConfigureAwait(false);

        Result = $"A: {string.Join(", ", _clientSubnets)} → {tunnelInterface} (пересылка разрешена); " +
                 "B: MASQUERADE в интернет и пересылка для тех же подсетей";
    }

    /// <summary>
    /// Клиентская сторона: форвардинг, правило выбора таблицы, маршрут по умолчанию в туннель
    /// и разрешение пересылки в ufw.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Таблица 100 — своя, чтобы не трогать main. Маршрут по умолчанию в ней отправляет
    /// в туннель всё, что попало под правило, а правило выбирает только клиентские подсети.
    /// MSS-клампинг нужен, потому что MTU туннеля меньше клиентского, и без него крупные
    /// TCP-сегменты молча теряются (симптом — «страница грузится наполовину»).
    /// </para>
    /// <para>
    /// Открыта сборке тестов: важно проверить, что команда разрешает пересылку именно для
    /// клиентских подсетей — без этого ufw дропает трафик на FORWARD.
    /// </para>
    /// </remarks>
    internal static string ClientSideCommand(
        IReadOnlyList<string> clientSubnets,
        string tunnelInterface,
        TunnelRoutingStepOptions options)
    {
        var rules = clientSubnets.Select(subnet =>
            $"ip rule del from {subnet} lookup {options.RouteTable} 2>/dev/null; " +
            $"ip rule add from {subnet} lookup {options.RouteTable} priority {options.RulePriority}");

        return string.Join("; ", new[]
        {
            "sysctl -qw net.ipv4.ip_forward=1",
            string.Join("; ", rules),
            $"ip route replace default dev {RemotePath.Quote(tunnelInterface)} table {options.RouteTable}",
            "iptables -t mangle -C FORWARD -p tcp --tcp-flags SYN,RST SYN -j TCPMSS --clamp-mss-to-pmtu 2>/dev/null || " +
            "iptables -t mangle -A FORWARD -p tcp --tcp-flags SYN,RST SYN -j TCPMSS --clamp-mss-to-pmtu",
            ForwardAllow(clientSubnets),
            "true",
        });
    }

    /// <summary>Выходная сторона: форвардинг, NAT клиентских подсетей в интернет и пересылка.</summary>
    /// <remarks>
    /// Имя внешнего интерфейса не задаём константой: берём из маршрута по умолчанию,
    /// иначе на узле с другим именем (<c>ens3</c>, <c>enp1s0</c>) правило молча легло бы мимо.
    /// </remarks>
    internal static string ServerSideCommand(IReadOnlyList<string> clientSubnets)
    {
        var commands = clientSubnets.Select(subnet =>
            $"iptables -t nat -C POSTROUTING -s {subnet} -o \"$WAN\" -j MASQUERADE 2>/dev/null || " +
            $"iptables -t nat -A POSTROUTING -s {subnet} -o \"$WAN\" -j MASQUERADE");

        return string.Join("; ", new[]
        {
            "sysctl -qw net.ipv4.ip_forward=1",
            "WAN=$(ip route show default | awk '{print $5; exit}')",
            string.Join("; ", commands),
            ForwardAllow(clientSubnets),
            "true",
        });
    }

    /// <summary>
    /// Разрешает пересылку пакетов из клиентских подсетей в ufw.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>ufw route allow</c> кладёт правило в <c>ufw-user-forward</c>, которую ufw проверяет
    /// до политики <c>DROP</c>. Обратный трафик (ответы из интернета, пакеты из туннеля
    /// в клиентскую подсеть) пропускается правилом ufw для <c>ESTABLISHED,RELATED</c>,
    /// поэтому отдельного разрешения на него не нужно.
    /// </para>
    /// <para>
    /// Если ufw на узле нет (шаг брандмауэра отключён), команда просто ничего не делает.
    /// </para>
    /// </remarks>
    private static string ForwardAllow(IReadOnlyList<string> clientSubnets) =>
        string.Join("; ", clientSubnets.Select(subnet =>
            $"command -v ufw >/dev/null 2>&1 && {{ ufw route allow from {RemotePath.Quote(subnet)} " +
            ">/dev/null 2>&1 || true; }"));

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
