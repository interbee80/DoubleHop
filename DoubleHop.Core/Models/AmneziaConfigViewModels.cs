using System;
using System.ComponentModel;
using DoubleHop.Core.Mvvm;

namespace DoubleHop.Core.Models;

/// <summary>
/// Параметры протокола AmneziaWG: имя интерфейса, MTU и обфускация.
/// </summary>
/// <remarks>
/// <para>
/// Обфускация — то, чем AmneziaWG отличается от WireGuard: он не даёт опознать трафик по
/// характерным сигнатурам пакетов. Значения <c>Jc</c>, <c>Jmin</c>, <c>Jmax</c>, <c>S1–S4</c>
/// и <c>H1–H4</c> должны совпадать на обеих сторонах, иначе соединение не установится.
/// </para>
/// <para>
/// Подсказки к полям повторяют терминологию клиента Amnezia: там те же поля называются так же,
/// и человеку, который уже настраивал AmneziaWG руками, они читаются знакомо.
/// </para>
/// </remarks>
[Description(Descriptions.Types.AmneziaConfig)]
public class AmneziaConfigViewModels: ObservableObject
{
    [DisplayName("Model.Amnezia.Interface.Title")]
    [Description(Descriptions.Amnezia.Interface)]
    public string Interface { get; set => SetProperty(ref field, value); } = "awg0";
    
    [DisplayName("MTU")]
    [Description(Descriptions.Amnezia.Mtu)]
    public ushort Mtu { get; set => SetProperty(ref field, value); } = 1420;
    
    [DisplayName("Jc")]
    [Description(Descriptions.Amnezia.Jc)]
    public ushort Jc { get; set => SetProperty(ref field, value); } = 5;

    [DisplayName("Jmin")]
    [Description(Descriptions.Amnezia.Jmin)]
    public ushort Jmin { get; set => SetProperty(ref field, value); } = (ushort)Random.Shared.Next(0,50);

    [DisplayName("Jmax")]
    [Description(Descriptions.Amnezia.Jmax)]
    public ushort Jmax { get; set => SetProperty(ref field, value); } = (ushort)Random.Shared.Next(100,1000);

    [DisplayName("S1")]
    [Description(Descriptions.Amnezia.S1)]
    public ushort S1 { get; set => SetProperty(ref field, value); } = (ushort)Random.Shared.Next(5,50);

    [DisplayName("S2")]
    [Description(Descriptions.Amnezia.S2)]
    public ushort S2 { get; set => SetProperty(ref field, value); } = (ushort)Random.Shared.Next(5,50);

    [DisplayName("S3")]
    [Description(Descriptions.Amnezia.S3)]
    public ushort S3 { get; set => SetProperty(ref field, value); } = (ushort)Random.Shared.Next(1,10);

    [DisplayName("S4")]
    [Description(Descriptions.Amnezia.S4)]
    public ushort S4 { get; set => SetProperty(ref field, value); } = (ushort)Random.Shared.Next(1,10);

    [DisplayName("H1")]
    [Description(Descriptions.Amnezia.H1)]
    public uint H1 { get; set => SetProperty(ref field, value); } 
        = (uint)Random.Shared.Next(100000000,200000000);

    [DisplayName("H2")]
    [Description(Descriptions.Amnezia.H2)]
    public uint H2 { get; set => SetProperty(ref field, value); } 
        = (uint)Random.Shared.Next(300000000,400000000);

    [DisplayName("H3")]
    [Description(Descriptions.Amnezia.H3)]
    public uint H3 { get; set => SetProperty(ref field, value); } 
        = (uint)Random.Shared.Next(500000000,600000000);

    [DisplayName("H4")]
    [Description(Descriptions.Amnezia.H4)]
    public uint H4 { get; set => SetProperty(ref field, value); }
        = (uint)Random.Shared.Next(700000000,800000000);

}
