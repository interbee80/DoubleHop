using System;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Data;
using DoubleHop.Core.Localization;

namespace DoubleHop.App.WpfConverters;

/// <summary>
/// Подсказка к полю формы: <c>[Description]</c> свойства модели.
/// </summary>
/// <remarks>
/// Как и <see cref="DisplayNameConverter"/>, текст атрибута идёт через
/// <see cref="Localizer.TOr"/>: ключ переводится, обычный текст остаётся собой.
/// Конвертер умеет и <see cref="IMultiValueConverter"/> — форма свойств наблюдает за языком,
/// иначе подсказка осталась бы на прежнем языке после переключения.
/// </remarks>
public class DescriptionConverter : IValueConverter, IMultiValueConverter
{
    public object? Convert(object? value, Type targetType, 
        object? parameter, CultureInfo culture)
    {
        if (parameter is string name)
        {
            var field = value?.GetType().GetProperty(name);
            var attr = field?.GetCustomAttribute<DescriptionAttribute>();
            var text = attr?.Description;

            // Пустой [Description] и свойства без атрибута не должны давать пустую подсказку.
            return string.IsNullOrWhiteSpace(text) ? null : Localizer.TOr(text, text);
        }
        return null;
    }

    /// <summary>Значение — первый элемент набора; код языка нужен только как сигнал к пересчёту.</summary>
    public object? Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture) =>
        Convert(values.Length > 0 ? values[0] : null, targetType, parameter, culture);

    public object ConvertBack(object? value, Type targetType, 
        object? parameter, CultureInfo culture)
        => throw new NotImplementedException();

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}