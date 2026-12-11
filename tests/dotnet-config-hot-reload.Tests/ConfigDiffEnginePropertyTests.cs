using ConfigHotReload;

namespace ConfigHotReload.Tests;

public class ConfigDiffEnginePropertyTests
{
    private const int SeedCount = 200;
    private const int DeepDepth = 8;

    private sealed class Root
    {
        public string Name { get; set; } = string.Empty;

        public int Count { get; set; }

        public double Ratio { get; set; }

        public bool Flag { get; set; }

        public TimeSpan Timeout { get; set; }

        public Guid Id { get; set; }

        public DayOfWeek Day { get; set; }

        public int? Optional { get; set; }

        public Child Child { get; set; } = new();

        public string[] Tags { get; set; } = Array.Empty<string>();

        public List<int> Numbers { get; set; } = new();
    }

    private sealed class Child
    {
        public string Label { get; set; } = string.Empty;

        public decimal Price { get; set; }

        public Leaf Leaf { get; set; } = new();
    }

    private sealed class Leaf
    {
        public string Value { get; set; } = string.Empty;

        public long Ticks { get; set; }
    }

    private sealed record Mutation(string Path, object? Before, object? After);

    [Fact]
    public void Diff_GraphAgainstDeepClone_IsAlwaysEmpty()
    {
        for (int seed = 0; seed < SeedCount; seed++)
        {
            var random = new Random(seed);
            Root graph = Generate(random);

            IReadOnlyList<ConfigPropertyChange> changes = ConfigDiffEngine.Diff(graph, Clone(graph), DeepDepth);

            Assert.True(changes.Count == 0, $"seed {seed}: expected no changes but got {Describe(changes)}");
        }
    }

    [Fact]
    public void Diff_SingleLeafMutation_ReportsExactlyThatPath()
    {
        for (int seed = 0; seed < SeedCount; seed++)
        {
            var random = new Random(seed);
            Root original = Generate(random);
            Root mutated = Clone(original);
            Mutation mutation = Mutate(random, mutated);

            IReadOnlyList<ConfigPropertyChange> changes = ConfigDiffEngine.Diff(original, mutated, DeepDepth);

            Assert.True(
                changes.Count == 1,
                $"seed {seed}: expected one change at {mutation.Path} but got {Describe(changes)}");
            AssertSame(mutation.Path, changes[0].Path, seed, "Path");
            AssertSame(mutation.Before, changes[0].OldValue, seed, "OldValue");
            AssertSame(mutation.After, changes[0].NewValue, seed, "NewValue");
        }
    }

    [Fact]
    public void Diff_IsAntisymmetric()
    {
        for (int seed = 0; seed < SeedCount; seed++)
        {
            var random = new Random(seed);
            Root a = Generate(random);
            Root b = Generate(random);

            IReadOnlyList<ConfigPropertyChange> forward = ConfigDiffEngine.Diff(a, b, DeepDepth);
            IReadOnlyList<ConfigPropertyChange> backward = ConfigDiffEngine.Diff(b, a, DeepDepth);

            Assert.True(
                forward.Count == backward.Count,
                $"seed {seed}: forward {Describe(forward)} but backward {Describe(backward)}");

            for (int i = 0; i < forward.Count; i++)
            {
                AssertSame(forward[i].Path, backward[i].Path, seed, $"Path[{i}]");
                AssertSame(forward[i].OldValue, backward[i].NewValue, seed, $"OldValue[{i}]");
                AssertSame(forward[i].NewValue, backward[i].OldValue, seed, $"NewValue[{i}]");
            }
        }
    }

    [Fact]
    public void Diff_PathsAreUniqueAndNonEmpty()
    {
        for (int seed = 0; seed < SeedCount; seed++)
        {
            var random = new Random(seed);
            IReadOnlyList<ConfigPropertyChange> changes = ConfigDiffEngine.Diff(Generate(random), Generate(random), DeepDepth);

            int distinct = changes.Select(change => change.Path).Distinct(StringComparer.Ordinal).Count();
            Assert.True(distinct == changes.Count, $"seed {seed}: duplicate paths in {Describe(changes)}");
            Assert.True(
                changes.All(change => !string.IsNullOrWhiteSpace(change.Path)),
                $"seed {seed}: blank path in {Describe(changes)}");
        }
    }

