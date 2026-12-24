using System;
using System.Linq;
using DoubleHop.Core2.Deployment;
using DoubleHop.Core2.Deployment.Awg;
using DoubleHop.Core2.Deployment.Format;
using DoubleHop.Core2.Deployment.Mtproto;
using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Deployment.Socks5;
using DoubleHop.Core2.Deployment.Tproxy;
using DoubleHop.Core2.Deployment.Vless;
using DoubleHop.Core2.Models.Services;

namespace DoubleHop.Tests;

/// <summary>
/// Тексты, которые уезжают на узел, собраны с переводами строк <c>LF</c>.
/// </summary>
/// <remarks>
/// <para>
/// Шаблоны скриптов и конфигов пишутся <c>AppendLine</c>, а приложение работает на Windows,
/// то есть по умолчанию получается <c>CRLF</c>. На Linux-узле это ломается молча и не там,
/// где искать: <c>#!/bin/sh\r</c> не находится, скрипт запуска «есть, но не запускается»,
/// а <c>awg-quick</c> считает <c>\r</c> частью значения.
/// </para>
/// <para>
/// Проверяются сразу две вещи: самого <c>\r</c> нет, и хеш содержимого совпадает с тем,
/// что действительно уедет на узел. Второе важнее первого: если нормализовать только при
/// отправке, шаг будет считать файл изменённым на каждом прогоне и пересоздавать контейнер.
/// </para>
/// </remarks>
public class LineEndingsTests
{
    [Fact]
    [Trait("Purpose", "Скрипты запуска и конфиги сервисов не содержат CR: на Linux это ломает запуск")]
    public void ServiceArtifactsUseLfOnly()
    {
        var tunnel = TestGraph.Tunnel();

        var socks5 = new Sock5ServiceViewModels
        {
            Title = "S5", ServiceRoute = tunnel, PublicPort = 1080, TargetPort = 24446,
            User = "u", Password = "p",
        };

        var proxy = new TgWebProxyServiceViewModels
        {
            Title = "Прокси", Hostname = "one.example.com", AcmeEmail = "me@example.com",
            ServiceRoute = tunnel, TargetPort = 24443, HttpTargetPort = 24444,
        };

        var mtproto = new MtProtoServiceViewModels
        {
            Title = "MT", PublicPort = 44443, TargetPort = 24445, ServiceRoute = tunnel,
            FakeTls = true, FakeTlsDomain = "mask.example.com",
            AdditionalSecrets = "0123456789abcdef0123456789abcdef",
        };

        var vless = new VlessProxyServiceViewModels
        {
            Title = "VL", ServiceRoute = tunnel, PublicPort = 8443, TargetPort = 24447,
            Uuid = "11111111-2222-3333-4444-555555555555", Dest = "www.example.com:443",
            ServerNames = "www.example.com", ShortId = "abc12345",
            PrivateKey = VlessProxyServiceViewModels.NewPrivateKey(),
        };

        var files = Socks5ConfigBuilder.Build(socks5, Consts.Paths.Socks5).Files
            .Concat(TproxyConfigBuilder.Build(proxy, Consts.Paths.WebProxy, 8888).Files)
            .Concat(MtprotoConfigBuilder.Build(mtproto, Consts.Paths.MtProto).Files)
            .Concat(VlessConfigBuilder.Build(vless, Consts.Paths.Vless).Files)
            .ToArray();

        Assert.True(files.Length > 0, "файлы сервисов должны собраться");

        foreach (var file in files)
            NoCarriageReturn(file.Content, file.Path);

        // Скрипт запуска начинается с shebang: именно на нём CR ломает запуск.
        var starts = files.Where(file => file.Path.EndsWith("start.sh", StringComparison.Ordinal)).ToArray();

        Assert.True(starts.Length >= 4, "ожидались скрипты запуска всех сервисов: " + starts.Length);

        foreach (var start in starts)
        {
            Assert.True(start.Content.StartsWith("#!/bin/sh\n", StringComparison.Ordinal),
                $"{start.Path}: shebang должен заканчиваться LF: " +
                string.Join(" ", start.Content.Take(12).Select(symbol => (int)symbol)));
        }
    }

    [Fact]
    [Trait("Purpose", "Конфиги интерфейсов AWG собраны с LF, и их хеш совпадает с содержимым")]
    public void AwgConfigsUseLfAndHashMatches()
    {
        var tunnel = TestGraph.Tunnel();
        var service = TestGraph.AwgService(tunnel);
        service.AddPeer.Execute(null);

        var serviceConfig = AwgServiceConfigBuilder.Build(service, Consts.Paths.Awg);

        NoCarriageReturn(serviceConfig.Content, serviceConfig.Path);
        Check.Equal(HashText.Sha256Hex(serviceConfig.Content), serviceConfig.Hash,
            "хеш конфига сервиса считается по тому же тексту, что уедет на узел");

        var plan = TunnelConfigBuilder.Build(tunnel, Consts.Paths.Awg, ["10.20.20.0/24"]);

        NoCarriageReturn(plan.SideA.Content, plan.SideA.Path);
        NoCarriageReturn(plan.SideB.Content, plan.SideB.Path);
        Check.Equal(HashText.Sha256Hex(plan.SideA.Content), plan.SideA.Hash, "хеш стороны A");
        Check.Equal(HashText.Sha256Hex(plan.SideB.Content), plan.SideB.Hash, "хеш стороны B");
    }

    [Fact]
    [Trait("Purpose", "Файл compose тоже собирается с LF: его хеш сравнивается с файлом на узле")]
    public void ComposeSpecUsesLfOnly()
    {
        var socks5 = new Sock5ServiceViewModels
        {
            Title = "S5", ServiceRoute = TestGraph.Tunnel(), PublicPort = 1080, TargetPort = 24446,
            User = "u", Password = "p",
        };

        var compose = Socks5ConfigBuilder.ComposeSpec(
            Socks5ConfigBuilder.Build(socks5, Consts.Paths.Socks5), Consts.Images.Socks5, socks5.ContainerName);

        NoCarriageReturn(compose, "compose.yaml");
        Assert.True(compose.Contains("\n    container_name:", StringComparison.Ordinal),
            "строки compose разделены LF:\n" + compose);
    }

    [Fact]
    [Trait("Purpose", "Файл на узел нормализуется в конструкторе: CRLF из шаблона до узла не доедет")]
    public void RemoteFileNormalizesLineEndings()
    {
        var file = new RemoteFile("/opt/doublehop/x/start.sh", "#!/bin/sh\r\necho one\r\necho two\r");

        Check.Equal("#!/bin/sh\necho one\necho two\n", file.Content, "CRLF и одиночный CR заменены на LF");
        Check.Equal("/opt/doublehop/x/start.sh", file.Path, "путь не меняется");
        Check.Equal(false, file.Executable, "флаг запуска по умолчанию не выставлен");
        Check.Equal(null, file.Mode, "права по умолчанию не заданы");

        // Текст без CR остаётся прежним объектом: нормализация не должна ничего пересобирать.
        const string plain = "#!/bin/sh\necho hi\n";

        Assert.True(ReferenceEquals(plain, LineEndings.Lf(plain)), "текст с LF не копируется");
    }

    private static void NoCarriageReturn(string content, string subject) =>
        Assert.False(content.Contains('\r', StringComparison.Ordinal),
            $"{subject}: в тексте есть CR — на Linux-узле такой файл ломается");
}
