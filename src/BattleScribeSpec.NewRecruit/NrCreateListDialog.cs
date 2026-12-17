using Microsoft.Playwright;

namespace BattleScribeSpec.NewRecruit;

/// <summary>
/// The controls of NR's Create List dialog: the button that opens it, its name field, its faction
/// picker, the force choice it offers when a book has more than one, and the button that creates.
/// </summary>
/// <remarks>
/// One record, because two callers drive them: the UI roster driver, which creates every roster here,
/// and <see cref="HarRecorder"/>, which opens the dialog and its faction picker so that the code they
/// load enters the recording. Nothing here matches on wording — see <see cref="NrAddGamesDialog"/> for
/// what that costs.
/// </remarks>
public static class NrCreateListDialog
{
    /// <summary>
    /// The dialog, identified by the AddList component's own root. Not by its place in the popup layer:
    /// that layer can hold several dialogs, and every one of them has the same frame.
    /// </summary>
    public const string DialogSelector = "[role='dialog']:has(.addlist)";

    /// <summary>The choice of force: one button per force, rendered only when the book offers several.</summary>
    public const string ForceChoiceSelector = DialogSelector + " .al-cells button.al-cell";

    /// <summary>
    /// The button that creates the list. NR renders it only once the chosen book has loaded, so its
    /// presence is also the answer to "did the book load".
    /// </summary>
    public const string CreateButtonSelector = DialogSelector + " .al-footer button.primary";

    /// <summary>What the dialog shows instead of that button when the chosen book did not load.</summary>
    public const string BookErrorSelector = DialogSelector + " .al-error";

    /// <summary>The navbar's "new list" link, by its icon.</summary>
    public static ILocator OpenButton(IPage page) => page.Locator("a:has(.add-list)");

    /// <summary>The dialog itself.</summary>
    public static ILocator Dialog(IPage page) => page.Locator(DialogSelector);

    /// <summary>The list's name.</summary>
    public static ILocator NameInput(IPage page) => Dialog(page).Locator("#al-name");

    /// <summary>The faction field, which opens the picker.</summary>
    public static ILocator FactionField(IPage page) => Dialog(page).Locator(".factionSelect button.nrp-field");

    /// <summary>
    /// The faction picker's options, outside the dialog: NR renders the open picker in a layer of its own,
    /// with code it fetches the first time any picker opens.
    /// </summary>
    public static ILocator FactionOptions(IPage page) => page.Locator(".faction-picker [role='option']");

    /// <summary>
    /// The option for the book named <paramref name="bookName"/>, whole name and nothing else. The name is
    /// the option's accessible name: its visible text is shortened, with the book's family as a heading.
    /// </summary>
    public static ILocator FactionOption(IPage page, string bookName)
        => page.Locator(".faction-picker").GetByRole(AriaRole.Option, new() { Name = bookName, Exact = true });

    /// <summary>The button that creates the list.</summary>
    public static ILocator CreateButton(IPage page) => page.Locator(CreateButtonSelector);
}
