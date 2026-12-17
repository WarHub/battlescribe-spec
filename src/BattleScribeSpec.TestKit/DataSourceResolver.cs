using System.Diagnostics;
using System.Text.RegularExpressions;
using BattleScribeSpec.Roster;

namespace BattleScribeSpec;

public sealed class DataSourceResolver
{
    private static readonly Regex ShaRegex = new("^[0-9a-fA-F]{40}$", RegexOptions.Compiled);
    private static readonly object GitLock = new();

    /// <summary>
    /// GitHub organisations a <c>github:</c> source is never cloned from, because their name no longer
    /// belongs to the people who published the data. The BSData organisation was deleted on 2026-11-13,
    /// and GitHub lets anyone register a deleted organisation's name 90 days later (about 2027-02-11):
    /// from then on a clone of <c>github:BSData/…</c> would fetch whatever the new owner publishes under
    /// that name. A copy already in the cache is still used, since nothing is fetched for it.
    /// </summary>
    private static readonly HashSet<string> RetiredOrganisations = new(StringComparer.OrdinalIgnoreCase) { "BSData" };
    private readonly string _cacheDir;
    private readonly string _remoteBase;

    public DataSourceResolver(string? cacheDir = null)
        : this(cacheDir, "https://github.com/")
    {
    }

    /// <summary>
    /// <paramref name="remoteBase"/> is what a <c>github:</c> source's <c>Org/Repo.git</c> is cloned from.
    /// GitHub, except in the tests that need a clone to fail without reaching it.
    /// </summary>
    internal DataSourceResolver(string? cacheDir, string remoteBase)
    {
        _cacheDir = cacheDir
            ?? Environment.GetEnvironmentVariable("BSSPEC_DATASOURCE_CACHE_DIR")
            ?? FindDefaultCacheDir();
        _remoteBase = remoteBase;
    }

