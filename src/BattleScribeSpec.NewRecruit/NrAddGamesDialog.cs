using Microsoft.Playwright;

namespace BattleScribeSpec.NewRecruit;

/// <summary>
/// The controls on NR's games page (<c>/app/MySystems</c>) that lead to importing game data from a
/// folder: the page's "add games" button, the dialog it opens, and the folder button in that dialog.
/// </summary>
/// <remarks>
/// <para>
/// One record, because two callers drive them: the UI roster driver's setup, and
/// <see cref="HarRecorder"/>, which opens the dialog so that its chunks enter the recording.
/// </para>
/// <para>
/// <b>Nothing here matches on wording.</b> Both buttons used to be found by their text, and NR
/// reworded both in one redesign while the import behind them stayed the same — every NR UI spec then
/// waited out its setup on a label nobody renders. The selectors below are what the controls ARE: the
/// page header's one primary button, the list of installable games, and the button carrying the folder
/// icon. NR names an icon in its class (<c>nr-folder</c>), so the icon says which button this is
/// whatever the label, the language, or the order of the buttons.
/// </para>
/// </remarks>
public static class NrAddGamesDialog
{
    /// <summary>The dialog, identified by the one thing only it contains: the list of games to install.</summary>
    public const string DialogSelector = "[role='dialog']:has(.select-installs)";

    /// <summary>The games page's "add games" button: the one primary action in the page's header.</summary>
    public static ILocator OpenButton(IPage page) => page.Locator(".mySystems header button.primary");

    /// <summary>The dialog itself. NR keeps it in its popup layer, outside the page that opened it.</summary>
    public static ILocator Dialog(IPage page) => page.Locator(DialogSelector);

    /// <summary>
    /// The dialog's "add from a folder" button. It calls <c>showDirectoryPicker()</c>, and NR closes the
    /// dialog by itself once it has imported what the picker returned.
    /// </summary>
    public static ILocator FolderButton(IPage page) => Dialog(page).Locator("button:has(.nr-folder)");
}
