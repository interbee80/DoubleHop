using System;
using System.Collections.Generic;
using System.Linq;
using DoubleHop.Core2.Deployment;
using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Deployment.Steps;
using DoubleHop.Core2.Models;
using DoubleHop.Core2.Models.Services;

namespace DoubleHop.Tests;

/// <summary>
/// Настройки развёртывания одним объектом и поведение модели при удалении и выборе портов.
/// </summary>
/// <remarks>
/// Здесь же закреплено, что модель больше не показывает диалогов: «можно ли удалить» решается
/// в Core2, а окно с вопросом — в приложении.
/// </remarks>
public class DeploymentOptionsTests
{
    [Fact]
    [Trait("Purpose", "Настройки всех шагов собраны в один объект и имеют значения по умолчанию")]
    public void DefaultsCoverEveryStep()
    {
        var options = new DeploymentOptions();

        Check.NotNull(options.Docker, "Docker");
        Check.NotNull(options.Disk, "Disk");
        Check.NotNull(options.Firewall, "Firewall");
        Check.NotNull(options.FirewallPorts, "FirewallPorts");
        Check.NotNull(options.ContainerReset, "ContainerReset");
        Check.NotNull(options.Pull, "Pull");
        Check.NotNull(options.Prune, "Prune");
        Check.NotNull(options.Tunnel, "Tunnel");
        Check.NotNull(options.Routing, "Routing");
        Check.NotNull(options.AwgService, "AwgService");
        Check.NotNull(options.Tproxy, "Tproxy");
        Check.NotNull(options.PortForward, "PortForward");
        Check.NotNull(options.TelegramKeys, "TelegramKeys");
        Check.NotNull(options.Mtproto, "Mtproto");
        Check.NotNull(options.Socks5, "Socks5");
        Check.NotNull(options.Vless, "Vless");

        Assert.True(options.PruneImages, "уборка образов включена по умолчанию");
    }

    [Fact]
    [Trait("Purpose", "Сборщик пайпа принимает один объект настроек, а не двадцать параметров")]
    public void PipeBuilderAcceptsSingleOptionsObject()
    {
        var tunnel = TestGraph.Tunnel();

        var project = new ProjectViewModel();
        project.AllNodes.Add(tunnel.VpsA!);
        project.AllNodes.Add(tunnel.VpsB!);
        project.AllNodes.Add(tunnel);
        project.RebuildCollections();

        var root = new PipeBuilder().BuildDeploymentPipe(project, new TestGraph.NoSessions());
        var steps = TestGraph.Flatten(root);

        Assert.True(steps.Count > 0, "граф разворачивания должен собраться с настройками по умолчанию");
        Assert.True(steps.Any(step => step is DockerPruneStep),
            "уборка образов по умолчанию включена, значит шаг есть в графе");

        var checkOnly = TestGraph.Flatten(new PipeBuilder().BuildCheckPipe(project.Vps, new TestGraph.NoSessions()));

        Assert.True(checkOnly.Count > 0, "проверочный пайп тоже собирается по настройкам по умолчанию");
    }

    [Fact]
    [Trait("Purpose", "Порт на B выводится из Id: не меняется между запусками и различается у разных Id")]
    public void TargetPortIsDeterministicFromId()
    {
        // Идентификаторы фиксированные: тест не должен зависеть от случая. На случайных Guid
        // проверка «два сервиса получили разные порты» падала бы примерно раз в 20 000 прогонов.
        var first = Guid.Parse("5f1c8b2e-8a4d-4b3f-9c1e-2d7a6b4c9e11");
        var second = Guid.Parse("b7a3d9c4-1e6f-4a2b-8d5c-3f9e0a7b1c22");
        var third = Guid.Parse("9d2e4f61-7c3a-45b8-a1d6-8e0f2b3c4d33");

        // Значения закреплены явно: если формула поменяется, это будет видно, а не «порт другой — ну и ладно».
        Check.Equal((ushort)25012, PortForwardServiceViewModels.SuggestedFor(first), "порт для первого Id");
        Check.Equal((ushort)23084, PortForwardServiceViewModels.SuggestedFor(second), "порт для второго Id");
        Check.Equal((ushort)31569, PortForwardServiceViewModels.SuggestedFor(third), "порт для третьего Id");

        // Повторный расчёт по тому же Id даёт то же значение: именно на это опирается
        // «порт не меняется между запусками приложения до сохранения проекта».
        Check.Equal(PortForwardServiceViewModels.SuggestedFor(first), PortForwardServiceViewModels.SuggestedFor(first),
            "повторный расчёт по тому же Id");

        foreach (var id in new[] { first, second, third })
        {
            var port = PortForwardServiceViewModels.SuggestedFor(id);

            Assert.True(port is >= 20000 and < 40000, $"порт в диапазоне 20000–39999: {port}");
        }

        // Модель берёт порт из своего идентификатора в конструкторе. Id, заданный уже
        // после создания (объектный инициализатор), порт не пересчитывает — так же, как при
        // загрузке из файла, где вместе с Id приходит и сохранённый порт.
        var service = new Sock5ServiceViewModels { Title = "Сервис" };

        Check.Equal(PortForwardServiceViewModels.SuggestedFor(service.Id), service.TargetPort,
            "новый сервис получает порт по своему Id");
    }

