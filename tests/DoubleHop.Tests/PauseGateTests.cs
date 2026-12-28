using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Monitoring;

namespace DoubleHop.Tests;

/// <summary>
/// Затвор расписания: пауза и возобновление периодической работы.
/// </summary>
/// <remarks>
/// Проверяется то, ради чего пауза сделана: свёрнутое приложение не ходит по узлам.
/// Без неё цикл опроса продолжал бы работать до заморозки процесса, и всё время между
/// сворачиванием и Doze уходило бы на SSH-подключения.
/// </remarks>
public sealed class PauseGateTests
{
    [Fact]
    [Trait("Purpose", "Закрытый затвор не пропускает работу: ожидание не завершается")]
    public async Task ClosedGateBlocks()
    {
        using var gate = new PauseGate();

        await gate.PauseAsync();

        var entered = false;
        var work = Task.Run(async () =>
        {
            await gate.WaitAsync(CancellationToken.None);
            entered = true;
        });

        // Даём работе шанс пройти дальше, если затвор её пропустил.
        await Task.Delay(200);

        Assert.False(entered, "закрытый затвор не пустил работу");
        Assert.False(work.IsCompleted, "ожидание продолжается");
        Assert.True(gate.IsPaused, "затвор помечен закрытым");
    }

    [Fact]
    [Trait("Purpose", "Возобновление пускает работу сразу, без остатка интервала")]
    public async Task ResumeOpensImmediately()
    {
        using var gate = new PauseGate();

        await gate.PauseAsync();

        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        _ = Task.Run(async () =>
        {
            await gate.WaitAsync(CancellationToken.None);
            entered.TrySetResult(true);
        });

        await Task.Delay(100);
        Assert.False(entered.Task.IsCompleted, "до возобновления работы нет");

        var stopwatch = Stopwatch.StartNew();
        gate.Resume();

        var finished = await Task.WhenAny(entered.Task, Task.Delay(2000));
        stopwatch.Stop();

        Assert.Same(entered.Task, finished);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1),
            $"работа возобновилась через {stopwatch.ElapsedMilliseconds} мс");
        Assert.False(gate.IsPaused, "пауза снята");
    }

    [Fact]
    [Trait("Purpose", "Повторные пауза и возобновление безопасны: события жизненного цикла приходят дважды")]
    public async Task RepeatedCallsAreSafe()
    {
        using var gate = new PauseGate();

        await gate.PauseAsync();
        await gate.PauseAsync();

        gate.Resume();
        gate.Resume();

        Assert.False(gate.IsPaused, "после двух возобновлений паузы нет");

        // Затвор действительно открыт: работа проходит.
        var passed = false;
        var work = Task.Run(async () =>
        {
            await gate.WaitAsync(CancellationToken.None);
            passed = true;
        });

        var finished = await Task.WhenAny(work, Task.Delay(2000));
        Assert.Same(work, finished);
        Assert.True(passed, "работа прошла через открытый затвор");
    }

    [Fact]
    [Trait("Purpose", "Отмена будит свёрнутый цикл: иначе остановка висела бы вечно")]
    public async Task CancellationReleasesWaiter()
    {
        using var gate = new PauseGate();
        using var cancellation = new CancellationTokenSource();

        await gate.PauseAsync();

        var wait = gate.WaitAsync(cancellation.Token);
        await Task.Delay(100);
        Assert.False(wait.IsCompleted, "ожидание продолжается");

        await cancellation.CancelAsync();

        var finished = await Task.WhenAny(wait, Task.Delay(2000));
        Assert.Same(wait, finished);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
    }

    [Fact]
    [Trait("Purpose", "Принудительное открытие снимает паузу: по остановке затвор не должен остаться закрытым")]
    public async Task ForceOpenClearsPause()
    {
        using var gate = new PauseGate();

        await gate.PauseAsync();
        Assert.True(gate.IsPaused, "закрыт");

        gate.ForceOpen();

        Assert.False(gate.IsPaused, "открыт принудительно");

        var work = gate.WaitAsync(CancellationToken.None);
        var finished = await Task.WhenAny(work, Task.Delay(2000));
        Assert.Same(work, finished);
    }

    [Fact]
    [Trait("Purpose", "От рождения затвор открыт: приложение стартует на экране")]
    public async Task StartsOpen()
    {
        using var gate = new PauseGate();

        Assert.False(gate.IsPaused, "паузы нет");

        var work = gate.WaitAsync(CancellationToken.None);
        var finished = await Task.WhenAny(work, Task.Delay(2000));

        Assert.Same(work, finished);
    }

    [Fact]
    [Trait("Purpose", "Пауза ждёт текущую работу, а не рвёт её: SSH-канал не остаётся полуоткрытым")]
    public async Task PauseWaitsForCurrentWork()
    {
        using var gate = new PauseGate();
        var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        // Работа «идёт»: вошла через TryEnter и ещё не вышла.
        Assert.True(gate.TryEnter(), "работа началась на открытом затворе");

        var work = Task.Run(async () =>
        {
            await finished.Task;
            gate.Exit();
        });

        await Task.Delay(100);

        var pause = gate.PauseAsync();
        await Task.Delay(300);

        Assert.False(pause.IsCompleted, "пауза ждёт, пока работа договорит");
        Assert.True(gate.IsPaused, "новые работы уже не пускаются");

        finished.SetResult(true);

        // Ждём завершения самой паузы. WhenAny возвращает Task, а pause — Task с результатом,
        // поэтому сравнивать их по ссылке нельзя: ждём паузу напрямую и ограничиваем время.
        var completed = await Task.WhenAny(pause, Task.Delay(3000));
        Assert.True(ReferenceEquals(completed, pause) || pause.IsCompleted,
            "пауза завершилась после того, как работа договорила");

        await pause;
        await work;
    }

    [Fact]
    [Trait("Purpose", "На закрытом затворе TryEnter не пускает работу: щели между проверкой и закрытием нет")]
    public async Task TryEnterRespectsPause()
    {
        using var gate = new PauseGate();

        Assert.True(gate.TryEnter(), "на открытом затворе работа начинается");
        gate.Exit();

        await gate.PauseAsync();

        Assert.False(gate.TryEnter(), "на закрытом затворе работа не начинается");
    }
}
