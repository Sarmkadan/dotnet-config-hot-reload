using ConfigHotReload;

namespace ConfigHotReload.Tests;

public class DebounceSchedulerTests
{
    private static readonly TimeSpan Window = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan LongWindow = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(2);

    [Fact]
    public async Task FiveRapidTriggers_WithinWindow_RunActionOnce()
    {
        var counter = new RunCounter();
        using var scheduler = new DebounceScheduler(Window, _ => { counter.Increment(); return Task.CompletedTask; });

        for (int i = 0; i < 5; i++)
        {
            scheduler.Trigger();
        }

        await counter.WaitForCountAsync(1).WaitAsync(WaitLimit);
        await scheduler.WaitForIdleAsync(Limit());
        await Task.Delay(Window * 4);

        Assert.Equal(1, counter.Count);
    }

    [Fact]
    public async Task TriggersSeparatedByMoreThanWindow_RunActionTwice()
    {
        var counter = new RunCounter();
        using var scheduler = new DebounceScheduler(Window, _ => { counter.Increment(); return Task.CompletedTask; });

        scheduler.Trigger();
        await counter.WaitForCountAsync(1).WaitAsync(WaitLimit);

        await Task.Delay(Window * 2);
        scheduler.Trigger();
        await counter.WaitForCountAsync(2).WaitAsync(WaitLimit);
        await scheduler.WaitForIdleAsync(Limit());

        Assert.Equal(2, counter.Count);
    }

    [Fact]
    public async Task Dispose_BeforeWindowElapses_PreventsRun()
    {
        var counter = new RunCounter();
        var scheduler = new DebounceScheduler(LongWindow, _ => { counter.Increment(); return Task.CompletedTask; });

        scheduler.Trigger();
        scheduler.Dispose();
        await Task.Delay(LongWindow * 2);

        Assert.Equal(0, counter.Count);
    }

    [Fact]
    public async Task ActionException_IsRoutedToOnError_AndSchedulerStaysUsable()
    {
        var counter = new RunCounter();
        var errors = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var scheduler = new DebounceScheduler(
            Window,
            async _ =>
            {
                if (counter.Increment() == 1)
                {
                    await Task.Yield();
                    throw new InvalidOperationException("boom");
                }
            },
            ex => errors.TrySetResult(ex));

        scheduler.Trigger();
        Exception error = await errors.Task.WaitAsync(WaitLimit);

        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal("boom", error.Message);

        scheduler.Trigger();
        await counter.WaitForCountAsync(2).WaitAsync(WaitLimit);
        await scheduler.WaitForIdleAsync(Limit());

        Assert.Equal(2, counter.Count);
    }

    [Fact]
    public async Task TriggerDuringExecution_SchedulesExactlyOneAdditionalRun_WithoutOverlap()
    {
        var counter = new RunCounter();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int inFlight = 0;
        int overlaps = 0;

        using var scheduler = new DebounceScheduler(Window, async _ =>
        {
            if (Interlocked.Increment(ref inFlight) > 1)
            {
                Interlocked.Increment(ref overlaps);
            }

            try
            {
                if (counter.Increment() == 1)
                {
                    started.TrySetResult();
                    await release.Task;
                }
            }
            finally
            {
                Interlocked.Decrement(ref inFlight);
            }
        });

        try
        {
            scheduler.Trigger();
            await started.Task.WaitAsync(WaitLimit);

            // Several triggers while the first run is blocked; the window expires mid-run.
            scheduler.Trigger();
            scheduler.Trigger();
            scheduler.Trigger();
            await Task.Delay(Window * 3);
        }
        finally
        {
            release.TrySetResult();
        }

        await scheduler.WaitForIdleAsync(Limit());

        Assert.Equal(2, counter.Count);
        Assert.Equal(0, overlaps);
    }

    private static CancellationToken Limit() => new CancellationTokenSource(WaitLimit).Token;

    /// <summary>
    /// Counts action invocations and lets a test await until a given count is reached.
    /// </summary>
    private sealed class RunCounter
    {
        private readonly object _gate = new();
        private readonly List<(int Target, TaskCompletionSource Tcs)> _waiters = new();
        private int _count;

        public int Count
        {
            get
            {
                lock (_gate)
                {
                    return _count;
                }
            }
        }

        public int Increment()
        {
            lock (_gate)
            {
                _count++;

                for (int i = _waiters.Count - 1; i >= 0; i--)
                {
                    if (_count >= _waiters[i].Target)
                    {
                        _waiters[i].Tcs.TrySetResult();
                        _waiters.RemoveAt(i);
                    }
                }

                return _count;
            }
        }

        public Task WaitForCountAsync(int target)
        {
            lock (_gate)
            {
                if (_count >= target)
                {
                    return Task.CompletedTask;
                }

                var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _waiters.Add((target, tcs));
                return tcs.Task;
            }
        }
    }
}
