using System;
using System.Linq;
using DoubleHop.Core2.Deployment.Awg;
using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Deployment.Tproxy;
using DoubleHop.Core2.Deployment.Validation;
using DoubleHop.Core2.Models;
using DoubleHop.Core2.Models.Services;
using DoubleHop.Core2.Models.Sharing;
using DoubleHop.Core2.Ssh;

namespace DoubleHop.Tests;

/// <summary>
/// Общие правила, которые раньше были скопированы по местам: адрес узла, срез маски,
/// обфускация AmneziaWG и шаблон compose.
/// </summary>
/// <remarks>
/// Каждая копия жила своей жизнью: срез маски в одном месте падал на пустой строке,
/// обфускация в шаринге отставала от серверной на одно поле, а compose у шести контейнеров
/// писался шестью разными кусками кода. Тесты держат именно единое поведение.
/// </remarks>
public class SharedHelpersTests
{
    [Fact]
    [Trait("Purpose", "Адрес без маски: одно правило для AllowedIPs, iptables и DNAT")]
    public void HostOfCutsMask()
    {
        Check.Equal("10.10.10.2", Network.HostOf("10.10.10.2/24"), "маска должна срезаться");
        Check.Equal("10.10.10.2", Network.HostOf(" 10.10.10.2 "), "пробелы по краям убираются");
        Check.Equal("", Network.HostOf(null), "пустое значение — пустая строка, а не исключение");
        Check.Equal("", Network.HostOf("  "), "пробелы без адреса — пустая строка");
    }

    [Fact]
    [Trait("Purpose", "Адрес подключения к узлу: SSH-адрес переопределяет публичный")]
    public void ClientAddressPrefersSshHost()
    {
        var node = new VpsViewModels { PublicAddress = "198.51.100.10" };

        Check.Equal("198.51.100.10", node.ClientAddress, "без SSH-адреса берётся публичный");

        node.Ssh.Host = "node.example.com";

        Check.Equal("node.example.com", node.ClientAddress, "SSH-адрес переопределяет публичный");

        Assert.True(SshEndpoint.TryFrom(node, out var endpoint), "подключение должно собираться");
        Check.Equal("node.example.com", endpoint.Host, "SSH-подключение идёт по тому же правилу");
    }

    [Fact]
    [Trait("Purpose", "Замена Ssh целиком поднимает событие ClientAddress и подписка переезжает")]
    public void ReplacingSshNotifiesAndRetracks()
    {
        var node = new VpsViewModels { PublicAddress = "198.51.100.10" };
        var notified = new List<string?>();

        node.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        // Новая настройка SSH целиком: старый объект уходит, вместе с ним и подписка.
        node.Ssh = new SshAccess { Host = "new.example.com" };

        Assert.True(notified.Contains(nameof(VpsViewModels.ClientAddress)),
            "при замене Ssh обязан подняться PropertyChanged для ClientAddress");
        Check.Equal("new.example.com", node.ClientAddress, "адрес берётся из нового Ssh");

        // Подписка перевешена: смена хоста в новом объекте видна без замены самой настройки.
        node.Ssh.Host = "moved.example.com";

        Check.Equal("moved.example.com", node.ClientAddress, "новый Ssh отслеживается");

        // И старый объект больше не влияет: его правки не должны менять адрес.
        var previous = new SshAccess { Host = "old.example.com" };
        node.Ssh = previous;
        node.Ssh = new SshAccess { Host = "final.example.com" };

        previous.Host = "ghost.example.com";

        Check.Equal("final.example.com", node.ClientAddress, "от прежнего объекта подписка снята");
    }

