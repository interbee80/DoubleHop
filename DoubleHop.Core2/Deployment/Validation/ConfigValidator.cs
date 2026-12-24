using System;
using System.Collections.Generic;
using System.Linq;
using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Enums;
using DoubleHop.Core2.Models;
using DoubleHop.Core2.Models.Services;
using DoubleHop.Core2.Services;
using DoubleHop.Core2.Ssh;

namespace DoubleHop.Core2.Deployment.Validation;

/// <summary>
/// Проверки конфигурации проекта — до того, как что-то трогать на узлах.
/// </summary>
/// <remarks>
/// <para>
/// Здесь только то, что видно по модели и не требует SSH: адреса сторон туннеля, занятость
/// портов на узлах. Проверки нарочно собраны в одном месте, чтобы шаг пайпа мог показать
/// все проблемы сразу, а не по одной на разных этапах.
/// </para>
/// <para>
/// Правила добавляются постепенно: новая проверка — новый метод, который возвращает
/// проблемы, а не бросает исключение. Пустой список — конфигурация сходится.
/// </para>
/// </remarks>
public static class ConfigValidator
{
    /// <summary>Все проблемы конфигурации; пустой список — всё сходится.</summary>
    /// <param name="project">Проект целиком: узлы, туннели и сервисы.</param>
    /// <param name="supportsDirect">
    /// Проверка «протокол допускает прямой режим»; null — <see cref="ServiceKinds.SupportsDirect"/>.
    /// Параметр нужен тестам: все реальные протоколы прямой режим поддерживают, и без подмены
    /// сообщение о неподдерживаемом протоколе осталось бы без покрытия.
    /// </param>
    public static IReadOnlyList<ConfigProblem> Validate(
        ProjectViewModel project,
        Func<AbstractServiceViewModels, bool>? supportsDirect = null)
    {
        ArgumentNullException.ThrowIfNull(project);

        var problems = new List<ConfigProblem>();
        var tunnels = project.Tunnels.Where(tunnel => tunnel.On).ToArray();
        var directServices = project.Services.Where(service => service.On && service.ServiceRoute is VpsViewModels).ToArray();

        // Разворачивать нечего — только если нет ни туннелей, ни сервисов с прямым размещением.
        // Проект из одних прямых сервисов вполне рабочий: один узел, контейнер на нём.
        if (tunnels.Length == 0 && directServices.Length == 0)
        {
            problems.Add(new ConfigProblem(
                "нет ни одного включённого туннеля и ни одного сервиса с прямым размещением — " +
                "разворачивать нечего", $"проект «{project.Name}»"));
        }

        foreach (var tunnel in tunnels)
            problems.AddRange(ValidateTunnel(tunnel));

        problems.AddRange(ValidatePlacement(project, supportsDirect ?? ServiceKinds.SupportsDirect));
        problems.AddRange(ValidatePorts(project));
        problems.AddRange(ValidateContainers(project));
        problems.AddRange(ValidateClientSubnets(project));

        return problems;
    }

    /// <summary>
    /// Контейнеры, которые пайп создаст на узлах: туннели и сервисы.
    /// </summary>
    /// <remarks>
    /// Контейнер туннеля живёт на обеих сторонах — имя у него одно, но узлы разные, поэтому
    /// это не конфликт. Контейнер сервиса стоит на стороне B: там его порт и там он работает.
    /// </remarks>
    public static IReadOnlyList<ContainerUsage> CollectContainers(ProjectViewModel project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var usages = new List<ContainerUsage>();

        foreach (var tunnel in project.Tunnels.Where(tunnel => tunnel.On))
        {
            var name = Consts.Markers.TunnelContainer(tunnel.AmneziaConfig.Interface);
            var owner = $"туннель «{tunnel.Title}»";

            if (tunnel.VpsA is { } client)
                usages.Add(new ContainerUsage(client.Id, client.Title, name, owner));

            if (tunnel.VpsB is { } server)
                usages.Add(new ContainerUsage(server.Id, server.Title, name, owner));
        }

        foreach (var service in project.Services.Where(service => service.On))
        {
            var owner = $"сервис «{service.Title}»";

            // Прямой сервис живёт на своём VPS: там же его контейнер, и там же ловится
            // конфликт имени с контейнером туннеля или другого прямого сервиса.
            if (service.ServiceRoute is VpsViewModels directHost)
            {
                usages.Add(new ContainerUsage(directHost.Id, directHost.Title, service.ContainerName, owner));
                continue;
            }

            if (service.ServiceRoute is not TunnelViewModels tunnel || !tunnel.On || tunnel.VpsB is not { } server)
                continue;

            usages.Add(new ContainerUsage(server.Id, server.Title, service.ContainerName, owner));
        }

        return usages;
    }

