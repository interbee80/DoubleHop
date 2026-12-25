using System;
using System.Collections.Generic;
using System.Linq;
using DoubleHop.Core.Deployment;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Steps;
using DoubleHop.Core.Deployment.Validation;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Models.Sharing;
using DoubleHop.Core.Services;

namespace DoubleHop.Tests;

/// <summary>
/// AmneziaWG напрямую на VPS: контейнер и выход клиентского трафика в интернет на одном узле.
/// </summary>
/// <remarks>
/// Флага «можно напрямую» для AWG мало: без NAT и разрешённого форварда клиент подключится и
/// не получит интернета — снаружи это неотличимо от «провайдер блокирует». Поэтому тесты
/// держат и состав графа (шаг маршрутизации после контейнера), и текст команды NAT.
/// </remarks>
[Collection(LocalizationCollection.Name)]
public class AwgDirectTests
{
    public AwgDirectTests()
    {
        // Тексты шагов и проверок приходят из файла языка — берём эталонный английский.
        TestLanguage.EnsureEnglish();
    }

    [Fact]
    [Trait("Purpose", "AWG допускает прямой режим и проект «VPS + AWG напрямую» проходит проверку")]
    public void DirectAwgIsSupportedAndValid()
    {
        Assert.True(ServiceKinds.For(ProtocolType.AmneziaWg).SupportsDirect, "AWG поддерживает прямой режим");

        var project = DirectAwgProject(out _, out _);
        var problems = Messages(ConfigValidator.Validate(project));

        Assert.True(!problems.Any(text => text.Contains("does not support direct deployment", StringComparison.Ordinal)),
            "прямой AWG не должен считаться неподдерживаемым: " + Describe(problems));
        Assert.True(!problems.Any(text => text.Contains("client port is not set", StringComparison.Ordinal)),
            "порт у AWG задан — ругаться не на что: " + Describe(problems));
        Check.NoProblems(problems, "проект с прямым AWG");
    }

    [Fact]
    [Trait("Purpose", "В прямом режиме за контейнером AWG идёт шаг маршрутизации, туннельных шагов нет")]
    public void DirectAwgGraphHasRoutingAfterContainer()
    {
        var project = DirectAwgProject(out _, out _);
        var steps = TestGraph.Flatten(new PipeBuilder().BuildDeploymentPipe(project, new TestGraph.NoSessions()));

        var container = steps.OfType<AwgServiceStep>().Single();
        var routing = steps.OfType<DirectRoutingStep>().Single();

        Assert.True(ReferenceEquals(routing.DependsOn.Single(), container),
            "маршрутизация включается после того, как поднят интерфейс сервиса");

        Assert.True(!steps.Any(step => step is TunnelSetupStep), "туннеля в прямом режиме нет");
        Assert.True(!steps.Any(step => step is TunnelRoutingStep), "туннельной маршрутизации нет");
        Assert.True(!steps.Any(step => step is PortForwardStep), "проброса портов нет");
    }

    [Fact]
    [Trait("Purpose", "Команда прямого NAT: форвардинг, форвард в WAN, MASQUERADE, идемпотентно и без eth0")]
    public void DirectRoutingCommandIsComplete()
    {
        var command = DirectRoutingStep.Command("awg1", ["10.20.20.0/24"]);

        Assert.True(command.Contains("net.ipv4.ip_forward=1", StringComparison.Ordinal), "форвардинг включается явно");
        Assert.True(command.Contains("\"$WAN\"", StringComparison.Ordinal), "внешний интерфейс берётся из default-маршрута");
        Assert.True(command.Contains("ip route show default", StringComparison.Ordinal), "имя WAN читается из таблицы маршрутов");
        Assert.True(command.Contains("iptables -t nat -C POSTROUTING -s 10.20.20.0/24", StringComparison.Ordinal),
            "перед добавлением NAT проверяется наличие правила");
        Assert.True(command.Contains("-j MASQUERADE", StringComparison.Ordinal), "трафик клиентов маскируется");
        Assert.True(command.Contains("ufw route allow from 10.20.20.0/24 in on 'awg1' out on \"$WAN\"", StringComparison.Ordinal),
            "форвард разрешается через ufw с ограничением по подсети");
        Assert.True(command.Contains("iptables -C FORWARD -i 'awg1' -o \"$WAN\" -s 10.20.20.0/24", StringComparison.Ordinal),
            "без ufw форвард разрешается правилом iptables");
        Assert.True(command.Contains("--state ESTABLISHED,RELATED", StringComparison.Ordinal),
            "обратный трафик клиентов разрешается отдельно");
        // Финального `true` быть не должно: иначе провал правил скрыт.
        Assert.False(command.EndsWith("true", StringComparison.Ordinal),
            "команда не должна маскировать неудачу: " + command);
        Assert.True(command.Contains("[ -n \"$WAN\" ]", StringComparison.Ordinal),
            "пустой маршрут по умолчанию — ошибка шага, а не правило с пустым интерфейсом");

        Assert.False(command.Contains("eth0", StringComparison.Ordinal), "имя интерфейса не захардкожено");
        Assert.False(command.Contains("lookup 100", StringComparison.Ordinal),
            "отдельная таблица маршрутизации в прямом режиме не нужна");
    }

