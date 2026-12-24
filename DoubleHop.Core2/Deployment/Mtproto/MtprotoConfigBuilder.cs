using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DoubleHop.Core2.Deployment.Docker;
using DoubleHop.Core2.Deployment.Format;
using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Models.Services;

namespace DoubleHop.Core2.Deployment.Mtproto;

/// <summary>
/// Готовит сервис MTProto: файлы данных, скрипт запуска и compose.
/// </summary>
/// <remarks>
/// <para>
/// В образе <c>amneziavpn/mtproxy</c> лежит официальный <c>mtproto-proxy</c>, а скрипт запуска
/// у него — заглушка: Amnezia поднимает прокси из своего <c>start.sh</c>. Мы делаем так же,
/// но без сборки образа: генерируем скрипт и монтируем его поверх, а точку входа задаём
/// прямо в compose — тогда неважно, что было прописано в образе.
/// </para>
/// <para>
/// Ключи Telegram (<c>proxy-secret</c>, <c>proxy-multi.conf</c>) в этот план не входят:
/// их даёт отдельный шаг внешних ключей, а шаг сервиса только кладёт их в каталог данных.
/// </para>
/// </remarks>
public static class MtprotoConfigBuilder
{
    /// <summary>Собирает описание сервиса; при нехватке данных бросает с перечнем проблем.</summary>
    public static MtprotoPlan Build(MtProtoServiceViewModels service, string directoryRoot)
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
        var startScript = $"{directory}/start.sh";

        var files = new List<RemoteFile>
        {
            new(startScript, StartScript(), Executable: true),
            new($"{data}/secret", secret + "\n", Mode: "600"),
            new($"{data}/mtproxy-meta", Meta(service)),
        };

