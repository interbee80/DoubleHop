using System;
using System.Collections.Generic;
using System.Linq;
using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Deployment.Validation;
using DoubleHop.Core2.Models.Services;
using DoubleHop.Core2.Deployment.Ssh;
using DoubleHop.Core2.Deployment.Steps;
using DoubleHop.Core2.Deployment.Telegram;
using DoubleHop.Core2.Models;
using DoubleHop.Core2.Services;

namespace DoubleHop.Core2.Deployment;

public class PipeBuilder
{
    /// <summary>
    /// Демонстрационный пайп: несколько шагов-пауз, чтобы посмотреть на граф.
    /// </summary>
    public StartPipe GeneratePipe()
    {
        var result = new StartPipe();

        var step1_1 = new WaitPipePipeStep(TimeSpan.FromMilliseconds(Random.Shared.Next(2000)))
        {
            DependsOn = [result]
        };
        var step1_2 = new WaitPipePipeStep(TimeSpan.FromMilliseconds(Random.Shared.Next(2000)))
        {
            DependsOn = [result]
        };
        var step1_3 = new WaitPipePipeStep(TimeSpan.FromMilliseconds(Random.Shared.Next(2000)))
        {
            DependsOn = [result]
        };
        
        var step2_1 = new WaitPipePipeStep(TimeSpan.FromMilliseconds(Random.Shared.Next(2000)))
        {
            DependsOn = [step1_1, step1_2]
        };

        var step2_2 = new WaitPipePipeStep(TimeSpan.FromMilliseconds(Random.Shared.Next(2000)))
        {
            DependsOn = [step1_2, step1_3]
        };
        
        var step2_3 = new WaitPipePipeStep(TimeSpan.FromMilliseconds(Random.Shared.Next(2000)))
        {
            DependsOn = [step1_1, step1_2, step1_3]
        };
        
        return result;
    }

    /// <summary>
    /// Пайп подготовки узлов: SSH, свободное место, затем docker (поставить, если его нет).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Граф получается такой: корень → для каждого узла SSH → место → docker.
    /// Проверки разных узлов независимы и идут параллельно, а docker на узле ждёт
    /// только свои проверки: соединение уже открыто и переиспользуется.
    /// </para>
    /// <para>
    /// Возвращается корень: шаги держатся за него обратными связями, отдельный список
    /// не нужен. Ссылки на шаги нужны, если планируете читать их результаты
    /// (<c>SshCheckStep.Result</c>, <c>DockerStep.DockerVersion</c>) — их можно
    /// получить обходом <c>GetDependentSteps()</c>.
    /// </para>
    /// </remarks>
    public StartPipe BuildCheckPipe(
        IEnumerable<VpsViewModels> nodes,
        ISshSessions sessions,
        DeploymentOptions? options = null) =>
        Build(null, nodes, [], sessions, options ?? new DeploymentOptions { PruneImages = false },
            ServiceKinds.SupportsDirect);

