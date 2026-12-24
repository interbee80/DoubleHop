using System.Collections.Generic;

namespace DoubleHop.Core2.Deployment.Socks5;

/// <summary>Готовое описание сервиса SOCKS5: где что лежит и что запускать.</summary>
/// <param name="Name">Короткое имя сервиса (из названия) — для каталога.</param>
/// <param name="Directory">Каталог сервиса на узле.</param>
/// <param name="DataDirectory">Каталог данных: он монтируется в контейнер как /data.</param>
/// <param name="StartScriptPath">Скрипт запуска на узле: монтируется поверх скрипта из образа.</param>
/// <param name="ComposePath">Файл compose в каталоге сервиса.</param>
/// <param name="ConfigPath">Конфиг 3proxy на узле.</param>
/// <param name="User">Логин клиента.</param>
/// <param name="Password">Пароль клиента.</param>
/// <param name="ContainerPort">Порт, который слушает прокси на узле B.</param>
/// <param name="EntryHost">Публичный адрес узла A: к нему подключается клиент.</param>
/// <param name="EntryPort">Публичный порт на узле A.</param>
/// <param name="Files">Файлы, которые пишутся на узел: конфиг и скрипт запуска.</param>
public sealed record Socks5Plan(
    string Name,
    string Directory,
    string DataDirectory,
    string StartScriptPath,
    string ComposePath,
    string ConfigPath,
    string User,
    string Password,
    ushort ContainerPort,
    string EntryHost,
    ushort EntryPort,
    IReadOnlyList<RemoteFile> Files)
{
    /// <summary>Ссылка для клиента; null — не задан адрес узла A.</summary>
    /// <remarks>
    /// Адрес в ссылке — публичный адрес узла A: клиент приходит на A, а в контейнер на B
    /// трафик попадает по туннелю. Логин и пароль обязательны: открытый SOCKS5 в интернете
    /// находят сканеры за минуты.
    /// </remarks>
    public string? PublicLink => string.IsNullOrWhiteSpace(EntryHost) || EntryPort == 0
        ? null
        : $"socks5://{User}:{Password}@{EntryHost}:{EntryPort}";
}