        return new MtprotoPlan(
            Name: name,
            Directory: directory,
            DataDirectory: data,
            StartScriptPath: startScript,
            ComposePath: $"{directory}/{Consts.Files.ComposeFileName}",
            Secret: secret,
            ContainerPort: service.TargetPort,
            EntryHost: service.EntryHost,
            EntryPort: service.EntryPort,
            FakeTls: service.FakeTls,
            FakeTlsDomain: service.FakeTlsDomain.Trim().ToLowerInvariant(),
            AdditionalSecrets: service.AdditionalSecretList,
            Files: files);
    }

    /// <summary>Проверяет, из чего можно собрать сервис. Пустой список — всё есть.</summary>
    public static IReadOnlyList<string> Validate(MtProtoServiceViewModels service)
    {
        ArgumentNullException.ThrowIfNull(service);

        var problems = new List<string>();

        if (!IsSecret(service.Secret))
            problems.Add("секрет должен быть 32 hex-символа: его получает mtproto-proxy аргументом -S");

        if (service.EntryPort == 0)
            problems.Add("не задан порт для клиента: клиенту некуда подключаться");

        if (service.TargetPort == 0)
            problems.Add("не задан порт контейнера: его слушает сервис на узле");

        if (string.IsNullOrWhiteSpace(service.EntryHost))
            problems.Add("у узла не задан публичный адрес: в ссылке не будет адреса сервера");

        if (string.IsNullOrWhiteSpace(service.Tag) == false && !IsSecret(service.Tag))
            problems.Add("тег прокси должен быть 32 hex-символа (его выдаёт @MTProxybot) или пустым");

        // FakeTLS — это маскировка под конкретный домен: без него клиенту нечего предъявлять,
        // и ссылку с ee-секретом не собрать. Оригинальный mtproxy тоже требовал домен.
        if (service.FakeTls && string.IsNullOrWhiteSpace(service.FakeTlsDomain))
        {
            problems.Add(
                "для FakeTLS нужен домен маскировки: он уходит в секрет ссылки (ee…+hex) " +
                "и в аргумент --domain");
        }

        var invalid = service.AdditionalSecretList.Where(secret => !IsSecret(secret)).ToArray();

        if (invalid.Length > 0)
        {
            problems.Add(
                "дополнительные секреты должны быть по 32 hex-символа: " + string.Join(", ", invalid));
        }

        return problems;
    }

    /// <summary>
    /// Скрипт запуска: mtproto-proxy под присмотром, с перезапуском и обновлением списка DC.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>--nat-info</c> нужен потому, что контейнер живёт за NAT: без него middle proxy
    /// не регистрирует прокси, и соединения до дата-центров не открываются. Внешний адрес
    /// приходит переменной окружения из compose, а если у узла не заполнен публичный адрес —
    /// определяется сам (см. <see cref="ShellNat"/>). В режиме автоопределения адрес
    /// перепроверяется раз в 300 с: он мог смениться, а прокси с устаревшим
    /// <c>--nat-info</c> теряет регистрацию молча.
    /// </para>
    /// <para>
    /// Режим FakeTLS, домен маскировки и дополнительные секреты берутся из meta: скрипт
    /// монтируется файлом, поэтому всё, что меняется в модели, приходит данными.
    /// С <c>--domain</c> mtproto-proxy маскируется под TLS настоящего домена — ровно то,
    /// что клиент видит в <c>ee</c>-секрете ссылки.
    /// </para>
    /// <para>
    /// Цикл в конце — не украшение: mtproto-proxy умеет падать (например, при недоступном
    /// DC), а раз в сутки Telegram меняет список дата-центров. Обновление делаем только
    /// если в образе есть <c>curl</c>, и только когда новый файл выглядит правильным.
    /// </para>
    /// </remarks>
    public static string StartScript()
    {
        var data = Consts.Containers.ServiceData;
        var secret = $"{data}/{Consts.Files.ProxySecret}";
        var config = $"{data}/{Consts.Files.ProxyConfig}";

        var builder = new StringBuilder();

        builder.AppendLine("#!/bin/sh");
        builder.AppendLine("# Сгенерировано DoubleHop: Telegram MTProxy (mtproto-proxy).");
        builder.AppendLine();
        builder.AppendLine($"DATA={data}");
        builder.AppendLine($"if [ ! -f \"$DATA/secret\" ]; then");
        builder.AppendLine("    echo \"ERROR: $DATA/secret not found\"");
        builder.AppendLine("    exit 1");
        builder.AppendLine("fi");
        builder.AppendLine();
        builder.AppendLine("SECRET=$(cat \"$DATA/secret\")");
        builder.AppendLine("PORT=443");
        builder.AppendLine("WORKERS=1");
        builder.AppendLine("TAG=\"\"");
        builder.AppendLine("FAKETLS=0");
        builder.AppendLine("DOMAIN=\"\"");
        builder.AppendLine("ADDITIONAL=\"\"");
        builder.AppendLine();
        builder.AppendLine("if [ -f \"$DATA/mtproxy-meta\" ]; then");
        builder.AppendLine("    _v=$(grep '^port=' \"$DATA/mtproxy-meta\" 2>/dev/null | head -1 | cut -d= -f2-)");
        builder.AppendLine("    [ -n \"$_v\" ] && PORT=\"$_v\"");
        builder.AppendLine("    _v=$(grep '^workers=' \"$DATA/mtproxy-meta\" 2>/dev/null | head -1 | cut -d= -f2-)");
        builder.AppendLine("    [ -n \"$_v\" ] && WORKERS=\"$_v\"");
        builder.AppendLine("    TAG=$(grep '^tag=' \"$DATA/mtproxy-meta\" 2>/dev/null | head -1 | cut -d= -f2-)");
        builder.AppendLine("    _v=$(grep '^faketls=' \"$DATA/mtproxy-meta\" 2>/dev/null | head -1 | cut -d= -f2-)");
        builder.AppendLine("    [ -n \"$_v\" ] && FAKETLS=\"$_v\"");
        builder.AppendLine("    DOMAIN=$(grep '^domain=' \"$DATA/mtproxy-meta\" 2>/dev/null | head -1 | cut -d= -f2-)");
        builder.AppendLine("    ADDITIONAL=$(grep '^additional=' \"$DATA/mtproxy-meta\" 2>/dev/null | head -1 | cut -d= -f2-)");
        builder.AppendLine("fi");
        builder.AppendLine();
        builder.AppendLine($"if [ ! -s \"{secret}\" ]; then echo \"[!] WARNING: {secret} missing or empty\"; fi");
        builder.AppendLine($"if [ ! -s \"{config}\" ]; then echo \"[!] WARNING: {config} missing or empty\"; fi");
        builder.AppendLine();
        builder.AppendLine(ShellNat.DetectExternalIp);
        builder.AppendLine();
        builder.AppendLine("NAT_FLAG=\"\"");
        builder.AppendLine("NAT_VALUE=\"\"");
        builder.AppendLine("INTERNAL_IP=$(hostname -i 2>/dev/null | awk '{print $1}')");
        builder.AppendLine();
        builder.AppendLine("# Внешний адрес: из окружения, а если его нет — определяем сами и следим за ним.");
        builder.AppendLine("EXTERNAL_IP=\"$SERVER_IP_ADDRESS\"");
        builder.AppendLine("AUTO_NAT=0");
        builder.AppendLine("if [ -z \"$EXTERNAL_IP\" ]; then");
        builder.AppendLine("    AUTO_NAT=1");
        builder.AppendLine("    EXTERNAL_IP=$(detect_external_ip)");
        builder.AppendLine("fi");
        builder.AppendLine(
            "if [ -n \"$INTERNAL_IP\" ] && [ -n \"$EXTERNAL_IP\" ] && [ \"$INTERNAL_IP\" != \"$EXTERNAL_IP\" ]; then");
        builder.AppendLine("    NAT_FLAG=\"--nat-info\"");
        builder.AppendLine("    NAT_VALUE=\"${INTERNAL_IP}:${EXTERNAL_IP}\"");
        builder.AppendLine("fi");
        builder.AppendLine();
        builder.AppendLine("TAG_ARG=\"\"");
        builder.AppendLine("if [ -n \"$TAG\" ]; then TAG_ARG=\"-P $TAG\"; fi");
        builder.AppendLine();
        builder.AppendLine("# FakeTLS: домен маскировки уходит в --domain, как в оригинальном mtproxy/start.sh.");
        builder.AppendLine("DOMAIN_ARG=\"\"");
        builder.AppendLine("if [ \"$FAKETLS\" = \"1\" ] && [ -n \"$DOMAIN\" ]; then DOMAIN_ARG=\"--domain $DOMAIN\"; fi");
        builder.AppendLine();
        builder.AppendLine("# Дополнительные секреты: каждый становится ещё одним -S.");
        builder.AppendLine("ADDITIONAL_ARG=\"\"");
        builder.AppendLine("if [ -n \"$ADDITIONAL\" ]; then");
        builder.AppendLine("    for _s in $(echo \"$ADDITIONAL\" | tr ',' ' '); do");
        builder.AppendLine("        ADDITIONAL_ARG=\"$ADDITIONAL_ARG -S $_s\"");
        builder.AppendLine("    done");
        builder.AppendLine("fi");
        builder.AppendLine();
        builder.AppendLine("start_proxy() {");
        builder.AppendLine("    mtproto-proxy \\");
        builder.AppendLine("        -u root \\");
        builder.AppendLine("        -p ${STATS_PORT} \\");
        builder.AppendLine("        -H \"$PORT\" \\");
        builder.AppendLine("        -S \"$SECRET\" \\");
        builder.AppendLine("        ${ADDITIONAL_ARG} \\");
        builder.AppendLine($"        --aes-pwd \"{secret}\" \\");
        builder.AppendLine("        -M \"$WORKERS\" \\");
        builder.AppendLine("        -C 60000 \\");
        builder.AppendLine("        --allow-skip-dh \\");
        builder.AppendLine("        ${NAT_FLAG:+${NAT_FLAG} ${NAT_VALUE}} \\");
        builder.AppendLine("        ${TAG_ARG} \\");
        builder.AppendLine("        ${DOMAIN_ARG} \\");
        builder.AppendLine($"        \"{config}\" &");
        builder.AppendLine("    PID=$!");
        builder.AppendLine("}");
        builder.AppendLine();
        builder.AppendLine("stop_proxy() {");
        builder.AppendLine("    kill \"$PID\" 2>/dev/null");
        builder.AppendLine("    wait");
        builder.AppendLine("}");
        builder.AppendLine();
        builder.AppendLine("trap 'stop_proxy; exit 0' TERM INT");
        builder.AppendLine();
        builder.AppendLine("start_proxy");
        builder.AppendLine("echo \"mtproto-proxy слушает порт $PORT, воркеров $WORKERS, FakeTLS $FAKETLS\"");
        builder.AppendLine();
        builder.AppendLine("ELAPSED=0");
        builder.AppendLine("IP_ELAPSED=0");
        builder.AppendLine("while true; do");
        builder.AppendLine("    sleep 10 & wait $!");
        builder.AppendLine();
        builder.AppendLine("    if ! kill -0 \"$PID\" 2>/dev/null; then");
        builder.AppendLine("        echo \"mtproto-proxy завершился, перезапуск\"");
        builder.AppendLine("        wait \"$PID\" 2>/dev/null");
        builder.AppendLine("        start_proxy");
        builder.AppendLine("        continue");
        builder.AppendLine("    fi");
        builder.AppendLine();
        builder.AppendLine("    # Внешний адрес перепроверяем только когда определили его сами.");
        builder.AppendLine("    IP_ELAPSED=$((IP_ELAPSED + 10))");
        builder.AppendLine("    if [ \"$AUTO_NAT\" = \"1\" ] && [ \"$IP_ELAPSED\" -ge 300 ]; then");
        builder.AppendLine("        IP_ELAPSED=0");
        builder.AppendLine("        NEW_IP=$(detect_external_ip)");
        builder.AppendLine("        if [ -n \"$NEW_IP\" ] && [ \"$NEW_IP\" != \"$EXTERNAL_IP\" ]; then");
        builder.AppendLine("            echo \"внешний адрес изменился, перезапуск mtproto-proxy\"");
        builder.AppendLine("            EXTERNAL_IP=\"$NEW_IP\"");
        builder.AppendLine("            NAT_FLAG=\"--nat-info\"");
        builder.AppendLine("            NAT_VALUE=\"${INTERNAL_IP}:${EXTERNAL_IP}\"");
        builder.AppendLine("            stop_proxy");
        builder.AppendLine("            start_proxy");
        builder.AppendLine("            continue");
        builder.AppendLine("        fi");
        builder.AppendLine("    fi");
        builder.AppendLine();
        builder.AppendLine("    ELAPSED=$((ELAPSED + 10))");
        builder.AppendLine("    if [ \"$ELAPSED\" -lt 86400 ]; then continue; fi");
        builder.AppendLine("    ELAPSED=0");
        builder.AppendLine();
        builder.AppendLine("    # Раз в сутки: список дата-центров у Telegram меняется.");
        builder.AppendLine("    if ! command -v curl >/dev/null 2>&1; then continue; fi");
        builder.AppendLine($"    if curl -4fsS --max-time 30 \"{Consts.Endpoints.TelegramProxyConfig}\" \\");
        builder.AppendLine($"            -o \"{config}.new\" 2>/dev/null && grep -q '^proxy_for' \"{config}.new\"; then");
        builder.AppendLine($"        mv \"{config}.new\" \"{config}\"");
        builder.AppendLine("        kill -HUP \"$PID\" 2>/dev/null");
        builder.AppendLine("        echo \"proxy-multi.conf обновлён\"");
        builder.AppendLine("    else");
        builder.AppendLine($"        rm -f \"{config}.new\"");
        builder.AppendLine("    fi");
        builder.AppendLine("done");

        return builder.ToString();
    }

    /// <summary>Файл с параметрами, которые читает скрипт запуска.</summary>
    /// <remarks>
    /// Режим FakeTLS, домен и дополнительные секреты живут здесь, а не в аргументах скрипта:
    /// скрипт монтируется файлом, поэтому всё, что меняется в модели, приходит данными.
    /// Домен пишется строчными буквами: в ссылке он и так hex, а <c>--domain</c> сравнивает
    /// имена без учёта регистра.
    /// </remarks>
    private static string Meta(MtProtoServiceViewModels service)
    {
        var builder = new StringBuilder();

        builder.AppendLine($"port={Number(service.TargetPort)}");
        builder.AppendLine($"workers={Number(WorkerCount(service.Workers))}");
        builder.AppendLine($"tag={service.Tag.Trim().ToLowerInvariant()}");
        builder.AppendLine($"faketls={(service.FakeTls ? "1" : "0")}");
        builder.AppendLine($"domain={service.FakeTlsDomain.Trim().ToLowerInvariant()}");
        builder.AppendLine($"additional={string.Join(",", service.AdditionalSecretList)}");

        return builder.ToString();
    }

    /// <summary>
    /// Строка compose: сеть узла, точка входа и монтирования.
    /// </summary>
    /// <remarks>
    /// <c>network_mode: host</c> вместо публикации порта — осознанно: опубликованный порт
    /// Docker открывает своими правилами в обход ufw, и «только с узла A» перестало бы
    /// работать. В сети узла порт слушает сам процесс, и брандмауэр его видит.
    /// </remarks>
    public static string ComposeSpec(
        MtprotoPlan plan,
        string image,
        string containerName,
        string publicAddress,
        ushort statsPort)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var environment = new List<(string Key, string Value)> { ("STATS_PORT", Number(statsPort)) };

        if (!string.IsNullOrWhiteSpace(publicAddress))
            environment.Add(("SERVER_IP_ADDRESS", publicAddress));

        return ComposeFiles.Spec(new ComposeContainer
        {
            ServiceName = "mtproto",
            Image = image,
            ContainerName = containerName,
            NetworkMode = "host",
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

    /// <summary>Число для конфигов: без культуры, чтобы не появились пробелы-разделители.</summary>
    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Секрет или тег из 32 hex-символов.</summary>
    private static bool IsSecret(string? value) =>
        value is { Length: 32 } && value.All(Uri.IsHexDigit);

    private static int WorkerCount(ushort workers) => workers == 0 ? 1 : workers;
}
