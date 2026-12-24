using System;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>Как выводить клиентский трафик сервиса в интернет на одном узле.</summary>
/// <remarks>
/// От туннельной маршрутизации здесь остаётся только выходная половина: узел один, поэтому
/// отдельная таблица маршрутизации и правило выбора таблицы не нужны — достаточно
/// включённого форвардинга, разрешения форварда в WAN и NAT для клиентской подсети.
/// </remarks>
public sealed record DirectRoutingStepOptions
{
    /// <summary>Таймаут команд правки правил.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromMinutes(1);
}
