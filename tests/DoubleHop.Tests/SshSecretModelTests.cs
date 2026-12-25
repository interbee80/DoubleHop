using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json;
using DoubleHop.Core.Models;
using DoubleHop.Core.Security;
using DoubleHop.Core.Serialization;

namespace DoubleHop.Tests;

/// <summary>
/// Секретное поле в модели: чужой пейлоад не теряется, открытый пароль мигрирует, флаг доступности.
/// </summary>
/// <remarks>
/// Здесь проверяется именно поведение модели, а не формат файла: самое дорогое, что можно
/// сломать, — это затереть секрет, закрытый на другом устройстве, простым сохранением.
/// </remarks>
public sealed class SshSecretModelTests : IDisposable
{
    private static readonly string Foreign = "keychain:" + new string('a', 32);

    public void Dispose() => SecretBox.Reset();

    private static SshAccess Deserialize(string password, string rootPassword = "") =>
        JsonSerializer.Deserialize<SshAccess>(
            $$"""
            {
              "Host": "a.example.com",
              "User": "root",
              "Password": "{{password}}",
              "RootPassword": "{{rootPassword}}",
              "AuthMethod": 0
            }
            """,
            ProjectFile.Options)!;

    private static string Serialize(SshAccess access) => JsonSerializer.Serialize(access, ProjectFile.Options);

    [Fact]
    [Trait("Purpose", "Секрет с другого устройства помечается недоступным, а не превращается в пустой пароль без следа")]
    public void ForeignSecretIsFlaggedUnavailable()
    {
        var access = Deserialize(Foreign, Foreign);

        Check.Equal("", access.Password, "пароль не раскрылся");
        Assert.True(access.IsPasswordUnavailable, "признак недоступности пароля");
        Assert.True(access.IsRootPasswordUnavailable, "признак недоступности пароля root");
    }

    [Fact]
    [Trait("Purpose", "Сохранение без правки не затирает чужой секрет: иначе настольная машина его потеряет")]
    public void SavingWithoutEditingKeepsForeignPayload()
    {
        var access = Deserialize(Foreign);

        var json = Serialize(access);

        Assert.Contains(Foreign, json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Password\": \"\"", json, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Purpose", "После ввода пароля заново пейлоад перезакрывается текущим провайдером, флаг снимается")]
    public void EnteringPasswordReprotectsWithCurrentProvider()
    {
        SecretBox.Use(new VaultSecretBox(new FakeVault(), "keystore"));

        var access = Deserialize(Foreign);
        access.Password = "новый-пароль";

        Assert.False(access.IsPasswordUnavailable, "флаг снят");
        Check.Equal("новый-пароль", access.Password, "значение в памяти");
        Assert.StartsWith("keystore:", access.PasswordPayload, StringComparison.Ordinal);

        var json = Serialize(access);
        Assert.DoesNotContain(Foreign, json, StringComparison.Ordinal);
        Assert.DoesNotContain("новый-пароль", json, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Purpose", "Открытый пароль старого формата читается и сразу перезакрывается — миграция без отдельного шага")]
    public void LegacyPlainPasswordIsMigratedOnLoad()
    {
        var access = Deserialize("старый-пароль");

        Check.Equal("старый-пароль", access.Password, "пароль прочитан");
        Assert.False(access.IsPasswordUnavailable, "он доступен");
        Assert.True(SecretBox.IsProtected(access.PasswordPayload), "пейлоад уже закрыт, а не открыт");
        Assert.DoesNotContain("старый-пароль", Serialize(access), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Purpose", "Пустой пароль не считается недоступным: поле просто не заполнено")]
    public void EmptyPasswordIsNotUnavailable()
    {
        var access = Deserialize("");

        Check.Equal("", access.Password, "пусто");
        Assert.False(access.IsPasswordUnavailable, "это не «недоступен»");
        Check.Equal("", access.PasswordPayload, "пейлоад пуст");
    }

    [Fact]
    [Trait("Purpose", "Правка пароля поднимает события и для пароля, и для sudo-пароля")]
    public void ChangingPasswordRaisesNotifications()
    {
        var access = Deserialize("");
        var raised = new List<string?>();
        access.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        access.Password = "секрет";

        Assert.Contains(nameof(SshAccess.Password), raised);
        Assert.Contains(nameof(SshAccess.IsPasswordUnavailable), raised);
        Assert.Contains(nameof(SshAccess.SudoPassword), raised);
        Check.Equal("секрет", access.SudoPassword, "sudo берёт пароль SSH, если root не задан");
    }

    [Fact]
    [Trait("Purpose", "Недоступный пароль не уходит в SSH как пустая строка незаметно: SudoPassword тоже пуст")]
    public void UnavailableSecretGivesEmptySudoPassword()
    {
        var access = Deserialize(Foreign);

        Check.Equal("", access.SudoPassword, "sudo-пароль пуст, и это видно по флагу");
    }

    /// <summary>Сейф-заглушка: словарь, который играет роль Keystore.</summary>
    private sealed class FakeVault : ISecureVault
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public bool TryGet(string key, out string value) => _values.TryGetValue(key, out value!);

        public void Set(string key, string value) => _values[key] = value;

        public void Remove(string key) => _values.Remove(key);
    }
}
