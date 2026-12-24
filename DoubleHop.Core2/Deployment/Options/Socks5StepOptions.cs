using System;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>Как разворачивать SOCKS5 (3proxy) на узле B.</summary>
/// <remarks>
/// Образ берём официальный: свой конфиг и скрипт запуска монтируются внутрь, сборка
/// не нужна, а версия 3proxy видна в одном месте.
/// </remarks>
public sealed record Socks5StepOptions
{
    /// <summary>Корень каталогов SOCKS5-сервисов на узле.</summary>
    public string DirectoryRoot { get; init; } = Consts.Paths.Socks5;

    /// <summary>Официальный образ 3proxy: в нём только бинарь, конфиг наш.</summary>
    public string Image { get; init; } = Consts.Images.Socks5;

    /// <summary>Таймаут скачивания образа.</summary>
    public TimeSpan PullTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Таймаут мелких docker-команд и записи файлов.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromMinutes(2);
}
