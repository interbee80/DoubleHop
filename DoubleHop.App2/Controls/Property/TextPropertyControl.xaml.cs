using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace DoubleHop.App2.Controls.Property;

/// <summary>
/// Универсальная строка формы свойств: подпись + редактор значения.
/// <para>
/// Почему наружу отдаётся имя свойства, а не <c>Binding</c>: XAML-расширение <c>{Binding}</c>
/// при присваивании в DependencyProperty вычисляется относительно этой DP и кладёт в неё
/// <i>значение</i> (для DP типа object) либо ничего не кладёт (для DP типа BindingBase),
/// то есть готовый объект <see cref="Binding"/> в свойстве UserControl получить нельзя.
/// Поэтому контрол принимает <see cref="AbstractPropertyControl.Property"/> = имя свойства
/// DataContext и собирает Binding сам; из этого же имени берутся подпись ([DisplayName])
/// и подсказка ([Description]).
/// </para>
/// </summary>
public partial class TextPropertyControl : AbstractPropertyControl
{
    #region DependencyProperties

    /// <summary>Правило проверки ввода: ошибка попадает в Validation.Errors (красная рамка).</summary>
    public static readonly DependencyProperty ValidationRuleProperty =
        DependencyProperty.Register(
            nameof(ValidationRule),
            typeof(ValidationRule),
            typeof(TextPropertyControl),
            new PropertyMetadata(null, OnEditorPropertyChanged));

    /// <summary>Необязательное действие справа от редактора (например «сгенерировать»).</summary>
    public static readonly DependencyProperty ActionCommandProperty =
        DependencyProperty.Register(
            nameof(ActionCommand),
            typeof(ICommand),
            typeof(TextPropertyControl),
            new PropertyMetadata(null, OnActionCommandChanged));

    public static readonly DependencyProperty ActionToolTipProperty =
        DependencyProperty.Register(
            nameof(ActionToolTip),
            typeof(string),
            typeof(TextPropertyControl),
            new PropertyMetadata(null));

    public static readonly DependencyProperty ActionContentProperty =
        DependencyProperty.Register(
            nameof(ActionContent),
            typeof(object),
            typeof(TextPropertyControl),
            new PropertyMetadata(null));

    #endregion

    #region Properties

    public ValidationRule? ValidationRule
    {
        get => (ValidationRule?)GetValue(ValidationRuleProperty);
        set => SetValue(ValidationRuleProperty, value);
    }

    public ICommand? ActionCommand
    {
        get => (ICommand?)GetValue(ActionCommandProperty);
        set => SetValue(ActionCommandProperty, value);
    }

    public string? ActionToolTip
    {
        get => (string?)GetValue(ActionToolTipProperty);
        set => SetValue(ActionToolTipProperty, value);
    }

    public object? ActionContent
    {
        get => GetValue(ActionContentProperty);
        set => SetValue(ActionContentProperty, value);
    }

    #endregion

    protected override TextBlock TitleElement => Title;

    protected override TextBlock HintElement => Hint;

    public TextPropertyControl()
    {
        InitializeComponent();
        Rebuild();
    }

    private static void OnEditorPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((TextPropertyControl)d).RebuildEditor();

    private static void OnActionCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (TextPropertyControl)d;

        // Скрытая кнопка не участвует в раскладке DockPanel, поэтому редактор
        // сам растягивается на всю ширину — управлять колонками не нужно.
        control.Action.Visibility = e.NewValue is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Собирает Binding редактора — это и есть «прокинутое поле»: TwoWay по умолчанию.</summary>
    protected override void RebuildEditor()
    {
        Value.IsReadOnly = IsReadOnly;

        if (string.IsNullOrWhiteSpace(Property))
        {
            Value.ClearValue(TextBox.TextProperty);
            return;
        }

        // Новый Binding на каждое изменение: применённый биндинг запечатан,
        // поэтому ValidationRules нужно добавлять до SetBinding.
        var binding = new Binding(Property)
        {
            Mode = IsReadOnly ? BindingMode.OneWay : BindingMode.TwoWay,
            // Ошибка приведения типа (ushort, uint) попадает в Validation.Errors —
            // стиль TextBox рисует по ней красную рамку и подсказку.
            ValidatesOnExceptions = true,
        };

        if (ValidationRule is not null)
            binding.ValidationRules.Add(ValidationRule);

        Value.SetBinding(TextBox.TextProperty, binding);
    }
}
