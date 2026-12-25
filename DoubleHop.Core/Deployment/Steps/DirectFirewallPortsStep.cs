using System;
using System.Collections.Generic;
using System.Linq;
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
/// Открывает в брандмауэре порты сервисов, развёрнутых напрямую на этом узле.
/// </summary>
/// <remarks>
/// <para>
/// В туннельном режиме публичный порт открыт на узле A, а контейнер живёт на B. В прямом
/// режиме узел один: контейнер слушает порт прямо на нём, и клиент приходит на этот же
/// адрес. Поэтому правило здесь открывает порт «для всех» — клиентский адрес заранее
/// неизвестен, а ограничение по адресу сделало бы сервис недоступным.
/// </para>
/// <para>
/// Шаг общий на узел: правило на каждый сервис — это отдельная команда <c>ufw allow</c>,
/// и в прогоне лучше видеть один шаг «Порты: узел», чем по одному на сервис. Порты,
/// совпавшие у двух сервисов, открываются один раз — конфликт ловит проверка конфигурации.
/// </para>
/// <para>
/// Зависит от <see cref="FirewallStep"/> этого узла: открывать порты имеет смысл только
/// когда брандмауэр уже стоит и включён.
/// </para>
/// </remarks>
public sealed class DirectFirewallPortsStep : AbstractPipeStep
{
    private readonly VpsViewModels _node;
    private readonly IReadOnlyList<AbstractServiceViewModels> _services;
    private readonly IReadOnlyList<(ushort Port, string Transport)> _tunnelPorts;
    private readonly ISshSessions _sessions;
    private readonly FirewallPortsStepOptions _options;

    /// <param name="node">Узел, на котором живут прямые сервисы.</param>
    /// <param name="services">Сервисы, развёрнутые напрямую на этом узле.</param>
    /// <param name="tunnelPorts">
    /// Порты, которые на этом узле открывает туннельный шаг с тем же комментарием правил.
    /// Их уборка старых правил не трогает: комментарий общий, и отличить чужие правила иначе
    /// нечем.
    /// </param>
    /// <param name="sessions">Сессии на узлах пайпа.</param>
    /// <param name="options">Пометка правил и таймаут.</param>
    public DirectFirewallPortsStep(
        VpsViewModels node,
        IReadOnlyList<AbstractServiceViewModels> services,
        IReadOnlyList<(ushort Port, string Transport)> tunnelPorts,
        ISshSessions sessions,
        FirewallPortsStepOptions? options = null)
    {
        _node = node ?? throw new ArgumentNullException(nameof(node));
        _services = services ?? [];
        _tunnelPorts = tunnelPorts ?? [];
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _options = options ?? new FirewallPortsStepOptions();
    }

    public override string Title => Localizer.F("Steps.DirectFirewallPorts.Title", ("node", _node.Title));

    public string? Result { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Порт → транспорт: повторяющиеся порты открываем один раз, но помним, чей он.
        var rules = _services
            .SelectMany(service => service.EntryPorts
                .Where(port => port > 0)
                .Select(port => (Port: port, Transport: UfwRules.TransportOf(service.Protocol), Owner: service.Title)))
            .GroupBy(rule => (rule.Port, rule.Transport))
            .Select(group => group.First())
            .ToArray();

        // Раннего выхода по пустому списку нет: прежние правила всё равно надо снять.
        // Иначе после обнуления порта или удаления всех прямых сервисов узла открытые
        // правила остались бы висеть — у туннельного шага поведение такое же.
        var session = await Task
            .Run(() => _sessions.Session(_node), cancellationToken)
            .ConfigureAwait(false);

        var command = Command(rules.Select(rule => (rule.Port, rule.Transport)), _tunnelPorts, _options);

        var result = await Task
            .Run(() => session.Run(command, _options.CommandTimeout), cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success)
        {
            throw new DeploymentException(RemoteProblem.Describe(
                Localizer.T("Steps.DirectFirewallPorts.OpenFailed"), _node.Title, result));
        }

        Result = rules.Length == 0
            ? Localizer.T("Steps.DirectFirewallPorts.NothingToOpen")
            : Localizer.T("Steps.DirectFirewallPorts.OpenedPrefix") + string.Join("; ", rules.Select(rule =>
                Localizer.F("Steps.DirectFirewallPorts.Rule",
                    ("transport", rule.Transport.ToUpperInvariant()), ("port", rule.Port), ("owner", rule.Owner))));
    }

