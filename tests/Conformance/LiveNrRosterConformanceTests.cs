using System.Collections.Concurrent;
using System.Diagnostics;
using BattleScribeSpec.Roster;

namespace BattleScribeSpec.Tests;

/// <summary>
/// Runs declarative YAML spec files against the live New Recruit web engine via Playwright.
/// Uses parallel execution with a browser context pool.
/// Skipped when NR_ENGINE_URL is not set.
/// </summary>
[Collection("LiveNrRoster")]
[Trait("Category", "Conformance")]
[Trait("Engine", "LiveNrRoster")]
public sealed class LiveNrRosterConformanceTests
{
    private readonly ITestOutputHelper _output;
    private readonly LiveNrRosterFixture _fixture;
    private const string EngineName = "newrecruit";
    private const string LogPrefix = "[LIVE] ";

    /// <summary>
    /// What specs call this lane when New Recruit's live client and the frozen snapshot differ: the
    /// frozen lanes replay a client recorded months earlier, so a difference only the client on the
    /// site shows is recorded here and nowhere else.
    /// </summary>
    internal const string EngineIdentity = "newrecruit-live";

    /// <summary>
    /// The spec's expectation for this lane — <c>pass</c>, <c>fail</c> or <c>skip</c>. Most specific
    /// wins, as in <see cref="RosterRunner"/> and the frozen UI lane: a spec that names
    /// <c>newrecruit-live</c> means the live client specifically; otherwise the lane inherits what the
    /// spec says for <c>newrecruit</c>, which the frozen lanes read too.
    /// </summary>
    internal static string ExpectationFor(SpecFile spec) => spec.GetExpectation(DeclaringKey(spec));

    /// <summary>The <c>engines:</c> key <see cref="ExpectationFor"/> reads, for a message that says which to edit.</summary>
    private static string DeclaringKey(SpecFile spec)
        => spec.Engines is not null && spec.Engines.ContainsKey(EngineIdentity) ? EngineIdentity : EngineName;

    private static bool Applies(SpecFile spec) => !string.Equals(ExpectationFor(spec), "skip", StringComparison.OrdinalIgnoreCase);

    public LiveNrRosterConformanceTests(ITestOutputHelper output, LiveNrRosterFixture fixture)
    {
        _output = output;
        _fixture = fixture;
    }

    [Fact]
    public async Task AllSpecs()
    {
        // _fixture.Unavailable, not a hardcoded "NR_ENGINE_URL not set": a pool can also be absent
        // because another live fixture in this process holds the site's whole load budget, and a skip
        // that misreports WHY is how a throttled lane looks like an unconfigured one.
        Assert.SkipWhen(!_fixture.Available, _fixture.Unavailable);

        var allSpecs = ConformanceTestBase.AllSpecPaths();
        var pool = _fixture.EnginePool!;
        var failures = new ConcurrentBag<string>();
        var skippedSteps = new SkippedStepLog();
        var passed = 0;
        var skipped = 0;
        var expectedFailures = 0;

        // Load all specs upfront and pre-resolve datasources before parallel execution
        var resolver = new DataSourceResolver();
        var loadedSpecs = allSpecs.Select(s => (
            s.Path,
            s.Name,
            spec: SpecLoader.Load(s.Path)
        )).ToList();
        resolver.WarmCache(loadedSpecs.Select(s => s.spec));

        // Always the whole suite: this lane has no smoke subset (nr-live-smoke is its own class).
        var applicable = loadedSpecs.Count(s => Applies(s.spec));
        var lane = AggregateLaneRun.Start(_output, LogPrefix, "LiveNrRoster", AggregateMode.Full, selected: applicable, applicable: applicable);
        var stop = TestContext.Current.CancellationToken;

        try
        {
            await Parallel.ForEachAsync(
                loadedSpecs,
                new ParallelOptions { MaxDegreeOfParallelism = pool.Size, CancellationToken = stop },
                async (item, ct) =>
                {
                    var (specPath, specName, spec) = item;

                    if (!Applies(spec))
                    {
                        Interlocked.Increment(ref skipped);
                        return;
                    }

                    var expectedToFail = string.Equals(ExpectationFor(spec), "fail", StringComparison.OrdinalIgnoreCase);

                    using var pooled = await _fixture.AcquireAsync(ct);
                    var engine = pooled.Engine;
                    var clock = Stopwatch.StartNew();

                    var runner = new RosterRunner(engine, resolver, EngineName, EngineIdentity);
                    var result = runner.Run(spec);
                    skippedSteps.Record(specName, result);

                    // Before the expectation: a spec that could not start proved nothing about this
                    // engine. A skip off CI, a failure under it (DataSourcePolicy).
                    if (result.MissingDataSource is { } missing)
                    {
                        if (DataSourcePolicy.MissingDataFails)
                        {
                            failures.Add(DataSourcePolicy.FailureReason(specName, missing));
                            lane.Completed(specName, AggregateLaneRun.Failed, clock.Elapsed);
                        }
                        else
                        {
                            Interlocked.Increment(ref skipped);
                            _output.WriteLine($"{LogPrefix}[SKIPPED] {DataSourcePolicy.SkipReason(specName, missing)}");
                            lane.Completed(specName, AggregateLaneRun.SkippedNoData, clock.Elapsed);
                        }

                        return;
                    }

                    if (result.Passed && expectedToFail)
                    {
                        failures.Add($"Spec '{specName}' was expected to fail on {EngineIdentity} but now passes! "
                            + $"Remove the 'fail' expectation from its engines field ({DeclaringKey(spec)}: fail).");
                        lane.Completed(specName, AggregateLaneRun.UnexpectedPass, clock.Elapsed);
                        return;
                    }

                    if (!result.Passed && expectedToFail)
                    {
                        Interlocked.Increment(ref expectedFailures);
                        lane.Completed(specName, AggregateLaneRun.ExpectedFailure, clock.Elapsed);
                        return;
                    }

                    if (!result.Passed)
                    {
                        var msg = $"Spec '{specName}' failed with {result.Failures.Count} error(s):\n" +
                            string.Join("\n", result.Failures.Select((f, i) => $"  [{i + 1}] {f}"));
                        failures.Add(msg);
                        lane.Completed(specName, AggregateLaneRun.Failed, clock.Elapsed);
                        return;
                    }

                    Interlocked.Increment(ref passed);
                    lane.Completed(specName, AggregateLaneRun.Passed, clock.Elapsed);
                });
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            lane.Stop(stop);
        }

        _output.WriteLine($"{LogPrefix}Results: {passed} passed, {skipped} skipped, {expectedFailures} expected failures, {failures.Count} failures");
        _output.WriteLine($"{LogPrefix}Pool size: {pool.Size} contexts");
        skippedSteps.WriteTo(_output, LogPrefix);

        if (!failures.IsEmpty)
        {
            var message = $"{LogPrefix}{failures.Count} spec(s) failed:\n\n" +
                string.Join("\n\n", failures);
            _output.WriteLine(message);
            Assert.Fail(message);
        }
    }
}
