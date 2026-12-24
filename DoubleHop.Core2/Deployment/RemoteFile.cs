using DoubleHop.Core2.Deployment.Format;

namespace DoubleHop.Core2.Deployment;

/// <summary>Файл, который шаг кладёт на узел: путь, содержимое, права и нужны ли права на запуск.</summary>
/// <remarks>
/// <para>
/// Одна и та же форма у всех сервисов: конфиги, секреты, скрипты запуска. Тип общий,
/// потому что механика записи (сравнить хеш, записать, поставить права) тоже общая.
/// </para>
/// <para>
/// Содержимое нормализуется к <c>LF</c> прямо здесь (см. <see cref="LineEndings"/>): шаблоны
/// собираются <c>AppendLine</c>, а приложение работает на Windows, поэтому без нормализации
/// на узел уезжал бы <c>#!/bin/sh\r</c> — скрипт запуска, который не запускается.
/// Нормализация именно в конструкторе, а не при отправке: по этой же строке считается хеш
/// содержимого, и он должен совпадать с тем, что действительно лежит на узле.
/// </para>
/// <para>
/// <see cref="Mode"/> нужен секретам: файл, созданный с обычным umask, читает любой
/// пользователь узла, а в <c>secret</c>, <c>profiles.json</c> и ключах Telegram лежит то,
/// чем пользуется клиент. Оригинальные скрипты Amnezia ставят на них <c>chmod 600</c> —
/// здесь это то же самое, но через общий механизм записи, а не отдельной командой в шаге.
/// </para>
/// </remarks>
public sealed record RemoteFile
{
    /// <param name="Path">Абсолютный путь на узле.</param>
    /// <param name="Content">
    /// Содержимое файла; переводы строк приводятся к <c>LF</c>.
    /// </param>
    /// <param name="Executable">Нужен ли бит запуска (<c>chmod +x</c>).</param>
    /// <param name="Mode">
    /// Восьмеричные права в виде «600» — когда они важнее umask; null — не трогать права.
    /// </param>
    public RemoteFile(string Path, string Content, bool Executable = false, string? Mode = null)
    {
        this.Path = Path;
        this.Content = LineEndings.Lf(Content);
        this.Executable = Executable;
        this.Mode = Mode;
    }

    /// <summary>Абсолютный путь на узле.</summary>
    public string Path { get; }

    /// <summary>Содержимое файла в UTF-8, переводы строк — <c>LF</c>.</summary>
    public string Content { get; }

    /// <summary>Нужен ли бит запуска: скрипты запуска монтируются в контейнер готовыми.</summary>
    public bool Executable { get; }

    /// <summary>Права в восьмеричном виде; null — не трогать.</summary>
    public string? Mode { get; }
}
