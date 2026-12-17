using BattleScribeSpec.GameData;

namespace BattleScribeSpec.Tests;

/// <summary>
/// Runs GameData specs against a frozen NR Editor snapshot (static file serving).
/// Fully offline and deterministic. Skipped when .testdata/nr-editor/ is missing.
///
/// Served from a pinned copy of the web app inside the editor's desktop release. Its web deployment
/// (giloushaker.github.io/nr-editor) is gone: the live lane that drove it was retired, and this is the
/// NR Editor store-direct lane now.
/// </summary>
[Collection("FrozenNrGameData")]
[Trait("Category", "Conformance")]
[Trait("Engine", "FrozenNrGameData")]
public sealed class FrozenNrGameDataConformanceTests : GameDataConformanceTestBase
{
    private readonly FrozenNrGameDataFixture _fixture;

    public FrozenNrGameDataConformanceTests(
        ITestOutputHelper output,
        FrozenNrGameDataFixture fixture)
        : base(output)
    {
        _fixture = fixture;
    }

    protected override string EngineName => "newrecruit";
    protected override string LogPrefix => "[FROZEN-NR-EDITOR] ";

    protected override IGameDataEngine? GetEngine()
    {
        if (!_fixture.Available)
        {
            Assert.Skip("NR Editor static files not found (run setup.ps1) — skipping frozen NR Editor GameData tests");
            return null;
        }

        return _fixture.Engine;
    }

    [Theory]
    [MemberData(nameof(AllGameDataSpecs))]
    public void Spec(string specName) => RunSpec(specName);
}
