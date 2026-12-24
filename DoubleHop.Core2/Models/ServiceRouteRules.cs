using DoubleHop.Core2.Enums;

namespace DoubleHop.Core2.Models;

/// <summary>
/// Правила «что можно положить в ссылку» — одни для перетаскивания и для проверок.
/// </summary>
/// <remarks>
/// Место связки в форме либо принимает конкретный тип узла (стороны туннеля: только VPS),
/// либо маршрут сервиса — туннель или VPS. Держать это правило в UI значило бы повторять
/// его в обработчике броска и в подсветке; здесь оно одно и проверяется тестами.
/// </remarks>
public static class ServiceRouteRules
{
    /// <summary>
    /// Можно ли положить узел в маршрут сервиса: годится только туннель или VPS.
    /// </summary>
    public static bool AcceptsRoute(AbstractProtocolViewModels? node) => node is IServiceRoute;

    /// <summary>
    /// Можно ли положить узел в ссылку на конкретный тип узла.
    /// </summary>
    /// <param name="node">Перетаскиваемый узел.</param>
    /// <param name="protocol">
    /// Ожидаемый протокол места связки; null — принимается любой узел.
    /// </param>
    public static bool AcceptsNode(AbstractProtocolViewModels? node, ProtocolType? protocol) =>
        node is not null && (protocol is null || node.Protocol == protocol.Value);
}
