using System.ComponentModel;
using System.Text.Json.Serialization;
using DoubleHop.Core2.Enums;
using DoubleHop.Core2.Mvvm;
using DoubleHop.Core2.Security;

namespace DoubleHop.Core2.Models;

/// <summary>Параметры SSH-доступа к узлу. Пароль хранится как DPAPI-блоб.</summary>
[Description(Descriptions.Types.Ssh)]
public sealed class SshAccess: ObservableObject
{
    /// <summary>Адрес SSH. Если пусто — берётся PublicAddress узла.</summary>
    [DisplayName("SSH-адрес")]
    [Description(Descriptions.Ssh.Host)]
    public string Host { get; set => SetProperty(ref field, value); } = "";

    [DisplayName("Порт SSH")]
    [Description(Descriptions.Ssh.Port)]
    public ushort Port { get; set => SetProperty(ref field, value); } = 22;

    [DisplayName("Пользователь SSH")]
    [Description(Descriptions.Ssh.User)]
    public string User { get; set => SetProperty(ref field, value); } = "root";

    [DisplayName("Способ входа")]
    [Description(Descriptions.Ssh.AuthMethod)]
    public SshAuthMethod AuthMethod { get; set => SetProperty(ref field, value); } = SshAuthMethod.Password;

    /// <summary>Путь к приватному ключу (OpenSSH/PuTTY .ppk).</summary>
    [DisplayName("Путь к приватному ключу")]
    [Description(Descriptions.Ssh.PrivateKeyPath)]
    public string PrivateKeyPath { get; set => SetProperty(ref field, value); } = "";

    /// <summary>Пароль (или парольная фраза ключа), зашифрованный DPAPI.</summary>
    [DisplayName("Пароль")]
    [Description(Descriptions.Ssh.Password)]
    public string Password { get; set => SetProperty(ref field, value); } = "";

    /// <summary>
    /// Пароль root для sudo: нужен только там, где sudo спрашивает пароль root, а не
    /// пользователя (в sudoers включён <c>Defaults rootpw</c>).
    /// </summary>
    [DisplayName("Пароль root")]
    [Description(Descriptions.Ssh.RootPassword)]
    public string RootPassword { get; set => SetProperty(ref field, value); } = "";

    /// <summary>Пиннинг host key: SHA256:... полученный при первом подключении.</summary>
    [DisplayName("Отпечаток host key")]
    [Description(Descriptions.Ssh.HostKeyFingerprint)]
    public string HostKeyFingerprint { get; set => SetProperty(ref field, value); } = "";

    /// <summary>Не проверять host key (для лабораторных стендов).</summary>
    [DisplayName("Не проверять host key")]
    [Description(Descriptions.Ssh.AllowUnknownHostKey)]
    public bool AllowUnknownHostKey { get; set => SetProperty(ref field, value); }

    /// <summary>
    /// Пароль, который отправляется в sudo: пароль root, если он задан, иначе пароль SSH.
    /// </summary>
    /// <remarks>
    /// На большинстве узлов это один и тот же пароль, поэтому поле root необязательное:
    /// отдельное значение нужно только там, где в sudoers включён <c>Defaults rootpw</c>.
    /// </remarks>
    [JsonIgnore]
    public string SudoPassword => string.IsNullOrEmpty(RootPassword) ? Password : RootPassword;
}
