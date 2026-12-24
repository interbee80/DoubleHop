using System;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Data;

namespace DoubleHop.App2.WpfConverters;

public class DisplayNameConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, 
        object? parameter, CultureInfo culture)
    {
        if (parameter is string name)
        {
            var field = value?.GetType().GetProperty(name);
            var attr = field?.GetCustomAttribute<DisplayNameAttribute>();
            return attr?.DisplayName ?? field?.Name ?? name;
        }
        return "[Null]";
    }
    
    public object ConvertBack(object? value, Type targetType, 
        object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}