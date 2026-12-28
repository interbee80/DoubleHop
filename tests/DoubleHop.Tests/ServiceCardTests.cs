using System;
using System.Linq;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;

namespace DoubleHop.Tests;

/// <summary>
/// Карточка сервиса: что она показывает и о чём предупреждает.
/// </summary>
/// <remarks>
/// Данные собираются в ядре, поэтому проверяются без MAUI и без устройства. Главное, что
/// должно быть верно: ссылки берутся из общего сборщика шаринга (не собираются заново),
/// поля протокола описывает сам протокол, а предупреждения — те же, что скажет прогон.
/// </remarks>
public sealed class ServiceCardTests
{
    private static VpsViewModels Node(string title) =>
        new() { Title = title, PublicAddress = "198.51.100.10" };

    /// <summary>Проект с прямым сервисом на узле.</summary>
    private static (ProjectViewModel Project, VpsViewModels Node, T Service) Direct<T>()
        where T : AbstractServiceViewModels, new()
    {
        var node = Node("A");

        var project = new ProjectViewModel();
        project.AllNodes.Add(node);

        var service = new T { Title = "svc" };
        project.AllNodes.Add(service);
        service.ServiceRoute = node;

        return (project, node, service);
    }

    [Fact]
    [Trait("Purpose", "Прямой сервис: маршрут, адрес и порт берутся из модели, а не собираются заново")]
    public void DirectServiceShowsRouteAndEndpoint()
    {
        var (_, node, service) = Direct<VlessProxyServiceViewModels>();
        service.PublicPort = 8443;
        service.TargetPort = 9443;

        var card = ServiceCard.For(service);

        Check.Equal("svc", card.Title, "название");
        Check.Equal(node.ClientAddress, card.AddressText, "адрес клиента — адрес узла");

        // В прямом режиме клиент подключается к порту контейнера: пробрасывать некуда.
        // Это правило модели (EntryPort), и карточка обязана его повторять, а не брать PublicPort.
        Check.Equal("9443", card.PortText, "порт клиента — порт контейнера, а не публичный");
        Assert.Contains("A", card.RouteText, StringComparison.Ordinal);
        Assert.Contains("direct", card.Subtitle, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    [Trait("Purpose", "Туннельный сервис: в маршруте видны обе стороны, в подписи — туннель")]
    public void TunnelServiceShowsBothSides()
    {
        var a = Node("Вход");
        var b = Node("Выход");

        var project = new ProjectViewModel();
        project.AllNodes.Add(a);
        project.AllNodes.Add(b);

        var tunnel = new TunnelViewModels { Title = "T" };
        tunnel.VpsA = a;
        tunnel.VpsB = b;
        project.AllNodes.Add(tunnel);

        var service = new Sock5ServiceViewModels { Title = "socks" };
        project.AllNodes.Add(service);
        service.ServiceRoute = tunnel;

        var card = ServiceCard.For(service);

        Assert.Contains("Вход", card.RouteText, StringComparison.Ordinal);
        Assert.Contains("Выход", card.RouteText, StringComparison.Ordinal);

        // Язык по умолчанию в тестах — английский (см. TestAssembly), поэтому подпись
        // проверяется английской: переводы проверяет отдельный сканер языковых файлов.
        Assert.Contains("tunnel", card.Subtitle, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    [Trait("Purpose", "Ссылка для клиента берётся из общего сборщика шаринга, а не собирается копией")]
    public void LinkComesFromShareFactory()
    {
        var (_, _, service) = Direct<Sock5ServiceViewModels>();

        var card = ServiceCard.For(service);

        Assert.True(card.HasConnections, "есть что копировать");
        Assert.Contains(service.PublicLink, card.Connections.Select(connection => connection.Payload));
        Assert.True(card.Connections[0].IsLink, "это ссылка, а не файл");
    }

    [Fact]
    [Trait("Purpose", "QR-код в карточку не попадает: строку копируют или открывают, рисовать нечего")]
    public void QrCodeIsNotAConnection()
    {
        var (_, _, service) = Direct<VlessProxyServiceViewModels>();

        var card = ServiceCard.For(service);

        Assert.DoesNotContain(card.Connections,
            connection => connection.Title.StartsWith("QR", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("Purpose", "Поле протокола описывает сам протокол: интерфейс AmneziaWG виден без проекта")]
    public void ProtocolDescribesItsOwnFields()
    {
        var (_, _, awg) = Direct<AmneziaAwgServiceViewModels>();
        awg.AmneziaConfig.Interface = "awg7";

        var card = ServiceCard.For(awg);

        Assert.Contains(card.Details, detail => detail.Value == "awg7");
    }

    [Fact]
    [Trait("Purpose", "Имя контейнера есть в карточке: по нему сервис узнают в docker ps")]
    public void ContainerNameIsShown()
    {
        var (_, _, service) = Direct<VlessProxyServiceViewModels>();

        var card = ServiceCard.For(service);

        Assert.Contains(card.Details, detail => detail.Value == service.ContainerName);
    }

    [Fact]
    [Trait("Purpose", "Пустые поля протокола не занимают место строкой «—»")]
    public void EmptyDetailsAreSkipped()
    {
        var (_, _, service) = Direct<MtProtoServiceViewModels>();
        service.FakeTlsDomain = "";

        var card = ServiceCard.For(service);

        Assert.DoesNotContain(card.Details, detail => detail.Value.Length == 0);
    }

    [Fact]
    [Trait("Purpose", "Выключенный сервис предупреждает об этом: карточка не выдаёт его за рабочий")]
    public void DisabledServiceWarns()
    {
        var (_, _, service) = Direct<VlessProxyServiceViewModels>();
        service.On = false;

        var card = ServiceCard.For(service);

        Assert.True(card.HasWarnings, "есть предупреждение");
        Assert.False(card.IsEnabled, "сервис выключен");
    }

    [Fact]
    [Trait("Purpose", "Сервис без маршрута предупреждает: клиенту некуда подключаться")]
    public void ServiceWithoutRouteWarns()
    {
        var service = new VlessProxyServiceViewModels { Title = "none" };

        var card = ServiceCard.For(service);

        Assert.True(card.HasWarnings, "есть предупреждение");
        Check.Equal("", card.AddressText, "адреса нет");
    }

    [Fact]
    [Trait("Purpose", "Проверка протокола спрашивается у реестра: карточка не заводит своих правил")]
    public void ValidationComesFromRegistry()
    {
        var (_, _, service) = Direct<Sock5ServiceViewModels>();

        // Пустой логин — ошибка, которую знает валидатор SOCKS5.
        service.User = "";

        var card = ServiceCard.For(service);

        Assert.True(card.HasWarnings, "валидатор сообщил о проблеме");
    }

    [Fact]
    [Trait("Purpose", "Карточка собирается для любого протокола реестра без исключений")]
    public void EveryRegisteredProtocolBuilds()
    {
        foreach (var kind in DoubleHop.Core.Services.ServiceKinds.All)
        {
            var service = kind.Create();
            service.Title = kind.Title;

            // Null-маршрут — самый «злой» случай: часть полей недоступна.
            var card = ServiceCard.For(service);

            Check.Equal(kind.Title, card.Title, $"карточка для {kind.Protocol}");
            Assert.False(string.IsNullOrWhiteSpace(card.Subtitle), $"подпись для {kind.Protocol}");
            Assert.False(string.IsNullOrWhiteSpace(card.RouteText), $"маршрут для {kind.Protocol}");
        }
    }

    [Fact]
    [Trait("Purpose", "Протокол в подписи назван по-человечески, а не именем перечисления")]
    public void ProtocolTitleIsHumanReadable()
    {
        var (_, _, service) = Direct<TgWebProxyServiceViewModels>();

        var card = ServiceCard.For(service);

        Assert.Contains("Telegram WebProxy", card.Subtitle, StringComparison.Ordinal);
    }
}
