using System;
using System.ComponentModel;
using System.Text.Json.Serialization;
using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Enums;

namespace DoubleHop.Core2.Models;

/// <summary>Туннель между двумя узлами: A принимает трафик, B выпускает его в интернет.</summary>
[Description(Descriptions.Types.Tunnel)]
public class TunnelViewModels: AbstractProtocolViewModels, IServiceRoute
{
    public override ProtocolType Protocol => ProtocolType.Tunnel;
    
    [DisplayName("Конфигурация протокола Amnezia")]
    [Description(Descriptions.AwgService.AmneziaConfig)]
    public AmneziaConfigViewModels AmneziaConfig { get; set => SetProperty(ref field, value); } = new ();
    
    [DisplayName("Порт туннеля")]
    [Description(Descriptions.Tunnel.ListenPort)]
    public ushort ListenPort { get; set => SetProperty(ref field, value); } = Consts.Network.TunnelPort;
    
    [DisplayName("Сторона A")]
    [Description(Descriptions.Tunnel.Peers)]
    public PeerViewModels PeerA { get; init; } = new();

    [DisplayName("Сторона B")]
    [Description(Descriptions.Tunnel.Peers)]
    public PeerViewModels PeerB { get; init; } = new();
        
    [DisplayName("Vps A")]
    [Description(Descriptions.Tunnel.VpsA)]
    [JsonIgnore]
    public VpsViewModels? VpsA { get; set => SetProperty(ref field, value); }
    
    [DisplayName("Vps B")]
    [Description(Descriptions.Tunnel.VpsB)]
    [JsonIgnore]
    public VpsViewModels? VpsB { get; set => SetProperty(ref field, value); }
    
    [JsonInclude]
    public Guid? VpsAId { get; protected set; }

    [JsonInclude]
    public Guid? VpsBId { get; protected set; }

    public TunnelViewModels() 
    {
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(VpsA)) VpsAId = VpsA?.Id;
            if (e.PropertyName == nameof(VpsB)) VpsBId = VpsB?.Id;
        };
    }
}
