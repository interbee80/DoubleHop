using System.Windows;
using DoubleHop.App.ViewModels;
using DoubleHop.Core.Models.Services;
using DoubleHop.App.Interop;

namespace DoubleHop.App;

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

        // Заголовок окна — в тон тёмной теме: системный светлый «отрезает» окно от содержимого.
        this.UseDarkTitleBar();

        DataContext = new ShareViewModel(service);
    }
}
