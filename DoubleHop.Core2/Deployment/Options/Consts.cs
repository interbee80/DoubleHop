using DoubleHop.Core2.Enums;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>
/// Все общие константы развёртывания: каталоги на узлах, адреса репозиториев, теги образов
/// и служебные маркеры.
/// </summary>
/// <remarks>
/// <para>
/// Здесь лежит то, что используется в нескольких местах или описывает сам процесс
/// разворачивания. Значение, которое нужно только одной модели (например дефолтное имя
/// образа конкретного сервиса из Docker Hub), остаётся в этой модели: дублировать его
/// в общем наборе смысла нет.
/// </para>
/// <para>
/// Правило простое: одна строка — одно место. Репозиторий, каталог или тег должен быть
/// определён здесь, а не повторяться в настройках шага, в модели и в командах.
/// </para>
/// <para>
/// Пути собираются из частей константной интерполяцией: полный путь объявляется как
/// <c>$"{Родитель}/{Имя}"</c>, а не переписывается целиком. Тогда смена <see cref="Paths.Root"/>
/// переносит за собой весь набор, и «/opt/doublehop» не встречается в файле трижды.
/// </para>
/// </remarks>
public static class Consts
{
    /// <summary>
    /// Абсолютные пути на узле: всё, что монтируется, пишется и читается на сервере.
    /// </summary>
    public static class Paths
    {
        /// <summary>Корень DoubleHop на узле: туда кладётся всё остальное.</summary>
        public const string Root = "/opt/doublehop";

        /// <summary>
        /// Корень каталогов интерфейсов AmneziaWG: конфиг интерфейса лежит в своём подкаталоге
        /// (<c>awg/awg0/awg0.conf</c>), поэтому туннель и сервисы на AmneziaWG не делят один каталог.
        /// </summary>
        public const string Awg = $"{Root}/awg";

        /// <summary>
        /// Корень каталогов сервисов веб-прокси: у каждого сервиса свой подкаталог
        /// с данными контейнера (конфиги, секрет, сертификаты, сайт-прикрытие).
        /// </summary>
        public const string WebProxy = $"{Root}/tgwebproxy";

        /// <summary>
        /// Каталог внешних ключей Telegram на узле: сюда шаг ключей скачивает файлы,
        /// которые затем уходят в пайп и в каталоги сервисов.
        /// </summary>
        /// <remarks>
        /// Ключи лежат отдельно от сервисов: их получает один шаг на узел, а используют
        /// все сервисы, которым нужен mtproto-proxy (веб-прокси и MTProto).
        /// </remarks>
        public const string TelegramKeys = $"{Root}/telegram";

        /// <summary>
        /// Корень каталогов MTProto-прокси: у каждого сервиса свой подкаталог с данными
        /// контейнера (секрет, параметры запуска).
        /// </summary>
        public const string MtProto = $"{Root}/mtproxy";

        /// <summary>Корень каталогов SOCKS5-прокси: у каждого сервиса свой конфиг и скрипт.</summary>
        public const string Socks5 = $"{Root}/socks5";

        /// <summary>Корень каталогов VLESS (Xray): у каждого сервиса свой конфиг и скрипт.</summary>
        public const string Vless = $"{Root}/vless";
    }

    /// <summary>Имена файлов, которые встречаются в нескольких местах.</summary>
    public static class Files
    {
        /// <summary>
        /// Ключ Telegram: двоичный файл для <c>--aes-pwd</c> у mtproto-proxy (у Telegram сейчас
        /// 128 байт). Качает шаг внешних ключей (<see cref="Steps.TelegramKeysStep"/>).
        /// </summary>
        public const string ProxySecret = "proxy-secret";

        /// <summary>Список дата-центров Telegram: последний аргумент mtproto-proxy.</summary>
        public const string ProxyConfig = "proxy-multi.conf";

        /// <summary>
        /// Имя файла compose в каталоге сервиса или интерфейса. Каталог — и есть проект
        /// compose, поэтому имя одно на все контейнеры: туннель, AWG-сервис, tproxy,
        /// MTProto, SOCKS5 и VLESS.
        /// </summary>
        public const string ComposeFileName = "compose.yaml";
    }

    /// <summary>Пути внутри контейнера: к ним монтируются каталоги с узла.</summary>
    public static class Containers
    {
        /// <summary>
        /// Родной каталог конфигов amneziawg-go: сюда монтируется каталог интерфейса с узла,
        /// и демон находит <c>&lt;iface&gt;.conf</c> сам, без флагов.
        /// </summary>
        public const string AwgConfig = "/etc/amnezia/amneziawg";

