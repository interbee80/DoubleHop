using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using DoubleHop.Core2.Enums;
using DoubleHop.Core2.Models;
using DoubleHop.Core2.Models.Services;
using DoubleHop.Core2.Serialization;

namespace DoubleHop.Tests;

/// <summary>
/// Формат файла проекта: он же пользовательские данные, поэтому круговой рейс проверяется
/// с каждым типом сервиса и со ссылками между узлами.
/// </summary>
/// <remarks>
/// Сломанная сериализация не падает в приложении сразу: проект сохранится, а через день
/// откроется без половины настроек. Тесты держат контракт целиком — от полиморфного
/// дискриминатора до позиции узла на полотне.
/// </remarks>
public class SerializationTests
{
    [Fact]
    [Trait("Purpose", "Проект со всеми типами сервисов переживает JSON без потерь и со ссылками")]
    public void ProjectRoundTripsThroughJson()
    {
        var project = BuildFullProject();

        var json = ProjectFile.ToJson(project);
        var restored = ProjectFile.FromJson(json);

        // Узлы и их идентификаторы.
        Check.Equal(project.Vps.Length, restored.Vps.Length, "узлов после чтения");
        Check.Equal(project.Tunnels.Length, restored.Tunnels.Length, "туннелей после чтения");
        Check.Equal(project.Services.Length, restored.Services.Length, "сервисов после чтения");
        Check.Equal(project.AllNodes.Count, restored.AllNodes.Count, "узлов в схеме после чтения");

        foreach (var original in project.AllNodes)
        {
            var copy = restored.AllNodes.SingleOrDefault(node => node.Id == original.Id);

            Check.NotNull(copy, $"узел «{original.Title}» должен вернуться с тем же Id");
            Check.Equal(original.GetType(), copy!.GetType(), $"тип узла «{original.Title}»");
            Check.Equal(original.Title, copy.Title, $"заголовок узла «{original.Title}»");
            Check.Equal(original.On, copy.On, $"признак «включён» у «{original.Title}»");
            Check.Equal(original.Position, copy.Position, $"позиция на полотне у «{original.Title}»");
        }

        // Ссылки восстанавливаются по идентификаторам.
        var tunnel = restored.Tunnels.Single();
        var client = restored.Vps.Single(node => node.Title == "A");
        var server = restored.Vps.Single(node => node.Title == "B");

        Assert.True(ReferenceEquals(tunnel.VpsA, client), "туннель должен ссылаться на узел A");
        Assert.True(ReferenceEquals(tunnel.VpsB, server), "туннель должен ссылаться на узел B");

        foreach (var service in restored.Services)
            Assert.True(ReferenceEquals(service.ServiceRoute, tunnel), $"сервис «{service.Title}» должен ссылаться на туннель");
    }

    [Fact]
    [Trait("Purpose", "Настройки каждого протокола сохраняются и возвращаются как были")]
    public void ServiceSettingsSurviveRoundTrip()
    {
        var project = BuildFullProject();
        var restored = ProjectFile.FromJson(ProjectFile.ToJson(project));

        var proxy = restored.Services.OfType<TgWebProxyServiceViewModels>().Single();
        Check.Equal("one.example.com", proxy.Hostname, "домен веб-прокси");
        Check.Equal((ushort)80, proxy.HttpPort, "HTTP-порт веб-прокси");
        Check.Equal(SecretMode.RandomTls, proxy.CarrierMode, "режим переноса (перечисление)");
        Check.Equal("me@example.com", proxy.AcmeEmail, "e-mail для Let's Encrypt");

        var mtproto = restored.Services.OfType<MtProtoServiceViewModels>().Single();
        Check.Equal(4, (int)mtproto.Workers, "воркеры MTProto");
        Check.Equal("0123456789abcdef0123456789abcdef", mtproto.Tag, "тег MTProto");
        Assert.True(mtproto.FakeTls, "FakeTLS сохраняется");

        var socks5 = restored.Services.OfType<Sock5ServiceViewModels>().Single();
        Check.Equal("user1", socks5.User, "логин SOCKS5");
        Check.Equal("pass1", socks5.Password, "пароль SOCKS5");
        Check.Equal(8, (int)socks5.MaxConnect, "лимит соединений SOCKS5");

        var vless = restored.Services.OfType<VlessProxyServiceViewModels>().Single();
        Check.Equal("11111111-2222-3333-4444-555555555555", vless.Uuid, "UUID VLESS");
        Check.Equal("xtls-rprx-vision", vless.Flow, "flow VLESS");
        Check.Equal("www.example.com:443", vless.Dest, "маскируемый сайт VLESS");
        Check.Equal("abc12345", vless.ShortId, "short id VLESS");
        Check.Equal("safari", vless.Fingerprint, "отпечаток VLESS");
        Check.Equal(VlessProxyServiceViewModels.PublicKeyOf(vless.PrivateKey), vless.PublicKey,
            "публичный ключ VLESS считается из сохранённого приватного");

        var awg = restored.Services.OfType<AmneziaAwgServiceViewModels>().Single();
        Check.Equal("10.20.20.1/24", awg.Peer.Address, "адрес стороны сервиса AWG");
        Check.Equal(1, awg.Peers.Count, "пиров клиента у AWG");
        Check.Equal("Клиент", awg.Peers[0].Title, "имя первого пира");

        var tunnel = restored.Tunnels.Single();
        Check.Equal((ushort)1500, tunnel.AmneziaConfig.Mtu, "MTU туннеля");
        Check.Equal((ushort)1234, tunnel.AmneziaConfig.Jmax, "Jmax обфускации");
        Check.Equal("10.10.10.1/24", tunnel.PeerA.Address, "адрес стороны A туннеля");
    }

