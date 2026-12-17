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
    /// <b>Nothing is cloned from the deleted BSData organisation.</b> Anyone may register its name again
    /// from about 2027-02-11, and a clone would then fetch the new owner's data. The "remote" here is a
    /// local directory that holds a cloneable <c>BSData/wh40k-10e</c> and <c>Org/Public</c>: the second
    /// clones, so only the organisation stops the first, whatever its case.
    /// </summary>
    [Theory]
    [InlineData("github:BSData/wh40k-10e@v1.0.0")]
    [InlineData("github:bsdata/wh40k-10e@v1.0.0")]
    public void Resolve_AGithubSourceInTheDeletedBSDataOrganisation_IsNotCloned(string source)
    {
        using var cache = new TempDirectory();
        using var remotes = new TempDirectory();
        MakeCloneableRepository(Path.Combine(remotes.Path, "Org", "Public.git"));
        MakeCloneableRepository(Path.Combine(remotes.Path, DataSourceUri.Parse(source).Org, "wh40k-10e.git"));
        var resolver = new DataSourceResolver(cache.Path, remotes.Path + Path.DirectorySeparatorChar);

        Assert.True(Directory.Exists(resolver.Resolve("github:Org/Public@v1.0.0")), "the same remote clones for any other organisation");
        var ex = Assert.Throws<DataSourceUnavailableException>(() => resolver.Resolve(source));

        var cachePath = Path.Combine(cache.Path, "github", DataSourceUri.Parse(source).Org, "wh40k-10e", "v1.0.0");
        Assert.Contains($"'{source}'", ex.Message, StringComparison.Ordinal);
        Assert.Contains(cachePath, ex.Message, StringComparison.Ordinal);
        Assert.Contains("deleted", ex.Message, StringComparison.Ordinal);
        Assert.Contains("BSSPEC_DATASOURCE_CACHE_DIR", ex.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(cachePath), "nothing may be fetched into the cache");
    }

    /// <summary>
    /// <b>A copy of a BSData tree already in the cache is still used.</b> muster seeds the cache from a data
    /// repository's own checkout under the name its fixtures use, and nothing is fetched for it.
    /// </summary>
    [Fact]
    public void Resolve_ACachedCopyOfABSDataSource_IsUsed()
    {
        using var cache = new TempDirectory();
        using var noRemotes = new TempDirectory();
        var cachePath = Path.Combine(cache.Path, "github", "BSData", "wh40k-11e", "main");
        Directory.CreateDirectory(cachePath);
        File.WriteAllText(Path.Combine(cachePath, "Warhammer 40,000.gst"), "<gst />");
        var resolver = new DataSourceResolver(cache.Path, noRemotes.Path + Path.DirectorySeparatorChar);

        Assert.Equal(cachePath, resolver.Resolve("github:BSData/wh40k-11e@main"));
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

    /// <summary>A local repository with one commit, tagged <c>v1.0.0</c>, that a clone can read as a remote.</summary>
    private static void MakeCloneableRepository(string path)
    {
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "System.gst"), "<gst />");
        Git(path, "init", "--quiet");
        Git(path, "add", "System.gst");
        Git(path, "-c", "user.name=test", "-c", "user.email=test@example.invalid", "commit", "--quiet", "-m", "data");
        Git(path, "tag", "v1.0.0");
    }

    private static void Git(string workingDirectory, params string[] arguments)
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = System.Diagnostics.Process.Start(startInfo)!;
        var stdErr = process.StandardError.ReadToEndAsync();
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"git {string.Join(' ', arguments)} failed: {stdErr.Result}");
    }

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
                // git writes its objects read-only, and Windows will not delete a read-only file.
                foreach (var file in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(Path, recursive: true);
            }
        }
    }
}
