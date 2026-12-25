using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Deployment.Format;
using DoubleHop.Core.Ssh;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Docker;

/// <summary>
/// Общая механика шага сервиса в docker: образ, файлы, состояние контейнера, запуск.
/// </summary>
/// <remarks>
/// <para>
/// Шаги сервисов (tproxy, MTProto) отличаются содержимым конфигов и тем, что запускать,
/// а механика у них одна: скачать образ, разложить файлы по хешам, поднять compose,
/// убедиться, что контейнер жив. Она здесь, чтобы две реализации не разошлись.
/// </para>
/// <para>
/// Composes поднимаются штатно (<see cref="ComposeFiles"/>): Docker сам пересоздаёт контейнер,
/// когда меняется описание, поэтому «перезапуск» — это либо <c>up -d</c> после правки файла,
/// либо <c>restart</c>, если описание то же и поменялись только данные.
/// </para>
/// </remarks>
internal sealed class ContainerRun
{
    private readonly IRemoteSession _session;
    private readonly string _nodeTitle;
    private readonly TimeSpan _commandTimeout;

    public ContainerRun(IRemoteSession session, string nodeTitle, TimeSpan commandTimeout)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _nodeTitle = nodeTitle;
        _commandTimeout = commandTimeout;
    }

    /// <summary>Ставит образ, если его ещё нет. true — качали в этом прогоне.</summary>
    public async Task<bool> EnsureImageAsync(string image, TimeSpan pullTimeout, CancellationToken cancellationToken)
    {
        var probe = await RunAsync(
            $"docker image inspect -f '{{{{.Id}}}}' {RemotePath.Quote(image)} 2>/dev/null",
            _commandTimeout, cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(probe.TrimmedOutput))
            return false;

        await RunAsync($"docker pull {RemotePath.Quote(image)}", pullTimeout,
            Localizer.T("Error.Docker.PullFailed"), cancellationToken).ConfigureAwait(false);

        return true;
    }

    /// <summary>
    /// Раскладывает файлы сервиса: пишем только то, что отличается от содержимого на узле.
    /// </summary>
    /// <returns>true — что-то перезаписали.</returns>
    /// <remarks>
    /// <para>
    /// Сравнение по sha256 нужно не для экономии: перезапись файла трогает дату изменения
    /// и заставляет контейнер перезапускаться на ровном месте.
    /// </para>
    /// <para>
    /// Права ставятся одной командой на все файлы, которым они заданы, и ставятся всегда,
    /// даже когда содержимое не менялось: файл могли переписать руками, и тогда
    /// <c>secret</c> снова оказался бы читаемым всем. Команда идемпотентна и стоит одного
    /// круга SSH на шаг, а не по кругу на файл.
    /// </para>
    /// </remarks>
    public async Task<bool> WriteFilesAsync(
        IReadOnlyList<RemoteFile> files,
        CancellationToken cancellationToken)
    {
        var changed = false;
        var modes = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var file in files)
        {
            if (await WriteIfChangedAsync(file.Path, Encoding.UTF8.GetBytes(file.Content), cancellationToken)
                    .ConfigureAwait(false))
            {
                changed = true;

                if (file.Executable)
                {
                    await RunAsync($"chmod +x {RemotePath.Quote(file.Path)}", _commandTimeout,
                        Localizer.T("Error.Docker.ChmodScriptFailed"), cancellationToken).ConfigureAwait(false);
                }
            }

            if (file.Mode is { Length: > 0 } mode)
            {
                if (!modes.TryGetValue(mode, out var paths))
                    modes[mode] = paths = [];

                paths.Add(RemotePath.Quote(file.Path));
            }
        }

        // chmod принимает один режим и список файлов, поэтому файлы группируются по режиму.
        foreach (var (mode, paths) in modes)
        {
            await RunAsync($"chmod {mode} {string.Join(" ", paths)}", _commandTimeout,
                Localizer.T("Error.Docker.ChmodSecretsFailed"), cancellationToken).ConfigureAwait(false);
        }

        return changed;
    }

    /// <summary>Пишет файл, если содержимое на узле отличается. true — перезаписали.</summary>
    public async Task<bool> WriteIfChangedAsync(string path, byte[] content, CancellationToken cancellationToken)
    {
        var current = await ReadHashAsync(path, cancellationToken).ConfigureAwait(false);

        if (string.Equals(current, Hash(content), StringComparison.OrdinalIgnoreCase))
            return false;

        await Task.Run(() => _session.WriteFile(path, content), cancellationToken).ConfigureAwait(false);

        return true;
    }

    /// <summary>Состояние контейнера и файла compose одной командой.</summary>
    public async Task<ContainerState> ProbeAsync(
        string container,
        string composePath,
        CancellationToken cancellationToken) =>
        (await ProbeWithAsync(container, composePath, [], cancellationToken).ConfigureAwait(false)).State;

    /// <summary>
    /// Состояние контейнера плюс собственные вопросы шага — одним вызовом.
    /// </summary>
    /// <param name="extra">
    /// Дополнительные команды, печатающие «KEY=value»: хеш конфига, время handshake,
    /// версия compose. Уходят тем же вызовом, что и проба контейнера: при ожидании
    /// handshake это заметно экономит круги SSH.
    /// </param>
    public async Task<ContainerProbe> ProbeWithAsync(
        string container,
        string composePath,
        IReadOnlyList<string> extra,
        CancellationToken cancellationToken)
    {
        var commands = new List<string>
        {
            $"echo SPEC=$(sha256sum {RemotePath.Quote(composePath)} 2>/dev/null | cut -d' ' -f1)",
            $"echo RUN=$(docker inspect -f '{{{{.State.Running}}}}' {RemotePath.Quote(container)} 2>/dev/null)",
            $"echo EXISTS=$(docker inspect -f ok {RemotePath.Quote(container)} 2>/dev/null)",
            "echo PROJECT=$(docker inspect -f " +
            RemotePath.Quote("{{index .Config.Labels \"com.docker.compose.project\"}}") +
            $" {RemotePath.Quote(container)} 2>/dev/null)",
        };

        commands.AddRange(extra);

        var result = await RunAsync(string.Join("; ", commands), _commandTimeout, cancellationToken)
            .ConfigureAwait(false);

        var values = Parse(result.TrimmedOutput);

        var state = new ContainerState(
            SpecHash: values.GetValueOrDefault("SPEC"),
            Running: string.Equals(values.GetValueOrDefault("RUN"), "true", StringComparison.OrdinalIgnoreCase),
            Exists: values.GetValueOrDefault("EXISTS") == "ok",
            ComposeProject: values.GetValueOrDefault("PROJECT"));

        return new ContainerProbe(state, values);
    }

    /// <summary>
    /// Приводит контейнер к нужному описанию: пересоздаёт по новому compose или перезапускает.
    /// </summary>
    /// <returns>true — контейнер пересоздан; false — только перезапущен.</returns>
    public async Task<bool> ApplyAsync(
        string container,
        string composePath,
        string spec,
        ContainerState state,
        CancellationToken cancellationToken)
    {
        // Контейнер с нашим именем, но без метки compose — от прошлых опытов: compose
        // не возьмётся за чужой контейнер и упадёт на конфликте имени.
        if (state.Exists && state.ComposeProject is null)
        {
            await RunAsync($"docker rm -f {RemotePath.Quote(container)}", _commandTimeout,
                Localizer.T("Error.Docker.RemoveOldFailed"), cancellationToken).ConfigureAwait(false);
        }

        if (!state.Running || !state.MatchesSpec(Hash(spec)))
        {
            await Task.Run(() => _session.WriteText(composePath, spec), cancellationToken).ConfigureAwait(false);

            await RunAsync(ComposeFiles.Up(composePath), _commandTimeout,
                Localizer.T("Error.Docker.ContainerNotStarted"), cancellationToken).ConfigureAwait(false);

            return true;
        }

        await RunAsync(ComposeFiles.Restart(composePath), _commandTimeout,
            Localizer.T("Error.Docker.ContainerNotRestarted"), cancellationToken).ConfigureAwait(false);

        return false;
    }

    /// <summary>Хвост журнала контейнера: по нему видно, что не поднялось.</summary>
    public async Task<string> ReadLogsAsync(string container, CancellationToken cancellationToken)
    {
        var result = await RunAsync($"docker logs --tail 30 {RemotePath.Quote(container)} 2>&1",
            _commandTimeout, cancellationToken, throwOnFailure: false).ConfigureAwait(false);

        return result.TrimmedOutput;
    }

    /// <summary>Команда с проверкой кода возврата: неуспех становится понятным исключением.</summary>
    public async Task<SshCommandResult> RunAsync(
        string command,
        TimeSpan timeout,
        string failure,
        CancellationToken cancellationToken)
    {
        var result = await RunAsync(command, timeout, cancellationToken).ConfigureAwait(false);

        if (result.Success)
            return result;

        throw new DeploymentException(RemoteProblem.Describe(failure, _nodeTitle, result));
    }

    /// <summary>
    /// Команда без проверки кода возврата: решение принимает вызывающий.
    /// </summary>
    /// <remarks>
    /// Нужно диагностике: например, «показать, что видно по пути конфига изнутри контейнера»
    /// полезно и тогда, когда сама команда завершилась ошибкой — её текст и есть ответ.
    /// </remarks>
    public Task<SshCommandResult> TryRunAsync(
        string command,
        TimeSpan timeout,
        CancellationToken cancellationToken) =>
        RunAsync(command, timeout, cancellationToken);

    private async Task<SshCommandResult> RunAsync(
        string command,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        bool throwOnFailure = false)
    {
        var result = await Task
            .Run(() => _session.Run(command, timeout), cancellationToken)
            .ConfigureAwait(false);

        if (throwOnFailure && !result.Success)
            throw new DeploymentException(RemoteProblem.Describe(Localizer.T("Error.Docker.CommandFailed"), _nodeTitle, result));

        return result;
    }

    /// <summary>Хеш файла на узле; null — файла нет.</summary>
    private async Task<string?> ReadHashAsync(string path, CancellationToken cancellationToken)
    {
        var result = await RunAsync($"sha256sum {RemotePath.Quote(path)} 2>/dev/null", _commandTimeout,
            cancellationToken).ConfigureAwait(false);

        return result.Success && result.TrimmedOutput.Length > 0
            ? result.TrimmedOutput.Split(' ')[0]
            : null;
    }

    /// <summary>Хеш содержимого: так сравниваются файлы на узле и в модели.</summary>
    public static string Hash(string text) => HashText.Sha256Hex(text);

    /// <summary>Хеш содержимого: так сравниваются двоичные файлы (ключи Telegram).</summary>
    public static string Hash(byte[] content) => HashText.Sha256Hex(content);

    /// <summary>Разбор вывода пробы: «KEY=value» по строке.</summary>
    private static Dictionary<string, string> Parse(string output)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = line.IndexOf('=');

            if (separator > 0)
                values[line[..separator]] = line[(separator + 1)..].Trim();
        }

        return values;
    }
}
