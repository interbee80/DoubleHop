using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Net;
using System.Text.Json.Serialization;
using System.Threading;
using System.Windows.Input;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Heplers;
using DoubleHop.Core.Mvvm;
using DoubleHop.Core.Security;

namespace DoubleHop.Core.Models.Services;

[Description(Descriptions.Types.AmneziaWg)]
public class AmneziaAwgServiceViewModels: AbstractServiceViewModels
{
    public override ProtocolType Protocol => ProtocolType.AmneziaWg;

    [DisplayName("Model.AwgService.Peer.Title")]
    [Description(Descriptions.AwgService.Peer)]
    public PeerViewModels Peer { get; set => SetProperty(ref field, value); } = new();
    
    [DisplayName("Model.AwgService.AmneziaConfig.Title")]
    [Description(Descriptions.AwgService.AmneziaConfig)]
    public AmneziaConfigViewModels AmneziaConfig { get; set => SetProperty(ref field, value); } = new ();
    
    [DisplayName("DNS")]
    [Description(Descriptions.AwgService.Dns)]
    public string Dns { get; set => SetProperty(ref field, value); } = "1.1.1.1";

    /// <summary>
    /// Общий ключ пира (PresharedKey): необязательный, но включённый по умолчанию в Amnezia.
    /// </summary>
    /// <remarks>
    /// <para>
    /// PSK — дополнительный слой к паре X25519: он есть в шаблоне оригинала
    /// (<c>awg/template.conf</c>) и в клиенте Amnezia, поэтому без него конфиг расходится
    /// с тем, что человек видит в оригинале.
    /// </para>
    /// <para>
    /// Пустое значение означает «без PSK»: у уже развёрнутых сервисов ключа в модели нет,
    /// и подставлять туда случайное значение значило бы сломать выданные конфиги. Ключ
    /// добавляется осознанно — кнопкой в карточке, и тогда он попадает и в серверный конфиг,
    /// и в клиентский.
    /// </para>
    /// </remarks>
    [DisplayName("PresharedKey")]
    [Description(Descriptions.AwgService.PresharedKey)]
    public string PresharedKey { get; set => SetProperty(ref field, value); } = "";

    [JsonIgnore]
    public ICommand GeneratePresharedKey => new RelayCommand(() => PresharedKey = SecretGen.Key());

    [DisplayName("Model.AwgService.Peers.Title")]
    [Description(Descriptions.AwgService.Peers)]
    public ObservableCollection<PeerViewModels> Peers { get; init; } = [];
   
    [JsonIgnore]
    public ICommand AddPeer => new RelayCommand(GeneratePeer);

    public string GetFreeAddress()
    {
        if (!IpAllocator.TryParseCidr(Peer.Address, 
                out IPAddress ip,
                out int prefix) || 
            !IpAllocator.TryGetNetworkAddress(ip, prefix, out var network))
            return string.Empty;
        
        var occupieds = new HashSet<IPAddress>([ip]);
        foreach (var peer in Peers)
            if (IpAllocator.TryParseCidr(peer.Address,
                    out IPAddress ipP,
                    out _))
                occupieds.Add(ipP);

        var freeIp = IpAllocator.GetFreeIp(network, prefix, occupieds);

        return freeIp != null ? $"{freeIp}/{prefix}" : string.Empty;
    }
    
    private void GeneratePeer()
    {
        var peer = new PeerViewModels
        {
            Address = GetFreeAddress(),
            Parent = Parent
        };
        peer.GenerateKey();
        Peers.Add(peer);
    }
    
    /// <summary>
    /// Имя контейнера — из имени интерфейса: сервис всё равно поднимается на нём,
    /// а интерфейс у каждого сервиса свой (awg1, awg2…).
    /// </summary>
    public override string ContainerName =>
        string.IsNullOrWhiteSpace(AmneziaConfig.Interface)
            ? base.ContainerName
            : Consts.Markers.ServiceContainer(Protocol, AmneziaConfig.Interface);

    public AmneziaAwgServiceViewModels()
    {
        WatchInterface(AmneziaConfig);

        PropertyChanged += (_, e) =>
        {
            // Конфигурация может быть заменена целиком — тогда следим за новой.
            if (e.PropertyName == nameof(AmneziaConfig))
                WatchInterface(AmneziaConfig);
        };
    }
    
    /// <summary>За каким конфигом уже следим: имя контейнера зависит от его интерфейса.</summary>
    private AmneziaConfigViewModels? _watched;

    /// <summary>
    /// Имя контейнера выводится из интерфейса, поэтому карточка должна узнать о его смене:
    /// привязка обновляется только по событию с именем свойства.
    /// </summary>
    private void WatchInterface(AmneziaConfigViewModels? config)
    {
        if (ReferenceEquals(_watched, config))
            return;

        if (_watched is not null)
            _watched.PropertyChanged -= OnConfigChanged;

        _watched = config;

        if (config is not null)
            config.PropertyChanged += OnConfigChanged;
    }

    private void OnConfigChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AmneziaConfigViewModels.Interface))
            OnPropertyChanged(nameof(ContainerName));
    }
}
