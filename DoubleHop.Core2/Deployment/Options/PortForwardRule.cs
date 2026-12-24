namespace DoubleHop.Core2.Deployment.Options;

/// <summary>Одно правило проброса: публичный порт на A и куда его отправить на B.</summary>
/// <param name="PublicPort">Порт, который видят клиенты на узле A.</param>
/// <param name="TargetPort">Порт, который слушает контейнер сервиса на узле B.</param>
public sealed record PortForwardRule(ushort PublicPort, ushort TargetPort);
