using System;
using System.Security.Cryptography;
using System.Text;

namespace DoubleHop.Core2.Deployment.Format;

/// <summary>
/// SHA-256 в нижнем hex — ровно так же, как печатает <c>sha256sum</c> на узле.
/// </summary>
/// <remarks>
/// Сравнение «что в модели» с «что на узле» идёт по этому хешу: у него одна и та же запись
/// в конфигах, в пробах состояния и в файлах compose, поэтому расхождение формата
/// показывалось бы как «файл каждый раз новый». Один метод на все случаи.
/// </remarks>
internal static class HashText
{
    /// <summary>Хеш текста в UTF-8.</summary>
    public static string Sha256Hex(string text) => Sha256Hex(Encoding.UTF8.GetBytes(text));

    /// <summary>Хеш содержимого: так сравниваются двоичные файлы (ключи Telegram).</summary>
    public static string Sha256Hex(byte[] content) =>
        Convert.ToHexStringLower(SHA256.HashData(content));
}