        /// <summary>
        /// Каталог данных сервиса внутри контейнера: конфиги, секрет, сертификаты Caddy
        /// и сайт-прикрытие. Каталог сервиса с узла монтируется сюда.
        /// </summary>
        public const string ServiceData = "/data";

        /// <summary>
        /// Скрипт запуска из образа: его заменяем своим примонтированным файлом,
        /// поэтому сборка образа не нужна.
        /// </summary>
        public const string ServiceStartScript = "/opt/amnezia/start.sh";

        /// <summary>
        /// Команда контейнера AWG: поднять интерфейс по конфигу и остаться в foreground.
        /// </summary>
        /// <remarks>
        /// <c>awg-quick</c> читает <c>.conf</c> и применяет ключи, пиры и адреса; демон,
        /// запущенный напрямую, конфиг не читает и сокет поднимает так, что <c>awg show</c>
        /// его потом не находит. <c>tail</c> держит контейнер: <c>awg-quick up</c> завершается
        /// сразу после настройки, а вместе с контейнером ушёл бы интерфейс.
        /// </remarks>
        public const string AwgUpCommand = "awg-quick up {config} && exec tail -f /dev/null";

        /// <summary>
        /// Команда контейнера входной стороны туннеля (A): поднять интерфейс, расширить
        /// <c>AllowedIPs</c> пира B и остаться в foreground.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Расширение нужно потому, что WireGuard выбирает пира по адресу назначения пакета:
        /// с <c>AllowedIPs = 10.10.10.2/32</c> (адрес B внутри туннеля) пакеты клиентов,
        /// адресованные в интернет, не находят пира и выбрасываются — при этом маршрут их
        /// уже отправил в интерфейс, и снаружи это выглядит как «подключился, а сети нет».
        /// </para>
        /// <para>
        /// Делается именно <c>awg set</c>, а не строка <c>AllowedIPs = 0.0.0.0/0</c> в файле:
        /// <c>awg-quick</c> из <c>AllowedIPs</c> ставит маршруты в таблицу <c>main</c>, и узел A
        /// потерял бы собственный интернет и SSH-доступ. <c>awg set</c> меняет только
        /// криптоключевую маршрутизацию и маршрутов не трогает, а куда девать клиентский
        /// трафик, решает <c>TunnelRoutingStep</c> (таблица 100 и policy-rule).
        /// </para>
        /// <para>
        /// Неудача расширения не роняет контейнер: туннель с хендшейком нужен и для проброса
        /// портов, а причина остаётся в журнале контейнера.
        /// </para>
        /// </remarks>
        public const string AwgClientUpCommand =
            "if awg-quick up {config}; then " +
            "awg set {interface} peer '{peer}' allowed-ips '{allowed}' " +
            "|| echo '[!] не удалось расширить AllowedIPs пира: клиентский трафик в интернет не пойдёт'; " +
            "else exit 1; fi; exec tail -f /dev/null";
    }

    /// <summary>Образы: готовые из реестра и те, что пайп собирает на узле.</summary>
    public static class Images
    {
        /// <summary>
        /// Образ amneziawg-go: в нём и демон, и утилиты <c>awg</c>/<c>awg-quick</c>.
        /// Публикуется в Docker Hub, поэтому пайп его скачивает (<see cref="PullImageStepOptions"/>),
        /// а не собирает на узле.
        /// </summary>
        public const string AmneziaAwgGo = "amneziavpn/amneziawg-go:latest";

        /// <summary>
        /// Telegram WebProxy (tproxy): mtproto-proxy, tproxy-server и Caddy в одном образе.
        /// </summary>
        /// <remarks>
        /// Образ публикуется Amnezia, поэтому пайп его только скачивает. Свой
        /// <c>start.sh</c> монтируется поверх того, что лежит в образе: сборка не нужна,
        /// а версия образа видна в одном месте.
        /// </remarks>
        public const string Tproxy = "amneziavpn/tproxy:latest";

        /// <summary>
        /// Telegram MTProto Proxy: образ Amnezia с официальным <c>mtproto-proxy</c>.
        /// </summary>
        /// <remarks>
        /// Свой <c>start.sh</c>, как и у tproxy, монтируется поверх файла из образа —
        /// сборка не нужна, а версия образа видна в одном месте.
        /// </remarks>
        public const string MtProxy = "amneziavpn/mtproxy:latest";

        /// <summary>
        /// SOCKS5: официальный образ 3proxy с бинарём, конфиг и скрипт запуска наши.
        /// </summary>
        /// <remarks>
        /// Версия зафиксирована: 3proxy меняет формат конфига между мажорными версиями,
        /// а «latest» однажды принёс бы другой синтаксис без предупреждения.
        /// </remarks>
        public const string Socks5 = "3proxy/3proxy:0.9.5";

