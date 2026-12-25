using System.Windows;
using System.Windows.Controls;
using DoubleHop.Core.Localization;

namespace DoubleHop.App.Controls.Share;

/// <summary>
/// Картинка QR-кода для готового текста: конфига или ссылки.
/// </summary>
/// <remarks>
/// Контрол, а не конвертер: у конвертера нет места, где сказать словами «код не построился»,
/// а пустая рамка в окне шаринга выглядит как ошибка приложения.
/// </remarks>
public partial class QrCodeView : UserControl
{
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(
            nameof(Text),
            typeof(string),
            typeof(QrCodeView),
            new PropertyMetadata(null, OnTextChanged));

    public QrCodeView()
    {
        InitializeComponent();
        Render();
    }

    /// <summary>Что закодировать в QR.</summary>
    public string? Text
    {
        get => (string?)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((QrCodeView)d).Render();

    /// <summary>Перестраивает картинку: либо код, либо внятное объяснение, почему его нет.</summary>
    private void Render()
    {
        var text = Text;

        if (string.IsNullOrWhiteSpace(text))
        {
            Show(null, Localizer.T("Dialog.Qr.Empty"));
            return;
        }

        var bitmap = QrCodeImage.Create(text);

        Show(bitmap, bitmap is null
            ? Localizer.T("Dialog.Qr.TooLong")
            : null);
    }

    private void Show(System.Windows.Media.Imaging.BitmapSource? bitmap, string? failure)
    {
        Picture.Source = bitmap;
        Picture.Visibility = bitmap is null ? Visibility.Collapsed : Visibility.Visible;

        Failure.Text = failure ?? "";
        Failure.Visibility = failure is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
