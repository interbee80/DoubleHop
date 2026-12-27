using System;
using System.Linq;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Monitoring;

namespace DoubleHop.Tests;

/// <summary>
/// Что развёрнуто на узле: сервисы и туннели, контейнеры которых стоят именно здесь.
/// </summary>
/// <remarks>
/// Правило размещения — то же, по которому собирается пайп: у туннельных сервисов контейнер
/// живёт на стороне из реестра протоколов, у прямых — на узле маршрута. Если эти два места
/// разойдутся, экран будет показывать не то, что развёрнуто.
/// </remarks>
public sealed class NodeDeploymentTests
{
    private static VpsViewModels Node(string title) =>
        new() { Title = title, PublicAddress = "198.51.100.10" };

    /// <summary>Туннель A↔B с заданными сторонами.</summary>
    private static TunnelViewModels Tunnel(VpsViewModels a, VpsViewModels b, string title = "Tunnel")
    {
        var tunnel = new TunnelViewModels { Title = title };

        // Стороны связываются идентификаторами, как при чтении файла проекта.
        tunnel.VpsA = a;
        tunnel.VpsB = b;

        return tunnel;
    }

    [Fact]
    [Trait("Purpose", "Прямой сервис принадлежит своему узлу")]
    public void DirectServiceBelongsToItsNode()
    {
        var a = Node("A");
        var b = Node("B");

        var project = new ProjectViewModel();
        project.AllNodes.Add(a);
        project.AllNodes.Add(b);

        var service = new VlessProxyServiceViewModels { Title = "vless" };
        project.AllNodes.Add(service);
        service.ServiceRoute = a;

        var onA = NodeDeployment.For(project, a);
        var onB = NodeDeployment.For(project, b);

        Check.Equal(1, onA.Count, "на узле A один сервис");
        Check.Equal("vless", onA[0].Title, "это тот самый сервис");
        Check.Equal(0, onB.Count, "на узле B пусто");
    }

    [Fact]
    [Trait("Purpose", "Туннельный сервис с контейнером на стороне B виден на B, а не на A")]
    public void TunnelServiceLivesOnItsSide()
    {
        var a = Node("A");
        var b = Node("B");

        var project = new ProjectViewModel();
        project.AllNodes.Add(a);
        project.AllNodes.Add(b);

        var tunnel = Tunnel(a, b);
        project.AllNodes.Add(tunnel);

        // SOCKS5 в реестре стоит на стороне выхода (B): порт открыт на A, контейнер на B.
        var service = new Sock5ServiceViewModels { Title = "socks" };
        project.AllNodes.Add(service);
        service.ServiceRoute = tunnel;

        var onA = NodeDeployment.For(project, a);
        var onB = NodeDeployment.For(project, b);

        Assert.DoesNotContain(onA, item => item.Title == "socks");
        Assert.Contains(onB, item => item.Title == "socks");
    }

    [Fact]
    [Trait("Purpose", "Туннель — работа обеих сторон: у каждой свой контейнер с интерфейсом")]
    public void TunnelIsWorkForBothSides()
    {
        var a = Node("A");
        var b = Node("B");

        var project = new ProjectViewModel();
        project.AllNodes.Add(a);
        project.AllNodes.Add(b);
        project.AllNodes.Add(Tunnel(a, b, "Main"));

        var onA = NodeDeployment.For(project, a);
        var onB = NodeDeployment.For(project, b);

        Check.Equal(1, onA.Count, "на A туннель");
        Check.Equal(1, onB.Count, "на B туннель");
        Check.Equal(onA[0].Container, onB[0].Container, "контейнер туннеля один и тот же");
    }

