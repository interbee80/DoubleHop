using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DoubleHop.Core2.Deployment.Docker;
using DoubleHop.Core2.Deployment.Format;
using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Enums;
using DoubleHop.Core2.Models.Services;

namespace DoubleHop.Core2.Deployment.Tproxy;

/// <summary>
/// Готовит сервис Telegram WebProxy (tproxy): файлы данных, скрипт запуска и compose.
/// </summary>
/// <remarks>
/// <para>
/// В образе <c>amneziavpn/tproxy</c> уже лежат mtproto-proxy, tproxy-server и Caddy; Amnezia
/// поднимает их из <c>start.sh</c>, который сам же и подкладывает. Мы делаем то же, но без
/// сборки: генерируем скрипт и монтируем его поверх файла из образа, поэтому отдельный
/// Dockerfile с <c>FROM amneziavpn/tproxy</c> не нужен вовсе.
/// </para>
/// <para>
/// Конфигурацию, которую у Amnezia пишет <c>configure_container.sh</c> через
/// <c>docker exec</c>, пишем сразу файлами: модели достаточно, чтобы собрать всё нужное,
/// а лишний запуск контейнера ради настройки — лишний повод для расхождений.
/// </para>
/// </remarks>
public static class TproxyConfigBuilder
{
    /// <summary>Порт mtproto-proxy внутри контейнера: на него смотрит tproxy-server.</summary>
    private const int MtprotoPort = 2398;

    /// <summary>Порт, который слушает tproxy-server внутри контейнера.</summary>
    private const int TproxyListenPort = 8080;

