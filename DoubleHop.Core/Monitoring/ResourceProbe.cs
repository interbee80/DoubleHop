using System;
using System.Collections.Generic;
using System.Globalization;

namespace DoubleHop.Core.Monitoring;

/// <summary>
/// Счётчики процессора из <c>/proc/stat</c>: по ним считается загрузка между двумя опросами.
/// </summary>
/// <param name="Busy">Тики, когда процессор что-то делал.</param>
/// <param name="Total">Тики всего, включая простой.</param>
public readonly record struct CpuCounters(long Busy, long Total);

/// <summary>
/// Один сырой замер узла: счётчики процессора, память и диск.
/// </summary>
/// <param name="Cpu">Счётчики процессора для расчёта загрузки.</param>
/// <param name="MemoryTotalKilobytes">Всего памяти, КБ.</param>
/// <param name="MemoryUsedKilobytes">Занято памяти, КБ.</param>
/// <param name="DiskTotalKilobytes">Всего места, КБ.</param>
/// <param name="DiskUsedKilobytes">Занято места, КБ.</param>
public sealed record ResourceSample(
    CpuCounters Cpu,
    long MemoryTotalKilobytes,
    long MemoryUsedKilobytes,
    long DiskTotalKilobytes,
    long DiskUsedKilobytes);

/// <summary>
/// Сбор загрузки узла одной командой и разбор её ответа.
/// </summary>
/// <remarks>
/// <para>
/// Одна команда вместо трёх: опрос идёт раз в несколько секунд на каждый узел, и каждое
/// SSH-обращение стоит подключения и времени. Всё нужное лежит в <c>/proc</c> и <c>df</c>,
/// которые есть в любом Linux.
/// </para>
/// <para>
/// Загрузка процессора не читается из «мгновенного» значения: <c>/proc/stat</c> отдаёт
/// счётчики с момента загрузки, и если узел проработал сутки, средняя за сутки ничего
/// не скажет о текущей нагрузке. Поэтому считаем приращение между двумя замерами
/// (<see cref="Combine"/>), а на первом круге честно показываем «нет данных».
/// </para>
/// <para>
/// Память берётся как <c>MemTotal - MemAvailable</c>: <c>MemFree</c> в Linux почти всегда
/// мал, потому что ядро держит кэш, и по нему «свободной памяти» не видно.
/// </para>
/// </remarks>
public static class ResourceProbe
{
    /// <summary>
    /// Команда замера: три независимых куска, каждый печатает строку с меткой.
    /// </summary>
    /// <remarks>
    /// Метки латиницей и без пробелов: разбор идёт по первому слову строки, а не по позиции,
    /// поэтому порядок строк в ответе не важен.
    /// </remarks>
    public const string Command =
        "awk '/^cpu /{print \"CPU\", $2, $3, $4, $5, $6, $7, $8, $9, $10, $11}' /proc/stat; " +
        "awk '/^MemTotal:/{print \"MEMTOTAL\", $2} /^MemAvailable:/{print \"MEMAVAIL\", $2}' /proc/meminfo; " +
        "df -kP / | awk 'NR==2{print \"DISK\", $2, $3}'";

    /// <summary>Разбирает ответ команды; <c>false</c> — ответ не похож на ожидаемый.</summary>
    /// <remarks>
    /// Отсутствие любого из трёх кусков делает замер неполным: лучше показать «нет данных»,
    /// чем рисовать ноль вместо неизвестной величины.
    /// </remarks>
    public static bool TryParse(string? output, out ResourceSample sample)
    {
        sample = null!;

        if (string.IsNullOrWhiteSpace(output))
            return false;

        var cpu = (CpuCounters?)null;
        long? memoryTotal = null;
        long? memoryAvailable = null;
        long? diskTotal = null;
        long? diskUsed = null;

        foreach (var line in output.Split('\n'))
        {
            var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                continue;

            switch (parts[0])
            {
                case "CPU" when parts.Length >= 11:
                    cpu = ReadCpu(parts);
                    break;

                case "MEMTOTAL" when parts.Length >= 2:
                    memoryTotal = ReadNumber(parts[1]);
                    break;

                case "MEMAVAIL" when parts.Length >= 2:
                    memoryAvailable = ReadNumber(parts[1]);
                    break;

                case "DISK" when parts.Length >= 3:
                    diskTotal = ReadNumber(parts[1]);
                    diskUsed = ReadNumber(parts[2]);
                    break;
            }
        }

        if (cpu is not { } counters || memoryTotal is not { } totalMemory || memoryAvailable is not { } availableMemory
            || diskTotal is not { } totalDisk || diskUsed is not { } usedDisk)
        {
            return false;
        }

        sample = new ResourceSample(
            counters,
            totalMemory,
            Math.Max(0, totalMemory - availableMemory),
            totalDisk,
            usedDisk);

        return true;
    }

    /// <summary>
    /// Считает загрузку по двум замерам; <c>null</c> — считать не из чего.
    /// </summary>
    /// <param name="previous">
    /// Предыдущий замер. <c>null</c> на первом круге, а также если счётчики уменьшились
    /// (узел перезагрузился) — тогда приращение отрицательное и процент был бы бессмысленным.
    /// </param>
    /// <param name="current">Текущий замер.</param>
    public static NodeResources Combine(ResourceSample? previous, ResourceSample current)
    {
        double? cpu = null;

        if (previous is { } before)
        {
            var totalDelta = current.Cpu.Total - before.Cpu.Total;
            var busyDelta = current.Cpu.Busy - before.Cpu.Busy;

            if (totalDelta > 0 && busyDelta >= 0)
                cpu = NodeResources.Percent(busyDelta, totalDelta);
        }

        return new NodeResources(
            cpu,
            NodeResources.Percent(current.MemoryUsedKilobytes, current.MemoryTotalKilobytes),
            NodeResources.Percent(current.DiskUsedKilobytes, current.DiskTotalKilobytes),
            current.MemoryTotalKilobytes / 1024,
            current.MemoryUsedKilobytes / 1024,
            current.DiskTotalKilobytes / 1024 / 1024,
            current.DiskUsedKilobytes / 1024 / 1024);
    }

    /// <summary>
    /// Тики процессора из строки <c>/proc/stat</c>.
    /// </summary>
    /// <remarks>
    /// Поля после <c>cpu</c>: user nice system idle iowait irq softirq steal guest guest_nice.
    /// Гостем считаем последние два поля — они уже входят в user/nice, поэтому в «занято»
    /// их не добавляем; <c>total</c> — сумма всех полей, <c>busy</c> — всё, кроме простоя
    /// и ожидания ввода-вывода.
    /// </remarks>
    private static CpuCounters ReadCpu(string[] parts)
    {
        var values = new long[10];

        for (var index = 0; index < values.Length; ++index)
            values[index] = ReadNumber(parts[index + 1]) ?? 0;

        var idle = values[3] + values[4];
        var total = 0L;

        foreach (var value in values)
            total += value;

        return new CpuCounters(Math.Max(0, total - idle), total);
    }

    private static long? ReadNumber(string text) =>
        long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;
}
