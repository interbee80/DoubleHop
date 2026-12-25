using System;
using DoubleHop.Core.Security;

namespace DoubleHop.Tests;

/// <summary>
/// Секреты: провайдер по умолчанию, подмена провайдера платформой и «чужой» пейлоад.
/// </summary>
/// <remarks>
/// <see cref="SecretBox"/> — статическое состояние на процесс, поэтому тест, поставивший
/// свой провайдер, обязан вернуть провайдер по умолчанию: иначе следующий тест увидит чужой.
/// </remarks>
public sealed class SecretStorageTests : IDisposable
{
    public void Dispose() => SecretBox.Reset();

    [Fact]
    [Trait("Purpose", "Секрет переживает закрытие и раскрытие тем же провайдером")]
    public void RoundTripsWithDefaultBox()
    {
        var payload = SecretBox.Protect("пароль с пробелом и «кавычками»");

        Assert.True(SecretBox.IsProtected(payload), "секрет должен быть помечен как закрытый");
        Check.Equal("пароль с пробелом и «кавычками»", SecretBox.Unprotect(payload), "раскрытое значение");
    }

    [Fact]
    [Trait("Purpose", "Пустой секрет остаётся пустым: незаполненное поле не превращается в блоб")]
    public void EmptyStaysEmpty()
    {
        Check.Equal("", SecretBox.Protect(null), "null — пустая строка");
        Check.Equal("", SecretBox.Protect(""), "пустая строка остаётся пустой");
        Check.Equal("", SecretBox.Unprotect(""), "пустой пейлоад раскрывается в пустую строку");
        Assert.False(SecretBox.IsProtected(""), "пустой пейлоад не считается закрытым");
    }

    [Fact]
    [Trait("Purpose", "Пейлоад без префикса читается как открытый текст: старые файлы должны открываться")]
    public void LegacyPlainValueIsRead()
    {
        Assert.True(SecretBox.TryUnprotect("старый-пароль", out var plain), "значение без схемы читается");
        Check.Equal("старый-пароль", plain, "старый пароль вернулся как есть");
        Assert.False(SecretBox.IsProtected("старый-пароль"), "открытый текст не считается закрытым");
    }

    [Fact]
    [Trait("Purpose", "Секрет чужой схемы не расшифровывается, но и не роняет загрузку: false вместо исключения")]
    public void ForeignSchemeIsNotDecrypted()
    {
        Assert.False(SecretBox.TryUnprotect("keychain:AAAA", out var plain), "чужая схема не раскрывается");
        Check.Equal("", plain, "значения не получили");

        Assert.Throws<PlatformNotSupportedException>(() => SecretBox.Unprotect("keychain:AAAA"));
    }

    [Fact]
    [Trait("Purpose", "Платформа подставляет свой провайдер: модели сразу пишут его схемой")]
    public void PlatformProviderIsUsedByModels()
    {
        var fake = new FakeSecretBox();
        SecretBox.Use(fake);

        var secret = ProtectedString.FromPlain("секрет");

        Assert.StartsWith("vault:", secret.Payload, StringComparison.Ordinal);
        Assert.True(secret.IsProtected, "пейлоад помечен как закрытый");
        Assert.True(secret.TryReveal(out var plain), "секрет раскрывается своим провайдером");
        Check.Equal("секрет", plain, "раскрытое значение");

        Check.Equal("********", secret.ToString(), "наружу секрет не показывается");
    }

    [Fact]
    [Trait("Purpose", "После сброса снова работает провайдер по умолчанию")]
    public void ResetRestoresDefaultProvider()
    {
        SecretBox.Use(new FakeSecretBox());
        SecretBox.Reset();

        Assert.IsType<DpapiSecretBox>(SecretBox.Current);
        Check.Equal("after-reset", SecretBox.Unprotect(SecretBox.Protect("after-reset")), "значение пережило сброс");
    }

    [Fact]
    [Trait("Purpose", "Пейлоад, закрытый на другой платформе, не раскрывается и через модель")]
    public void ForeignPayloadInModelFails()
    {
        // Провайдер, который не знает ни одной схемы: имитация телефона с чужим блобом.
        SecretBox.Use(new FakeSecretBox());

        var fromWindows = new ProtectedString { Payload = DpapiSecretBox.DpapiScheme + ":AAAA" };

        Assert.True(fromWindows.IsProtected, "закрыт — да");
        Assert.False(fromWindows.TryReveal(out var plain), "раскрыть нельзя");
        Check.Equal("", plain, "значения не получили");
    }

    /// <summary>Провайдер-заглушка: всё закрывает своей схемой и ничего чужого не понимает.</summary>
    private sealed class FakeSecretBox : ISecretBox
    {
        public string Scheme => "vault";

        public string Protect(string plain) =>
            string.IsNullOrEmpty(plain) ? "" : "vault:" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(plain));

        public bool TryUnprotect(string payload, out string plain)
        {
            plain = "";

            if (string.IsNullOrEmpty(payload))
                return true;

            if (!payload.StartsWith("vault:", StringComparison.Ordinal))
                return false;

            plain = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(payload["vault:".Length..]));
            return true;
        }
    }
}
