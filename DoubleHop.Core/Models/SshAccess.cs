using System.ComponentModel;
using System.Text.Json.Serialization;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Mvvm;
using DoubleHop.Core.Security;

namespace DoubleHop.Core.Models;

/// <summary>Параметры SSH-доступа к узлу.</summary>
/// <remarks>
/// Пароли пока хранятся обычными строками: инфраструктура закрытия секретов
/// (<see cref="DoubleHop.Core.Security.SecretBox"/>, <see cref="ProtectedString"/>) готова,
/// но к этим полям ещё не подключена — подключение меняет формат файла проекта и требует
/// переноса уже сохранённых проектов.
/// </remarks>
[Description(Descriptions.Types.Ssh)]
public sealed class SshAccess: ObservableObject
{
    /// <summary>Адрес SSH. Если пусто — берётся PublicAddress узла.</summary>
    [DisplayName("Model.Ssh.Host.Title")]
    [Description(Descriptions.Ssh.Host)]
    public string Host { get; set => SetProperty(ref field, value); } = "";

    [DisplayName("Model.Ssh.Port.Title")]
    [Description(Descriptions.Ssh.Port)]
    public ushort Port { get; set => SetProperty(ref field, value); } = 22;

    [DisplayName("Model.Ssh.User.Title")]
    [Description(Descriptions.Ssh.User)]
    public string User { get; set => SetProperty(ref field, value); } = "root";

    [DisplayName("Model.Ssh.AuthMethod.Title")]
    [Description(Descriptions.Ssh.AuthMethod)]
    public SshAuthMethod AuthMethod { get; set => SetProperty(ref field, value); } = SshAuthMethod.Password;

    /// <summary>Путь к приватному ключу (OpenSSH/PuTTY .ppk).</summary>
    [DisplayName("Model.Ssh.PrivateKeyPath.Title")]
    [Description(Descriptions.Ssh.PrivateKeyPath)]
    public string PrivateKeyPath { get; set => SetProperty(ref field, value); } = "";

    /// <summary>Пароль (или парольная фраза приватного ключа).</summary>
    /// <remarks>
    /// Сейчас — открытая строка в файле проекта (см. примечание к классу). Когда поле
    /// переедет на <see cref="DoubleHop.Core.Security.ProtectedString"/>, здесь будет
    /// пейлоад вида <c>dpapi:</c> на Windows и <c>keystore:</c>/<c>keychain:</c> на мобильных.
    /// </remarks>
    [DisplayName("Model.Ssh.Password.Title")]
    [Description(Descriptions.Ssh.Password)]
    public string Password { get; set => SetProperty(ref field, value); } = "";

    /// <summary>
    /// Пароль root для sudo: нужен только там, где sudo спрашивает пароль root, а не
    /// пользователя (в sudoers включён <c>Defaults rootpw</c>).
    /// </summary>
    [DisplayName("Model.Ssh.RootPassword.Title")]
    [Description(Descriptions.Ssh.RootPassword)]
    public string RootPassword { get; set => SetProperty(ref field, value); } = "";

    /// <summary>Пиннинг host key: SHA256:... полученный при первом подключении.</summary>
    [DisplayName("Model.Ssh.HostKeyFingerprint.Title")]
    [Description(Descriptions.Ssh.HostKeyFingerprint)]
    public string HostKeyFingerprint { get; set => SetProperty(ref field, value); } = "";

    /// <summary>Не проверять host key (для лабораторных стендов).</summary>
    [DisplayName("Model.Ssh.AllowUnknownHostKey.Title")]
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
