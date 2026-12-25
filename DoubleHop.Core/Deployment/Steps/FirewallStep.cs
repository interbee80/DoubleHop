using System;
using System.Collections.Generic;
using System.Globalization;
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
/// Приводит брандмауэр узла в рабочее состояние: ufw установлен, SSH разрешён, включён.
/// </summary>
/// <remarks>
/// <para>
/// Порядок жёсткий: сначала SSH, потом включение. Включённый ufw с политикой «входящие
/// запрещены» без разрешённого SSH отрезает доступ к узлу — вместе с ним и все следующие
/// шаги, причём повторить прогон уже не получится.
/// </para>
/// <para>
/// Шаг идемпотентный: разрешение SSH повторяется безопасно (ufw сам пропускает существующее
/// правило), включение выполняется только если брандмауэр выключен.
/// </para>
/// <para>
/// Границы честные: шаг знает только ufw. firewalld и правила облачной панели он не трогает
/// и не заменяет — там порты открываются своими средствами.
/// </para>
/// </remarks>
public sealed class FirewallStep : AbstractPipeStep
{
    private readonly VpsViewModels _node;
    private readonly ISshSessions _sessions;
    private readonly FirewallStepOptions _options;

    public FirewallStep(VpsViewModels node, ISshSessions sessions, FirewallStepOptions? options = null)
    {
        _node = node ?? throw new ArgumentNullException(nameof(node));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _options = options ?? new FirewallStepOptions();
    }

    public override string Title => Localizer.F("Steps.Firewall.Title", ("node", _node.Title));

    /// <summary>Что в итоге: версия, состояние, разрешённый SSH.</summary>
    public string? Result { get; private set; }

    /// <summary>Ставили ли ufw в этом прогоне.</summary>
    public bool Installed { get; private set; }

    /// <summary>Включали ли ufw в этом прогоне.</summary>
    public bool Enabled { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var session = await Task.Run(() => _sessions.Session(_node), cancellationToken).ConfigureAwait(false);

        var state = await ProbeAsync(session, cancellationToken).ConfigureAwait(false);

        if (state.Ufw is null)
        {
            if (!_options.InstallIfMissing)
                throw new DeploymentException(Localizer.F("Steps.Firewall.UfwMissing", ("node", _node.Title)));

            await RunAsync(session, InstallCommand, _options.InstallTimeout,
                Localizer.T("Steps.Firewall.InstallFailed"), cancellationToken).ConfigureAwait(false);

            Installed = true;
            state = await ProbeAsync(session, cancellationToken).ConfigureAwait(false);

            if (state.Ufw is null)
                throw new DeploymentException(Localizer.F("Steps.Firewall.UfwNotAppeared", ("node", _node.Title)));
        }

        // SSH — всегда и до включения: иначе следующий прогон не сможет зайти на узел.
        await RunAsync(session, AllowSshCommand, _options.CommandTimeout,
            Localizer.F("Steps.Firewall.AllowSshFailed", ("port", _options.SshPort)), cancellationToken).ConfigureAwait(false);

        if (_options.Enable && !state.IsActive)
        {
            await RunAsync(session, EnableCommand, _options.CommandTimeout,
                Localizer.T("Steps.Firewall.EnableFailed"), cancellationToken).ConfigureAwait(false);

            Enabled = true;
            state = await ProbeAsync(session, cancellationToken).ConfigureAwait(false);
        }

        Result = Localizer.F("Steps.Firewall.Result", ("state", state.Describe()), ("port", _options.SshPort));
    }

    #region Команды

    /// <summary>Ставит ufw пакетным менеджером того дистрибутива, который есть на узле.</summary>
    private const string InstallCommand = """
        if command -v apt-get >/dev/null 2>&1; then apt-get update -qq && apt-get install -y -qq ufw;
        elif command -v dnf >/dev/null 2>&1; then dnf install -y ufw;
        elif command -v yum >/dev/null 2>&1; then yum install -y ufw;
        elif command -v pacman >/dev/null 2>&1; then pacman -Sy --noconfirm ufw;
        fi
        command -v ufw >/dev/null 2>&1
        """;

    /// <summary>Разрешение SSH: повторное добавление ufw пропускает сам.</summary>
    private string AllowSshCommand => $"ufw allow {_options.SshPort.ToString(CultureInfo.InvariantCulture)}/tcp";

    /// <summary>Включение без вопросов: спросить негде, канал SSH не интерактивный.</summary>
    private const string EnableCommand = "ufw --force enable";

    #endregion

    /// <summary>Снимает состояние брандмауэра одной командой.</summary>
    private async Task<FirewallState> ProbeAsync(IRemoteSession session, CancellationToken cancellationToken)
    {
        const string command = """
            echo UFW=$(command -v ufw 2>/dev/null)
            echo STATUS=$(ufw status 2>/dev/null | head -n1)
            echo VERSION=$(ufw version 2>/dev/null | head -n1)
            """;

        var result = await Task
            .Run(() => session.Run(command, _options.CommandTimeout), cancellationToken)
            .ConfigureAwait(false);

        var values = Parse(result.TrimmedOutput);

        return new FirewallState(
            Ufw: Read(values, "UFW"),
            Status: Read(values, "STATUS"),
            Version: Read(values, "VERSION"));
    }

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

        throw new DeploymentException(RemoteProblem.Describe(failure, _node.Title, result));
    }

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

    private static string? Read(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
}
