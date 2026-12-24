using System;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Data;

namespace DoubleHop.App2.WpfConverters;

public class DescriptionConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, 
        object? parameter, CultureInfo culture)
    {
        if (parameter is string name)
        {
            var field = value?.GetType().GetProperty(name);
            var attr = field?.GetCustomAttribute<DescriptionAttribute>();

            // Пустой [Description] и свойства без атрибута не должны давать пустую подсказку.
            return string.IsNullOrWhiteSpace(attr?.Description) ? null : attr.Description;
        }
        return null;
    }
    
    public object ConvertBack(object? value, Type targetType, 
        object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}