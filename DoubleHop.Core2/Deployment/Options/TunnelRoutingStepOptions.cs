using System;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>Как заворачивать клиентский трафик сервисов в туннель.</summary>
/// <remarks>
/// Маршрут вынесен в отдельную таблицу, а не в main: так правило выбирает только пакеты
/// из клиентских подсетей, а собственный трафик узла A продолжает ходить напрямую.
/// </remarks>
public sealed record TunnelRoutingStepOptions
{
    /// <summary>Номер таблицы маршрутизации для клиентского трафика.</summary>
    public int RouteTable { get; init; } = 100;

    /// <summary>Приоритет правила выбора таблицы: меньше — проверяется раньше.</summary>
    public int RulePriority { get; init; } = 100;

    /// <summary>Таймаут команд правки маршрутов и правил.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromMinutes(1);
}
