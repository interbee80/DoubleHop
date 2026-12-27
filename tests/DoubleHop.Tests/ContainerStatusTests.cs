using System;
using System.Linq;
using DoubleHop.Core.Monitoring;

namespace DoubleHop.Tests;

/// <summary>
/// Разбор ответа <c>docker inspect</c>: запущен, остановлен, отсутствует или неизвестно.
/// </summary>
/// <remarks>
/// Главное различие, которое проверяется, — «контейнера нет» и «про контейнер не спросили».
/// Слить их в одно значило бы показывать «сервис не развёрнут» на узле, до которого не
/// достучались, а это неверный диагноз.
/// </remarks>
public sealed class ContainerStatusTests
{
    private static readonly string[] Names = ["doublehop-vless-a", "doublehop-socks-b"];

    [Fact]
    [Trait("Purpose", "Запущенный контейнер разбирается в Running со статусом от docker")]
    public void RunningContainer()
    {
        var reports = ContainerStatus.Parse(
            "/doublehop-vless-a|true|running\n/doublehop-socks-b|true|running",
            Names);

        Check.Equal(ContainerHealth.Running, reports["doublehop-vless-a"].Health, "первый запущен");
        Check.Equal(ContainerHealth.Running, reports["doublehop-socks-b"].Health, "второй запущен");
        Check.Equal("running", reports["doublehop-vless-a"].Detail, "статус сохранён");
    }

    [Fact]
    [Trait("Purpose", "Остановленный контейнер — Stopped, а не Missing: он существует")]
    public void StoppedContainer()
    {
        var reports = ContainerStatus.Parse("/doublehop-vless-a|false|exited", Names);

        Check.Equal(ContainerHealth.Stopped, reports["doublehop-vless-a"].Health, "контейнер остановлен");
        Check.Equal("exited", reports["doublehop-vless-a"].Detail, "причина видна");
    }

    [Fact]
    [Trait("Purpose", "«No such object» от docker означает отсутствующий контейнер, а не ошибку разбора")]
    public void MissingContainerIsDetected()
    {
        var reports = ContainerStatus.Parse(
            "Error: No such object: /doublehop-vless-a\n/doublehop-socks-b|true|running",
            Names);

        Check.Equal(ContainerHealth.Missing, reports["doublehop-vless-a"].Health, "контейнера нет");
        Check.Equal(ContainerHealth.Running, reports["doublehop-socks-b"].Health, "сосед не пострадал");
    }

    [Fact]
    [Trait("Purpose", "Чего нет в ответе — то Unknown, а не Missing: «не спросили» и «нет» это разное")]
    public void AbsentFromAnswerIsUnknown()
    {
        var reports = ContainerStatus.Parse("/doublehop-vless-a|true|running", Names);

        Check.Equal(ContainerHealth.Running, reports["doublehop-vless-a"].Health, "первый прочитан");
        Check.Equal(ContainerHealth.Unknown, reports["doublehop-socks-b"].Health, "второй не упомянут");
    }

    [Fact]
    [Trait("Purpose", "Пустой ответ не выдаёт «всё отсутствует»: состояние просто неизвестно")]
    public void EmptyOutputIsUnknown()
    {
        foreach (var output in new[] { "", "   ", null })
        {
            var reports = ContainerStatus.Parse(output, Names);

            Check.Equal(ContainerHealth.Unknown, reports["doublehop-vless-a"].Health, "состояние неизвестно");
            Check.Equal(2, reports.Count, "оба контейнера в отчёте");
        }
    }

    [Fact]
    [Trait("Purpose", "Посторонние строки docker не обнуляют разбор: предупреждение — не состояние")]
    public void ForeignLinesAreIgnored()
    {
        var reports = ContainerStatus.Parse(
            "WARNING: The requested image's platform does not match\n" +
            "/doublehop-vless-a|true|running\n" +
            "какой-то мусор без разделителей",
            Names);

        Check.Equal(ContainerHealth.Running, reports["doublehop-vless-a"].Health, "контейнер прочитан");
        Check.Equal(ContainerHealth.Unknown, reports["doublehop-socks-b"].Health, "второй неизвестен");
    }

    [Fact]
    [Trait("Purpose", "Имя контейнера сравнивается без ведущего слэша, который печатает docker")]
    public void LeadingSlashIsStripped()
    {
        var reports = ContainerStatus.Parse("/doublehop-vless-a|true|running", ["doublehop-vless-a"]);

        Assert.True(reports.ContainsKey("doublehop-vless-a"), "ключ без слэша");
        Assert.False(reports.ContainsKey("/doublehop-vless-a"), "ключ со слэшем не появился");
    }

    [Fact]
    [Trait("Purpose", "Флаг запуска понимается без учёта регистра: True и true — одно и то же")]
    public void RunningFlagIsCaseInsensitive()
    {
        var reports = ContainerStatus.Parse("/doublehop-vless-a|True|running", ["doublehop-vless-a"]);

        Check.Equal(ContainerHealth.Running, reports["doublehop-vless-a"].Health, "запущен");
    }

    [Fact]
    [Trait("Purpose", "Неизвестный контейнер создаётся через Unknown, а не выдумывает состояние")]
    public void UnknownFactoryKeepsName()
    {
        var report = ContainerReport.Unknown("doublehop-x");

        Check.Equal("doublehop-x", report.Container, "имя сохранено");
        Check.Equal(ContainerHealth.Unknown, report.Health, "состояние неизвестно");
        Check.Equal("", report.Detail, "статуса нет");
    }
}
