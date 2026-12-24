using System;
using DoubleHop.Core2.Enums;

namespace DoubleHop.Core2.Deployment.Validation;

/// <summary>Занятый порт на узле: кто и чем его слушает.</summary>
/// <param name="NodeId">Узел, на котором порт занят.</param>
/// <param name="NodeTitle">Заголовок узла — только для сообщений.</param>
/// <param name="Port">Номер порта.</param>
/// <param name="Protocol">Транспорт порта.</param>
/// <param name="Owner">Что именно его занимает: «туннель Т», «сервис X», «SSH».</param>
public sealed record PortUsage(
    Guid NodeId,
    string NodeTitle,
    ushort Port,
    NetProtocol Protocol,
    string Owner);
