using System;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>Какие правила брандмауэра открывает туннель.</summary>
/// <remarks>
/// Правило одно и узкое: UDP-порт прослушивания на стороне B открыт только для публичного
/// адреса стороны A. Клиент A входящих соединений не принимает, поэтому на нём открывать
/// нечего — только исходящие, которые ufw разрешает по умолчанию.
/// </remarks>
public sealed record FirewallPortsStepOptions
{
    /// <summary>
    /// Пометка в правиле: по ней шаг узнаёт свои правила, чтобы снять старые
    /// (например, с прошлого адреса A или порта) и не плодить дубликаты.
    /// </summary>
    public string RuleComment { get; init; } = Consts.Markers.FirewallTunnelComment;

    /// <summary>
    /// Пометка правил прямых сервисов. Отдельная от туннельной: иначе шаг прямых сервисов
    /// снимал бы правила туннеля на том же узле, и наоборот.
    /// </summary>
    public string DirectRuleComment { get; init; } = Consts.Markers.FirewallDirectComment;

    /// <summary>Таймаут команд правки правил.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromMinutes(1);
}
