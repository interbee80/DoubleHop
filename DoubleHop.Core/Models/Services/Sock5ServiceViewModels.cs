using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows.Input;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Mvvm;
using DoubleHop.Core.Security;

namespace DoubleHop.Core.Models.Services;

/// <summary>SOCKS5-прокси (3proxy) в контейнере на узле B.</summary>
/// <remarks>
/// <para>
/// Клиент подключается к узлу A с логином и паролем, дальше трафик идёт по туннелю в контейнер
/// на B и уже оттуда — в интернет. Прокси обязательно с авторизацией: открытый SOCKS5
/// в интернете находят сканеры за минуты.
/// </para>
/// <para>
/// Логин и пароль попадают в ссылку <c>socks5://</c>, поэтому генерируются из алфавита
/// без символов, которые ломают разбор ссылки (двоеточие, собака, слэш).
/// </para>
/// </remarks>
[Description(Descriptions.Types.Sock5)]
public class Sock5ServiceViewModels: PortForwardServiceViewModels
{
    public override ProtocolType Protocol => ProtocolType.Sock5;

    [DisplayName("Model.Sock5.User.Title")]
    [Description(Descriptions.Sock5.User)]
    public string User { get; set => SetProperty(ref field, value); } = SecretGen.AlphaNum(8);

    [DisplayName("Model.Sock5.Password.Title")]
    [Description(Descriptions.Sock5.Password)]
    public string Password { get; set => SetProperty(ref field, value); } = SecretGen.AlphaNum(16);

    [DisplayName("Model.Sock5.MaxConnect.Title")]
    [Description(Descriptions.Sock5.MaxConnect)]
    public ushort MaxConnect { get; set => SetProperty(ref field, value); }

    /// <summary>
    /// Ссылка для клиента: собирается из адреса узла A, порта, логина и пароля.
    /// </summary>
    /// <remarks>
    /// Не хранится в модели: адрес A и порт меняются, а копия ссылки разошлась бы с ними.
    /// </remarks>
    [JsonIgnore]
    [DisplayName("Model.Sock5.Link.Title")]
    [Description(Descriptions.Sock5.Link)]
    public string PublicLink
    {
        get
        {
            var host = EntryHost;

            return host.Length == 0 || EntryPort == 0
                   || string.IsNullOrWhiteSpace(User) || string.IsNullOrWhiteSpace(Password)
                ? ""
                : $"socks5://{User.Trim()}:{Password.Trim()}@{host}:{EntryPort}";
        }
    }


    [DisplayName("Model.Service.PublicPort.Title")]
    [Description(Descriptions.Service.PublicPort)]
    public override ushort PublicPort { get; set => SetProperty(ref field, value); } = 1080;

    [JsonIgnore]
    public ICommand GenerateCredentials => new RelayCommand(() =>
    {
        User = SecretGen.AlphaNum(8);
        Password = SecretGen.AlphaNum(16);
    });

    public Sock5ServiceViewModels()
    {

        // Ссылка вычисляемая, а её поля меняются в карточке: без явного уведомления
        // привязка продолжила бы показывать старое значение.
        PropertyChanged += (_, e) =>
        {
            // Порт в ссылке — EntryPort: в прямом режиме он равен порту контейнера, поэтому
            // уведомлять нужно и о смене размещения, и о смене порта контейнера.
            if (e.PropertyName is nameof(User) or nameof(Password) or nameof(PublicPort)
                or nameof(TargetPort) or nameof(EntryPort) or nameof(IsDirect) or nameof(ServiceRoute)
                or nameof(EntryHost))
                OnPropertyChanged(nameof(PublicLink));
        };
    }
}
