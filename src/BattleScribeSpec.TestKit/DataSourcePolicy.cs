namespace BattleScribeSpec;

/// <summary>
/// What a spec counts as when its <c>setup.dataSource</c> is not on this machine
/// (<see cref="SpecResult.MissingDataSource"/>): a skip on a contributor's machine, a failure under CI.
/// </summary>
/// <remarks>
/// <para>
/// A contributor without read access to a private data source cannot run the specs that name it, and a
/// red local run they can do nothing about would teach them to ignore red runs — so there the spec skips,
/// with the reason, as the wh40k-9e tests do without their data. CI is the other way round: its setup
/// fetches every data source the specs name, with a token that can read them, and fails when it cannot.
/// A copy missing at test time there is a broken setup, and a skip would turn exactly that into green.
/// </para>
/// <para>
/// CI is <c>CI=true</c>, which GitHub Actions sets on every job (and <c>setup.ps1</c> already reads). It
/// decides the verdict on a spec that could not start; it never changes which specs a lane selects.
/// </para>
/// </remarks>
public static class DataSourcePolicy
{
    /// <summary>True under CI: a spec whose data source is missing fails rather than skips.</summary>
    public static bool MissingDataFails => IsCi(Environment.GetEnvironmentVariable("CI"));

    /// <summary>Whether a value of the <c>CI</c> environment variable means "this is CI".</summary>
    internal static bool IsCi(string? value) => string.Equals(value?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>The skip reason a lane reports for <paramref name="specName"/> off CI.</summary>
    public static string SkipReason(string specName, string missing)
        => $"{specName} needs a data source this machine does not have, so it is skipped here (under CI, CI=true, it fails instead). {missing}";

    /// <summary>The failure a lane reports for <paramref name="specName"/> under CI, whatever the spec expects of the engine.</summary>
    public static string FailureReason(string specName, string missing)
        => $"Spec '{specName}' could not start: its data source is not on this machine, and under CI that is a setup failure, not a skip. {missing}";
}