    [Fact]
    [Trait("Purpose", "Ссылка прямого AWG указывает на адрес VPS и порт прослушивания")]
    public void DirectAwgSharePointsToVps()
    {
        var project = DirectAwgProject(out var node, out var service);
        _ = project;

        var configShare = ShareFactory.For(service).OfType<ConfigShare>().FirstOrDefault();

        Check.NotNull(configShare, "у пира должен быть файл конфигурации");
        Assert.True(configShare!.Payload.Contains($"Endpoint = {node.ClientAddress}:{service.PublicPort}", StringComparison.Ordinal),
            "клиент идёт на адрес VPS и порт прослушивания: " + configShare.Payload);
        Assert.True(configShare.Payload.Contains($"AllowedIPs = {Consts.Network.AllowedAllIpv4}", StringComparison.Ordinal),
            "весь IPv4-трафик клиента уходит в AWG — иначе «интернет через VPS» не проверить");
        Assert.False(configShare.Payload.Contains("::/0", StringComparison.Ordinal),
            "IPv6 в пайпе не настраивается: ::/0 отправлял бы трафик в никуда");
    }

    [Fact]
    [Trait("Purpose", "Туннельный AWG не изменился: маршрутизация туннельная, прямой шаг не появляется")]
    public void TunnelAwgKeepsTunnelRouting()
    {
        var tunnel = TestGraph.Tunnel();
        var service = TestGraph.AwgService(tunnel);
        service.ServiceRoute = tunnel;

        var project = new ProjectViewModel();

        foreach (var node in new AbstractProtocolViewModels[] { tunnel.VpsA!, tunnel.VpsB!, tunnel, service })
            project.AllNodes.Add(node);

        project.RebuildCollections();

        var steps = TestGraph.Flatten(new PipeBuilder().BuildDeploymentPipe(project, new TestGraph.NoSessions()));

        Assert.True(steps.Any(step => step is TunnelRoutingStep), "туннельная маршрутизация на месте");
        Assert.True(!steps.Any(step => step is DirectRoutingStep), "прямого NAT в туннельной ветке нет");
    }

    [Fact]
    [Trait("Purpose", "Прямые правила ufw помечены своим комментарием и не снимают правила туннеля")]
    public void DirectFirewallRulesUseOwnComment()
    {
        Assert.True(Consts.Markers.FirewallDirectComment != Consts.Markers.FirewallTunnelComment,
            "комментарии правил обязаны различаться");

        // На узле есть туннель, открывший 8080/tcp: его правило трогать нельзя.
        var command = DirectFirewallPortsStep.Command(
            new (ushort Port, string Transport)[] { (80, "tcp") },
            new (ushort Port, string Transport)[] { (8080, "tcp") },
            new FirewallPortsStepOptions());

        Assert.True(command.Contains(Consts.Markers.FirewallDirectComment, StringComparison.Ordinal),
            "прямые правила помечаются своим комментарием: " + command);

        // Правило открытия нельзя помечать туннельным комментарием — иначе следующий прогон
        // туннельного шага снял бы его как своё.
        Assert.False(command.Contains($"comment '{Consts.Markers.FirewallTunnelComment}'", StringComparison.Ordinal),
            "новые правила не помечаются туннельным комментарием: " + command);

        // Старые прямые правила с туннельной пометкой снимаются точечно — только открытые
        // «для всех» и не принадлежащие туннелю сейчас.
        Assert.True(command.Contains("grep -F 'Anywhere'", StringComparison.Ordinal),
            "уборка прошлых правил ограничена правилами «для всех»: " + command);
        Assert.True(command.Contains("-v keep='8080/tcp'", StringComparison.Ordinal),
            "порты туннеля на этом узле уборке известны: " + command);
        Assert.True(command.Contains("!($3 in R)", StringComparison.Ordinal),
            "порт сравнивается по полю вывода ufw, а не по подстроке: " + command);
        Assert.False(command.Contains("grep -F '80/tcp'", StringComparison.Ordinal),
            "поиск подстрокой принял бы 8080/tcp за 80/tcp: " + command);
        Assert.False(command.EndsWith("true", StringComparison.Ordinal),
            "команда не должна маскировать неудачу открытия порта: " + command);
    }

