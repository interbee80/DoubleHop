using System;
using System.Collections.Generic;
using System.Linq;
using DoubleHop.Core.Deployment.Validation;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;

namespace DoubleHop.Tests;

/// <summary>
/// Проверки конфигурации проекта: то, что видно по модели и пайп ловит до первого SSH.
/// </summary>
/// <remarks>
/// Тесты держат именно правила, а не их текст: сообщения могут меняться, а вот «пересечение
/// подсетей должно находиться» — контракт, ради которого шаг проверки и существует.
/// </remarks>
[Collection(LocalizationCollection.Name)]
public class ConfigValidatorTests
{
    public ConfigValidatorTests()
    {
        // Тексты шагов и проверок приходят из файла языка — берём эталонный английский.
        TestLanguage.EnsureEnglish();
    }

    [Fact]
    [Trait("Purpose", "Стороны туннеля обязаны быть в одной подсети — на этом держится маршрут")]
    public void TunnelSidesMustShareSubnet()
    {
        var project = Build(
            tunnel: out var tunnel,
            tunnelAddressA: "10.10.10.1/24",
            tunnelAddressB: "10.10.11.2/24");

        var problems = Messages(ConfigValidator.Validate(project));

        Assert.True(problems.Any(text => text.Contains("разных подсетях", StringComparison.Ordinal)),
            "разные подсети сторон должны находиться: " + Describe(problems));
    }

    [Fact]
    [Trait("Purpose", "Клиентская подсеть сервиса не должна совпадать с адресацией туннеля")]
    public void ClientSubnetMustNotOverlapTunnelSubnet()
    {
        var project = Build(tunnel: out var tunnel);
        var service = AwgService("Сервис", "10.10.10.50/24", tunnel);
        Add(project, service);

        var problems = Messages(ConfigValidator.Validate(project));

        Assert.True(problems.Any(text => text.Contains("пересекается с подсетью туннеля", StringComparison.Ordinal)),
            "пересечение с подсетью туннеля должно находиться: " + Describe(problems));
    }

    [Fact]
    [Trait("Purpose", "Две клиентские подсети на одном узле A спорят за маршруты")]
    public void ClientSubnetsOnOneNodeMustNotOverlap()
    {
        var project = Build(tunnel: out var tunnel);
        Add(project, AwgService("Первый", "10.20.20.1/24", tunnel));
        Add(project, AwgService("Второй", "10.20.20.129/25", tunnel));

        var problems = Messages(ConfigValidator.Validate(project));

        Assert.True(problems.Any(text => text.Contains("пересекаются", StringComparison.Ordinal)),
            "пересечение клиентских подсетей на одном узле должно находиться: " + Describe(problems));
    }

    [Fact]
    [Trait("Purpose", "Одинаковые подсети на разных узлах — не конфликт: маршруты живут раздельно")]
    public void SameClientSubnetOnDifferentNodesIsAllowed()
    {
        var first = Build(tunnel: out var firstTunnel);
        var second = Build(tunnel: out var secondTunnel);

        // Узлы A у проектов разные: адреса совпадают, узлы нет.
        Add(first, AwgService("Первый", "10.20.20.1/24", firstTunnel));
        Add(second, AwgService("Второй", "10.20.20.1/24", secondTunnel));

        var problems = Messages(ConfigValidator.Validate(first))
            .Concat(Messages(ConfigValidator.Validate(second)))
            .ToArray();

        Assert.True(problems.All(text => !text.Contains("пересекаются", StringComparison.Ordinal)),
            "подсети на разных узлах не должны считаться конфликтом: " + Describe(problems));
    }

    [Fact]
    [Trait("Purpose", "У веб-прокси HTTPS и HTTP на одном узле A не могут быть одним портом")]
    public void WebProxyHttpPortMustDifferFromHttps()
    {
        var project = Build(tunnel: out var tunnel);

        var proxy = new TgWebProxyServiceViewModels
        {
            Title = "Прокси",
            Hostname = "one.example.com",
            AcmeEmail = "me@example.com",
            TargetPort = 24443,
            HttpPort = 443,
            HttpTargetPort = 24444,
            ServiceRoute = tunnel,
        };

        Add(project, proxy);

        var problems = Messages(ConfigValidator.Validate(project));

        Assert.True(problems.Any(text => text.Contains("совпадает с портом HTTPS", StringComparison.Ordinal)),
            "совпадение HTTPS и HTTP портов должно находиться: " + Describe(problems));
    }

    /// <summary>Проект с одним туннелем между двумя узлами и заданными адресами сторон.</summary>
    private static ProjectViewModel Build(
        out TunnelViewModels tunnel,
        string tunnelAddressA = "10.10.10.1/24",
        string tunnelAddressB = "10.10.10.2/24")
    {
        var client = new VpsViewModels { PublicAddress = "198.51.100.10", Title = "A" };
        var server = new VpsViewModels { PublicAddress = "198.51.100.20", Title = "B" };

        tunnel = new TunnelViewModels { Title = "Туннель", VpsA = client, VpsB = server };
        tunnel.PeerA.Address = tunnelAddressA;
        tunnel.PeerB.Address = tunnelAddressB;

        var project = new ProjectViewModel();
        project.AllNodes.Add(client);
        project.AllNodes.Add(server);
        project.AllNodes.Add(tunnel);
        project.RebuildCollections();

        return project;
    }

    private static AmneziaAwgServiceViewModels AwgService(string title, string subnet, TunnelViewModels tunnel) =>
        new()
        {
            Title = title,
            ServiceRoute = tunnel,
            Peer = { Address = subnet },
        };

    private static void Add(ProjectViewModel project, AbstractServiceViewModels service)
    {
        project.AllNodes.Add(service);
        project.RebuildCollections();
    }

    private static string[] Messages(IEnumerable<ConfigProblem> problems) =>
        problems.Select(problem => problem.Message).ToArray();

    private static string Describe(IEnumerable<string> problems) =>
        problems.Any() ? string.Join(" | ", problems) : "проблем нет";
}
