namespace DoubleHop.Core.Security;

/// <summary>
/// Защищённое хранилище ОС: Keychain на iOS, Keystore на Android, <c>SecureStorage</c> в .NET MAUI.
/// </summary>
/// <remarks>
/// <para>
/// В отличие от DPAPI, это хранилище с ключами: значение кладётся под именем и забирается
/// по нему. Ядру этой разницы достаточно, чтобы не знать про мобильные платформы: реализацию
/// интерфейса даёт слой представления, а вся логика пейлоадов остаётся в <see cref="VaultSecretBox"/>.
/// </para>
/// <para>
/// Ошибки доступа (нет разблокировки устройства, отказано в разрешении) реализация может
/// пробрасывать исключением: <see cref="VaultSecretBox"/> превращает их в понятную ошибку
/// сохранения, а не в тихую запись пароля открытым текстом.
/// </para>
/// </remarks>
public interface ISecureVault
{
    /// <summary>Читает значение по имени; <c>false</c> — записи нет (или она недоступна).</summary>
    bool TryGet(string key, out string value);

    /// <summary>Кладёт значение под именем, перезаписывая существующее.</summary>
    void Set(string key, string value);

    /// <summary>Удаляет значение, если оно есть.</summary>
    void Remove(string key);
}
