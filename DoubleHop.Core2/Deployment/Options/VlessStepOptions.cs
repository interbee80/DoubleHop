using System;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>Как разворачивать VLESS + Reality (Xray) на узле B.</summary>
/// <remarks>
/// Reality не требует домена и сертификата, поэтому весь сервис — это конфиг Xray и скрипт
/// запуска. Образ только скачиваем: сборка не нужна.
/// </remarks>
public sealed record VlessStepOptions
{
    /// <summary>Корень каталогов VLESS-сервисов на узле.</summary>
    public string DirectoryRoot { get; init; } = Consts.Paths.Vless;

    /// <summary>Образ с бинарём Xray внутри.</summary>
    public string Image { get; init; } = Consts.Images.Vless;

    /// <summary>Таймаут скачивания образа.</summary>
    public TimeSpan PullTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Таймаут мелких docker-команд и записи файлов.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromMinutes(2);
}
