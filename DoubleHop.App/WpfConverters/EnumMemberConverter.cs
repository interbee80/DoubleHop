using System;
using System.Globalization;
using DoubleHop.Core.Enums.Extensions;
using System.Windows.Data;

namespace DoubleHop.App.WpfConverters;

public class EnumMemberConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, 
        object? parameter, CultureInfo culture)
    {
        if (value is Enum e)
            return e.GetEnumMemberValue();
        return value?.ToString();
    }
    
    public object ConvertBack(object? value, Type targetType, 
        object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}