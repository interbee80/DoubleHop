namespace DoubleHop.Core2.Models.Sharing;

/// <summary>Подключение в виде файла конфигурации.</summary>
/// <param name="Title">Заголовок варианта в окне.</param>
/// <param name="Payload">Содержимое файла.</param>
/// <param name="FileName">Имя, под которым сохранять файл.</param>
public sealed record ConfigShare(string Title, string Payload, string FileName) : IShare
{
    public ShareKind Kind => ShareKind.Config;

    string? IShare.FileName => FileName;
}
