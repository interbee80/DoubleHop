using System.Collections.Generic;
using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Deployment.Ssh;
using DoubleHop.Core2.Deployment.Steps;
using DoubleHop.Core2.Models;
using DoubleHop.Core2.Models.Services;

namespace DoubleHop.Core2.Services;

/// <summary>Всё, что нужно, чтобы собрать шаг пайпа для одного сервиса.</summary>
/// <param name="Service">Сервис из модели проекта.</param>
/// <param name="Tunnel">
/// Туннель, через который сервис доступен снаружи; null — сервис развёрнут напрямую на
/// <paramref name="Host"/> и туннеля у него нет.
/// </param>
/// <param name="Host">Узел, на котором живёт контейнер (A, B или прямой VPS).</param>
/// <param name="Sessions">Сессии на узлах пайпа.</param>
/// <param name="Options">Настройки всех шагов развёртывания.</param>
/// <param name="Keys">
/// Внешние ключи Telegram, если протокол их требует; null — сервису они не нужны.
/// </param>
/// <param name="Dependencies">
/// От чего шаг зависит: образ узла, при необходимости — ключи и маршрутизация.
/// Собирается сборщиком пайпа: порядок в графе — его ответственность, а не реестра.
/// </param>
/// <param name="StatsPort">
/// Порт статистики <c>mtproto-proxy</c> на узле сервиса; 0 — протоколу он не нужен.
/// </param>
/// <remarks>
/// Порт статистики назначает сборщик пайпа, а не настройки шага: он слушается в сети узла,
/// и раздавать его должен тот, кто видит все сервисы этого узла сразу. Иначе два прокси
/// Telegram на одном узле получили бы одно значение и второй не занял бы порт.
/// </remarks>
public sealed record ServiceStepContext(
    AbstractServiceViewModels Service,
    TunnelViewModels? Tunnel,
    VpsViewModels Host,
    ISshSessions Sessions,
    DeploymentOptions Options,
    TelegramKeysStep? Keys,
    IReadOnlyList<AbstractPipeStep> Dependencies,
    ushort StatsPort = 0);
