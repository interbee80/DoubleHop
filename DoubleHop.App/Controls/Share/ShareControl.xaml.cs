using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DoubleHop.Core.Models.Sharing;
using Microsoft.Win32;
using DoubleHop.Core.Localization;

namespace DoubleHop.App.Controls.Share;

/// <summary>
/// Карточка одного варианта шаринга: файл конфига, ссылка или QR-код.
/// </summary>
/// <remarks>
/// <para>
/// Сам вид выбирается шаблоном (<c>Themes/ShareControlsTemplates.xaml</c>) по типу данных,
/// как у карточек схемы: контрол не знает, что внутри, и не разрастается при добавлении
/// нового вида шаринга.
/// </para>
/// <para>
/// Действия — стандартные команды WPF (<c>Copy</c>, <c>Save</c>, <c>Open</c>): кнопки
/// в шаблонах ничего не вычисляют и работают с тем же <see cref="IShare"/>, что и текст на
/// карточке.
/// </para>
/// </remarks>
public partial class ShareControl : UserControl
{
    public ShareControl()
    {
        InitializeComponent();

        var merged = new ResourceDictionary
        {
            // Абсолютный pack-URI: относительный ищется в сборке точки входа и ломается,
            // если контрол открыть не из приложения.
            Source = new Uri("pack://application:,,,/DoubleHop2;component/Themes/ShareControlsTemplates.xaml")
        };

        Resources.MergedDictionaries.Add(merged);
    }

    /// <summary>Вариант шаринга на карточке.</summary>
    private IShare? Share => DataContext as IShare;

    private void OnCanCopy(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = Share is { Payload.Length: > 0 };

    private void OnCopy(object sender, ExecutedRoutedEventArgs e)
    {
        if (Share is not { Payload.Length: > 0 } share)
            return;

        Clipboard.SetText(share.Payload);
        e.Handled = true;
    }

    private void OnCanSave(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = Share is { FileName.Length: > 0 };

    private void OnSave(object sender, ExecutedRoutedEventArgs e)
    {
        if (Share is not { FileName: { Length: > 0 } fileName } share)
            return;

        var dialog = new SaveFileDialog
        {
            FileName = fileName,
            Filter = Localizer.T("Share.Save.Filter"),
            Title = Localizer.T("Share.Save.Title"),
        };

        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
            return;

        File.WriteAllText(dialog.FileName, share.Payload);
        e.Handled = true;
    }

    private void OnCanOpen(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = Share is LinkShare { Payload.Length: > 0 };

    private void OnOpen(object sender, ExecutedRoutedEventArgs e)
    {
        if (Share is not LinkShare { Payload.Length: > 0 } share)
            return;

        try
        {
            // Ссылка вида tg://proxy открывается клиентом; Process.Start с ShellExecute
            // передаёт её системе как есть.
            Process.Start(new ProcessStartInfo(share.Payload) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                Localizer.F("Share.Link.OpenFailed", ("message", exception.Message)),
                Localizer.T("Share.Link.Title"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        e.Handled = true;
    }
}
