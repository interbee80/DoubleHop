using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DoubleHop.Core2.Deployment.Docker;
using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Models.Services;

namespace DoubleHop.Core2.Deployment.Socks5;

/// <summary>
/// Готовит сервис SOCKS5 (3proxy): конфиг, скрипт запуска и compose.
/// </summary>
/// <remarks>
/// <para>
/// В образе <c>3proxy/3proxy</c> уже есть бинарь; Amnezia поднимает его своим скриптом,
/// который только вызывает 3proxy с конфигом. Делаем так же, но без сборки образа:
/// генерируем скрипт и монтируем его поверх, а точку входа задаём в compose.
/// </para>
/// <para>
/// Конфиг минимальный и явный: строки <c>users</c>, <c>auth strong</c>, <c>allow</c> и
/// <c>socks</c> — то, что нужно, чтобы прокси пускал только с логином и паролем.
/// Логирование не включаем: журнал контейнера остаётся, а файл лога на узле рос бы
/// без ротации.
/// </para>
/// </remarks>
public static class Socks5ConfigBuilder
{
    /// <summary>Собирает описание сервиса; при нехватке данных бросает с перечнем проблем.</summary>
    public static Socks5Plan Build(Sock5ServiceViewModels service, string directoryRoot)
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
        var config = $"{data}/3proxy.cfg";
        var startScript = $"{directory}/start.sh";

        var files = new List<RemoteFile>
        {
            new(startScript, StartScript(), Executable: true),
            new(config, Config(service)),
        };

        return new Socks5Plan(
            Name: name,
            Directory: directory,
            DataDirectory: data,
            StartScriptPath: startScript,
            ComposePath: $"{directory}/{Consts.Files.ComposeFileName}",
            ConfigPath: config,
            User: service.User.Trim(),
            Password: service.Password.Trim(),
            ContainerPort: service.TargetPort,
            EntryHost: service.EntryHost,
            EntryPort: service.EntryPort,
            Files: files);
    }

    /// <summary>Проверяет, из чего можно собрать сервис. Пустой список — всё есть.</summary>
    public static IReadOnlyList<string> Validate(Sock5ServiceViewModels service)
    {
        ArgumentNullException.ThrowIfNull(service);

        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(service.User))
            problems.Add("не задан логин: открытый SOCKS5 находят сканеры за минуты");

        if (string.IsNullOrWhiteSpace(service.Password))
            problems.Add("не задан пароль: прокси должен пускать только своих");

        if (service.EntryPort == 0)
            problems.Add("не задан порт для клиента: клиенту некуда подключаться");

        if (service.TargetPort == 0)
            problems.Add("не задан порт контейнера: его слушает сервис на узле");

        if (string.IsNullOrWhiteSpace(service.EntryHost))
            problems.Add("у узла не задан публичный адрес: в ссылке не будет адреса сервера");

        // Двоеточия и собака ломают разбор ссылки socks5://логин:пароль@адрес:порт.
        if (HasLinkBreakers(service.User) || HasLinkBreakers(service.Password))
            problems.Add("логин и пароль не должны содержать ':', '@', '/' и пробелы: они ломают ссылку");

        return problems;
    }

    /// <summary>
    /// Конфиг 3proxy: пользователь, обязательная авторизация и слушающий порт.
    /// </summary>
    /// <remarks>
    /// <c>allow</c> нужен явно: при <c>auth strong</c> без списка разрешений 3proxy
    /// никого не пускает. <c>maxconn</c> ставим только когда лимит задан — иначе
    /// ограничение взялось бы из значения по умолчанию.
    /// </remarks>
    private static string Config(Sock5ServiceViewModels service)
    {
        var builder = new StringBuilder();

        builder.AppendLine("# Сгенерировано DoubleHop: 3proxy.");
        builder.AppendLine("# Файл перезаписывается прогоном пайпа: правки делайте в модели проекта.");
        builder.AppendLine("#!/bin/3proxy");
        builder.AppendLine("timeouts 1 5 30 60 180 1800 15 60");
        builder.AppendLine("nscache 65536");
        builder.AppendLine($"users {service.User.Trim()}:CL:{service.Password.Trim()}");
        builder.AppendLine("auth strong");
        builder.AppendLine($"allow {service.User.Trim()}");
        builder.AppendLine($"socks -p{Number(service.TargetPort)}");

        if (service.MaxConnect > 0)
            builder.AppendLine($"maxconn {Number(service.MaxConnect)}");

        return builder.ToString();
    }

    /// <summary>
    /// Скрипт запуска: находит бинарь 3proxy в образе и запускает его с нашим конфигом.
    /// </summary>
    /// <remarks>
    /// Путь к бинарю в разных сборках разный, поэтому перебираем известные варианты —
    /// вместо того чтобы зашивать один и падать с «not found» на чужом образе.
    /// </remarks>
    public static string StartScript()
    {
        var builder = new StringBuilder();

        builder.AppendLine("#!/bin/sh");
        builder.AppendLine("# Сгенерировано DoubleHop: SOCKS5 (3proxy).");
        builder.AppendLine();
        builder.AppendLine($"CONFIG=\"{Consts.Containers.ServiceData}/3proxy.cfg\"");
        builder.AppendLine();
        builder.AppendLine("if [ ! -f \"$CONFIG\" ]; then");
        builder.AppendLine("    echo \"ERROR: $CONFIG not found\"");
        builder.AppendLine("    exit 1");
        builder.AppendLine("fi");
        builder.AppendLine();
        builder.AppendLine("BINARY=\"\"");
        builder.AppendLine("for candidate in /bin/3proxy /usr/local/3proxy/bin/3proxy /usr/local/bin/3proxy; do");
        builder.AppendLine("    if [ -x \"$candidate\" ]; then BINARY=\"$candidate\"; break; fi");
        builder.AppendLine("done");
        builder.AppendLine();
        builder.AppendLine("if [ -z \"$BINARY\" ]; then");
        builder.AppendLine("    echo \"ERROR: 3proxy binary not found\"");
        builder.AppendLine("    ls /bin /usr/local/3proxy/bin 2>/dev/null");
        builder.AppendLine("    exit 1");
        builder.AppendLine("fi");
        builder.AppendLine();
        builder.AppendLine("exec \"$BINARY\" \"$CONFIG\"");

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
    public static string ComposeSpec(Socks5Plan plan, string image, string containerName)
    {
        ArgumentNullException.ThrowIfNull(plan);

        return ComposeFiles.Spec(new ComposeContainer
        {
            ServiceName = "socks5",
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

    /// <summary>Двоеточие, собака, слэш и пробелы ломают разбор ссылки.</summary>
    private static bool HasLinkBreakers(string value) =>
        value.Any(symbol => symbol is ':' or '@' or '/' or ' ' or '\t');

    /// <summary>Число для конфигов: без культуры, чтобы не появились пробелы-разделители.</summary>
    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