    [Fact]
    [Trait("Purpose", "Адрес узла для клиента и адрес подключения — одно и то же правило")]
    public void ServiceEntryHostFollowsNodeRule()
    {
        var node = new VpsViewModels { PublicAddress = "198.51.100.10" };
        var other = new VpsViewModels { PublicAddress = "198.51.100.20" };
        var tunnel = new TunnelViewModels { VpsA = node, VpsB = other };

        var service = new Sock5ServiceViewModels { Title = "Прокси", ServiceRoute = tunnel };

        Check.Equal(node.ClientAddress, service.EntryHost, "сервис берёт адрес у узла, а не считает свой");

        node.Ssh.Host = "entry.example.com";

        Check.Equal("entry.example.com", service.EntryHost, "смена SSH-адреса видна сервису");
    }

    [Fact]
    [Trait("Purpose", "Обфускация AmneziaWG пишется одинаково у туннеля, сервиса и в шаринге")]
    public void ObfuscationAppearsInAllConfigs()
    {
        var client = new VpsViewModels { PublicAddress = "198.51.100.10" };
        var server = new VpsViewModels { PublicAddress = "198.51.100.20" };
        var tunnel = new TunnelViewModels { Title = "Туннель", VpsA = client, VpsB = server };

        tunnel.PeerA.Address = "10.10.10.1/24";
        tunnel.PeerB.Address = "10.10.10.2/24";
        tunnel.PeerA.GenerateKey();
        tunnel.PeerB.GenerateKey();

        // 1. Туннель: обфускация обязана совпасть у обеих сторон, иначе handshake не пройдёт.
        var plan = TunnelConfigBuilder.Build(tunnel, "/opt/doublehop/awg");

        AssertHasObfuscation(plan.SideA.Content, "конфиг стороны A туннеля", tunnel.AmneziaConfig);
        AssertHasObfuscation(plan.SideB.Content, "конфиг стороны B туннеля", tunnel.AmneziaConfig);

        // 2. AWG-сервис: свой набор параметров, но записан тем же писателем.
        var service = new AmneziaAwgServiceViewModels { Title = "AWG", ServiceRoute = tunnel, PublicPort = 51820 };
        service.Peer.Address = "10.20.20.1/24";
        service.Peer.GenerateKey();
        service.AddPeer.Execute(null);

        var serviceConfig = AwgServiceConfigBuilder.Build(service, "/opt/doublehop/awg");

        AssertHasObfuscation(serviceConfig.Content, "конфиг сервиса", service.AmneziaConfig);

        // 3. Шаринг: клиентский конфиг пира собирается тем же писателем, что и серверный,
        // иначе клиент пришёл бы с другими параметрами и туннель бы не поднялся.
        var configShare = ShareFactory.For(service).OfType<ConfigShare>().FirstOrDefault();

        Check.NotNull(configShare, "у пира должен быть файл конфигурации для клиента");
        AssertHasObfuscation(configShare!.Payload, "клиентский конфиг из шаринга", service.AmneziaConfig);
    }

    [Fact]
    [Trait("Purpose", "Нулевые параметры обфускации в конфиг не попадают: awg отвергает такие поля")]
    public void ZeroObfuscationValuesAreSkipped()
    {
        var tunnel = TestGraph.Tunnel();
        tunnel.AmneziaConfig.S3 = 0;
        tunnel.AmneziaConfig.H4 = 0;

        var plan = TunnelConfigBuilder.Build(tunnel, "/opt/doublehop/awg");

        Assert.False(plan.SideA.Content.Contains("S3 =", StringComparison.Ordinal),
            "ноль — значит «не задано», такой строки быть не должно:\n" + plan.SideA.Content);
        Assert.False(plan.SideA.Content.Contains("H4 =", StringComparison.Ordinal),
            "ноль — значит «не задано», такой строки быть не должно:\n" + plan.SideA.Content);
    }

