using System;
using System.Threading;
using System.Threading.Tasks;

namespace DoubleHop.Core2.Deployment.Steps;

/// <summary>
/// Тестовый шаг пайпа: просто ждёт заданное время.
/// </summary>
/// <param name="wait">Сколько ждать.</param>
public class WaitPipePipeStep(TimeSpan wait): AbstractPipeStep
{
    public override string Title => $"Пауза {wait.TotalMilliseconds:F0} мс";

    protected override Task RunStepPipe(CancellationToken cancellationToken) =>
        wait > TimeSpan.Zero ? Task.Delay(wait, cancellationToken) : Task.CompletedTask;
}
