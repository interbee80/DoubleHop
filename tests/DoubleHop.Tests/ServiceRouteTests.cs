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
using DoubleHop.Core.Serialization;
using DoubleHop.Core.Services;

namespace DoubleHop.Tests;

/// <summary>
/// Единый маршрут сервиса: одно поле вместо двух ссылок, с чтением прежних форматов файла.
/// </summary>
/// <remarks>
/// Маршрут бывает двух видов (туннель или VPS), и весь код различает их проверкой типа.
/// Тесты держат три вещи, которые легко сломать при таком переходе: синхронизацию
/// идентификатора маршрута, чтение старых файлов и неизменность поведения обоих режимов.
/// </remarks>
[Collection(LocalizationCollection.Name)]
public class ServiceRouteTests
{
    public ServiceRouteTests()
    {
        // Тексты шагов и проверок приходят из файла языка — берём эталонный английский.
        TestLanguage.EnsureEnglish();
    }

    [Fact]
    [Trait("Purpose", "Туннель и VPS — оба маршруты: интерфейс отдаёт их идентификатор и название")]
    public void RouteTypesImplementInterface()
    {
        var tunnel = new TunnelViewModels { Title = "Туннель" };
        var node = new VpsViewModels { Title = "VPS" };

        IServiceRoute tunnelRoute = tunnel;
        IServiceRoute nodeRoute = node;

        Assert.True(ReferenceEquals(tunnelRoute, tunnel), "туннель годится как маршрут");
        Assert.True(ReferenceEquals(nodeRoute, node), "узел тоже годится как маршрут");
        Check.Equal(tunnel.Id, tunnelRoute.Id, "идентификатор маршрута-туннеля");
        Check.Equal("Туннель", tunnelRoute.Title, "название маршрута-туннеля");
        Check.Equal(node.Id, nodeRoute.Id, "идентификатор маршрута-узла");
        Check.Equal("VPS", nodeRoute.Title, "название маршрута-узла");
    }

    [Fact]
    [Trait("Purpose", "Назначение маршрута синхронизирует ServiceRouteId, снятие — очищает")]
    public void AssigningRouteKeepsIdentifierInSync()
    {
        var tunnel = TestGraph.Tunnel();
        var service = new Sock5ServiceViewModels { Title = "Прокси" };

        Assert.True(service.ServiceRouteId is null, "у нового сервиса маршрута нет");

        service.ServiceRoute = tunnel;

        Check.Equal(tunnel.Id, service.ServiceRouteId, "идентификатор маршрута записан");
        Assert.True(service.IsTunnel, "вид маршрута — туннель");
        Assert.False(service.IsDirect, "прямым он при этом не является");

        service.ServiceRoute = tunnel.VpsB;

        Check.Equal(tunnel.VpsB!.Id, service.ServiceRouteId, "идентификатор сменился вместе с маршрутом");
        Assert.True(service.IsDirect, "вид маршрута — прямой VPS");
        Assert.False(service.IsTunnel, "в туннеле он уже не числится");

        service.ServiceRoute = null;

        Assert.True(service.ServiceRouteId is null, "снятие маршрута очищает идентификатор");
        Check.Equal("", service.EntryHost, "у сервиса без маршрута адреса нет");
    }

    [Fact]
    [Trait("Purpose", "EntryHost берётся из узла A туннеля или из адреса прямого VPS и следит за изменениями")]
    public void EntryHostFollowsRoute()
    {
        var tunnel = TestGraph.Tunnel();
        var service = new Sock5ServiceViewModels { Title = "Прокси", ServiceRoute = tunnel };

        Check.Equal("198.51.100.10", service.EntryHost, "туннель: адрес узла A");

        // SSH-адрес узла A переопределяет публичный — правило одно на весь проект.
        tunnel.VpsA!.Ssh.Host = "entry.example.com";

        Check.Equal("entry.example.com", service.EntryHost, "туннель: SSH-адрес стороны A");

        // Смена стороны A у туннеля-маршрута тоже доходит до адреса.
        var notified = new List<string?>();
        service.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        tunnel.VpsA = new VpsViewModels { Title = "A2", PublicAddress = "198.51.100.50" };

        Check.Equal("198.51.100.50", service.EntryHost, "новая сторона A");
        Assert.True(notified.Contains(nameof(AbstractServiceViewModels.EntryHost)),
            "смена стороны A обязана уведомить EntryHost");

        // Прямой маршрут: адрес берётся у самого узла и следит за его SSH-адресом.
        var node = new VpsViewModels { Title = "VPS", PublicAddress = "198.51.100.30" };
        service.ServiceRoute = node;

        Check.Equal("198.51.100.30", service.EntryHost, "прямой: публичный адрес узла");

        node.Ssh.Host = "vps.example.com";

        Check.Equal("vps.example.com", service.EntryHost, "прямой: SSH-адрес узла переопределяет публичный");
    }

