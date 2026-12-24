using System;
using System.Collections.Generic;
using System.Net;
using DoubleHop.Core2.Heplers;
using DoubleHop.Core2.Models.Services;
using DoubleHop.Core2.Security;

namespace DoubleHop.Tests;

/// <summary>Мелкие помощники, на которых держатся имена контейнеров, адреса и ключи.</summary>
/// <remarks>
/// Их ошибки не падают сразу: неверное имя контейнера упрётся в docker, неверный свободный
/// адрес — в конфликт в подсети, битый base64 — в неработающий ключ Reality.
/// </remarks>
public class HelperTests
{
    [Fact]
    [Trait("Purpose", "Slug делает из русского названия имя, которое принимает docker")]
    public void SlugTransliteratesAndSanitizes()
    {
        Check.Equal("telegram-proksi", Slug.From("Телеграм прокси"), "кириллица транслитерируется, пробел — дефис");
        Check.Equal("proxy-1", Slug.From("  Proxy/1  "), "слэш и края нормализуются");
        Check.Equal("awg0", Slug.From("AWG0"), "регистр приводится к нижнему");
        Check.Equal("", Slug.From(null), "null — пустая строка, а не исключение");
        Check.Equal("", Slug.From("   "), "пробелы — пустая строка");
        Check.Equal("", Slug.From("..."), "одни разделители — пустая строка: имя не может начинаться с дефиса");

        // Длина ограничена: длинное имя мешало бы в путях и логах.
        Assert.True(Slug.From(new string('a', 100)).Length <= 40,
            "имя не длиннее 40 символов: " + Slug.From(new string('a', 100)).Length);
    }

    [Fact]
    [Trait("Purpose", "base64url без паддинга — формат ключей Reality: кодирование и разбор парные")]
    public void Base64UrlRoundTrips()
    {
        var raw = X25519.GeneratePrivateKey();
        var encoded = Base64Url.Encode(raw);

        Assert.False(encoded.Contains('='), "паддинг убран");
        Assert.False(encoded.Contains('+'), "алфавит url-safe: нет «+»");
        Assert.False(encoded.Contains('/'), "алфавит url-safe: нет «/»");

        var decoded = Base64Url.TryDecode(encoded);

        Check.NotNull(decoded, "строка должна разбираться обратно");
        Assert.True(decoded!.AsSpan().SequenceEqual(raw), "байты совпадают после круга");

        Assert.True(Base64Url.IsKey(encoded), "32-байтовый ключ распознаётся");
        Assert.False(Base64Url.IsKey(Base64Url.Encode(raw[..16])), "16 байт — не ключ Reality");
        Assert.True(Base64Url.TryDecode("не-base64!") is null, "битая строка — null, а не исключение");
        Assert.True(Base64Url.TryDecode("") is null, "пустая строка — null");
    }

    [Fact]
    [Trait("Purpose", "Разбор CIDR и поиск свободного адреса в подсети")]
    public void IpAllocatorParsesCidrAndFindsFreeAddress()
    {
        Assert.True(IpAllocator.TryParseCidr("10.20.20.1/24", out var ip, out var prefix),
            "корректная запись разбирается");
        Check.Equal(IPAddress.Parse("10.20.20.1"), ip, "адрес из CIDR");
        Check.Equal(24, prefix, "маска из CIDR");

        Assert.False(IpAllocator.TryParseCidr("10.20.20.1", out _, out _), "без маски — не CIDR");
        Assert.False(IpAllocator.TryParseCidr("10.20.20.1/33", out _, out _), "маска вне диапазона — не CIDR");
        Assert.False(IpAllocator.TryParseCidr("не адрес/24", out _, out _), "не разбирается — false");

        Assert.True(IpAllocator.TryGetNetworkAddress(IPAddress.Parse("10.20.20.130"), 25, out var network),
            "адрес сети вычисляется");
        Check.Equal(IPAddress.Parse("10.20.20.128"), network, "адрес сети для /25");

        var occupied = new HashSet<IPAddress> { IPAddress.Parse("10.20.20.1") };
        var free = IpAllocator.GetFreeIp(IPAddress.Parse("10.20.20.0"), 24, occupied);

        Check.Equal(IPAddress.Parse("10.20.20.2"), free, "первый свободный адрес после занятого");
    }

    [Fact]
    [Trait("Purpose", "Ключи Reality: публичный всегда считается из приватного и не бывает мусором")]
    public void VlessKeysAreDerivedFromPrivate()
    {
        var service = new VlessProxyServiceViewModels { Title = "VLESS" };

        Assert.True(Base64Url.IsKey(service.PrivateKey), "новый приватный ключ — 32 байта в base64url");
        Assert.True(Base64Url.IsKey(service.PublicKey), "публичный ключ тоже 32 байта в base64url");
        Check.Equal(VlessProxyServiceViewModels.PublicKeyOf(service.PrivateKey), service.PublicKey,
            "публичный ключ считается из приватного");

        // Битый приватный ключ не должен давать «почти ключ»: пустая строка — понятный сигнал.
        Check.Equal("", VlessProxyServiceViewModels.PublicKeyOf("не ключ"), "мусор на входе — пустой публичный");

        // Перегенерация меняет пару целиком.
        var before = service.PublicKey;
        service.GenerateKeys.Execute(null);

        Assert.True(before != service.PublicKey, "после GenerateKeys публичный ключ другой");
        Check.Equal(VlessProxyServiceViewModels.PublicKeyOf(service.PrivateKey), service.PublicKey,
            "новая пара тоже согласована");
    }
}
