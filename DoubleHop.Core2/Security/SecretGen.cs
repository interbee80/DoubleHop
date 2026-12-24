using System;
using System.Security.Cryptography;

namespace DoubleHop.Core2.Security;

/// <summary>Генераторы секретов для протоколов.</summary>
public static class SecretGen
{
    public static string Hex(int bytes) => Convert.ToHexString(RandomNumberGenerator.GetBytes(bytes)).ToLowerInvariant();

    /// <summary>Случайный ключ в base64: так WireGuard/AmneziaWG хранит <c>PresharedKey</c>.</summary>
    public static string Key(int bytes = 32) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes));

    private const string Alphabet = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string AlphaNum(int length)
    {
        var buffer = new char[length];
        for (var i = 0; i < length; i++)
            buffer[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return new string(buffer);
    }

    public static int Range(int minInclusive, int maxInclusive)
    {
        if (maxInclusive <= minInclusive)
            return minInclusive;

        return RandomNumberGenerator.GetInt32(minInclusive, maxInclusive);
    }
}
