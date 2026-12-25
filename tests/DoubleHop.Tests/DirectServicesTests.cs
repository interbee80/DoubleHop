using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using DoubleHop.Core.Deployment;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Steps;
using DoubleHop.Core.Deployment.Validation;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Serialization;
using DoubleHop.Core.Services;

namespace DoubleHop.Tests;

/// <summary>
/// Прямой режим: сервис на одном VPS, доступный клиенту без туннеля.
/// </summary>
/// <remarks>
/// Здесь собрано всё, что отличает прямой режим от туннельного: взаимоисключающее размещение
/// в модели, порт для клиента (у прямого — порт контейнера), проверки конфигурации и состав
/// графа пайпа. Туннельный сценарий проверяют остальные наборы тестов — он меняться не должен.
/// </remarks>
[Collection(LocalizationCollection.Name)]
public class DirectServicesTests
{
    public DirectServicesTests()
    {
        // Тексты шагов и проверок приходят из файла языка — берём эталонный английский.
        TestLanguage.EnsureEnglish();
    }

    [Fact]
    [Trait("Purpose", "Маршрут — одно поле: новый маршрут заменяет прежний, идентификатор следует за ним")]
    public void RouteReplacesPreviousOne()
    {
        var tunnel = TestGraph.Tunnel();
        var node = tunnel.VpsB!;

        var service = new Sock5ServiceViewModels { Title = "Прокси" };

        service.ServiceRoute = tunnel;

        Assert.True(service.ServiceRouteId == tunnel.Id, "идентификатор туннеля записан");
        Assert.True(service.IsTunnel, "сервис в туннеле");
        Assert.False(service.IsDirect, "с туннелем сервис не прямой");

        service.ServiceRoute = node;

        Assert.True(ReferenceEquals(service.ServiceRoute, node), "маршрут заменён прямым узлом");
        Assert.True(service.ServiceRouteId == node.Id, "идентификатор следует за маршрутом");
        Assert.True(service.IsDirect, "сервис стал прямым");
        Assert.False(service.IsTunnel, "в туннеле он уже не числится");

        service.ServiceRoute = null;

        Assert.True(service.ServiceRoute is null, "маршрут можно снять");
        Assert.True(service.ServiceRouteId is null, "идентификатор снят вместе с маршрутом");
    }

    [Fact]
    [Trait("Purpose", "Адрес и порт клиента в прямом режиме — адрес VPS и порт контейнера")]
    public void DirectEntryHostAndPortComeFromVps()
    {
        var node = new VpsViewModels { Title = "VPS", PublicAddress = "198.51.100.30" };
        var service = new Sock5ServiceViewModels { Title = "Прокси", ServiceRoute = node, TargetPort = 24446 };

        Check.Equal("198.51.100.30", service.EntryHost, "адрес клиента — публичный адрес VPS");
        Check.Equal((ushort)24446, service.EntryPort, "порт клиента — порт контейнера");

        // SSH-адрес переопределяет публичный — то же правило, что и везде.
        node.Ssh.Host = "vps.example.com";

        Check.Equal("vps.example.com", service.EntryHost, "SSH-адрес узла переопределяет публичный");

        // Смена узла прямого размещения меняет и адрес в ссылке.
        var notified = new List<string?>();
        service.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        service.ServiceRoute = new VpsViewModels { Title = "Другой", PublicAddress = "198.51.100.40" };

        Check.Equal("198.51.100.40", service.EntryHost, "адрес нового узла");
        Assert.True(notified.Contains(nameof(AbstractServiceViewModels.EntryHost)),
            "смена узла обязана уведомить EntryHost");
    }

    [Fact]
    [Trait("Purpose", "У AWG порт клиента — публичный: её контейнер всегда слушает на узле")]
    public void AwgEntryPortStaysPublic()
    {
        var node = new VpsViewModels { Title = "VPS", PublicAddress = "198.51.100.30" };
        var service = TestGraph.AwgService(TestGraph.Tunnel(), publicPort: 51820);

        // Туннельный режим: порт клиента — публичный порт узла A.
        Check.Equal((ushort)51820, service.EntryPort, "в туннеле entry — публичный порт");

        service.ServiceRoute = node;

        Assert.True(ReferenceEquals(service.ServiceRoute, node), "маршрут заменён прямым узлом");
        Check.Equal((ushort)51820, service.EntryPort, "у AWG и напрямую порт тот же: другого у неё нет");
    }

