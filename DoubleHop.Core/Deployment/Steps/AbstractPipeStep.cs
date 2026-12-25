using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Localization;
using DoubleHop.Core.Mvvm;

namespace DoubleHop.Core.Deployment.Steps;

public abstract class AbstractPipeStep: ObservableObject
{
    private readonly object _startupLocker = new object();

    /// <summary>Шаги, которые зависят от этого (обратное ребро графа).</summary>
    private readonly HashSet<AbstractPipeStep> _dependentSteps = [];

    /// <summary>Сигнал «шаг дошёл до терминального состояния» — на него опирается ожидание пайпа.</summary>
    private TaskCompletionSource<PipeStepStatus> _finished = CreateSignal();

    /// <summary>
    /// Контекст, в котором поднимается <c>PropertyChanged</c>.
    /// </summary>
    /// <remarks>
    /// Захватывается при создании шага, а не читается в момент события: к моменту, когда
    /// шаг меняет статус в продолжении <c>await</c>, текущего контекста там уже нет —
    /// нужен контекст того потока, где строили граф (UI-диспетчер). Если шаг создан
    /// без контекста (тесты), события идут в потоке вызывающего, как раньше.
    /// </remarks>
    protected override SynchronizationContext? NotificationContext => _notificationContext;

    private readonly SynchronizationContext? _notificationContext = SynchronizationContext.Current;

    /// <summary>Шаги, зависящие от этого.</summary>
    public AbstractPipeStep[] GetDependentSteps() => _dependentSteps.ToArray();

    /// <summary>
    /// Завершится, когда шаг дойдёт до терминального состояния
    /// (<see cref="PipeStepStatus.Complete"/> / <see cref="PipeStepStatus.Canceled"/> /
    /// <see cref="PipeStepStatus.Error"/> / <see cref="PipeStepStatus.Lorn"/>).
    /// </summary>
    /// <remarks>
    /// Ожидание, построенное на событиях, зависело бы от того, синхронно ли они доставлены,
    /// а при маршалинге в диспетчер они приходят позже. Сигнал от этого не зависит.
    /// </remarks>
    public Task<PipeStepStatus> Finished => _finished.Task;

    /// <summary>Шаг уже в терминальном состоянии — дальше по графу он не поедет.</summary>
    public bool IsFinished => _finished.Task.IsCompleted;

    /// <summary>Заголовок шага для журнала и будущей графики.</summary>
    public virtual string Title => GetType().Name;

    /// <summary>
    /// Пояснение к шагу для карточки: ошибка, если она есть, иначе то, что шаг выяснил.
    /// </summary>
    /// <remarks>
    /// Пока шаг не начинался, пояснения нет — карточка показывает только заголовок.
    /// Для пропущенных и прерванных шагов сообщение не про сам шаг, а про его судьбу.
    /// Текст берётся из файла языка в момент обращения; уже показанное пояснение при смене
    /// языка не переписывается — шаг к этому моменту завершён (правило F5).
    /// </remarks>
    public virtual string? Detail => Status switch
    {
        PipeStepStatus.Lorn => Localizer.T("Steps.Detail.Lorn"),
        PipeStepStatus.Canceled => Localizer.T("Steps.Detail.Canceled"),
        _ => Exception?.Message,
    };

    public bool IsRunning => !(_currentTask?.IsCompleted ?? true);

    public bool IsDependsOnComplete =>
        DependsOn.All(x => x.Status == PipeStepStatus.Complete);

    public bool CanRun =>
        !IsRunning &&
        IsDependsOnComplete &&
        IsReadyRun;

    public bool IsReadyRun =>
        Status is PipeStepStatus.Wait or PipeStepStatus.StartingUp or PipeStepStatus.Blocked;

    public bool IsRun =>
        Status is PipeStepStatus.Running or PipeStepStatus.StartingUp;

    /// <summary>Зависимость завершилась так, что зависимые уже не поедут.</summary>
    public bool IsFailed =>
        Status is PipeStepStatus.Error or PipeStepStatus.Canceled or PipeStepStatus.Lorn;

    public AbstractPipeStep[] DependsOn
    {
        get;
        init
        {
            field = value;
            foreach (var dependOn in value)
            {
                dependOn._dependentSteps.Add(this);

                dependOn.PropertyChanged += (d, args) =>
                {
                    if (args.PropertyName == nameof(Status) &&
                        d is AbstractPipeStep dependPipe )
                    {
                        try
                        {
                            TryRun(dependPipe);
                        }
                        catch (Exception ex)
                        {
                            // Ошибка обработчика — это ошибка ЭТОГО шага (зависимость уже
                            // отработала), поэтому чиним себя, а не зависимость.
                            Exception = ex;
                            SetStatus(PipeStepStatus.Error);
                        }
                    }
                };
            }
        }
    } = [];

