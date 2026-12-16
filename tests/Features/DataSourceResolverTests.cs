using BattleScribeSpec.Protocol;
using BattleScribeSpec.Roster;

namespace BattleScribeSpec.Tests;

[Trait("Category", "Unit")]
public sealed class DataSourceResolverTests
{
    [Fact]
    public void Resolve_LocalProvider_ReturnsDirectoryPath()
    {
        using var tempDir = new TempDirectory();
        File.WriteAllText(Path.Combine(tempDir.Path, "MySystem.gst"), "<gst />");
        File.WriteAllText(Path.Combine(tempDir.Path, "MyCatalogue.cat"), "<cat />");

        var resolver = new DataSourceResolver();
        var resolved = resolver.Resolve($"local:{tempDir.Path}");

        Assert.Equal(tempDir.Path, resolved);
    }

    [Fact]
    public void FindGameSystem_AndCatalogue_MatchCaseInsensitiveContains()
    {
        using var tempDir = new TempDirectory();
        var gstPath = Path.Combine(tempDir.Path, "Warhammer 40,000.gst");
        var catPath = Path.Combine(tempDir.Path, "Space Marines.cat");
        File.WriteAllText(gstPath, "<gst />");
        File.WriteAllText(catPath, "<cat />");

        var resolver = new DataSourceResolver();

        Assert.Equal(gstPath, DataSourceResolver.FindGameSystem(tempDir.Path, "warHAMMER"));
        Assert.Equal(catPath, DataSourceResolver.FindCatalogue(tempDir.Path, "MARINES"));
    }

    [Fact]
    public void Resolve_InvalidProvider_Throws()
    {
        var resolver = new DataSourceResolver();
        var uri = new DataSourceUri("invalid", "org", "repo", null);

        Assert.Throws<NotSupportedException>(() => resolver.Resolve(uri));
    }

    [Fact]
    public void Resolve_LocalProvider_EmptyOrMissingDirectory_Throws()
    {
        var resolver = new DataSourceResolver();
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        Assert.Throws<DirectoryNotFoundException>(() => resolver.Resolve(new DataSourceUri("local", "", "", null)));
        Assert.Throws<DirectoryNotFoundException>(() => resolver.Resolve($"local:{missing}"));
    }

    /// <summary>
    /// <b>One unreachable source does not stop the warm-up.</b> Every aggregate lane warms the cache
    /// before its first spec, and a throw there used to end the lane: when BSData/wh40k-10e became
    /// uncloneable, FrozenNrRoster and FrozenNrUiRoster each failed in under a second and ran none of
    /// their other specs. The source is still unresolvable afterwards — the specs that name it fail in
    /// their own setup — and the reachable one is warmed in the same pass.
    /// </summary>
    [Fact]
    public void WarmCache_LeavesAnUnresolvableSource_ToTheSpecsThatNameIt()
    {
        using var reachable = new TempDirectory();
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var resolver = new DataSourceResolver();

        resolver.WarmCache([SpecWith($"local:{missing}"), SpecWith($"local:{reachable.Path}")]);

        Assert.Throws<DirectoryNotFoundException>(() => resolver.Resolve($"local:{missing}"));
        Assert.Equal(reachable.Path, resolver.Resolve($"local:{reachable.Path}"));
    }

    /// <summary>
    /// <b>A source this machine cannot fetch says which, where a copy would go, and how to get one.</b>
    /// The real-world specs read a private repository, so an account without read access to it cannot
    /// clone it. It used to surface as git's bare exit code, or — with a credential manager installed — as
    /// a prompt nobody in a test run can answer. The clone here fails offline: the "remote" is an empty
    /// local directory.
    /// </summary>
    [Fact]
    public void Resolve_AGithubSourceThatCannotBeCloned_SaysWhichWhereAndHow()
    {
        using var cache = new TempDirectory();
        using var noRemotes = new TempDirectory();
        var resolver = new DataSourceResolver(cache.Path, noRemotes.Path + Path.DirectorySeparatorChar);

        var ex = Assert.Throws<DataSourceUnavailableException>(() => resolver.Resolve(PrivateSource));

        var cachePath = Path.Combine(cache.Path, "github", "Org", "Private", "v1.0.0");
        Assert.Contains($"'{PrivateSource}'", ex.Message, StringComparison.Ordinal);
        Assert.Contains(cachePath, ex.Message, StringComparison.Ordinal);
        Assert.Contains("fatal:", ex.Message, StringComparison.Ordinal);
        Assert.Contains("./setup.ps1", ex.Message, StringComparison.Ordinal);
        Assert.Contains("BSSPEC_DATASOURCE_CACHE_DIR", ex.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(cachePath), "a failed clone must leave nothing a later resolve could take for a populated cache");
    }

