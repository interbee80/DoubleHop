using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using DoubleHop.Core2.Deployment.Awg;
using DoubleHop.Core2.Deployment.Mtproto;
using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Deployment.Socks5;
using DoubleHop.Core2.Deployment.Tproxy;
using DoubleHop.Core2.Deployment.Vless;
using DoubleHop.Core2.Models;
using DoubleHop.Core2.Models.Services;

namespace DoubleHop.Tests;

/// <summary>
/// Эталонные проверки сборщиков конфигов: то, что реально уезжает на узлы.
/// </summary>
/// <remarks>
/// Конфиги — это текстовые файлы, которые читают чужие программы (awg-quick, mtproto-proxy,
/// 3proxy, Xray, Caddy). Ошибка в них не видна компилятору и не падает в приложении: она
/// проявляется как «туннель не поднимается» или «прокси не отвечает». Поэтому проверяем
/// ключевые строки каждого файла и ссылку для клиента.
/// </remarks>
public class ConfigBuilderTests
{
    [Fact]
    [Trait("Purpose", "Конфиг туннеля: роли сторон, Endpoint и keepalive только у клиента, клиентские подсети у сервера")]
    public void TunnelConfigAssignsRolesToSides()
    {
        var tunnel = TestGraph.Tunnel(mtu: 1500, listenPort: 8443);
        var plan = TunnelConfigBuilder.Build(tunnel, "/opt/doublehop/awg", ["10.20.20.0/24"]);

        var client = plan.SideA.Content;
        var server = plan.SideB.Content;

        Check.Equal("/opt/doublehop/awg/awg0/awg0.conf", plan.SideA.Path, "путь конфига — каталог интерфейса");
        Check.Equal((ushort)8443, plan.ListenPort, "порт туннеля");

        // Слушает только сервер.
        Assert.True(server.Contains($"ListenPort = {plan.ListenPort}", StringComparison.Ordinal),
            "у стороны B есть ListenPort");
        Assert.False(client.Contains("ListenPort", StringComparison.Ordinal),
            "у стороны A ListenPort не пишется: она клиент");

        // Endpoint и keepalive — только у клиента: сервер входящих не принимает.
        Assert.True(client.Contains("Endpoint = 198.51.100.20:8443", StringComparison.Ordinal),
            "у стороны A есть Endpoint на публичный адрес B:\n" + client);
        Assert.False(server.Contains("Endpoint", StringComparison.Ordinal), "у стороны B Endpoint не нужен");
        Assert.True(client.Contains("PersistentKeepalive = 25", StringComparison.Ordinal),
            "клиент держит NAT открытым");
        Assert.False(server.Contains("PersistentKeepalive", StringComparison.Ordinal),
            "серверу keepalive не нужен");

        // AllowedIPs: адрес пира как хост, а на сервере — ещё и клиентские подсети сервисов.
        Assert.True(client.Contains("AllowedIPs = 10.10.10.2/32", StringComparison.Ordinal),
            "клиент ходит на адрес сервера как на хост:\n" + client);
        Assert.True(server.Contains("AllowedIPs = 10.10.10.1/32, 10.20.20.0/24", StringComparison.Ordinal),
            "сервер разрешает адрес клиента и подсеть сервиса:\n" + server);

        // MTU из модели попадает в конфиг обеих сторон.
        Assert.True(client.Contains("MTU = 1500", StringComparison.Ordinal), "MTU у клиента");
        Assert.True(server.Contains("MTU = 1500", StringComparison.Ordinal), "MTU у сервера");
    }