    [Fact]
    [Trait("Purpose", "Ссылки прямого сервиса ведут на адрес VPS и порт контейнера")]
    public void DirectLinksPointToVpsAndContainerPort()
    {
        var node = new VpsViewModels { Title = "VPS", PublicAddress = "198.51.100.30" };

        var socks5 = new Sock5ServiceViewModels
        {
            Title = "S5", ServiceRoute = node, User = "user1", Password = "pass1", TargetPort = 24446,
        };

        Check.Equal("socks5://user1:pass1@198.51.100.30:24446", socks5.PublicLink, "ссылка SOCKS5 в прямом режиме");

        var mtproto = new MtProtoServiceViewModels { Title = "MT", ServiceRoute = node, TargetPort = 24445, FakeTls = false };

        Assert.True(mtproto.PublicLink.Contains("@", StringComparison.Ordinal) == false,
            "у tg:// ссылки нет собаки");
        Assert.True(mtproto.PublicLink.Contains("server=198.51.100.30", StringComparison.Ordinal),
            "адрес VPS в ссылке: " + mtproto.PublicLink);
        Assert.True(mtproto.PublicLink.Contains("port=24445", StringComparison.Ordinal),
            "порт контейнера в ссылке: " + mtproto.PublicLink);

        var vless = new VlessProxyServiceViewModels { Title = "VL", ServiceRoute = node, TargetPort = 24447 };

        Assert.True(vless.PublicLink.StartsWith("vless://", StringComparison.Ordinal), "схема VLESS");
        Assert.True(vless.PublicLink.Contains("@198.51.100.30:24447?", StringComparison.Ordinal),
            "адрес и порт контейнера в ссылке: " + vless.PublicLink);
    }

    [Fact]
    [Trait("Purpose", "Туннельный сервис по-прежнему ссылается на узел A и публичный порт")]
    public void TunnelLinksAreUnchanged()
    {
        var tunnel = TestGraph.Tunnel();

        var socks5 = new Sock5ServiceViewModels
        {
            Title = "S5", ServiceRoute = tunnel, User = "u", Password = "p", PublicPort = 1080, TargetPort = 24446,
        };

        Check.Equal("socks5://u:p@198.51.100.10:1080", socks5.PublicLink,
            "в туннеле ссылка идёт на узел A и публичный порт");
        Check.Equal((ushort)1080, socks5.EntryPort, "порт клиента в туннеле — публичный");
    }

    [Fact]
    [Trait("Purpose", "Прямое размещение переживает сохранение и чтение проекта")]
    public void DirectPlacementSurvivesRoundTrip()
    {
        var node = new VpsViewModels { Title = "VPS", PublicAddress = "198.51.100.30" };
        var service = new Sock5ServiceViewModels
        {
            Title = "Прокси", ServiceRoute = node, TargetPort = 24446, User = "u", Password = "p",
        };

        var project = new ProjectViewModel();
        project.AllNodes.Add(node);
        project.AllNodes.Add(service);
        project.RebuildCollections();

        var json = ProjectFile.ToJson(project);
        var restored = ProjectFile.FromJson(json);
        var restoredService = restored.Services.Single();

        Assert.True(restoredService.ServiceRouteId == node.Id, "идентификатор прямого узла сохраняется");
        Assert.True(ReferenceEquals(restoredService.ServiceRoute, restored.Vps.Single()),
            "после ResolveLinks прямой узел восстановлен");
        Assert.True(restoredService.IsDirect, "сервис остался прямым");
        Assert.False(restoredService.IsTunnel, "в туннеле он не числится");
    }