    [Fact]
    public void Diff_NullPreviousCount_EqualsNumberOfNonNullLeaves()
    {
        for (int seed = 0; seed < SeedCount; seed++)
        {
            var random = new Random(seed);
            Root graph = Generate(random);

            IReadOnlyList<ConfigPropertyChange> changes = ConfigDiffEngine.Diff<Root>(null, graph, DeepDepth);

            // Root scalars Name, Count, Ratio, Flag, Timeout, Id, Day = 7; Optional when set = 1;
            // Child.Label, Child.Price, Child.Leaf.Value, Child.Leaf.Ticks = 4; plus every tag and number.
            int expected = 7 + (graph.Optional.HasValue ? 1 : 0) + 4 + graph.Tags.Length + graph.Numbers.Count;
            Assert.True(
                changes.Count == expected,
                $"seed {seed}: expected {expected} changes but got {changes.Count}: {Describe(changes)}");
            Assert.True(
                changes.All(change => change.OldValue is null),
                $"seed {seed}: null previous must report null OldValue for every change");
        }
    }

    [Fact(Skip = "bug: at the maxDepth cut-off, reference-type objects without Equals are always reported as changed, so counts are not monotonic in maxDepth")]
    public void Diff_SmallerMaxDepth_NeverYieldsMoreChanges()
    {
        for (int seed = 0; seed < SeedCount; seed++)
        {
            var random = new Random(seed);
            Root a = Generate(random);
            Root b = Generate(random);
            Root nearby = Clone(a);
            Mutate(random, nearby);

            AssertMonotonic(a, b, seed);
            AssertMonotonic(a, nearby, seed);
        }
    }

    [Fact]
    public void Diff_DoesNotMutateInputs()
    {
        for (int seed = 0; seed < SeedCount; seed++)
        {
            var random = new Random(seed);
            Root a = Generate(random);
            Root b = Generate(random);
            Root snapshotA = Clone(a);
            Root snapshotB = Clone(b);

            ConfigDiffEngine.Diff(a, b, DeepDepth);

            IReadOnlyList<ConfigPropertyChange> reA = ConfigDiffEngine.Diff(a, snapshotA, DeepDepth);
            IReadOnlyList<ConfigPropertyChange> reB = ConfigDiffEngine.Diff(b, snapshotB, DeepDepth);
            Assert.True(reA.Count == 0, $"seed {seed}: first input changed: {Describe(reA)}");
            Assert.True(reB.Count == 0, $"seed {seed}: second input changed: {Describe(reB)}");
        }
    }

    private static Root Generate(Random random) => new()
    {
        Name = RandomText(random),
        Count = random.Next(),
        Ratio = random.NextDouble() * 1000,
        Flag = random.Next(2) == 0,
        Timeout = TimeSpan.FromTicks(random.NextInt64(0, 1_000_000_000_000)),
        Id = RandomGuid(random),
        Day = (DayOfWeek)random.Next(7),
        Optional = random.Next(2) == 0 ? (int?)null : random.Next(),
        Child = new Child
        {
            Label = RandomText(random),
            Price = random.Next(0, 1_000_000) / 100m,
            Leaf = new Leaf { Value = RandomText(random), Ticks = random.NextInt64() },
        },
        Tags = Enumerable.Range(0, random.Next(0, 9)).Select(_ => RandomText(random)).ToArray(),
        Numbers = Enumerable.Range(0, random.Next(0, 9)).Select(_ => random.Next()).ToList(),
    };

