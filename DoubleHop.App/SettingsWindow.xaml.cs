using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DoubleHop.App.ViewModels;
using DoubleHop.App.Interop;


namespace DoubleHop.App;

/// <summary>
/// Окно глобальных настроек (<see cref="ConfigModel"/>).
/// </summary>
/// <remarks>
/// Биндится прямо в <see cref="ConfigModel"/> — отдельного черновика нет, поэтому строки
/// пишут в настройки сразу, а «Отмена», Esc и крестик возвращают значения из снимка,
/// снятого при открытии (<see cref="ConfigModel.Capture"/>).
/// </remarks>
public partial class SettingsWindow : Window
{
    private readonly ConfigModel _config;

    /// <summary>Значения на момент открытия: к ним возвращает «Отмена».</summary>
    private readonly ConfigModel.Snapshot _opened;

    public SettingsWindow(ConfigModel? config = null)
    {
        InitializeComponent();

        // Заголовок окна — в тон тёмной теме: системный светлый «отрезает» окно от содержимого.
        this.UseDarkTitleBar();

        _config = config ?? ConfigModel.Instance;
        _opened = _config.Capture();
        DataContext = _config;
    }

    /// <summary>«Сохранить»: закрывает окно с результатом true, значения уже в настройках.</summary>
    /// <remarks>
    /// Ввод с ошибкой не сохраняется: иначе в настройки мог бы уйти ноль (деление интервала)
    /// или мусор вместо числа. Красная рамка на строке уже объясняет, что именно не так.
    /// </remarks>
    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (HasValidationError(this))
            return;

        DialogResult = true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Окно не сохранили (Esc, крестик, «Отмена») — правки откатываем.
        if (DialogResult != true)
            _config.Restore(_opened);

        base.OnClosing(e);
    }

    /// <summary>Есть ли в окне поле с ошибкой проверки ввода.</summary>
    private static bool HasValidationError(DependencyObject root)
    {
        if (root is UIElement element && Validation.GetHasError(element))
            return true;

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
            if (HasValidationError(VisualTreeHelper.GetChild(root, index)))
                return true;

        return false;
    }
}