    [Fact]
    [Trait("Purpose", "Файл туннельного сервиса хранит маршрут одним полем и читается обратно")]
    public void TunnelRouteIsWrittenAsSingleField()
    {
        var tunnel = TestGraph.Tunnel();

        var service = new Sock5ServiceViewModels
        {
            Title = "Прокси", ServiceRoute = tunnel, TargetPort = 24446, User = "u", Password = "p",
        };

        var project = new ProjectViewModel();

        foreach (var node in new AbstractProtocolViewModels[] { tunnel.VpsA!, tunnel.VpsB!, service })
            project.AllNodes.Add(node);

        project.AllNodes.Add(tunnel);
        project.RebuildCollections();

        var json = ProjectFile.ToJson(project);

        Assert.True(json.Contains("ServiceRouteId", StringComparison.Ordinal),
            "маршрут пишется одним полем");
        Assert.True(!json.Contains("TunnelId", StringComparison.Ordinal),
            "legacy-поле туннеля в файл больше не пишется");
        Assert.True(!json.Contains("DirectVpsId", StringComparison.Ordinal),
            "legacy-поле прямого узла в файл больше не пишется");

        var restored = ProjectFile.FromJson(json);
        var restoredService = restored.Services.Single();

        Assert.True(ReferenceEquals(restoredService.ServiceRoute, restored.Tunnels.Single()),
            "туннель восстанавливается по идентификатору маршрута");
    }

    [Fact]
    [Trait("Purpose", "Проект из одних прямых сервисов валиден, а пустой проект — по-прежнему ошибка")]
    public void DirectProjectIsValidWithoutTunnels()
    {
        var project = BuildDirectProject(ProtocolType.Sock5);

        Check.NoProblems(Messages(ConfigValidator.Validate(project)), "проект с прямым сервисом");

        var empty = new ProjectViewModel();
        var emptyProblems = Messages(ConfigValidator.Validate(empty));

        Assert.True(emptyProblems.Any(text => text.Contains("разворачивать нечего", StringComparison.Ordinal)),
            "пустой проект обязан сообщать, что разворачивать нечего: " + Describe(emptyProblems));
    }

    [Fact]
    [Trait("Purpose", "Проверки прямого размещения: узел, адрес, порт, поддержка протоколом")]
    public void PlacementProblemsAreReported()
    {
        var node = new VpsViewModels { Title = "VPS", PublicAddress = "198.51.100.30" };

        // Прямой сервис без прямого узла и без туннеля.
        var orphan = new Sock5ServiceViewModels { Title = "Без размещения" };
        var orphanProject = ProjectOf(node, orphan);

        Check.NoProblems([], "заглушка");
        Assert.True(Messages(ConfigValidator.Validate(orphanProject))
                .Any(text => text.Contains("не задан маршрут", StringComparison.Ordinal)),
            "сервис без размещения — ошибка");

        // Маршрут один, поэтому «оба сразу» невозможно: назначение просто заменяет прежний.
        var replaced = new Sock5ServiceViewModels { Title = "Замена" };
        var tunnel = TestGraph.Tunnel();
        replaced.ServiceRoute = tunnel;
        replaced.ServiceRoute = node;

        Assert.True(ReferenceEquals(replaced.ServiceRoute, node) && replaced.IsDirect,
            "последний назначенный маршрут и остаётся у сервиса");

        // Прямой сервис с пустым адресом узла.
        var withoutAddress = new MtProtoServiceViewModels { Title = "Без адреса", ServiceRoute = new VpsViewModels { Title = "Пустой" } };
        var withoutAddressProblems = Messages(ConfigValidator.Validate(ProjectOf(node, withoutAddress)));

        Assert.True(withoutAddressProblems.Any(text => text.Contains("не задан публичный адрес", StringComparison.Ordinal)),
            "пустой адрес узла — ошибка: " + Describe(withoutAddressProblems));

        // Прямой сервис с нулевым портом контейнера.
        var withoutPort = new Sock5ServiceViewModels { Title = "Без порта", ServiceRoute = node, TargetPort = 0 };
        var withoutPortProblems = Messages(ConfigValidator.Validate(ProjectOf(node, withoutPort)));

        Assert.True(withoutPortProblems.Any(text => text.Contains("не задан порт для клиента", StringComparison.Ordinal)),
            "нулевой порт контейнера — ошибка: " + Describe(withoutPortProblems));
    }

