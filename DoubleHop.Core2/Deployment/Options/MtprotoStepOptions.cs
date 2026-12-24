using System;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>Как разворачивать Telegram MTProxy на узле B.</summary>
/// <remarks>
/// <para>
/// Образ публикуется Amnezia, поэтому его только скачиваем: свой <c>start.sh</c> монтируется
/// поверх файла из образа, сборка не нужна.
/// </para>
/// <para>
/// Порта статистики здесь нет: его раздаёт сборщик пайпа по узлу, начиная с
/// <see cref="Consts.Network.TelegramStatsPortBase"/>. Порт статистики слушается в сети узла,
/// поэтому у двух прокси Telegram на одном узле он обязан различаться, а видит все сервисы
/// узла сразу только сборщик пайпа.
/// </para>
/// </remarks>
public sealed record MtprotoStepOptions
{
    /// <summary>Корень каталогов MTProto-сервисов на узле.</summary>
    public string DirectoryRoot { get; init; } = Consts.Paths.MtProto;

    /// <summary>Образ Amnezia с официальным mtproto-proxy.</summary>
    public string Image { get; init; } = Consts.Images.MtProxy;

    /// <summary>Таймаут скачивания образа.</summary>
    public TimeSpan PullTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Таймаут мелких docker-команд и записи файлов.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromMinutes(2);
}
