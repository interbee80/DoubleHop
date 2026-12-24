using System.Runtime.Serialization;

namespace DoubleHop.Core2.Enums;

public enum ProtocolType
{
    [EnumMember(Value ="Telegram MTProto")]
    MtProto,
    [EnumMember(Value ="Telegram WebProxy")]
    WebProxy,
    [EnumMember(Value ="V-LESS")]
    VLess,
    [EnumMember(Value ="Amnezia WG")]
    AmneziaWg,
    [EnumMember(Value ="SOCK 5")]
    Sock5,
    [EnumMember(Value ="Tunnel")]
    Tunnel,
    [EnumMember(Value ="VPS")]
    Vps,
    [EnumMember(Value ="Peer")]
    Peer
}
