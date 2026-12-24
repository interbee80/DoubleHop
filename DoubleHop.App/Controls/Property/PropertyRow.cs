using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using DoubleHop.App.Localization;
using DoubleHop.App.WpfConverters;

namespace DoubleHop.App.Controls.Property;

/// <summary>
/// Общее для строк формы свойств: подпись из [DisplayName] и подсказка/пояснение из [Description]
/// берутся по имени свойства DataContext.
/// <para>
/// Биндинг без Path отдаёт конвертеру сам DataContext, а ConverterParameter — имя свойства,
/// поэтому конвертеры атрибутов находят нужное свойство модели без хардкода типа.
/// </para>
/// <para>
/// Значение приходит не одиночной привязкой, а <see cref="MultiBinding"/>: второй источник —
/// <see cref="Loc.LanguageCode"/>. Атрибут на модели не меняется при смене языка, поэтому
/// обычная привязка не перезапустила бы конвертер и подпись осталась бы на прежнем языке.
/// Код языка меняется — привязка пересчитывается, и строка переводится на месте.
/// </para>
/// </summary>
internal static class PropertyRow
{
    /// <summary>Настраивает подпись, всплывающую подсказку и (при showHint) пояснение под строкой.</summary>
    public static void ApplyLabel(TextBlock title, TextBlock hint, string? property,
        string? hintProperty, bool showHint)
    {
        if (string.IsNullOrWhiteSpace(property))
        {
            title.ClearValue(TextBlock.TextProperty);
            title.ClearValue(FrameworkElement.ToolTipProperty);
            hint.ClearValue(TextBlock.TextProperty);
            return;
        }

        var (parentPath, name) = SplitPath(property);
        var nameConverter = FindConverter("PropertyNameConverter", static () => new DisplayNameConverter());
        title.SetBinding(TextBlock.TextProperty, BuildBinding(parentPath, name, nameConverter));

        var (hintParentPath, hintName) = SplitPath(string.IsNullOrWhiteSpace(hintProperty) ? property : hintProperty);
        var hintConverter = FindConverter("DescriptionConverter", static () => new DescriptionConverter());
        var hintBinding = BuildBinding(hintParentPath, hintName, hintConverter);

        // Пустой [Description] даёт null — ToolTip тогда просто не появляется,
        // а пояснение под строкой схлопывается по триггеру стиля PropertyHint.
        title.SetBinding(FrameworkElement.ToolTipProperty, hintBinding);
        

        if (showHint)
            hint.SetBinding(TextBlock.TextProperty, hintBinding);
        else
            hint.ClearValue(TextBlock.TextProperty);
    }

    /// <summary>"Peer.Address" → ("Peer", "Address"): подпись и пояснение берутся у свойства-листа.</summary>
    public static (string ParentPath, string Name) SplitPath(string path)
    {
        var dot = path.LastIndexOf('.');
        return dot < 0 ? (string.Empty, path) : (path[..dot], path[(dot + 1)..]);
    }

    /// <summary>
    /// Привязка значения атрибута: DataContext → конвертер, плюс наблюдение за языком.
    /// </summary>
    /// <remarks>
    /// Конвертер должен уметь <see cref="IMultiValueConverter"/>: первое значение — сам объект
    /// модели, второе — код языка, который нужен только как сигнал к пересчёту.
    /// </remarks>
    public static BindingBase BuildBinding(string parentPath, string name, IValueConverter? converter)
    {
        var source = new Binding();

        if (!string.IsNullOrEmpty(parentPath))
            source.Path = new PropertyPath(parentPath);

        var binding = new MultiBinding
        {
            Converter = converter as IMultiValueConverter,
            ConverterParameter = name,
        };

        binding.Bindings.Add(source);
        binding.Bindings.Add(new Binding(nameof(Loc.LanguageCode))
        {
            Source = Loc.Instance,
            Mode = BindingMode.OneWay,
        });

        return binding;
    }

    /// <summary>Привязка к самому DataContext с наблюдением за языком: для шаблонов элементов.</summary>
    public static BindingBase BuildSelfBinding(IValueConverter? converter, object? parameter = null)
    {
        var binding = new MultiBinding
        {
            Converter = converter as IMultiValueConverter,
            ConverterParameter = parameter,
        };

        binding.Bindings.Add(new Binding());
        binding.Bindings.Add(new Binding(nameof(Loc.LanguageCode))
        {
            Source = Loc.Instance,
            Mode = BindingMode.OneWay,
        });

        return binding;
    }

    public static IValueConverter? FindConverter(string resourceKey, Func<IValueConverter> fallback) =>
        Application.Current?.TryFindResource(resourceKey) as IValueConverter ?? fallback();
}