        /// <summary>
        /// VLESS + Reality на Xray-core. Reality не требует домена и сертификата: сервер
        /// притворяется настоящим сайтом, а ключи выдаются заранее.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Образ сторонний, но с бинарём Xray внутри; наш конфиг и скрипт запуска
        /// монтируются поверх, поэтому от версии образа зависит только бинарь.
        /// </para>
        /// <para>
        /// Версия здесь не закреплена: оригинальный <c>xray/Dockerfile</c> собирает Xray
        /// из <c>XRAY_RELEASE</c> сам, а у нас готовый образ, и зафиксировать тег можно
        /// только зная, какие теги сейчас есть в реестре. Тег задаётся настройкой шага
        /// (<c>VlessStepOptions.Image</c>): для воспроизводимого развёртывания его и нужно
        /// закрепить. Что версия не «поехала», видно по журналу контейнера — скрипт запуска
        /// печатает <c>xray version</c>.
        /// </para>
        /// </remarks>
        public const string Vless = "teddysun/xray:latest";
    }

    /// <summary>Служебные маркеры: имена тегов, меток и контейнеров.</summary>
    public static class Markers
    {
        /// <summary>Тег-флаг «последний релиз»: его приоритет выше дат.</summary>
        public const string LatestTag = "latest";

        /// <summary>Метка образа с коммитом: по ней видно, из чего образ собран.</summary>
        public const string CommitLabel = "doublehop.commit";


        /// <summary>
        /// Общий префикс всех наших контейнеров на узле: по нему шаг сброса находит и убирает
        /// контейнеры от прошлых прогонов, не трогая чужие.
        /// </summary>
        /// <remarks>
        /// Контейнеры переименовываются вместе с интерфейсами и названиями сервисов, а старые
        /// при этом остаются жить и мешают новым: userspace-демон занимает TUN и сокет
        /// <c>/var/run/amneziawg/&lt;iface&gt;.sock</c>. Поэтому принадлежность к нам определяется
        /// по общему префиксу, а не по конкретному имени.
        /// </remarks>
        public const string ContainerPrefix = "doublehop-";

        /// <summary>Префикс имени контейнера туннеля; далее идёт имя интерфейса.</summary>
        public const string AwgContainerPrefix = $"{ContainerPrefix}awg-";

        /// <summary>
        /// Пометка правила ufw для туннеля: по ней шаг находит свои правила и снимает старые,
        /// не трогая чужие.
        /// </summary>
        public const string FirewallTunnelComment = "doublehop tunnel";

        /// <summary>
        /// Пометка правил ufw для сервисов, развёрнутых напрямую.
        /// </summary>
        /// <remarks>
        /// Отдельная от туннельной намеренно: шаги брандмауэра снимают свои прежние правила по
        /// комментарию, и с общим комментарием прогон одного шага снёс бы правила другого на
        /// том же узле — там, где работают и туннель, и прямой сервис.
        /// </remarks>
        public const string FirewallDirectComment = "doublehop direct";

        /// <summary>
        /// Имя контейнера туннеля для интерфейса: одно и то же на обеих сторонах,
        /// потому что интерфейс у туннеля один.
        /// </summary>
        /// <remarks>
        /// Считается в одном месте: шаг туннеля создаёт контейнер по этому имени,
        /// а проверка конфигурации ищет по нему совпадения на узле.
        /// </remarks>
        public static string TunnelContainer(string? @interface) => AwgContainerPrefix + @interface?.Trim();

        /// <summary>Префикс имени контейнера сервиса: дальше идёт тип и название.</summary>
        public const string ServiceContainerPrefix = ContainerPrefix;

        /// <summary>
        /// Имя контейнера сервиса: «doublehop-&lt;тип&gt;-&lt;название&gt;».
        /// </summary>
        /// <remarks>
        /// Название берётся из модели: у AmneziaWG это имя интерфейса, у остальных сервисов —
        /// заголовок. Оно приводится к тому виду, который принимает docker (кириллица
        /// транслитерируется). Никаких счётчиков и GUID: имя должно читаться и быть
        /// предсказуемым, а совпадения ловит проверка конфигурации.
        /// </remarks>
        public static string ServiceContainer(ProtocolType protocol, string? name)
        {
            var type = ServiceType(protocol);
            var slug = Heplers.Slug.From(name);

            return slug.Length == 0
                ? $"{ServiceContainerPrefix}{type}"
                : $"{ServiceContainerPrefix}{type}-{slug}";
        }

