using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Localization;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Models.Sharing;
using DoubleHop.Core.Services;

namespace DoubleHop.Core.Models;

/// <summary>Одна строка карточки сервиса: подпись и значение.</summary>
/// <param name="Label">Что это за строка — уже переведённая подпись.</param>
/// <param name="Value">Значение; пустая строка — показывать нечего.</param>
public sealed record ServiceDetail(string Label, string Value);

/// <summary>Готовое подключение сервиса: заголовок и содержимое.</summary>
/// <param name="Title">Заголовок варианта: «Ссылка», имя клиента AmneziaWG.</param>
/// <param name="Payload">Что копируют: ссылка или конфиг.</param>
/// <param name="IsLink">Это ссылка (её можно открыть), а не файл конфигурации.</param>
public sealed record ServiceConnection(string Title, string Payload, bool IsLink);

/// <summary>
/// Всё, что карточка сервиса показывает: маршрут, порты, настройки и ссылки.
/// </summary>
/// <remarks>
/// <para>
/// Собрано в ядре, а не в мобильном слое: те же данные нужны настольному приложению, а
/// правило «какой порт настоящий» уже живёт в модели
/// (<see cref="AbstractServiceViewModels.EntryPort"/>). Мобильный экран не должен повторять
/// ни одного протокола и ни одного правила — он только раскладывает готовые строки по разметке.
/// </para>
/// <para>
/// Ссылки берутся из <see cref="ShareFactory"/>: это единственное место, где собран формат
/// для каждого протокола. Своя сборка ссылки в карточке означала бы вторую копию, которая
/// однажды разошлась бы с тем, что уходит клиенту.
/// </para>
/// </remarks>
public sealed class ServiceCard
{
    private ServiceCard(
        AbstractServiceViewModels service,
        string subtitle,
        string routeText,
        string addressText,
        string portText,
        IReadOnlyList<ServiceDetail> details,
        IReadOnlyList<ServiceConnection> connections,
        IReadOnlyList<string> warnings)
    {
        Service = service;
        Title = service.Title;
        Subtitle = subtitle;
        RouteText = routeText;
        AddressText = addressText;
        PortText = portText;
        Details = details;
        Connections = connections;
        Warnings = warnings;
    }

    /// <summary>Модель сервиса: из неё берутся поля при действиях.</summary>
    public AbstractServiceViewModels Service { get; }

    /// <summary>Название сервиса.</summary>
    public string Title { get; }

    /// <summary>Протокол и размещение: «VLESS · через туннель».</summary>
    public string Subtitle { get; }

    /// <summary>Маршрут словами: «A → B» или «на ‹узел›».</summary>
    public string RouteText { get; }

    /// <summary>Адрес, по которому подключается клиент; пусто — маршрут не задан.</summary>
    public string AddressText { get; }

    /// <summary>Порт для клиента; пусто — порт не задан.</summary>
    public string PortText { get; }

    /// <summary>Настройки протокола: интерфейс, домен, SNI и прочее.</summary>
    public IReadOnlyList<ServiceDetail> Details { get; }

    /// <summary>Готовые подключения: ссылки или конфиги клиентов.</summary>
    public IReadOnlyList<ServiceConnection> Connections { get; }

    /// <summary>Что мешает подключению; пусто — сервис настроен.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Есть что копировать: ссылка или конфиг собрались.</summary>
    public bool HasConnections => Connections.Count > 0;

    /// <summary>Есть о чём предупредить.</summary>
    public bool HasWarnings => Warnings.Count > 0;

    /// <summary>Сервис включён в проекте.</summary>
    public bool IsEnabled => Service.On;

    /// <summary>
    /// Собирает карточку сервиса.
    /// </summary>
    /// <remarks>
    /// Ошибки сборки ссылок не выходят наружу: пустая ссылка уже означает «делиться нечем»,
    /// а падать из-за одного незаполненного поля незачем — карточка покажет предупреждение.
    /// </remarks>
    public static ServiceCard For(AbstractServiceViewModels service)
    {
        ArgumentNullException.ThrowIfNull(service);

        return new ServiceCard(
            service,
            BuildSubtitle(service),
            BuildRoute(service),
            addressText: service.EntryHost,
            portText: service.EntryPort == 0
                ? ""
                : service.EntryPort.ToString(CultureInfo.InvariantCulture),
            details: BuildDetails(service),
            connections: BuildConnections(service),
            warnings: BuildWarnings(service));
    }

    /// <summary>Протокол и размещение — подпись под названием.</summary>
    private static string BuildSubtitle(AbstractServiceViewModels service)
    {
        var protocol = ProtocolTitle(service.Protocol);
        var placement = Localizer.T(service.IsDirect
            ? "Model.Service.Placement.Direct"
            : "Model.Service.Placement.Tunnel");

        return protocol + " · " + placement;
    }

