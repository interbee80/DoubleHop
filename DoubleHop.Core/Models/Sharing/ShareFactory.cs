using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using DoubleHop.Core.Deployment.Awg;
using DoubleHop.Core.Deployment.Format;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Services;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Models.Sharing;

/// <summary>
/// Собирает варианты шаринга для сервиса: файл конфига, ссылку и QR-код.
/// </summary>
/// <remarks>
/// <para>
/// Для AmneziaWG вариантов столько, сколько клиентов: у каждого пира свой приватный ключ
/// и свой адрес, поэтому конфиг у каждого свой и один «общий» не имеет смысла. У сервисов
/// с одним подключением (Telegram WebProxy и подобные) вариант один.
/// </para>
/// <para>
/// Ссылки собираются по формату конкретного протокола. Для AmneziaWG универсальной ссылки
/// нет — клиенты Amnezia принимают файл конфигурации, поэтому у неё только файл и QR.
/// </para>
/// </remarks>
public static class ShareFactory
{
    /// <summary>Варианты шаринга для сервиса; пустой список — делиться нечем.</summary>
    /// <remarks>
    /// Какой именно набор собирать, знает реестр протоколов (<see cref="ServiceKinds"/>):
    /// здесь остаются только сами сборщики, без перечисления типов сервисов.
    /// </remarks>
    public static IReadOnlyList<IShare> For(AbstractServiceViewModels service)
    {
        ArgumentNullException.ThrowIfNull(service);

        return ServiceKinds.For(service).CreateShares(service);
    }

    /// <summary>AmneziaWG: по паре «файл + QR» на каждого клиента.</summary>
    internal static IReadOnlyList<IShare> ForAwg(AmneziaAwgServiceViewModels service)
    {
        var shares = new List<IShare>();
        var endpoint = EndpointOf(service);

        foreach (var peer in service.Peers)
        {
            var config = BuildClientConfig(service, peer, endpoint);

            if (config.Length == 0)
                continue;

            // Имя клиента попадает в заголовок и в имя файла: у человека несколько устройств,
            // и «awg1.conf» без пометки было бы не отличить одно от другого.
            var name = string.IsNullOrWhiteSpace(peer.Title) ? peer.Address : peer.Title.Trim();
            var file = $"doublehop-{Slug(service.AmneziaConfig.Interface)}-{Slug(name)}.conf";

            shares.Add(new ConfigShare(Localizer.F("Share.Config.Amnezia", ("name", name)), config, file));
            shares.Add(new QrCodeShare($"QR Amnezia: {name}", config));
        }

        return shares;
    }

    /// <summary>Telegram WebProxy: ссылка <c>tg://webproxy</c> и её QR.</summary>
    /// <remarks>
    /// В ссылке стоит домен, а не адрес: клиент идёт на домен, который указывает на узел A,
    /// а сертификат под него берёт Caddy в контейнере на узле B. Ссылку собирает модель
    /// (<see cref="TgWebProxyServiceViewModels.PublicLink"/>) — из домена и секрета, поэтому
    /// делиться можно и до первого развёртывания.
    /// </remarks>
    internal static IReadOnlyList<IShare> ForTelegramProxy(TgWebProxyServiceViewModels service)
    {
        var link = service.PublicLink;

        if (string.IsNullOrWhiteSpace(link))
            return [];

        return
        [
            new LinkShare(Localizer.T("Share.Link.Telegram"), link),
            new QrCodeShare(Localizer.T("Share.Qr.Telegram"), link),
        ];
    }

    /// <summary>Сервис с готовой ссылкой для клиента: сама ссылка и её QR.</summary>
    /// <remarks>
    /// Так делятся MTProto, SOCKS5 и VLESS: у них ссылка — единственное, что нужно клиенту,
    /// а собирает её модель из адреса узла A, порта и секрета (логина, ключей).
    /// </remarks>
    internal static IReadOnlyList<IShare> ForLink(string title, string link) =>
        string.IsNullOrWhiteSpace(link)
            ? []
            : [new LinkShare(title, link), new QrCodeShare($"QR: {title}", link)];