        /// <summary>Короткий тип сервиса для имени контейнера.</summary>
        /// <remarks>
        /// Ключи протоколов живут в реестре (<see cref="Services.ServiceKinds"/>): там же, где
        /// остальные знания о протоколе. Здесь только вход для тех, кому нужен ключ.
        /// </remarks>
        public static string ServiceType(ProtocolType protocol) => Services.ServiceKinds.ContainerKey(protocol);
    }

    /// <summary>Внешние адреса, которые нужны шагам.</summary>
    public static class Endpoints
    {
        /// <summary>Официальный скрипт установки Docker.</summary>
        public const string DockerInstallScript = "https://get.docker.com";

        /// <summary>
        /// Ключ Telegram для mtproto-proxy. Качает шаг внешних ключей
        /// (<see cref="Steps.TelegramKeysStep"/>) — на том узле, где живёт прокси.
        /// </summary>
        public const string TelegramProxySecret = "https://core.telegram.org/getProxySecret";

        /// <summary>Список дата-центров Telegram для mtproto-proxy.</summary>
        public const string TelegramProxyConfig = "https://core.telegram.org/getProxyConfig";
    }

    /// <summary>Сетевые значения по умолчанию.</summary>
    public static class Network
    {
        /// <summary>Порт SSH на узлах.</summary>
        public const ushort SshPort = 22;

        /// <summary>UDP-порт туннеля по умолчанию (слушает сторона B).</summary>
        public const ushort TunnelPort = 8443;

        /// <summary>
        /// «Весь IPv4» в криптоключевой маршрутизации: столько разрешается пиру B на входной
        /// стороне туннеля, чтобы клиентский трафик мог уйти в туннель.
        /// </summary>
        /// <remarks>
        /// IPv6 здесь нет намеренно: forwarding и NAT в пайпе настраиваются только для IPv4,
        /// и разрешать <c>::/0</c> значило бы отправлять трафик туда, где его никто не выпустит.
        /// </remarks>
        public const string AllowedAllIpv4 = "0.0.0.0/0";

        /// <summary>
        /// Порт HTTPS внутри контейнера tproxy: его слушает Caddy из образа, и он же —
        /// порт сервиса в прямом режиме.
        /// </summary>
        /// <remarks>
        /// В прямом режиме порт не настраивается: на 443 приходит клиент (в ссылке
        /// <c>tg://webproxy</c> порта нет вовсе), а на 80 — проверка домена Let's Encrypt.
        /// Любое другое значение означало бы «сертификат не выпустится, клиент не дозвонится».
        /// </remarks>
        public const ushort WebProxyHttpsPort = 443;

        /// <summary>Порт HTTP внутри контейнера tproxy: только проверка домена при выдаче сертификата.</summary>
        public const ushort WebProxyHttpPort = 80;

        /// <summary>
        /// С какого порта раздаются порты статистики mtproto-proxy (<c>-p</c>) на узле.
        /// </summary>
        /// <remarks>
        /// Порт статистики слушается в сети узла, поэтому у двух прокси Telegram на одном
        /// узле он должен быть разным: второй <c>mtproto-proxy</c> иначе не займёт порт.
        /// Оригинальные скрипты разводят его вручную (mtproxy — 2398, tproxy — 8888);
        /// у нас порты раздаёт сборщик пайпа по узлу, начиная с этого значения.
        /// </remarks>
        public const ushort TelegramStatsPortBase = 2398;

        /// <summary>
        /// Как часто клиент подтверждает свой адрес в NAT сервера: <c>PersistentKeepalive</c>.
        /// </summary>
        /// <remarks>
        /// 25 секунд — значение по умолчанию у WireGuard и в шаблоне Amnezia. Клиенту оно
        /// нужно всегда: сервер входящих не инициирует, и без keepalive соединение за NAT
        /// «умирает» через несколько минут простоя.
        /// </remarks>
        public const ushort PersistentKeepaliveSeconds = 25;
    }

    /// <summary>Пороги, ниже которых разворачивание всё равно не пройдёт.</summary>
    public static class Limits
    {
        /// <summary>Сколько мегабайт должно быть свободно на узле перед разворачиванием.</summary>
        /// <remarks>
        /// Образы, установка docker и apt-кеши вместе занимают сотни мегабайт, а на маленьком
        /// диске шаги падают на середине записи («No space left on device»). Порог с запасом;
        /// настраивается в <see cref="DiskCheckStepOptions"/>.
        /// </remarks>
        public const int MinFreeSpaceMegabytes = 2048;
    }
}
