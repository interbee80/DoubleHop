using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Models;
using DoubleHop.Core.Ssh;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Steps;

/// <summary>
/// Docker на узле: проверка состояния и установка, если его нет.
/// </summary>
/// <remarks>
/// <para>
/// Шаг идемпотентный: на настроенном узле он только читает версии, а установка
/// начинается исключительно когда бинаря нет. Если демон установлен, но не запущен,
/// шаг пробует его включить — это тоже часть «привести узел в рабочее состояние».
/// </para>
/// <para>
/// Установка идёт официальным скриптом (<c>get.docker.com</c>): он сам разбирается
/// с apt/dnf/yum и репозиторием, а свой вариант установки для каждого дистрибутива —
/// это отдельная поддерживаемая ветка кода. Скрипт скачивается во временный файл и только
/// потом запускается: так оборванная загрузка не выполняется как команды.
/// </para>
/// <para>
/// Проверяется не наличие файла <c>docker</c>, а ответ демона (<c>docker version</c>
/// спрашивает сервер): бинарь может быть установлен, а служба — не запущена.
/// </para>
/// </remarks>
public sealed class DockerStep : AbstractPipeStep
{
    private readonly VpsViewModels _node;
    private readonly ISshSessions _sessions;
    private readonly DockerStepOptions _options;

    public DockerStep(VpsViewModels node, ISshSessions sessions, DockerStepOptions? options = null)
    {
        _node = node ?? throw new ArgumentNullException(nameof(node));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _options = options ?? new DockerStepOptions();
    }

    public override string Title => Localizer.F("Steps.Docker.Title", ("node", _node.Title));

    /// <summary>Итог шага: версии и признак «пришлось установить».</summary>
    public string? Result { get; private set; }

    /// <summary>Версия docker; null — docker так и не появился.</summary>
    public string? DockerVersion { get; private set; }

    /// <summary>Версия docker compose (плагина); null — плагина нет.</summary>
    public string? ComposeVersion { get; private set; }

    /// <summary>Ставили ли docker в этом прогоне.</summary>
    public bool WasInstalled { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    /// <summary>
    /// Одна команда на всё: путь к бинарю, версия демона, версия compose и состояние службы.
    /// </summary>
    /// <remarks>
    /// «docker version» — единственная дешёвая проверка, которая отвечает именно про демон:
    /// она падает, если служба не запущена или сокет недоступен.
    /// </remarks>
    private const string ProbeCommand =
        "echo BIN=$(command -v docker 2>/dev/null); " +
        "echo SRV=$(docker version --format \"{{.Server.Version}}\" 2>/dev/null); " +
        "echo CMP=$(docker compose version --short 2>/dev/null); " +
        "echo ACTIVE=$(systemctl is-active docker 2>/dev/null); " +
        "echo DOCKERD=$(systemctl is-enabled docker 2>/dev/null)";

    /// <summary>Скачивальщик нужен скрипту установки: curl или wget, при отсутствии — пакетом.</summary>
    private const string EnsureDownloaderCommand = """
        if ! command -v curl >/dev/null 2>&1 && ! command -v wget >/dev/null 2>&1; then
          if command -v apt-get >/dev/null 2>&1; then apt-get update -qq && apt-get install -y -qq curl;
          elif command -v dnf >/dev/null 2>&1; then dnf install -y curl;
          elif command -v yum >/dev/null 2>&1; then yum install -y curl;
          fi
        fi
        command -v curl >/dev/null 2>&1 || command -v wget >/dev/null 2>&1
        """;

    /// <summary>Включает и запускает службу; на системах без systemd пробуем старый способ.</summary>
    private const string EnableCommand =
        "systemctl enable --now docker 2>/dev/null || service docker start 2>/dev/null || true";

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var session = await Task.Run(() => _sessions.Session(_node), cancellationToken).ConfigureAwait(false);

        var probe = await ProbeAsync(session, cancellationToken).ConfigureAwait(false);

        // 1. Бинаря нет: ставим, если разрешено.
        if (probe.Binary is null)
        {
            if (!_options.AllowInstall)
                throw new DeploymentException(
                    $"на «{_node.Title}» не установлен docker, а установка запрещена настройкой шага");

            await InstallAsync(session, cancellationToken).ConfigureAwait(false);

            probe = await ProbeAsync(session, cancellationToken).ConfigureAwait(false);

            if (probe.Binary is null)
                throw new DeploymentException(
                    $"docker не установился на «{_node.Title}»: после запуска скрипта установки " +
                    "команды docker нет. Проверьте, что узел видит интернет и вход выполнен под root");

            WasInstalled = true;
        }

        // 2. Бинарь есть, но демон молчит: поднимаем службу.
        if (probe.ServerVersion is null)
        {
            await RunAsync(session, EnableCommand, _sessions.Options.CommandTimeout,
                "не удалось запустить docker", cancellationToken).ConfigureAwait(false);

            probe = await ProbeAsync(session, cancellationToken).ConfigureAwait(false);
        }

        if (probe.ServerVersion is null)
        {
            throw new DeploymentException(
                $"docker установлен ({probe.Binary}), но демон не отвечает: docker version не вернул сервер. " +
                $"systemctl is-active: {probe.Active ?? "нет ответа"}, is-enabled: {probe.Enabled ?? "нет ответа"}");
        }

        DockerVersion = probe.ServerVersion;
        ComposeVersion = probe.ComposeVersion;

        // Туннель поднимается через compose — если плагина нет, пробуем поставить его здесь,
        // а не падать на следующем шаге.
        if (ComposeVersion is null)
            await InstallComposeAsync(session, cancellationToken).ConfigureAwait(false);

        var compose = ComposeVersion is null ? "compose-плагина нет" : $"compose {ComposeVersion}";
        Result = WasInstalled
            ? $"docker {DockerVersion} (установлен), {compose}"
            : $"docker {DockerVersion}, {compose}";
    }