    [Fact]
    [Trait("Purpose", "Порт клиента зависит от вида маршрута: в туннеле публичный, напрямую — порт контейнера")]
    public void EntryPortDependsOnRouteKind()
    {
        var tunnel = TestGraph.Tunnel();
        var service = new Sock5ServiceViewModels
        {
            Title = "Прокси", ServiceRoute = tunnel, PublicPort = 1080, TargetPort = 24446,
        };

        Check.Equal((ushort)1080, service.EntryPort, "в туннеле — публичный порт");

        service.ServiceRoute = tunnel.VpsB;

        Check.Equal((ushort)24446, service.EntryPort, "напрямую — порт контейнера");
    }

    [Fact]
    [Trait("Purpose", "Файл проекта хранит маршрут одним полем, без legacy TunnelId и DirectVpsId")]
    public void FileStoresSingleRouteId()
    {
        var project = MixedProject(out _, out _);

        var json = ProjectFile.ToJson(project);

        Assert.True(json.Contains("\"ServiceRouteId\"", StringComparison.Ordinal), "маршрут пишется одним полем");
        Assert.False(json.Contains("\"TunnelId\"", StringComparison.Ordinal), "legacy-поля туннеля в файле нет");
        Assert.False(json.Contains("\"DirectVpsId\"", StringComparison.Ordinal), "legacy-поля прямого узла в файле нет");

        var restored = ProjectFile.FromJson(json);

        foreach (var service in restored.Services)
            Assert.True(service.ServiceRoute is not null, $"сервис «{service.Title}» должен получить маршрут");
    }

    [Fact]
    [Trait("Purpose", "Старый файл с TunnelId читается и при сохранении мигрирует на ServiceRouteId")]
    public void LegacyTunnelIdIsReadAndMigrated()
    {
        var project = MixedProject(out var tunnelService, out _);

        var legacy = ProjectFile.ToJson(project)
            .Replace("\"ServiceRouteId\"", "\"TunnelId\"", StringComparison.Ordinal);

        Assert.True(legacy.Contains("\"TunnelId\"", StringComparison.Ordinal), "файл должен содержать legacy-поле");

        var restored = ProjectFile.FromJson(legacy);
        var restoredService = restored.Services.Single(service => service.Id == tunnelService.Id);

        Assert.True(ReferenceEquals(restoredService.ServiceRoute, restored.Tunnels.Single()),
            "туннель подставляется по legacy-идентификатору");

        var rewritten = ProjectFile.ToJson(restored);

        Assert.True(rewritten.Contains("\"ServiceRouteId\"", StringComparison.Ordinal),
            "после сохранения маршрут пишется новым полем");
        Assert.False(rewritten.Contains("\"TunnelId\"", StringComparison.Ordinal),
            "legacy-поле при сохранении не возвращается");
    }

    [Fact]
    [Trait("Purpose", "Старый файл с DirectVpsId читается и тоже мигрирует на ServiceRouteId")]
    public void LegacyDirectVpsIdIsReadAndMigrated()
    {
        var project = MixedProject(out _, out var directService);

        var legacy = ProjectFile.ToJson(project)
            .Replace("\"ServiceRouteId\"", "\"DirectVpsId\"", StringComparison.Ordinal);

        var restored = ProjectFile.FromJson(legacy);
        var restoredService = restored.Services.Single(service => service.Id == directService.Id);

        Assert.True(restoredService.IsDirect, "прямое размещение восстановлено по legacy-идентификатору");

        var rewritten = ProjectFile.ToJson(restored);

        Assert.False(rewritten.Contains("\"DirectVpsId\"", StringComparison.Ordinal),
            "legacy-поле при сохранении не возвращается");
    }

