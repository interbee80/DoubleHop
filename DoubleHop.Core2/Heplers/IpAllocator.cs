using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace DoubleHop.Core2.Heplers;

public static class IpAllocator
{
    // Проверяет, свободен ли IP (не входит в список занятых)
    public static IPAddress? GetFreeIp(IPAddress network, int prefix, HashSet<IPAddress> occupied)
    {
        foreach (var checkIp in Enumerate(network))
        {
            if (TryGetNetworkAddress(checkIp, prefix, out IPAddress checkNetwork) &&
                network.Equals(checkNetwork))
            {
                if (!occupied.Contains(checkIp))
                    return checkIp;
            }
            else
                break;
        }
        return null;
    }

    public static bool TryParseCidr(string cidr, out IPAddress ip, out int prefix)
    {
        ip = null!;
        prefix = 0;

        if (string.IsNullOrWhiteSpace(cidr))
        {
            return false;
        }

        var parts = cidr.Split('/');
        if (parts.Length != 2)
        {
            return false;
        }

        // 1. Валидация IP
        if (!IPAddress.TryParse(parts[0], out ip))
        {
            return false;
        }

        // 2. Валидация prefix — должно быть целое число
        if (!int.TryParse(parts[1], out prefix))
        {
            return false;
        }

        // 3. Диапазон prefix зависит от семейства адресов
        int maxPrefix = ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        if (prefix < 0 || prefix > maxPrefix)
        {
            return false;
        }

        return true;
    }
    
    private static bool TryIncrementInPlace(byte[] bytes)
    {
        for (int i = bytes.Length - 1; i >= 0; i--)
        {
            if (bytes[i] < 0xFF)
            {
                bytes[i]++;
                return true;
            }
            bytes[i] = 0;
        }
        return false;
    }
    
    private static bool TryIncrement(IPAddress ip, out IPAddress result)
    {
        result = null!;
        var bytes = ip.GetAddressBytes();
        if (!TryIncrementInPlace(bytes))
            return false;
        result = new IPAddress(bytes);
        return true;
    }
    
    private static IEnumerable<IPAddress> Enumerate(IPAddress netAddr)
    {
        var nextAddr =  netAddr;
        while (TryIncrement(nextAddr, out nextAddr))
            yield return nextAddr;
    }
   
    public static bool TryGetNetworkAddress(IPAddress ip, int prefix, out IPAddress networkAddress)
    {
        networkAddress = null!;
        int maxPrefix = ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        if (prefix < 0 || prefix > maxPrefix)
            return false;

        var bytes = ip.GetAddressBytes();
        int fullBytes = prefix / 8;          // сколько байт маски полностью 0xFF
        int remainderBits = prefix % 8;      // сколько бит в следующем байте

        var result = new byte[bytes.Length];

        // Полные байты маски
        for (int i = 0; i < fullBytes; i++)
            result[i] = bytes[i];

        // Частичный байт
        if (remainderBits > 0 && fullBytes < bytes.Length)
        {
            byte mask = (byte)(0xFF << (8 - remainderBits));
            result[fullBytes] = (byte)(bytes[fullBytes] & mask);
        }

        // Остальные байты остаются 0
        networkAddress = new IPAddress(result);
        
        return true;
    }

   
}