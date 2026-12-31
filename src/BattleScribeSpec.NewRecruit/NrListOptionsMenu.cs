using Microsoft.Playwright;

namespace BattleScribeSpec.NewRecruit;

/// <summary>
/// The List Options menu of NR's roster editor: the button that opens it and its items.
/// </summary>
/// <remarks>
/// One record, because the UI roster driver works through it and <see cref="HarRecorder"/> opens the Add
/// Force dialog from it. Found by wording, unlike the dialogs: the button and the items carry nothing else
/// that tells one from another.
/// </remarks>
public static class NrListOptionsMenu
{
    /// <summary>The button that opens the menu.</summary>
    public static ILocator Button(IPage page)
        => page.Locator(".dotsMenuContainer").Filter(new() { HasText = "List Options" }).First;

    /// <summary>
    /// An item of the menu, by its label. The menu is the ARIA menu the button opens; only one is open at a
    /// time.
    /// </summary>
    public static ILocator Item(IPage page, string label)
        => page.Locator("[role='menu']").GetByRole(AriaRole.Menuitem, new() { Name = label, Exact = true });
}
