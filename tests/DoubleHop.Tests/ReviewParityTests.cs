using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment;
using DoubleHop.Core.Deployment.Awg;
using DoubleHop.Core.Deployment.Docker;
using DoubleHop.Core.Deployment.Mtproto;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Socks5;
using DoubleHop.Core.Deployment.Tproxy;
using DoubleHop.Core.Deployment.Vless;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Models.Sharing;
using DoubleHop.Core.Security;
using DoubleHop.Core.Services;

namespace DoubleHop.Tests;

/// <summary>
/// Паритет с оригинальными скриптами Amnezia: то, что нашло ревью
/// (<c>docs/review-pipes-vs-scripts.md</c>) и что с тех пор закреплено тестами.
/// </summary>
/// <remarks>
/// Каждый тест здесь — про расхождение, которое видно не компилятору, а человеку на узле:
/// порт, на который не пришёл клиент, секрет без домена, два прокси на одном порту
/// статистики, права на файл с секретом. Все такие ошибки выглядят как «сервис поднят,
/// но не работает», поэтому проверяются буквально — по строкам конфигов и compose.
/// </remarks>
[Collection(LocalizationCollection.Name)]
public class ReviewParityTests
{
    public ReviewParityTests()
    {
        // Сообщения сборщиков конфигов приходят из файла языка — берём эталонный английский.
        TestLanguage.EnsureEnglish();
    }

    [Fact]
    [Trait("Purpose", "Прямой WebProxy слушает 443 и 80 на узле: ссылка без порта и проверка домена")]
    public void DirectWebProxyListensOnWebPorts()
    {
        var node = new VpsViewModels { Title = "VPS", PublicAddress = "198.51.100.30" };

        var service = new TgWebProxyServiceViewModels
        {
            Title = "Прокси", Hostname = "one.example.com", AcmeEmail = "me@example.com", ServiceRoute = node,
            TargetPort = 34567, HttpTargetPort = 8080,
        };

        // Порт для клиента в прямом режиме — 443: ссылка tg://webproxy порта не содержит,
        // и клиент всегда приходит туда.
        Check.Equal((ushort)443, service.EntryPort, "порт клиента в прямом режиме");
        Check.Equal("443, 80", string.Join(", ", service.EntryPorts), "порты наружу: HTTPS и проверка домена");

        var plan = TproxyConfigBuilder.Build(service, Consts.Paths.WebProxy, Consts.Network.TelegramStatsPortBase);

        Assert.True(plan.Direct, "план знает, что сервис прямой");
        Check.Equal(Consts.Network.WebProxyHttpsPort, plan.HttpsTargetPort, "Caddy слушает 443 внутри контейнера");
        Check.Equal(Consts.Network.WebProxyHttpPort, plan.HttpTargetPort, "проверка домена идёт на 80");

        var compose = TproxyConfigBuilder.ComposeSpec(plan, Consts.Images.Tproxy, service.ContainerName,
            "198.51.100.30");

        // Сеть узла вместо публикации портов: Docker пробросил бы 443/80 мимо ufw,
        // и правило «брандмауэр открывает порты сервиса» перестало бы что-либо значить.
        Assert.True(compose.Contains(" network_mode: host", StringComparison.Ordinal),
            "прямой WebProxy живёт в сети узла:\n" + compose);
        Assert.False(compose.Contains("    ports:", StringComparison.Ordinal),
            "прямой WebProxy ничего не публикует: 443 и 80 слушает Caddy, а не docker:\n" + compose);

        // Туннельный режим не изменился: там порты по-прежнему публикуются и настраиваются.
        var tunnel = TestGraph.Tunnel();
        var tunnelled = new TgWebProxyServiceViewModels
        {
            Title = "В туннеле", Hostname = "two.example.com", AcmeEmail = "me@example.com",
            ServiceRoute = tunnel, TargetPort = 24443, HttpTargetPort = 24444,
        };

        var tunnelledPlan = TproxyConfigBuilder.Build(tunnelled, Consts.Paths.WebProxy, 8888);
        var tunnelledCompose = TproxyConfigBuilder.ComposeSpec(tunnelledPlan, Consts.Images.Tproxy,
            tunnelled.ContainerName, "198.51.100.20");

        Assert.False(tunnelledPlan.Direct, "в туннеле план не прямой");
        Assert.True(tunnelledCompose.Contains("\"24443:443/tcp\"", StringComparison.Ordinal),
            "в туннеле HTTPS публикуется на порт из модели:\n" + tunnelledCompose);
        Assert.True(tunnelledCompose.Contains("\"24444:80/tcp\"", StringComparison.Ordinal),
            "в туннеле HTTP для ACME публикуется на свой порт:\n" + tunnelledCompose);
    }

