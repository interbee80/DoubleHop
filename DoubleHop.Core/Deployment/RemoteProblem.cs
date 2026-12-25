using System;
using DoubleHop.Core.Localization;
using DoubleHop.Core.Ssh;

namespace DoubleHop.Core.Deployment;

/// <summary>
/// Текст ошибки удалённой команды: причина, код возврата и подсказка, если причина узнаваемая.
/// </summary>
/// <remarks>
/// <para>
/// Формат одинаков для всех шагов: «&lt;что делали&gt; на «&lt;узел&gt;» (код N): &lt;вывод&gt;».
/// Каркас фразы и подсказки — из файла языка: в английском интерфейсе шаг должен читаться
/// по-английски, а вывод самой команды остаётся как есть (это текст узла, не наш).
/// </para>
/// <para>
/// Подсказка не заменяет вывод: без исходного текста по одному «освободите место» не понять,
/// на каком шаге и на чём всё встало.
/// </para>
/// </remarks>
public static class RemoteProblem
{
    /// <summary>Текст исключения шага по неуспешной команде.</summary>
    /// <param name="failure">Что пытались сделать: «не удалось склонировать репозиторий».</param>
    /// <param name="node">Заголовок узла для сообщения.</param>
    /// <param name="result">Результат команды: код, вывод и ошибки.</param>
    public static string Describe(string failure, string node, SshCommandResult result)
    {
        var details = string.IsNullOrWhiteSpace(result.TrimmedError)
            ? result.TrimmedOutput
            : result.TrimmedError;

        var message = Localizer.F("Error.Remote.Describe",
            ("failure", failure), ("node", node), ("code", result.ExitCode));

        if (!string.IsNullOrWhiteSpace(details))
            message += ": " + details;

        return Hint(details) is { } hint ? message + " — " + hint : message;
    }

    /// <summary>Подсказка по выводу команды; null — ничего знакомого в выводе нет.</summary>
    public static string? Hint(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
            return null;

        // Порядок значим: место на диске объясняет и «cannot write», и половину прочих кодов.
        // Ищем по выводу команды — он всегда английский, поэтому шаблоны не переводятся.
        if (Contains(output, "No space left on device"))
            return Localizer.T("Error.Remote.Hint.NoSpace");

        if (Contains(output, "Cannot allocate memory")
            || Contains(output, "Out of memory")
            || Contains(output, "Killed"))
            return Localizer.T("Error.Remote.Hint.NoMemory");

        if (Contains(output, "Could not resolve host")
            || Contains(output, "Temporary failure in name resolution")
            || Contains(output, "Failed to connect")
            || Contains(output, "Connection timed out")
            || Contains(output, "Connection refused"))
            return Localizer.T("Error.Remote.Hint.Network");

        if (Contains(output, "Permission denied (publickey")
            || Contains(output, "Authentication failed"))
            return Localizer.T("Error.Remote.Hint.Auth");

        if (Contains(output, "command not found"))
            return Localizer.T("Error.Remote.Hint.CommandMissing");

        return null;
    }

    private static bool Contains(string text, string pattern) =>
        text.Contains(pattern, StringComparison.OrdinalIgnoreCase);
}
