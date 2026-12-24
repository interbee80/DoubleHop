using DoubleHop.Core2.Models;

namespace DoubleHop.Core2.Deployment.Telegram;

/// <summary>
/// Откуда взять внешние ключи Telegram: рабочая машина или один из узлов проекта.
/// </summary>
/// <remarks>
/// <para>
/// Источники перебираются по порядку, и первый удачный забирает дело: ключи — это два
/// файла с core.telegram.org, и безразлично, чья сеть до них дотянулась. Обычно дотягивается
/// рабочая машина — тогда узлы не трогаются вообще; если нет, годится узел B (он и так ходит
/// в интернет), а последним — узел A.
/// </para>
/// <para>
/// Узел в источнике может быть и не тем, где живёт прокси: значение всё равно уходит в пайп,
/// а файлы на нужный узел пишет уже шаг сервиса.
/// </para>
/// </remarks>
public sealed record TelegramKeysSource
{
    private TelegramKeysSource(VpsViewModels? node) => Node = node;

    /// <summary>Узел проекта; null — рабочая машина.</summary>
    public VpsViewModels? Node { get; }

    /// <summary>Ключи качаются здесь, на Windows: SSH не нужен.</summary>
    public bool IsLocal => Node is null;

    /// <summary>Название источника для карточки шага и сообщений об ошибках.</summary>
    public string Title => Node is null ? "рабочая машина" : $"узел «{Node.Title}»";

    /// <summary>Рабочая машина: первая попытка, самая быстрая и без SSH.</summary>
    public static TelegramKeysSource Local() => new((VpsViewModels?)null);

    /// <summary>Узел проекта: качаем там и забираем по SSH.</summary>
    public static TelegramKeysSource FromNode(VpsViewModels node) => new(node);
}