    /// <summary>
    /// Все занятые порты проекта: SSH узлов, порты туннелей и порты сервисов.
    /// </summary>
    /// <remarks>
    /// Порт туннеля считается занятым только на стороне B: сторону A клиент слушает
    /// эфемерным портом, а `Endpoint` пишет номер B. У сервиса публичный порт живёт на A,
    /// а порт контейнера — на B.
    /// </remarks>
    public static IReadOnlyList<PortUsage> CollectPorts(ProjectViewModel project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var usages = new List<PortUsage>();

        foreach (var node in project.Vps.Where(node => node.On))
        {
            // Порт SSH берём тем же правилом, что и подключение: он может быть задан настройкой,
            // указан прямо в адресе («host:2222») или остаться по умолчанию (22). Считать его
            // здесь по-своему значило бы проверять не тот порт, на который мы потом пойдём.
            if (!SshEndpoint.TryFrom(node, out var endpoint) || endpoint.Port is <= 0 or > ushort.MaxValue)
                continue;

            usages.Add(new PortUsage(node.Id, node.Title, (ushort)endpoint.Port, NetProtocol.Tcp, "SSH"));
        }

        foreach (var tunnel in project.Tunnels.Where(tunnel => tunnel.On))
        {
            if (tunnel.VpsB is { } server && tunnel.ListenPort > 0)
                usages.Add(new PortUsage(server.Id, server.Title, tunnel.ListenPort, NetProtocol.Udp,
                    $"туннель «{tunnel.Title}»"));
        }

        foreach (var service in project.Services.Where(service => service.On))
        {
            var protocol = TransportOf(service.Protocol);
            var owner = $"сервис «{service.Title}»";

            // Прямой сервис занимает на своём узле ровно те порты, которые открывает:
            // публичный порт узла A и порт контейнера здесь не участвуют вовсе.
            if (service.ServiceRoute is VpsViewModels directHost)
            {
                foreach (var port in service.EntryPorts.Where(port => port > 0).Distinct())
                    usages.Add(new PortUsage(directHost.Id, directHost.Title, port, protocol, $"{owner} (прямой)"));

                continue;
            }

            if (service.ServiceRoute is not TunnelViewModels tunnel || !tunnel.On)
                continue;

            // Пары «на A → на B» отдаёт сама модель: у веб-прокси их две (HTTPS и HTTP
            // для выдачи сертификата), у остальных одна. Проброс строится ровно по ним,
            // поэтому и порты проверяем по ним же.
            if (service is PortForwardServiceViewModels forward)
            {
                foreach (var pair in forward.Ports)
                {
                    if (pair.PublicPort > 0 && tunnel.VpsA is { } client)
                    {
                        usages.Add(new PortUsage(client.Id, client.Title, pair.PublicPort, protocol,
                            $"{owner} (публичный)"));
                    }

                    if (pair.TargetPort > 0 && tunnel.VpsB is { } server)
                    {
                        usages.Add(new PortUsage(server.Id, server.Title, pair.TargetPort, protocol,
                            $"{owner} (на B)"));
                    }
                }

                continue;
            }

            // Остальные сервисы (AmneziaWG) слушают только на A: на B у них ничего нет.
            if (service.PublicPort > 0 && tunnel.VpsA is { } single)
                usages.Add(new PortUsage(single.Id, single.Title, service.PublicPort, protocol, $"{owner} (публичный)"));
        }

        return usages;
    }