    [Fact]
    [Trait("Purpose", "Порт туннеля снаружи слушает только сторона B")]
    public void TunnelPortIsOnExitSide()
    {
        var a = Node("A");
        var b = Node("B");

        var project = new ProjectViewModel();
        project.AllNodes.Add(a);
        project.AllNodes.Add(b);

        var tunnel = Tunnel(a, b);
        tunnel.ListenPort = 8443;
        project.AllNodes.Add(tunnel);

        var onA = NodeDeployment.For(project, a);
        var onB = NodeDeployment.For(project, b);

        Check.Equal((ushort)0, onA[0].EntryPort, "на A порта нет");
        Check.Equal((ushort)8443, onB[0].EntryPort, "на B порт туннеля");
    }

    [Fact]
    [Trait("Purpose", "Выключенный сервис остаётся в списке — но помечен как неразворачиваемый")]
    public void DisabledServiceIsStillListed()
    {
        var a = Node("A");

        var project = new ProjectViewModel();
        project.AllNodes.Add(a);

        var service = new VlessProxyServiceViewModels { Title = "off", On = false };
        project.AllNodes.Add(service);
        service.ServiceRoute = a;

        var workloads = NodeDeployment.For(project, a);

        Check.Equal(1, workloads.Count, "строка на месте");
        Assert.False(workloads[0].IsEnabled, "сервис выключен");
        Assert.False(workloads[0].Expected, "разворачивать его не должны");
    }

    [Fact]
    [Trait("Purpose", "Чужой узел не получает работу: сервис другого проекта в список не попадает")]
    public void OtherNodeGetsNothing()
    {
        var a = Node("A");
        var stranger = Node("Stranger");

        var project = new ProjectViewModel();
        project.AllNodes.Add(a);

        var service = new VlessProxyServiceViewModels { Title = "vless" };
        project.AllNodes.Add(service);
        service.ServiceRoute = a;

        Check.Equal(0, NodeDeployment.For(project, stranger).Count, "у чужого узла работы нет");
    }

    [Fact]
    [Trait("Purpose", "Пустой проект и null не роняют построение списка")]
    public void EmptyInputIsSafe()
    {
        Check.Equal(0, NodeDeployment.For(null, null).Count, "ничего не запрошено");
        Check.Equal(0, NodeDeployment.For(new ProjectViewModel(), Node("A")).Count, "работы нет");
    }

    [Fact]
    [Trait("Purpose", "Имя контейнера берётся из модели: у AmneziaWG это имя интерфейса")]
    public void ContainerNameComesFromModel()
    {
        var a = Node("A");

        var project = new ProjectViewModel();
        project.AllNodes.Add(a);

        var awg = new AmneziaAwgServiceViewModels { Title = "Amnezia" };
        awg.AmneziaConfig.Interface = "awg1";
        project.AllNodes.Add(awg);
        awg.ServiceRoute = a;

        var workloads = NodeDeployment.For(project, a);

        Check.Equal(Consts.Markers.ServiceContainer(ProtocolType.AmneziaWg, "awg1"),
            workloads[0].Container, "контейнер назван по интерфейсу");
    }

    [Fact]
    [Trait("Purpose", "Команда опроса перечисляет все контейнеры узла одним вызовом docker")]
    public void CommandListsEveryContainer()
    {
        var a = Node("A");

        var project = new ProjectViewModel();
        project.AllNodes.Add(a);

        foreach (var title in new[] { "one", "two" })
        {
            var service = new VlessProxyServiceViewModels { Title = title };
            project.AllNodes.Add(service);
            service.ServiceRoute = a;
        }

        var command = NodeDeployment.Command(NodeDeployment.For(project, a));

        Assert.Contains("docker inspect", command, StringComparison.Ordinal);
        Assert.Contains("doublehop-vless-one", command, StringComparison.Ordinal);
        Assert.Contains("doublehop-vless-two", command, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Purpose", "Без работы команда ничего не опрашивает: пустой docker inspect — ошибка синтаксиса")]
    public void EmptyCommandIsNoop()
    {
        Check.Equal("true", NodeDeployment.Command([]), "пустая работа — пустая команда");
    }
}