    /// <summary>Снимает состояние docker на узле.</summary>
    private async Task<DockerProbe> ProbeAsync(IRemoteSession session, CancellationToken cancellationToken)
    {
        var result = await Task
            .Run(() => session.Run(ProbeCommand, _sessions.Options.CommandTimeout), cancellationToken)
            .ConfigureAwait(false);

        var values = Parse(result.TrimmedOutput);

        return new DockerProbe(
            Read(values, "BIN"),
            Read(values, "SRV"),
            Read(values, "CMP"),
            Read(values, "ACTIVE"),
            Read(values, "DOCKERD"));
    }

    /// <summary>
    /// Ставит docker: скачивальщик, скрипт установки, запуск службы. Каждый шаг проверяется
    /// отдельно, чтобы в сообщении было видно, на чём именно всё встало.
    /// </summary>
    private async Task InstallAsync(IRemoteSession session, CancellationToken cancellationToken)
    {
        await RunAsync(session, EnsureDownloaderCommand, _options.InstallTimeout,
            "на узле нет ни curl, ни wget, и поставить их не удалось", cancellationToken).ConfigureAwait(false);

        var download = $"""
            if command -v curl >/dev/null 2>&1; then
              curl -fsSL {_options.InstallScriptUrl} -o /tmp/get-docker.sh
            else
              wget -qO /tmp/get-docker.sh {_options.InstallScriptUrl}
            fi
            """;

        await RunAsync(session, download, _options.InstallTimeout,
            "не удалось скачать скрипт установки docker", cancellationToken).ConfigureAwait(false);

        // exit $? сохраняет код скрипта, а rm — чтобы не оставлять мусор в /tmp.
        var install = "sh /tmp/get-docker.sh; code=$?; rm -f /tmp/get-docker.sh; exit $code";

        await RunAsync(session, install, _options.InstallTimeout,
            "скрипт установки docker завершился ошибкой", cancellationToken).ConfigureAwait(false);

        await RunAsync(session, EnableCommand, _sessions.Options.CommandTimeout,
            "docker установлен, но службу запустить не удалось", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Ставит compose-плагин, если его нет: туннель поднимается через compose, и без плагина
    /// шаг туннеля не сможет работать.
    /// </summary>
    /// <remarks>
    /// Скрипт get.docker.com обычно ставит плагин сразу; отдельная попытка нужна для узлов,
    /// где docker поставлен раньше и другими средствами. Неудача здесь не ошибка шага:
    /// о ней скажет шаг туннеля своим сообщением.
    /// </remarks>
    private async Task InstallComposeAsync(IRemoteSession session, CancellationToken cancellationToken)
    {
        try
        {
            var result = await Task
                .Run(() => session.Run(InstallComposeCommand, _options.InstallTimeout), cancellationToken)
                .ConfigureAwait(false);

            if (!result.Success)
                return;

            var probe = await ProbeAsync(session, cancellationToken).ConfigureAwait(false);
            ComposeVersion = probe.ComposeVersion;
        }
        catch (Exception)
        {
            // Причина видна на шаге туннеля; здесь падать незачем.
        }
    }

    /// <summary>Ставит compose-плагин пакетным менеджером дистрибутива.</summary>
    private const string InstallComposeCommand = """
        if command -v apt-get >/dev/null 2>&1; then apt-get install -y -qq docker-compose-plugin;
        elif command -v dnf >/dev/null 2>&1; then dnf install -y docker-compose-plugin;
        elif command -v yum >/dev/null 2>&1; then yum install -y docker-compose-plugin;
        fi
        docker compose version >/dev/null 2>&1
        """;

    /// <summary>Выполняет команду и превращает неуспешный код возврата в понятное исключение.</summary>
    private async Task RunAsync(
        IRemoteSession session,
        string command,
        TimeSpan timeout,
        string failure,
        CancellationToken cancellationToken)
    {
        var result = await Task.Run(() => session.Run(command, timeout), cancellationToken).ConfigureAwait(false);

        if (result.Success)
            return;

        throw new DeploymentException(RemoteProblem.Describe(failure, _node.Title, result) +
                                       ". Установка docker требует root");
    }

    /// <summary>Разбор вывода пробы: «KEY=value» по строке.</summary>
    private static Dictionary<string, string> Parse(string output)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = line.IndexOf('=');
            if (separator <= 0)
                continue;

            values[line[..separator]] = line[(separator + 1)..].Trim();
        }

        return values;
    }

    private static string? Read(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
}
