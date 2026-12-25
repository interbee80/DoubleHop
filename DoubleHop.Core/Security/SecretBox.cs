using System;

namespace DoubleHop.Core.Security;

/// <summary>
/// Текущий провайдер шифрования секретов и точки входа для моделей.
/// </summary>
/// <remarks>
/// <para>
/// Провайдер выбирает слой представления на старте: настольное приложение оставляет
/// <see cref="DpapiSecretBox"/>, приложение .NET MAUI ставит свой (Keychain/Keystore)
/// через <see cref="Use"/>. Ядро при этом остаётся платформенно-нейтральным.
/// </para>
/// <para>
/// <see cref="Use"/> нужно вызывать до того, как проект начнут читать или сохранять:
/// подмена на ходу оставила бы в памяти уже расшифрованные значения и записала бы файл
/// со смесью схем. Поле изменяемое и <c>volatile</c>, потому что читают его и фоновые шаги.
/// </para>
/// </remarks>
public static class SecretBox
{
    private static volatile ISecretBox _current = new DpapiSecretBox();

    /// <summary>Провайдер, которым закрываются и раскрываются секреты.</summary>
    public static ISecretBox Current => _current;

    /// <summary>Ставит провайдер платформы.</summary>
    /// <param name="box">Реализация под конкретную ОС (Keychain, Keystore, DPAPI).</param>
    public static void Use(ISecretBox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        _current = box;
    }

    /// <summary>Возвращает провайдер по умолчанию: изоляция тестов и «Сброс» в настройках.</summary>
    public static void Reset() => _current = new DpapiSecretBox();

    /// <summary>Закрывает секрет текущим провайдером; пустая строка остаётся пустой.</summary>
    public static string Protect(string? plain) => Current.Protect(plain ?? "");

    /// <summary>Раскрывает секрет; <c>false</c> — закрыт другой схемой или недоступен.</summary>
    public static bool TryUnprotect(string payload, out string plain)
    {
        // Пустой пейлоад — пустой секрет, а не ошибка: поле просто не заполнено.
        if (string.IsNullOrEmpty(payload))
        {
            plain = "";
            return true;
        }

        return Current.TryUnprotect(payload, out plain);
    }

    /// <summary>Раскрывает секрет, а если это невозможно — бросает исключение с объяснением.</summary>
    /// <remarks>
    /// Нужен там, где вызывающий не может спросить пароль заново (подключение по SSH уже
    /// началось). Интерфейсу лучше пользоваться <see cref="TryUnprotect"/> и предлагать ввод.
    /// </remarks>
    public static string Unprotect(string payload)
    {
        if (TryUnprotect(payload, out var plain))
            return plain;

        throw new PlatformNotSupportedException(DpapiSecretBox.UnavailableMessage);
    }

    /// <summary>Закрыт ли пейлоад, а не лежит открытым текстом.</summary>
    public static bool IsProtected(string? payload)
    {
        if (string.IsNullOrEmpty(payload))
            return false;

        var separator = payload.IndexOf(':');
        if (separator <= 0)
            return false;

        return !string.Equals(payload[..separator], DpapiSecretBox.PlainScheme, StringComparison.Ordinal);
    }
}
