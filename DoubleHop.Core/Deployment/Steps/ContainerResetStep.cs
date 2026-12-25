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
/// Убирает наши контейнеры на узле до начала разворачивания.
/// </summary>
/// <remarks>
/// <para>
/// Имена контейнеров выводятся из модели — интерфейса туннеля и названий сервисов. Стоит
/// поменять интерфейс, и старое имя больше никто не вспомнит: контейнер останется
/// запущенным. Для AmneziaWG это не просто мусор, а причина отказа: userspace-демон старого
/// контейнера держит <c>/var/run/amneziawg/&lt;iface&gt;.sock</c> и TUN, поэтому новый контейнер
/// поднимает интерфейс «поверх» и handshake не проходит, хотя оба конфига верны.
/// </para>
/// <para>
/// Убираем только свои контейнеры — по общему префиксу. Чужие (базы, чужие сервисы) на узле
/// не трогаем: узел может быть общим, и сносить там что-то без спроса нельзя. Прямые сервисы
/// сюда попадают так же, как туннельные: имя их контейнера начинается с того же префикса,
/// а каталог не важен — контейнер может жить на любом узле проекта.
/// </para>
/// <para>
/// Шаг идемпотентный и дешёвый: если своих контейнеров нет, он просто это сообщает.
/// </para>
/// </remarks>
public sealed class ContainerResetStep : AbstractPipeStep
{
    private readonly VpsViewModels _node;
    private readonly ISshSessions _sessions;
    private readonly ContainerResetStepOptions _options;

    public ContainerResetStep(VpsViewModels node, ISshSessions sessions, ContainerResetStepOptions? options = null)
    {
        _node = node ?? throw new ArgumentNullException(nameof(node));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _options = options ?? new ContainerResetStepOptions();
    }

    public override string Title => Localizer.F("Steps.ContainerReset.Title", ("node", _node.Title));

    /// <summary>Какие контейнеры убраны.</summary>
    public IReadOnlyList<string> Removed { get; private set; } = [];

    public string? Result { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var session = await Task.Run(() => _sessions.Session(_node), cancellationToken).ConfigureAwait(false);

        var result = await Task
            .Run(() => session.Run(ResetCommand(_options), _options.CommandTimeout), cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success)
        {
            throw new DeploymentException(
                RemoteProblem.Describe(Localizer.T("Steps.ContainerReset.RemoveFailed"), _node.Title, result));
        }

        Removed = result.TrimmedOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        Result = (Removed.Count == 0
                     ? Localizer.T("Steps.ContainerReset.NothingToRemove")
                     : Localizer.F("Steps.ContainerReset.Removed",
                         ("count", Removed.Count), ("names", string.Join(", ", Removed)))) +
                 Localizer.T("Steps.ContainerReset.Cleaned");
    }

    /// <summary>
    /// Останавливает и удаляет контейнеры с нашим префиксом, печатая их имена.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ищем и среди запущенных, и среди остановленных (<c>-a</c>): остановленный контейнер
    /// тоже занимает имя и TUN-устройство мог оставить за собой процесс-сирота.
    /// <c>grep '^префикс'</c> — именно с начала имени: фильтр docker ищет подстроку и зацепил бы
    /// чужие контейнеры, в имени которых наш префикс встречается посередине.
    /// </para>
    /// <para>
    /// После удаления контейнеров чистим то, что остаётся от аварийно завершившегося
    /// userspace-демона: сам TUN и его сокет. Без этого новый контейнер падает на
    /// «device or resource busy» и уходит в рестарт-цикл — ровно то, что не лечится
    /// повторным прогоном, если не трогать узел руками.
    /// </para>
    /// <para>
    /// Чистим только интерфейсы, каталоги которых есть в нашем корне AWG
    /// (<see cref="Consts.Paths.Awg"/>): чужие интерфейсы на общем узле не трогаем.
    /// </para>
    /// </remarks>
    internal static string ResetCommand(ContainerResetStepOptions options)
    {
        var cleanup =
            $"for dir in {Consts.Paths.Awg}/*/; do " +
            "[ -d \"$dir\" ] || continue; " +
            "iface=$(basename \"$dir\"); " +
            "ip link show \"$iface\" >/dev/null 2>&1 && ip link del \"$iface\" 2>/dev/null; " +
            "for sock in /var/run/amneziawg/\"$iface\".sock /var/run/wireguard/\"$iface\".sock; do " +
            "[ -e \"$sock\" ] && rm -f \"$sock\"; done; " +
            "done; true";

        return $"for name in $(docker ps -a --format '{{{{.Names}}}}' 2>/dev/null | grep '^{options.Prefix}' || true); do " +
               $"docker rm -f \"$name\" >/dev/null 2>&1 && echo \"$name\"; done; " +
               cleanup;
    }
}
