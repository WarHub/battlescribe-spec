namespace BattleScribeSpec;

/// <summary>
/// A spec's <c>setup.dataSource</c> is not on this machine and could not be fetched: the clone of a
/// repository this machine's account cannot read, or of one that is gone.
/// </summary>
/// <remarks>
/// <para>
/// <b>A failure of the machine, not of the spec or the engine</b>, which is why it has a type of its own.
/// The real-world specs read <c>WarHub/wh40k-10e</c>, a private copy of the BSData repository that went
/// with the BSData organisation on 2026-11-13, so a contributor without read access to it cannot run them
/// at all. <see cref="Roster.RosterRunner"/> records it as <see cref="SpecResult.MissingDataSource"/>, and
/// the test lanes then skip the spec with this message on a contributor's machine — as the wh40k-9e tests
/// skip without their data — and fail it under CI (<see cref="DataSourcePolicy.MissingDataFails"/>), where
/// <c>setup.ps1</c> provisions the data before any test runs.
/// </para>
/// </remarks>
public sealed class DataSourceUnavailableException : InvalidOperationException
{
    public DataSourceUnavailableException()
    {
    }

    public DataSourceUnavailableException(string message)
        : base(message)
    {
    }

    public DataSourceUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
