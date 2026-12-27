using System;
using System.Collections.Concurrent;
using System.Threading;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Models;

namespace DoubleHop.Core.Monitoring;

/// <summary>
/// Замер загрузки узлов: одна SSH-команда на узел, без привязки к UI.
/// </summary>
/// <remarks>
/// <para>
/// Логика замера живёт здесь, а не в слое представления: тем же кодом пользуются настольное
/// приложение и мобильное, а тесты обходятся без экрана и без потока диспетчера.
/// Публикация результата — забота вызывающего: WPF маршалит в диспетчер, MAUI — в
/// <c>MainThread</c>, и это единственное, что у них различается.
/// </para>
/// <para>
/// Прошлый замер хранится по каждому узлу отдельно: загрузка процессора считается как
/// приращение счётчиков между двумя замерами, поэтому первый круг её не даёт.
/// </para>
/// </remarks>
public sealed class ResourcePoller
{
    private readonly ISshSessions _sessions;
    private readonly TimeSpan _commandTimeout;

    /// <summary>Предыдущий замер по узлам; потокобезопасно, потому что узлы опрашиваются параллельно.</summary>
    private readonly ConcurrentDictionary<Guid, ResourceSample> _previous = new();

    /// <param name="sessions">Сессии узлов: у каждого замера своё короткое соединение.</param>
    /// <param name="commandTimeout">Таймаут одной команды; <c>null</c> — таймаут сессий.</param>
    public ResourcePoller(ISshSessions sessions, TimeSpan? commandTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        _sessions = sessions;
        _commandTimeout = commandTimeout ?? TimeSpan.FromSeconds(15);
    }

    /// <summary>
    /// Замер одного узла; <c>null</c> — померить не удалось (узел не пустил, команда не ответила,
    /// ответ не разобрался).
    /// </summary>
    /// <remarks>
    /// Исключения наружу не выходят: опрос — вспомогательная функция, и недоступный узел
    /// не должен ломать показ остальных. Причина попадает в <paramref name="onError"/>,
    /// если обработчик передан.
    /// </remarks>
    /// <param name="node">Узел с адресом и доступом по SSH.</param>
    /// <param name="onError">Куда сообщить причину неудачи; <c>null</c> — не сообщать.</param>
    /// <param name="token">
    /// Отмена: проверяется до подключения. Уход с экрана не должен ждать таймаута сессии.
    /// </param>
    public NodeResources? Measure(
        VpsViewModels node,
        Action<VpsViewModels, Exception>? onError = null,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(node);

        // Отмена проверяется до подключения: открывать SSH ради результата, который уже
        // не нужен, значит занимать канал и тратить батарею.
        token.ThrowIfCancellationRequested();

        ResourceSample sample;

        try
        {
            using var session = _sessions.Connect(node);
            var result = session.Run(ResourceProbe.Command, _commandTimeout);

            if (!result.Success || !ResourceProbe.TryParse(result.Output, out sample))
                return null;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Отмена извне — не «узел недоступен»: вызывающий уже ушёл, отчитываться не перед кем.
            throw;
        }
        catch (OperationCanceledException)
        {
            // Истёк таймаут сессии: для экрана это обычная недоступность узла.
            return null;
        }
        catch (Exception exception)
        {
            onError?.Invoke(node, exception);
            return null;
        }

        _previous.TryGetValue(node.Id, out var previous);
        _previous[node.Id] = sample;

        return ResourceProbe.Combine(previous, sample);
    }

    /// <summary>Забывает прошлый замер узла: после перезагрузки узла загрузку CPU считать не из чего.</summary>
    public void Forget(VpsViewModels node)
    {
        ArgumentNullException.ThrowIfNull(node);
        _previous.TryRemove(node.Id, out _);
    }

    /// <summary>Забывает все прошлые замеры (например, при закрытии проекта).</summary>
    public void ForgetAll() => _previous.Clear();
}