    [Fact]
    [Trait("Purpose", "Конфиг AWG-сервиса: слушает публичный порт, пиры — как хосты, подсеть в нормальном виде")]
    public void AwgServiceConfigDescribesClients()
    {
        var service = TestGraph.AwgService(TestGraph.Tunnel());
        service.AddPeer.Execute(null);
        var config = AwgServiceConfigBuilder.Build(service, "/opt/doublehop/awg");

        Check.Equal("awg1", config.Interface, "интерфейс сервиса");
        Check.Equal("10.20.20.0/24", config.Subnet, "клиентская подсеть в нормальном виде");
        Check.Equal("/opt/doublehop/awg/awg1/awg1.conf", config.Path, "путь конфига сервиса");

        Assert.True(config.Content.Contains($"ListenPort = {service.PublicPort}", StringComparison.Ordinal),
            "сервис слушает свой публичный порт:\n" + config.Content);

        // Один пир — блок [Peer] с его ключом и адресом как хостом.
        var peer = service.Peers.Single();

        Assert.True(config.Content.Contains($"PublicKey = {peer.PublicKey}", StringComparison.Ordinal),
            "ключ пира попадает в конфиг");
        Assert.True(config.Content.Contains("AllowedIPs = 10.20.20.2/32", StringComparison.Ordinal),
            "адрес пира пишется хостом, а не подсетью:\n" + config.Content);
        Assert.False(config.Content.Contains("10.20.20.0/24", StringComparison.Ordinal),
            "подсеть в AllowedIPs пиров не нужна");
    }

    [Fact]
    [Trait("Purpose", "MTProto: файлы конфигурации, естественный NAT и порт статистики в compose")]
    public void MtprotoPlanHasConfigFilesAndCompose()
    {
        var service = new MtProtoServiceViewModels
        {
            Title = "MT", PublicPort = 44443, TargetPort = 24445, Workers = 2,
            Tag = "0123456789abcdef0123456789abcdef", FakeTls = true,
            FakeTlsDomain = "mask.example.com",
        };
        service.ServiceRoute = TestGraph.Tunnel();

        var plan = MtprotoConfigBuilder.Build(service, "/opt/doublehop/mtproxy");
        var paths = plan.Files.Select(file => file.Path).ToArray();

        Assert.True(paths.Any(path => path.EndsWith("/start.sh", StringComparison.Ordinal)), "есть скрипт запуска");
        Assert.True(paths.Any(path => path.EndsWith("/data/secret", StringComparison.Ordinal)), "есть секрет");
        Assert.True(paths.Any(path => path.EndsWith("/data/mtproxy-meta", StringComparison.Ordinal)), "есть meta");

        var meta = plan.Files.Single(file => file.Path.EndsWith("mtproxy-meta", StringComparison.Ordinal)).Content;

        Assert.True(meta.Contains("port=24445", StringComparison.Ordinal), "meta: порт контейнера");
        Assert.True(meta.Contains("workers=2", StringComparison.Ordinal), "meta: воркеры");
        Assert.True(meta.Contains("tag=0123456789abcdef0123456789abcdef", StringComparison.Ordinal), "meta: тег");

        // Режим маскировки — данные, а не догадка скрипта: без них mtproto-proxy не получит
        // --domain, а ссылка разойдётся с тем, что реально слушает сервер.
        Assert.True(meta.Contains("faketls=1", StringComparison.Ordinal), "meta: режим FakeTLS");
        Assert.True(meta.Contains("domain=mask.example.com", StringComparison.Ordinal), "meta: домен маскировки");

        var script = plan.Files.Single(file => file.Path.EndsWith("start.sh", StringComparison.Ordinal)).Content;

        Assert.True(script.Contains("--aes-pwd", StringComparison.Ordinal), "старт: ключ Telegram");
        Assert.True(script.Contains("--nat-info", StringComparison.Ordinal), "старт: регистрация за NAT");
        Assert.True(script.Contains("proxy-multi.conf", StringComparison.Ordinal), "старт: список дата-центров");
        Assert.True(script.Contains("${DOMAIN_ARG}", StringComparison.Ordinal),
            "старт: аргумент домена для FakeTLS передаётся в mtproto-proxy");
        Assert.True(script.Contains("detect_external_ip", StringComparison.Ordinal),
            "старт: адрес определяется сам, если он не пришёл из compose");

        var compose = MtprotoConfigBuilder.ComposeSpec(plan, Consts.Images.MtProxy, service.ContainerName,
            "198.51.100.20", 8888);

        // Формат строки проверяем буквально: ComposeContainer пишет значение без кавычек,
        // и «запасной вариант» скрыл бы регрессию формата.
        Assert.True(compose.Contains(" network_mode: host", StringComparison.Ordinal),
            "сеть узла: иначе ufw не увидит порт:\n" + compose);
        Assert.True(compose.Contains("STATS_PORT", StringComparison.Ordinal), "compose: порт статистики");
        Assert.True(compose.Contains("SERVER_IP_ADDRESS: \"198.51.100.20\"", StringComparison.Ordinal),
            "compose: внешний адрес для --nat-info");

        // FakeTLS в ссылке — это ee-секрет с hex-строкой домена, а не префикс dd.
        Assert.True(service.PublicLink!.StartsWith("tg://proxy?server=198.51.100.10&port=44443&secret=ee",
                StringComparison.Ordinal),
            "ссылка: адрес узла A, порт и ee-секрет: " + service.PublicLink);
        Assert.True(service.PublicLink!.EndsWith("6d61736b2e6578616d706c652e636f6d", StringComparison.Ordinal),
            "ссылка: hex-строка домена маскировки в секрете: " + service.PublicLink);
    }