    [Fact]
    [Trait("Purpose", "FakeTLS — это ee-секрет с доменом и --domain, а обычный режим всегда dd")]
    public void FakeTlsUsesDomainAndPlainModePads()
    {
        var tunnel = TestGraph.Tunnel();
        const string secret = "aabbccddeeff00112233445566778899";

        var fake = new MtProtoServiceViewModels
        {
            Title = "Fake", PublicPort = 44443, TargetPort = 24445, ServiceRoute = tunnel,
            Secret = secret, FakeTls = true, FakeTlsDomain = "Mask.Example.com",
        };

        // Домен приводится к строчным буквам: --domain сравнивает имена без учёта регистра,
        // а hex-строка в секрете должна совпадать с тем, что уйдёт в конфиг.
        Assert.True(fake.PublicLink.StartsWith($"tg://proxy?server=198.51.100.10&port=44443&secret=ee{secret}",
                StringComparison.Ordinal),
            "FakeTLS: ee-секрет в ссылке: " + fake.PublicLink);
        Assert.True(fake.PublicLink.EndsWith("6d61736b2e6578616d706c652e636f6d", StringComparison.Ordinal),
            "FakeTLS: домен уходит в ссылку hex-строкой: " + fake.PublicLink);

        var padded = new MtProtoServiceViewModels
        {
            Title = "Padded", PublicPort = 44444, TargetPort = 24446, ServiceRoute = tunnel,
            Secret = secret, FakeTls = false,
        };

        Assert.True(padded.PublicLink.EndsWith($"&secret=dd{secret}", StringComparison.Ordinal),
            "обычный режим: dd-секрет, как в оригинале: " + padded.PublicLink);

        // Без домена FakeTLS не собрать: сервер запустится в обычном режиме, и ссылка
        // говорит то же самое (dd), а проверка конфигурации требует домен.
        var withoutDomain = new MtProtoServiceViewModels
        {
            Title = "Без домена", PublicPort = 44445, TargetPort = 24447, ServiceRoute = tunnel,
            Secret = secret, FakeTls = true,
        };

        Assert.True(withoutDomain.PublicLink.EndsWith($"&secret=dd{secret}", StringComparison.Ordinal),
            "без домена сервер работает в обычном режиме, и ссылка это повторяет: " + withoutDomain.PublicLink);

        var problems = MtprotoConfigBuilder.Validate(withoutDomain);

        Assert.True(problems.Any(text => text.Contains("masking domain", StringComparison.Ordinal)),
            "проверка конфигурации требует домен для FakeTLS: " + string.Join("; ", problems));

        var script = MtprotoConfigBuilder.StartScript();
        Assert.True(script.Contains("--domain", StringComparison.Ordinal), "старт: аргумент домена у mtproto-proxy");
        Check.NoProblems(MtprotoConfigBuilder.Validate(padded), "обычный режим без домена");
    }

    [Fact]
    [Trait("Purpose", "Дополнительные секреты уходят в meta и превращаются в несколько -S")]
    public void AdditionalSecretsBecomeExtraFlags()
    {
        var service = new MtProtoServiceViewModels
        {
            Title = "MT", PublicPort = 44443, TargetPort = 24445, ServiceRoute = TestGraph.Tunnel(),
            Secret = "aabbccddeeff00112233445566778899",
            FakeTls = false,
            AdditionalSecrets = "0123456789abcdef0123456789abcdef, ffeeddccbbaa99887766554433221100 ",
        };

        var plan = MtprotoConfigBuilder.Build(service, Consts.Paths.MtProto);

        Check.Equal(2, plan.AdditionalSecrets.Count, "два дополнительных секрета");
        Check.Equal("ffeeddccbbaa99887766554433221100", plan.AdditionalSecrets[1], "пробелы обрезаны");

        var meta = plan.Files.Single(file => file.Path.EndsWith("mtproxy-meta", StringComparison.Ordinal)).Content;

        Assert.True(meta.Contains("additional=0123456789abcdef0123456789abcdef,ffeeddccbbaa99887766554433221100",
                StringComparison.Ordinal),
            "meta: дополнительные секреты через запятую:\n" + meta);

        // Кривой секрет ловится до SSH: иначе mtproto-proxy просто не запустится.
        service.AdditionalSecrets = "не-секрет";

        Assert.True(MtprotoConfigBuilder.Validate(service)
                .Any(text => text.Contains("additional secrets", StringComparison.Ordinal)),
            "некорректный дополнительный секрет — ошибка конфигурации");
    }