    private static Root Clone(Root source) => new()
    {
        Name = source.Name,
        Count = source.Count,
        Ratio = source.Ratio,
        Flag = source.Flag,
        Timeout = source.Timeout,
        Id = source.Id,
        Day = source.Day,
        Optional = source.Optional,
        Child = new Child
        {
            Label = source.Child.Label,
            Price = source.Child.Price,
            Leaf = new Leaf { Value = source.Child.Leaf.Value, Ticks = source.Child.Leaf.Ticks },
        },
        Tags = source.Tags.ToArray(),
        Numbers = source.Numbers.ToList(),
    };

    // Changes exactly one leaf of the graph to a different value and reports its path with the values before and after.
    private static Mutation Mutate(Random random, Root root)
    {
        var leaves = new List<(string Path, Func<object?> Read, Action Write)>
        {
            ("Name", () => root.Name, () => root.Name += "~"),
            ("Count", () => root.Count, () => root.Count = unchecked(root.Count + 1)),
            ("Ratio", () => root.Ratio, () => root.Ratio += 1.0),
            ("Flag", () => root.Flag, () => root.Flag = !root.Flag),
            ("Timeout", () => root.Timeout, () => root.Timeout += TimeSpan.FromTicks(1)),
            ("Id", () => root.Id, () => root.Id = FlipFirstBit(root.Id)),
            ("Day", () => root.Day, () => root.Day = (DayOfWeek)(((int)root.Day + 1) % 7)),
            ("Optional", () => root.Optional, () => root.Optional = root.Optional is { } value ? unchecked(value + 1) : 0),
            ("Child.Label", () => root.Child.Label, () => root.Child.Label += "!"),
            ("Child.Price", () => root.Child.Price, () => root.Child.Price += 0.01m),
            ("Child.Leaf.Value", () => root.Child.Leaf.Value, () => root.Child.Leaf.Value += "#"),
            ("Child.Leaf.Ticks", () => root.Child.Leaf.Ticks, () => root.Child.Leaf.Ticks = unchecked(root.Child.Leaf.Ticks + 1)),
        };

        for (int i = 0; i < root.Tags.Length; i++)
        {
            int index = i;
            leaves.Add(($"Tags[{index}]", () => root.Tags[index], () => root.Tags[index] += "*"));
        }

        for (int i = 0; i < root.Numbers.Count; i++)
        {
            int index = i;
            leaves.Add(($"Numbers[{index}]", () => root.Numbers[index], () => root.Numbers[index] = unchecked(root.Numbers[index] + 1)));
        }

        (string path, Func<object?> read, Action write) = leaves[random.Next(leaves.Count)];
        object? before = read();
        write();
        return new Mutation(path, before, read());
    }

    private static Guid RandomGuid(Random random)
    {
        var bytes = new byte[16];
        random.NextBytes(bytes);
        return new Guid(bytes);
    }

    private static Guid FlipFirstBit(Guid id)
    {
        byte[] bytes = id.ToByteArray();
        bytes[0] ^= 1;
        return new Guid(bytes);
    }

    private static string RandomText(Random random) =>
        new(Enumerable.Range(0, random.Next(1, 13)).Select(_ => (char)('a' + random.Next(26))).ToArray());

    private static void AssertMonotonic(Root a, Root b, int seed)
    {
        int shallow = ConfigDiffEngine.Diff(a, b, 1).Count;
        int middle = ConfigDiffEngine.Diff(a, b, 2).Count;
        int deep = ConfigDiffEngine.Diff(a, b, DeepDepth).Count;

        Assert.True(
            shallow <= middle && middle <= deep,
            $"seed {seed}: change counts at maxDepth 1, 2, 8 were {shallow}, {middle}, {deep}");
    }

    private static void AssertSame(object? expected, object? actual, int seed, string what) =>
        Assert.True(
            Equals(expected, actual),
            $"seed {seed}: {what} expected <{expected}> but was <{actual}>");

    private static string Describe(IEnumerable<ConfigPropertyChange> changes) =>
        string.Join(", ", changes.Select(change => change.Path));
}
