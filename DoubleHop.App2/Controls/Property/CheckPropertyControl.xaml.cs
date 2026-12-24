using System.Windows.Controls;
using System.Windows.Data;

namespace DoubleHop.App2.Controls.Property;

/// <summary>
/// Строка формы свойств для bool: подпись + флажок.
/// Общая часть (свойства и подпись/пояснение) — в <see cref="AbstractPropertyControl"/>.
/// </summary>
public partial class CheckPropertyControl : AbstractPropertyControl
{
    public CheckPropertyControl()
    {
        InitializeComponent();
        Rebuild();
    }

    protected override TextBlock TitleElement => Title;

    protected override TextBlock HintElement => Hint;

    /// <summary>Флажок пишет в модель напрямую; в режиме чтения биндинг становится OneWay.</summary>
    protected override void RebuildEditor()
    {
        Value.IsEnabled = !IsReadOnly;

        if (string.IsNullOrWhiteSpace(Property))
        {
            Value.ClearValue(CheckBox.IsCheckedProperty);
            return;
        }

        Value.SetBinding(CheckBox.IsCheckedProperty, new Binding(Property)
        {
            Mode = IsReadOnly ? BindingMode.OneWay : BindingMode.TwoWay,
        });
    }
}
