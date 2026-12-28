using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Services;
using DoubleHop.Core.Ssh;

namespace DoubleHop.Core.Monitoring;

/// <summary>Что развёрнуто на узле: тип контейнера, имя, порт и куда он смотрит.</summary>
/// <param name="Title">Название для человека: заголовок сервиса, у туннеля — имя интерфейса.</param>
/// <param name="Container">Имя контейнера на узле — по нему идёт опрос состояния.</param>
/// <param name="Protocol">Протокол: по нему берутся подпись и транспорт порта.</param>
/// <param name="EntryPort">Порт, на который приходят клиенты; 0 — порта снаружи нет.</param>
/// <param name="InTunnel">
/// Узел — сторона туннеля, через который уходит трафик. Контейнер может стоять и на стороне B:
/// тогда порт открыт на A, а контейнер здесь.
/// </param>
/// <param name="IsEnabled">Сервис включён в проекте (галочка <c>On</c>).</param>
/// <param name="ServiceId">
/// Идентификатор сервиса в проекте; <c>null</c> у туннеля. По нему открывается карточка
/// сервиса: имя контейнера для этого не годится — оно не уникально в теории и меняется
/// вместе с заголовком.
/// </param>
public sealed record NodeWorkload(
    string Title,
    string Container,
    ProtocolType Protocol,
    ushort EntryPort,
    bool InTunnel,
    bool IsEnabled,
    Guid? ServiceId = null)
{
    /// <summary>
    /// Контейнер должен существовать: выключенный сервис в проекте есть, но его не разворачивают.
    /// </summary>
    /// <remarks>
    /// Выключенный сервис остаётся в списке намеренно: «есть в проекте, но не развёрнут» —
    /// это тоже состояние, и путать его с «развёрнут и работает» нельзя.
    /// </remarks>
    public bool Expected => IsEnabled;
}

/// <summary>
/// Что развёрнуто на конкретном узле проекта.
/// </summary>
/// <remarks>
/// <para>
/// Правило размещения одно и то же для пайпа и для этого списка: у туннельных сервисов
/// контейнер живёт на стороне, указанной в реестре протоколов (<see cref="ServiceKind.Location"/>),
/// у прямых — на самом узле маршрута. Раньше это знание было только в
/// <c>PipeBuilder</c>; здесь оно повторено явно и намеренно — экран показывает то же, что
/// разворачивает пайп, и расходиться эти два места не должны.
/// </para>
/// <para>
/// Туннель тоже считается работой узла: у него свой контейнер с интерфейсом AmneziaWG,
/// и «туннель не поднялся» — такая же поломка, как упавший сервис.
/// </para>
/// <para>
/// Выключенные сервисы (<c>On == false</c>) попадают в список с признаком
/// <see cref="NodeWorkload.IsEnabled"/> = <c>false</c>: на телефоне важно видеть «он есть
/// в проекте, но не разворачивается», а не молчаливое отсутствие строки.
/// </para>
/// </remarks>
public static class NodeDeployment
{
    /// <summary>
    /// Работа узла: его туннели и сервисы, контейнеры которых стоят на нём.
    /// </summary>
    /// <remarks>
    /// Порядок — туннели, затем сервисы: сначала «труба», по которой идёт трафик, потом то,
    /// что по ней едет. Внутри групп — по названию, чтобы список не прыгал между опросами.
    /// </remarks>
    /// <param name="project">Проект; <c>null</c> — работы нет.</param>
    /// <param name="node">Узел, для которого строится список.</param>
    public static IReadOnlyList<NodeWorkload> For(ProjectViewModel? project, VpsViewModels? node)
    {
        if (project is null || node is null)
            return [];

        var workloads = new List<NodeWorkload>();

        foreach (var tunnel in project.Tunnels.OrderBy(tunnel => tunnel.Title, StringComparer.CurrentCulture))
        {
            // Туннель — работа обеих сторон: контейнер с интерфейсом поднимается и на A, и на B.
            if (!ReferenceEquals(tunnel.VpsA, node) && !ReferenceEquals(tunnel.VpsB, node))
                continue;

            workloads.Add(new NodeWorkload(
                Title: string.IsNullOrWhiteSpace(tunnel.Title) ? tunnel.AmneziaConfig.Interface : tunnel.Title,
                Container: Consts.Markers.TunnelContainer(tunnel.AmneziaConfig.Interface),
                Protocol: ProtocolType.Tunnel,

                // Порт туннеля снаружи слушает только сторона B: на неё приходят пакеты
                // второй стороны. На A этого порта нет — там вход для клиентов сервисов.
                EntryPort: ReferenceEquals(tunnel.VpsB, node) ? tunnel.ListenPort : (ushort)0,
                InTunnel: true,
                IsEnabled: tunnel.On));
        }

        foreach (var service in project.Services.OrderBy(service => service.Title, StringComparer.CurrentCulture))
        {
            if (!Hosts(service, node))
                continue;

            // Сервис под выключенным туннелем не разворачивают, даже если сам он включён:
            // иначе экран скажет «не развёрнут» (янтарное, тревожное) там, где всё правильно —
            // контейнера нет по замыслу пользователя.
            workloads.Add(new NodeWorkload(
                Title: service.Title,
                Container: service.ContainerName,
                Protocol: service.Protocol,
                EntryPort: service.EntryPort,
                InTunnel: service.IsTunnel,
                IsEnabled: service.On && TunnelEnabled(service),
                ServiceId: service.Id));
        }

        return workloads;
    }

