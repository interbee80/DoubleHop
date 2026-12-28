using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DoubleHop.Core.Deployment.Awg;
using DoubleHop.Core.Deployment.Mtproto;
using DoubleHop.Core.Deployment.Socks5;
using DoubleHop.Core.Deployment.Steps;
using DoubleHop.Core.Deployment.Tproxy;
using DoubleHop.Core.Deployment.Validation;
using DoubleHop.Core.Deployment.Vless;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Models.Sharing;
using DoubleHop.Core.Models;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Services;

/// <summary>
/// Реестр протоколов сервисов: единственное место, где протокол «регистрируется».
/// </summary>
/// <remarks>
/// <para>
/// Новый сервис — это одна строка здесь. Дальше его уже видят меню «Добавить» (фабрика),
/// сериализация (тип модели), проверка конфигурации (валидатор), сборщик пайпа (шаг),
/// шаринг (ссылки и QR) и имена контейнеров (ключ). Раньше каждое из этих мест знало
/// свой список протоколов, и добавление VLESS показало, чем это кончается.
/// </para>
/// <para>
/// Порядок объявлений важен: элементы реестра создаются до <see cref="All"/>, иначе список
/// собрался бы из ещё не заполненных полей.
/// </para>
/// </remarks>
public static class ServiceKinds
{
    /// <summary>AmneziaWG: контейнер на узле A, клиенты подключаются к нему напрямую.</summary>
    private static readonly ServiceKind AwgKind = new()
    {
        Protocol = ProtocolType.AmneziaWg,
        Title = "AmneziaWG",
        ContainerKey = "awg",
        ModelType = typeof(AmneziaAwgServiceViewModels),
        Create = () => new AmneziaAwgServiceViewModels(),
        Location = ServiceLocation.Entry,
        ForwardsPorts = false,
        Transport = NetProtocol.Udp,

        // Прямой режим поддержан, но одного флага мало: клиентскому трафику нужен выход в
        // интернет через тот же узел, и его ставит шаг прямой маршрутизации (NAT + форвард),
        // который собирается фабрикой ниже.
        Validate = service => AwgServiceConfigBuilder.Validate((AmneziaAwgServiceViewModels)service),
        StepType = typeof(AwgServiceStep),
        CreateStep = context => new AwgServiceStep(
            (AmneziaAwgServiceViewModels)context.Service,
            context.Host,
            context.Sessions,
            context.Options.AwgService)
        {
            DependsOn = context.Dependencies.ToArray(),
        },
        CreateDirectRoutingStep = (context, serviceStep) =>
        {
            var awg = (AmneziaAwgServiceViewModels)context.Service;

            // Подсеть — адрес стороны сервиса. Некорректный адрес ловит проверка конфигурации,
            // а шаг в таком случае просто не строим: правила не к чему привязать.
            if (Network.CidrOf(awg.Peer.Address) is not { } subnet)
                return null;

            return new DirectRoutingStep(
                context.Host,
                awg.AmneziaConfig.Interface,
                [subnet],
                context.Sessions,
                context.Options.DirectRouting)
            {
                DependsOn = [serviceStep],
            };
        },
        ClientSubnetText = AwgSubnetText,
        ClientSubnet = AwgSubnet,
        CreateShares = service => ShareFactory.ForAwg((AmneziaAwgServiceViewModels)service),
        Describe = service =>
        {
            var awg = (AmneziaAwgServiceViewModels)service;

            return
            [
                Detail("Model.Amnezia.Interface.Title", awg.AmneziaConfig.Interface),
                Detail("Model.Peer.Address.Title", awg.Peer.Address),
                Detail("Model.Service.ClientSubnet.Title", AwgSubnetText(awg) ?? ""),
                Detail("Model.Service.PeersCount.Title", awg.Peers.Count.ToString(CultureInfo.CurrentCulture)),
            ];
        },
    };

    /// <summary>Telegram WebProxy: tproxy с доменом и сертификатом, оба файла ключей нужны.</summary>
    private static readonly ServiceKind TproxyKind = new()
    {
        Protocol = ProtocolType.WebProxy,
        Title = "Telegram WebProxy",
        ContainerKey = "tgwebproxy",
        ModelType = typeof(TgWebProxyServiceViewModels),
        Create = () => new TgWebProxyServiceViewModels(),
        NeedsTelegramKeys = true,
        Validate = service => TproxyConfigBuilder.Validate((TgWebProxyServiceViewModels)service),
        StepType = typeof(TproxyServiceStep),
        CreateStep = context => new TproxyServiceStep(
            (TgWebProxyServiceViewModels)context.Service,
            context.Host,
            KeysOf(context),
            context.Sessions,
            context.Options.Tproxy,
            context.StatsPort)
        {
            DependsOn = context.Dependencies.ToArray(),
        },
        CreateShares = service => ShareFactory.ForTelegramProxy((TgWebProxyServiceViewModels)service),
        Describe = service => [Detail("Model.WebProxy.Hostname.Title", ((TgWebProxyServiceViewModels)service).Hostname)],
    };

