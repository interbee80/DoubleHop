namespace DoubleHop.Core2.Models.Sharing;

/// <summary>Подключение в виде QR-кода: телефон сканирует его камерой.</summary>
/// <param name="Title">Заголовок варианта в окне.</param>
/// <param name="Payload">Данные, которые кодируются в QR: конфиг или ссылка.</param>
/// <remarks>
/// Матрицу QR-кода строит приложение, а не модель: кодирование — это представление,
/// и тащить графику в модель незачем. Заодно окно само решает, чем рисовать матрицу.
/// </remarks>
public sealed record QrCodeShare(string Title, string Payload) : IShare
{
    public ShareKind Kind => ShareKind.QrCode;

    public string? FileName => null;
}
