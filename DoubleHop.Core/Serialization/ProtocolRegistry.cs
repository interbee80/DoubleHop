using System;
using System.Collections.Generic;
using System.Linq;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Services;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Serialization;

/// <summary>
/// Связь <see cref="ProtocolType"/> с типом реализации сервиса. Дискриминатор в JSON —
/// само значение <c>Protocol</c>.
/// </summary>
/// <remarks>
/// <para>
/// Своего списка протоколов здесь больше нет: он один на всё решение и живёт в
/// <see cref="ServiceKinds"/>. Иначе сериализация и остальной код знали бы разные наборы,
/// и новый сервис мог бы сохраниться, но не развернуться — или наоборот.
/// </para>
/// <para>
/// Класс оставлен ради понятных ошибок: разбиратель JSON должен сказать, что именно
/// не зарегистрировано, а не упасть на пустом словаре.
/// </para>
/// </remarks>
public static class ProtocolRegistry
{
    /// <summary>Все известные протоколы: ProtocolType -> тип реализации.</summary>
    public static IReadOnlyDictionary<ProtocolType, Type> Protocols { get; } =
        ServiceKinds.All.ToDictionary(kind => kind.Protocol, kind => kind.ModelType);

    private static readonly Dictionary<Type, ProtocolType> ByType =
        ServiceKinds.All.ToDictionary(kind => kind.ModelType, kind => kind.Protocol);

    /// <summary>Протокол для типа реализации.</summary>
    public static ProtocolType ProtocolOf(Type serviceType) =>
        ByType.TryGetValue(serviceType, out var protocol)
            ? protocol
            : throw new JsonSerializationException(
                Localizer.F("Error.Registry.TypeNotRegistered", ("type", serviceType.Name)));

    /// <summary>Тип реализации по протоколу.</summary>
    public static Type Resolve(ProtocolType protocol) =>
        ServiceKinds.TryGet(protocol, out var kind)
            ? kind.ModelType
            : throw new JsonSerializationException(
                Localizer.F("Error.Registry.ProtocolNotRegistered", ("protocol", protocol)));
}