    /// <summary>Клиентский конфиг AmneziaWG: приватный ключ пира и сервер как единственный пир.</summary>
    /// <remarks>
    /// <para>
    /// Набор строк повторяет шаблон оригинального <c>awg/template.conf</c>: без
    /// <c>PersistentKeepalive</c> клиент за NAT теряет входящие пакеты после простоя (сервер
    /// в своём <c>[Peer]</c> не имеет <c>Endpoint</c> и первым писать не может), а без
    /// <c>PresharedKey</c> теряется постквантовая добавка, которую оригинал даёт по умолчанию.
    /// </para>
    /// <para>
    /// PSK пишется только когда он задан в модели: у уже развёрнутых сервисов его нет,
    /// и выдумывать ключ в конфиге клиента нельзя — сервер о нём не знает.
    /// </para>
    /// </remarks>
    private static string BuildClientConfig(
        AmneziaAwgServiceViewModels service,
        PeerViewModels peer,
        (string Address, ushort Port)? endpoint)
    {
        if (endpoint is not { } server)
            return "";

        if (string.IsNullOrWhiteSpace(peer.PrivateKey) || string.IsNullOrWhiteSpace(peer.Address))
            return "";

        var config = service.AmneziaConfig;
        var builder = new StringBuilder();

        builder.AppendLine("[Interface]");
        builder.AppendLine($"PrivateKey = {peer.PrivateKey.Trim()}");
        builder.AppendLine($"Address = {peer.Address.Trim()}");

        if (!string.IsNullOrWhiteSpace(service.Dns))
            builder.AppendLine($"DNS = {service.Dns.Trim()}");

        AwgConfigWriter.AppendMtu(builder, config);
        AwgConfigWriter.AppendObfuscation(builder, config);

        builder.AppendLine();
        builder.AppendLine("[Peer]");
        builder.AppendLine($"PublicKey = {service.Peer.PublicKey.Trim()}");

        if (AwgServiceConfigBuilder.PresharedKey(service) is { } presharedKey)
            builder.AppendLine($"PresharedKey = {presharedKey}");

        builder.AppendLine($"Endpoint = {server.Address}:{server.Port.ToString(CultureInfo.InvariantCulture)}");

        // Клиенту нужен весь трафик через VPN, иначе туннель бессмысленен. Только IPv4:
        // forwarding, NAT и маршруты в пайпе настраиваются для IPv4, и адрес `::/0` здесь
        // отправлял бы IPv6-трафик туда, где его никто не выпустит — телефон молча ждёт
        // ответа на AAAA и «интернета нет», хотя ping по IPv4 идёт. Когда IPv6 появится
        // в пайпе целиком, эта строка вернётся вместе с NAT66.
        builder.AppendLine($"AllowedIPs = {Consts.Network.AllowedAllIpv4}");

        // Клиент держит NAT открытым сам: у него единственного есть Endpoint, а сервер
        // за туннелем входящих не инициирует. То же значение, что и у стороны A туннеля.
        builder.AppendLine($"PersistentKeepalive = {Consts.Network.PersistentKeepaliveSeconds}");

        return builder.ToString();
    }

    /// <summary>Куда клиентам подключаться: адрес входного узла A и порт сервиса.</summary>
    /// <remarks>
    /// Адрес берётся из модели (<see cref="AbstractServiceViewModels.EntryHost"/>): там уже
    /// учтено, что SSH-адрес узла переопределяет публичный. Своё правило здесь означало бы
    /// третью копию, которая однажды разойдётся с подключением.
    /// </remarks>
    private static (string Address, ushort Port)? EndpointOf(AmneziaAwgServiceViewModels service)
    {
        var address = service.EntryHost;

        return address.Length == 0 || service.PublicPort == 0
            ? null
            : (address, service.PublicPort);
    }

    /// <summary>Имя для файла: без пробелов и кириллицы, чтобы открывалось на телефоне.</summary>
    private static string Slug(string? text) =>
        Heplers.Slug.From(text) is { Length: > 0 } slug ? slug : "config";
}
