using System;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>Как разворачивать Telegram WebProxy (tproxy) на узле B.</summary>
/// <remarks>
/// <para>
/// Образ публикуется Amnezia, поэтому его только скачиваем: свой <c>start.sh</c> монтируется
/// поверх файла из образа, сборка не нужна.
/// </para>
/// <para>
/// Портов здесь нет: 80 и 443 внутри контейнера не настраиваются (их слушает Caddy из образа),
/// а порт статистики <c>mtproto-proxy</c> раздаёт сборщик пайпа по узлу — он один видит все
/// прокси Telegram на узле и не даст им совпасть (см. <see cref="Consts.Network.TelegramStatsPortBase"/>).
/// </para>
/// </remarks>
public sealed record TproxyStepOptions
{
    /// <summary>Корень каталогов сервисов веб-прокси на узле.</summary>
    public string DirectoryRoot { get; init; } = Consts.Paths.WebProxy;

    /// <summary>Образ Amnezia: mtproto-proxy, tproxy-server и Caddy.</summary>
    public string Image { get; init; } = Consts.Images.Tproxy;

    /// <summary>Таймаут скачивания образа.</summary>
    public TimeSpan PullTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Таймаут мелких docker-команд и записи файлов.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromMinutes(2);
}
