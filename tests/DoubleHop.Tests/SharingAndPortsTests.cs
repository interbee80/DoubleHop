using System;
using System.Linq;
using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Models;
using DoubleHop.Core2.Models.Services;
using DoubleHop.Core2.Models.Sharing;

namespace DoubleHop.Tests;

/// <summary>
/// Шаринг подключений и правила проброса портов: то, что уходит пользователю и в iptables.
/// </summary>
public class SharingAndPortsTests
{
    [Fact]
    [Trait("Purpose", "AmneziaWG делится по пиру: отдельный файл конфигурации и QR на каждого клиента")]
    public void AwgSharesOneConfigPerPeer()
    {
        var service = TestGraph.AwgService(TestGraph.Tunnel());

        // Два клиента с разными именами: имя файла обязано их различать.
        service.AddPeer.Execute(null);
        service.AddPeer.Execute(null);

        var peers = service.Peers.ToArray();
        peers[0].Title = "Ноутбук";
        peers[1].Title = "Телефон";

        var shares = ShareFactory.For(service);
        var configs = shares.Where(share => share.Kind == ShareKind.Config).ToArray();
        var qrCodes = shares.Where(share => share.Kind == ShareKind.QrCode).ToArray();

        Check.Equal(service.Peers.Count, configs.Length, "файлов конфигурации — по одному на пира");
        Check.Equal(service.Peers.Count, qrCodes.Length, "QR-кодов — по одному на пира");

        var names = configs.Select(config => config.FileName ?? "").ToArray();

        // Имя собирается из интерфейса и имени клиента, и именно по нему человек отличает
        // устройства: два одинаковых Slug или забытый Title сделали бы файлы неотличимыми.
        Assert.True(names.All(name => name.StartsWith("doublehop-awg1-", StringComparison.Ordinal)),
            "файл называется по интерфейсу и клиенту: " + string.Join(", ", names));
        Check.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count(),
            "имена файлов различаются: " + string.Join(", ", names));
        Assert.True(names.Any(name => name.EndsWith("-telefon.conf", StringComparison.Ordinal)),
            "в имени файла есть имя клиента: " + string.Join(", ", names));

        // Клиентский конфиг — полноценный awg-quick файл с сервером как единственным пиром.
        var first = configs[0].Payload;

        Assert.True(first.Contains("[Interface]", StringComparison.Ordinal), "клиентский конфиг: секция Interface");
        Assert.True(first.Contains("[Peer]", StringComparison.Ordinal), "клиентский конфиг: секция Peer");
        Assert.True(first.Contains("Endpoint = 198.51.100.10:51820", StringComparison.Ordinal),
            "клиент идёт на адрес узла A и публичный порт: " + first);
        Assert.True(first.Contains($"AllowedIPs = {Consts.Network.AllowedAllIpv4}", StringComparison.Ordinal),
            "весь IPv4-трафик клиента — через VPN");
        Assert.False(first.Contains("::/0", StringComparison.Ordinal),
            "IPv6 не настраивается ни в маршрутах, ни в NAT — ::/0 в клиентском конфиге только создаёт «дыру»");
    }

    [Fact]
    [Trait("Purpose", "Сервисы со ссылкой делятся ссылкой и её QR, с правильной схемой протокола")]
    public void LinkServicesShareLinkAndQrCode()
    {
        var tunnel = TestGraph.Tunnel();

        var cases = new (string Title, AbstractServiceViewModels Service, string Scheme)[]
        {
            ("MTProto", new MtProtoServiceViewModels { Title = "MT", PublicPort = 44443, ServiceRoute = tunnel }, "tg://proxy?"),
            ("SOCKS5", new Sock5ServiceViewModels { Title = "S5", PublicPort = 1080, ServiceRoute = tunnel }, "socks5://"),
            ("VLESS", new VlessProxyServiceViewModels { Title = "VL", PublicPort = 8443, ServiceRoute = tunnel }, "vless://"),
        };

        foreach (var (title, service, scheme) in cases)
        {
            var shares = ShareFactory.For(service);

            Check.Equal(2, shares.Count, $"{title}: ссылка и QR");
            Assert.True(shares.Any(share => share.Kind == ShareKind.Link), $"{title}: есть ссылка");
            Assert.True(shares.Any(share => share.Kind == ShareKind.QrCode), $"{title}: есть QR");

            // Ссылку ищем по виду, а не по индексу: порядок элементов задаёт реестр,
            // и его перестановка не должна выглядеть как поломка протокола.
            var link = shares.Single(share => share.Kind == ShareKind.Link);

            Assert.True(link.Payload.StartsWith(scheme, StringComparison.Ordinal),
                $"{title}: схема ссылки {scheme}, получено {link.Payload}");
        }
    }

    [Fact]
    [Trait("Purpose", "Нечего делиться — пустой список, а не ссылка из пустых полей")]
    public void ServiceWithoutLinkSharesNothing()
    {
        var tunnel = TestGraph.Tunnel();

        // Пользователь и пароль пустые — собрать socks5:// не из чего.
        var broken = new Sock5ServiceViewModels { Title = "Пусто", PublicPort = 1080, ServiceRoute = tunnel, User = "", Password = "" };

        Check.Equal(0, ShareFactory.For(broken).Count, "у сервиса без учётных данных ссылки нет");

        // Сервис без туннеля: адреса узла A нет, ссылку не собрать.
        var noTunnel = new MtProtoServiceViewModels { Title = "Без туннеля", PublicPort = 44443 };

        Check.Equal(0, ShareFactory.For(noTunnel).Count, "без туннеля ссылки нет");
    }

    [Fact]
    [Trait("Purpose", "Порты проброса: у веб-прокси их два (HTTPS и ACME), у остальных — один")]
    public void PortForwardRulesMatchProtocol()
    {
        var tunnel = TestGraph.Tunnel();

        var proxy = new TgWebProxyServiceViewModels
        {
            Title = "Прокси", ServiceRoute = tunnel, TargetPort = 24443, HttpPort = 80, HttpTargetPort = 24444,
        };

        var proxyRules = proxy.Ports;

        Check.Equal(2, proxyRules.Count, "у веб-прокси два правила");
        Assert.True(proxyRules.Any(rule => rule.PublicPort == 443 && rule.TargetPort == 24443),
            "HTTPS: 443 на A → порт контейнера на B");
        Assert.True(proxyRules.Any(rule => rule.PublicPort == 80 && rule.TargetPort == 24444),
            "HTTP для ACME: 80 на A → свой порт на B");

        foreach (var single in new PortForwardServiceViewModels[]
                 {
                     new MtProtoServiceViewModels { Title = "MT", ServiceRoute = tunnel, PublicPort = 44443, TargetPort = 24445 },
                     new Sock5ServiceViewModels { Title = "S5", ServiceRoute = tunnel, PublicPort = 1080, TargetPort = 24446 },
                     new VlessProxyServiceViewModels { Title = "VL", ServiceRoute = tunnel, PublicPort = 8443, TargetPort = 24447 },
                 })
        {
            Check.Equal(1, single.Ports.Count, $"{single.Title}: одно правило проброса");
            Check.Equal(single.TargetPort, single.Ports[0].TargetPort, $"{single.Title}: порт контейнера");
        }
    }
}
