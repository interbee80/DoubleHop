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
/// Выводит клиентский трафик AWG-сервиса в интернет на том же узле, где стоит его контейнер.
/// </summary>
/// <remarks>
/// <para>
/// Это выходная половина <see cref="TunnelRoutingStep"/>, но без туннеля: узел один, поэтому
/// нужны только включённый форвардинг, разрешение форварда из интерфейса сервиса в WAN и
/// <c>MASQUERADE</c> для клиентской подсети. Правило выбора таблицы и маршрут по умолчанию
/// в отдельной таблице здесь не нужны: пакеты из интерфейса сервиса и так уходят в WAN по
/// main-таблице, а служебный трафик узла под эти правила не попадает.
/// </para>
/// <para>
/// Почему не «просто NAT»: <c>FirewallStep</c> включает ufw, у которого форвард по умолчанию
/// запрещён. Без разрешающего правила пакеты клиентов доходят до узла и дальше не идут —
/// снаружи это выглядит как «подключился, но интернета нет». Штатный пайп Amnezia по этой же
/// причине открывает форвард явно, только у себя внутри контейнера.
/// </para>
/// <para>
/// Имя внешнего интерфейса берётся из маршрута по умолчанию: на VPS встречается
/// <c>eth0</c>, <c>ens3</c>, <c>enp1s0</c>, и захардкоженное имя молча легло бы мимо.
/// </para>
/// </remarks>
public sealed class DirectRoutingStep : AbstractPipeStep
{
    private readonly VpsViewModels _node;
    private readonly string _interface;
    private readonly IReadOnlyList<string> _clientSubnets;
    private readonly ISshSessions _sessions;
    private readonly DirectRoutingStepOptions _options;

    /// <param name="node">Узел, на котором стоит контейнер сервиса.</param>
    /// <param name="interface">Интерфейс сервиса на этом узле (например <c>awg1</c>).</param>
    /// <param name="clientSubnets">Клиентские подсети сервиса: именно им нужен выход в интернет.</param>
    /// <param name="sessions">Сессии на узлах пайпа.</param>
    /// <param name="options">Таймауты команд.</param>
    public DirectRoutingStep(
        VpsViewModels node,
        string @interface,
        IReadOnlyList<string> clientSubnets,
        ISshSessions sessions,
        DirectRoutingStepOptions? options = null)
    {
        _node = node ?? throw new ArgumentNullException(nameof(node));
        _interface = @interface?.Trim() ?? "";
        _clientSubnets = clientSubnets ?? throw new ArgumentNullException(nameof(clientSubnets));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _options = options ?? new DirectRoutingStepOptions();
    }

    public override string Title => Localizer.F("Steps.DirectRouting.Title", ("node", _node.Title), ("interface", _interface));

    public string? Result { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        if (_clientSubnets.Count == 0)
        {
            Result = "клиентских подсетей нет — маршрутизировать нечего";
            return;
        }

        if (_interface.Length == 0)
        {
            throw new DeploymentException(
                $"у сервиса на узле «{_node.Title}» не задан интерфейс: " +
                "правила форварда и NAT привязывать не к чему");
        }

        var session = await Task
            .Run(() => _sessions.Session(_node), cancellationToken)
            .ConfigureAwait(false);

        var result = await Task
            .Run(() => session.Run(Command(_interface, _clientSubnets), _options.CommandTimeout), cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success)
        {
            throw new DeploymentException(RemoteProblem.Describe(
                "не удалось включить NAT для клиентских подсетей", _node.Title, result));
        }

        Result = $"{string.Join(", ", _clientSubnets)} → MASQUERADE в WAN ({_interface})";
    }

    /// <summary>
    /// Команда шага: форвардинг, разрешение форварда в WAN и NAT клиентских подсетей.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Открыта сборке тестов (<c>internal</c>): текст команды — такой же контракт, как состав
    /// файлов у сборщиков конфигов, и проверять его дешевле, чем ловить на узле.
    /// </para>
    /// <para>
    /// Разрешение форварда делается одним из двух способов, потому что узлы бывают с ufw и без:
    /// при включённом ufw — <c>ufw route allow</c> (повторный вызов для тех же интерфейсов ничего
    /// не добавляет), иначе — <c>iptables -C || -I</c> по каждой подсети плюс разрешение
    /// <c>ESTABLISHED,RELATED</c> для обратного трафика.
    /// </para>
    /// </remarks>
    internal static string Command(string @interface, IReadOnlyList<string> clientSubnets)
    {
        var iface = RemotePath.Quote(@interface);

        var iptablesForward = string.Join("; ", clientSubnets.Select(subnet =>
            $"iptables -C FORWARD -i {iface} -o \"$WAN\" -s {subnet} -j ACCEPT 2>/dev/null || " +
            $"iptables -I FORWARD -i {iface} -o \"$WAN\" -s {subnet} -j ACCEPT"));

        // Подсеть в правиле ufw тоже указывается: без неё разрешение было бы шире, чем в
        // iptables-варианте, и поведение зависело бы от наличия ufw на узле.
        var ufwForward = string.Join("; ", clientSubnets.Select(subnet =>
            $"ufw route allow from {subnet} in on {iface} out on \"$WAN\""));

        var forward =
            $"if command -v ufw >/dev/null 2>&1 && ufw status 2>/dev/null | grep -q '^Status: active'; then " +
            $"{ufwForward}; " +
            $"else {iptablesForward}; " +
            "iptables -C FORWARD -m state --state ESTABLISHED,RELATED -j ACCEPT 2>/dev/null || " +
            "iptables -I FORWARD -m state --state ESTABLISHED,RELATED -j ACCEPT; fi";

        var masquerade = string.Join("; ", clientSubnets.Select(subnet =>
            $"iptables -t nat -C POSTROUTING -s {subnet} -o \"$WAN\" -j MASQUERADE 2>/dev/null || " +
            $"iptables -t nat -A POSTROUTING -s {subnet} -o \"$WAN\" -j MASQUERADE"));

        // Финального `true` нет намеренно: любая неудача (нет маршрута, не сработал ufw,
        // iptables отказал) должна ронять шаг, а не оставлять клиентов без интернета с
        // отчётом «маршрутизация включена».
        return string.Join("; ", new[]
        {
            // Форвардинг включаем явно: на узле без Docker он может быть выключен.
            "sysctl -qw net.ipv4.ip_forward=1",

            // Имя WAN не константа: берём интерфейс маршрута по умолчанию.
            "WAN=$(ip route show default | awk '{print $5; exit}')",

            // Пустой WAN сделал бы правило с `-o ""` — это не «нет NAT», а синтаксическая
            // ошибка, которую легко не заметить в потоке правил.
            "[ -n \"$WAN\" ] || { echo 'нет маршрута по умолчанию: некуда делать NAT' >&2; exit 1; }",

            forward,

            // NAT: клиенты видят интернет с адреса этого же узла.
            masquerade,
        });
    }
}
