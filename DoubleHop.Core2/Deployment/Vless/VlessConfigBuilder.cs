using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using DoubleHop.Core2.Deployment.Docker;
using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Models.Services;
using DoubleHop.Core2.Security;

namespace DoubleHop.Core2.Deployment.Vless;

/// <summary>
/// Готовит сервис VLESS + Reality: конфиг Xray, скрипт запуска и compose.
/// </summary>
/// <remarks>
/// <para>
/// Reality не требует ни домена, ни сертификата: сервер притворяется настоящим сайтом
/// (<c>dest</c> + <c>serverNames</c>), а доступ даёт UUID плюс общая пара ключей X25519.
/// Поэтому весь сервис — это один JSON и скрипт запуска.
/// </para>
/// <para>
/// Конфиг собирается сериализатором, а не склейкой строк: Xray падает на любой опечатке
/// в JSON, и увидеть это на сервере дороже, чем один лишний тип в коде.
/// </para>
/// </remarks>
public static class VlessConfigBuilder
{
    /// <summary>Собирает описание сервиса; при нехватке данных бросает с перечнем проблем.</summary>
    public static VlessPlan Build(VlessProxyServiceViewModels service, string directoryRoot)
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
        var config = $"{data}/server.json";
        var startScript = $"{directory}/start.sh";

        var plan = new VlessPlan(
            Name: name,
            Directory: directory,
            DataDirectory: data,
            ConfigPath: config,
            StartScriptPath: startScript,
            ComposePath: $"{directory}/{Consts.Files.ComposeFileName}",
            Uuid: service.Uuid.Trim(),
            Flow: service.Flow?.Trim() ?? "",
            Dest: service.Dest.Trim(),
            ServerNames: ServerNames(service),
            ShortId: service.ShortId?.Trim() ?? "",
            PrivateKey: service.PrivateKey.Trim(),
            ContainerPort: service.TargetPort,
            Files: []);

