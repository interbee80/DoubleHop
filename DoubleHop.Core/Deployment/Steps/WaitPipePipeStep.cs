using System;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Steps;

/// <summary>
/// Тестовый шаг пайпа: просто ждёт заданное время.
/// </summary>
/// <param name="wait">Сколько ждать.</param>
public class WaitPipePipeStep(TimeSpan wait): AbstractPipeStep
{
    public override string Title => Localizer.F("Steps.WaitPipe.Title", ("milliseconds", wait.TotalMilliseconds.ToString("F0")));

    protected override Task RunStepPipe(CancellationToken cancellationToken) =>
        wait > TimeSpan.Zero ? Task.Delay(wait, cancellationToken) : Task.CompletedTask;
}