    private void TryRun(AbstractPipeStep dependPipe)
    {
        // Зависимость поехала — показываем, что ждём её готовности.
        if (dependPipe.IsRun && Status == PipeStepStatus.Wait)
            lock (_startupLocker)
                if (dependPipe.IsRun && Status == PipeStepStatus.Wait)
                    SetStatus(PipeStepStatus.Blocked);

        // Зависимость упала или отменена — этот шаг уже не поедет никогда: фиксируем
        // терминальное состояние, иначе ожидание пайпа повиснет на нём.
        if (dependPipe.IsFailed && !IsFinished)
            lock (_startupLocker)
                if (dependPipe.IsFailed && !IsFinished)
                {
                    SetStatus(PipeStepStatus.Lorn);
                    ChildToLorn(GetDependentSteps());
                    return;
                }

        var isCancellationRequested = dependPipe.CancellationToken?.IsCancellationRequested == true;

        if (!isCancellationRequested && CanRun)
            lock (_startupLocker)
                if (!isCancellationRequested && CanRun)
                {
                    SetStatus(PipeStepStatus.StartingUp);
                    _currentTask = Run(dependPipe.CancellationToken ?? System.Threading.CancellationToken.None);
                }
    }

    public PipeStepStatus Status
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
                OnStepStateChanged();
        }
    } = PipeStepStatus.Wait;

    private CancellationToken? CancellationToken { get; set; }

    private Task? _currentTask;

    public Exception? Exception
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
                OnStepStateChanged();
        }
    }

    /// <summary>
    /// Поднимает события для вычисляемых свойств, которые зависят от статуса и ошибки.
    /// </summary>
    /// <remarks>
    /// <see cref="Detail"/> и <see cref="IsFailed"/> вычисляются из состояния шага, а привязка
    /// обновляется только по событию со своим именем. Без этого пояснение в карточке шага
    /// не появлялось бы вовсе: текст ошибки уже был, но карточка о нём не узнавала.
    /// </remarks>
    private void OnStepStateChanged()
    {
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(IsFailed));
    }

    /// <summary>Сбрасывает шаг к новому прогону: статус, ошибку и сигнал завершения.</summary>
    /// <remarks>
    /// Сигнал пересоздаётся только у незавершённых шагов: уже завершённые остаются
    /// терминальными, и ожидание пайпа не должно их ждать заново.
    /// </remarks>
    internal void Reset()
    {
        Exception = null;

        if (Status == PipeStepStatus.Complete)
            return;

        _finished = CreateSignal();
        SetStatus(PipeStepStatus.Wait);
    }

    internal async Task Run(CancellationToken cancellationToken)
    {
        if (!IsDependsOnComplete)
        {
            Exception = new DeploymentException(Localizer.T("Steps.Error.DependenciesNotComplete"));
            SetStatus(PipeStepStatus.Error);
            return;
        }

        if (!IsReadyRun)
        {
            Exception = new DeploymentException(
                Localizer.F("Steps.Error.NotReady", ("status", Status)));
            SetStatus(PipeStepStatus.Error);
            return;
        }

        if (!CanRun)
        {
            Exception = new DeploymentException(Localizer.T("Steps.Error.ConditionsNotMet"));
            SetStatus(PipeStepStatus.Error);
            return;
        }

        CancellationToken = cancellationToken;

        try
        {
            SetStatus(PipeStepStatus.Running);
            _currentTask = RunStepPipe(cancellationToken);
            await _currentTask;
            SetStatus(cancellationToken.IsCancellationRequested
                ? PipeStepStatus.Canceled
                : PipeStepStatus.Complete);
        }
        catch (OperationCanceledException)
        {
            SetStatus(PipeStepStatus.Canceled);
        }
        catch (Exception ex)
        {
            Exception = ex;
            SetStatus(PipeStepStatus.Error);
        }
        finally
        {
            // Ожидание графа больше не висит на _currentTask у детей: у каждого шага есть
            // собственный сигнал, поэтому отдельный проход по зависимым не нужен.
            if (IsFailed)
                ChildToLorn(GetDependentSteps());
        }
    }

    /// <summary>Переводит зависимые шаги в <see cref="PipeStepStatus.Lorn"/>: они уже не поедут.</summary>
    private void ChildToLorn(AbstractPipeStep[] children)
    {
        foreach (var child in children)
        {
            if (child.IsFinished)
                continue;

            child.SetStatus(PipeStepStatus.Lorn);
            ChildToLorn(child.GetDependentSteps());
        }
    }

    /// <summary>
    /// Единственное место смены статуса: меняет состояние и, если оно терминальное,
    /// отпускает <see cref="Finished"/>.
    /// </summary>
    private void SetStatus(PipeStepStatus status)
    {
        Status = status;

        if (status is PipeStepStatus.Complete or PipeStepStatus.Canceled
            or PipeStepStatus.Error or PipeStepStatus.Lorn)
            _finished.TrySetResult(status);
    }

    private static TaskCompletionSource<PipeStepStatus> CreateSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    protected abstract Task RunStepPipe(CancellationToken cancellationToken);

    /// <summary>
    /// Прогон тела шага мимо графа: нужен тестам, чтобы проверить сам шаг.
    /// </summary>
    /// <remarks>
    /// Открыт сборке тестов: <see cref="Run"/> превращает ошибку в статус шага, а тестам
    /// нужен именно текст исключения и его тип. Статусы и зависимости здесь не трогаются.
    /// </remarks>
    internal Task RunBodyAsync(CancellationToken cancellationToken) => RunStepPipe(cancellationToken);
}
