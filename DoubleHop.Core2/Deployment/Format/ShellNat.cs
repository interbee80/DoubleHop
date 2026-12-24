using System.Text;

namespace DoubleHop.Core2.Deployment.Format;

/// <summary>
/// Куски shell, общие для скриптов запуска прокси Telegram: определение внешнего адреса.
/// </summary>
/// <remarks>
/// <para>
/// <c>mtproto-proxy</c> регистрируется в Telegram только когда знает свой внешний адрес:
/// за NAT он передаёт пару «внутренний:внешний» аргументом <c>--nat-info</c>. Адрес приходит
/// переменной окружения из compose, но её может не быть — у узла не заполнен публичный адрес.
/// Тогда оригинальные скрипты Amnezia спрашивают адрес у внешних сервисов, и мы делаем так же:
/// иначе прокси молча не регистрируется, а сервис при этом выглядит поднятым.
/// </para>
/// <para>
/// Функция одна на оба скрипта: две копии разошлись бы при первой же правке — например при
/// смене списка сервисов.
/// </para>
/// </remarks>
internal static class ShellNat
{
    /// <summary>
    /// Функция <c>detect_external_ip</c>: внешний адрес по трём сервисам, первый удачный ответ.
    /// </summary>
    /// <remarks>
    /// <c>curl</c> в образе может отсутствовать (тогда функция просто ничего не вернёт) —
    /// это не ошибка: без адреса скрипт работает как раньше, без <c>--nat-info</c>.
    /// Ответ сервиса приходит с переводом строки, поэтому его обрезаем и проверяем формат:
    /// на пустом или ошибочном ответе прокси упал бы на разборе адреса.
    /// </remarks>
    public static string DetectExternalIp { get; } = BuildDetectExternalIp();

    private static string BuildDetectExternalIp()
    {
        var builder = new StringBuilder();

        builder.AppendLine("is_ipv4() { echo \"$1\" | grep -qE '^[0-9]{1,3}(\\.[0-9]{1,3}){3}$'; }");
        builder.AppendLine();
        builder.AppendLine("detect_external_ip() {");
        builder.AppendLine("    command -v curl >/dev/null 2>&1 || return 1");
        builder.AppendLine("    for _url in https://api.ipify.org https://ifconfig.me https://icanhazip.com; do");
        builder.AppendLine("        _ip=$(curl -4fsS --max-time 5 \"$_url\" 2>/dev/null | tr -d ' \\r\\n')");
        builder.AppendLine("        if is_ipv4 \"$_ip\"; then echo \"$_ip\"; return 0; fi");
        builder.AppendLine("    done");
        builder.AppendLine("    return 1");
        builder.Append("}");

        return builder.ToString();
    }
}