    /// <summary>Адреса сторон одного туннеля.</summary>
    private static IEnumerable<ConfigProblem> ValidateTunnel(TunnelViewModels tunnel)
    {
        var subject = $"туннель «{tunnel.Title}»";

        if (tunnel.VpsA is null || tunnel.VpsB is null)
        {
            yield return new ConfigProblem("не заданы обе стороны: нужно указать узлы A и B", subject);
            yield break;
        }

        if (ReferenceEquals(tunnel.VpsA, tunnel.VpsB))
        {
            yield return new ConfigProblem($"стороны A и B — один и тот же узел «{tunnel.VpsA.Title}»", subject);
            yield break;
        }

        if (tunnel.ListenPort == 0)
            yield return new ConfigProblem("не задан порт туннеля", subject);

        if (!Network.TryParse(tunnel.PeerA.Address, out var a))
        {
            yield return new ConfigProblem($"у стороны A некорректный адрес «{tunnel.PeerA.Address}» (нужно IP/маска)", subject);
            yield break;
        }

        if (!Network.TryParse(tunnel.PeerB.Address, out var b))
        {
            yield return new ConfigProblem($"у стороны B некорректный адрес «{tunnel.PeerB.Address}» (нужно IP/маска)", subject);
            yield break;
        }

        if (a.Address.AddressFamily != b.Address.AddressFamily)
        {
            yield return new ConfigProblem(
                $"адреса сторон разного семейства: {tunnel.PeerA.Address} и {tunnel.PeerB.Address}", subject);
            yield break;
        }

        if (a.Prefix != b.Prefix)
        {
            yield return new ConfigProblem(
                $"у сторон разная маска: /{a.Prefix} и /{b.Prefix} — адреса должны быть в одной подсети", subject);
            yield break;
        }

        if (!a.SameSubnet(b))
        {
            yield return new ConfigProblem(
                $"стороны в разных подсетях: {a.Cidr} и {b.Cidr}", subject);
            yield break;
        }

        if (a.Address.Equals(b.Address))
        {
            yield return new ConfigProblem(
                $"адреса сторон совпадают ({a.Address}): у каждой стороны должен быть свой", subject);
        }
    }