    /// <summary>
    /// Проверяет, что конфиг содержит обфускацию и MTU именно того экземпляра, из которого собран.
    /// </summary>
    /// <remarks>
    /// Сверяем с моделью, а не с числами: значения <c>Jc/Jmin/Jmax/S1–S4/H1–H4</c> теперь
    /// генерируются случайно при создании, и важно не «конкретные 50», а то, что в конфиг
    /// попало ровно то, что задано в модели (иначе клиент и сервер разойдутся и handshake
    /// не пройдёт). Нулевое значение означает «не задано» и в конфиг не пишется.
    /// </remarks>
    private static void AssertHasObfuscation(string content, string where, AmneziaConfigViewModels config)
    {
        var values = new (string Key, uint Value)[]
        {
            ("Jc", config.Jc), ("Jmin", config.Jmin), ("Jmax", config.Jmax),
            ("S1", config.S1), ("S2", config.S2), ("S3", config.S3), ("S4", config.S4),
            ("H1", config.H1), ("H2", config.H2), ("H3", config.H3), ("H4", config.H4),
        };

        foreach (var (key, value) in values)
        {
            var line = $"{key} = {value}";

            if (value == 0)
            {
                Assert.False(content.Contains($"{key} =", StringComparison.Ordinal),
                    $"{where}: нулевой {key} не должен попадать в конфиг");
            }
            else
            {
                Assert.True(content.Contains(line, StringComparison.Ordinal),
                    $"{where}: нет строки «{line}»");
            }
        }

        Assert.True(content.Contains($"MTU = {config.Mtu}", StringComparison.Ordinal),
            $"{where}: MTU пишется явно, иначе awg-quick подставит свой");
    }

    [Fact]
    [Trait("Purpose", "Compose собирается одним шаблоном: различаются только наборы полей")]
    public void ComposeUsesOneTemplate()
    {
        var client = new VpsViewModels { PublicAddress = "198.51.100.10" };
        var server = new VpsViewModels { PublicAddress = "198.51.100.20" };
        var tunnel = new TunnelViewModels { Title = "Туннель", VpsA = client, VpsB = server };

        var proxy = new TgWebProxyServiceViewModels
        {
            Title = "Прокси", Hostname = "one.example.com", AcmeEmail = "me@example.com",
            TargetPort = 24443, HttpTargetPort = 24444, ServiceRoute = tunnel,
        };

        var plan = TproxyConfigBuilder.Build(proxy, Consts.Paths.WebProxy, statsPort: 8888);
        var yaml = TproxyConfigBuilder.ComposeSpec(plan, Consts.Images.Tproxy, "doublehop-tgwebproxy-x",
            server.PublicAddress);

        Assert.True(yaml.Contains("container_name: \"doublehop-tgwebproxy-x\"", StringComparison.Ordinal),
            "имя контейнера пишется в кавычках");
        Assert.True(yaml.Contains("    ports:", StringComparison.Ordinal), "у tproxy публикуются порты");
        Assert.True(yaml.Contains("      - \"/bin/sh\"", StringComparison.Ordinal),
            "точка входа задаётся нами, а не образом");
        Assert.True(yaml.Contains("      SERVER_IP_ADDRESS: \"198.51.100.20\"", StringComparison.Ordinal),
            "переменные окружения пишутся в кавычках");
        Assert.False(yaml.Contains("network_mode", StringComparison.Ordinal),
            "tproxy публикует порты, поэтому сеть хоста ему не нужна");
    }

    [Fact]
    [Trait("Purpose", "Ссылка веб-прокси собирается моделью: секрет в нижнем регистре")]
    public void WebProxyLinkIsBuiltByModel()
    {
        var client = new VpsViewModels { PublicAddress = "198.51.100.10" };
        var server = new VpsViewModels { PublicAddress = "198.51.100.20" };
        var tunnel = new TunnelViewModels { VpsA = client, VpsB = server };

        var proxy = new TgWebProxyServiceViewModels
        {
            Title = "Прокси", Hostname = "one.example.com", ServiceRoute = tunnel,
            Secret = "AABBCCDDEEFF00112233445566778899",
        };

        Check.Equal("tg://webproxy?server=one.example.com&secret=aabbccddeeff00112233445566778899",
            proxy.PublicLink, "ссылка собирается из домена и секрета в нижнем регистре");
    }
}
