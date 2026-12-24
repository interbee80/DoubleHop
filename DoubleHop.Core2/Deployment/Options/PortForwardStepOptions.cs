using System;
using DoubleHop.Core2.Deployment.Options;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>Как пробрасывать публичный порт сервиса через туннель.</summary>
/// <remarks>
/// Проброс — это DNAT на стороне A в туннельный адрес B плюс NAT обратного трафика.
/// Правила помечаются комментарием: по нему шаг снимает свои прежние правила, когда
/// меняется порт, и не трогает чужие.
/// </remarks>
public sealed record PortForwardStepOptions
{
    /// <summary>Пометка наших правил в iptables.</summary>
    public string RuleComment { get; init; } = "doublehop forward";

    /// <summary>Таймаут команд правки правил.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromMinutes(1);
}
