using System;
using System.Collections.Generic;
using System.Text.Json;
using DoubleHop.Core.Models;
using DoubleHop.Core.Security;
using DoubleHop.Core.Serialization;

namespace DoubleHop.Tests;

/// <summary>
/// Провайдер секретов для мобильных платформ: в файл уходит имя записи, секрет — в сейф ОС.
/// </summary>
/// <remarks>
/// Роль Keychain/Keystore играет <see cref="FakeVault"/>: так проверяется вся логика
/// пейлоада, недоступная запись и отсутствие утечки — без MAUI и без устройства.
/// </remarks>
public sealed class VaultSecretBoxTests : IDisposable
{
    private readonly FakeVault _vault = new();

    public void Dispose() => SecretBox.Reset();

    private VaultSecretBox Box() => new(_vault, "keystore");

    [Fact]
    [Trait("Purpose", "В файл уходит только имя записи: секрета в пейлоаде нет")]
    public void PayloadContainsNoSecret()
    {
        var payload = Box().Protect("пароль-телефона");

        Assert.StartsWith("keystore:", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("пароль-телефона", payload, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Purpose", "Секрет возвращается из сейфа тем же устройством")]
    public void RoundTripsThroughVault()
    {
        var box = Box();
        var payload = box.Protect("пароль-телефона");

        Assert.True(box.TryUnprotect(payload, out var plain), "секрет раскрывается");
        Check.Equal("пароль-телефона", plain, "раскрытое значение");
    }

    [Fact]
    [Trait("Purpose", "Повторное сохранение не плодит записи: имя зависит от секрета, а не от вызова")]
    public void SameSecretGivesSamePayload()
    {
        var box = Box();

        var first = box.Protect("один-и-тот-же");
        var second = box.Protect("один-и-тот-же");

        Check.Equal(first, second, "пейлоад не меняется между сохранениями");
        Check.Equal(2, _vault.Count, "в сейфе только соль и одна запись");
    }

    [Fact]
    [Trait("Purpose", "Разные секреты дают разные записи")]
    public void DifferentSecretsGiveDifferentPayloads()
    {
        var box = Box();

        Assert.NotEqual(box.Protect("первый"), box.Protect("второй"));
    }

    [Fact]
    [Trait("Purpose", "Соль установки создаётся один раз и переиспользуется")]
    public void SaltIsStableWithinVault()
    {
        var first = Box().Protect("значение");

        // Новый экземпляр провайдера на том же сейфе: соль берётся из него, имя не меняется.
        var second = Box().Protect("значение");

        Check.Equal(first, second, "имя записи не зависит от экземпляра провайдера");
    }

    [Fact]
    [Trait("Purpose", "Соль делает имя записи не простым хешем пароля: без неё догадки проверялись бы по файлу")]
    public void SaltIsNotDerivableFromPayload()
    {
        var box = Box();
        var payload = box.Protect("секрет");
        var id = payload["keystore:".Length..];

        Assert.NotEqual(
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes("секрет")), 0, 16).ToLowerInvariant(),
            id);
    }

    [Fact]
    [Trait("Purpose", "Запись пропала из сейфа — секрет недоступен, и это не исключение")]
    public void MissingVaultEntryIsNotAnError()
    {
        var box = Box();
        var payload = box.Protect("секрет");

        _vault.Clear();

        Assert.False(box.TryUnprotect(payload, out var plain), "секрета нет — false");
        Check.Equal("", plain, "значения не получили");
    }

    [Fact]
    [Trait("Purpose", "Пейлоад чужой схемы не раскрывается")]
    public void ForeignSchemeIsRejected()
    {
        Assert.False(Box().TryUnprotect("dpapi:AAAA", out _), "чужой пейлоад");
    }

    [Fact]
    [Trait("Purpose", "Пустой секрет не создаёт запись в сейфе")]
    public void EmptySecretDoesNotTouchVault()
    {
        var box = Box();

        Check.Equal("", box.Protect(""), "пустой пейлоад");
        Assert.True(box.TryUnprotect("", out var plain), "пустой пейлоад читается");
        Check.Equal("", plain, "пустая строка");
        Check.Equal(0, _vault.Count, "сейф не тронут");
    }

    [Fact]
    [Trait("Purpose", "Недоступный сейф — понятная ошибка сохранения, а не тихая запись пароля открытым текстом")]
    public void UnavailableVaultFailsLoudly()
    {
        _vault.FailOnSet = true;

        var exception = Assert.Throws<SecretStorageException>(() => Box().Protect("секрет"));
        Assert.False(string.IsNullOrWhiteSpace(exception.Message), "у ошибки есть текст для пользователя");
    }

    [Fact]
    [Trait("Purpose", "Через файл проекта: пароля в JSON нет, чтение работает, пока сейф жив")]
    public void WorksThroughProjectFile()
    {
        SecretBox.Use(Box());

        var access = new SshAccess { Host = "a.example.com", Password = "секрет-узла" };
        var json = JsonSerializer.Serialize(access, ProjectFile.Options);

        Assert.DoesNotContain("секрет-узла", json, StringComparison.Ordinal);
        Assert.Contains("keystore:", json, StringComparison.Ordinal);

        var restored = JsonSerializer.Deserialize<SshAccess>(json, ProjectFile.Options)!;
        Check.Equal("секрет-узла", restored.Password, "пароль вернулся из сейфа");
    }

    /// <summary>Сейф-заглушка вместо Keychain/Keystore.</summary>
    private sealed class FakeVault : ISecureVault
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        /// <summary>Сколько записей лежит в сейфе (соль тоже считается).</summary>
        public int Count => _values.Count;

        /// <summary>Сейф отказывает в записи: имитация недоступного хранилища.</summary>
        public bool FailOnSet { get; set; }

        public bool TryGet(string key, out string value) => _values.TryGetValue(key, out value!);

        public void Set(string key, string value)
        {
            if (FailOnSet)
                throw new InvalidOperationException("vault is locked");

            _values[key] = value;
        }

        public void Remove(string key) => _values.Remove(key);

        public void Clear() => _values.Clear();
    }
}
