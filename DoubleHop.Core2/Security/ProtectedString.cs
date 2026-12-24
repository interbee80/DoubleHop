using System;
using System.Text.Json.Serialization;

namespace DoubleHop.Core2.Security;

/// <summary>
/// Строка, которая в JSON-файле проекта лежит зашифрованной через DPAPI
/// (CryptProtectData, привязка к текущей учётной записи Windows).
/// </summary>
public sealed class ProtectedString
{
    private const string DpapiPrefix = "dpapi:";
    private const string PlainPrefix = "plain:";

    /// <summary>Зашифрованное представление. Именно оно попадает в файл проекта.</summary>
    public string Payload { get; set; } = "";

    [JsonIgnore]
    public bool IsEmpty => string.IsNullOrEmpty(Payload);

    [JsonIgnore]
    public bool IsProtected => Payload.StartsWith(DpapiPrefix, StringComparison.Ordinal);

    public static ProtectedString FromPlain(string? plain) =>
        new() { Payload = SecretBox.Protect(plain ?? "") };

    public string Reveal() => SecretBox.Unprotect(Payload);

    public ProtectedString Clone() => new() { Payload = Payload };

    public override string ToString() => IsEmpty ? "" : "********";
}