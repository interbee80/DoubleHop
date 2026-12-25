using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Models;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Steps;

/// <summary>
/// Проверка SSH: можно ли войти на узел, под кем мы там окажемся и хватит ли этих прав.
/// </summary>
/// <remarks>
/// <para>
/// Шаг ничего не меняет на узле — он открывает (или переиспользует) соединение и снимает
/// минимальную информацию: ядро и имя хоста. Права выясняются при подключении
/// (<see cref="SshPrivileges"/>): если пользователь не root и sudo требует пароль,
/// подключение не состоится вовсе — дальше всё равно нечего делать.
/// </para>
/// <para>
/// Соединение остаётся в <see cref="ISshSessions"/>: следующие шаги по этому узлу
/// (docker, туннель, файрвол) уже не подключаются заново.
/// </para>
/// </remarks>
public sealed class SshCheckStep : AbstractPipeStep
{
    /// <summary>Команда проверки: ядро и хост. Ничего не меняет.</summary>
    private const string ProbeCommand = "uname -sr; hostname";

    private readonly VpsViewModels _node;
    private readonly ISshSessions _sessions;

    public SshCheckStep(VpsViewModels node, ISshSessions sessions)
    {
        _node = node ?? throw new ArgumentNullException(nameof(node));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
    }

    public override string Title => Localizer.F("Steps.SshCheck.Title", ("node", _node.Title));

    /// <summary>Что удалось узнать при успешной проверке — для журнала и сводки.</summary>
    public string? Result { get; private set; }

    /// <summary>Пояснение для карточки шага: ошибка или «кто мы на этом узле».</summary>
    public override string? Detail => base.Detail ?? Result;

    /// <summary>Отпечаток ключа сервера: его стоит закрепить в настройках узла.</summary>
    public string? HostKeyFingerprint => _sessions.Find(_node)?.HostKeyFingerprint;

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Подключение блокирующее (SSH.NET), поэтому уводим его с потока вызывающего.
        var session = await Task.Run(() => _sessions.Session(_node), cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        var probe = await Task
            .Run(() => session.Run(ProbeCommand, _sessions.Options.CommandTimeout), cancellationToken)
            .ConfigureAwait(false);

        if (!probe.Success)
        {
            throw new DeploymentException(
                RemoteProblem.Describe(Localizer.T("Steps.SshCheck.CommandFailed"), _node.Title, probe));
        }

        var details = string.Join(' ',
            probe.TrimmedOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        // Под sudo команды идут от root, поэтому «id -u» о правах SSH-пользователя уже не скажет:
        // их знает сессия, которая проверяла это при подключении.
        var privileges = session.Privileges;

        Result = $"{privileges.Describe()}, {details}";
    }
}
