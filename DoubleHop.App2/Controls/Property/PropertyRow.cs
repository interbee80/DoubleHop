using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using DoubleHop.App2.WpfConverters;

namespace DoubleHop.App2.Controls.Property;

/// <summary>
/// Общее для строк формы свойств: подпись из [DisplayName] и подсказка/пояснение из [Description]
/// берутся по имени свойства DataContext.
/// <para>
/// Биндинг без Path отдаёт конвертеру сам DataContext, а ConverterParameter — имя свойства,
/// поэтому конвертеры атрибутов находят нужное свойство модели без хардкода типа.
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

    /// <summary>Биндинг от DataContext: без Path значение уходит конвертеру как есть.</summary>
    public static Binding BuildBinding(string parentPath, string name, IValueConverter? converter)
    {
        var binding = new Binding
        {
            Converter = converter,
            ConverterParameter = name,
        };

        if (!string.IsNullOrEmpty(parentPath))
            binding.Path = new PropertyPath(parentPath);

        return binding;
    }

    public static IValueConverter? FindConverter(string resourceKey, Func<IValueConverter> fallback) =>
        Application.Current?.TryFindResource(resourceKey) as IValueConverter ?? fallback();
}
