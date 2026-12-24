using System;
using System.Globalization;
using System.Windows.Data;

namespace DoubleHop.App2.WpfConverters;

/// <summary>
/// Отклик узла (<see cref="System.TimeSpan"/>?) в подпись для карточки: «42 ms», «1.3 s»,
/// пустая строка — отклик неизвестен (узел не отвечал или ещё не опрашивался).
/// </summary>
public class LatencyTextConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            TimeSpan latency when latency >= TimeSpan.FromSeconds(1) => $"{latency.TotalSeconds:0.0} s",
            TimeSpan latency => $"{latency.TotalMilliseconds:0} ms",
            _ => "",
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
