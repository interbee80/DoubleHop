namespace DoubleHop.Core2.Models;

/// <summary>
/// Тексты подсказок к полям моделей: то, что видно в форме под каждым полем.
/// </summary>
/// <remarks>
/// <para>
/// Формулировки собраны в одном месте, потому что одно и то же поле встречается в нескольких
/// моделях (адрес пира — у туннеля и у сервиса, секрет — у двух прокси), и расхождение
/// в объяснениях путает сильнее, чем отсутствие подсказки.
/// </para>
/// <para>
/// Часть терминов взята из русской локали клиента Amnezia: там те же поля называются так же,
/// и человеку, который уже настраивал Amnezia, наши подсказки должны читаться знакомо.
/// </para>
/// <para>
/// Строки — константы: <see cref="System.ComponentModel.DescriptionAttribute"/> требует
/// константу на этапе компиляции, а так текст можно переиспользовать и в других местах.
/// </para>
/// </remarks>
public static class Descriptions
{
    /// <summary>Поля SSH-доступа к узлу.</summary>
    public static class Ssh
    {
        public const string Host = "Пусто — используется публичный адрес узла";

        public const string Port = "Порт SSH, по умолчанию 22. Можно указать и в адресе: host:2222";

        public const string User = "Под кем заходим на узел. root — шаги идут напрямую, иначе нужен sudo";

        public const string AuthMethod =
            "Пароль или приватный ключ. Узлы с запретом входа по паролю пускают только по ключу";

        public const string PrivateKeyPath = "Приватный ключ OpenSSH (id_rsa, id_ed25519) или PuTTY (.ppk)";

        public const string Password = "Пароль SSH-пользователя или парольная фраза приватного ключа";

        public const string RootPassword =
            "Нужен только там, где sudo спрашивает пароль root. Пусто — берётся пароль SSH-пользователя";

        public const string HostKeyFingerprint =
            "SHA256:... полученный при первом подключении: следующее подключение проверит сервер по нему";

        public const string AllowUnknownHostKey =
            "Отключает проверку ключа сервера. Только для лабораторных стендов";

        public const string UserHint = "По умолчанию root: все шаги разворачивания требуют прав администратора";
    }

    /// <summary>Поля узла VPS.</summary>
    public static class Vps
    {
        public const string PublicAddress =
            "IP или DDNS: на него смотрят клиенты (A) или промежуточный узел (B)";

        public const string ClientAddress =
            "SSH-адрес, если он задан, иначе публичный. По нему же идут ссылки для клиентов";
    }

    /// <summary>Поля стороны туннеля (пира).</summary>
    public static class Peer
    {
        public const string Address =
            "Внутренний адрес устройства в сети туннеля, например 10.66.66.2/24. Стороны должны быть в одной подсети";

        public const string PrivateKey = "Генерируется или задаётся в формате Base64";

        public const string PublicKey = "Публичный ключ вычисляется из приватного автоматически";
    }

    /// <summary>Поля туннеля.</summary>
    public static class Tunnel
    {
        public const string ListenPort =
            "UDP-порт, который слушает сторона B. Клиент A ходит на него по публичному адресу узла B";

        public const string Peers = "Две стороны туннеля: A — вход, B — выход в интернет";

        public const string VpsA = "Узел, на который подключаются клиенты";

        public const string VpsB = "Узел, через который трафик выходит в интернет";
    }

    /// <summary>Поля протокола AmneziaWG: обфускация и параметры интерфейса.</summary>
    public static class Amnezia
    {
        public const string Interface =
            "Имя VPN-интерфейса. У каждого сервиса своё: awg0 — туннель, awg1, awg2 — сервисы";

        public const string Mtu = "Размер пакета в туннеле. 0 — не задавать и оставить выбор awg-quick";

        public const string Jc = "Jc — количество мусорных пакетов перед началом соединения";

        public const string Jmin = "Jmin — минимальный размер мусорного пакета, байт";

        public const string Jmax = "Jmax — максимальный размер мусорного пакета, байт";

        public const string S1 = "S1 — сколько мусора добавить в пакет инициализации, байт";

