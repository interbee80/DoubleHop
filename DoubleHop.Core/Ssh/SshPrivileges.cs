using DoubleHop.Core.Enums;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Ssh;

/// <summary>
/// Права, с которыми выполняются команды на узле: root напрямую или через sudo.
/// </summary>
/// <remarks>
/// <para>
/// Разворачивание пишет в <c>/opt</c>, ставит docker и управляет службами, поэтому все
/// шаги работают от root. Если SSH-пользователь не root, есть два пути: sudo без пароля
/// или пароль, совпадающий с паролем SSH (<see cref="SudoMode.Password"/>) — его сессия
/// вводит один раз и дальше работает через <c>sudo -n</c> по отметке времени sudo.
/// </para>
/// <para>
/// Обёртка нужна на уровне всей команды, а не первого слова: в шагах встречаются цепочки
/// вида <c>mkdir -p … ; echo …</c>, и <c>sudo</c> перед первой командой повысил бы права
/// только ей.
/// </para>
/// </remarks>
public sealed record SshPrivileges(string User, bool IsRoot, SudoMode Sudo)
{
    /// <summary>Под root напрямую.</summary>
    public static SshPrivileges Root(string user) => new(user, IsRoot: true, SudoMode.None);

    /// <summary>Команды нужно повышать через sudo.</summary>
    public bool Elevated => !IsRoot;

    /// <summary>Права выдаёт пароль: отметку sudo надо обновлять.</summary>
    public bool NeedsPassword => !IsRoot && Sudo == SudoMode.Password;

    /// <summary>
    /// Выбирает режим по состоянию узла; null — неинтерактивно поднять права нечем.
    /// </summary>
    /// <param name="user">Имя SSH-пользователя.</param>
    /// <param name="uid">Первая строка <c>id -u</c>; null — команда не отработала.</param>
    /// <param name="sudoWithoutPassword">Прошёл ли <c>sudo -n true</c>.</param>
    /// <param name="sudoWithPassword">Прошла ли авторизация паролем через <c>sudo -S</c>.</param>
    public static SshPrivileges? TryDecide(
        string user,
        string? uid,
        bool sudoWithoutPassword,
        bool sudoWithPassword)
    {
        if (uid == "0")
            return Root(user);

        if (sudoWithoutPassword)
            return new SshPrivileges(user, IsRoot: false, SudoMode.NoPassword);

        if (sudoWithPassword)
            return new SshPrivileges(user, IsRoot: false, SudoMode.Password);

        return null;
    }

    /// <summary>Команда с учётом прав: под root — как есть, иначе целиком через <c>sudo -n sh -c</c>.</summary>
    public string Wrap(string command) =>
        IsRoot ? command : "sudo -n sh -c " + RemotePath.Quote(command);

    /// <summary>
    /// Команда под sudo с паролем на stdin.
    /// </summary>
    /// <remarks>
    /// Пароль подаётся командe потоком ввода (<c>-S</c> читает его оттуда), а не аргументом:
    /// аргументы видны в списке процессов узла. Отметка времени sudo здесь не используется —
    /// по умолчанию она привязана к терминалу, которого в SSH-канале нет.
    /// </remarks>
    public string WrapWithPassword(string command) =>
        $"sudo -S -p '' sh -c {RemotePath.Quote(command)}";

    /// <summary>Короткое описание для карточки шага.</summary>
    public string Describe() => Sudo switch
    {
        SudoMode.None => User,
        SudoMode.NoPassword => Localizer.F("Error.Ssh.PrivilegeSudoNoPassword", ("user", User)),
        _ => Localizer.F("Error.Ssh.PrivilegeSudoWithPassword", ("user", User)),
    };
}
