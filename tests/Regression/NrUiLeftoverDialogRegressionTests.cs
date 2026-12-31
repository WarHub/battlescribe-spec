using BattleScribeSpec.NewRecruit;
using BattleScribeSpec.Roster;

namespace BattleScribeSpec.Tests.Regression;

/// <summary>
/// Guards the browser reset between two specs of the UI roster lane: it closes every dialog the last spec
/// left open.
/// </summary>
/// <remarks>
/// <para>
/// The lane runs its specs one after another in one browser. A spec NR refuses to build a roster for fails
/// with the Create List dialog on screen, and a change of route does not close NR's dialogs, so the next
/// spec's clicks landed on it. Each waited out <c>NrUiTimeouts.BeforeFallback</c>, 8 seconds, before the
/// driver dispatched the event past the dialog. No verdict changed, so nothing reported it: 19 such clicks,
/// two and a half minutes, in every run of the lane.
/// </para>
/// <para>
/// In the lane's collection and on its engine, because the reset under test is the one the lane does after
/// each spec and the dialogs are NR's own. It calls the engine itself: <see cref="RosterRunner"/> cleans up
/// before it returns, too early to see the dialog.
/// </para>
/// </remarks>
[Collection("FrozenNrUiRoster")]
[Trait("Category", "Conformance")]
[Trait("Engine", "FrozenNrUiRoster")]
public sealed class NrUiLeftoverDialogRegressionTests(FrozenNrUiRosterFixture fixture)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // NR closes one layer per Escape, and an open picker is a layer over the dialog.
    public async Task Cleanup_ClosesTheDialogsAFailedSpecLeavesOpen(bool withThePickerOpen)
    {
        Assert.SkipWhen(!fixture.Available,
            "Frozen HAR file or Playwright browsers missing (run setup.ps1) — skipping frozen NR UI tests");

        var engine = fixture.Engine!;
        var page = engine.Browser.Page;
        try
        {
            // force-add-single: its catalogue has no entries, so NR's Create List dialog refuses it.
            var path = ConformanceTestBase.AllSpecPaths().Single(s => Path.GetFileName(s.Path) == "force-add-single.yaml").Path;
            var spec = SpecLoader.Load(path);
            var (gameSystem, catalogues) = SpecLoader.GetSetupData(spec.Setup, spec.Id);
            Assert.Empty(engine.Setup(gameSystem, catalogues));
            Assert.Throws<InvalidOperationException>(() => engine.AddForce("fe-patrol", "cat-1"));

            // Without a dialog on screen the assertion below would hold for the wrong reason.
            Assert.Equal(1, await NrCreateListDialog.Dialog(page).CountAsync());
            if (withThePickerOpen)
            {
                await NrCreateListDialog.FactionField(page).ClickAsync();
                await NrCreateListDialog.FactionOptions(page).First.WaitForAsync();
            }
        }
        finally
        {
            engine.Cleanup();
        }

        Assert.Equal(0, await page.Locator("[role='dialog']:visible").CountAsync());
    }
}
