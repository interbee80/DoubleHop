using System.Runtime.Serialization;

namespace DoubleHop.Core2.Enums;

public enum SecretMode
{
    [EnumMember(Value ="Plain")]
    Plain,
    [EnumMember(Value ="Fake TLS")]
    FakeTls,
    [EnumMember(Value ="Random TLS")]
    RandomTls
}