    /// <summary>Включён ли туннель, через который идёт сервис; для прямого сервиса — всегда да.</summary>
    private static bool TunnelEnabled(AbstractServiceViewModels service) =>
        service.ServiceRoute is not TunnelViewModels tunnel || tunnel.On;

    /// <summary>
    /// Стоит ли контейнер сервиса на этом узле.
    /// </summary>
    /// <remarks>
    /// Прямой сервис — на своём узле. Туннельный — на стороне, которую называет реестр:
    /// у AmneziaWG это A (клиенты приходят прямо на контейнер), у прокси — B (порт открыт
    /// на A и пробрасывается через туннель).
    /// </remarks>
    private static bool Hosts(AbstractServiceViewModels service, VpsViewModels node) =>
        service.ServiceRoute switch
        {
            VpsViewModels direct => ReferenceEquals(direct, node),
            TunnelViewModels tunnel => ReferenceEquals(
                ServiceKinds.TryGet(service.Protocol, out var kind) && kind.Location == ServiceLocation.Exit
                    ? tunnel.VpsB
                    : tunnel.VpsA,
                node),
            _ => false,
        };

    /// <summary>
    /// Команда опроса состояния всех контейнеров узла: одна на узел, а не на сервис.
    /// </summary>
    /// <remarks>
    /// <para>
    /// На телефоне каждое SSH-обращение стоит батареи и времени, поэтому состояние снимается
    /// разом: <c>docker inspect</c> по списку имён печатает «имя|запущен|статус».
    /// </para>
    /// <para>
    /// <b>Код возврата печатается явно.</b> В POSIX-shell код возврата конвейера — это код
    /// последней команды: собери мы «docker | sed», успех определял бы <c>sed</c>, а не docker,
    /// и «docker не установлен» выглядело бы как нормальный ответ. Поэтому код берётся сразу
    /// после <c>docker inspect</c>, внутри подоболочки и до конвейера, и приезжает строкой
    /// <see cref="ExitMarker"/>. <c>sed</c> заменён на <c>awk</c>: он уже нужен
    /// <see cref="ResourceProbe"/> и есть там, где docker whisper-образ без sed.
    /// </para>
    /// <para>
    /// Порты <c>-p</c> и здоровье не запрашиваются: для пульта достаточно «работает /
    /// остановлен / контейнера нет», а лишние поля — это лишний разбор и лишние обещания.
    /// </para>
    /// </remarks>
    public static string Command(IReadOnlyList<NodeWorkload> workloads)
    {
        ArgumentNullException.ThrowIfNull(workloads);

        if (workloads.Count == 0)
            return "true";

        var builder = new StringBuilder();

        // Префикс «DOCKER » ставит awk, а не sed: код возврата принадлежит docker.
        builder.Append("{ docker inspect -f '{{.Name}}|{{.State.Running}}|{{.State.Status}}'");

        foreach (var workload in workloads)
            builder.Append(' ').Append(RemotePath.Quote("/" + workload.Container));

        builder.Append(" 2>&1; echo \"").Append(ExitMarker).Append(" $?\"; }");
        builder.Append(" | awk '{ print \"").Append(NodeProbe.StatusMarker).Append("\" $0 }'");

        return builder.ToString();
    }

    /// <summary>Метка строки с кодом возврата docker в выводе опроса.</summary>
    /// <remarks>
    /// Отдельная от <see cref="NodeProbe.StatusMarker"/>: строка приходит в тот же поток,
    /// что и таблица, и разбирается по имени, а не по позиции.
    /// </remarks>
    public const string ExitMarker = "DOCKEREXIT";
}
