using System;
using System.Globalization;
using System.Windows.Data;

namespace DoubleHop.App2.WpfConverters;

/// <summary>
/// Радиокнопка → значение перечисления: true, если значение совпало с параметром.
/// <para>
/// <see cref="Convert"/> сравнивает значение модели (например <c>SshAccess.AuthMethod</c>)
/// с <c>ConverterParameter</c> — конкретным членом перечисления, поэтому включённой
/// оказывается ровно одна кнопка группы.
/// </para>
/// <para>
/// <see cref="ConvertBack"/> пишет в модель только включение (<c>true</c>): снятие галочки
/// с кнопки, которую выключила соседняя, не должно обнулять выбор. При выключении
/// возвращается <see cref="Binding.DoNothing"/>, чтобы WPF не трогал свойство.
/// </para>
/// </summary>
[ValueConversion(typeof(Enum), typeof(bool))]
public sealed class EnumEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not null && parameter is not null && value.Equals(parameter);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true && parameter is not null ? parameter : Binding.DoNothing;
}
