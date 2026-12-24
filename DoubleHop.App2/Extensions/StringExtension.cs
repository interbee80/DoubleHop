using System.Windows;
using System.Windows.Media;
using DoubleHop.Core2.Security;

namespace DoubleHop.App2.Extensions;

public static class StringExtension
{
    public static T? GetResource<T>(this string key)
        where T : class
    {
        if (Application.Current?.TryFindResource(key) is T brush)
            return brush;
        if (typeof(T).IsAssignableFrom(typeof(Brush))) return new SolidColorBrush(Colors.Gray) as T;
        return null;
    }
}