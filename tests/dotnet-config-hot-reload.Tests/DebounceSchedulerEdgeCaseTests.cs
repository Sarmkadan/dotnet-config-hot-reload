using ConfigHotReload;

namespace ConfigHotReload.Tests;

public class DebounceSchedulerEdgeCaseTests
{
    private static readonly TimeSpan Window = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan ArmedWindow = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan ParkedWindow = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(5);

    [Fact]
    public void Constructor_NegativeWindow_ThrowsArgumentOutOfRange()
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            _ = new DebounceScheduler(TimeSpan.FromMilliseconds(-1), _ => Task.CompletedTask);
        });

        Assert.Equal("window", ex.ParamName);
    }

    [Fact]
    public void Constructor_NullAction_ThrowsArgumentNull()
    {
        var ex = Assert.Throws<ArgumentNullException>(() =>
        {
            _ = new DebounceScheduler(Window, null!);
        });

        Assert.Equal("action", ex.ParamName);
    }

    [Fact]
    public async Task Constructor_ZeroWindow_IsAccepted_AndRunsPromptly()
    {
        var ran = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var scheduler = new DebounceScheduler(TimeSpan.Zero, _ =>
        {
            ran.TrySetResult();
            return Task.CompletedTask;
        });

        scheduler.Trigger();

        await ran.Task.WaitAsync(Bound);
    }

    [Fact]
    public async Task Trigger_AfterDispose_DoesNothing()
    {
        int runs = 0;
        var scheduler = new DebounceScheduler(Window, _ =>
        {
            Interlocked.Increment(ref runs);
            return Task.CompletedTask;
        });
        scheduler.Dispose();

        Exception? error = Record.Exception(() => scheduler.Trigger());
        await Task.Delay(TimeSpan.FromMilliseconds(100));

        Assert.Null(error);
        Assert.Equal(0, Volatile.Read(ref runs));
    }

    [Fact]
    public void Dispose_Twice_DoesNotThrow()
    {
        var scheduler = new DebounceScheduler(Window, _ => Task.CompletedTask);

        Exception? error = Record.Exception(() =>
        {
            scheduler.Dispose();
            scheduler.Dispose();
        });

        Assert.Null(error);
    }

    [Fact]
    public void WaitForIdle_NothingPending_IsAlreadyCompleted()
    {
        using var scheduler = new DebounceScheduler(Window, _ => Task.CompletedTask);

        Task idle = scheduler.WaitForIdleAsync();

        Assert.True(idle.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task WaitForIdle_WhileArmed_IsNotCompleted_ThenCompletesAfterRun()
    {
        var ran = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var scheduler = new DebounceScheduler(ArmedWindow, _ =>
        {
            ran.TrySetResult();
            return Task.CompletedTask;
        });

        scheduler.Trigger();
        Task idle = scheduler.WaitForIdleAsync();

        Assert.False(idle.IsCompleted);

        await ran.Task.WaitAsync(Bound);
        await idle.WaitAsync(Bound);
    }

    [Fact]
    public async Task WaitForIdle_WhileActionRunning_IsNotCompleted()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var scheduler = new DebounceScheduler(Window, async _ =>
        {
            started.TrySetResult();
            await release.Task;
        });

        scheduler.Trigger();
        await started.Task.WaitAsync(Bound);

        Task idle = scheduler.WaitForIdleAsync();

        Assert.False(idle.IsCompleted);

        release.TrySetResult();
        await idle.WaitAsync(Bound);
    }

    [Fact]
    public async Task WaitForIdle_CancelledToken_ThrowsOperationCanceled()
    {
        using var scheduler = new DebounceScheduler(ParkedWindow, _ => Task.CompletedTask);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        scheduler.Trigger();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scheduler.WaitForIdleAsync(cts.Token));
    }

    [Fact]
    public async Task WaitForIdle_DisposeWhileArmed_Completes()
    {
        int runs = 0;
        var scheduler = new DebounceScheduler(ParkedWindow, _ =>
        {
            Interlocked.Increment(ref runs);
            return Task.CompletedTask;
        });

        scheduler.Trigger();
        Task idle = scheduler.WaitForIdleAsync();

        Assert.False(idle.IsCompleted);

        scheduler.Dispose();
        await idle.WaitAsync(Bound);

        Assert.Equal(0, Volatile.Read(ref runs));
    }

    [Fact]
    public async Task Dispose_DuringRun_CancelsActionToken_AndDoesNotReportCancellation()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int errorCount = 0;
        var scheduler = new DebounceScheduler(
            Window,
            async ct =>
            {
                started.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }
                catch (OperationCanceledException)
                {
                    observed.TrySetResult();
                    throw;
                }
            },
            _ => Interlocked.Increment(ref errorCount));

        scheduler.Trigger();
        await started.Task.WaitAsync(Bound);

        scheduler.Dispose();
        await observed.Task.WaitAsync(Bound);

        // The scheduler's catch runs after the action's exception propagates, and nothing signals that point.
        // This short grace period only gives a wrongly routed error a chance to show up; it cannot cause a failure.
        await Task.Delay(TimeSpan.FromMilliseconds(100));

        Assert.Equal(0, Volatile.Read(ref errorCount));
    }

    [Fact]
    public async Task ActionThrows_WithoutOnError_SchedulerStillRunsNextTrigger()
    {
        int runs = 0;
        var secondRan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var scheduler = new DebounceScheduler(Window, async _ =>
        {
            if (Interlocked.Increment(ref runs) == 1)
            {
                await Task.Yield();
                throw new InvalidOperationException("boom");
            }

            secondRan.TrySetResult();
        });

        scheduler.Trigger();
        await scheduler.WaitForIdleAsync().WaitAsync(Bound);

        scheduler.Trigger();
        await secondRan.Task.WaitAsync(Bound);
        await scheduler.WaitForIdleAsync().WaitAsync(Bound);

        Assert.Equal(2, Volatile.Read(ref runs));
    }

    [Fact]
    public async Task OnErrorReceivesOriginalException()
    {
        var thrown = new InvalidOperationException("boom");
        var errors = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var scheduler = new DebounceScheduler(
            Window,
            async _ =>
            {
                await Task.Yield();
                throw thrown;
            },
            ex => errors.TrySetResult(ex));

        scheduler.Trigger();

        Exception error = await errors.Task.WaitAsync(Bound);

        Assert.Same(thrown, error);
    }
}