    [Fact]
    [Trait("Purpose", "Ненайденный идентификатор маршрута не роняет загрузку: маршрут остаётся пустым")]
    public void UnknownRouteIdLeavesRouteEmpty()
    {
        var project = MixedProject(out var tunnelService, out _);

        var broken = ProjectFile.ToJson(project).Replace(
            $"\"ServiceRouteId\": \"{tunnelService.ServiceRouteId}\"",
            $"\"ServiceRouteId\": \"{Guid.NewGuid()}\"",
            StringComparison.OrdinalIgnoreCase);

        var restored = ProjectFile.FromJson(broken);
        var restoredService = restored.Services.Single(service => service.Id == tunnelService.Id);

        Assert.True(restoredService.ServiceRoute is null, "маршрут не найден — остаётся пустым");
    }

    [Fact]
    [Trait("Purpose", "Из двух legacy-полей выигрывает прямое размещение — прежний приоритет сохранён")]
    public void BothLegacyFieldsPreferDirectPlacement()
    {
        var project = MixedProject(out var tunnelService, out var directService);
        var directNodeId = directService.ServiceRoute!.Id;

        // Снимаем новое поле и оставляем оба legacy: так выглядел файл промежуточной версии.
        // Замену проверяем: иначе тест прошёл бы на файле без legacy-полей вовсе.
        var json = ProjectFile.ToJson(project)
            .Replace(
                $"\"ServiceRouteId\": \"{tunnelService.ServiceRouteId}\"",
                $"\"DirectVpsId\": \"{directNodeId}\", \"TunnelId\": \"{tunnelService.ServiceRouteId}\"",
                StringComparison.OrdinalIgnoreCase);

        Assert.True(json.Contains("\"DirectVpsId\"", StringComparison.Ordinal), "в файле должно остаться прямое legacy-поле");
        Assert.True(json.Contains("\"TunnelId\"", StringComparison.Ordinal), "в файле должно остаться туннельное legacy-поле");

        var restored = ProjectFile.FromJson(json);
        var restoredService = restored.Services.Single(service => service.Id == tunnelService.Id);

        Check.Equal(directNodeId, restoredService.ServiceRoute?.Id,
            "при двух legacy-полях побеждает прямое размещение — как было до перехода на один идентификатор");
        Assert.True(restoredService.IsDirect, "маршрут прямой");
    }

    [Fact]
    [Trait("Purpose", "Приоритет источников маршрута: ServiceRouteId, затем legacy TunnelId")]
    public void RouteIdWinsOverLegacyFields()
    {
        var project = MixedProject(out var tunnelService, out _);

        // Второй туннель: по нему смотрим, что выбрался именно ServiceRouteId, а не legacy.
        var otherTunnel = TestGraph.Tunnel();

        foreach (var node in new AbstractProtocolViewModels[] { otherTunnel.VpsA!, otherTunnel.VpsB!, otherTunnel })
            project.AllNodes.Add(node);

        project.RebuildCollections();

        var json = ProjectFile.ToJson(project).Replace(
            $"\"ServiceRouteId\": \"{tunnelService.ServiceRouteId}\"",
            $"\"ServiceRouteId\": \"{tunnelService.ServiceRouteId}\", \"TunnelId\": \"{otherTunnel.Id}\"",
            StringComparison.OrdinalIgnoreCase);

        var restored = ProjectFile.FromJson(json);
        var restoredService = restored.Services.Single(service => service.Id == tunnelService.Id);

        Check.Equal(tunnelService.ServiceRouteId, restoredService.ServiceRoute?.Id,
            "побеждает идентификатор маршрута, legacy-поле игнорируется");
    }

    [Fact]
    [Trait("Purpose", "Включённый сервис без маршрута — ошибка конфигурации, а не тихий пропуск")]
    public void ServiceWithoutRouteIsInvalid()
    {
        var node = new VpsViewModels { Title = "VPS", PublicAddress = "198.51.100.30" };
        var service = new Sock5ServiceViewModels { Title = "Без маршрута" };

        var project = new ProjectViewModel();
        project.AllNodes.Add(node);
        project.AllNodes.Add(service);
        project.RebuildCollections();

        var problems = ConfigValidator.Validate(project)
            .Select(problem => problem.Message)
            .ToArray();

        Assert.True(problems.Any(text => text.Contains("не задан маршрут", StringComparison.Ordinal)),
            "сервис без маршрута должен быть назван: " + string.Join(" | ", problems));
    }

