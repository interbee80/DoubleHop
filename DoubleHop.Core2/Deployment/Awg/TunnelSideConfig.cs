namespace DoubleHop.Core2.Deployment.Awg;

/// <summary>Готовый конфиг одной стороны: что положить и куда.</summary>
/// <param name="Side">Сторона туннеля.</param>
/// <param name="Path">Путь файла на узле.</param>
/// <param name="Content">Содержимое в формате awg-quick.</param>
/// <param name="Hash">SHA-256 содержимого: по нему видно, надо ли перезаливать файл.</param>
public sealed record TunnelSideConfig(TunnelSide Side, string Path, string Content, string Hash);