    /// <summary>
    /// Пайп разворачивания: SSH, docker, репозиторий, образ и туннели.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Граф по уровням: корень → SSH → свободное место → (docker ‖ брандмауэр) → образ из
    /// реестра → порты туннеля → туннель. Образы берутся готовыми из реестра: на узле нет ни
    /// репозиториев, ни сборки. docker и ufw независимы — каждому нужен только доступ по SSH.
    /// </para>
    /// <para>
    /// Ветки разных узлов тоже параллельны, а туннель ждёт <b>образы обеих</b> своих сторон.
    /// </para>
    /// <para>
    /// Внешние ключи Telegram (<see cref="TelegramKeysStep"/>) появляются только на узлах, где
    /// живёт прокси: шаг качает файлы на узле и отдаёт их значением сервисам этого узла.
    /// Стоит он после docker — установка docker заодно приносит curl, а два параллельных
    /// <c>apt-get</c> на одном узле дерутся за блокировку пакетов.
    /// </para>
    /// <para>
    /// Актуализация репозитория и сборка образа стоят перед запусками контейнеров: к моменту
    /// подъёма туннеля образ на узлах уже собран из нужного коммита.
    /// </para>
    /// <para>
    /// Узлы берутся из проекта целиком, а не только из туннелей: узел, который ещё не
    /// привязан ни к одному туннелю, всё равно нужно подготовить (SSH, docker), иначе
    /// первый же туннель упрётся в неподготовленный хост.
    /// </para>
    /// </remarks>
    /// <param name="project">Проект целиком: узлы, туннели и сервисы.</param>
    /// <param name="sessions">Сессии на узлах.</param>
    /// <param name="options">Настройки шагов; null — значения по умолчанию.</param>
    /// <param name="supportsDirect">
    /// Проверка «протокол допускает прямой режим»; null — <see cref="ServiceKinds.SupportsDirect"/>.
    /// Параметр нужен тестам: флаг и его сообщение иначе остались бы без покрытия, потому что
    /// все реальные протоколы прямой режим поддерживают.
    /// </param>
    public StartPipe BuildDeploymentPipe(
        ProjectViewModel project,
        ISshSessions sessions,
        DeploymentOptions? options = null,
        Func<AbstractServiceViewModels, bool>? supportsDirect = null)
    {
        ArgumentNullException.ThrowIfNull(project);

        return Build(project, project.Vps, project.Tunnels, sessions, options ?? new DeploymentOptions(),
            supportsDirect ?? ServiceKinds.SupportsDirect);
    }


    /// <summary>
    /// Порты, которые туннельный шаг открывает на этом узле с тем же комментарием правил.
    /// </summary>
    /// <remarks>
    /// Уборка правил прошлой версии идёт по комментарию, а он у туннеля и у старых прямых
    /// правил один. Поэтому прямому шагу нужно знать, какие порты принадлежат туннелю сейчас:
    /// это порты сервисов тех туннелей, для которых узел является стороной A.
    /// </remarks>
    private static List<(ushort Port, string Transport)> TunnelPortsOf(ProjectViewModel? project, VpsViewModels node)
    {
        var result = new List<(ushort Port, string Transport)>();

        foreach (var tunnel in (project?.Tunnels ?? []).Where(tunnel => tunnel.On))
        {
            if (tunnel.VpsA?.Id != node.Id)
                continue;

            foreach (var service in (project?.Services ?? [])
                         .Where(service => service.On
                                           && ReferenceEquals(service.ServiceRoute, tunnel)
                                           && service.PublicPort > 0))
            {
                result.Add((service.PublicPort, Firewall.UfwRules.TransportOf(service.Protocol)));
            }
        }

        return result.Distinct().ToList();
    }
    /// <summary>Узел прямого размещения сервиса; null — маршрут не прямой или не задан.</summary>
    private static VpsViewModels? ServiceRouteOf(AbstractServiceViewModels service) =>
        service.ServiceRoute as VpsViewModels;

    /// <summary>Общая сборка: один проход, чтобы проверочный и полный пайп не расходились.</summary>
    /// <param name="project">
    /// Проект для проверки конфигурации; null — проверку не добавлять (проверочный пайп
    /// строится по списку узлов и модели проекта не имеет).
    /// </param>
    private static StartPipe Build(
        ProjectViewModel? project,
        IEnumerable<VpsViewModels> nodes,
        IEnumerable<TunnelViewModels> tunnels,
        ISshSessions sessions,
        DeploymentOptions options,
        Func<AbstractServiceViewModels, bool> supportsDirect)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(sessions);

        var root = new StartPipe();

        // Проверка конфигурации идёт первой и не требует узлов: если в модели противоречие,
        // прогон останавливается до единого SSH-подключения.
        AbstractPipeStep entry = root;

        if (project is not null)
            entry = new ConfigCheckStep(project) { DependsOn = [root] };

        // Шаг образа на узел: туннелю нужны образы обеих сторон.
        var imageByNode = new Dictionary<Guid, AbstractPipeStep>();

