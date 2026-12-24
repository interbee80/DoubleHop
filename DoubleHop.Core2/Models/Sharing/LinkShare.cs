namespace DoubleHop.Core2.Models.Sharing;

/// <summary>Подключение в виде ссылки: её вставляют в клиент или отправляют в мессенджер.</summary>
/// <param name="Title">Заголовок варианта в окне.</param>
/// <param name="Payload">Сама ссылка.</param>
public sealed record LinkShare(string Title, string Payload) : IShare
{
    public ShareKind Kind => ShareKind.Link;

    public string? FileName => null;
}