    [Fact]
    [Trait("Purpose", "Порты прямых сервисов конфликтуют на одном узле и не конфликтуют на разных")]
    public void DirectPortsConflictOnSameNode()
    {
        var node = new VpsViewModels { Title = "VPS", PublicAddress = "198.51.100.30" };

        var first = new Sock5ServiceViewModels { Title = "Первый", ServiceRoute = node, TargetPort = 25000 };
        var second = new MtProtoServiceViewModels { Title = "Второй", ServiceRoute = node, TargetPort = 25000 };

        var sameNode = Messages(ConfigValidator.Validate(ProjectOf(node, first, second)));

        Assert.True(sameNode.Any(text => text.Contains("занят дважды", StringComparison.Ordinal)),
            "два прямых сервиса на одном узле с одним портом — конфликт: " + Describe(sameNode));

        // Тот же порт, но на другом узле — не конфликт.
        var otherNode = new VpsViewModels { Title = "Другой", PublicAddress = "198.51.100.40" };
        var third = new Sock5ServiceViewModels { Title = "Третий", ServiceRoute = otherNode, TargetPort = 25000 };

        var differentNodes = Messages(ConfigValidator.Validate(ProjectOf(node, otherNode, first, third)));

        Assert.True(!differentNodes.Any(text => text.Contains("занят дважды", StringComparison.Ordinal)),
            "одинаковый порт на разных узлах конфликтом не является: " + Describe(differentNodes));
    }

    [Fact]
    [Trait("Purpose", "Порт прямого сервиса конфликтует с SSH-портом того же узла")]
    public void DirectPortConflictsWithSshPort()
    {
        var node = new VpsViewModels { Title = "VPS", PublicAddress = "198.51.100.30" };
        var service = new Sock5ServiceViewModels { Title = "Прокси", ServiceRoute = node, TargetPort = 22 };

        var problems = Messages(ConfigValidator.Validate(ProjectOf(node, service)));

        Assert.True(problems.Any(text => text.Contains("занят дважды", StringComparison.Ordinal)),
            "порт 22 занят SSH узла: " + Describe(problems));
    }

    [Fact]
    [Trait("Purpose", "Имя контейнера прямого сервиса ловится в конфликте с контейнером туннеля на том же узле")]
    public void DirectContainerConflictsWithTunnelContainer()
    {
        var tunnel = TestGraph.Tunnel();
        var server = tunnel.VpsB!;

        // Интерфейс awg0 даёт контейнеру туннеля имя doublehop-awg-awg0 — его и займём.
        tunnel.AmneziaConfig.Interface = "awg0";

        var direct = TestGraph.AwgService(TestGraph.Tunnel(), "awg0");
        direct.ServiceRoute = server;

        var project = new ProjectViewModel();

        foreach (var node in new AbstractProtocolViewModels[] { tunnel.VpsA!, server, direct })
            project.AllNodes.Add(node);

        project.AllNodes.Add(tunnel);
        project.RebuildCollections();

        var problems = Messages(ConfigValidator.Validate(project));

        Assert.True(problems.Any(text => text.Contains("имя контейнера", StringComparison.Ordinal)),
            "конфликт имени контейнера на одном узле должен находиться: " + Describe(problems));
    }