    [Fact]
    [Trait("Purpose", "SOCKS5: пользователь с паролем, обязательная авторизация и лимит соединений")]
    public void Socks5ConfigRequiresAuth()
    {
        var service = new Sock5ServiceViewModels
        {
            Title = "S5", PublicPort = 1080, TargetPort = 24446,
            User = "user1", Password = "pass1", MaxConnect = 8,
        };
        service.ServiceRoute = TestGraph.Tunnel();

        var plan = Socks5ConfigBuilder.Build(service, "/opt/doublehop/socks5");
        var config = plan.Files.Single(file => file.Path.EndsWith("3proxy.cfg", StringComparison.Ordinal)).Content;

        Assert.True(config.Contains("users user1:CL:pass1", StringComparison.Ordinal), "учётка 3proxy:\n" + config);
        Assert.True(config.Contains("auth strong", StringComparison.Ordinal), "авторизация обязательна");
        Assert.True(config.Contains("allow user1", StringComparison.Ordinal),
            "без allow при auth strong не пускает никого");
        Assert.True(config.Contains("socks -p24446", StringComparison.Ordinal), "слушает порт контейнера");
        Assert.True(config.Contains("maxconn 8", StringComparison.Ordinal), "лимит соединений из модели");

        var script = plan.Files.Single(file => file.Path.EndsWith("start.sh", StringComparison.Ordinal)).Content;

        Assert.True(script.Contains("exec", StringComparison.Ordinal), "скрипт заменяет себя процессом 3proxy");

        Check.Equal("socks5://user1:pass1@198.51.100.10:1080", plan.PublicLink, "ссылка для клиента");
    }

    [Fact]
    [Trait("Purpose", "VLESS: конфиг Xray разбирается как JSON и содержит Reality с ключами клиента")]
    public void VlessConfigIsValidJsonWithReality()
    {
        var service = BuildVlessService();
        var plan = VlessConfigBuilder.Build(service, "/opt/doublehop/vless");
        var json = plan.Files.Single(file => file.Path.EndsWith("server.json", StringComparison.Ordinal)).Content;

        using var document = JsonDocument.Parse(json);
        var inbound = document.RootElement.GetProperty("inbounds")[0];
        var reality = inbound.GetProperty("streamSettings").GetProperty("realitySettings");

        Check.Equal(24447, inbound.GetProperty("port").GetInt32(), "порт контейнера в конфиге Xray");
        Check.Equal("vless", inbound.GetProperty("protocol").GetString(), "протокол inbound");
        Check.Equal("reality", inbound.GetProperty("streamSettings").GetProperty("security").GetString(),
            "security в конфиге");
        Check.Equal(service.Dest, reality.GetProperty("dest").GetString(), "маскируемый сайт");
        Check.Equal(service.PrivateKey, reality.GetProperty("privateKey").GetString(), "приватный ключ Reality");
        Check.Equal(service.ShortId, reality.GetProperty("shortIds")[0].GetString(), "short id");
        Check.Equal(service.Uuid, inbound.GetProperty("settings").GetProperty("clients")[0].GetProperty("id").GetString(),
            "UUID клиента");
        Check.Equal(service.Flow,
            inbound.GetProperty("settings").GetProperty("clients")[0].GetProperty("flow").GetString(), "flow клиента");

        // Ссылка приходит из модели: план VLESS её не дублирует (как и у остальных сервисов).
        var link = service.PublicLink;

        Assert.True(link.StartsWith($"vless://{service.Uuid}@198.51.100.10:8443?", StringComparison.Ordinal),
            "ссылка vless:// с UUID и адресом узла A: " + link);
        Assert.True(link.Contains($"pbk={service.PublicKey}", StringComparison.Ordinal), "в ссылке публичный ключ");
        Assert.True(link.Contains($"sni={service.ServerNames}", StringComparison.Ordinal), "в ссылке SNI");
        Assert.True(link.Contains($"sid={service.ShortId}", StringComparison.Ordinal), "в ссылке short id");
        Assert.True(link.Contains("security=reality", StringComparison.Ordinal), "в ссылке режим reality");
    }

