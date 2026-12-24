using System;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>Как получать внешние ключи Telegram (<c>proxy-secret</c>, <c>proxy-multi.conf</c>).</summary>
/// <remarks>
/// Ключи качаются на том узле, где живёт прокси: снаружи, через рабочую машину, они не нужны —
/// их вытаскивают по SSH и передают дальше по пайпу.
/// </remarks>
public sealed record TelegramKeysStepOptions
{
    /// <summary>Каталог ключей на узле: сюда их складывает curl.</summary>
    public string DirectoryRoot { get; init; } = Consts.Paths.TelegramKeys;

    /// <summary>Адрес ключа <c>proxy-secret</c>.</summary>
    public string SecretUrl { get; init; } = Consts.Endpoints.TelegramProxySecret;

    /// <summary>Адрес списка дата-центров <c>proxy-multi.conf</c>.</summary>
    public string ConfigUrl { get; init; } = Consts.Endpoints.TelegramProxyConfig;

    /// <summary>Таймаут скачивания на узле: узкий канал до core.telegram.org — обычное дело.</summary>
    public TimeSpan DownloadTimeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Таймаут попытки на рабочей машине. Короче, чем на узле: это первая ступень каскада,
    /// и если своя сеть не дотянулась до Telegram, незачем держать пайп — дальше идёт узел.
    /// </summary>
    public TimeSpan LocalTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>Таймаут мелких команд: каталог, чтение файла.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromMinutes(2);
}
