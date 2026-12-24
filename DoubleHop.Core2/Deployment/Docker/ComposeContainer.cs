using System.Collections.Generic;

namespace DoubleHop.Core2.Deployment.Docker;

/// <summary>Что за контейнер мы описываем: образ, имя, монтирования, порты и команда.</summary>
/// <remarks>
/// <para>
/// Форма одна на все контейнеры проекта: туннель, AWG-сервис, tproxy, MTProto, SOCKS5 и VLESS
/// отличаются только набором полей, а не устройством YAML. Пока каждый сборщик писал свой
/// compose, любая правка формата (например появление <c>entrypoint</c>) делалась шесть раз
/// и забывалась в одном из них.
/// </para>
/// <para>
/// Пустые наборы в файл не попадают: <c>network_mode</c> есть только там, где он нужен,
/// <c>ports</c> — только у сервисов, которые публикуют порт.
/// </para>
/// </remarks>
internal sealed record ComposeContainer
{
    /// <summary>Имя сервиса внутри compose-файла.</summary>
    public required string ServiceName { get; init; }

    /// <summary>Образ.</summary>
    public required string Image { get; init; }

    /// <summary>Имя контейнера на узле (уникальное в пределах узла).</summary>
    public required string ContainerName { get; init; }

    /// <summary>Первая строка файла; пусто — обычная шапка с именем контейнера.</summary>
    public string Comment { get; init; } = "";

    /// <summary>Политика перезапуска.</summary>
    public string Restart { get; init; } = "unless-stopped";

    /// <summary>Режим сети; <c>host</c> — когда процесс должен слушать сеть узла.</summary>
    public string? NetworkMode { get; init; }

    /// <summary>Дополнительные права: <c>NET_ADMIN</c> нужен, чтобы поднять интерфейс.</summary>
    public IReadOnlyList<string> CapAdd { get; init; } = [];

    /// <summary>Публикуемые порты в виде «8080:80/tcp».</summary>
    public IReadOnlyList<string> Ports { get; init; } = [];

    /// <summary>Монтирования в виде «каталог-на-узле:путь-в-контейнере[:ro]».</summary>
    public IReadOnlyList<string> Volumes { get; init; } = [];

    /// <summary>Точка входа: свои скрипты запуска монтируются поверх файлов из образа.</summary>
    public IReadOnlyList<string> Entrypoint { get; init; } = [];

    /// <summary>Переменные окружения в том порядке, в каком их писать.</summary>
    public IReadOnlyList<(string Key, string Value)> Environment { get; init; } = [];

    /// <summary>Журнал контейнера: драйвер и его параметры; null — настройки docker по умолчанию.</summary>
    /// <remarks>
    /// У сервисов журнал с ротацией (<see cref="ComposeLogging.Rotated"/>): процессы пишут
    /// в stdout постоянно, а журнал нужен для разбора «контейнер не поднялся».
    /// </remarks>
    public ComposeLogging? Logging { get; init; }

    /// <summary>Устройство TUN для userspace-реализации; null — не пробрасывать.</summary>
    public string? TunDevice { get; init; }

    /// <summary>Команда контейнера; передаётся как <c>["/bin/sh", "-c", …]</c>.</summary>
    public string? Command { get; init; }
}
