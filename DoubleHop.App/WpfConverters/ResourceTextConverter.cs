using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Data;
using DoubleHop.Core.Monitoring;

namespace DoubleHop.App.WpfConverters;

/// <summary>
/// Загрузка узла в одну строку для карточки: «CPU 12% · RAM 45% · HDD 61%».
/// </summary>
/// <remarks>
/// <para>
/// Аббревиатуры CPU/RAM/HDD не переводятся: это общепринятые обозначения, они одинаково
/// читаются на любом языке интерфейса.
/// </para>
/// <para>
/// Загрузки процессора может не быть (первый замер, узел перезагрузился) — тогда её просто
/// нет в строке, а не «0 %»: ноль означал бы «процессор свободен», и это была бы неправда.
/// </para>
/// </remarks>
public sealed class ResourceTextConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not NodeResources resources)
            return null;

        var parts = new List<string>(3);

        if (resources.CpuPercent is { } cpu)
            parts.Add("CPU " + Percent(cpu, culture));

        parts.Add("RAM " + Percent(resources.MemoryUsedPercent, culture));
        parts.Add("HDD " + Percent(resources.DiskUsedPercent, culture));

        return string.Join(" · ", parts);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    /// <summary>Процент без лишнего знака: «45», а не «45,0».</summary>
    private static string Percent(double value, CultureInfo culture) =>
        value.ToString("0.#", culture) + "%";
}