        // Шаги, создающие контейнеры на узле: туннели и прямые сервисы. Чистка образов
        // ждёт их, чтобы к моменту prune наши образы уже были заняты контейнерами.
        var lifecycleStepsByNode = new Dictionary<Guid, List<AbstractPipeStep>>();

        // Брандмауэр узла: правило туннеля открывается после него на обеих сторонах.
        var firewallByNode = new Dictionary<Guid, AbstractPipeStep>();

        // Ключи Telegram на узел: одни и те же для всех прокси этого узла.
        var keysByNode = new Dictionary<Guid, TelegramKeysStep>();

        // Один узел — один набор шагов: дубликаты в схеме не должны делать работу дважды.
        var uniqueNodes = nodes.DistinctBy(node => node.Id).ToArray();

        // Порты статистики прокси Telegram: раздаются по узлу целиком, поэтому считаются
        // до создания шагов — шаг видит только свой сервис.
        var statsPorts = TelegramStats.PortsOf(project);

        foreach (var node in uniqueNodes)
        {
            var ssh = new SshCheckStep(node, sessions)
            {
                DependsOn = [entry],
            };

            // Место проверяем сразу после SSH и до всего остального: клон и образы занимают
            // гигабайты, и узнать об этом на середине записи дороже, чем за одну секунду.
            var disk = new DiskSpaceStep(node, sessions, options.Disk)
            {
                DependsOn = [ssh],
            };

            var docker = new DockerStep(node, sessions, options.Docker)
            {
                DependsOn = [disk],
            };

            // Сразу после docker убираем свои контейнеры прошлых прогонов: имена выводятся
            // из модели (интерфейс туннеля, названия сервисов), а старые остаются жить
            // и занимают TUN и сокет демона — новый контейнер после этого не поднимется.
            var reset = new ContainerResetStep(node, sessions, options.ContainerReset)
            {
                DependsOn = [docker],
            };

            // Брандмауэр: ufw ставим и включаем до того, как понадобится открывать порты.
            var firewall = new FirewallStep(node, sessions, options.Firewall)
            {
                DependsOn = [disk],
            };

            // Образ берём готовым из реестра: ни репозитория, ни сборки на узле не нужно.
            var pull = new PullImageStep(node, sessions, options.Pull)
            {
                DependsOn = [reset],
            };

            imageByNode[node.Id] = pull;
            firewallByNode[node.Id] = firewall;
        }

        // Шаг внешних ключей появляется только на узлах, где живёт прокси Telegram.
        // Создаётся при первом обращении и переиспользуется остальными сервисами узла.
        TelegramKeysStep KeysFor(VpsViewModels host, VpsViewModels? backup)
        {
            if (keysByNode.TryGetValue(host.Id, out var existing))
                return existing;

            // Каскад: рабочая машина → узел B (где живёт прокси) → узел A. Ключи — два файла
            // с core.telegram.org, и безразлично, чья сеть до них дотянулась; обычно это своя,
            // и тогда узлы не трогаются вовсе.
            var sources = new List<TelegramKeysSource>
            {
                TelegramKeysSource.Local(),
                TelegramKeysSource.FromNode(host),
            };

            if (backup is not null && backup.Id != host.Id)
                sources.Add(TelegramKeysSource.FromNode(backup));

            // Ждём только проверку конфигурации: скачать ключи можно сразу, параллельно
            // с SSH, местом, docker и образом. Ходить в сеть, когда в модели уже есть
            // противоречие, незачем.
            var step = new TelegramKeysStep(sources, sessions, options.TelegramKeys)
            {
                DependsOn = [entry],
            };

            keysByNode[host.Id] = step;

            return step;
        }