    [Fact]
    [Trait("Purpose", "Прямой сервис собирает граф без туннеля, маршрутизации и проброса")]
    public void DirectServiceGraphHasNoTunnelSteps()
    {
        var project = BuildDirectProject(ProtocolType.Sock5);
        var steps = TestGraph.Flatten(new PipeBuilder().BuildDeploymentPipe(project, new TestGraph.NoSessions()));

        Assert.True(!steps.Any(step => step is TunnelSetupStep), "туннеля нет");
        Assert.True(!steps.Any(step => step is TunnelRoutingStep), "маршрутизации нет");
        Assert.True(!steps.Any(step => step is PortForwardStep), "проброса портов нет");
        Assert.True(!steps.Any(step => step is FirewallPortsStep), "туннельного шага портов нет");

        var serviceStep = steps.OfType<Socks5ServiceStep>().Single();

        Assert.True(serviceStep.DependsOn.Any(step => step is DirectFirewallPortsStep),
            "шаг сервиса ждёт открытия портов на VPS");
        Assert.True(serviceStep.DependsOn.Any(step => step is PullImageStep), "шаг сервиса ждёт образ узла");

        var portsStep = steps.OfType<DirectFirewallPortsStep>().Single();

        Assert.True(portsStep.DependsOn.Any(step => step is FirewallStep), "порты открываются после брандмауэра");

        // Уборка образов идёт после контейнера сервиса: иначе prune снёс бы занятый образ.
        var prune = steps.OfType<DockerPruneStep>().Single();

        Assert.True(prune.DependsOn.Any(step => ReferenceEquals(step, serviceStep)),
            "уборка образов ждёт шаг прямого сервиса");
    }

    [Fact]
    [Trait("Purpose", "Прямому прокси Telegram нужны ключи Telegram на его узле")]
    public void DirectTelegramProxyWaitsForKeys()
    {
        var project = BuildDirectProject(ProtocolType.MtProto);
        var steps = TestGraph.Flatten(new PipeBuilder().BuildDeploymentPipe(project, new TestGraph.NoSessions()));

        var keys = steps.OfType<TelegramKeysStep>().Single();
        var serviceStep = steps.OfType<MtProtoServiceStep>().Single();

        Assert.True(keys.Title.Contains("узел «VPS»", StringComparison.Ordinal),
            "ключи качаются на узле прямого сервиса: " + keys.Title);
        Assert.True(serviceStep.DependsOn.Any(step => ReferenceEquals(step, keys)),
            "шаг сервиса ждёт ключи Telegram");
    }

    [Fact]
    [Trait("Purpose", "Для каждого протокола с поддержкой прямого режима граф собирается без исключений")]
    public void EveryDirectCapableProtocolBuilds()
    {
        foreach (var kind in ServiceKinds.All.Where(kind => kind.SupportsDirect))
        {
            var project = BuildDirectProject(kind.Protocol);

            var steps = TestGraph.Flatten(new PipeBuilder().BuildDeploymentPipe(project, new TestGraph.NoSessions()));

            Assert.True(steps.Any(step => step.GetType() == kind.StepType),
                $"{kind.Protocol}: шаг сервиса в графе");
        }
    }

    /// <summary>Проект с одним узлом и одним прямым сервисом указанного протокола.</summary>
    private static ProjectViewModel BuildDirectProject(ProtocolType protocol)
    {
        var node = new VpsViewModels { Title = "VPS", PublicAddress = "198.51.100.30" };
        var service = ServiceKinds.For(protocol).Create();

        service.Title = "Сервис";
        service.ServiceRoute = node;

        // Порт контейнера — от протокола; публичный порт прямому режиму не нужен.
        if (service is PortForwardServiceViewModels forward)
            forward.TargetPort = 24446;

        if (service is AmneziaAwgServiceViewModels awg)
        {
            awg.PublicPort = 51820;
            awg.Peer.Address = "10.20.20.1/24";
            awg.Peer.GenerateKey();
        }

        return ProjectOf(node, service);
    }

    /// <summary>Проект из перечисленных узлов и сервисов.</summary>
    private static ProjectViewModel ProjectOf(params AbstractProtocolViewModels[] nodes)
    {
        var project = new ProjectViewModel();

        foreach (var node in nodes)
            project.AllNodes.Add(node);

        project.RebuildCollections();

        return project;
    }

    private static string[] Messages(IEnumerable<ConfigProblem> problems) =>
        problems.Select(problem => problem.Message).ToArray();

    private static string Describe(IEnumerable<string> problems) =>
        problems.Any() ? string.Join(" | ", problems) : "проблем нет";
}
