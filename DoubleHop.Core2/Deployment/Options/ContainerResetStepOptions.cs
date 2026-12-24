using System;
using DoubleHop.Core2.Deployment.Options;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>Как убирать наши контейнеры перед прогоном.</summary>
/// <remarks>
/// Узлы живут между прогонами, а имена контейнеров меняются вместе с интерфейсами и
/// названиями сервисов. Старый контейнер при этом остаётся запущенным, занимает TUN и сокет
/// демона, и новый уже не может поднять тот же интерфейс — handshake не сходится, хотя
/// в конфиге всё верно. Поэтому перед разворачиванием мы убираем свои контейнеры целиком.
/// </remarks>
public sealed record ContainerResetStepOptions
{
    /// <summary>Общий префикс наших контейнеров: чужие контейнеры на узле не трогаем.</summary>
    public string Prefix { get; init; } = Consts.Markers.ContainerPrefix;

    /// <summary>Таймаут docker-команд.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromMinutes(2);
}
