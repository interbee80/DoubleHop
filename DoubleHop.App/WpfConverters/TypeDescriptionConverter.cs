using System;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Windows.Data;
using DoubleHop.Core.Localization;

namespace DoubleHop.App.WpfConverters;

/// <summary>
/// Описание типа модели для подсказки на карточке.
/// </summary>
/// <remarks>
/// В отличие от <see cref="DescriptionConverter"/>, который читает <c>[Description]</c>
/// у свойства, этот берёт атрибут с самого класса: карточка в схеме отвечает на вопрос
/// «что это за сущность», а не «что делает это поле». Текст атрибута идёт через
/// <see cref="Localizer.TOr"/>: ключ переводится, обычный текст остаётся собой.
/// </remarks>
public class TypeDescriptionConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var attribute = value?.GetType().GetCustomAttribute<DescriptionAttribute>();
        var text = attribute?.Description;

        // Пустое описание не должно давать пустую подсказку при наведении.
        return string.IsNullOrWhiteSpace(text) ? null : Localizer.TOr(text, text);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}
