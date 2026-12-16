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

    private static Roster.SpecFile SpecWith(string dataSource) => new()
    {
        Id = $"warm-{Guid.NewGuid():N}",
        Category = "test",
        Description = "test",
        Setup = new Roster.SetupDef { DataSource = dataSource },
        Steps = [],
    };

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
