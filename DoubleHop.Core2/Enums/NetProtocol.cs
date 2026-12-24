namespace DoubleHop.Core2.Enums;

/// <summary>Транспорт порта: TCP или UDP.</summary>
/// <remarks>
/// Порт 443/tcp и 443/udp — разные порты: телеграм-прокси и AmneziaWG могут жить
/// на одном узле, не мешая друг другу. Поэтому конфликты считаются внутри одного транспорта.
/// </remarks>
public enum NetProtocol
{
    /// <summary>TCP.</summary>
    Tcp = 0,

    /// <summary>UDP.</summary>
    Udp = 1,
}