    [Fact]
    [Trait("Purpose", "Полиморфный сервис пишет protocol первым — файл остаётся разбираемым и по полю")]
    public void ServiceConverterWritesProtocolFirst()
    {
        AbstractServiceViewModels service = new Sock5ServiceViewModels { Title = "Прокси", User = "u", Password = "p" };

        var json = JsonSerializer.Serialize(service, ProjectFile.Options);
        var properties = JsonNode.Parse(json)!.AsObject().Select(pair => pair.Key).ToArray();

        // Порядок проверяем по разобранному объекту: файл пишется с отступами, и строка
        // «начинается с {"protocol"» ничего бы не значила.
        Check.Equal(ServiceJsonConverter.DiscriminatorName, properties.FirstOrDefault(),
            "discriminator должен быть первым полем: " + string.Join(", ", properties));

        var restored = JsonSerializer.Deserialize<AbstractServiceViewModels>(json, ProjectFile.Options);

        Check.NotNull(restored, "сервис должен прочитаться обратно");
        Check.Equal(typeof(Sock5ServiceViewModels), restored!.GetType(), "тип сервиса после чтения");
    }

    [Fact]
    [Trait("Purpose", "Без поля protocol сервис не разбирается — с понятной ошибкой, а не пустым объектом")]
    public void MissingDiscriminatorIsReported()
    {
        var failed = false;

        try
        {
            _ = JsonSerializer.Deserialize<AbstractServiceViewModels>("{\"Title\":\"без протокола\"}", ProjectFile.Options);
        }
        catch (JsonException e)
        {
            failed = e.Message.Contains(ServiceJsonConverter.DiscriminatorName, StringComparison.Ordinal);
        }

        Assert.True(failed, "ожидалось JsonException с упоминанием поля protocol");
    }

    [Fact]
    [Trait("Purpose", "Позиция узла пишется объектом с X и Y, а не строкой")]
    public void PointIsWrittenAsObject()
    {
        var project = BuildFullProject();

        var json = JsonNode.Parse(ProjectFile.ToJson(project))!;
        var node = json["Vps"]![0]!;

        Check.NotNull(node["Position"], "позиция должна попасть в файл");
        Assert.True(node["Position"]!.AsObject().ContainsKey("X") && node["Position"]!.AsObject().ContainsKey("Y"),
            "позиция пишется как объект с X и Y: " + node["Position"]!.ToJsonString());
    }

    /// <summary>Проект, в котором есть по одному сервису каждого протокола и заполненные настройки.</summary>
    private static ProjectViewModel BuildFullProject()
    {
        var client = new VpsViewModels
        {
            Title = "A",
            PublicAddress = "198.51.100.10",
            Position = new System.Drawing.PointF(120, 40),
        };
        client.Ssh.Host = "a.example.com";
        client.Ssh.Port = 2222;
        client.Ssh.User = "root";
        client.Ssh.Password = "secret";

        var server = new VpsViewModels
        {
            Title = "B",
            PublicAddress = "198.51.100.20",
            Position = new System.Drawing.PointF(320, 40),
        };

        var tunnel = new TunnelViewModels { Title = "Туннель", VpsA = client, VpsB = server };
        tunnel.PeerA.Address = "10.10.10.1/24";
        tunnel.PeerB.Address = "10.10.10.2/24";
        tunnel.PeerA.GenerateKey();
        tunnel.PeerB.GenerateKey();
        tunnel.AmneziaConfig.Mtu = 1500;
        tunnel.AmneziaConfig.Jmax = 1234;
        tunnel.ListenPort = 8443;

        var proxy = new TgWebProxyServiceViewModels
        {
            Title = "Прокси",
            ServiceRoute = tunnel,
            Hostname = "one.example.com",
            AcmeEmail = "me@example.com",
            HttpPort = 80,
            TargetPort = 24443,
            HttpTargetPort = 24444,
            CarrierMode = SecretMode.RandomTls,
            Secret = "aabbccddeeff00112233445566778899",
        };

        var mtproto = new MtProtoServiceViewModels
        {
            Title = "MTProto",
            ServiceRoute = tunnel,
            PublicPort = 44443,
            TargetPort = 24445,
            Workers = 4,
            Tag = "0123456789abcdef0123456789abcdef",
            FakeTls = true,
        };

        var socks5 = new Sock5ServiceViewModels
        {
            Title = "SOCKS5",
            ServiceRoute = tunnel,
            PublicPort = 1080,
            TargetPort = 24446,
            User = "user1",
            Password = "pass1",
            MaxConnect = 8,
        };

        var vless = new VlessProxyServiceViewModels
        {
            Title = "VLESS",
            ServiceRoute = tunnel,
            PublicPort = 8443,
            TargetPort = 24447,
            Uuid = "11111111-2222-3333-4444-555555555555",
            Flow = "xtls-rprx-vision",
            Dest = "www.example.com:443",
            ServerNames = "www.example.com",
            ShortId = "abc12345",
            Fingerprint = "safari",
            PrivateKey = VlessProxyServiceViewModels.NewPrivateKey(),
        };

        var awg = new AmneziaAwgServiceViewModels
        {
            Title = "AWG",
            ServiceRoute = tunnel,
            PublicPort = 51820,
        };
        awg.Peer.Address = "10.20.20.1/24";
        awg.Peer.GenerateKey();
        awg.AddPeer.Execute(null);
        awg.Peers[0].Title = "Клиент";

        var project = new ProjectViewModel();

        foreach (var node in new AbstractProtocolViewModels[]
                 {
                     client, server, tunnel, proxy, mtproto, socks5, vless, awg,
                 })
        {
            project.AllNodes.Add(node);
        }

        project.RebuildCollections();

        return project;
    }
}