    /// <summary>MTProto: тот же mtproto-proxy без домена и Caddy, ключи Telegram тоже нужны.</summary>
    private static readonly ServiceKind MtprotoKind = new()
    {
        Protocol = ProtocolType.MtProto,
        Title = "MTProto",
        ContainerKey = "mtproto",
        ModelType = typeof(MtProtoServiceViewModels),
        Create = () => new MtProtoServiceViewModels(),
        NeedsTelegramKeys = true,
        Validate = service => MtprotoConfigBuilder.Validate((MtProtoServiceViewModels)service),
        StepType = typeof(MtProtoServiceStep),
        CreateStep = context => new MtProtoServiceStep(
            (MtProtoServiceViewModels)context.Service,
            context.Host,
            KeysOf(context),
            context.Sessions,
            context.Options.Mtproto,
            context.StatsPort)
        {
            DependsOn = context.Dependencies.ToArray(),
        },
        CreateShares = service => ShareFactory.ForLink(
            Localizer.T("Share.Link.Telegram"), ((MtProtoServiceViewModels)service).PublicLink),
        Describe = service =>
        {
            var mtproto = (MtProtoServiceViewModels)service;

            return
            [
                Detail("Model.MtProto.FakeTls.Title", Localizer.T(mtproto.FakeTls ? "Common.Yes" : "Common.No")),
                Detail("Model.MtProto.FakeTlsDomain.Title", mtproto.FakeTlsDomain),
            ];
        },
    };

    /// <summary>SOCKS5: 3proxy с логином и паролем, ключи не нужны.</summary>
    private static readonly ServiceKind Socks5Kind = new()
    {
        Protocol = ProtocolType.Sock5,
        Title = "Socks5",
        ContainerKey = "socks5",
        ModelType = typeof(Sock5ServiceViewModels),
        Create = () => new Sock5ServiceViewModels(),
        Validate = service => Socks5ConfigBuilder.Validate((Sock5ServiceViewModels)service),
        StepType = typeof(Socks5ServiceStep),
        CreateStep = context => new Socks5ServiceStep(
            (Sock5ServiceViewModels)context.Service,
            context.Host,
            context.Sessions,
            context.Options.Socks5)
        {
            DependsOn = context.Dependencies.ToArray(),
        },
        CreateShares = service => ShareFactory.ForLink(
            Localizer.T("Share.Link.Socks5"), ((Sock5ServiceViewModels)service).PublicLink),
    };

    /// <summary>VLESS + Reality: Xray без домена и сертификата, ключи не нужны.</summary>
    private static readonly ServiceKind VlessKind = new()
    {
        Protocol = ProtocolType.VLess,
        Title = "VLESS",
        ContainerKey = "vless",
        ModelType = typeof(VlessProxyServiceViewModels),
        Create = () => new VlessProxyServiceViewModels(),
        Validate = service => VlessConfigBuilder.Validate((VlessProxyServiceViewModels)service),
        StepType = typeof(VlessServiceStep),
        CreateStep = context => new VlessServiceStep(
            (VlessProxyServiceViewModels)context.Service,
            context.Host,
            context.Sessions,
            context.Options.Vless)
        {
            DependsOn = context.Dependencies.ToArray(),
        },
        CreateShares = service => ShareFactory.ForLink(
            Localizer.T("Share.Link.Vless"), ((VlessProxyServiceViewModels)service).PublicLink),
        Describe = service =>
        {
            var vless = (VlessProxyServiceViewModels)service;

            return
            [
                Detail("Model.Vless.Dest.Title", vless.Dest),
                Detail("Model.Vless.ServerNames.Title", vless.ServerNames),
                Detail("Model.Vless.Fingerprint.Title", vless.Fingerprint),
            ];
        },
    };

    /// <summary>Строка карточки сервиса: подпись переводится, значение подрезается.</summary>
    private static Models.ServiceDetail Detail(string labelKey, string? value) =>
        new(Localizer.T(labelKey), value?.Trim() ?? "");

    /// <summary>Адрес клиентской подсети AWG-сервиса так, как он записан в модели.</summary>
    private static string? AwgSubnetText(AbstractServiceViewModels service) =>
        ((AmneziaAwgServiceViewModels)service).Peer.Address;

