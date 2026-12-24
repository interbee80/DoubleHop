using System;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>Как приводить брандмауэр узла в рабочее состояние.</summary>
/// <remarks>
/// <para>
/// Шаг проверяет <c>ufw</c>, ставит его пакетным менеджером, если его нет, разрешает SSH
/// и включает. Порядок именно такой: включить ufw раньше, чем разрешён SSH, значит отрезать
/// себе доступ к узлу — а вместе с ним и все следующие шаги.
/// </para>
/// <para>
/// ufw — не единственный брандмауэр на свете: если на узле живёт firewalld или правила
/// облака, шаг это не заметит. Включение можно выключить настройкой и открывать порты
/// в том, что уже настроено руками.
/// </para>
/// </remarks>
public sealed record FirewallStepOptions
{
    /// <summary>Ставить ufw, если его нет на узле.</summary>
    public bool InstallIfMissing { get; init; } = true;

    /// <summary>
    /// Включать ufw, если он выключен. Перед этим SSH-порт всегда разрешается,
    /// чтобы включение не отрезало наш же доступ.
    /// </summary>
    public bool Enable { get; init; } = true;

    /// <summary>Порт SSH, который разрешается до включения брандмауэра.</summary>
    public ushort SshPort { get; init; } = Consts.Network.SshPort;

    /// <summary>Таймаут установки: apt-get update и dnf идут не мгновенно.</summary>
    public TimeSpan InstallTimeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Таймаут мелких команд (проверки, правила).</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromMinutes(1);
}
