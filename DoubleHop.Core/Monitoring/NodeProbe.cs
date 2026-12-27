using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Localization;
using DoubleHop.Core.Models;

namespace DoubleHop.Core.Monitoring;

/// <summary>Состояние узла: загрузка и его работа — туннели и сервисы.</summary>
/// <param name="Resources">Загрузка; <c>null</c> — измерить не удалось.</param>
/// <param name="Workloads">Что на узле развёрнуто, в порядке показа.</param>
/// <param name="Containers">Состояние каждого контейнера по имени.</param>
/// <param name="Problem">Почему узел не опрошен; пусто — опрос удался.</param>
public sealed record NodeSnapshot(
    NodeResources? Resources,
    IReadOnlyList<NodeWorkload> Workloads,
    IReadOnlyDictionary<string, ContainerReport> Containers,
    string Problem)
{
    /// <summary>Узел ответил: и загрузка, и контейнеры прочитаны.</summary>
    public bool Reachable => Problem.Length == 0;
}

/// <summary>
/// Опрос одного узла: загрузка и состояние контейнеров за одно SSH-подключение.
/// </summary>
/// <remarks>
/// <para>
/// На телефоне каждое подключение стоит времени и батареи, поэтому загрузка и контейнеры
/// спрашиваются одной командой в одном соединении: отдельный опрос статусов удвоил бы
/// число подключений, ничего не добавив к точности.
/// </para>
/// <para>
/// Прошлый замер хранится по узлу, как и в <see cref="ResourcePoller"/>: загрузка процессора
/// считается по приращению счётчиков, и без прошлого значения её не существует.
/// </para>
/// <para>
/// Исключения наружу не выходят, как и у <see cref="ResourcePoller"/>: недоступный узел —
/// обычное дело, и он не должен ронять показ остальных. Причина уходит в
/// <paramref name="onError"/> и в <see cref="NodeSnapshot.Problem"/>.
/// </para>
/// </remarks>
public sealed class NodeProbe
{
    /// <summary>Метка строк состояния контейнеров в общем ответе.</summary>
    /// <remarks>
    /// Строки docker помечаются своим префиксом: разбирать вывод «по позиции» нельзя —
    /// docker пишет предупреждения и ошибки в тот же поток, и они сдвинули бы разметку.
    /// </remarks>
    public const string StatusMarker = "DOCKER ";

    private readonly ISshSessions _sessions;
    private readonly TimeSpan _commandTimeout;

    /// <summary>Прошлый замер по узлам: из него считается загрузка процессора.</summary>
    private readonly ConcurrentDictionary<Guid, ResourceSample> _previous = new();

    /// <param name="sessions">Сессии узлов: на каждый опрос своё короткое соединение.</param>
    /// <param name="commandTimeout">Таймаут одной команды; <c>null</c> — значение по умолчанию.</param>
    public NodeProbe(ISshSessions sessions, TimeSpan? commandTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        _sessions = sessions;
        _commandTimeout = commandTimeout ?? TimeSpan.FromSeconds(15);
    }

    /// <summary>
    /// Команда опроса: загрузка узла и состояние его контейнеров.
    /// </summary>
    /// <remarks>
    /// Контейнеры спрашиваются через <c>docker inspect</c>, и каждая строка его ответа
    /// помечается <see cref="StatusMarker"/>: разбор не путает вывод docker с ответом
    /// <c>/proc</c> и не зависит от порядка строк. Код возврата docker приезжает отдельной
    /// строкой <see cref="NodeDeployment.ExitMarker"/> — успех определяет он, а не конвейер.
    /// </remarks>
    public static string Command(IReadOnlyList<NodeWorkload> workloads)
    {
        ArgumentNullException.ThrowIfNull(workloads);

        var status = workloads.Count == 0
            ? "true"
            : NodeDeployment.Command(workloads);

        return ResourceProbe.Command + "; " + status;
    }