    /// <summary>
    /// Маршрут сервиса: туннель либо прямой VPS, и всё, что из этого следует.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Маршрут ровно один: либо сервис живёт в туннеле (клиент идёт на узел A), либо
    /// напрямую на одном узле — и это одно поле модели, поэтому «оба сразу» невозможно
    /// по построению. А вот «ни одного» возможно: черновик или забытая карточка.
    /// Включённый сервис без маршрута — ошибка, иначе он тихо выпал бы из развёртывания.
    /// </para>
    /// <para>
    /// Для прямого режима проверяется то, без чего он не заработает: зарегистрирован ли
    /// протокол как поддерживающий прямой режим, задан ли порт контейнера (клиент приходит
    /// именно на него) и есть ли у узла публичный адрес — иначе в ссылке нечего указывать.
    /// </para>
    /// </remarks>
    private static IEnumerable<ConfigProblem> ValidatePlacement(
        ProjectViewModel project,
        Func<AbstractServiceViewModels, bool> supportsDirect)
    {
        foreach (var service in project.Services.Where(service => service.On))
        {
            var subject = $"сервис «{service.Title}»";

            if (service.ServiceRoute is null)
            {
                yield return new ConfigProblem(
                    "не задан маршрут: перетащите в карточку сервиса туннель или VPS", subject);
                continue;
            }

            if (service.ServiceRoute is not VpsViewModels directNode)
                continue;

            if (!supportsDirect(service))
            {
                // Имя протокола — из реестра: «AmneziaWg» в сообщении читается как код, а не
                // как объяснение. Дальше по сервису не идём: причину уже назвали.
                var title = ServiceKinds.TryGet(service.Protocol, out var kind) ? kind.Title : service.Protocol.ToString();

                yield return new ConfigProblem(
                    $"протокол {title} не поддерживает развёртывание напрямую на VPS", subject);
                continue;
            }

            if (service.EntryPort == 0)
                yield return new ConfigProblem("не задан порт для клиента: клиенту некуда подключаться", subject);

            if (string.IsNullOrWhiteSpace(directNode.ClientAddress))
            {
                yield return new ConfigProblem(
                    $"у узла «{directNode.Title}» не задан публичный адрес: " +
                    "в ссылке не будет адреса сервера", subject);
            }

            // Порты наружу у одного сервиса должны различаться: это разные прослушивания
            // на одном адресе. Общая проверка занятости такое не ловит — оба правила
            // принадлежат одному сервису, и владелец у них один. Список портов отдаёт сама
            // модель, поэтому правило работает для любого протокола, а не только для webproxy.
            var entryPorts = service.EntryPorts.Where(port => port > 0).ToArray();

            if (entryPorts.Distinct().Count() != entryPorts.Length)
            {
                yield return new ConfigProblem(
                    $"порты наружу совпадают ({string.Join(", ", entryPorts)}): на узле они должны быть разными",
                    subject);
            }
        }
    }
    /// <summary>Занятость портов на узлах и незаполненные порты сервисов.</summary>
    private static IEnumerable<ConfigProblem> ValidatePorts(ProjectViewModel project)
    {
        foreach (var service in project.Services.Where(service => service.On && service.ServiceRoute is TunnelViewModels))
        {
            var subject = $"сервис «{service.Title}»";

            // Прямой сервис сюда не попадает: у него нет проброса, а порт проверяет
            // ValidatePlacement. Условие выше (Tunnel задан) это и обеспечивает.

            if (service.PublicPort == 0)
                yield return new ConfigProblem("не задан публичный порт на стороне A", subject);

            // У сервиса с контейнером на B должна быть хотя бы одна пара «на A → на B»:
            // без неё пробрасывать нечего и сервис снаружи недоступен.
            if (service is PortForwardServiceViewModels forward && forward.Ports.Count == 0)
                yield return new ConfigProblem("не заданы порты для проброса на сторону B", subject);

            // У веб-прокси два публичных порта на одном узле A, и совпасть они не могут:
            // это два разных прослушивания на одном адресе. Общая проверка занятости такое
            // не ловит — оба правила принадлежат одному сервису, и владелец у них один.
            if (service is TgWebProxyServiceViewModels { HttpPort: > 0 } proxy && proxy.HttpPort == proxy.PublicPort)
            {
                yield return new ConfigProblem(
                    $"порт HTTP ({proxy.HttpPort}) совпадает с портом HTTPS ({proxy.PublicPort}): " +
                    "на узле A они должны быть разными", subject);
            }
        }

        var conflicts = CollectPorts(project)
            .GroupBy(usage => (usage.NodeId, usage.Protocol, usage.Port))
            .Where(group => group.Select(usage => usage.Owner).Distinct(StringComparer.Ordinal).Count() > 1);

        foreach (var conflict in conflicts)
        {
            var owners = conflict.Select(usage => usage.Owner).Distinct(StringComparer.Ordinal).ToArray();

            yield return new ConfigProblem(
                $"порт {conflict.Key.Port}/{Transport(conflict.Key.Protocol)} занят дважды: " +
                string.Join(" и ", owners),
                $"узел «{conflict.First().NodeTitle}»");
        }
    }

    /// <summary>Уникальность имён контейнеров на каждом узле.</summary>
    /// <remarks>
    /// Docker не даст создать второй контейнер с тем же именем, поэтому совпадение — это
    /// гарантированная ошибка при разворачивании. Одно и то же имя у туннеля на сторонах A и B
    /// конфликтом не считается: узлы разные. Имя сервиса выводится из модели (идентификатор
    /// или интерфейс), так что «пустого» имени не бывает, а вот совпасть с контейнером
    /// туннеля оно может — например у сервиса AmneziaWG на интерфейсе awg0.
    /// </remarks>
    private static IEnumerable<ConfigProblem> ValidateContainers(ProjectViewModel project)
    {
        var conflicts = CollectContainers(project)
            .Where(usage => !string.IsNullOrWhiteSpace(usage.Name))
            .GroupBy(usage => (usage.NodeId, usage.Name))
            .Where(group => group.Select(usage => usage.Owner).Distinct(StringComparer.Ordinal).Count() > 1);

        foreach (var conflict in conflicts)
        {
            var owners = conflict.Select(usage => usage.Owner).Distinct(StringComparer.Ordinal).ToArray();

            yield return new ConfigProblem(
                $"имя контейнера «{conflict.Key.Name}» занято дважды: " + string.Join(" и ", owners),
                $"узел «{conflict.First().NodeTitle}»");
        }
    }

