using System;
using DoubleHop.Core2.Ssh;

namespace DoubleHop.Core2.Deployment;

/// <summary>
/// Текст ошибки удалённой команды: причина, код возврата и подсказка, если причина узнаваемая.
/// </summary>
/// <remarks>
/// <para>
/// Формат одинаков для всех шагов: «&lt;что делали&gt; на «&lt;узел&gt;» (код N): &lt;вывод&gt;».
/// Если в выводе есть знакомая проблема, к сообщению добавляется короткая подсказка —
/// что именно смотреть и чем освобождать.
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

        var message = $"{failure} на «{node}» (код {result.ExitCode})" +
                      (string.IsNullOrWhiteSpace(details) ? "" : $": {details}");

        return Hint(details) is { } hint ? message + " — " + hint : message;
    }

    /// <summary>Подсказка по выводу команды; null — ничего знакомого в выводе нет.</summary>
    public static string? Hint(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
            return null;

        // Порядок значим: место на диске объясняет и «cannot write», и половину прочих кодов.
        if (Contains(output, "No space left on device"))
            return "на узле кончилось место: освободите диск и запустите шаг снова " +
                   "(df -h, du -sh /var/lib/docker, docker system prune -af, " +
                   "apt-get clean, journalctl --vacuum-size=100M)";

        if (Contains(output, "Cannot allocate memory")
            || Contains(output, "Out of memory")
            || Contains(output, "Killed"))
            return "на узле не хватает памяти: закройте лишние процессы или возьмите сервер крупнее";

        if (Contains(output, "Could not resolve host")
            || Contains(output, "Temporary failure in name resolution")
            || Contains(output, "Failed to connect")
            || Contains(output, "Connection timed out")
            || Contains(output, "Connection refused"))
            return "узел не доходит до внешнего адреса: проверьте DNS и исходящие соединения";

        if (Contains(output, "Permission denied (publickey")
            || Contains(output, "Authentication failed"))
            return "узел не пустил по SSH: проверьте пользователя и ключ в настройках узла";

        if (Contains(output, "command not found"))
            return "на узле нет нужной команды: шаг рассчитан на другой дистрибутив";

        return null;
    }

    private static bool Contains(string text, string pattern) =>
        text.Contains(pattern, StringComparison.OrdinalIgnoreCase);
}