    /// <summary>
    /// Команда шага: снять свои прежние правила, убрать хвосты прошлой версии и открыть порты.
    /// </summary>
    /// <remarks>
    /// Открыта сборке тестов (<c>internal</c>): важно проверить главное свойство — прямые
    /// правила помечаются своим комментарием и не снимают правила туннеля на том же узле.
    /// </remarks>
    internal static string Command(
        IEnumerable<(ushort Port, string Transport)> rules,
        IReadOnlyList<(ushort Port, string Transport)> tunnelPorts,
        FirewallPortsStepOptions options)
    {
        var opened = rules.ToArray();

        var commands = new List<string>
        {
            // Свои прежние правила снимаем всегда — даже когда открывать нечего: иначе
            // закрытые порты остались бы открытыми после смены модели.
            UfwRules.RemoveOldRules(options.DirectRuleComment),
        };

        // Одноразовая уборка правил прошлой версии: прямые сервисы помечались туннельным
        // комментарием. Снимаем такие правила, кроме тех, что принадлежат туннелю сейчас.
        var legacy = LegacyCleanupCommand(tunnelPorts, options);

        if (legacy.Length > 0)
            commands.Add(legacy);

        commands.AddRange(opened.Select(rule => UfwRules.AllowPort(rule.Port, rule.Transport, options.DirectRuleComment)));

        // Финального `true` нет: неудачное открытие порта должно ронять шаг, а не оставлять
        // клиента без доступа с отчётом «открыто».
        return string.Join("; ", commands);
    }

    /// <summary>
    /// Снимает правила прошлой версии, помеченные туннельным комментарием и открытые для всех.
    /// </summary>
    /// <remarks>
    /// <para>
    /// До разделения комментариев прямой шаг ставил правила с пометкой «doublehop tunnel».
    /// Если на узле нет туннеля, снимать их больше некому, и порты остались бы открытыми.
    /// </para>
    /// <para>
    /// Условие «Anywhere» отделяет их от адресных правил туннеля, но не от портов его
    /// сервисов на этом узле: у тех тот же комментарий. Поэтому из уборки исключаются порты,
    /// которые туннель открывает сейчас (<paramref name="tunnelPorts"/>), — иначе уборка
    /// сняла бы живое правило туннеля.
    /// </para>
    /// <para>
    /// Порт сравнивается по полю вывода <c>ufw status numbered</c>, а не по подстроке:
    /// поиск подстрокой принял бы правило <c>8080/tcp</c> за <c>80/tcp</c> и удалил чужое.
    /// Поля: <c>$2</c> — номер правила, <c>$3</c> — «порт/протокол».
    /// </para>
    /// </remarks>
    private static string LegacyCleanupCommand(
        IReadOnlyList<(ushort Port, string Transport)> tunnelPorts,
        FirewallPortsStepOptions options)
    {
        var legacyComment = Consts.Markers.FirewallTunnelComment;

        if (string.Equals(legacyComment, options.DirectRuleComment, StringComparison.Ordinal))
            return "";

        var keep = string.Join(" ", tunnelPorts
            .Select(port => $"{port.Port}/{port.Transport}")
            .Distinct(StringComparer.Ordinal));

        // Программа awk одной строкой: разделитель полей — скобки и пробелы вывода ufw,
        // R — порты, которые трогать нельзя.
        const string program =
            "'BEGIN{ m=split(keep,K,\" \"); for(i=1;i<=m;i++) R[K[i]]=1 } !($3 in R) { print $2 }'";

        return "for n in $(ufw status numbered 2>/dev/null | grep -F " + RemotePath.Quote(legacyComment) +
               " | grep -F 'Anywhere' | awk -F'[][ ]+' -v keep=" + RemotePath.Quote(keep) +
               " " + program + " | sort -rn); do " +
               "ufw --force delete \"$n\" >/dev/null 2>&1; done";
    }
}
