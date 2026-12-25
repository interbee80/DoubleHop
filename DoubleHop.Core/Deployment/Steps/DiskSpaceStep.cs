using System;
using System.Collections.Generic;
using System.Globalization;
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
/// Проверка свободного места на узле: разворачивание первым делом упирается в диск.
/// </summary>
/// <remarks>
/// <para>
/// Рабочая копия amnezia-client, рабочая копия amneziawg-go, базовый образ и образ awg
/// вместе занимают несколько гигабайт. На маленьком диске это выясняется уже на середине
/// записи: git валится с «No space left on device», оставляя полузаписанный клон, а образ
/// не собирается. Шаг отвечает на вопрос «хватит ли места» за одну секунду до начала.
/// </para>
/// <para>
/// Ничего не меняет: <c>df</c> по ближайшему существующему каталогу из
/// <see cref="DiskCheckStepOptions.Directory"/>. Порог задаётся в
/// <see cref="DiskCheckStepOptions.RequiredFreeMegabytes"/>, а каталог с той же файловой
/// системой, что и <c>/var/lib/docker</c>, обычно один на весь узел.
/// </para>
/// </remarks>
public sealed class DiskSpaceStep : AbstractPipeStep
{
    private readonly VpsViewModels _node;
    private readonly ISshSessions _sessions;
    private readonly DiskCheckStepOptions _options;

    public DiskSpaceStep(VpsViewModels node, ISshSessions sessions, DiskCheckStepOptions? options = null)
    {
        _node = node ?? throw new ArgumentNullException(nameof(node));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _options = options ?? new DiskCheckStepOptions();
    }

    public override string Title => Localizer.F("Steps.DiskSpace.Title", ("node", _node.Title));

    /// <summary>Итог проверки для карточки: сколько свободно и сколько нужно.</summary>
    public string? Result { get; private set; }

    /// <summary>Свободно на узле, КБ.</summary>
    public long AvailableKilobytes { get; private set; }

    /// <summary>Всего на файловой системе узла, КБ.</summary>
    public long TotalKilobytes { get; private set; }

    /// <summary>Точка монтирования, к которой относится проверяемый каталог.</summary>
    public string? Mount { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var session = await Task.Run(() => _sessions.Session(_node), cancellationToken).ConfigureAwait(false);

        var probe = await Task
            .Run(() => session.Run(ProbeCommand, _options.CommandTimeout), cancellationToken)
            .ConfigureAwait(false);

        if (!probe.Success)
            throw new DeploymentException(
                RemoteProblem.Describe(Localizer.T("Steps.DiskSpace.ProbeFailed"), _node.Title, probe));

        var values = Parse(probe.TrimmedOutput);

        if (!TryReadKilobytes(values, "AVAIL", out var available) ||
            !TryReadKilobytes(values, "TOTAL", out var total))
        {
            throw new DeploymentException(
                Localizer.F("Steps.DiskSpace.ParseFailed", ("node", _node.Title), ("output", probe.TrimmedOutput)));
        }

        AvailableKilobytes = available;
        TotalKilobytes = total;
        Mount = Read(values, "MOUNT") ?? "?";

        var required = _options.RequiredFreeMegabytes * 1024L;

        Result = Localizer.F("Steps.DiskSpace.Result",
            ("available", Human(AvailableKilobytes)),
            ("total", Human(TotalKilobytes)),
            ("mount", Mount),
            ("required", Human(required)));

        if (AvailableKilobytes < required)
        {
            throw new DeploymentException(
                Localizer.F("Steps.DiskSpace.LowSpace",
                    ("node", _node.Title),
                    ("available", Human(AvailableKilobytes)),
                    ("total", Human(TotalKilobytes)),
                    ("mount", Mount),
                    ("required", Human(required))) + FreeSpaceAdvice);
        }
    }

    /// <summary>Что делать с полным диском: команды, которые освобождают место на узле.</summary>
    /// <remarks>
    /// Свойство, а не константа: текст берётся из файла языка в момент отказа, иначе после
    /// смены языка подсказка осталась бы на прежнем.
    /// </remarks>
    private static string FreeSpaceAdvice => Localizer.T("Steps.DiskSpace.Advice");

    /// <summary>
    /// Свободное и общее место по ближайшему существующему каталогу.
    /// </summary>
    /// <remarks>
    /// <c>df</c> по несуществующему пути отвечает ошибкой, а нужен именно он: у <c>/opt</c>
    /// и у корня могут быть разные файловые системы. Поэтому идём вверх по пути до первого
    /// существующего каталога — там и будет та же файловая система, куда пойдёт запись.
    /// </remarks>
    private string ProbeCommand =>
        "target=" + RemotePath.Quote(_options.Directory) + "; " +
        "while [ ! -d \"$target\" ] && [ \"$target\" != \"/\" ]; do target=$(dirname \"$target\"); done; " +
        "df -Pk \"$target\" | awk 'NR==2 {print \"AVAIL=\" $4; print \"TOTAL=\" $2; print \"MOUNT=\" $6}'";

    /// <summary>Читает число килобайт из ответа df.</summary>
    private static bool TryReadKilobytes(IReadOnlyDictionary<string, string> values, string key, out long kilobytes)
    {
        kilobytes = 0;
        var text = Read(values, key);

        return text is not null && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture,
            out kilobytes);
    }

    /// <summary>Килобайты в человеческий вид: на карточке «12,3 ГБ» читается, «12901376» — нет.</summary>
    private static string Human(long kilobytes)
    {
        // Единицы измерения — тоже текст интерфейса: «12,3 ГБ» и «12.3 GB».
        string[] units =
        [
            Localizer.T("Steps.DiskSpace.Unit.KB"),
            Localizer.T("Steps.DiskSpace.Unit.MB"),
            Localizer.T("Steps.DiskSpace.Unit.GB"),
            Localizer.T("Steps.DiskSpace.Unit.TB"),
        ];
        var value = (double)kilobytes;
        var unit = 0;

        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var format = unit == 0 ? "{0:F0} {1}" : "{0:F1} {1}";
        return string.Format(CultureInfo.CurrentCulture, format, value, units[unit]);
    }

    private static Dictionary<string, string> Parse(string output)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = line.IndexOf('=');

            if (separator > 0)
                values[line[..separator]] = line[(separator + 1)..].Trim();
        }

        return values;
    }

    private static string? Read(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
}
