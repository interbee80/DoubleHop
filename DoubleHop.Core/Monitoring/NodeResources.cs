using System;

namespace DoubleHop.Core.Monitoring;

/// <summary>
/// Загрузка узла: процессор, память и диск в процентах плюс абсолютные объёмы.
/// </summary>
/// <param name="CpuPercent">
/// Загрузка процессора; <c>null</c> — измерить ещё нельзя. Загрузка считается по приращению
/// счётчиков <c>/proc/stat</c> между двумя опросами, поэтому на первом круге её не существует:
/// показать «сколько занято с момента загрузки» было бы неверно.
/// </param>
/// <param name="MemoryUsedPercent">Занятая оперативная память, проценты.</param>
/// <param name="DiskUsedPercent">Занятое место на корневом разделе, проценты.</param>
/// <param name="MemoryTotalMegabytes">Всего оперативной памяти, МБ.</param>
/// <param name="MemoryUsedMegabytes">Занято оперативной памяти, МБ.</param>
/// <param name="DiskTotalGigabytes">Всего места на корневом разделе, ГБ.</param>
/// <param name="DiskUsedGigabytes">Занято места на корневом разделе, ГБ.</param>
public sealed record NodeResources(
    double? CpuPercent,
    double MemoryUsedPercent,
    double DiskUsedPercent,
    long MemoryTotalMegabytes,
    long MemoryUsedMegabytes,
    long DiskTotalGigabytes,
    long DiskUsedGigabytes)
{
    /// <summary>Проценты в аккуратном виде: одна цифра после запятой, без переполнения диапазона.</summary>
    public static double Percent(double part, double total) =>
        total <= 0 ? 0 : Math.Round(Math.Clamp(100 * part / total, 0, 100), 1);

    /// <summary>
    /// Проценты для показа: «12,5 %» с одним знаком после запятой, если он есть.
    /// </summary>
    /// <remarks>
    /// Формат задан здесь, а не на каждом экране: одно и то же значение показывают список узлов
    /// и экран узла, и выглядеть оно должно одинаково. Культура — текущая: на телефоне это
    /// определяет разделитель дробной части, как и в остальных числах интерфейса.
    /// </remarks>
    public static string Format(double value) =>
        value.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture) + "%";
}
