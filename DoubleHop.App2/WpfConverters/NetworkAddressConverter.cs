using System;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Windows.Data;

namespace DoubleHop.App2.WpfConverters;

/// <summary>
/// Адрес с префиксом → адрес сети: "10.10.10.1/24" → "10.10.10.0/24".
/// Нужен, чтобы в карточке туннеля показывать маску сети, а не адрес хоста.
/// </summary>
public sealed class NetworkAddressConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string text || string.IsNullOrWhiteSpace(text))
            return null;

        var source = text.Trim();
        var slash = source.IndexOf('/');
        var prefix = 32;

        if (slash < 0)
        {
            // Префикса нет — считаем адрес одиночным хостом (/32).
            return TryNormalize(source, prefix);
        }

        if (!int.TryParse(source[(slash + 1)..], out prefix) || prefix is < 0 or > 32)
            return text;   // непонятный префикс — показываем как есть

        return TryNormalize(source[..slash], prefix) ?? text;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    /// <summary>Обнуляет биты хоста; null — если это не IPv4.</summary>
    private static string? TryNormalize(string addressPart, int prefix)
    {
        if (!IPAddress.TryParse(addressPart.Trim(), out var address) ||
            address.AddressFamily != AddressFamily.InterNetwork)
            return null;

        var mask = prefix == 0 ? 0u : uint.MaxValue << (32 - prefix);
        var bytes = address.GetAddressBytes();
        var host = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
        var network = host & mask;

        return FormattableString.Invariant(
            $"{(network >> 24) & 0xFF}.{(network >> 16) & 0xFF}.{(network >> 8) & 0xFF}.{network & 0xFF}/{prefix}");
    }
}
