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
/// <b>Почему ожидание идёт на пуле потоков.</b> <see cref="SecureStorage"/> — асинхронный API,
/// а контракт ядра синхронный. Прямое <c>GetAwaiter().GetResult()</c> на потоке интерфейса
/// опасно: если продолжение задачи планируется на захваченный контекст (а часть работы
/// Keystore обязана идти на главном потоке), блокировка убирает единственный поток, который
/// может это продолжение выполнить, — получается вечный блок и ANR вместо ответа.
/// Вызовы идут горячим путём: чтение — на каждое открытие проекта, запись — на каждое
/// «сохранить пароль», плюс соль при первом сохранении.
/// </para>
/// <para>
/// Поэтому ожидание вынесено на пул потоков: там нет контекста интерфейса, продолжение
/// выполняется свободным потоком, а главный поток не блокируется вовсе. Полностью
/// асинхронный контракт был бы правильнее, но он затрагивает <see cref="ISecretBox"/>,
/// модель узла и настольное приложение — это отдельная задача.
/// </para>
/// </remarks>
public sealed class SecureStorageVault : ISecureVault
{
    /// <summary>Схема пейлоада для Android — имя записи в Keystore.</summary>
    public const string Scheme = "keystore";

    public bool TryGet(string key, out string value)
    {
        // Task.Run, а не прямой GetResult: см. «почему ожидание идёт на пуле потоков».
        var stored = Task.Run(() => SecureStorage.Default.GetAsync(key)).GetAwaiter().GetResult();

        if (string.IsNullOrEmpty(stored))
        {
            value = "";
            return false;
        }

        value = stored;
        return true;
    }

    public void Set(string key, string value) =>
        Task.Run(() => SecureStorage.Default.SetAsync(key, value)).GetAwaiter().GetResult();

    public void Remove(string key) => SecureStorage.Default.Remove(key);
}