    /// <summary>
    /// Default cache goes into .testdata/datasource-cache under the repo root.
    /// Falls back to ~/.battlescribe-spec/datasource-cache if repo root can't be found.
    /// </summary>
    private static string FindDefaultCacheDir()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir, "BattleScribeSpec.slnx"))
                || Directory.Exists(Path.Combine(dir, ".testdata")))
            {
                return Path.Combine(dir, ".testdata", "datasource-cache");
            }
            dir = Path.GetDirectoryName(dir);
        }
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".battlescribe-spec",
            "datasource-cache");
    }

    /// <summary>
    /// Pre-resolve all datasources used by the given specs. Call this once
    /// before parallel execution so that git clones happen sequentially
    /// and parallel threads only hit cache hits.
    /// </summary>
    /// <remarks>
    /// A source that cannot be resolved here is left to the specs that name it: each one resolves it
    /// again in its own setup and fails there, by name, with the same error. This pass is a warm-up,
    /// not a gate. It used to throw, and every aggregate lane calls it before its first spec, so one
    /// unreachable repository (BSData/wh40k-10e, gone with the BSData organisation on 2026-11-13) ended
    /// the whole lane in under a second: FrozenNrRoster and FrozenNrUiRoster reported one failed test
    /// and ran none of their ~400 other specs.
    /// </remarks>
    public void WarmCache(IEnumerable<SpecFile> specs)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var spec in specs)
        {
            if (spec.Setup.DataSource is { Length: > 0 } uri && seen.Add(uri))
            {
                try
                {
                    Resolve(uri);
                }
                catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException
                    or NotSupportedException or FormatException)
                {
                    // Reported by every spec that names this source, from its own setup.
                }
            }
        }
    }

    public string Resolve(string dataSourceUri) => Resolve(DataSourceUri.Parse(dataSourceUri));

    public string Resolve(DataSourceUri uri) => uri.Provider switch
    {
        "github" => ResolveGithub(uri),
        "local" => ResolveLocal(uri),
        _ => throw new NotSupportedException($"Unsupported data source provider: {uri.Provider}")
    };

    public static string? FindGameSystem(string resolvedDir, string gameSystemName) =>
        FindByName(resolvedDir, "*.gst", gameSystemName);

    public static string? FindCatalogue(string resolvedDir, string catalogueName) =>
        FindByName(resolvedDir, "*.cat", catalogueName);

    private static string ResolveLocal(DataSourceUri uri)
    {
        if (string.IsNullOrWhiteSpace(uri.Repo))
        {
            throw new DirectoryNotFoundException("Local data source path is empty.");
        }

        if (!Directory.Exists(uri.Repo))
        {
            throw new DirectoryNotFoundException($"Local data source directory not found: {uri.Repo}");
        }

        return uri.Repo;
    }

    private string ResolveGithub(DataSourceUri uri)
    {
        var cachePath = Path.Combine(
            [_cacheDir, .. uri.CacheKey.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries)]);

        if (IsPopulatedCache(cachePath))
        {
            return cachePath;
        }

        if (RetiredOrganisations.Contains(uri.Org))
        {
            throw new DataSourceUnavailableException(Retired(uri, cachePath));
        }

        // Serialize git clones to prevent races when parallel threads
        // resolve the same datasource (safety net — primary mechanism
        // is WarmCache called before parallel execution)
        lock (GitLock)
        {
            if (IsPopulatedCache(cachePath))
            {
                return cachePath;
            }

            // Clean up partial/corrupt directories before cloning
            try
            {
                if (Directory.Exists(cachePath))
                {
                    Directory.Delete(cachePath, recursive: true);
                }
            }
            catch (IOException)
            {
                if (IsPopulatedCache(cachePath))
                {
                    return cachePath;
                }
            }

            var parent = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrWhiteSpace(parent))
            {
                Directory.CreateDirectory(parent);
            }

            var repoUrl = $"{_remoteBase}{uri.Org}/{uri.Repo}.git";
            try
            {
                if (uri.Ref is not null && ShaRegex.IsMatch(uri.Ref))
                {
                    RunGit(["clone", repoUrl, cachePath]);
                    RunGit(["-C", cachePath, "checkout", uri.Ref]);
                }
                else if (!string.IsNullOrWhiteSpace(uri.Ref))
                {
                    RunGit(["clone", "--depth", "1", "--branch", uri.Ref, repoUrl, cachePath]);
                }
                else
                {
                    RunGit(["clone", "--depth", "1", repoUrl, cachePath]);
                }
            }
            catch (InvalidOperationException ex)
            {
                // A half-made clone would read as a populated cache on the next resolve.
                TryDelete(cachePath);
                throw new DataSourceUnavailableException(Unavailable(uri, cachePath, repoUrl, ex.Message), ex);
            }

            return cachePath;
        }
    }

    /// <summary>
    /// What a person who cannot run the spec needs to know: which source, where a copy would go, why the
    /// clone failed, and the two ways to have it. Most likely the repository is private — the real-world
    /// specs read one — and this account cannot read it; the git error says which.
    /// </summary>
    private static string Unavailable(DataSourceUri uri, string cachePath, string repoUrl, string gitError)
    {
        var reason = gitError
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(static l => l.StartsWith("fatal:", StringComparison.Ordinal) || l.StartsWith("remote:", StringComparison.Ordinal))
            ?? gitError.Trim();
        return $"Data source '{uri.Raw}' is not on this machine: '{cachePath}' holds no copy, and cloning {repoUrl} failed ({reason}). "
            + $"If {uri.Org}/{uri.Repo} is private, only an account with read access to it can fetch it: ./setup.ps1 fetches every "
            + "github: data source the specs name into this cache, with your gh login. Without access, put a copy of that tree at "
            + "that path (BSSPEC_DATASOURCE_CACHE_DIR moves the cache).";
    }

    /// <summary>
    /// Why a source from a <see cref="RetiredOrganisations">retired organisation</see> is not cloned, and
    /// the one way to still run the specs that name it: a copy put in the cache by hand.
    /// </summary>
    private static string Retired(DataSourceUri uri, string cachePath) =>
        $"Data source '{uri.Raw}' is not on this machine: '{cachePath}' holds no copy, and it is not cloned. "
        + $"The {uri.Org} organisation on GitHub was deleted on 2026-11-13, and anyone may register its name again "
        + "(from about 2027-02-11), so a clone could fetch whatever the new owner publishes. Name a source you trust, "
        + "or put a copy of that tree you trust at that path (BSSPEC_DATASOURCE_CACHE_DIR moves the cache).";

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for the next resolve, which deletes a directory it does not count as populated.
        }
    }

    /// <summary>
    /// A cache directory is "populated" if it exists and has content beyond
    /// just the .git directory (which indicates a partial/interrupted clone).
    /// </summary>
    private static bool IsPopulatedCache(string path) =>
        Directory.Exists(path) &&
        Directory.EnumerateFileSystemEntries(path)
            .Any(e => !Path.GetFileName(e).Equals(".git", StringComparison.OrdinalIgnoreCase));

    private static string? FindByName(string resolvedDir, string pattern, string name)
    {
        if (!Directory.Exists(resolvedDir))
        {
            throw new DirectoryNotFoundException($"Resolved directory not found: {resolvedDir}");
        }

        return Directory
            .EnumerateFiles(resolvedDir, pattern, SearchOption.AllDirectories)
            .FirstOrDefault(file => Path.GetFileName(file).Contains(name, StringComparison.OrdinalIgnoreCase));
    }

    private static void RunGit(IEnumerable<string> arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        // Never wait on a person. A clone of a repository this account cannot read asks for credentials:
        // git on a terminal, Git Credential Manager in a window. Neither has anyone to answer it in a test
        // run, which would hang until the step's timeout instead of failing with the reason.
        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
        startInfo.Environment["GCM_INTERACTIVE"] = "never";

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start git process.");

        var stdOutTask = process.StandardOutput.ReadToEndAsync();
        var stdErrTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        var stdOut = stdOutTask.GetAwaiter().GetResult();
        var stdErr = stdErrTask.GetAwaiter().GetResult();

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"git command failed ({process.ExitCode}):\nSTDERR: {stdErr}\nSTDOUT: {stdOut}");
        }
    }
}
