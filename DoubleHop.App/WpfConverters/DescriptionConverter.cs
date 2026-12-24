using System;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Data;
using DoubleHop.Core.Localization;

namespace DoubleHop.App.WpfConverters;

/// <summary>
/// Подсказка к полю формы: <c>[Description]</c> свойства модели.
/// </summary>
/// <remarks>
/// Как и <see cref="DisplayNameConverter"/>, текст атрибута идёт через
/// <see cref="Localizer.TOr"/>: ключ переводится, обычный текст остаётся собой.
/// </remarks>
public class DescriptionConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, 
        object? parameter, CultureInfo culture)
    {
        if (parameter is string name)
        {
            var field = value?.GetType().GetProperty(name);
            var attr = field?.GetCustomAttribute<DescriptionAttribute>();
            var text = attr?.Description;

            // Пустой [Description] и свойства без атрибута не должны давать пустую подсказку.
            return string.IsNullOrWhiteSpace(text) ? null : Localizer.TOr(text, text);
        }
        return null;
    }
    
    public object ConvertBack(object? value, Type targetType, 
        object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}