    /// <summary>Маршрут словами: у туннеля обе стороны, у прямого — только узел.</summary>
    /// <remarks>
    /// <para>
    /// Берутся названия <b>узлов</b>, а не пиров туннеля: <c>PeerA</c>/<c>PeerB</c> — это
    /// концы внутри туннеля, и их заголовки по умолчанию не совпадают с именами серверов.
    /// Человеку нужно узнать «откуда → куда», а не техническое имя пира.
    /// </para>
    /// <para>
    /// Одна строка вместо двух полей: у прямого размещения выхода нет, и второе поле
    /// осталось бы пустым.
    /// </para>
    /// </remarks>
    private static string BuildRoute(AbstractServiceViewModels service) => service.ServiceRoute switch
    {
        TunnelViewModels { VpsA: { } from, VpsB: { } to } => Localizer.F(
            "Model.Service.Route.ThroughTunnel",
            ("from", from.Title),
            ("to", to.Title)),

        // Туннель есть, но одна из сторон не связана: проект битый, и карточка говорит об этом.
        TunnelViewModels => Localizer.T("Model.Service.Route.BrokenTunnel"),

        VpsViewModels direct => Localizer.F("Model.Service.Route.Direct", ("node", direct.Title)),
        _ => Localizer.T("Model.Service.Route.Missing"),
    };

    /// <summary>Настройки протокола, которые полезно видеть без открытия проекта.</summary>
    /// <remarks>
    /// Поля протокола описывает он сам через реестр: новый сервис получит свою строку,
    /// не правя карточку. Пустые значения отбрасываются — строка «Домен: —» ничего
    /// не сообщает, а место на экране телефона занимает.
    /// </remarks>
    private static IReadOnlyList<ServiceDetail> BuildDetails(AbstractServiceViewModels service)
    {
        var details = new List<ServiceDetail>();

        details.Add(new ServiceDetail(Localizer.T("Model.Service.ContainerName.Title"), service.ContainerName));

        if (service is PortForwardServiceViewModels { TargetPort: > 0 } forward)
        {
            details.Add(new ServiceDetail(
                Localizer.T("Model.Service.TargetPort.Title"),
                forward.TargetPort.ToString(CultureInfo.InvariantCulture)));
        }

        if (ServiceKinds.TryGet(service.Protocol, out var kind) && kind.Describe is { } describe)
            details.AddRange(describe(service).Where(detail => detail.Value.Length > 0));

        return details;
    }

    /// <summary>Готовые подключения из общего сборщика шаринга.</summary>
    private static IReadOnlyList<ServiceConnection> BuildConnections(AbstractServiceViewModels service)
    {
        try
        {
            var connections = new List<ServiceConnection>();

            foreach (var share in ShareFactory.For(service))
            {
                // QR-код в карточке не нужен: строку всё равно копируют или открывают.
                if (share.Kind == ShareKind.QrCode)
                    continue;

                connections.Add(new ServiceConnection(share.Title, share.Payload, share.Kind == ShareKind.Link));
            }

            return connections;
        }
        catch (Exception)
        {
            // Незаполненное поле протокола не должно превращать карточку в ошибку:
            // предупреждение уже собрано выше, а копировать просто нечего.
            return [];
        }
    }

    /// <summary>Что мешает подключению — теми же правилами, что и при развёртывании.</summary>
    /// <remarks>
    /// Валидатор протокола спрашивается через реестр: он проверяет ровно те поля, из которых
    /// собирается конфиг, поэтому карточка не разойдётся с тем, что скажет прогон.
    /// </remarks>
    private static IReadOnlyList<string> BuildWarnings(AbstractServiceViewModels service)
    {
        var warnings = new List<string>();

        if (!service.On)
            warnings.Add(Localizer.T("Model.Service.Warning.Disabled"));

        if (service.ServiceRoute is null)
            warnings.Add(Localizer.T("Model.Service.Warning.NoRoute"));

        if (service.EntryHost.Length == 0)
            warnings.Add(Localizer.T("Model.Service.Warning.NoAddress"));

        if (service.EntryPort == 0)
            warnings.Add(Localizer.T("Model.Service.Warning.NoPort"));

        if (ServiceKinds.TryGet(service.Protocol, out var kind))
        {
            try
            {
                warnings.AddRange(kind.Validate(service));
            }
            catch (Exception)
            {
                // Проверка упала на неполной модели: это уже повод предупредить, а не падать.
                warnings.Add(Localizer.T("Model.Service.Warning.NotChecked"));
            }
        }

        return warnings;
    }

    /// <summary>Название протокола для человека: из реестра, иначе имя перечисления.</summary>
    private static string ProtocolTitle(ProtocolType protocol) =>
        ServiceKinds.TryGet(protocol, out var kind) ? kind.Title : protocol.ToString();
}
