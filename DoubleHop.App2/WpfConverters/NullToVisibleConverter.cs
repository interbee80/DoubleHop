using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace DoubleHop.App2.WpfConverters;

public sealed class NullToVisibleConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null || value == DependencyProperty.UnsetValue)
            return Visibility.Visible;
        return Visibility.Collapsed;;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}