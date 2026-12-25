using System;
using System.Text.Json.Serialization;

namespace DoubleHop.Core.Security;

/// <summary>
/// Строка, которая в JSON-файле проекта лежит закрытой провайдером платформы
/// (<see cref="SecretBox"/>: DPAPI на Windows, Keychain/Keystore на мобильных).
/// </summary>
/// <remarks>
/// <para>
/// В файл попадает только <see cref="Payload"/> — пейлоад вида <c>схема:данные</c>.
/// Схему выбирает провайдер, поэтому проект, сохранённый на Windows, на телефоне
/// откроется, но секрет придётся ввести заново: чужой блоб не расшифровывается.
/// </para>
/// <para>
/// Для интерфейса есть <see cref="TryReveal"/>: он не бросает исключение и позволяет
/// показать «введите пароль заново» вместо ошибки загрузки проекта.
/// </para>
/// </remarks>
public sealed class ProtectedString
{
    /// <summary>Закрытое представление. Именно оно попадает в файл проекта.</summary>
    public string Payload { get; set; } = "";

    [JsonIgnore]
    public bool IsEmpty => string.IsNullOrEmpty(Payload);

    /// <summary>Секрет закрыт, а не записан открытым текстом.</summary>
    [JsonIgnore]
    public bool IsProtected => SecretBox.IsProtected(Payload);

    public static ProtectedString FromPlain(string? plain) =>
        new() { Payload = SecretBox.Protect(plain) };

    /// <summary>
    /// Раскрывает секрет, если это возможно на текущей платформе.
    /// </summary>
    /// <remarks>
    /// <c>false</c> — пейлоад закрыт провайдером другой платформы или секрет недоступен
    /// (например, запись удалена из Keychain). Тогда интерфейс должен попросить ввести значение.
    /// </remarks>
    public bool TryReveal(out string plain) => SecretBox.TryUnprotect(Payload, out plain);

    public string Reveal() => SecretBox.Unprotect(Payload);

    public ProtectedString Clone() => new() { Payload = Payload };

    public override string ToString() => IsEmpty ? "" : "********";
}
