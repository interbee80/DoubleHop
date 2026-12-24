using System;
using System.Net;
using System.Net.Sockets;

namespace DoubleHop.Core2.Deployment.Validation;

/// <summary>Адрес с маской: «10.20.20.1/24». Умеет отвечать на вопросы про подсеть.</summary>
/// <remarks>
/// Одна и та же арифметика нужна и проверкам конфигурации, и сборщикам конфигов:
/// «одна ли это подсеть», «входит ли адрес в подсеть», «какая у неё нормальная запись».
/// Держать три копии разбора «IP/маска» — верный способ разойтись в поведении.
/// </remarks>
public readonly record struct Network(IPAddress Address, int Prefix)
{
    /// <summary>Максимальная длина маски для семейства адреса.</summary>
    public int MaxPrefix => Address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;

    /// <summary>Подсеть в нормальном виде: «10.20.20.1/24» → «10.20.20.0/24».</summary>
    public string Cidr => $"{MaskedAddress()}/{Prefix}";

    /// <summary>Разбирает «IP/маска»; без маски адрес считается хостом (/32 или /128).</summary>
    public static bool TryParse(string? text, out Network network)
    {
        network = default;

        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        var slash = trimmed.IndexOf('/');

        var addressText = slash < 0 ? trimmed : trimmed[..slash];
        var maskText = slash < 0 ? "" : trimmed[(slash + 1)..];

        if (!IPAddress.TryParse(addressText, out var address))
            return false;

        var maxPrefix = address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;

        var prefix = maskText.Length == 0
            ? maxPrefix
            : int.TryParse(maskText, out var parsed) ? parsed : -1;

        if (prefix < 0 || prefix > maxPrefix)
            return false;

        network = new Network(address, prefix);
        return true;
    }

    /// <summary>Корректна ли запись — без выбрасывания исключений.</summary>
    public static bool IsValid(string? text) => TryParse(text, out _);

    /// <summary>Подсеть в нормальном виде; null — запись некорректна.</summary>
    public static string? CidrOf(string? text) => TryParse(text, out var network) ? network.Cidr : null;

    /// <summary>
    /// Адрес без маски: «10.10.10.2/24» → «10.10.10.2».
    /// </summary>
    /// <remarks>
    /// Нужен там, где Host из конфига идёт в <c>AllowedIPs</c>, в правила iptables или
    /// в DNAT: маска там лишняя, а «10.10.10.2/24:443» — гарантированно неверный адрес.
    /// Некорректная запись возвращается как есть: пусть её ловит проверка конфигурации,
    /// а не тихая подмена на пустую строку.
    /// </remarks>
    public static string HostOf(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return "";

        var trimmed = address.Trim();
        var slash = trimmed.IndexOf('/');

        return slash < 0 ? trimmed : trimmed[..slash];
    }

    /// <summary>Адрес входит в подсеть.</summary>
    public bool Contains(IPAddress address)
    {
        var self = Address.GetAddressBytes();
        var other = address.GetAddressBytes();

        if (self.Length != other.Length)
            return false;

        var fullBytes = Prefix / 8;
        var restBits = Prefix % 8;

        for (var index = 0; index < fullBytes; index++)
        {
            if (self[index] != other[index])
                return false;
        }

        if (restBits == 0)
            return true;

        var mask = (byte)(0xFF << (8 - restBits));
        return (self[fullBytes] & mask) == (other[fullBytes] & mask);
    }

    /// <summary>
    /// Подсети пересекаются: одна вложена в другую или совпадает.
    /// </summary>
    /// <remarks>
    /// Нужно для проверки сервисов: две клиентские подсети на одном узле не должны
    /// перекрываться, иначе маршруты будут спорить за одни и те же адреса.
    /// </remarks>
    public bool Overlaps(Network other)
    {
        if (Address.AddressFamily != other.Address.AddressFamily)
            return false;

        var shorter = Prefix <= other.Prefix ? this : other;
        var longer = Prefix <= other.Prefix ? other : this;

        return shorter.Contains(longer.Address);
    }

    /// <summary>Совпадают ли подсети (без учёта записи адреса хоста).</summary>
    public bool SameSubnet(Network other) =>
        Prefix == other.Prefix && Overlaps(other);

    /// <summary>Адрес с обнулённой хост-частью — нормальная запись подсети.</summary>
    private IPAddress MaskedAddress()
    {
        var bytes = Address.GetAddressBytes();
        var fullBytes = Prefix / 8;
        var restBits = Prefix % 8;

        for (var index = fullBytes + (restBits == 0 ? 0 : 1); index < bytes.Length; index++)
            bytes[index] = 0;

        if (restBits != 0 && fullBytes < bytes.Length)
            bytes[fullBytes] &= (byte)(0xFF << (8 - restBits));

        return new IPAddress(bytes);
    }
}
