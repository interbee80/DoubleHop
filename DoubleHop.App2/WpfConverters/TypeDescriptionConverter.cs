using System;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Windows.Data;

namespace DoubleHop.App2.WpfConverters;

/// <summary>
/// Описание типа модели для подсказки на карточке.
/// </summary>
/// <remarks>
/// В отличие от <see cref="DescriptionConverter"/>, который читает <c>[Description]</c>
/// у свойства, этот берёт атрибут с самого класса: карточка в схеме отвечает на вопрос
/// «что это за сущность», а не «что делает это поле».
/// </remarks>
public class TypeDescriptionConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var attribute = value?.GetType().GetCustomAttribute<DescriptionAttribute>();

        // Пустое описание не должно давать пустую подсказку при наведении.
        return string.IsNullOrWhiteSpace(attribute?.Description) ? null : attribute.Description;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}
