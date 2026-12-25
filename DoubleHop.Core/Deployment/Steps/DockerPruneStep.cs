using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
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
/// Чистит docker на узле: висячие образы и кэш сборки, чтобы не забивать диск VPS.
/// </summary>
/// <remarks>
/// <para>
/// Шаг идёт <b>после</b> запуска контейнеров: до этого собранный образ не нужен ни одному
/// контейнеру, и <c>docker image prune -a</c> снёс бы именно его. По той же причине
/// по умолчанию чистится только то, что заведомо безопасно:
/// </para>
/// <list type="bullet">
/// <item><c>docker image prune -f</c> — образы без тега: после пересборки тег переезжает
/// на новый образ, а старый остаётся «висячим»;</item>
/// <item><c>docker builder prune -f</c> — кэш сборки, обычно самый большой кусок диска.</item>
/// </list>
/// <para>
/// Удаление всех неиспользуемых образов (<see cref="PruneStepOptions.PruneUnusedTagged"/>)
/// выключено: под него попадёт базовый образ amneziawg-go, и следующая сборка начнётся
/// с загрузки базового. Включайте осознанно.
/// </para>
/// </remarks>
public sealed class DockerPruneStep : AbstractPipeStep
{
    private readonly VpsViewModels _node;
    private readonly ISshSessions _sessions;
    private readonly PruneStepOptions _options;

    public DockerPruneStep(VpsViewModels node, ISshSessions sessions, PruneStepOptions? options = null)
    {
        _node = node ?? throw new ArgumentNullException(nameof(node));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _options = options ?? new PruneStepOptions();
    }

    public override string Title => Localizer.F("Steps.DockerPrune.Title", ("node", _node.Title));

    /// <summary>Что сделано: «удалено висячих 3, кэш 1.2GB».</summary>
    public string? Result { get; private set; }

    /// <summary>Сколько освободилось, как это напечатал docker («1.234GB»); null — ничего.</summary>
    public string? Reclaimed { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        var session = await Task.Run(() => _sessions.Session(_node), cancellationToken).ConfigureAwait(false);

        var before = await ProbeAsync(session, cancellationToken).ConfigureAwait(false);

        if (before.IsClean(_options.PruneBuildCache))
        {
            Result = before.Images == 0
                ? Localizer.T("Steps.DockerPrune.NothingToPrune")
                : Localizer.F("Steps.DockerPrune.NoDangling", ("count", before.Images));

            return;
        }

        var reclaimed = new List<string>();

        // Висячие образы: остатки пересборок с переехавшим тегом.
        var images = await RunAsync(session, ImagesPruneCommand, _options.CommandTimeout,
            Localizer.T("Steps.DockerPrune.ImagesFailed"), cancellationToken).ConfigureAwait(false);

        var imagesReclaimed = ReadReclaimed(images);
        if (imagesReclaimed is not null)
            reclaimed.Add(imagesReclaimed);

        if (_options.PruneBuildCache)
        {
            var cache = await RunAsync(session, BuilderPruneCommand, _options.CommandTimeout,
                Localizer.T("Steps.DockerPrune.CacheFailed"), cancellationToken).ConfigureAwait(false);

            var cacheReclaimed = ReadReclaimed(cache);
            if (cacheReclaimed is not null)
                reclaimed.Add(cacheReclaimed);
        }

        Reclaimed = reclaimed.Count == 0 ? null : string.Join(" + ", reclaimed);

        var after = await ProbeAsync(session, cancellationToken).ConfigureAwait(false);

        // Docker может ответить «0B»: чистка прошла, но удалять было нечего —
        // так и пишем, чтобы это не выглядело как освобождённое место.
        Result = Reclaimed is null
            ? Localizer.F("Steps.DockerPrune.NoSpaceFreed", ("count", after.Images))
            : Localizer.F("Steps.DockerPrune.Freed", ("freed", Reclaimed), ("count", after.Images));
    }

    #region Команды

    /// <summary>
    /// Чистка образов. По умолчанию только висячие; с <c>-a</c> — всё, что не используется
    /// контейнерами (включая базовый образ).
    /// </summary>
    private string ImagesPruneCommand => _options.PruneUnusedTagged
        ? "docker image prune -a -f"
        : "docker image prune -f";

    /// <summary>Кэш сборки: после нескольких пересборок это самая тяжёлая часть.</summary>
    private const string BuilderPruneCommand = "docker builder prune -f";

    #endregion

    /// <summary>Считает образы и «висячие» образы — по ним решается, нужна ли чистка.</summary>
    private async Task<PruneState> ProbeAsync(IRemoteSession session, CancellationToken cancellationToken)
    {
        var command = string.Join("; ",
            "echo TOTAL=$(docker image ls -q 2>/dev/null | wc -l)",
            "echo DANGLING=$(docker image ls -f dangling=true -q 2>/dev/null | wc -l)");

        var result = await Task
            .Run(() => session.Run(command, _options.CommandTimeout), cancellationToken)
            .ConfigureAwait(false);

        var values = Parse(result.TrimmedOutput);

        return new PruneState(
            Images: Number(values, "TOTAL"),
            Dangling: Number(values, "DANGLING"));
    }

    /// <summary>docker печатает «Total reclaimed space: 1.2GB» — берём это как отчёт.</summary>
    private static string? ReadReclaimed(string output)
    {
        var match = Regex.Match(output, @"reclaimed space:\s*(?<size>[^\r\n]+)", RegexOptions.IgnoreCase);

        if (!match.Success)
            return null;

        var size = match.Groups["size"].Value.Trim();

        // «0B» — это не «освободили», а «нечего было»: не выдаём за результат.
        return size.Length == 0 || size.Equals("0B", StringComparison.OrdinalIgnoreCase) ? null : size;
    }

    /// <summary>Выполняет команду и возвращает вывод; неуспешный код — исключение с причиной.</summary>
    private async Task<string> RunAsync(
        IRemoteSession session,
        string command,
        TimeSpan timeout,
        string failure,
        CancellationToken cancellationToken)
    {
        var result = await Task.Run(() => session.Run(command, timeout), cancellationToken).ConfigureAwait(false);

        if (result.Success)
            return result.TrimmedOutput;

        throw new DeploymentException(RemoteProblem.Describe(failure, _node.Title, result));
    }

    private static Dictionary<string, string> Parse(string output)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = line.IndexOf('=');
            if (separator <= 0)
                continue;

            values[line[..separator]] = line[(separator + 1)..].Trim();
        }

        return values;
    }

    private static int Number(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) &&
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            ? number
            : 0;
}
