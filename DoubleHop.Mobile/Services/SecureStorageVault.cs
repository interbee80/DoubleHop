using DoubleHop.Core.Security;

namespace DoubleHop.Mobile.Services;

/// <summary>
/// Защищённое хранилище Android поверх <see cref="SecureStorage"/>.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="SecureStorage"/> в .NET MAUI — это Keystore на Android: значения шифруются
/// ключом устройства и привязаны к приложению. Ядру достаточно <see cref="ISecureVault"/>,
/// поэтому вся логика пейлоадов (<see cref="VaultSecretBox"/>) остаётся в Core и покрыта тестами
/// без устройства.
/// </para>
/// <para>
/// <see cref="SecureStorage"/> — асинхронный, а интерфейс ядра синхронный: на Android чтение
/// из Keystore быстрое, поэтому ждём задачу синхронно. Исключение доступа пробрасывается наверх:
/// <see cref="VaultSecretBox"/> превратит его в понятную ошибку сохранения.
/// </para>
/// </remarks>
public sealed class SecureStorageVault : ISecureVault
{
    /// <summary>Схема пейлоада для Android — имя записи в Keystore.</summary>
    public const string Scheme = "keystore";

    public bool TryGet(string key, out string value)
    {
        var stored = SecureStorage.Default.GetAsync(key).GetAwaiter().GetResult();

        if (string.IsNullOrEmpty(stored))
        {
            value = "";
            return false;
        }

        value = stored;
        return true;
    }

    public void Set(string key, string value) =>
        SecureStorage.Default.SetAsync(key, value).GetAwaiter().GetResult();

    public void Remove(string key) => SecureStorage.Default.Remove(key);
}