    [Fact]
    [Trait("Purpose", "tproxy: семь файлов данных, Caddyfile на домен и порт статистики из настроек")]
    public void TproxyPlanBuildsAllDataFiles()
    {
        var service = new TgWebProxyServiceViewModels
        {
            Title = "Прокси", Hostname = "one.example.com", AcmeEmail = "me@example.com",
            TargetPort = 24443, HttpTargetPort = 24444,
            Secret = "aabbccddeeff00112233445566778899",
        };
        service.ServiceRoute = TestGraph.Tunnel();

        var plan = TproxyConfigBuilder.Build(service, Consts.Paths.WebProxy, statsPort: 9200);
        var names = plan.Files.Select(file => file.Path).ToArray();

        foreach (var expected in new[] { "start.sh", "data/secret", "data/tproxy-meta", "data/site/index.html",
                     "data/config.json", "data/profiles.json", "data/Caddyfile" })
        {
            Assert.True(names.Any(path => path.EndsWith(expected, StringComparison.Ordinal)),
                $"в плане нет файла {expected}: {string.Join(", ", names)}");
        }

        var caddy = plan.Files.Single(file => file.Path.EndsWith("Caddyfile", StringComparison.Ordinal)).Content;

        Assert.True(caddy.Contains("email me@example.com", StringComparison.Ordinal), "Caddyfile: e-mail для ACME");
        Assert.True(caddy.Contains("one.example.com {", StringComparison.Ordinal), "Caddyfile: блок домена");
        Assert.True(caddy.Contains("reverse_proxy 127.0.0.1:8080", StringComparison.Ordinal),
            "Caddyfile: проксирование в tproxy-server");

        var meta = plan.Files.Single(file => file.Path.EndsWith("tproxy-meta", StringComparison.Ordinal)).Content;

        Assert.True(meta.Contains("hostname=one.example.com", StringComparison.Ordinal), "meta: домен");
        Assert.True(meta.Contains("http_port=80", StringComparison.Ordinal), "meta: порт HTTP");

        var script = plan.Files.Single(file => file.Path.EndsWith("start.sh", StringComparison.Ordinal)).Content;

        Assert.True(script.Contains("-p 9200", StringComparison.Ordinal),
            "порт статистики приходит из настроек шага, а не зашит");
        Assert.True(script.Contains("tproxy-server", StringComparison.Ordinal), "старт: tproxy-server");
        Assert.True(script.Contains("caddy run", StringComparison.Ordinal), "старт: Caddy");

        var compose = TproxyConfigBuilder.ComposeSpec(plan, Consts.Images.Tproxy, service.ContainerName,
            "198.51.100.20");

        Assert.True(compose.Contains("24443:443/tcp", StringComparison.Ordinal), "compose: публикация HTTPS");
        Assert.True(compose.Contains("24444:80/tcp", StringComparison.Ordinal), "compose: публикация HTTP для ACME");
    }

    /// <summary>VLESS-сервис с фиксированными ключами.</summary>
    private static VlessProxyServiceViewModels BuildVlessService() => new()
    {
        Title = "VLESS",
        PublicPort = 8443,
        TargetPort = 24447,
        ServiceRoute = TestGraph.Tunnel(),
        Uuid = "11111111-2222-3333-4444-555555555555",
        Flow = "xtls-rprx-vision",
        Dest = "www.example.com:443",
        ServerNames = "www.example.com",
        ShortId = "abc12345",
        Fingerprint = "chrome",
        PrivateKey = VlessProxyServiceViewModels.NewPrivateKey(),
    };
}