    [Fact]
    [Trait("Purpose", "Смешанный проект: прямые и туннельные шаги не зависят друг от друга")]
    public void MixedProjectKeepsBranchesSeparate()
    {
        var project = MixedProject(out var tunnelService, out var directService);
        var steps = TestGraph.Flatten(new PipeBuilder().BuildDeploymentPipe(project, new TestGraph.NoSessions()));

        var tunnelStep = steps.Single(step => step is TproxyServiceStep or Socks5ServiceStep && step.Title.Contains("в туннеле"));
        var directStep = steps.Single(step => step.GetType() == ServiceKinds.For(directService).StepType);

        Assert.True(tunnelStep.DependsOn.Any(step => step is TunnelRoutingStep) ||
                    tunnelStep.DependsOn.Any(step => step is TelegramKeysStep) ||
                    tunnelStep.DependsOn.Any(step => step is PullImageStep),
            "туннельный шаг ждёт свои зависимости");

        // Прямой шаг ничего не ждёт из туннельной ветки: ни туннеля, ни маршрутизации, ни проброса.
        Assert.True(directStep.DependsOn.All(step =>
                step is not TunnelSetupStep and not TunnelRoutingStep and not PortForwardStep),
            "прямой шаг не зависит от туннельных шагов");

        // И наоборот: туннельная ветка не создаёт шагов ради прямого сервиса.
        var directNodeId = ((VpsViewModels)directService.ServiceRoute!).Id;
        var tunnelNodes = project.Tunnels.SelectMany(tunnel => new[] { tunnel.VpsA?.Id, tunnel.VpsB?.Id });

        Assert.True(!tunnelNodes.Contains(directNodeId), "прямой узел не входит в туннель");
    }

    [Fact]
    [Trait("Purpose", "Правила броска: маршрут принимает туннель и VPS, но не сервис")]
    public void DropRulesAcceptOnlyRoutes()
    {
        var tunnel = new TunnelViewModels { Title = "Туннель" };
        var node = new VpsViewModels { Title = "VPS" };
        var service = new Sock5ServiceViewModels { Title = "Сервис" };

        Assert.True(ServiceRouteRules.AcceptsRoute(tunnel), "туннель принимается как маршрут");
        Assert.True(ServiceRouteRules.AcceptsRoute(node), "VPS принимается как маршрут");
        Assert.False(ServiceRouteRules.AcceptsRoute(service), "сервис маршрутом не является");
        Assert.False(ServiceRouteRules.AcceptsRoute(null), "пустое перетаскивание не принимается");

        // Места с конкретным протоколом работают по-прежнему.
        Assert.True(ServiceRouteRules.AcceptsNode(node, ProtocolType.Vps), "VPS принимается в ссылку на VPS");
        Assert.False(ServiceRouteRules.AcceptsNode(tunnel, ProtocolType.Vps), "туннель в ссылку на VPS не годится");
        Assert.True(ServiceRouteRules.AcceptsNode(service, null), "пустой протокол принимает любой узел");
    }

    /// <summary>Проект: один туннель с туннельным сервисом и отдельный узел с прямым сервисом.</summary>
    private static ProjectViewModel MixedProject(
        out AbstractServiceViewModels tunnelService,
        out AbstractServiceViewModels directService)
    {
        var tunnel = TestGraph.Tunnel();

        var inTunnel = new Sock5ServiceViewModels
        {
            Title = "Прокси в туннеле",
            ServiceRoute = tunnel,
            PublicPort = 1080,
            TargetPort = 24446,
            User = "u",
            Password = "p",
        };

        var directNode = new VpsViewModels { Title = "Прямой VPS", PublicAddress = "198.51.100.30" };

        var direct = new MtProtoServiceViewModels
        {
            Title = "Прокси напрямую",
            ServiceRoute = directNode,
            TargetPort = 24445,
            Tag = "",
        };

        tunnelService = inTunnel;
        directService = direct;

        var project = new ProjectViewModel();

        foreach (var node in new AbstractProtocolViewModels[]
                 {
                     tunnel.VpsA!, tunnel.VpsB!, directNode, tunnel, inTunnel, direct,
                 })
        {
            project.AllNodes.Add(node);
        }

        project.RebuildCollections();

        return project;
    }
}
