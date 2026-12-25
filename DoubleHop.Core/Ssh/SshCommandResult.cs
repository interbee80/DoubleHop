using System;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Ssh;

/// <summary>
/// Итог выполнения команды на узле: код возврата, оба потока вывода и время работы.
/// </summary>
/// <remarks>
/// Шаги разворачивания пишут это в журнал целиком: по <see cref="Error"/> и
/// <see cref="ExitCode"/> видно, чем именно кончилась команда, а <see cref="Duration"/>
/// показывает, не висит ли узел на таймаутах.
/// </remarks>
public sealed record SshCommandResult(
    string Command,
    int ExitCode,
    string Output,
    string Error,
    TimeSpan Duration)
{
    /// <summary>Команда завершилась успешно (код 0).</summary>
    public bool Success => ExitCode == 0;

    /// <summary>Строка для журнала: команда, код и время; при ошибке — ещё и хвост stderr.</summary>
    public string Describe()
    {
        var summary = Localizer.F("Steps.Command.Summary", ("command", Command), ("code", ExitCode), ("ms", Duration.TotalMilliseconds.ToString("F0")));

        if (Success || string.IsNullOrWhiteSpace(Error))
            return summary;

        return summary + Environment.NewLine + Trim(Error);
    }

    /// <summary>Вывод без лишних пустых строк по краям.</summary>
    public string TrimmedOutput => Output.Trim();

    /// <summary>Ошибки без лишних пустых строк по краям.</summary>
    public string TrimmedError => Error.Trim();

    /// <summary>Хвост stderr: целиком в журнал не пишем даже при падении.</summary>
    private static string Trim(string text)
    {
        const int limit = 2000;

        var trimmed = text.Trim();
        return trimmed.Length <= limit ? trimmed : "…" + trimmed[^limit..];
    }
}
