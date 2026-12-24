namespace DoubleHop.Core2.Deployment.Awg;

/// <summary>План туннеля: два конфига и порт сервера.</summary>
/// <param name="Interface">Имя интерфейса (awg0).</param>
/// <param name="Directory">Каталог интерфейса на узле: в нём лежит файл конфига.</param>
/// <param name="ListenPort">UDP-порт, который слушает сторона B.</param>
/// <param name="SideA">Конфиг клиента (A).</param>
/// <param name="SideB">Конфиг сервера (B).</param>
public sealed record TunnelConfigPlan(
    string Interface,
    string Directory,
    ushort ListenPort,
    TunnelSideConfig SideA,
    TunnelSideConfig SideB)
{
    /// <summary>Конфиг нужной стороны.</summary>
    public TunnelSideConfig this[TunnelSide side] => side == TunnelSide.A ? SideA : SideB;
}
