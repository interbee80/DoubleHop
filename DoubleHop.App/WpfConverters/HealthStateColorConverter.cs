using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using DoubleHop.App.Extensions;
using DoubleHop.Core.Enums;

namespace DoubleHop.App.WpfConverters;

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