    [Fact]
    [Trait("Purpose", "Флаг прямого режима проверяется подменой: сообщение называет протокол и не каскадит")]
    public void UnsupportedDirectIsReportedWithProtocolTitle()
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

        var problems = Messages(ConfigValidator.Validate(project, _ => false));

        var message = problems.SingleOrDefault(text => text.Contains("does not support direct deployment", StringComparison.Ordinal));

        Assert.True(message is not null, "неподдерживаемый прямой режим должен быть назван: " + Describe(problems));
        Assert.True(message!.Contains("Socks5", StringComparison.Ordinal),
            "в сообщении — имя протокола из реестра, а не значение перечисления: " + message);
        Assert.False(message.Contains("Sock5", StringComparison.Ordinal),
            "сырое имя перечисления в сообщении остаться не должно: " + message);

        // После такой ошибки по тому же сервису не сыплются следующие проверки.
        Check.Equal(1, problems.Length, "одна ошибка на сервис, без каскада: " + Describe(problems));

        // И в граф такой сервис не попадает.
        var steps = TestGraph.Flatten(new PipeBuilder().BuildDeploymentPipe(
            project, new TestGraph.NoSessions(), supportsDirect: _ => false));

        Assert.True(!steps.Any(step => step is Socks5ServiceStep), "шаг неподдерживаемого прямого сервиса не строится");
    }

    [Fact]
    [Trait("Purpose", "Без портов шаг всё равно снимает прежние прямые правила")]
    public void DirectFirewallCleansRulesEvenWithoutPorts()
    {
        var command = DirectFirewallPortsStep.Command([], [], new FirewallPortsStepOptions());

        Assert.True(command.Contains(Consts.Markers.FirewallDirectComment, StringComparison.Ordinal),
            "прежние прямые правила снимаются даже когда открывать нечего: " + command);
        Assert.False(command.Contains("ufw allow", StringComparison.Ordinal),
            "новых правил при пустом списке портов не появляется: " + command);
    }

    [Fact]
    [Trait("Purpose", "Заголовок шага различает интерфейсы: два прямых AWG на узле не сливаются")]
    public void DirectRoutingTitleNamesInterface()
    {
        var node = new VpsViewModels { Title = "VPS", PublicAddress = "198.51.100.30" };
        var sessions = new TestGraph.NoSessions();

        var first = new DirectRoutingStep(node, "awg1", ["10.20.20.0/24"], sessions);
        var second = new DirectRoutingStep(node, "awg2", ["10.21.21.0/24"], sessions);

        Assert.True(first.Title.Contains("awg1", StringComparison.Ordinal), "в заголовке есть интерфейс: " + first.Title);
        Assert.False(first.Title == second.Title, "два интерфейса на одном узле дают разные заголовки");
    }

    /// <summary>Проект: один VPS и AWG-сервис с прямым размещением на нём.</summary>
    private static ProjectViewModel DirectAwgProject(out VpsViewModels node, out AmneziaAwgServiceViewModels service)
    {
        node = new VpsViewModels { Title = "VPS", PublicAddress = "198.51.100.30" };

        service = new AmneziaAwgServiceViewModels
        {
            Title = "AWG",
            PublicPort = 51820,
            ServiceRoute = node,
        };

        service.AmneziaConfig.Interface = "awg1";
        service.Peer.Address = "10.20.20.1/24";
        service.Peer.GenerateKey();
        service.AddPeer.Execute(null);

        var project = new ProjectViewModel();
        project.AllNodes.Add(node);
        project.AllNodes.Add(service);
        project.RebuildCollections();

        return project;
    }

    private static string[] Messages(IEnumerable<ConfigProblem> problems) =>
        problems.Select(problem => problem.Message).ToArray();

    private static string Describe(IEnumerable<string> problems) =>
        problems.Any() ? string.Join(" | ", problems) : "проблем нет";
}