    /// <summary>Та же подсеть в нормальном виде; null — адрес некорректен.</summary>
    private static string? AwgSubnet(AbstractServiceViewModels service) => Network.CidrOf(AwgSubnetText(service) ?? "");
    /// <summary>Все протоколы сервисов, которые умеет разворачивать пайп.</summary>
    public static IReadOnlyList<ServiceKind> All { get; } =
        [AwgKind, TproxyKind, MtprotoKind, Socks5Kind, VlessKind];

    private static readonly Dictionary<ProtocolType, ServiceKind> ByProtocol =
        All.ToDictionary(kind => kind.Protocol);

    private static readonly Dictionary<Type, ServiceKind> ByType =
        All.ToDictionary(kind => kind.ModelType);

    /// <summary>Описание протокола; исключение — протокол не зарегистрирован.</summary>
    public static ServiceKind For(ProtocolType protocol) =>
        ByProtocol.TryGetValue(protocol, out var kind) ? kind : throw new ServiceKindMissingException(protocol);

    /// <summary>Описание протокола конкретного сервиса (поиск идёт и по базовым типам).</summary>
    public static ServiceKind For(AbstractServiceViewModels service) =>
        Find(service) ?? throw new ServiceKindMissingException(service.Protocol);

    /// <summary>
    /// Адрес клиентской подсети сервиса, как он записан в модели; null — у протокола её нет.
    /// </summary>
    public static string? ClientSubnetText(AbstractServiceViewModels service) =>
        Find(service)?.ClientSubnetText(service);

    /// <summary>Клиентская подсеть в нормальном виде; null — у протокола её нет или адрес некорректен.</summary>
    public static string? ClientSubnet(AbstractServiceViewModels service) =>
        Find(service)?.ClientSubnet(service);

    /// <summary>
    /// Транспорт порта протокола: UDP у тех, кто его слушает, у остальных TCP.
    /// </summary>
    /// <remarks>
    /// Спрашивается у реестра, чтобы правило брандмауэра и проверка занятости портов не
    /// перечисляли протоколы у себя: новый протокол с UDP не должен править два места.
    /// </remarks>
    public static NetProtocol Transport(ProtocolType protocol) =>
        ByProtocol.TryGetValue(protocol, out var kind) ? kind.Transport : NetProtocol.Tcp;

    private static ServiceKind? Find(AbstractServiceViewModels service)
    {
        ArgumentNullException.ThrowIfNull(service);

        for (var type = service.GetType(); type is not null; type = type.BaseType)
        {
            if (ByType.TryGetValue(type, out var kind))
                return kind;
        }

        return null;
    }

    /// <summary>Зарегистрирован ли протокол — без исключений.</summary>
    public static bool TryGet(ProtocolType protocol, out ServiceKind kind) =>
        ByProtocol.TryGetValue(protocol, out kind!);

    /// <summary>
    /// Можно ли поставить этот сервис напрямую на один VPS — без исключений.
    /// </summary>
    /// <remarks>
    /// Один вопрос для пайпа, валидатора и тестов: «протокол зарегистрирован и допускает
    /// прямой режим». Ветки по типам сервиса при этом не появляется — знать про протокол
    /// продолжает только реестр.
    /// </remarks>
    public static bool SupportsDirect(AbstractServiceViewModels service)
    {
        ArgumentNullException.ThrowIfNull(service);

        // Ищем так же, как For(service): с проходом по базовым типам. Иначе для наследника
        // флаг мог бы отличаться от флага протокола — две идентификации одной сущности.
        return Find(service)?.SupportsDirect
               ?? (ByProtocol.TryGetValue(service.Protocol, out var byProtocol) && byProtocol.SupportsDirect);
    }

    /// <summary>
    /// Короткий ключ протокола для имени контейнера.
    /// </summary>
    /// <remarks>
    /// Для незарегистрированных значений (узел, туннель) возвращается имя перечисления
    /// в нижнем регистре: у них своё имя контейнера, и падать из-за этого незачем.
    /// </remarks>
    public static string ContainerKey(ProtocolType protocol) =>
        ByProtocol.TryGetValue(protocol, out var kind)
            ? kind.ContainerKey
            : protocol.ToString().ToLowerInvariant();

    /// <summary>Шаг ключей Telegram, который обязан прийти протоколу, требующему ключей.</summary>
    private static TelegramKeysStep KeysOf(ServiceStepContext context) =>
        context.Keys ?? throw new InvalidOperationException(
            Localizer.F("Error.Keys.StepMissing", ("protocol", context.Service.Protocol)));
}
