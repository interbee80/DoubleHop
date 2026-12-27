using System;
using System.Collections.Generic;

namespace DoubleHop.Core.Monitoring;

/// <summary>Состояние контейнера на узле, каким его видно снаружи.</summary>
public enum ContainerHealth
{
    /// <summary>Ответа про этот контейнер не было: docker не ответил или узел недоступен.</summary>
    Unknown = 0,

    /// <summary>Контейнер запущен.</summary>
    Running,

    /// <summary>Контейнер есть, но остановлен (или упал).</summary>
    Stopped,

    /// <summary>Контейнера нет вовсе: сервис не разворачивали или его удалили.</summary>
    Missing,
}

/// <summary>Итог одного контейнера: как называется, что с ним и что сказал docker.</summary>
/// <param name="Container">Имя контейнера без ведущего слэша.</param>
/// <param name="Health">Состояние.</param>
/// <param name="Detail">Статус от docker (<c>running</c>, <c>exited</c>, …); пусто — неизвестен.</param>
public sealed record ContainerReport(string Container, ContainerHealth Health, string Detail)
{
    /// <summary>Итог, когда про контейнер ничего не известно.</summary>
    public static ContainerReport Unknown(string container) =>
        new(container, ContainerHealth.Unknown, "");
}

/// <summary>
/// Разбор ответа <c>docker inspect</c> на пачку контейнеров.
/// </summary>
/// <remarks>
/// <para>
/// Команда (<see cref="NodeDeployment.Command"/>) печатает по строке на контейнер:
/// <c>/имя|True|running</c>. Отсутствующий контейнер docker не печатает вовсе, а его
/// ошибку пишет в тот же поток (потому что команда собрана с <c>2&gt;&amp;1</c>) — например
/// «Error: No such object: /doublehop-vless-x». Обе формы разбираются здесь, чтобы экран
/// не занимался разбором текста.
/// </para>
/// <para>
/// Разбор терпим к лишним строкам: docker может добавить предупреждение о правах или о
/// deprecated-ключе. Непонятная строка не должна обнулять остальные ответы — иначе одна
/// мелочь в выводе выглядела бы как «всё неизвестно».
/// </para>
/// </remarks>
public static class ContainerStatus
{
    /// <summary>Метка, которой docker предваряет сообщение об отсутствующем объекте.</summary>
    private const string NotFoundMarker = "No such object";

    /// <summary>
    /// Состояние каждого запрошенного контейнера: чего нет в ответе — <see cref="ContainerHealth.Unknown"/>.
    /// </summary>
    /// <param name="output">Вывод команды опроса.</param>
    /// <param name="containers">Имена, которые опрашивали.</param>
    public static IReadOnlyDictionary<string, ContainerReport> Parse(
        string? output,
        IEnumerable<string> containers)
    {
        ArgumentNullException.ThrowIfNull(containers);

        var reports = new Dictionary<string, ContainerReport>(StringComparer.Ordinal);

        // Сначала всё неизвестно: ответ может не содержать части контейнеров,
        // и «не спросили» не должно выглядеть как «нет контейнера».
        foreach (var container in containers)
            reports[container] = ContainerReport.Unknown(container);

        if (string.IsNullOrWhiteSpace(output))
            return reports;

        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // «Error: No such object: /doublehop-vless-x» — контейнера нет.
            if (line.Contains(NotFoundMarker, StringComparison.OrdinalIgnoreCase))
            {
                var missing = AfterNotFound(line);

                if (missing.Length > 0)
                    reports[missing] = new ContainerReport(missing, ContainerHealth.Missing, "");

                continue;
            }

            var parts = line.Split('|');

            if (parts.Length < 3)
                continue; // предупреждение docker или пустая строка

            var name = parts[0].Trim().TrimStart('/');
            if (name.Length == 0)
                continue;

            var running = string.Equals(parts[1].Trim(), "true", StringComparison.OrdinalIgnoreCase);
            var detail = parts[2].Trim();

            reports[name] = new ContainerReport(
                name,
                running ? ContainerHealth.Running : ContainerHealth.Stopped,
                detail);
        }

        return reports;
    }

    /// <summary>Имя контейнера из строки об отсутствующем объекте; пусто — не разобралось.</summary>
    /// <remarks>
    /// Формат docker: «Error: No such object: /имя». Берём всё после последнего двоеточия,
    /// потому что имя контейнера само двоеточий не содержит, а префикс локали бывает разный.
    /// </remarks>
    private static string AfterNotFound(string line)
    {
        var separator = line.LastIndexOf(':');

        return separator < 0 ? "" : line[(separator + 1)..].Trim().TrimStart('/');
    }
}
