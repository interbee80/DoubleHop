using System;
using System.Text;

namespace DoubleHop.Core2.Security;

/// <summary>base64url без паддинга — в таком виде Xray хранит ключи Reality.</summary>
public static class Base64Url
{
    /// <summary>Кодирует байты в base64url без «=» на конце.</summary>
    public static string Encode(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Разбирает base64url; null — строка битая или не той длины.</summary>
    public static byte[]? TryDecode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var text = value.Trim().Replace('-', '+').Replace('_', '/');
        text = text.PadRight(text.Length + (4 - text.Length % 4) % 4, '=');

        try
        {
            return Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>32-байтовый ключ X25519 в base64url — формат ключей Reality.</summary>
    public static bool IsKey(string? value) => TryDecode(value) is { Length: 32 };
}
