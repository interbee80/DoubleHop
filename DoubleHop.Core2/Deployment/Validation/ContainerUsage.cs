using System;

namespace DoubleHop.Core2.Deployment.Validation;

/// <summary>Контейнер, который пайп создаст на узле.</summary>
/// <param name="NodeId">Узел, где появится контейнер.</param>
/// <param name="NodeTitle">Заголовок узла — для сообщений.</param>
/// <param name="Name">Имя контейнера так, как его увидит docker.</param>
/// <param name="Owner">Что за контейнер: «туннель Т», «сервис X».</param>
public sealed record ContainerUsage(
    Guid NodeId,
    string NodeTitle,
    string Name,
    string Owner);
