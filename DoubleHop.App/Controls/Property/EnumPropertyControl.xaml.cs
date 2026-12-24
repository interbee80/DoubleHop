using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using DoubleHop.App.WpfConverters;

namespace DoubleHop.App.Controls.Property;

/// <summary>
/// Строка формы свойств для перечисления: подпись + выпадающий список.
/// Значения берутся из типа свойства DataContext (по имени <see cref="AbstractPropertyControl.Property"/>),
/// подписи элементов — из [EnumMember] через <see cref="EnumMemberConverter"/>.
/// </summary>
public partial class EnumPropertyControl : AbstractPropertyControl
{
    public EnumPropertyControl()
    {
        InitializeComponent();

        // Тип перечисления известен только по DataContext, поэтому пересобираем и на его смену.
        DataContextChanged += (_, _) => Rebuild();
        Rebuild();
    }

    protected override TextBlock TitleElement => Title;

    protected override TextBlock HintElement => Hint;

    protected override void RebuildEditor()
    {
        Value.IsEnabled = !IsReadOnly;

        if (string.IsNullOrWhiteSpace(Property))
        {
            Value.ClearValue(Selector.SelectedItemProperty);
            Value.ItemsSource = null;
            return;
        }

        Value.ItemsSource = EnumValues(Property);

        // Выбор идёт по ссылке на значение перечисления, конвертер не нужен.
        Value.SetBinding(Selector.SelectedItemProperty, new Binding(Property)
        {
            Mode = IsReadOnly ? BindingMode.OneWay : BindingMode.TwoWay,
        });
    }

    /// <summary>Значения перечисления свойства; null — если по пути не перечисление.</summary>
    private Array? EnumValues(string path)
    {
        var type = ResolveType(path);

        if (type is null || !type.IsEnum)
            return null;

        // Иначе ComboBox подставит implicit DataTemplate по типу (если такой есть в ресурсах).
        Value.ItemTemplate ??= BuildItemTemplate();

        return Enum.GetValues(type);
    }

    /// <summary>Идёт по пути свойства от типа DataContext: "SecretMode" или "Peers.Role".</summary>
    private Type? ResolveType(string path)
    {
        var current = DataContext?.GetType();

        foreach (var part in path.Split('.'))
        {
            var property = current?.GetProperty(part);
            if (property is null)
                return null;

            current = property.PropertyType;
        }

        return current is null ? null : Nullable.GetUnderlyingType(current) ?? current;
    }

    private static DataTemplate BuildItemTemplate()
    {
        var converter = PropertyRow.FindConverter("EnumMemberConverter", static () => new EnumMemberConverter());

        var text = new FrameworkElementFactory(typeof(TextBlock));

        // MultiBinding с кодом языка: подпись элемента перечисления — тоже перевод,
        // и при смене языка она должна обновиться, а сам элемент данных не меняется.
        text.SetBinding(TextBlock.TextProperty, PropertyRow.BuildSelfBinding(converter));

        return new DataTemplate { VisualTree = text };
    }
}
