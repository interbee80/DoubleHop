using System;
using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows.Input;
using DoubleHop.Core2.Enums;
using DoubleHop.Core2.Models.Services;
using DoubleHop.Core2.Mvvm;
using DoubleHop.Core2.Security;

namespace DoubleHop.Core2.Models;

/// <summary>Сторона туннеля: адрес в сети туннеля и пара ключей.</summary>
[Description(Descriptions.Types.Peer)]
public class PeerViewModels: AbstractProtocolViewModels
{
    public override ProtocolType Protocol => ProtocolType.Peer;
    
    [DisplayName("Адрес пира")]
    [Description(Descriptions.Peer.Address)]
    public string Address { get; set => SetProperty(ref field, value); } = "";
    
    [DisplayName("Приватный ключ")]
    [Description(Descriptions.Peer.PrivateKey)]
    public string PrivateKey { get; set => SetProperty(ref field, value); }

    [DisplayName("Публичный ключ")]
    [Description(Descriptions.Peer.PublicKey)]
    [JsonIgnore]
    public string PublicKey { get; private set => SetProperty(ref field, value); }
    
    public string GenerateKey() =>
        PrivateKey = Convert.ToBase64String(X25519.GeneratePrivateKey());
    
    private string RefreshPublicKey() => 
        PublicKey = Convert.ToBase64String( X25519.PublicFromPrivate(Convert.FromBase64String(PrivateKey)));

    [JsonIgnore]
    public ICommand GenerateServerKey => new RelayCommand(() => GenerateKey());

    public PeerViewModels()
    {
        PrivateKey = GenerateKey();
        PublicKey = RefreshPublicKey();
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PrivateKey))
                RefreshPublicKey();
        };
    }

    /// <summary>
    /// Пир удаляется из списка своего сервиса, а не из узлов схемы: он не самостоятельный
    /// элемент, а часть <see cref="AmneziaAwgServiceViewModels.Peers"/>.
    /// </summary>
    /// <remarks>
    /// У сервиса два вида пиров: собственный <see cref="AmneziaAwgServiceViewModels.Peer"/>
    /// (сторона сервиса) и клиенты в <see cref="AmneziaAwgServiceViewModels.Peers"/>.
    /// Удаляют только клиентов, поэтому ищем владельца по списку.
    /// </remarks>
    protected override void Detach(ProjectViewModel parent)
    {
        foreach (var node in parent.AllNodes)
        {
            if (node is AmneziaAwgServiceViewModels service && service.Peers.Remove(this))
                return;
        }

        // Владельца не нашли — элемент существовал сам по себе (например загружен отдельно).
        parent.AllNodes.Remove(this);
    }
}
