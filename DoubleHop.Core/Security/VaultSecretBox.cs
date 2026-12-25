using System;
using System.Security.Cryptography;
using System.Text;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Security;

/// <summary>
/// Провайдер для платформ с защищённым хранилищем: в файл пишется только имя записи.
/// </summary>
/// <remarks>
/// <para>
/// Мобильные хранилища (Keychain, Keystore) — это не шифр, а сейф с ключами: значение кладётся
/// под именем и забирается по нему. Поэтому в файл проекта уезжает <c>схема:имя</c>, а сам пароль
/// остаётся в сейфе устройства. Побочный эффект полезный: файл проекта, уехавший на другое
/// устройство или в чужой git, секрета не содержит вовсе.
/// </para>
/// <para>
/// Имя записи — <c>SHA-256</c> от секрета с солью установки, а не случайный GUID. Так одно и то же
/// значение не плодит записи при каждом сохранении проекта (сохранение вызывается на каждый
/// <c>Save</c>). Соль хранится в том же сейфе и создаётся один раз: без неё имя стало бы простым
/// хешем пароля, по которому можно проверять догадки, имея на руках файл проекта.
/// </para>
/// <para>
/// Если запись из сейфа пропала (пользователь удалил приложение, сменил устройство),
/// <see cref="TryUnprotect"/> отвечает <c>false</c> — интерфейс должен попросить пароль заново.
/// </para>
/// </remarks>
public sealed class VaultSecretBox : ISecretBox
{
    /// <summary>Имя записи с солью установки внутри защищённого хранилища.</summary>
    private const string SaltKey = "doublehop.secret.salt";

    /// <summary>Сколько байт хеша берётся в имя записи: 16 байт — 32 символа hex.</summary>
    private const int IdBytes = 16;

    private readonly ISecureVault _vault;

    private string? _salt;

    /// <param name="vault">Хранилище платформы (в MAUI — обёртка над <c>SecureStorage</c>).</param>
    /// <param name="scheme">Схема пейлоада: <c>keychain</c>, <c>keystore</c> — по платформе.</param>
    public VaultSecretBox(ISecureVault vault, string scheme)
    {
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);

        _vault = vault;
        Scheme = scheme;
    }

    public string Scheme { get; }

    public string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain))
            return "";

        var id = IdOf(plain);

        try
        {
            _vault.Set(id, plain);
        }
        catch (Exception exception) when (exception is not SecretStorageException)
        {
            // Молча записать пароль открытым текстом было бы хуже ошибки: пользователь
            // должен знать, что сохранение не удалось.
            throw new SecretStorageException(Localizer.T("Error.Secret.VaultUnavailable"), exception);
        }

        return Scheme + ":" + id;
    }

    public bool TryUnprotect(string payload, out string plain)
    {
        plain = "";

        if (string.IsNullOrEmpty(payload))
            return true;

        var separator = payload.IndexOf(':');
        if (separator <= 0 || !string.Equals(payload[..separator], Scheme, StringComparison.Ordinal))
            return false; // закрыт провайдером другой платформы

        var id = payload[(separator + 1)..];

        try
        {
            // Out-параметр хранилища при неудаче оставляет null, а контракт обещает
            // пустую строку: иначе вызывающий получил бы null вместо «значения нет».
            if (_vault.TryGet(id, out var stored) && !string.IsNullOrEmpty(stored))
            {
                plain = stored;
                return true;
            }

            plain = "";
            return false;
        }
        catch (Exception)
        {
            // Сейф недоступен (заблокирован, нет разрешения): это «не могу», а не «секрета нет».
            plain = "";
            return false;
        }
    }

    /// <summary>Имя записи для секрета: хеш соли установки и самого значения.</summary>
    private string IdOf(string plain)
    {
        var salt = Salt();
        var secret = Encoding.UTF8.GetBytes(plain);

        var input = new byte[salt.Length + secret.Length];
        salt.CopyTo(input, 0);
        secret.CopyTo(input, salt.Length);

        var hash = SHA256.HashData(input);
        return Convert.ToHexString(hash, 0, IdBytes).ToLowerInvariant();
    }

    /// <summary>Соль установки: создаётся при первом обращении и живёт в сейфе.</summary>
    private byte[] Salt()
    {
        if (_salt is { } cached)
            return Convert.FromBase64String(cached);

        if (_vault.TryGet(SaltKey, out var stored) && stored.Length > 0)
        {
            _salt = stored;
            return Convert.FromBase64String(stored);
        }

        var created = RandomNumberGenerator.GetBytes(16);
        var text = Convert.ToBase64String(created);

        try
        {
            _vault.Set(SaltKey, text);
        }
        catch (Exception exception)
        {
            throw new SecretStorageException(Localizer.T("Error.Secret.VaultUnavailable"), exception);
        }

        _salt = text;
        return created;
    }
}
