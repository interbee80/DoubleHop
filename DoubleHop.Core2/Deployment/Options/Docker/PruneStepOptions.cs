using System;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>Что и как чистить в docker на узле.</summary>
public sealed record PruneStepOptions
{
    /// <summary>
    /// Удалять и «висячие» образы, и все образы, которыми не пользуется ни один контейнер.
    /// </summary>
    /// <remarks>
    /// По умолчанию выключено: под нож попадёт и базовый образ amneziawg-go (он не запущен
    /// ни в одном контейнере), и тогда следующая сборка пойдёт с нуля. Включайте, когда
    /// место важнее скорости пересборки.
    /// </remarks>
    public bool PruneUnusedTagged { get; init; }

    /// <summary>Чистить кэш сборки: именно он обычно и съедает диск после нескольких сборок.</summary>
    public bool PruneBuildCache { get; init; } = true;

    /// <summary>Таймаут команд чистки: на большом мусоре docker работает долго.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromMinutes(10);
}