        public const string S2 = "S2 — сколько мусора добавить в пакет ответа, байт";

        public const string S3 = "S3 — сколько мусора добавить в ответ cookie, байт";

        public const string S4 = "S4 — сколько мусора добавить в транспортный пакет, байт";

        public const string H1 = "H1 — магический заголовок пакета инициализации";

        public const string H2 = "H2 — магический заголовок пакета ответа";

        public const string H3 = "H3 — магический заголовок пакета underload";

        public const string H4 = "H4 — магический заголовок транспортного пакета";

        /// <summary>Правило, которое проверяет пайп и о котором стоит помнить руками.</summary>
        public const string MagicUnique = "Значения H1–H4 должны быть уникальными";

        /// <summary>Второе правило размеров: иначе пакеты различимы по длине.</summary>
        public const string JunkSizes =
            "S1 + 148 не должно равняться S2 + 92 + S3 + 64 + S4 + 32: иначе пакеты различимы по размеру";
    }

    /// <summary>Поля, общие для всех сервисов.</summary>
    public static class Service
    {
        public const string Tunnel = "Туннель, через который сервис доступен снаружи";

        public const string ServiceRoute =
            "Куда ставится сервис: туннель (клиент приходит на узел A) или один VPS напрямую. Перетащите карточку туннеля или узла";

        public const string PublicPort = "Порт на входном узле A: его видят клиенты";

        public const string TargetPort = "Порт, который слушает контейнер сервиса на узле B";

        public const string ContainerName = "Выводится из названия сервиса: вручную менять не нужно";

        public const string EntryHost =
            "Адрес входного узла A для клиентских ссылок: SSH-адрес узла, если задан, иначе публичный";

        public const string EntryPort =
            "Порт, на который подключается клиент: в туннеле — публичный порт A, напрямую — порт контейнера";
    }

    /// <summary>Поля Telegram WebProxy (tproxy).</summary>
    public static class WebProxy
    {
        public const string Secret = "32 hex-символа. Входит в ссылку tg://webproxy и в профиль tproxy";

        public const string Hostname =
            "DNS-имя строчными буквами, A-запись которого указывает на узел A. Не ставьте перед ним CDN";

        public const string CarrierMode = "carrier_mode в профиле tproxy: https, tls или random";

        public const string Workers = "Рабочие процессы MTProxy: -M у mtproto-proxy, по умолчанию 1";

        public const string HttpsPort =
            "Порт HTTPS на входном узле A: на него подключаются клиенты. Нужен только в туннеле";

        public const string HttpPort =
            "Порт HTTP на входном узле A. Нужен Caddy для проверки домена при выдаче сертификата. Только в туннеле";

        public const string HttpsTargetPort =
            "Порт на узле B, который пробрасывается в контейнер. Caddy внутри слушает 443, снаружи его видит только A. " +
            "В прямом режиме не используется: контейнер слушает 443 сам";

        public const string HttpTargetPort =
            "Порт на узле B для проверки домена. 0 — не пробрасывать: сертификат возьмётся только через TLS-ALPN на 443. " +
            "В прямом режиме не используется: контейнер слушает 80 сам";

        public const string AcmeEmail = "Используется Caddy для выпуска сертификата Let's Encrypt";

        public const string PublicLink = "Собирается из домена и секрета; заполняется при развёртывании";

        public const string LinkHint = "Классические ссылки MTProxy не подойдут: нужен клиент с поддержкой WEB";
    }

    /// <summary>Поля сервиса AmneziaWG для устройств.</summary>
    public static class AwgService
    {
        public const string Peer = "Сторона сервиса: адрес в клиентской подсети и ключи сервера";

        public const string AmneziaConfig = "Обфускация и MTU: клиент обязан совпасть с сервером";

        public const string Dns = "DNS, который получит устройство через этот сервис";

        public const string Peers = "Устройства: у каждого свой ключ и адрес в подсети сервиса";

        public const string PresharedKey =
            "Общий ключ пира (PresharedKey): 32 байта в base64. Необязателен, но без него конфиг отличается от шаблона Amnezia";
    }

