using System.Reflection;
using Microsoft.Extensions.Configuration;

namespace ConfigHotReload.Tests;

public class PublicApiGuardTests
{
    private sealed class GuardOptions
    {
        public string Name { get; set; } = "guard";
    }

    private static readonly DateTimeOffset FixedTimestamp = new(2026, 10, 24, 12, 0, 0, TimeSpan.Zero);

    private static readonly IReadOnlyList<ConfigPropertyChange> SampleChanges =
        [new ConfigPropertyChange("Name", "old", "new")];

    [Fact]
    public void ConfigDiffEngine_Diff_MaxDepthBelowOne_Throws()
    {
        var options = new GuardOptions();

        var ex = Assert.Throws<ArgumentOutOfRangeException>(
            () => ConfigDiffEngine.Diff(options, options, maxDepth: 0));

        Assert.Equal("maxDepth", ex.ParamName);
    }

    [Fact]
    public void SensitiveValueMasker_Apply_NullChanges_Throws()
    {
        var ex = Assert.Throws<ArgumentNullException>(
            () => SensitiveValueMasker.Apply(null!, new HashSet<string>()));

        Assert.Equal("changes", ex.ParamName);
    }

    [Fact]
    public void SensitiveValueMasker_Apply_NullSensitivePaths_Throws()
    {
        var ex = Assert.Throws<ArgumentNullException>(
            () => SensitiveValueMasker.Apply(SampleChanges, null!));

        Assert.Equal("sensitivePaths", ex.ParamName);
    }

    [Fact]
    public void ConfigChangeSetFormatter_Format_NullChange_Throws()
    {
        var ex = Assert.Throws<ArgumentNullException>(
            () => ConfigChangeSetFormatter.Format<GuardOptions>(null!));

        Assert.Equal("change", ex.ParamName);
    }

    [Fact]
    public void ConfigChangeSetFormatter_FormatLines_NullChange_ThrowsWithoutEnumeration()
    {
        // Throws at the call itself, not when the returned sequence is first enumerated.
        var ex = Assert.Throws<ArgumentNullException>(
            () => ConfigChangeSetFormatter.FormatLines<GuardOptions>(null!));

        Assert.Equal("change", ex.ParamName);
    }

    [Fact]
    public void ConfigChangeSetFormatter_Describe_NullChange_Throws()
    {
        var ex = Assert.Throws<ArgumentNullException>(
            () => ConfigChangeSetFormatter.Describe(null!));

        Assert.Equal("change", ex.ParamName);
    }

    [Fact]
    public void HotReloadOptionsMonitor_Constructor_InvalidMaxDiffDepth_Throws()
    {
        // The MaxDiffDepth setter already rejects values below 1, so the invalid state is forced through the
        // backing field to exercise the constructor's guard.
        var settings = new HotReloadSettings();
        typeof(HotReloadSettings)
            .GetField("_maxDiffDepth", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(settings, 0);
        IConfiguration section = new ConfigurationBuilder().Build();

        var ex = Assert.Throws<ArgumentOutOfRangeException>(
            () => new HotReloadOptionsMonitor<GuardOptions>(section, settings));

        Assert.Equal("MaxDiffDepth", ex.ParamName);
    }
}
