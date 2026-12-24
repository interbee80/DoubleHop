using System;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>
/// Сколько свободного места должно быть на узле, чтобы начинать разворачивание.
/// </summary>
/// <remarks>
/// Проверка идёт первой, сразу после SSH: клон репозитория и сборка образов занимают
/// несколько гигабайт, и узнать об этом на середине записи дороже, чем за секунду в начале.
/// </remarks>
public sealed record DiskCheckStepOptions
{
    /// <summary>
    /// Каталог, место на котором интересует. Проверяется ближайший существующий каталог
    /// из этого пути, поэтому создавать его заранее не нужно.
    /// </summary>
    public string Directory { get; init; } = Consts.Paths.Root;

    /// <summary>Сколько мегабайт должно быть свободно, чтобы шаг прошёл.</summary>
    public int RequiredFreeMegabytes { get; init; } = Consts.Limits.MinFreeSpaceMegabytes;

    /// <summary>Таймаут проверки: df мгновенный, но узел может подвиснуть.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromMinutes(1);
}