    /// <summary>Транспорт порта: у протокола он свой, и знать его — дело реестра.</summary>
    private static NetProtocol TransportOf(ProtocolType protocol) => ServiceKinds.Transport(protocol);

    private static string Transport(NetProtocol protocol) =>
        protocol == NetProtocol.Udp ? "udp" : "tcp";

    /// <summary>
    /// Узел, на котором работает контейнер сервиса с клиентской подсетью; null — размещение
    /// не задано или туннель выключен.
    /// </summary>
    private static VpsViewModels? ClientHostOf(AbstractServiceViewModels service) =>
        service.ServiceRoute switch
        {
            VpsViewModels direct => direct,
            TunnelViewModels { On: true } tunnel => tunnel.VpsA,
            _ => null,
        };
    /// <summary>
    /// Клиентские подсети сервисов AmneziaWG: между собой и с подсетями туннелей их узла.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Клиентская подсеть — это маршрут на узле A: «в эту сеть ходить через интерфейс
    /// сервиса». Поэтому проверять её нужно там же, где она применяется: сравниваем то,
    /// что окажется на одном узле, а не все сервисы проекта подряд — одинаковые подсети
    /// на разных узлах конфликтом не являются.
    /// </para>
    /// <para>
    /// Пересечение с подсетью туннеля — отдельная беда: адресация сторон туннеля живёт
    /// на том же интерфейсе, и пакеты в такую сеть ушли бы не туда.
    /// </para>
    /// </remarks>
    private static IEnumerable<ConfigProblem> ValidateClientSubnets(ProjectViewModel project)
    {
        // Узел, на котором работает контейнер AWG: в туннеле это сторона A, в прямом режиме —
        // сам VPS сервиса. Клиентская подсеть — это маршрут на этом узле, поэтому и сравнивать
        // нужно то, что окажется на нём, а не все сервисы проекта подряд.
        var nodes = project.Services
            .Where(service => service.On)
            .Where(service => ServiceKinds.ClientSubnetText(service) is not null)
            .Select(ClientHostOf)
            .OfType<VpsViewModels>()
            .DistinctBy(node => node.Id);

        foreach (var node in nodes)
        {
            var subject = $"узел «{node.Title}»";

            var tunnels = new List<(TunnelViewModels Tunnel, Network Network)>();

            foreach (var tunnel in project.Tunnels.Where(tunnel => tunnel.On && tunnel.VpsA?.Id == node.Id))
            {
                if (Network.TryParse(tunnel.PeerA.Address, out var tunnelNetwork))
                    tunnels.Add((tunnel, tunnelNetwork));
            }

            var services = new List<(AbstractServiceViewModels Service, Network Network)>();

            foreach (var service in project.Services.Where(service => service.On)
                         .Where(service => ServiceKinds.ClientSubnetText(service) is not null))
            {
                if (ClientHostOf(service) is not { } awgHost || awgHost.Id != node.Id)
                    continue;

                // Адрес берём у реестра: только его протоколы знают, где лежит клиентская подсеть.
                var subnetText = ServiceKinds.ClientSubnetText(service) ?? "";

                if (!Network.TryParse(subnetText, out var network))
                {
                    yield return new ConfigProblem(
                        $"у сервиса «{service.Title}» некорректный адрес клиентской подсети " +
                        $"«{subnetText}» (нужно IP/маска)", subject);
                    continue;
                }

                foreach (var (tunnel, tunnelNetwork) in tunnels)
                {
                    if (!network.Overlaps(tunnelNetwork))
                        continue;

                    yield return new ConfigProblem(
                        $"клиентская подсеть сервиса «{service.Title}» ({network.Cidr}) пересекается " +
                        $"с подсетью туннеля «{tunnel.Title}» ({tunnelNetwork.Cidr})", subject);
                }

                services.Add((service, network));
            }

            for (var first = 0; first < services.Count; first++)
            {
                for (var second = first + 1; second < services.Count; second++)
                {
                    if (!services[first].Network.Overlaps(services[second].Network))
                        continue;

                    yield return new ConfigProblem(
                        $"клиентские подсети сервисов «{services[first].Service.Title}» " +
                        $"({services[first].Network.Cidr}) и «{services[second].Service.Title}» " +
                        $"({services[second].Network.Cidr}) пересекаются", subject);
                }
            }
        }
    }
}
