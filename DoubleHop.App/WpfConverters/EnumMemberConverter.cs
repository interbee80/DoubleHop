using System;
using System.Globalization;
using DoubleHop.Core.Enums.Extensions;
using DoubleHop.Core.Localization;
using System.Windows.Data;

namespace DoubleHop.App.WpfConverters;

/// <summary>
/// Подпись значения перечисления: ключ <c>Enum.&lt;Тип&gt;.&lt;Член&gt;</c>, иначе <c>[EnumMember]</c>.
/// </summary>
/// <remarks>
/// <para>
/// Ключ имеет приоритет, а значение атрибута остаётся запасным: названия протоколов
/// (<c>AmneziaWG</c>, <c>MTProto</c>, <c>VPS</c>) — бренды и ключей не получают, поэтому
/// показываются как есть, а обычные слова вроде <c>Tunnel</c> можно перевести, добавив ключ.
/// </para>
/// <para>
/// Параметр <c>NullAs:Ключ</c> задаёт текст для пустого значения: <c>TargetNullValue</c>
/// в разметке требует константу и не умеет брать перевод из файла языка.
/// </para>
/// </remarks>
public class EnumMemberConverter : IValueConverter, IMultiValueConverter
{
    private const string NullAsPrefix = "NullAs:";

    public object? Convert(object? value, Type targetType, 
        object? parameter, CultureInfo culture)
    {
        if (value is Enum e)
        {
            var raw = e.GetEnumMemberValue();
            return Localizer.TOr($"Enum.{e.GetType().Name}.{e}", raw);
        }

        if (value is null && parameter is string option && option.StartsWith(NullAsPrefix, StringComparison.Ordinal))
            return Localizer.T(option[NullAsPrefix.Length..]);

        return value?.ToString();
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