        foreach (var tunnel in tunnels)
        {
            var dependencies = new List<AbstractPipeStep>();

            if (tunnel.VpsA is { } a && imageByNode.TryGetValue(a.Id, out var imageA))
                dependencies.Add(imageA);

            if (tunnel.VpsB is { } b && imageByNode.TryGetValue(b.Id, out var imageB))
                dependencies.Add(imageB);

            // Сервисы этого туннеля: их клиентские подсети нужны и конфигу туннеля,
            // и маршрутизации, и правилам брандмауэра.
            var services = (project?.Services ?? [])
                .Where(service => service.On && ReferenceEquals(service.ServiceRoute, tunnel))
                .ToArray();

            // Клиентские подсети сервисов: их отдаёт реестр, поэтому сборщик пайпа не знает,
            // у какого протокола они вообще бывают.
            var subnets = services
                .Select(service => ServiceKinds.ClientSubnet(service))
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            // Порт открываем на обеих сторонах до подъёма: иначе первый handshake упрётся
            // в закрытый брандмауэр и шаг будет ждать его впустую.
            var firewallDependencies = new List<AbstractPipeStep>();

            if (tunnel.VpsA is { } sideA && firewallByNode.TryGetValue(sideA.Id, out var firewallA))
                firewallDependencies.Add(firewallA);

            if (tunnel.VpsB is { } sideB && firewallByNode.TryGetValue(sideB.Id, out var firewallB))
                firewallDependencies.Add(firewallB);

            var ports = new FirewallPortsStep(tunnel, services, sessions, options.FirewallPorts)
            {
                DependsOn = firewallDependencies.ToArray(),
            };

            dependencies.Add(ports);

            var tunnelStep = new TunnelSetupStep(tunnel, sessions, options.Tunnel, subnets)
            {
                DependsOn = dependencies.ToArray(),
            };

            // Маршрутизация идёт после подъёма туннеля: маршрут указывает на его интерфейс,
            // которого до этого шага ещё нет.
            var routing = new TunnelRoutingStep(tunnel, subnets, sessions, options.Routing)
            {
                DependsOn = [tunnelStep],
            };

            // Сервисы туннеля: устройство графа у всех одинаковое, а отличия протокола
            // (сторона, ключи Telegram, проброс портов) описаны в реестре ServiceKinds.
            // Новая строка в реестре — и сервис появляется здесь без правки этого цикла.
            foreach (var service in services)
            {
                if (!ServiceKinds.TryGet(service.Protocol, out var kind))
                    continue;

                var host = kind.Location == ServiceLocation.Entry ? tunnel.VpsA : tunnel.VpsB;

                if (host is null)
                    continue;

                // Всё, что должно отработать до подъёма контейнера: образ узла и, если протокол
                // их требует, внешние ключи Telegram — один шаг на узел, общий для всех прокси.
                var serviceDependencies = new List<AbstractPipeStep>();

                if (imageByNode.TryGetValue(host.Id, out var serviceImage))
                    serviceDependencies.Add(serviceImage);

                var keys = kind.NeedsTelegramKeys ? KeysFor(host, tunnel.VpsA) : null;

                if (keys is not null)
                    serviceDependencies.Add(keys);

                // Контейнер на узле A живёт вместе с маршрутизацией: его трафик уходит в туннель.
                // У сервисов на B маршрутизация нужна пробросу, поэтому её ждёт отдельный шаг.
                if (kind.Location == ServiceLocation.Entry)
                    serviceDependencies.Add(routing);

                var step = kind.CreateStep(new ServiceStepContext(
                    service,
                    tunnel,
                    host,
                    sessions,
                    options,
                    keys,
                    serviceDependencies,
                    statsPorts.GetValueOrDefault(service.Id)));

                if (!kind.ForwardsPorts || service is not PortForwardServiceViewModels forward)
                    continue;

                // Порты берём из модели: у веб-прокси их два (HTTPS и HTTP для сертификата),
                // у остальных один.
                _ = new PortForwardStep(forward, tunnel, forward.Ports, sessions, options.PortForward)
                {
                    DependsOn = [step, routing],
                };
            }

            foreach (var node in new[] { tunnel.VpsA, tunnel.VpsB }.OfType<VpsViewModels>())
            {
                if (!lifecycleStepsByNode.TryGetValue(node.Id, out var list))
                    lifecycleStepsByNode[node.Id] = list = new List<AbstractPipeStep>();

                list.Add(tunnelStep);
            }
        }