    /// <summary>Поля MTProto-прокси.</summary>
    public static class MtProto
    {
        public const string Workers = "Рабочие процессы MTProxy. В режиме FakeTLS используются нулевые";

        public const string Tag = "Тег рекламируемого канала из @MTProxyBot: 32 hex-символа, необязательно";

        public const string FakeTls =
            "FakeTLS: маскировать прокси под TLS настоящего домена (секрет в ссылке с префиксом ee). " +
            "Работает надёжно только на порту 443 и требует домена";

        public const string FakeTlsDomain =
            "Домен маскировки для FakeTLS: уходит в ссылку hex-строкой и в аргумент --domain. " +
            "Требуется, только если включён FakeTLS";

        public const string AdditionalSecrets =
            "Дополнительные секреты через запятую: каждый становится ещё одним -S у mtproto-proxy. Необязательно";

        public const string Secret =
            "Секрет MTProxy: 32 hex-символа. В ссылку он идёт с префиксом ee (FakeTLS) или dd (обычный режим)";

        public const string Link =
            "Ссылка tg://proxy для клиента: собирается из адреса узла A, порта и секрета";
    }

    /// <summary>Поля SOCKS5-прокси.</summary>
    public static class Sock5
    {
        public const string User = "Логин для клиента прокси";

        public const string Password = "Пароль для клиента прокси";

        public const string MaxConnect = "Предел одновременных соединений одного пользователя";

        public const string Link =
            "Ссылка socks5:// для клиента: собирается из адреса узла A, порта, логина и пароля";
    }

    /// <summary>Поля VLESS + Reality (Xray).</summary>
    public static class Vless
    {
        public const string Uuid = "Идентификатор клиента: его проверяет Xray, он же стоит в ссылке";

        public const string Flow = "xtls-rprx-vision или пусто. Reality обычно работает с flow";

        public const string Dest = "Куда Xray ходит за настоящим TLS-ответом: домен:443, без https://";

        public const string ServerNames = "SNI через запятую: клиент должен использовать один из них";

        public const string ShortId = "8 hex-символов: пропускает клиента к Reality, может быть пустым";

        public const string Keys =
            "Пара X25519 в base64url: приватный ключ остаётся на сервере, публичный уходит в ссылку";

        public const string Fingerprint = "Отпечаток TLS в ссылке: chrome, firefox, safari, ios, android, edge, random";

        public const string Link =
            "Ссылка vless:// для клиента: адрес узла A, порт, UUID и ключи Reality";
    }

    /// <summary>Что за сущность: короткие описания для подсказки на карточке.</summary>
    /// <remarks>
    /// Это подсказки к типам, а не к полям: они отвечают на вопрос «что это вообще»,
    /// когда человек впервые видит карточку в схеме.
    /// </remarks>
    public static class Types
    {
        public const string Vps =
            "Сервер, на котором разворачиваются контейнеры. Их два: A принимает клиентов, B выходит в интернет";

        public const string Tunnel =
            "Двойной хоп: трафик входит на A и выходит в интернет на B. Между узлами — UDP-туннель AmneziaWG";

        public const string Peer =
            "Сторона туннеля: её ключи и адрес в сети туннеля";

        public const string AmneziaWg =
            "AmneziaWG-сервер для устройств: клиенты подключаются на узел A, а трафик уходит через туннель";

        public const string WebProxy =
            "Telegram WebProxy: HTTPS-прокси на узле B, домен указывает на узел A. Ссылка tg://webproxy";

        public const string MtProto =
            "Telegram MTProto-прокси: классический MTProxy, ссылка tg://proxy";

        public const string Vless =
            "VLESS + Reality (Xray): маскировка под настоящий сайт, домен и сертификат не нужны. Ссылка vless://";

        public const string Sock5 = "SOCKS5-прокси с логином и паролем";

        public const string Ssh =
            "Параметры входа на узел: адрес, пользователь, пароль или ключ";

        public const string AmneziaConfig =
            "Обфускация AmneziaWG: одинаковые значения на обеих сторонах, иначе соединения не будет";
    }
}
