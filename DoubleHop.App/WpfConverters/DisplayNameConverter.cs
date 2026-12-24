using System;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Data;
using DoubleHop.Core.Localization;

namespace DoubleHop.App.WpfConverters;

/// <summary>
/// Подпись поля формы: <c>[DisplayName]</c> свойства модели.
/// </summary>
/// <remarks>
/// Текст атрибута пропускается через <see cref="Localizer.TOr"/>: если это ключ файла языка —
/// возвращается перевод, если обычный текст (атрибут ещё не перевели) — он сам. Так схема
/// «атрибут на модели → конвертер» переживает постепенный перенос строк на ключи, а технические
/// подписи вроде <c>VPS</c> остаются как есть просто потому, что для них нет ключа.
/// </remarks>
public class DisplayNameConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, 
        object? parameter, CultureInfo culture)
    {
        if (parameter is string name)
        {
            var field = value?.GetType().GetProperty(name);
            var attr = field?.GetCustomAttribute<DisplayNameAttribute>();
            var text = attr?.DisplayName ?? field?.Name ?? name;

            return Localizer.TOr(text, text);
        }
        return "[Null]";
    }
    
    public object ConvertBack(object? value, Type targetType, 
        object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}