    [Fact]
    [Trait("Purpose", "Порты статистики прокси Telegram на одном узле не повторяются")]
    public void StatsPortsAreUniquePerNode()
    {
        var node = new VpsViewModels { Title = "VPS", PublicAddress = "198.51.100.30" };

        var first = new MtProtoServiceViewModels { Title = "A MTProxy", ServiceRoute = node };
        var second = new MtProtoServiceViewModels { Title = "B MTProxy", ServiceRoute = node };
        var proxy = new TgWebProxyServiceViewModels
        {
            Title = "C WebProxy", Hostname = "one.example.com", AcmeEmail = "me@example.com", ServiceRoute = node,
        };

        var other = new VpsViewModels { Title = "Другой", PublicAddress = "198.51.100.40" };
        var elsewhere = new MtProtoServiceViewModels { Title = "D MTProxy", ServiceRoute = other };

        var project = new ProjectViewModel();

        foreach (var item in new AbstractProtocolViewModels[] { node, other, first, second, proxy, elsewhere })
            project.AllNodes.Add(item);

        project.RebuildCollections();

        var ports = TelegramStats.PortsOf(project);

        var onNode = new AbstractServiceViewModels[] { first, second, proxy }
            .Select(service => ports[service.Id])
            .ToArray();

        Check.Equal(3, onNode.Distinct().Count(),
            "три прокси Telegram на одном узле — три разных порта статистики: " + string.Join(", ", onNode));
        Check.Equal(Consts.Network.TelegramStatsPortBase, onNode[0],
            "первый порт — базовый, как в оригинальном mtproxy/start.sh");
        Check.Equal(Consts.Network.TelegramStatsPortBase, ports[elsewhere.Id],
            "на другом узле отсчёт начинается заново: узлы друг о друге не знают");
    }

    [Fact]
    [Trait("Purpose", "Клиентский конфиг AWG держит NAT и несёт PresharedKey, если он задан")]
    public void AwgClientConfigKeepsNatAliveAndCarriesPsk()
    {
        var service = TestGraph.AwgService(TestGraph.Tunnel());
        service.AddPeer.Execute(null);

        // Без PSK: ключа в конфиге нет ни у клиента, ни у сервера — иначе handshake прошёл бы,
        // а трафик перестал бы расшифровываться.
        var withoutPsk = ShareFactory.For(service).First(share => share.Kind == ShareKind.Config).Payload;

        Assert.True(withoutPsk.Contains($"PersistentKeepalive = {Consts.Network.PersistentKeepaliveSeconds}",
                StringComparison.Ordinal),
            "клиент подтверждает адрес в NAT, иначе после простоя входящие теряются:\n" + withoutPsk);
        Assert.False(withoutPsk.Contains("PresharedKey", StringComparison.Ordinal),
            "без ключа в модели PSK в конфиг не попадает");

        service.PresharedKey = SecretGen.Key();

        var withPsk = ShareFactory.For(service).First(share => share.Kind == ShareKind.Config).Payload;
        var server = AwgServiceConfigBuilder.Build(service, Consts.Paths.Awg).Content;

        Assert.True(withPsk.Contains($"PresharedKey = {service.PresharedKey}", StringComparison.Ordinal),
            "PSK в клиентском конфиге:\n" + withPsk);
        Assert.True(server.Contains($"PresharedKey = {service.PresharedKey}", StringComparison.Ordinal),
            "тот же PSK в конфиге сервера:\n" + server);

        service.PresharedKey = "короткий ключ";

        Assert.True(AwgServiceConfigBuilder.Validate(service)
                .Any(text => text.Contains("PresharedKey", StringComparison.Ordinal)),
            "некорректный PSK — ошибка конфигурации");
    }

