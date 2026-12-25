using System.ComponentModel;
using System.Text.Json.Serialization;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Monitoring;

namespace DoubleHop.Core.Models;

/// <summary>Узел VPS: как к нему подключаться и как он смотрит в интернет.</summary>
[Description(Descriptions.Types.Vps)]
public class VpsViewModels: AbstractProtocolViewModels, IServiceRoute
{
    public override ProtocolType Protocol => ProtocolType.Vps;

    /// <summary>
    /// Последняя измеренная загрузка узла; <c>null</c> — ещё не измерялась.
    /// </summary>
    /// <remarks>
    /// Это состояние сеанса, а не данные проекта: в файл не сохраняется, потому что после
    /// перезапуска оно уже неверно. Заполняется опросом узлов, когда он включён в настройках.
    /// </remarks>
    [JsonIgnore]
    public NodeResources? Resources { get; set => SetProperty(ref field, value); }

    /// <summary>Публичный адрес (IP или DDNS): на него смотрят клиенты (A) или промежуточный узел (B).</summary>
    [DisplayName("Model.Vps.PublicAddress.Title")]
    [Description(Descriptions.Vps.PublicAddress)]
    public string PublicAddress { get; set => SetProperty(ref field, value); }  = "";

    public SshAccess Ssh { get; set => SetProperty(ref field, value); }  = new();

    /// <summary>
    /// Адрес, по которому к узлу обращаются снаружи: SSH-адрес, если задан, иначе публичный.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Правило одно на весь проект: подключение по SSH, ссылки для клиентов и проверка
    /// доступности идут по одному и тому же адресу. Пока это правило было записано в трёх
    /// местах (здесь, в <c>SshEndpoint</c> и в шаринге), любая правка одного из них
    /// расходилась с двумя другими.
    /// </para>
    /// <para>
    /// Пустая строка — адрес не задан: подключаться некуда. Это не ошибка самого свойства,
    /// а повод для проверки конфигурации сказать об этом словами.
    /// </para>
    /// </remarks>
    [JsonIgnore]
    [DisplayName("Model.Vps.ClientAddress.Title")]
    [Description(Descriptions.Vps.ClientAddress)]
    public string ClientAddress
    {
        get
        {
            var ssh = Ssh?.Host?.Trim();

            return string.IsNullOrWhiteSpace(ssh) ? PublicAddress?.Trim() ?? "" : ssh;
        }
    }

    public VpsViewModels()
    {
        PropertyChanged += (_, e) =>
        {
            // Адрес подключения — производное от двух полей, поэтому привязка обновится
            // только по событию со своим именем.
            if (e.PropertyName is nameof(PublicAddress))
                OnPropertyChanged(nameof(ClientAddress));

            // SshAccess можно заменить целиком: перевешиваем подписку на новый экземпляр
            // и сообщаем об изменении адреса — он зависит от хоста внутри этого объекта,
            // а прямой биндинг к ClientAddress иначе остался бы со старым значением.
            if (e.PropertyName is nameof(Ssh))
            {
                WatchSsh(Ssh);
                OnPropertyChanged(nameof(ClientAddress));
            }
        };

        WatchSsh(Ssh);
    }

    /// <summary>За каким <see cref="SshAccess"/> уже следим: от его хоста зависит адрес.</summary>
    private SshAccess? _watchedSsh;

    /// <summary>
    /// Перевешивает подписку на актуальный <see cref="SshAccess"/>; null — просто отписываемся.
    /// </summary>
    /// <remarks>
    /// Параметр допускает null: <see cref="Ssh"/> можно заменить и пустым значением, а падать
    /// из-за этого на подписке незачем — адрес тогда берётся из публичного.
    /// </remarks>
    private void WatchSsh(SshAccess? ssh)
    {
        if (ReferenceEquals(_watchedSsh, ssh))
            return;

        if (_watchedSsh is not null)
            _watchedSsh.PropertyChanged -= OnSshChanged;

        _watchedSsh = ssh;

        if (ssh is not null)
            ssh.PropertyChanged += OnSshChanged;
    }

    private void OnSshChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SshAccess.Host))
            OnPropertyChanged(nameof(ClientAddress));
    }
}
