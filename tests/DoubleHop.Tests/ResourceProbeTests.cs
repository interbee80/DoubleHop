using System;
using DoubleHop.Core.Monitoring;

namespace DoubleHop.Tests;

/// <summary>
/// Разбор ответа команды замера и расчёт загрузки по двум замерам.
/// </summary>
/// <remarks>
/// Проверяется именно расчёт: команда запускается на узле, и ошибка разбора молча
/// показывала бы нули вместо реальной нагрузки.
/// </remarks>
public sealed class ResourceProbeTests
{
    /// <summary>Ответ узла: 8 ядер не нужно, счётчики важны только как числа.</summary>
    private const string Sample =
        """
        CPU 1000 0 500 8000 500 0 0 0 0 0
        MEMTOTAL 8000000
        MEMAVAIL 6000000
        DISK 100000000 25000000
        """;

    [Fact]
    [Trait("Purpose", "Ответ команды разбирается: счётчики процессора, память и диск на месте")]
    public void ParsesCommandOutput()
    {
        Assert.True(ResourceProbe.TryParse(Sample, out var sample), "ответ должен разбираться");

        // idle + iowait = 8000 + 500 = 8500, всего 10000 -> занято 1500.
        Check.Equal(1500L, sample.Cpu.Busy, "занятые тики процессора");
        Check.Equal(10000L, sample.Cpu.Total, "все тики процессора");
        Check.Equal(8000000L, sample.MemoryTotalKilobytes, "всего памяти");
        Check.Equal(2000000L, sample.MemoryUsedKilobytes, "занято памяти = всего - доступно");
        Check.Equal(100000000L, sample.DiskTotalKilobytes, "всего места");
        Check.Equal(25000000L, sample.DiskUsedKilobytes, "занято места");
    }

    [Fact]
    [Trait("Purpose", "На первом замере загрузка процессора неизвестна, память и диск — известны")]
    public void FirstSampleHasNoCpu()
    {
        Assert.True(ResourceProbe.TryParse(Sample, out var sample));

        var resources = ResourceProbe.Combine(previous: null, sample);

        Assert.Null(resources.CpuPercent);
        Check.Equal(25.0, resources.MemoryUsedPercent, "память: 2 из 8 ГБ");
        Check.Equal(25.0, resources.DiskUsedPercent, "диск: четверть занята");
        Check.Equal(7812L, resources.MemoryTotalMegabytes, "всего памяти в МБ");
        Check.Equal(95L, resources.DiskTotalGigabytes, "всего места в ГБ");
    }

    [Fact]
    [Trait("Purpose", "Загрузка процессора считается по приращению, а не по среднему с момента загрузки")]
    public void CpuComesFromDelta()
    {
        Assert.True(ResourceProbe.TryParse(Sample, out var before));

        // Прирост: 100 занятых тиков из 1000 — это 10 %.
        var after = before with { Cpu = new CpuCounters(before.Cpu.Busy + 100, before.Cpu.Total + 1000) };

        var resources = ResourceProbe.Combine(before, after);

        Check.Equal(10.0, resources.CpuPercent!.Value, "загрузка по приращению");
    }

    [Fact]
    [Trait("Purpose", "Перезагрузка узла не даёт отрицательную загрузку: счётчики уменьшились — данных нет")]
    public void RebootedCountersGiveNoCpu()
    {
        Assert.True(ResourceProbe.TryParse(Sample, out var before));

        var after = before with { Cpu = new CpuCounters(10, 100) };

        Assert.Null(ResourceProbe.Combine(before, after).CpuPercent);
    }

    [Fact]
    [Trait("Purpose", "Неполный ответ не превращается в нули: без памяти или диска замера нет")]
    public void IncompleteOutputIsRejected()
    {
        Assert.False(ResourceProbe.TryParse("CPU 1 0 1 1 0 0 0 0 0 0\nMEMTOTAL 1000", out _),
            "без MemAvailable и без диска замера нет");

        Assert.False(ResourceProbe.TryParse("", out _), "пустой ответ — не замер");
        Assert.False(ResourceProbe.TryParse(null, out _), "null — не замер");
        Assert.False(ResourceProbe.TryParse("мусор в ответе", out _), "чужие строки — не замер");
    }

    [Fact]
    [Trait("Purpose", "Команда замера читает ровно те файлы, которые есть в любом Linux")]
    public void CommandMentionsProcAndDf()
    {
        Assert.True(ResourceProbe.Command.Contains("/proc/stat", StringComparison.Ordinal));
        Assert.True(ResourceProbe.Command.Contains("/proc/meminfo", StringComparison.Ordinal));
        Assert.True(ResourceProbe.Command.Contains("df -kP", StringComparison.Ordinal));
    }
}
