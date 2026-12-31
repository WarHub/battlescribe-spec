using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace BattleScribeSpec.NewRecruit;

/// <summary>
/// The controls of NR's Add Force dialog: the button an empty roster opens it with, the picker that says
/// which catalogue the force comes from, the row of each force on offer, and the button that closes it.
/// </summary>
/// <remarks>
/// <para>
/// One record, because two callers drive them: the UI roster driver, which adds every force after a
/// roster's first here, and <see cref="HarRecorder"/>, which opens the dialog so that a control NR moves
/// fails the recording. NR 39.18 did move them: until then the forces were a panel in the page
/// (<c>.forces</c>), and the driver waited out every added force on a panel nothing renders.
/// </para>
/// <para>
/// <b>The dialog lists more than the roster's own forces.</b> Under "New force" it has a section for each
/// force that can take child forces, with rows of the same kind, so a child force can share the name of a
/// top-level one. The selectors below stay in the "New force" section: it is the only one whose rows are a
/// child of the dialog's root, the others sit in an element of their own.
/// </para>
/// </remarks>
public static class NrAddForceDialog
{
    /// <summary>The dialog, identified by the AddForce component's own root.</summary>
    public const string DialogSelector = "[role='dialog']:has(.addForce)";

    /// <summary>One row per force the roster can take from the chosen catalogue. NR leaves hidden ones out.</summary>
    public const string ForceRowsSelector = DialogSelector + " .addForce > .rows > .row";

    /// <summary>
    /// The button a roster without forces shows in place of them. With forces present NR can show one like
    /// it for child forces, so then the way in is the List Options menu.
    /// </summary>
    public static ILocator EmptyRosterButton(IPage page) => page.Locator("button.add-force-btn");

    /// <summary>The dialog itself.</summary>
    public static ILocator Dialog(IPage page) => page.Locator(DialogSelector);

    /// <summary>
    /// The catalogue picker: NR's select component, whose native <c>select</c> carries the value and raises
    /// the change the component listens to.
    /// </summary>
    public static ILocator CataloguePicker(IPage page) => Dialog(page).Locator(".addForce > .rows > .pick select");

    /// <summary>The rows of the forces on offer. They arrive after the dialog does: NR asks the book for them.</summary>
    public static ILocator ForceRows(IPage page) => page.Locator(ForceRowsSelector);

    /// <summary>The row of the force named <paramref name="forceName"/>, whole name and nothing else.</summary>
    public static ILocator ForceRow(IPage page, string forceName)
        => ForceRows(page).Filter(new()
        {
            Has = page.Locator(".name", new() { HasTextRegex = new Regex($@"^\s*{Regex.Escape(forceName)}\s*$") }),
        });

    /// <summary>
    /// The button in <paramref name="row"/> that adds the force. The last one of its kind: a row with
    /// presets has a second, for those, ahead of it.
    /// </summary>
    public static ILocator AddButton(ILocator row) => row.Locator("button.sq").Last;

    /// <summary>
    /// Closes the dialog and returns once it is gone. NR leaves it open after adding a force, and while open
    /// it covers the whole editor.
    /// </summary>
    public static async Task CloseAsync(IPage page, float? timeoutMs = null)
    {
        await Dialog(page).Locator("button.nr-dialog-x").ClickAsync(new() { Timeout = timeoutMs });
        await Dialog(page).WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = timeoutMs });
    }
}