        // Прямые сервисы: контейнер на одном узле, без туннеля и проброса. Маршрутизацию
        // (выход клиентского трафика в интернет) решает сам протокол через реестр: сборщик
        // пайпа не знает ни одного протокола.
        var directByNode = (project?.Services ?? [])
            .Where(service => service.On)
            .Select(service => (Service: service, Host: ServiceRouteOf(service)))
            .Where(pair => pair.Host is not null && supportsDirect(pair.Service))
            .Select(pair => (pair.Service, Host: pair.Host!))
            .GroupBy(pair => pair.Host.Id)
            .ToArray();

        foreach (var group in directByNode)
        {
            var host = group.First().Host;
            var hostServices = group.Select(pair => pair.Service).ToArray();

            // Порты этого узла открывает один шаг на все его прямые сервисы: правило на сервис —
            // это отдельная команда ufw, и в прогоне лучше видеть одну строку «Порты: узел».
            var portDependencies = new List<AbstractPipeStep>();

            if (firewallByNode.TryGetValue(host.Id, out var hostFirewall))
                portDependencies.Add(hostFirewall);

            var ports = new DirectFirewallPortsStep(
                host,
                hostServices,
                TunnelPortsOf(project, host),
                sessions,
                options.FirewallPorts)
            {
                DependsOn = portDependencies.ToArray(),
            };

            var directSteps = new List<AbstractPipeStep>();

            foreach (var service in hostServices.OrderBy(service => service.Title, StringComparer.Ordinal))
            {
                var kind = ServiceKinds.For(service);

                var serviceDependencies = new List<AbstractPipeStep> { ports };

                if (imageByNode.TryGetValue(host.Id, out var serviceImage))
                    serviceDependencies.Add(serviceImage);

                // Ключи Telegram нужны и в прямом режиме: mtproto-proxy читает их независимо
                // от того, приходит трафик из туннеля или прямо на узел.
                var keys = kind.NeedsTelegramKeys ? KeysFor(host, null) : null;

                if (keys is not null)
                    serviceDependencies.Add(keys);

                var context = new ServiceStepContext(
                    service,
                    Tunnel: null,
                    host,
                    sessions,
                    options,
                    keys,
                    serviceDependencies,
                    statsPorts.GetValueOrDefault(service.Id));

                var step = kind.CreateStep(context);
                directSteps.Add(step);

                // Маршрутизация нужна не всем: протокол с собственным адресом клиента без неё
                // не выпустит трафик в интернет. Зависимость от шага сервиса она задаёт сама —
                // правила ставятся после того, как интерфейс поднят.
                if (kind.CreateDirectRoutingStep?.Invoke(context, step) is { } routingStep)
                    directSteps.Add(routingStep);
            }

            if (lifecycleStepsByNode.TryGetValue(host.Id, out var lifecycle))
                lifecycle.AddRange(directSteps);
            else
                lifecycleStepsByNode[host.Id] = [.. directSteps];
        }

        // Чистка идёт последней: до запуска контейнеров собранный образ ещё никому
        // не нужен, и prune снёс бы именно его.
        if (options.PruneImages)
        {
            foreach (var node in uniqueNodes)
            {
                if (!imageByNode.TryGetValue(node.Id, out var image))
                    continue;

                var dependencies = new List<AbstractPipeStep> { image };

                if (lifecycleStepsByNode.TryGetValue(node.Id, out var lifecycleSteps))
                    dependencies.AddRange(lifecycleSteps);

                _ = new DockerPruneStep(node, sessions, options.Prune)
                {
                    DependsOn = dependencies.ToArray(),
                };
            }
        }

        return root;
    }
}
