using System;
using System.ComponentModel;
using System.Text.Json.Serialization;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Mvvm;
using DoubleHop.Core.Security;

namespace DoubleHop.Core.Models;

/// <summary>Параметры SSH-доступа к узлу.</summary>
/// <remarks>
/// <para>
/// Пароли живут в двух видах: в памяти — обычная строка (<see cref="Password"/>), в файле
/// проекта — закрытый пейлоад от провайдера платформы (<see cref="PasswordPayload"/>).
/// Провайдера подставляет приложение (<see cref="SecretBox"/>): DPAPI на Windows,
/// Keychain/Keystore на мобильных.
/// </para>
/// <para>
/// <b>Пейлоад сохраняется как есть, пока пароль не изменили.</b> Это важно для переносимого
/// проекта: файл, закрытый на другом устройстве, при загрузке здесь не раскрывается — но и не
/// затирается при сохранении. Иначе простое открытие проекта на телефоне и «Сохранить»
/// уничтожило бы секрет на настольной машине.
/// </para>
/// <para>
/// Проекты старого формата, где пароль лежал открытым текстом, читаются и сразу перезакрываются
/// текущим провайдером — миграция происходит сама, отдельного шага не нужно.
/// </para>
/// </remarks>
[Description(Descriptions.Types.Ssh)]
public sealed class SshAccess: ObservableObject
{
    private readonly SecretSlot _password = new();
    private readonly SecretSlot _rootPassword = new();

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

    /// <summary>Закрытый пейлоад пароля — ровно то, что лежит в файле проекта.</summary>
    /// <remarks>
    /// Поле отдельное, а не само <see cref="Password"/>: пейлоад нельзя терять. Меняется он
    /// только когда пароль правят (или когда открытый пароль старого формата перезакрывается).
    /// </remarks>
    [JsonPropertyName("Password")]
    public string PasswordPayload
    {
        get => _password.Payload;
        set
        {
            if (_password.Load(value))
                OnPasswordChanged();
        }
    }

    /// <summary>Пароль (или парольная фраза приватного ключа).</summary>
    [JsonIgnore]
    [DisplayName("Model.Ssh.Password.Title")]
    [Description(Descriptions.Ssh.Password)]
    public string Password
    {
        get => _password.Plain;
        set
        {
            _password.Assign(value);
            OnPasswordChanged();
        }
    }

    /// <summary>
    /// Сохранённый пароль закрыт провайдером другой платформы и здесь не раскрывается.
    /// </summary>
    /// <remarks>
    /// Признак для интерфейса: показать «введите пароль заново» вместо непонятного отказа
    /// входа по SSH. <see cref="Password"/> в этом случае пуст, а пейлоад в файле цел.
    /// </remarks>
    [JsonIgnore]
    public bool IsPasswordUnavailable => _password.Unavailable;

    /// <summary>Закрытый пейлоад пароля root — то, что лежит в файле проекта.</summary>
    [JsonPropertyName("RootPassword")]
    public string RootPasswordPayload
    {
        get => _rootPassword.Payload;
        set
        {
            if (_rootPassword.Load(value))
                OnRootPasswordChanged();
        }
    }

    /// <summary>
    /// Пароль root для sudo: нужен только там, где sudo спрашивает пароль root, а не
    /// пользователя (в sudoers включён <c>Defaults rootpw</c>).
    /// </summary>
    [JsonIgnore]
    [DisplayName("Model.Ssh.RootPassword.Title")]
    [Description(Descriptions.Ssh.RootPassword)]
    public string RootPassword
    {
        get => _rootPassword.Plain;
        set
        {
            _rootPassword.Assign(value);
            OnRootPasswordChanged();
        }
    }

    /// <summary>Сохранённый пароль root недоступен на этом устройстве.</summary>
    [JsonIgnore]
    public bool IsRootPasswordUnavailable => _rootPassword.Unavailable;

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

    private void OnPasswordChanged()
    {
        OnPropertyChanged(nameof(Password));
        OnPropertyChanged(nameof(PasswordPayload));
        OnPropertyChanged(nameof(IsPasswordUnavailable));
        OnPropertyChanged(nameof(SudoPassword));
    }

    private void OnRootPasswordChanged()
    {
        OnPropertyChanged(nameof(RootPassword));
        OnPropertyChanged(nameof(RootPasswordPayload));
        OnPropertyChanged(nameof(IsRootPasswordUnavailable));
        OnPropertyChanged(nameof(SudoPassword));
    }

    /// <summary>Пара «пейлоад в файле — значение в памяти» для одного секретного поля.</summary>
    /// <remarks>
    /// Раскрытие делается сразу при загрузке, а не по требованию: интерфейс читает
    /// <c>IsPasswordUnavailable</c> для видимости предупреждения и не должен зависеть от того,
    /// успел ли кто-то до него прочитать сам пароль.
    /// </remarks>
    private sealed class SecretSlot
    {
        /// <summary>Пейлоад из файла проекта; непустой даже если секрет здесь не раскрылся.</summary>
        public string Payload { get; private set; } = "";

        /// <summary>Раскрытое значение; пусто, если раскрыть не удалось.</summary>
        public string Plain { get; private set; } = "";

        /// <summary>Пейлоад закрыт другой платформой и здесь не раскрывается.</summary>
        public bool Unavailable { get; private set; }

        /// <summary>Загружает пейлоад из файла; <c>false</c> — значение не изменилось.</summary>
        public bool Load(string? payload)
        {
            var value = payload ?? "";
            if (string.Equals(value, Payload, StringComparison.Ordinal))
                return false;

            Payload = value;
            Plain = "";
            Unavailable = false;

            if (Payload.Length == 0)
                return true;

            if (!SecretBox.TryUnprotect(Payload, out var plain))
            {
                // Секрет с другого устройства: пейлоад оставляем как есть, чтобы не потерять его
                // при сохранении, а интерфейсу говорим «введите пароль заново».
                Unavailable = true;
                return true;
            }

            Plain = plain;

            // Открытый пароль из файла старого формата перезакрываем сразу: иначе он
            // остался бы в файле открытым до тех пор, пока его не перепечатают руками.
            if (!SecretBox.IsProtected(Payload))
                Payload = SecretBox.Protect(Plain);

            return true;
        }

        /// <summary>Задаёт значение из интерфейса: пейлоад пересобирается текущим провайдером.</summary>
        public void Assign(string? plain)
        {
            Plain = plain ?? "";
            Unavailable = false;
            Payload = SecretBox.Protect(Plain);
        }
    }
}