        // Файлы зависят от готового плана (в конфиг попадают его поля), поэтому
        // собираем их после: без этого пришлось бы дублировать разбор полей.
        return plan with
        {
            Files =
            [
                new RemoteFile(startScript, StartScript(), Executable: true),
                new RemoteFile(config, ServerConfig(plan)),
            ],
        };
    }

    /// <summary>Проверяет, из чего можно собрать сервис. Пустой список — всё есть.</summary>
    public static IReadOnlyList<string> Validate(VlessProxyServiceViewModels service)
    {
        ArgumentNullException.ThrowIfNull(service);

        var problems = new List<string>();

        if (!Guid.TryParse(service.Uuid?.Trim(), out _))
            problems.Add("UUID клиента некорректен: Xray ждёт обычный GUID");

        if (string.IsNullOrWhiteSpace(service.PrivateKey) || !Base64Url.IsKey(service.PrivateKey))
            problems.Add("приватный ключ Reality должен быть 32 байта в base64url");

        if (ServerNames(service).Count == 0)
            problems.Add("не задан SNI (serverNames): клиенту не под чем маскироваться");

        if (!IsValidDest(service.Dest))
            problems.Add("маскируемый сайт должен быть в виде домен:порт, например www.microsoft.com:443");

        if (service.ShortId is { Length: > 0 } shortId && (shortId.Length % 2 != 0 || !shortId.All(Uri.IsHexDigit)))
            problems.Add("short ID должен быть чётным числом hex-символов или пустым");

        if (service.EntryPort == 0)
            problems.Add("не задан порт для клиента: клиенту некуда подключаться");

        if (service.TargetPort == 0)
            problems.Add("не задан порт контейнера: его слушает сервис на узле");

        if (string.IsNullOrWhiteSpace(service.EntryHost))
            problems.Add("у узла не задан публичный адрес: в ссылке не будет адреса сервера");

        return problems;
    }

    /// <summary>
    /// Конфиг Xray: один inbound VLESS + Reality и freedom на выходе.
    /// </summary>
    /// <remarks>
    /// Пустой <c>flow</c> и пустой <c>shortId</c> просто не попадают в конфиг: Xray
    /// отвергает пустые строки в этих полях, а «без flow» и «без short id» — это
    /// допустимые режимы, а не ошибка настройки.
    /// </remarks>
    public static string ServerConfig(VlessPlan plan)
    {
        var client = new Dictionary<string, object> { ["id"] = plan.Uuid };

        if (plan.Flow.Length > 0)
            client["flow"] = plan.Flow;

        var reality = new Dictionary<string, object>
        {
            ["show"] = false,
            ["dest"] = plan.Dest,
            ["xver"] = 0,
            ["serverNames"] = plan.ServerNames,
            ["privateKey"] = plan.PrivateKey,
        };

        if (plan.ShortId.Length > 0)
            reality["shortIds"] = new[] { plan.ShortId };

        var inbound = new Dictionary<string, object>
        {
            ["listen"] = "0.0.0.0",
            ["port"] = plan.ContainerPort,
            ["protocol"] = "vless",
            ["settings"] = new Dictionary<string, object>
            {
                ["clients"] = new[] { client },
                ["decryption"] = "none",
            },
            ["streamSettings"] = new Dictionary<string, object>
            {
                ["network"] = "tcp",
                ["security"] = "reality",
                ["realitySettings"] = reality,
            },
            ["sniffing"] = new Dictionary<string, object>
            {
                ["enabled"] = true,
                ["destOverride"] = new[] { "http", "tls", "quic" },
            },
        };

        var config = new Dictionary<string, object>
        {
            ["log"] = new Dictionary<string, object> { ["loglevel"] = "warning" },
            ["inbounds"] = new[] { inbound },
            ["outbounds"] = new[] { new Dictionary<string, object> { ["protocol"] = "freedom", ["tag"] = "direct" } },
        };

        return JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>
    /// Скрипт запуска: находит бинарь Xray в образе и запускает его с нашим конфигом.
    /// </summary>
    /// <remarks>
    /// Путь к бинарю в разных образах разный, поэтому перебираем известные варианты —
    /// вместо того чтобы зашивать один и падать с «not found» на чужом образе.
    /// </remarks>
    public static string StartScript()
    {
        var builder = new StringBuilder();

        builder.AppendLine("#!/bin/sh");
        builder.AppendLine("# Сгенерировано DoubleHop: VLESS + Reality (Xray).");
        builder.AppendLine();
        builder.AppendLine($"CONFIG=\"{Consts.Containers.ServiceData}/server.json\"");
        builder.AppendLine();
        builder.AppendLine("if [ ! -f \"$CONFIG\" ]; then");
        builder.AppendLine("    echo \"ERROR: $CONFIG not found\"");
        builder.AppendLine("    exit 1");
        builder.AppendLine("fi");
        builder.AppendLine();
        builder.AppendLine("BINARY=\"\"");
        builder.AppendLine("for candidate in /usr/bin/xray /usr/local/bin/xray /opt/amnezia/xray/xray; do");
        builder.AppendLine("    if [ -x \"$candidate\" ]; then BINARY=\"$candidate\"; break; fi");
        builder.AppendLine("done");
        builder.AppendLine();
        builder.AppendLine("if [ -z \"$BINARY\" ]; then");
        builder.AppendLine("    echo \"ERROR: xray binary not found\"");
        builder.AppendLine("    ls /usr/bin /usr/local/bin 2>/dev/null");
        builder.AppendLine("    exit 1");
        builder.AppendLine("fi");
        builder.AppendLine();
        builder.AppendLine("echo \"xray: $BINARY, конфиг $CONFIG\"");
        // Версия в журнале: тег образа может быть «latest», и тогда единственный способ
        // увидеть, что после docker pull поменялся Xray, — эта строка в логе контейнера.
        builder.AppendLine("version=$(\"$BINARY\" version 2>/dev/null | head -1)");
        builder.AppendLine("if [ -n \"$version\" ]; then echo \"xray version: $version\"; fi");
        builder.AppendLine("exec \"$BINARY\" run -c \"$CONFIG\"");

        return builder.ToString();
    }

    /// <summary>
    /// Строка compose: сеть узла, точка входа и монтирования.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>network_mode: host</c> вместо публикации порта — осознанно: опубликованный порт
    /// Docker открывает своими правилами в обход ufw, и «только с узла A» перестало бы
    /// работать. В сети узла порт слушает сам процесс, и брандмауэр его видит.
    /// </para>
    /// <para>
    /// Входящие соединения фильтрует ufw узла: в оригинальном образе Amnezia то же самое
    /// делал <c>iptables INPUT DROP</c> внутри контейнера (разрешал 80, 443 и порт Xray),
    /// но у нас в контейнере нет ни iptables, ни причин его туда класть — правило на хосте
    /// видно в карточке шага и проверяется одной командой.
    /// </para>
    /// </remarks>
    public static string ComposeSpec(VlessPlan plan, string image, string containerName)
    {
        ArgumentNullException.ThrowIfNull(plan);

        return ComposeFiles.Spec(new ComposeContainer
        {
            ServiceName = "vless",
            Image = image,
            ContainerName = containerName,
            NetworkMode = "host",
            Entrypoint = ["/bin/sh", Consts.Containers.ServiceStartScript],
            Volumes =
            [
                $"{plan.DataDirectory}:{Consts.Containers.ServiceData}",
                $"{plan.StartScriptPath}:{Consts.Containers.ServiceStartScript}:ro",
            ],
            Logging = ComposeLogging.Rotated,
        });
    }

    /// <summary>SNI из строки через запятую; пустые значения отбрасываются.</summary>
    private static IReadOnlyList<string> ServerNames(VlessProxyServiceViewModels service) =>
        string.IsNullOrWhiteSpace(service.ServerNames)
            ? []
            : service.ServerNames
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

    /// <summary>Маскируемый сайт в виде «домен:порт».</summary>
    private static bool IsValidDest(string? dest)
    {
        if (string.IsNullOrWhiteSpace(dest))
            return false;

        var trimmed = dest.Trim();
        var colon = trimmed.LastIndexOf(':');

        return colon > 0
               && colon < trimmed.Length - 1
               && ushort.TryParse(trimmed[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var port)
               && port > 0
               && !trimmed[..colon].Contains(' ');
    }
}
