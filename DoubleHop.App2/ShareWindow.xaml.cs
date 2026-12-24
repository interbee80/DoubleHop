using System.Windows;
using DoubleHop.App2.ViewModels;
using DoubleHop.Core2.Models.Services;

namespace DoubleHop.App2;

/// <summary>
/// Окно «Поделиться подключением»: конфиг файлом, ссылка и QR-код одного сервиса.
/// </summary>
/// <remarks>
/// Окно ничего не собирает само: варианты приходят от <c>ShareFactory</c> по модели сервиса,
/// а вид каждого определяет шаблон в <c>Themes/ShareControlsTemplates.xaml</c>. Поэтому
/// новый протокол добавляет варианты в сборщик, а окно и контрол остаются прежними.
/// </remarks>
public partial class ShareWindow : Window
{
    public ShareWindow(AbstractServiceViewModels service)
    {
        InitializeComponent();

        DataContext = new ShareViewModel(service);
    }
}
