using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace DoubleHop.App2.WpfConverters;

[ValueConversion(typeof(Enum), typeof(bool))]
public sealed class EnumEqualsToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not null && parameter is not null && value.Equals(parameter) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotImplementedException();
}