    /// <summary>Собирает описание сервиса; при нехватке данных бросает с перечнем проблем.</summary>
    /// <param name="service">Сервис веб-прокси из модели.</param>
    /// <param name="directoryRoot">Корень каталогов сервисов на узле.</param>
    /// <param name="statsPort">
    /// Порт статистики mtproto-proxy. Слушается внутри контейнера в сети узла, поэтому
    /// у двух прокси Telegram на одном узле он должен быть разным.
    /// </param>
    public static TproxyPlan Build(TgWebProxyServiceViewModels service, string directoryRoot, ushort statsPort)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryRoot);

        var problems = Validate(service);

        if (problems.Count > 0)
            throw new InvalidOperationException("сервис не настроен: " + string.Join("; ", problems));

        var name = Heplers.Slug.From(service.Title) is { Length: > 0 } slug
            ? slug
            : Consts.Markers.ServiceType(service.Protocol);

        var directory = $"{directoryRoot.TrimEnd('/')}/{name}";
        var data = $"{directory}/data";
        var secret = service.Secret.Trim().ToLowerInvariant();
        var host = service.Hostname.Trim();

        // Порты для клиента: в туннеле это публичные порты узла A, напрямую — те, которые
        // слушает Caddy внутри контейнера (443 и 80), потому что контейнер стоит в сети узла.
        var direct = service.IsDirect;
        var https = direct ? Consts.Network.WebProxyHttpsPort : service.EntryPort;
        var httpsTarget = direct ? Consts.Network.WebProxyHttpsPort : service.TargetPort;
        var http = direct ? Consts.Network.WebProxyHttpPort : service.HttpPort;
        var httpTarget = direct ? Consts.Network.WebProxyHttpPort : service.HttpTargetPort;

        var startScript = $"{directory}/start.sh";

        // Файлы секретов пишутся с правами 600, как в оригинальном configure_container.sh:
        // умолчание umask оставило бы их читаемыми любому пользователю узла.
        var files = new List<RemoteFile>
        {
            new(startScript, StartScript(service.Workers, statsPort), Executable: true),
            new($"{data}/secret", secret + "\n", Mode: "600"),
            new($"{data}/tproxy-meta", Meta(service, host, https, http)),
            new($"{data}/site/index.html", DecoyPage(host, secret)),
            new($"{data}/config.json", ServerConfig(host)),
            new($"{data}/profiles.json", ProfilesConfig(secret, service.CarrierMode), Mode: "600"),
            new($"{data}/Caddyfile", Caddyfile(host, service.AcmeEmail)),
        };

        return new TproxyPlan(
            Name: name,
            Directory: directory,
            DataDirectory: data,
            StartScriptPath: startScript,
            ComposePath: $"{directory}/{Consts.Files.ComposeFileName}",
            Secret: secret,
            Hostname: host,
            HttpsPort: https,
            HttpPort: http,
            HttpsTargetPort: httpsTarget,
            HttpTargetPort: httpTarget,
            Direct: direct,
            Files: files);
    }

    /// <summary>Проверяет, из чего можно собрать сервис. Пустой список — всё есть.</summary>
    /// <remarks>
    /// Порты проверяются только в туннеле: там их видит узел A и они настраиваются.
    /// В прямом режиме порты фиксированы (443 и 80), и вводить их незачем.
    /// </remarks>
    public static IReadOnlyList<string> Validate(TgWebProxyServiceViewModels service)
    {
        ArgumentNullException.ThrowIfNull(service);

        var problems = new List<string>();

        if (!IsSecret(service.Secret))
            problems.Add("секрет должен быть 32 hex-символа");

        if (string.IsNullOrWhiteSpace(service.Hostname))
            problems.Add("не задан домен: он же имя в ссылке и домен для сертификата");

        if (!service.IsDirect && service.EntryPort == 0)
            problems.Add("не задан порт для клиента: клиенту некуда подключаться");

        if (!service.IsDirect && service.HttpPort == 0)
            problems.Add("не задан порт HTTP на входном узле: без него не пройдёт проверка домена");

        if (!service.IsDirect && service.HttpTargetPort == 0)
            problems.Add("не задан порт HTTP контейнера: без него не пройдёт проверка домена");

        if (string.IsNullOrWhiteSpace(service.AcmeEmail))
            problems.Add("не задан e-mail для Let's Encrypt");

        if (!service.IsDirect && service.TargetPort == 0)
            problems.Add("не задан порт HTTPS контейнера: именно его слушает Caddy внутри");

        return problems;
    }

    /// <summary>
    /// Скрипт запуска: три процесса и ожидание. Монтируется поверх файла из образа.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>--nat-info</c> обязателен: контейнер живёт за NAT (у нас — за туннелем или за NAT
    /// провайдера), и без него mtproto-proxy не регистрируется в Telegram. Внешний адрес берём
    /// из переменной окружения, которую выставляет compose: это надёжнее, чем спрашивать
    /// внешние сервисы. Если переменной нет (у узла не заполнен публичный адрес), адрес
    /// определяется сам — как в оригинальном <c>tproxy/start.sh</c>.
    /// </para>
    /// <para>
    /// Внутренний адрес берётся из <c>hostname -i</c>: в сети узла это адрес самого узла,
    /// и при заполненном публичном адресе он совпадёт с внешним, а <c>--nat-info</c> не нужен.
    /// </para>
    /// </remarks>
    public static string StartScript(ushort workers, ushort statsPort)
    {
        var builder = new StringBuilder();

        builder.AppendLine("#!/bin/sh");
        builder.AppendLine("# Сгенерировано DoubleHop: запуск Telegram WebProxy (mtproto-proxy + tproxy-server + Caddy).");
        builder.AppendLine();
        builder.AppendLine($"if [ ! -f {Consts.Containers.ServiceData}/secret ]; then");
        builder.AppendLine($"    echo \"ERROR: {Consts.Containers.ServiceData}/secret not found\"");
        builder.AppendLine("    exit 1");
        builder.AppendLine("fi");
        builder.AppendLine();
        builder.AppendLine($"SECRET=$(cat {Consts.Containers.ServiceData}/secret)");
        builder.AppendLine();
        builder.AppendLine(ShellNat.DetectExternalIp);
        builder.AppendLine();
        builder.AppendLine("NAT_FLAG=\"\"");
        builder.AppendLine("NAT_VALUE=\"\"");
        builder.AppendLine("INTERNAL_IP=$(hostname -i 2>/dev/null | awk '{print $1}')");
        builder.AppendLine("EXTERNAL_IP=\"$SERVER_IP_ADDRESS\"");
        builder.AppendLine("if [ -z \"$EXTERNAL_IP\" ]; then EXTERNAL_IP=$(detect_external_ip); fi");
        builder.AppendLine("if [ -n \"$INTERNAL_IP\" ] && [ -n \"$EXTERNAL_IP\" ] && [ \"$INTERNAL_IP\" != \"$EXTERNAL_IP\" ]; then");
        builder.AppendLine("    NAT_FLAG=\"--nat-info\"");
        builder.AppendLine("    NAT_VALUE=\"${INTERNAL_IP}:${EXTERNAL_IP}\"");
        builder.AppendLine("fi");
        builder.AppendLine();
        builder.AppendLine($"mkdir -p {Consts.Containers.ServiceData}/caddy {Consts.Containers.ServiceData}/site");
        builder.AppendLine($"export XDG_DATA_HOME={Consts.Containers.ServiceData}/caddy");
        builder.AppendLine($"export XDG_CONFIG_HOME={Consts.Containers.ServiceData}/caddy");
        builder.AppendLine();
        builder.AppendLine("stop_children() {");
        builder.AppendLine("    kill $MPID $RPID $CPID 2>/dev/null");
        builder.AppendLine("    wait");
        builder.AppendLine("}");
        builder.AppendLine("trap 'stop_children; exit 0' TERM INT");
        builder.AppendLine();
        builder.AppendLine("mtproto-proxy \\");
        builder.AppendLine("    -u root \\");
        builder.AppendLine($"    -p {Number(statsPort)} \\");
        builder.AppendLine($"    -H {Number(MtprotoPort)} \\");
        builder.AppendLine("    -S ${SECRET} \\");
        builder.AppendLine($"    --aes-pwd {Consts.Containers.ServiceData}/{Consts.Files.ProxySecret} \\");
        builder.AppendLine($"    -M {Number(WorkerCount(workers))} \\");
        builder.AppendLine("    -C 60000 \\");
        builder.AppendLine("    --allow-skip-dh \\");
        builder.AppendLine("    ${NAT_FLAG:+${NAT_FLAG} ${NAT_VALUE}} \\");
        builder.AppendLine($"    {Consts.Containers.ServiceData}/{Consts.Files.ProxyConfig} &");
        builder.AppendLine("MPID=$!");
        builder.AppendLine();
        builder.AppendLine($"tproxy-server -config {Consts.Containers.ServiceData}/config.json &");
        builder.AppendLine("RPID=$!");
        builder.AppendLine();
        builder.AppendLine($"caddy run --config {Consts.Containers.ServiceData}/Caddyfile --adapter caddyfile &");
        builder.AppendLine("CPID=$!");
        builder.AppendLine();
        builder.AppendLine("wait $MPID $RPID $CPID");

        return builder.ToString();
    }

    /// <summary>Строка compose: сеть, порты, том данных, смонтированный скрипт, адрес узла для NAT.</summary>
    /// <remarks>
    /// <para>
    /// Туннель: порты публикуются на узле B, снаружи их видит только A через туннель, а Caddy
    /// внутри слушает 80 и 443. Опубликованный порт Docker открывает своими правилами в обход
    /// ufw — в туннеле это неважно, потому что до этих портов нет доступа из интернета
    /// (их не открывает брандмауэр узла), но и барьером для них ufw не является.
    /// </para>
    /// <para>
    /// Прямой режим: контейнер в сети узла и слушает 443 и 80 сам, как в оригинальных
    /// скриптах Amnezia. Публиковать порты нельзя: Docker пробросил бы их мимо ufw, и правило
    /// «брандмауэр открывает порты сервиса» перестало бы что-либо значить. В сети узла порт
    /// слушает процесс, и ufw его видит.
    /// </para>
    /// </remarks>
    public static string ComposeSpec(TproxyPlan plan, string image, string containerName, string publicAddress)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var ports = new List<string>();

        if (!plan.Direct)
        {
            ports.Add($"{Number(plan.HttpsTargetPort)}:443/tcp");

            if (plan.HttpTargetPort > 0)
                ports.Add($"{Number(plan.HttpTargetPort)}:80/tcp");
        }

        var environment = string.IsNullOrWhiteSpace(publicAddress)
            ? new List<(string, string)>()
            : [("SERVER_IP_ADDRESS", publicAddress)];

        return ComposeFiles.Spec(new ComposeContainer
        {
            ServiceName = "tproxy",
            Image = image,
            ContainerName = containerName,
            NetworkMode = plan.Direct ? "host" : null,
            Ports = ports,
            Entrypoint = ["/bin/sh", Consts.Containers.ServiceStartScript],
            Volumes =
            [
                $"{plan.DataDirectory}:{Consts.Containers.ServiceData}",
                $"{plan.StartScriptPath}:{Consts.Containers.ServiceStartScript}:ro",
            ],
            Environment = environment,
            Logging = ComposeLogging.Rotated,
        });
    }

    /// <summary>Файл с параметрами, которые читает скрипт запуска.</summary>
    private static string Meta(TgWebProxyServiceViewModels service, string host, ushort https, ushort http)
    {
        var builder = new StringBuilder();

        builder.AppendLine($"hostname={host}");
        builder.AppendLine($"email={service.AcmeEmail.Trim()}");
        builder.AppendLine($"carrier={Carrier(service.CarrierMode)}");
        builder.AppendLine($"workers={Number(WorkerCount(service.Workers))}");
        builder.AppendLine($"http_port={Number(http)}");
        builder.AppendLine($"https_port={Number(https)}");

        return builder.ToString();
    }

    /// <summary>Конфиг tproxy-server: публичный домен и внутренние порты.</summary>
    private static string ServerConfig(string host) =>
        JsonSerializer.Serialize(new
        {
            public_hostname = host,
            listen = $"127.0.0.1:{Number(TproxyListenPort)}",
            admin_listen = "127.0.0.1:8081",
            public_dir = $"{Consts.Containers.ServiceData}/site",
            profiles_file = $"{Consts.Containers.ServiceData}/profiles.json",
            enable_pprof = false,
        }, JsonOptions);

    /// <summary>Профили: секрет клиента и адрес mtproto-proxy внутри контейнера.</summary>
    private static string ProfilesConfig(string secret, SecretMode mode) =>
        JsonSerializer.Serialize(new
        {
            profiles = new[]
            {
                new
                {
                    name = "default",
                    secret,
                    backend = $"127.0.0.1:{Number(MtprotoPort)}",
                    carrier_mode = Carrier(mode),
                },
            },
        }, JsonOptions);

    /// <summary>Caddyfile: сертификат на домен и проксирование в tproxy-server.</summary>
    private static string Caddyfile(string host, string email)
    {
        var builder = new StringBuilder();

        builder.AppendLine("{");
        builder.AppendLine($"\temail {email.Trim()}");
        builder.AppendLine("\tadmin off");
        builder.AppendLine("\tservers {");
        builder.AppendLine("\t\tprotocols h1 h2");
        builder.AppendLine("\t\ttimeouts {");
        builder.AppendLine("\t\t\tread_header 10s");
        builder.AppendLine("\t\t\tread_body 60s");
        builder.AppendLine("\t\t}");
        builder.AppendLine("\t}");
        builder.AppendLine("}");
        builder.AppendLine();
        builder.AppendLine($"{host} {{");
        builder.AppendLine($"\treverse_proxy 127.0.0.1:{Number(TproxyListenPort)} {{");
        builder.AppendLine("\t\ttransport http {");
        builder.AppendLine("\t\t\tread_timeout 40s");
        builder.AppendLine("\t\t\twrite_timeout 40s");
        builder.AppendLine("\t\t}");
        builder.AppendLine("\t\theader_up X-Forwarded-For {remote_host}");
        builder.AppendLine("\t\theader_up X-Forwarded-Proto {scheme}");
        builder.AppendLine("\t\theader_up X-Forwarded-Host {host}");
        builder.AppendLine("\t}");
        builder.AppendLine("}");

        return builder.ToString();
    }

    /// <summary>Сайт-прикрытие: та же идея, что у Amnezia — страница, уникальная для домена.</summary>
    private static string DecoyPage(string host, string secret)
    {
        var siteId = Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(host + secret)))[..12];

        var builder = new StringBuilder();

        builder.AppendLine("<!DOCTYPE html>");
        builder.AppendLine("<html lang=\"en\">");
        builder.AppendLine("<head>");
        builder.AppendLine("<meta charset=\"utf-8\">");
        builder.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        builder.AppendLine($"<title>{host}</title>");
        builder.AppendLine("<style>");
        builder.AppendLine("body { font-family: Georgia, serif; margin: 12% auto; max-width: 36em; color: #222; }");
        builder.AppendLine("h1 { font-weight: normal; font-size: 1.4em; }");
        builder.AppendLine("p { line-height: 1.5; color: #555; }");
        builder.AppendLine("</style>");
        builder.AppendLine("</head>");
        builder.AppendLine("<body>");
        builder.AppendLine($"<h1>{host}</h1>");
        builder.AppendLine($"<p>This host is reserved. Ref {siteId}.</p>");
        builder.AppendLine("</body>");
        builder.AppendLine("</html>");

        return builder.ToString();
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Число для конфигов: без культуры, чтобы не появились пробелы-разделители.</summary>
    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Секрет из 32 hex-символов.</summary>
    private static bool IsSecret(string? secret) =>
        secret is { Length: 32 } && secret.All(Uri.IsHexDigit);

    /// <summary>Режим переноса: у tproxy это строка, у нас — перечисление.</summary>
    private static string Carrier(SecretMode mode) => mode switch
    {
        SecretMode.FakeTls => "tls",
        SecretMode.RandomTls => "random",
        _ => "https",
    };

    private static int WorkerCount(ushort workers) => workers == 0 ? 1 : workers;
}