    /// <summary>
    /// Опрос узла; никогда не бросает исключений наружу.
    /// </summary>
    /// <param name="node">Узел проекта.</param>
    /// <param name="workloads">Что на нём ожидается.</param>
    /// <param name="onError">Куда сообщить причину неудачи; <c>null</c> — не сообщать.</param>
    /// <param name="token">Отмена: проверяется до подключения, чтобы уход с экрана не ждал таймаута.</param>
    public NodeSnapshot Measure(
        VpsViewModels node,
        IReadOnlyList<NodeWorkload> workloads,
        Action<VpsViewModels, Exception>? onError = null,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(workloads);

        // Отмена проверяется до подключения: открывать SSH ради результата, который уже не нужен,
        // значит занимать канал и тратить батарею.
        token.ThrowIfCancellationRequested();

        try
        {
            using var session = _sessions.Connect(node);
            var result = session.Run(Command(workloads), _commandTimeout);

            // Загрузка разбирается независимо от docker: /proc ответил — данные есть,
            // даже если контейнеры посмотреть не удалось.
            var resources = MeasureResources(node, result.Output, out var containerOutput);
            var containers = ContainerStatus.Parse(
                containerOutput,
                workloads.Select(workload => workload.Container));

            // Успех определяет код возврата docker, а не команды целиком: строки «docker: not found»
            // и «Cannot connect to the Docker daemon» не должны выдаваться за состояние контейнеров.
            var exit = DockerExit(result.Output);

            if (exit is { } code && code != 0)
            {
                var problem = Localizer.T("Mobile.Node.DockerUnavailable");

                return new NodeSnapshot(
                    Resources: resources,
                    Workloads: workloads,
                    Containers: AllUnknown(workloads),
                    Problem: problem);
            }

            // docker не ответил кодом вовсе (например, вывода не было) — верить нечему.
            if (exit is null && workloads.Count > 0 && result.Output.Length == 0)
                return Unavailable(workloads, Localizer.T("Mobile.Node.Unreachable"));

            return new NodeSnapshot(
                Resources: resources,
                Workloads: workloads,
                Containers: containers,
                Problem: "");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return Unavailable(workloads, Localizer.T("Mobile.Node.Unreachable"));
        }
        catch (Exception exception)
        {
            onError?.Invoke(node, exception);
            return Unavailable(workloads, exception.Message);
        }
    }

    /// <summary>Забывает прошлый замер узла: после перезагрузки загрузку CPU считать не из чего.</summary>
    public void Forget(VpsViewModels node)
    {
        ArgumentNullException.ThrowIfNull(node);
        _previous.TryRemove(node.Id, out _);
    }

    /// <summary>Забывает все прошлые замеры (например, при смене проекта).</summary>
    public void ForgetAll() => _previous.Clear();

    /// <summary>
    /// Загрузка узла из общего ответа плюс строки состояния контейнеров.
    /// </summary>
    /// <remarks>
    /// Ресурсы разбираются по всему выводу: <see cref="ResourceProbe"/> ищет строки по меткам
    /// и не спотыкается о помеченные строки docker. Строки состояния отдаются отдельно —
    /// их разбирает <see cref="ContainerStatus"/>.
    /// </remarks>
    private NodeResources? MeasureResources(VpsViewModels node, string output, out string containerOutput)
    {
        containerOutput = StatusLines(output);

        if (!ResourceProbe.TryParse(output, out var sample))
            return null;

        _previous.TryGetValue(node.Id, out var previous);
        _previous[node.Id] = sample;

        return ResourceProbe.Combine(previous, sample);
    }

    /// <summary>Снимок «узел не ответил»: загрузка неизвестна, все контейнеры неизвестны.</summary>
    /// <remarks>
    /// Неизвестно — это не «остановлен»: выдать отказ связи за упавший контейнер значило бы
    /// зря напугать пользователя и спрятать настоящую причину.
    /// </remarks>
    private static NodeSnapshot Unavailable(IReadOnlyList<NodeWorkload> workloads, string problem) =>
        new(
            Resources: null,
            Workloads: workloads,
            Containers: AllUnknown(workloads),
            Problem: problem);

    /// <summary>Состояния «неизвестно» для всех контейнеров узла.</summary>
    private static Dictionary<string, ContainerReport> AllUnknown(IReadOnlyList<NodeWorkload> workloads)
    {
        var reports = new Dictionary<string, ContainerReport>(StringComparer.Ordinal);

        foreach (var workload in workloads)
            reports[workload.Container] = ContainerReport.Unknown(workload.Container);

        return reports;
    }

    /// <summary>
    /// Код возврата docker из строки <see cref="NodeDeployment.ExitMarker"/>; <c>null</c> — её нет.
    /// </summary>
    /// <remarks>
    /// Строка приходит помеченной <see cref="StatusMarker"/>, поэтому ищется по метке кода.
    /// Отсутствие строки означает, что команда не дошла до своего конца (обрыв, старый образ),
    /// и это отдельный случай: доверять оставшимся строкам нельзя.
    /// </remarks>
    public static int? DockerExit(string output)
    {
        ArgumentNullException.ThrowIfNull(output);

        foreach (var line in output.Split('\n'))
        {
            var trimmed = line.Trim();

            if (!trimmed.StartsWith(StatusMarker, StringComparison.Ordinal))
                continue;

            var payload = trimmed[StatusMarker.Length..].Trim();

            if (!payload.StartsWith(NodeDeployment.ExitMarker, StringComparison.Ordinal))
                continue;

            var value = payload[NodeDeployment.ExitMarker.Length..].Trim();

            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code)
                ? code
                : null;
        }

        return null;
    }

    /// <summary>
    /// Строки состояния контейнеров из общего ответа: только помеченные <see cref="StatusMarker"/>.
    /// </summary>
    private static string StatusLines(string output)
    {
        var lines = new List<string>();

        foreach (var line in output.Split('\n'))
        {
            var trimmed = line.TrimStart();

            if (trimmed.StartsWith(StatusMarker, StringComparison.Ordinal))
                lines.Add(trimmed[StatusMarker.Length..]);
        }

        return string.Join('\n', lines);
    }
}