    /// <summary>
    /// <b>The runner names a missing source, and still fails.</b> <see cref="SpecResult.MissingDataSource"/>
    /// is what the lanes read to skip such a spec on a contributor's machine and fail it under CI; a caller
    /// that does not read it must still see a failure, never a pass.
    /// </summary>
    [Fact]
    public void RosterRunner_RecordsAMissingSource_AsAFailureItNames()
    {
        using var cache = new TempDirectory();
        using var noRemotes = new TempDirectory();
        var resolver = new DataSourceResolver(cache.Path, noRemotes.Path + Path.DirectorySeparatorChar);
        using var engine = new UntouchedEngine();

        var result = new RosterRunner(engine, resolver, "battlescribe").Run(SpecWith(PrivateSource));

        Assert.False(result.Passed);
        Assert.NotNull(result.MissingDataSource);
        Assert.Contains(PrivateSource, result.MissingDataSource, StringComparison.Ordinal);
        Assert.Contains(result.Failures, f => f.Contains(result.MissingDataSource, StringComparison.Ordinal));
        Assert.False(engine.Touched, "the engine must not be set up from a source that is not there");
    }

    /// <summary>Any other setup failure is not a missing source: it fails as before, and no lane may skip it.</summary>
    [Fact]
    public void RosterRunner_LeavesOtherSetupFailures_Unnamed()
    {
        using var empty = new TempDirectory();
        using var engine = new UntouchedEngine();

        var result = new RosterRunner(engine, new DataSourceResolver(), "battlescribe").Run(SpecWith($"local:{empty.Path}"));

        Assert.False(result.Passed);
        Assert.Null(result.MissingDataSource);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData(" true ", true)]
    [InlineData("false", false)]
    [InlineData("1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void DataSourcePolicy_TreatsCiTrue_AsCi(string? value, bool isCi)
        => Assert.Equal(isCi, DataSourcePolicy.IsCi(value));

    private const string PrivateSource = "github:Org/Private@v1.0.0";

    private static Roster.SpecFile SpecWith(string dataSource) => new()
    {
        Id = $"warm-{Guid.NewGuid():N}",
        Category = "test",
        Description = "test",
        Setup = new Roster.SetupDef { DataSource = dataSource },
        Steps = [],
    };

    /// <summary>Records whether the runner reached it: setup must stop before the engine.</summary>
    private sealed class UntouchedEngine : IRosterEngine
    {
        public bool Touched { get; private set; }

        public void SetTestContext(string specId)
        {
        }

        public IReadOnlyList<string> Setup(ProtocolGameSystem gameSystem, ProtocolCatalogue[] catalogues) => Touch<IReadOnlyList<string>>([]);

        public IReadOnlyList<string> SetupFromFiles(IReadOnlyList<(string FileName, string Content)> files) => Touch<IReadOnlyList<string>>([]);

        public ActionOutputs AddForce(string forceEntryId, string catalogueId) => Touch(new ActionOutputs());

        public ActionOutputs AddChildForce(string parentForceId, string forceEntryId, string catalogueId) => Touch(new ActionOutputs());

        public void RemoveForce(string forceId) => Touch(0);

        public ActionOutputs SelectEntry(string forceId, string entryId) => Touch(new ActionOutputs());

        public ActionOutputs SelectChildEntry(string forceId, string parentSelectionId, string entryId) => Touch(new ActionOutputs());

        public void DeselectSelection(string forceId, string selectionId) => Touch(0);

        public void SetSelectionCount(string forceId, string selectionId, int count) => Touch(0);

        public ActionOutputs DuplicateSelection(string forceId, string selectionId) => Touch(new ActionOutputs());

        public ActionOutputs DuplicateForce(string forceId) => Touch(new ActionOutputs());

        public void SetCostLimit(string costTypeId, decimal value) => Touch(0);

        public RosterState GetRosterState() => new("roster", "gs", [], [], []);

        public IReadOnlyList<ValidationErrorState> GetValidationErrors() => [];

        public void Cleanup()
        {
        }

        public void Dispose()
        {
        }

        private T Touch<T>(T value)
        {
            Touched = true;
            return value;
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"bsspec-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }
}
