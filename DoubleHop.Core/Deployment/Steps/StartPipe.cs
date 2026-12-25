using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Steps;

public class StartPipe: AbstractPipeStep
{
    private readonly object _runPipeLocker = new object();

    public override string Title => Localizer.T("Steps.StartPipe.Title");

    /// <summary>Корень ничего не делает: он только точка входа для <see cref="RunPipe"/>.</summary>
    protected override Task RunStepPipe(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Корень и все шаги под ним — один раз, без повторных заходов.</summary>
    private AbstractPipeStep[] AllSteps()
    {
        var visited = new HashSet<AbstractPipeStep>();
        var queue = new Queue<AbstractPipeStep>();
        queue.Enqueue(this);

        while (queue.Count > 0)
        {
            var step = queue.Dequeue();
            if (!visited.Add(step))
                continue;

            foreach (var child in step.GetDependentSteps())
                queue.Enqueue(child);
        }

        return visited.ToArray();
    }

    /// <summary>Худший статус графа: значения перечисления идут по возрастанию «плохости».</summary>
    private static PipeStepStatus WorstStatus(IEnumerable<AbstractPipeStep> steps)
    {
        var result = PipeStepStatus.Complete;

        foreach (var step in steps)
            if (step.Status > result)
                result = step.Status;

        return result;
    }

    public async Task<PipeStepStatus> RunPipe(CancellationToken cancellationToken)
    {
        var steps = AllSteps();

        if (steps.Any(step => step.IsRunning))
            throw new DeploymentException("У пайпа сейчас есть запущенные шаги");

        lock (_runPipeLocker)
        {
            if (steps.Any(step => step.IsRunning))
                throw new DeploymentException("У пайпа сейчас есть запущенные шаги");

            // Сначала сбрасываем весь граф, потом запускаем: иначе шаг, чьи зависимости
            // ещё в старом статусе, стартовал бы по чужому событию.
            foreach (var step in steps)
                step.Reset();

            foreach (var step in steps)
                if (step.Status != PipeStepStatus.Complete && step.CanRun)
                    _ = step.Run(cancellationToken);
        }

        // Ждём весь граф, а не только запущенные шаги: остальные стартуют из событий
        // статуса, а при маршалинге уведомлений в диспетчер это происходит позже.
        // Шаг, которому не суждено поехать, получает Lorn и тоже терминален.
        await Task.WhenAll(steps.Select(step => step.Finished)).ConfigureAwait(false);

        return WorstStatus(steps);
    }
}
