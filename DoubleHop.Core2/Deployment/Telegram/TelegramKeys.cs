using System;
using System.Linq;
using System.Text;

namespace DoubleHop.Core2.Deployment.Telegram;

/// <summary>
/// Внешние ключи Telegram, полученные с узла: <c>proxy-secret</c> и <c>proxy-multi.conf</c>.
/// </summary>
/// <remarks>
/// <para>
/// Хранятся как байты, а не как текст: <c>proxy-secret</c> — двоичный файл, и любой текстовый
/// проход по нему (кодировка, перевод строк) его испортит.
/// </para>
/// <para>
/// Размер ключа не фиксирован: у Telegram сейчас это 128 байт двоичных данных, и он может
/// измениться. Поэтому проверяется не точное число байт, а то, что пришёл двоичный ключ,
/// а не короткая заглушка или печатная страница провайдера.
/// </para>
/// <para>
/// Значение неизменяемое и принадлежит только пайпу: производитель — шаг внешних ключей,
/// потребители — шаги сервисов, которым нужен mtproto-proxy. Живёт до конца прогона
/// и не сериализуется, поэтому в модель проекта не попадает.
/// </para>
/// </remarks>
public sealed record TelegramKeys(byte[] Secret, byte[] Config)
{
    /// <summary>
    /// Сколько байт минимум должен весить ключ. Порог занижен намеренно: он отсекает
    /// обрезанный ответ и «пустышку», а не пытается угадать текущий размер файла.
    /// </summary>
    public const int MinSecretLength = 16;

    /// <summary>Признак строки списка дата-центров в <c>proxy-multi.conf</c>.</summary>
    public const string ConfigMarker = "proxy_for";

    private string? _configText;

    /// <summary>Список дата-центров как текст: нужен для проверки и счётчика.</summary>
    private string ConfigText => _configText ??= Encoding.UTF8.GetString(Config);

    /// <summary>Пришёл двоичный ключ достаточной длины, а не текст вместо него.</summary>
    public bool IsSecretValid => Secret.Length >= MinSecretLength && !IsSecretText;

    /// <summary>
    /// Содержимое ключа целиком печатное — то есть это HTML-страница провайдера или
    /// captive portal, а не двоичный ключ.
    /// </summary>
    public bool IsSecretText => Secret.Length > 0 && Secret.All(value =>
        value is >= 0x20 and <= 0x7E || value is (byte)'\n' or (byte)'\r' or (byte)'\t');

    /// <summary>В списке есть строки дата-центров: файл не пустой и не HTML-заглушка провайдера.</summary>
    public bool IsConfigValid => ConfigText.Contains(ConfigMarker, StringComparison.Ordinal);

    /// <summary>Сколько дата-центров описано в списке.</summary>
    public int DataCenters => ConfigText
        .Split('\n')
        .Count(line => line.TrimStart().StartsWith(ConfigMarker, StringComparison.Ordinal));
}
