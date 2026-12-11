using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace ConfigHotReload.Tests;

public class HotReloadOptionsMonitorConcurrencyTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    private sealed class PairOptions
    {
        public int A { get; set; }
        public int B { get; set; }
    }

    /// <summary>
    /// Provider whose pair can be replaced between reloads. <see cref="SetPair"/> swaps the whole backing
    /// dictionary in one assignment and never raises a reload, so the monitor only sees new values when a
    /// writer calls <see cref="HotReloadOptionsMonitor{TOptions}.ReloadAsync"/>.
    /// </summary>
    private sealed class PairProvider : ConfigurationProvider
    {
        public PairProvider() => SetPair(0);

        public void SetPair(int n)
        {
            string text = n.ToString(CultureInfo.InvariantCulture);
            Data = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["A"] = text,
                ["B"] = text,
            };
        }
    }

    private sealed class PairSource : IConfigurationSource
    {
        public PairSource(PairProvider provider) => Provider = provider;

        public PairProvider Provider { get; }

        public IConfigurationProvider Build(IConfigurationBuilder builder) => Provider;
    }

    private static (PairProvider Provider, IConfigurationRoot Root) CreateConfig()
    {
        var provider = new PairProvider();
        IConfigurationRoot root = new ConfigurationBuilder().Add(new PairSource(provider)).Build();
        return (provider, root);
    }

    /// <summary>Starts <paramref name="count"/> dedicated threads that all wait on <paramref name="gate"/>.</summary>
    private static Task<T>[] StartTogether<T>(int count, Func<int, T> body, Task gate)
    {
        var tasks = new Task<T>[count];
        for (int i = 0; i < count; i++)
        {
            int index = i;
            tasks[i] = Task.Factory.StartNew(
                () =>
                {
                    gate.Wait();
                    return body(index);
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
        }

        return tasks;
    }

    /// <summary>
    /// Runs one reload on the calling thread. <see cref="HotReloadOptionsMonitor{TOptions}.ReloadAsync"/> completes
    /// synchronously, so blocking on its result only covers the bind and publish work.
    /// </summary>
    private static ConfigChangeSet<PairOptions>? ReloadNow(HotReloadOptionsMonitor<PairOptions> monitor) =>
        monitor.ReloadAsync().GetAwaiter().GetResult();

    /// <summary>
    /// Sets a distinct pair per writer and iteration, then reloads; returns the change sets it committed.
    /// When <paramref name="providerLock"/> is given, each SetPair+reload pair runs under it. See
    /// <see cref="ConcurrentReaders_NeverObserveTornOptions"/> for why.
    /// </summary>
    private static List<ConfigChangeSet<PairOptions>> Write(
        HotReloadOptionsMonitor<PairOptions> monitor,
        PairProvider provider,
        int writer,
        int reloads,
        object? providerLock = null)
    {
        var committed = new List<ConfigChangeSet<PairOptions>>();
        for (int i = 0; i < reloads; i++)
        {
            ConfigChangeSet<PairOptions>? change;
            if (providerLock is null)
            {
                provider.SetPair(writer * 100_000 + i + 1);
                change = ReloadNow(monitor);
            }
            else
            {
                lock (providerLock)
                {
                    provider.SetPair(writer * 100_000 + i + 1);
                    change = ReloadNow(monitor);
                }
            }

            if (change is not null)
            {
                committed.Add(change);
            }
        }

        return committed;
    }

    [Fact]
    public async Task ConcurrentReloads_VersionsAreUniqueAndGapless()
    {
        var (provider, root) = CreateConfig();
        using var monitor = new HotReloadOptionsMonitor<PairOptions>(root);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<List<ConfigChangeSet<PairOptions>>>[] writers = StartTogether(
            4, w => Write(monitor, provider, w, 200), gate.Task);
        gate.SetResult();
        List<ConfigChangeSet<PairOptions>>[] results = await Task.WhenAll(writers).WaitAsync(Bound);

        List<long> versions = results.SelectMany(r => r).Select(c => c.Version).OrderBy(v => v).ToList();
        int count = versions.Count;
        Assert.True(count > 0);
        Assert.Equal(Enumerable.Range(2, count).Select(v => (long)v), versions);
        Assert.Equal(1L + count, monitor.Version);
    }

    [Fact]
    public async Task ConcurrentReaders_NeverObserveTornOptions()
    {
        const int MinReadsPerReader = 2_500;
        var (provider, root) = CreateConfig();
        using var monitor = new HotReloadOptionsMonitor<PairOptions>(root);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var providerLock = new object();
        int writersRunning = 2;

        Task<List<ConfigChangeSet<PairOptions>>>[] writers = StartTogether(
            2,
            w =>
            {
                try
                {
                    return Write(monitor, provider, w, 300, providerLock);
                }
                finally
                {
                    Interlocked.Decrement(ref writersRunning);
                }
            },
            gate.Task);

        Task<(long Reads, long Torn)>[] readers = StartTogether(4, _ =>
        {
            long reads = 0;
            long torn = 0;
            while (reads < MinReadsPerReader || Volatile.Read(ref writersRunning) > 0)
            {
                PairOptions value = monitor.CurrentValue;
                if (value.A != value.B)
                {
                    torn++;
                }

                reads++;
            }

            return (reads, torn);
        }, gate.Task);

        gate.SetResult();
        await Task.WhenAll(writers).WaitAsync(Bound);
        (long Reads, long Torn)[] outcomes = await Task.WhenAll(readers).WaitAsync(Bound);

        Assert.Equal(0, outcomes.Sum(o => o.Torn));
        Assert.True(outcomes.Sum(o => o.Reads) >= 10_000);
    }

    [Fact]
    public async Task ReturnedChangeSets_ChainCorrectly()
    {
        var (provider, root) = CreateConfig();
        using var monitor = new HotReloadOptionsMonitor<PairOptions>(root);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<List<ConfigChangeSet<PairOptions>>>[] writers = StartTogether(
            4, w => Write(monitor, provider, w, 100), gate.Task);
        gate.SetResult();
        List<ConfigChangeSet<PairOptions>>[] results = await Task.WhenAll(writers).WaitAsync(Bound);

        List<ConfigChangeSet<PairOptions>> ordered = results.SelectMany(r => r).OrderBy(c => c.Version).ToList();
        Assert.True(ordered.Count > 1);
        for (int i = 1; i < ordered.Count; i++)
        {
            Assert.Equal(ordered[i - 1].Version + 1, ordered[i].Version);
            Assert.True(
                ReferenceEquals(ordered[i - 1].Current, ordered[i].Previous),
                $"Change set {ordered[i].Version} does not chain from version {ordered[i - 1].Version}.");
        }
    }

    [Fact]
    public async Task Version_ObservedByReader_IsMonotonic()
    {
        var (provider, root) = CreateConfig();
        using var monitor = new HotReloadOptionsMonitor<PairOptions>(root);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int writersRunning = 2;

        Task<List<ConfigChangeSet<PairOptions>>>[] writers = StartTogether(
            2,
            w =>
            {
                try
                {
                    return Write(monitor, provider, w, 300);
                }
                finally
                {
                    Interlocked.Decrement(ref writersRunning);
                }
            },
            gate.Task);

        Task<List<long>> reader = StartTogether(1, _ =>
        {
            var samples = new List<long>();
            while (Volatile.Read(ref writersRunning) > 0 || samples.Count < 1_000)
            {
                samples.Add(monitor.Version);
            }

            return samples;
        }, gate.Task)[0];

        gate.SetResult();
        await Task.WhenAll(writers).WaitAsync(Bound);
        List<long> samples = await reader.WaitAsync(Bound);

        for (int i = 1; i < samples.Count; i++)
        {
            Assert.True(samples[i] >= samples[i - 1], $"Version went from {samples[i - 1]} to {samples[i]}.");
        }

        Assert.True(samples.Count > 0);
        Assert.True(samples[^1] <= monitor.Version);
    }

    [Fact]
    public async Task ConcurrentSubscribeAndUnsubscribe_DuringReloads_DoesNotThrow()
    {
        const int ChurnIterations = 200;
        var (provider, root) = CreateConfig();
        using var monitor = new HotReloadOptionsMonitor<PairOptions>(root);
        int permanentCalls = 0;
        using IDisposable permanent = monitor.OnChange(_ => Interlocked.Increment(ref permanentCalls));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<List<ConfigChangeSet<PairOptions>>>[] writers = StartTogether(
            1, _ => Write(monitor, provider, 1, 200), gate.Task);
        Task<int>[] churners = StartTogether(3, _ =>
        {
            for (int i = 0; i < ChurnIterations; i++)
            {
                IDisposable handle = monitor.OnChange(_ => { });
                handle.Dispose();
            }

            return ChurnIterations;
        }, gate.Task);

        gate.SetResult();
        await Task.WhenAll(churners).WaitAsync(Bound);
        List<ConfigChangeSet<PairOptions>>[] committed = await Task.WhenAll(writers).WaitAsync(Bound);

        Assert.Equal(committed[0].Count, Volatile.Read(ref permanentCalls));
    }

    [Fact]
    public async Task DisposeDuringReloads_LeavesConsistentState()
    {
        const int MinVersionBeforeDispose = 10;
        var (provider, root) = CreateConfig();
        var monitor = new HotReloadOptionsMonitor<PairOptions>(root);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var providerLock = new object();

        Task<List<ConfigChangeSet<PairOptions>>>[] writers = StartTogether(2, w =>
        {
            var committed = new List<ConfigChangeSet<PairOptions>>();
            for (int i = 0; i < 300; i++)
            {
                try
                {
                    lock (providerLock)
                    {
                        provider.SetPair(w * 100_000 + i + 1);
                        ConfigChangeSet<PairOptions>? change = ReloadNow(monitor);
                        if (change is not null)
                        {
                            committed.Add(change);
                        }
                    }
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
            }

            return committed;
        }, gate.Task);

        Task<int>[] disposer = StartTogether(1, _ =>
        {
            for (int spin = 0; spin < 1_000_000 && monitor.Version < MinVersionBeforeDispose; spin++)
            {
                Thread.Yield();
            }

            monitor.Dispose();
            return 0;
        }, gate.Task);

        gate.SetResult();
        await Task.WhenAll(disposer).WaitAsync(Bound);
        await Task.WhenAll(writers).WaitAsync(Bound);

        PairOptions value = monitor.CurrentValue;
        Assert.Equal(value.A, value.B);

        long before = monitor.Version;
        await Task.Delay(50);
        Assert.Equal(before, monitor.Version);
    }

    [Fact]
    public async Task ConcurrentNoOpReloads_DoNotBumpVersion()
    {
        var (_, root) = CreateConfig();
        using var monitor = new HotReloadOptionsMonitor<PairOptions>(root);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<int>[] reloaders = StartTogether(8, _ =>
        {
            int nonNull = 0;
            for (int i = 0; i < 50; i++)
            {
                if (ReloadNow(monitor) is not null)
                {
                    nonNull++;
                }
            }

            return nonNull;
        }, gate.Task);

        gate.SetResult();
        int[] nonNullCounts = await Task.WhenAll(reloaders).WaitAsync(Bound);

        Assert.All(nonNullCounts, count => Assert.Equal(0, count));
        Assert.Equal(1, monitor.Version);
    }
}
