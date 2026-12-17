using BattleScribeSpec.Protocol;
using BattleScribeSpec.Roster;

namespace BattleScribeSpec.Tests;

/// <summary>
/// Guards that a UI conformance lane resolves spec expectations against the engine it DRIVES, not
/// only against the name it reports.
/// </summary>
/// <remarks>
/// <see cref="RunnerAndProtocolRegressionTests"/> already covers the resolution rule inside
/// <see cref="RosterRunner"/>. That rule was correct and unreachable: <see cref="ConformanceTestBase"/>
/// passed ONE name for both identities, so a lane running <c>battlescribe-ui</c> looked up every
/// per-engine <c>expectedState</c> under that name, found none, and fell through to the base
/// assertion — the one written for the engine whose behaviour differs. Twenty roster specs carry a
/// <c>battlescribe:</c> override precisely because BattleScribe diverges there.
/// <para>
/// A unit test at the <see cref="RosterRunner"/> level cannot catch that, because the defect is in
/// what the lane HANDS the runner. So this exercises the lane's own entry point.
/// </para>
/// </remarks>
public sealed class ConformanceLaneEngineIdentityTests
{
    private const string SpecYaml = """
        id: lane-identity
        category: regression
        description: The base engine's override applies to its UI driver

        setup:
          gameSystem:
            forceEntries:
              - id: fe-1
                name: Patrol
          catalogues:
            - id: cat-1

        steps:
          - expectedState:
              forceCount: 99
              engines:
                battlescribe:
                  forceCount: 0
        """;

    [Fact]
    public void UiLane_InheritsItsBaseEngineExpectedState()
    {
        var specPath = WriteSpec();
        try
        {
            // Fails against the base assertion (99 forces) and passes against the `battlescribe`
            // override (0). The fake reports an empty roster, so the verdict is entirely a question
            // of which expectation the lane chose.
            var lane = new FakeUiLane();
            lane.Run(specPath);
        }
        finally
        {
            File.Delete(specPath);
        }
    }

    /// <summary>
    /// <b>The live NR lane reads <c>newrecruit-live</c> first and <c>newrecruit</c> after it; the frozen
    /// lanes never read <c>newrecruit-live</c>.</b> A difference only New Recruit's live client shows is
    /// recorded under that key, so the live lane expects it — and reports an unexpected pass once the
    /// client changes — while the frozen lanes go on asserting the correct result.
    /// </summary>
    [Theory]
    [InlineData("", "pass", "pass")]
    [InlineData("engines: {newrecruit-live: fail}", "fail", "pass")]
    [InlineData("engines: {newrecruit-live: skip}", "skip", "pass")]
    [InlineData("engines: {newrecruit: fail}", "fail", "fail")]
    [InlineData("engines: {newrecruit: skip}", "skip", "skip")]
    [InlineData("engines: {newrecruit: fail, newrecruit-live: pass}", "pass", "fail")]
    [InlineData("engines: {newrecruit-ui: fail, battlescribe: fail}", "pass", "pass")]
    public void LiveNrLane_ReadsItsOwnKeyFirst_AndTheFrozenLanesDoNot(string engines, string live, string frozen)
    {
        var spec = SpecLoader.LoadFromYaml($$"""
            id: live-identity
            category: regression
            description: Which engines key each NR lane reads
            {{engines}}
            setup:
              gameSystem:
                forceEntries:
                  - id: fe-1
                    name: Patrol
            steps:
              - action: addForce
                forceEntryId: fe-1
            """);

        Assert.Equal(live, LiveNrRosterConformanceTests.ExpectationFor(spec));

        // What FrozenNrRosterConformanceTests reads (and FrozenNrUiRosterConformanceTests, after its own
        // newrecruit-ui key): the base name only.
        Assert.Equal(frozen, spec.GetExpectation("newrecruit"));
    }

    private static string WriteSpec()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lane-identity-{Guid.NewGuid():N}.yaml");
        File.WriteAllText(path, SpecYaml);
        return path;
    }

    /// <summary>A conformance lane shaped like the BS Roster UI one: a UI driver over a base engine.</summary>
    private sealed class FakeUiLane : ConformanceTestBase
    {
        public FakeUiLane()
            : base(TestContext.Current.TestOutputHelper!)
        {
        }

        protected override string EngineName => "battlescribe-ui";

        protected override string BaseEngineName => "battlescribe";

        protected override IRosterEngine? GetEngine() => new EmptyRosterEngine();

        public void Run(string specPath) => RunSpec(specPath, "regression/lane-identity");
    }

    private sealed class EmptyRosterEngine : IRosterEngine
    {
        public RosterState State { get; } = new("roster", "gs", [], [], []);

        public void SetTestContext(string specId)
        {
        }

        public IReadOnlyList<string> Setup(ProtocolGameSystem gameSystem, ProtocolCatalogue[] catalogues) => [];

        public ActionOutputs AddForce(string forceEntryId, string catalogueId) => new();

        public ActionOutputs AddChildForce(string parentForceId, string forceEntryId, string catalogueId) => new();

        public void RemoveForce(string forceId)
        {
        }

        public ActionOutputs SelectEntry(string forceId, string entryId) => new();

        public ActionOutputs SelectChildEntry(string forceId, string parentSelectionId, string entryId) => new();

        public void DeselectSelection(string forceId, string selectionId)
        {
        }

        public void SetSelectionCount(string forceId, string selectionId, int count)
        {
        }

        public ActionOutputs DuplicateSelection(string forceId, string selectionId) => new();

        public ActionOutputs DuplicateForce(string forceId) => new();

        public void SetCostLimit(string costTypeId, decimal value)
        {
        }

        public RosterState GetRosterState() => State;

        public IReadOnlyList<ValidationErrorState> GetValidationErrors() => [];

        public void Cleanup()
        {
        }

        public void Dispose()
        {
        }
    }
}