    [Fact]
    [Trait("Purpose", "У сервисов журнал с ротацией, а не безразмерный json-file")]
    public void ServiceContainersRotateLogs()
    {
        var tunnel = TestGraph.Tunnel();

        var proxy = new TgWebProxyServiceViewModels
        {
            Title = "Прокси", Hostname = "one.example.com", AcmeEmail = "me@example.com",
            ServiceRoute = tunnel, TargetPort = 24443, HttpTargetPort = 24444,
        };

        var tproxyCompose = TproxyConfigBuilder.ComposeSpec(
            TproxyConfigBuilder.Build(proxy, Consts.Paths.WebProxy, 8888),
            Consts.Images.Tproxy, proxy.ContainerName, "198.51.100.20");

        var socks5 = new Sock5ServiceViewModels
        {
            Title = "S5", ServiceRoute = tunnel, PublicPort = 1080, TargetPort = 24446,
            User = "u", Password = "p",
        };

        var socks5Compose = Socks5ConfigBuilder.ComposeSpec(
            Socks5ConfigBuilder.Build(socks5, Consts.Paths.Socks5),
            Consts.Images.Socks5, socks5.ContainerName);

        var vless = new VlessProxyServiceViewModels
        {
            Title = "VL", ServiceRoute = tunnel, PublicPort = 8443, TargetPort = 24447,
            Uuid = "11111111-2222-3333-4444-555555555555", Dest = "www.example.com:443",
            ServerNames = "www.example.com", ShortId = "abc12345",
            PrivateKey = VlessProxyServiceViewModels.NewPrivateKey(),
        };

        var vlessCompose = VlessConfigBuilder.ComposeSpec(
            VlessConfigBuilder.Build(vless, Consts.Paths.Vless),
            Consts.Images.Vless, vless.ContainerName);

        foreach (var (title, compose) in new[] { ("tproxy", tproxyCompose), ("socks5", socks5Compose), ("vless", vlessCompose) })
        {
            Assert.True(compose.Contains("    logging:", StringComparison.Ordinal),
                $"{title}: у контейнера есть настройка журнала:\n" + compose);
            Assert.True(compose.Contains("      driver: \"json-file\"", StringComparison.Ordinal),
                $"{title}: журнал пишется json-file (его читает шаг при разборе падения)");
            Assert.True(compose.Contains("        max-size: \"10m\"", StringComparison.Ordinal),
                $"{title}: журнал ограничен по размеру");
            Assert.True(compose.Contains("        max-file: \"3\"", StringComparison.Ordinal),
                $"{title}: число файлов журнала ограничено");
        }
    }

    [Fact]
    [Trait("Purpose", "Файлы секретов получают права 600, как в оригинальном configure_container.sh")]
    public async Task SecretFilesAreRestricted()
    {
        var proxy = new TgWebProxyServiceViewModels
        {
            Title = "Прокси", Hostname = "one.example.com", AcmeEmail = "me@example.com",
            ServiceRoute = TestGraph.Tunnel(), TargetPort = 24443, HttpTargetPort = 24444,
        };

        var plan = TproxyConfigBuilder.Build(proxy, Consts.Paths.WebProxy, 8888);

        var secret = plan.Files.Single(file => file.Path.EndsWith("/data/secret", StringComparison.Ordinal));
        var profiles = plan.Files.Single(file => file.Path.EndsWith("/data/profiles.json", StringComparison.Ordinal));

        Check.Equal("600", secret.Mode, "права на файл секрета");
        Check.Equal("600", profiles.Mode, "права на профили: в них тот же секрет");
        Check.Equal(null, plan.Files.Single(file => file.Path.EndsWith("Caddyfile", StringComparison.Ordinal)).Mode,
            "конфиги без секретов правами не трогаем");

        // Права ставятся одной командой на все файлы с режимом — и ставятся всегда,
        // даже когда содержимое не менялось: файл могли переписать руками.
        var session = new FakeRemoteSession();

        await new ContainerRun(session, "VPS", TimeSpan.FromSeconds(5))
            .WriteFilesAsync(plan.Files, CancellationToken.None);

        var chmod = session.Commands.SingleOrDefault(command => command.StartsWith("chmod 600", StringComparison.Ordinal));

        Check.NotNull(chmod, "команда chmod 600 уходит на узел: " + string.Join(" | ", session.Commands));
        Assert.True(chmod!.Contains($"{plan.DataDirectory}/secret", StringComparison.Ordinal),
            "в правах 600 — файл секрета: " + chmod);
        Assert.True(chmod.Contains($"{plan.DataDirectory}/profiles.json", StringComparison.Ordinal),
            "в правах 600 — профили: " + chmod);
    }
}