    [Fact]
    [Trait("Purpose", "Модель отвечает, можно ли удалить элемент: узел в туннеле удалять нельзя")]
    public void NodeUsedByTunnelCannotBeRemoved()
    {
        var project = BuildProject(out var client, out var server, out var tunnel);
        _ = server;

        Assert.False(client.CanRemove(out var reason), "узел туннеля нельзя удалить");
        Assert.True(reason is { Length: > 0 } && reason.Contains(tunnel.Title, StringComparison.Ordinal),
            $"причина должна называть туннель: {reason}");
        Assert.False(client.Remove(), "Remove обязан отказать");
        Assert.True(project.AllNodes.Contains(client), "узел остаётся в проекте");
    }

    [Fact]
    [Trait("Purpose", "Свободный элемент удаляется, а туннель, занятый сервисом, — нет")]
    public void RemovalRulesFollowReferences()
    {
        var project = BuildProject(out var client, out var server, out var tunnel);
        _ = client;
        _ = server;

        var service = new Sock5ServiceViewModels { Title = "Прокси", ServiceRoute = tunnel };
        project.AllNodes.Add(service);
        project.RebuildCollections();

        Assert.False(tunnel.CanRemove(out var reason), "туннель с сервисом удалять нельзя");
        Assert.True(reason is { Length: > 0 } && reason.Contains(service.Title, StringComparison.Ordinal),
            $"причина должна называть сервис: {reason}");

        Assert.True(service.CanRemove(out _), "сервис ни от чего не зависит");
        Assert.True(service.Remove(), "сервис должен удалиться");
        Assert.False(project.AllNodes.Contains(service), "сервис убран из проекта");

        Assert.True(tunnel.CanRemove(out _), "после удаления сервиса туннель свободен");
    }

    [Fact]
    [Trait("Purpose", "Пир удаляется из списка своего сервиса, а не из узлов схемы")]
    public void PeerIsRemovedFromItsService()
    {
        var project = BuildProject(out _, out _, out var tunnel);

        var service = new AmneziaAwgServiceViewModels { Title = "AWG", ServiceRoute = tunnel, PublicPort = 51820 };
        service.Peer.Address = "10.20.20.1/24";
        service.Peer.GenerateKey();

        project.AllNodes.Add(service);
        project.RebuildCollections();

        service.AddPeer.Execute(null);

        Check.Equal(1, service.Peers.Count, "пир добавлен");

        var peer = service.Peers[0];

        project.ResolveLinks();

        Assert.True(peer.CanRemove(out _), "пир можно удалить");
        Assert.True(peer.Remove(), "Remove должен вернуть true");
        Check.Equal(0, service.Peers.Count, "пир убран из списка сервиса");
        Assert.False(project.AllNodes.Contains(peer), "пир не появляется в узлах схемы");
    }

    [Fact]
    [Trait("Purpose", "Элемент вне проекта удалять нечего: CanRemove объясняет отказ")]
    public void ElementWithoutParentCannotBeRemoved()
    {
        var orphan = new Sock5ServiceViewModels { Title = "Сирота" };

        Assert.False(orphan.CanRemove(out var reason), "без проекта удалять нечего");
        Assert.True(reason is { Length: > 0 }, "причина должна быть");
        Assert.False(orphan.Remove(), "Remove обязан отказать");
    }

    /// <summary>Проект с туннелем между двумя узлами — тем же, что и в остальных тестах графа.</summary>
    private static ProjectViewModel BuildProject(
        out VpsViewModels client,
        out VpsViewModels server,
        out TunnelViewModels tunnel)
    {
        tunnel = TestGraph.Tunnel();
        client = tunnel.VpsA!;
        server = tunnel.VpsB!;

        var project = new ProjectViewModel();
        project.AllNodes.Add(client);
        project.AllNodes.Add(server);
        project.AllNodes.Add(tunnel);
        project.RebuildCollections();

        return project;
    }
}
