using System;
using System.Text.Json;
using DoubleHop.Core.Models;
using DoubleHop.Core.Security;
using DoubleHop.Core.Serialization;

namespace DoubleHop.Tests;

/// <summary>
/// Пароли SSH в файле проекта: закрыты, читаются обратно и совместимы со старым форматом.
/// </summary>
/// <remarks>
/// <para>
/// Защита стоит на границе сериализации, поэтому проверяется именно JSON: в памяти пароль
/// остаётся открытой строкой, и тест «значение вернулось» сам по себе ничего не доказывает.
/// </para>
/// <para>
/// <see cref="SecretBox"/> — статическое состояние, поэтому тест, поставивший свой провайдер,
/// обязан вернуть провайдер по умолчанию.
/// </para>
/// </remarks>
public sealed class SshSecretSerializationTests : IDisposable
{
    public void Dispose() => SecretBox.Reset();

    private static SshAccess Access(string password, string rootPassword = "") => new()
    {
        Host = "a.example.com",
        Port = 2222,
        User = "root",
        Password = password,
        RootPassword = rootPassword,
    };

    private static string Serialize(SshAccess access) => JsonSerializer.Serialize(access, ProjectFile.Options);

    private static SshAccess Deserialize(string json) =>
        JsonSerializer.Deserialize<SshAccess>(json, ProjectFile.Options)!;

    [Fact]
    [Trait("Purpose", "Пароль не попадает в файл открытым текстом: в JSON лежит закрытый пейлоад")]
    public void PasswordIsNotWrittenInPlainText()
    {
        var json = Serialize(Access("очень-секретный-пароль"));

        Assert.DoesNotContain("очень-секретный-пароль", json, StringComparison.Ordinal);
        Assert.Contains(DpapiSecretBox.DpapiScheme + ":", json, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Purpose", "Закрытый пароль читается обратно тем же провайдером")]
    public void PasswordSurvivesRoundTrip()
    {
        var restored = Deserialize(Serialize(Access("пароль", "корневой")));

        Check.Equal("пароль", restored.Password, "пароль SSH");
        Check.Equal("корневой", restored.RootPassword, "пароль root для sudo");
        Check.Equal("a.example.com", restored.Host, "остальные поля не тронуты");
    }

    [Fact]
    [Trait("Purpose", "Пустой пароль остаётся пустым: незаполненное поле не превращается в блоб")]
    public void EmptyPasswordStaysEmpty()
    {
        var json = Serialize(Access(""));

        Assert.Contains("\"Password\": \"\"", json, StringComparison.Ordinal);
        Check.Equal("", Deserialize(json).Password, "пустой пароль");
    }

    [Fact]
    [Trait("Purpose", "Файл старого формата с открытым паролем открывается: иначе проекты перестали бы работать")]
    public void LegacyPlainPasswordStillLoads()
    {
        var json = """
            {
              "Host": "old.example.com",
              "User": "root",
              "Password": "старый-пароль",
              "RootPassword": "",
              "AuthMethod": 0
            }
            """;

        var access = Deserialize(json);

        Check.Equal("старый-пароль", access.Password, "значение без префикса читается как есть");
    }

    [Fact]
    [Trait("Purpose", "Секрет с другого устройства не роняет загрузку: пароль пустой, проект открывается")]
    public void ForeignPayloadLoadsEmptyAndDoesNotThrow()
    {
        var json = """
            {
              "Host": "phone.example.com",
              "User": "root",
              "Password": "keychain:AAAA",
              "RootPassword": "",
              "AuthMethod": 0
            }
            """;

        var access = Deserialize(json);

        Check.Equal("", access.Password, "чужой пейлоад не раскрывается — пароль пуст");
        Check.Equal("phone.example.com", access.Host, "остальной проект загрузился");
    }

    [Fact]
    [Trait("Purpose", "Провайдер платформы участвует в файле: проект MAUI пишет свою схему и читает её")]
    public void PlatformProviderIsReflectedInFile()
    {
        SecretBox.Use(new VaultSecretBox());

        var json = Serialize(Access("пароль-телефона"));
        Assert.DoesNotContain("пароль-телефона", json, StringComparison.Ordinal);
        Assert.Contains("vault:", json, StringComparison.Ordinal);

        Check.Equal("пароль-телефона", Deserialize(json).Password, "телефон читает свой пейлоад");

        // А настольный провайдер такой файл не раскроет — и не должен падать.
        SecretBox.Reset();
        Check.Equal("", Deserialize(json).Password, "чужая схема даёт пустой пароль");
    }

    /// <summary>Провайдер-заглушка вместо Keychain/Keystore: схема <c>vault</c>.</summary>
    private sealed class VaultSecretBox : ISecretBox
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
