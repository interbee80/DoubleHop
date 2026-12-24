using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using DoubleHop.App2.Extensions;
using DoubleHop.Core2.Enums;

namespace DoubleHop.App2.WpfConverters;

public class HealthStateColorConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var resourceName = value switch
        {
            HealthState.Degraded => "HealthDegradedBrush",
            HealthState.Online => "HealthOnlineBrush",
            HealthState.Offline => "HealthOfflineBrush",
            _ => "HealthUnknownBrush"
        };
        return resourceName.GetResource<Brush>();
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
