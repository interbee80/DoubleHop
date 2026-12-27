using System;
using System.Collections.Generic;
using System.Linq;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Monitoring;

namespace DoubleHop.Tests;

/// <summary>
/// Исправления по ревью мобильного клиента: то, что видно только при чтении кода —
/// размещение по сторонам, выключенный туннель и честный код возврата docker.
/// </summary>
public sealed class ReviewFixesTests
{
    private static VpsViewModels Node(string title) =>
        new() { Title = title, PublicAddress = "198.51.100.10" };

    private static TunnelViewModels Tunnel(VpsViewModels a, VpsViewModels b)
    {
        var tunnel = new TunnelViewModels { Title = "Tunnel" };
        tunnel.VpsA = a;
        tunnel.VpsB = b;

        return tunnel;
    }

    [Fact]
    [Trait("Purpose", "Сервис под выключенным туннелем помечен выключенным, а не «не развёрнут»")]
    public void ServiceUnderDisabledTunnelIsDisabled()
    {
        var a = Node("A");
        var b = Node("B");

        var project = new ProjectViewModel();
        project.AllNodes.Add(a);
        project.AllNodes.Add(b);

        var tunnel = Tunnel(a, b);
        tunnel.On = false;
        project.AllNodes.Add(tunnel);

        var service = new VlessProxyServiceViewModels { Title = "vless", On = true };
        project.AllNodes.Add(service);
        service.ServiceRoute = tunnel;

        var onB = NodeDeployment.For(project, b);

        // На узле B две строки: сам туннель и сервис на нём.
        var serviceRow = onB.Single(item => item.Protocol == ProtocolType.VLess);

        Assert.False(serviceRow.IsEnabled, "туннель выключен — сервис не разворачивается");
    }

    [Fact]
    [Trait("Purpose", "Включённый туннель оставляет сервис включённым")]
    public void ServiceUnderEnabledTunnelStaysEnabled()
    {
        var a = Node("A");
        var b = Node("B");

        var project = new ProjectViewModel();
        project.AllNodes.Add(a);
        project.AllNodes.Add(b);
        project.AllNodes.Add(Tunnel(a, b));

        var service = new VlessProxyServiceViewModels { Title = "vless" };
        project.AllNodes.Add(service);
        service.ServiceRoute = project.Tunnels[0];

        Assert.True(NodeDeployment.For(project, b)[0].IsEnabled, "сервис включён");
    }

    [Fact]
    [Trait("Purpose", "Команда опроса не зависит от sed и печатает код возврата docker отдельно")]
    public void CommandUsesAwkAndPrintsDockerExit()
    {
        var workload = new NodeWorkload("vless", "doublehop-vless-a", ProtocolType.VLess, 443, false, true);

        var command = NodeDeployment.Command([workload]);

        Assert.DoesNotContain("sed", command, StringComparison.Ordinal);
        Assert.Contains("awk", command, StringComparison.Ordinal);
        Assert.Contains(NodeDeployment.ExitMarker, command, StringComparison.Ordinal);
        Assert.Contains("$?", command, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Purpose", "Код возврата docker разбирается из помеченной строки, а не из кода всей команды")]
    public void DockerExitIsParsedFromMarker()
    {
        var output = $"{NodeProbe.StatusMarker}/c|true|running\n{NodeProbe.StatusMarker}DOCKEREXIT 0";

        Check.Equal(0, NodeProbe.DockerExit(output)!.Value, "docker ответил успешно");
    }

    [Fact]
    [Trait("Purpose", "Непустой код возврата docker означает «docker не ответил», а не состояние контейнеров")]
    public void NonZeroDockerExitMeansUnavailable()
    {
        var output = $"{NodeProbe.StatusMarker}sh: docker: not found\n{NodeProbe.StatusMarker}DOCKEREXIT 127";

        Check.Equal(127, NodeProbe.DockerExit(output)!.Value, "docker не найден");
    }

    [Fact]
    [Trait("Purpose", "Отсутствие строки кода возврата не принимается за успех")]
    public void MissingExitMarkerIsNull()
    {
        Assert.Null(NodeProbe.DockerExit($"{NodeProbe.StatusMarker}/c|true|running"));
        Assert.Null(NodeProbe.DockerExit(""));
    }

    [Fact]
    [Trait("Purpose", "Сторона размещения контейнера совпадает у валидатора, пайпа и экрана узла")]
    public void ContainerSideMatchesAcrossPlaces()
    {
        var a = Node("A");
        var b = Node("B");

        var project = new ProjectViewModel();
        project.AllNodes.Add(a);
        project.AllNodes.Add(b);

        var tunnel = Tunnel(a, b);
        project.AllNodes.Add(tunnel);

        // AmneziaWG: контейнер на стороне входа (A) — так его ставит пайп.
        var awg = new AmneziaAwgServiceViewModels { Title = "awg" };
        awg.AmneziaConfig.Interface = "awg1";
        project.AllNodes.Add(awg);
        awg.ServiceRoute = tunnel;

        var usages = DoubleHop.Core.Deployment.Validation.ConfigValidator.CollectContainers(project);
        var container = awg.ContainerName;

        var usage = usages.Single(item => item.Name == container);

        Check.Equal(a.Id, usage.NodeId, "валидатор считает контейнер на A");
        Assert.Contains(NodeDeployment.For(project, a), item => item.Container == container);
        Assert.DoesNotContain(NodeDeployment.For(project, b), item => item.Container == container);
    }
}
