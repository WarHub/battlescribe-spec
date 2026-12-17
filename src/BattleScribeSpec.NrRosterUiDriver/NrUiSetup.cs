using BattleScribeSpec.NewRecruit;
using Microsoft.Playwright;

namespace BattleScribeSpec.NrRosterUiDriver;

/// <summary>
/// Helpers for the setup phase of NrRosterUiEngine:
///   1. Loading game data files into NR via the add-games dialog's folder import
///      (mocking showDirectoryPicker so NR handles its full init pipeline).
///   2. Creating a new roster/list via the NR "Create List" UI dialog.
/// </summary>
public static class NrUiSetup
{
    /// <summary>
    /// Load game data XML files into NR via its native add-from-a-folder UI flow.
    /// Injects a directory picker mock, then navigates to MySystems, opens the add-games dialog and
    /// clicks its folder button (<see cref="NrAddGamesDialog"/>), so NR handles the full loading
    /// pipeline itself.
    /// </summary>
    public static async Task LoadGameDataAsync(
        NewRecruitBrowser browser,
        IReadOnlyList<(string FileName, string Content)> files,
        string? systemId)
    {
        var page = browser.Page;

        // Navigate to the MySystems (game library) page.
        //
        // This used to click `a[href*='MySystems']` — NR's "Home" navbar link. That link was removed
        // from the app navbar between client v34.93 and v35.12, so the click became a 30s timeout the
        // moment testdata.json's HAR tag was bumped (#301): "Setup failed: TimeoutException ... waiting
        // for Locator("a[href*='MySystems']")". The route itself never changed — /app still redirects
        // to /app/MySystems, and the link was `router-link-exact-active` on arrival, i.e. the click was
        // already a no-op navigation. So ask the router for the route rather than depending on a nav
        // control NR is free to restyle or drop.
        await NrUiTiming.MeasureAsync("load-gamedata/route-mysystems", () =>
            browser.NavigateToRouteAsync("/app/MySystems"));

        // Wait for MySystems to have actually rendered, rather than for 500ms to pass.
        //
        // The page's add-games button is the control this method clicks two statements below, and it
        // exists only on this page — so its visibility IS "the route settled and painted", which is
        // what the sleep was standing in for. Measured at ~30ms against a flat 500ms, and strictly
        // stronger: a slow render satisfies this and did not satisfy the sleep.
        // Install the system from MySystems, retrying the WHOLE sequence if NR navigates away.
        //
        // The four steps below (be on MySystems, open the add-games dialog, choose the folder import,
        // and see NR finish it) are one unit of work, and the page can be taken out from
        // under any of them: the previous spec's CreateRosterAsync returns while NR's own navigation
        // to the editor may still be in flight, and when it lands it takes this page with it. The
        // controls used here exist only on MySystems, so they were visible, then gone.
        //
        // That was misread twice, as an animating element and then as a re-render, and "fixed" twice
        // by guarding a single step. Guarding the WAIT was not enough precisely because the drift
        // happens after it: the wait passes, and the click a moment later is on MyLists. Only the
        // failure message printing page.Url settled what was actually happening.
        //
        // Retried rather than waited out. Losing a race to another navigation is fixed by asserting
        // the route again, not by more patience — and only when the page really has drifted, so a
        // genuine failure still fails on its first attempt instead of three times as slowly.
        // A note on the numbers below: every Timeout here is a CEILING, not a cost. These waits
        // return the moment their condition holds — measured at ~17-30ms locally — so a generous
        // bound is free in the common case and only decides how long a genuinely stuck run takes to
        // report. They were first set to 5-10s, which passed a 363-spec lane twice locally and then
        // failed two specs on a Linux/headless CI runner with "Setup failed: Timeout 10000ms
        // exceeded". That is the wrong trade: a ceiling tight enough to fail a slow-but-correct run
        // buys nothing, because nothing is waiting for it when things are healthy.
        //
        // ── The FOURTH step, and why it was not always inside this loop ──
        //
        // The guarded unit used to end at "the folder button was clicked". But that only establishes
        // that the BUTTONS WERE PRESSED; what the caller needs is that the SYSTEM IS INSTALLED, and
        // that landed one statement later, outside the loop. A drift into that window was past the
        // guard and unrecoverable. It presented as `Setup failed: TimeoutException: Timeout 30000ms
        // exceeded` on a different spec each run, roughly one run in two across the 363-spec lane
        // (runs 31409213032 and 31415790894, on PRs that touched neither this driver nor NR) — the
        // same cause as the races above, one step further along.
        //
        // Raising the ceiling was the obvious response and the wrong one, and it had already been
        // tried: this is the exact pair of specs that prompted 10s → 30s (see NrUiTimeouts). That
        // took two failures per run down to about half of one, which reads as progress and is really
        // the signature of a bound clipping TWO DIFFERENT POPULATIONS — slow-but-correct installs
        // stopped being clipped, while a page that has already been navigated away has nothing to
        // wait for and does not install faster with more patience.
        //
        // The measurement settles it. Over a clean 363-spec lane (NR_UI_TIMINGS=1, 340 passed / 23
        // expected failures / 0 failures), `load-gamedata/wait-local-library` ran 363 times at avg
        // 67ms, min 3ms, max 5066ms — roughly SIX TIMES of headroom under its 30s ceiling. Nothing
        // here is running out of time. The same run shows the race alive and frequent, and the phase
        // counts locate every occurrence: four "navigated to '/app/MyLists' mid-install" retries,
        // wait-mysystems-rendered 367 (= 363 + those 4), click-add-more-games 365,
        // click-add-from-folder 363. So every drift observed LOCALLY arrives during the guarded
        // clicks — which is precisely why the guard has always looked sufficient. What walks past it
        // is the same drift arriving in the window after them: 67ms wide on average, 5s at its worst.
        var addGames = NrAddGamesDialog.OpenButton(page);
        var dialog = NrAddGamesDialog.Dialog(page);
        var addFromFolder = NrAddGamesDialog.FolderButton(page);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await NrUiTiming.MeasureAsync("load-gamedata/wait-mysystems-rendered", async () =>
                {
                    await WaitForSetupConditionAsync(
                        page,
                        "the MySystems route arrived",
                        "() => location.pathname.includes('MySystems')",
                        null,
                        NrUiTimeouts.Condition,
                        "() => 'pathname=' + location.pathname");
                    await addGames.WaitForAsync(
                        new() { State = WaitForSelectorState.Visible, Timeout = NrUiTimeouts.Interaction });
                    await WaitForTransitionsAsync(page);
                });

                // Inject the directory picker mock — AFTER the navigation, not before it.
                //
                // It used to be the first thing this method did, which put an `evaluate` immediately
                // before a navigation and immediately after the previous spec's cleanup navigation.
                // Both are hazards: the mock is installed into a context the next line is about to
                // change, and the evaluate can land while a route change is still settling, which
                // Playwright reports as "Execution context was destroyed".
                //
                // It also has to be re-injected per attempt: a navigation clears it.
                await NrUiTiming.MeasureAsync("load-gamedata/inject-picker-mock", () =>
                    InjectDirectoryPickerMockAsync(page, files));

                // Only when the dialog is not already up. NR keeps it in its popup layer, so a retry
                // that comes back to MySystems after the page drifted away finds it still open — over
                // the button this would otherwise try to click.
                if (!await dialog.IsVisibleAsync())
                {
                    await NrUiTiming.MeasureAsync("load-gamedata/click-add-games", () =>
                        ClickWhenReadyAsync(page, addGames, "the games page's add-games button"));
                }

                // Triggers showDirectoryPicker(). No wait before it: the 500ms that used to sit here
                // stood in for "the popup has rendered its options", which ClickAsync already waits
                // for — on the specific element, with actionability — so the sleep could only be
                // redundant or too short.
                await NrUiTiming.MeasureAsync("load-gamedata/click-add-from-folder", () =>
                    ClickWhenReadyAsync(page, addFromFolder, "the add-games dialog's folder button"));

                // Wait for NR to finish loading (system appears marked as local).
                //
                // Inside the loop, because this is the step that says the unit of work SUCCEEDED —
                // everything above it only says the buttons were pressed. Clicking the folder button
                // on a page that is about to be replaced is indistinguishable from clicking it on one
                // that is not, right up until this wait never completes.
                await NrUiTiming.MeasureAsync("load-gamedata/wait-local-library", () =>
                    WaitForSetupConditionAsync(
                        page,
                        $"NR installed the game data for system '{systemId ?? "(any)"}'",
                        """
                        (systemId) => {
                            const pinia = document.querySelector('#__nuxt')?.__vue_app__?.config?.globalProperties?.$pinia;
                            const sysStore = pinia?._s?.get('systemsStore');
                            if (systemId) return !!sysStore?.localLibrary?.[systemId];
                            return Object.keys(sysStore?.localLibrary || {}).length > 0;
                        }
                        """,
                        systemId,
                        NrUiTimeouts.Condition,
                        """
                        () => {
                            const pinia = document.querySelector('#__nuxt')?.__vue_app__?.config?.globalProperties?.$pinia;
                            const sysStore = pinia?._s?.get('systemsStore');
                            const keys = Object.keys(sysStore?.localLibrary || {});
                            return 'pathname=' + location.pathname
                                + ', localLibrary=[' + keys.join(', ') + ']'
                                + ', systemsStore=' + (sysStore ? 'present' : 'MISSING');
                        }
                        """));

                // ...and for NR to close the dialog, which is how it says the import is over: the
                // system is in the library before its catalogues are added to it, and NR closes the
                // dialog only after awaiting all of that. It also leaves nothing over the page.
                // Waited for rather than clicked: the close button is there throughout, and pressing
                // it would take the dialog off an import still running.
                await NrUiTiming.MeasureAsync("load-gamedata/wait-dialog-closed", () =>
                    WaitForSetupConditionAsync(
                        page,
                        "NR finished the folder import and closed the add-games dialog",
                        "(selector) => !document.querySelector(selector)",
                        NrAddGamesDialog.DialogSelector,
                        NrUiTimeouts.Condition,
                        """
                        () => 'pathname=' + location.pathname + ', dialogs=['
                            + [...document.querySelectorAll('[role=dialog]')]
                                .map(d => (d.textContent || '').replace(/\s+/g, ' ').trim().slice(0, 120))
                                .join(' | ') + ']'
                        """));

                break;
            }
            catch (Exception ex) when (attempt < 3 && ex is TimeoutException or InvalidOperationException)
            {
                var path = await page.EvaluateAsync<string>("() => location.pathname");
                if (path.Contains("MySystems", StringComparison.Ordinal))
                {
                    throw; // Still on the right page — this is a real failure, not a lost race.
                }

                Console.Error.WriteLine(
                    $"[nr-ui] navigated to '{path}' mid-install (attempt {attempt}) — returning to "
                    + "MySystems and starting the sequence again.");
                await browser.NavigateToRouteAsync("/app/MySystems");
            }
        }
    }

    /// <summary>
    /// Waits for <paramref name="conditionJs"/>, and reports what it was waiting for — and what the
    /// page looked like instead — when it does not arrive.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Exists because a bare Playwright timeout is anonymous.</b> A locator wait names its target
    /// ("waiting for Locator(\"a[href*='MySystems']\")"), but <c>WaitForFunctionAsync</c> has no
    /// locator to name, so every one of them fails with the same seven words:
    /// <c>Timeout 30000ms exceeded.</c> Setup has two of them, they mean opposite things — "the route
    /// never arrived" versus "NR never installed the game data" — and for two CI runs there was no
    /// way to tell which had happened, on a lane where the answer decides between re-run and
    /// investigate.
    /// </para>
    /// <para>
    /// The observation is the point, not the label. <c>observeJs</c> reads back the very state the
    /// condition was testing, so the message carries the counter-evidence rather than asserting a
    /// cause: <c>localLibrary=[]</c> with <c>pathname=/app/MyLists</c> is the lost-page race, while
    /// the same empty library on <c>/app/MySystems</c> is NR genuinely failing to install. The same
    /// distinction the retry loop above makes, made legible to whoever reads the failure.
    /// </para>
    /// <para>
    /// Kept as a <see cref="TimeoutException"/> deliberately: the retry loop discriminates on that
    /// type, so a friendlier exception here would silently opt these waits out of the guard that
    /// makes them survivable.
    /// </para>
    /// </remarks>
    internal static async Task WaitForSetupConditionAsync(
        IPage page,
        string what,
        string conditionJs,
        object? arg,
        int timeoutMs,
        string observeJs)
    {
        try
        {
            await page.WaitForFunctionAsync(conditionJs, arg, new() { Timeout = timeoutMs });
        }
        catch (TimeoutException)
        {
            string observed;
            try
            {
                observed = await page.EvaluateAsync<string>(observeJs) ?? "(no observation)";
            }
            catch (Exception ex)
            {
                // The page can be gone entirely — that IS the observation.
                observed = $"(could not be read: {ex.GetType().Name}: {ex.Message})";
            }

            throw new TimeoutException(
                $"NR UI setup: waited {timeoutMs}ms for {what} and it did not happen "
                + $"(page: {page.Url}). Observed: {observed}.");
        }
    }

    /// <summary>
    /// Injects a mock for <c>window.showDirectoryPicker</c> that returns a fake
    /// <c>FileSystemDirectoryHandle</c> containing the provided XML file data.
    /// <para>
    /// When NR's "Load from Folder" button is clicked, it calls <c>showDirectoryPicker()</c>,
    /// iterates the entries, reads file contents, and passes them to <c>loadSystemFromFs</c>.
    /// This mock intercepts that call and returns our spec data without needing real
    /// filesystem permissions (which Playwright cannot grant for the File System Access API).
    /// </para>
    /// <para>
    /// The mock is one-shot: after the first call it restores the original (or removes the mock),
    /// preventing interference with subsequent tests.
    /// </para>
    /// </summary>
    public static async Task InjectDirectoryPickerMockAsync(
        IPage page,
        IReadOnlyList<(string FileName, string Content)> files)
    {
        var fileData = files.Select(f => new { name = f.FileName, content = f.Content }).ToArray();

        await page.EvaluateAsync("""
            (fileData) => {
                const originalPicker = window.showDirectoryPicker;

                window.showDirectoryPicker = async () => {
                    // Restore original after first use (one-shot mock)
                    if (originalPicker) {
                        window.showDirectoryPicker = originalPicker;
                    } else {
                        delete window.showDirectoryPicker;
                    }

                    // Build fake File objects
                    const fakeFiles = fileData.map(f => {
                        const blob = new Blob([f.content], { type: 'application/xml' });
                        return new File([blob], f.name, { type: 'application/xml' });
                    });

                    // Build fake FileSystemFileHandle objects
                    const fileHandles = fakeFiles.map(file => ({
                        kind: 'file',
                        name: file.name,
                        getFile: async () => file,
                    }));

                    // Return a fake FileSystemDirectoryHandle
                    return {
                        kind: 'directory',
                        name: 'spec-data',
                        values: async function* () {
                            for (const handle of fileHandles) {
                                yield handle;
                            }
                        },
                        entries: async function* () {
                            for (const handle of fileHandles) {
                                yield [handle.name, handle];
                            }
                        },
                        keys: async function* () {
                            for (const handle of fileHandles) {
                                yield handle.name;
                            }
                        },
                        getFileHandle: async (name) => {
                            const h = fileHandles.find(fh => fh.name === name);
                            if (!h) throw new DOMException('File not found: ' + name, 'NotFoundError');
                            return h;
                        },
                    };
                };
            }
            """, fileData);
    }

    /// <summary>
    /// Creates a new roster in NR via the Create List UI dialog.
    /// Flow: navigates to MyLists → opens the dialog → chooses the faction → names the list → chooses
    /// the force when the book offers several → creates it.
    /// </summary>
    public static async Task<string?> CreateRosterAsync(
        IPage page,
        string rosterName,
        string? preferredCatalogueName = null,
        string? preferredForceEntryId = null)
    {
        // By route, not by clicking the navbar link: NR's message bar renders over that link, and
        // Playwright will not click an element another one covers. Routes are the stable contract
        // (see NewRecruitBrowser.PushRouteAsync); navbar controls are NR's to restyle.
        await NrUiTiming.MeasureAsync("create-roster/click-mylists", () =>
            NewRecruitBrowser.PushRouteAsync(page, "/app/MyLists"));

        // Wait for the MyLists route, rather than for 500ms to pass, so the dialog is not opened on a
        // page that a navigation still in flight is about to replace.
        await NrUiTiming.MeasureAsync("create-roster/wait-mylists-route", async () =>
        {
            await page.WaitForFunctionAsync(
                "() => location.pathname.includes('MyLists')",
                null,
                new() { Timeout = NrUiTimeouts.Condition });
            await WaitForTransitionsAsync(page);
        });

        await NrUiTiming.MeasureAsync("create-roster/click-new", () =>
            ClickWhenReadyAsync(page, NrCreateListDialog.OpenButton(page), "the navbar's new-list link"));
        await NrCreateListDialog.Dialog(page).WaitForAsync(
            new() { State = WaitForSelectorState.Visible, Timeout = NrUiTimeouts.Interaction });

        // Choose the faction, always, rather than trusting the one the dialog opens on. NR preselects a
        // book of its own — the only playable one, or the book of the list last edited — and in a lane
        // that runs specs one after another in one browser, "the list last edited" is the previous
        // spec's.
        await NrUiTiming.MeasureAsync("create-roster/select-faction", () =>
            SelectFactionAsync(page, preferredCatalogueName));

        // Wait for NR's two outcomes instead of timing them. NR renders the create button only once the
        // chosen book has loaded, and an error instead of it when the book cannot be loaded, so the two
        // are mutually exclusive and both positive.
        //
        // The create button is not enough on its own, and it never was. The book object and the form are
        // ready long before the catalogue is PARSED, and until it is, NR builds the force from the GAME
        // SYSTEM: this once showed as "force[0].name: expected Catalogue Detachment but got GS
        // Detachment", in a lane that ran specs one after another through one browser and nowhere
        // else. The parse lands as `manager.catalogueFiles[id].catalogue`, carrying the
        // forceEntries/forces/gameSystem the roster is built from. (`manager.loadedCatalogues[id]` looks
        // like that signal and is not: it is the shallow entry NR makes when the SYSTEM is installed, so
        // it holds before the faction is even chosen.)
        //
        // `.al-loaded` is NR's own busy marker for the book it is loading; a click on the create button
        // while it is busy is ignored, not queued.
        var outcome = await NrUiTiming.MeasureAsync("create-roster/wait-catalogue-outcome", async () =>
        {
            var handle = await page.WaitForFunctionAsync(
                """
                ([wantName, dialogSelector, createSelector, errorSelector]) => {
                    if (!document.querySelector(dialogSelector)) { return null; }
                    if (document.querySelector(errorSelector)) { return 'error'; }
                    if (!document.querySelector(createSelector)) { return null; }
                    if (document.querySelector(dialogSelector + ' .al-loaded[aria-busy="true"]')) { return null; }

                    const pinia = document.querySelector('#__nuxt')
                        ?.__vue_app__?.config?.globalProperties?.$pinia;
                    const files = pinia?._s?.get('systemsStore')?._selectedSystem?.manager?.catalogueFiles;
                    if (!files) { return null; }

                    const parsed = Object.values(files)
                        .map(f => f && f.catalogue)
                        .filter(c => c && c.book && c.gameSystem);
                    if (parsed.length === 0) { return null; }

                    // When a specific faction was chosen, wait for THAT one rather than for any
                    // catalogue: with several loaded, "some catalogue is parsed" is satisfied by the
                    // wrong one, which is precisely the multi-catalogue bug class this driver has
                    // already been bitten by twice.
                    if (wantName && !parsed.some(c => (c.book.name ?? c.name) === wantName)) { return null; }
                    return 'ready';
                }
                """,
                new object?[]
                {
                    preferredCatalogueName,
                    NrCreateListDialog.DialogSelector,
                    NrCreateListDialog.CreateButtonSelector,
                    NrCreateListDialog.BookErrorSelector,
                },
                new() { Timeout = NrUiTimeouts.Condition });
            return await handle.JsonValueAsync<string>();
        });

        // NR refuses to build a list from a catalogue it cannot load. Report the observation and the
        // causes actually known, rather than asserting one that was never checked.
        //
        // Measured across 56 roster specs: every failure here was a spec whose catalogue is EMPTY, and
        // not one of them declares `library`. The threshold is at least one SELECTABLE entry —
        // selectionEntries or entryLinks — anywhere NR can reach; force and category entries do not
        // count (ordering/ordering-nested-forces and force/force-with-categories both have those, and
        // both fail). A book with no forces fails here too: NR's book loader reads the first force's id
        // unguarded and lands in its own error branch.
        if (outcome == "error")
        {
            throw new InvalidOperationException(
                $"Create List dialog could not load catalogue '{preferredCatalogueName}'. " +
                "NR's Create List dialog needs a catalogue with loadable content: this is what an empty " +
                "catalogue looks like (no selectionEntries/entryLinks/etc., and none in the gameSystem " +
                "either), and it is also what a library catalogue looks like. The store-direct " +
                "`newrecruit` engine builds these rosters fine — it is the UI dialog that refuses, so a " +
                "spec failing only here is an NR-UI limitation, not a data error.");
        }

        // Let NR finish parsing the catalogue BEFORE the list is created.
        //
        // Position matters more than duration here, which cost a lane run to learn: the same wait
        // placed AFTER creation left 63 specs failing, because a list built from a half-parsed
        // catalogue is wired to incomplete data and no later waiting repairs it. On 37.6 it cost about
        // 1.5s, because that is how long NR's parse took; on 39.17 the outcome wait above already
        // waits for the parse, so this one finds every book processed and returns at once.
        await WaitForCatalogueWorkSettledAsync(page);

        // Set the list name BEFORE creating: NR builds the list under `listName || "Unnamed list"` at the
        // moment of the click. The fill is enough to commit it — the field updates its model on `input`.
        await NrUiTiming.MeasureAsync("create-roster/fill-name", () =>
            NrCreateListDialog.NameInput(page).FillAsync(rosterName));

        await NrUiTiming.MeasureAsync("create-roster/choose-force", () =>
            ChooseForceAsync(page, preferredForceEntryId, preferredCatalogueName));

        await NrUiTiming.MeasureAsync("create-roster/click-create", () =>
            ClickWhenReadyAsync(page, NrCreateListDialog.CreateButton(page), "the Create List dialog's create button"));

        // Wait for NR to actually build the list, rather than guessing how long that takes.
        //
        // This was a flat 2000ms — the single most expensive line in the lane (2s x 363 specs = 12
        // minutes) and, more importantly, a silent-failure risk rather than merely a slow one. The
        // evaluate below is a ONE-SHOT SNAPSHOT: it returns null when `currentList.army` is not ready
        // yet, and on that path `window.__bsspec` is never created at all. Nothing downstream repairs
        // that — WaitForEditorLoadedAsync, three lines later in the only caller, guards its sync with
        // `if (window.__bsspec && ...)`, so it UPDATES an existing handle and never makes one. Since
        // __bsspec is the state reader's only source, a create that ran slow produced a roster that
        // nothing could read, at whatever distance from here the first read happened to be.
        //
        // The condition below is the one WaitForEditorLoadedAsync already waits for, so this is not a
        // new assumption about NR's timing. It is the assumption that was already being made — made
        // earlier, explicitly, and where its failure can still be attributed to roster creation.
        await NrUiTiming.MeasureAsync("create-roster/wait-army", () => page.WaitForFunctionAsync(
            """
            () => {
                const pinia = document.querySelector('#__nuxt')?.__vue_app__?.config?.globalProperties?.$pinia;
                return pinia?._s?.get('lists')?.currentList?.army != null;
            }
            """,
            null,
            new() { Timeout = NrUiTimeouts.Condition }));

        // ...and wait for the dialog to go away, which is a separate event from the list existing.
        //
        // NR awaits `$listStore.addList(...)` and only then closes the dialog, so the wait above can be
        // satisfied while the dialog is still mounted. That is not harmless: the dialog sits in the
        // popup layer over the editor, and a dialog of this kind once carried a `div.forces` of its own,
        // which AddForceByNameAsync's snapshot `page.Locator(".forces").First.IsVisibleAsync()` took
        // for the add-force panel — skipping the "Add Force" click and failing later as "Force 'X' not
        // found in the forces panel", which names the wrong cause. Cheaper to close the window here than
        // to teach every downstream selector about the popup layer.
        await NrUiTiming.MeasureAsync("create-roster/wait-dialog-closed", () =>
            page.WaitForSelectorAsync(
                NrCreateListDialog.DialogSelector,
                new() { State = WaitForSelectorState.Detached, Timeout = NrUiTimeouts.Interaction }));

        // After creation, set up __bsspec for state reading.
        var listKey = await NrUiTiming.MeasureAsync("create-roster/eval-bsspec", () => page.EvaluateAsync<string?>("""
            () => {
                try {
                    const pinia = document.querySelector('#__nuxt')
                        ?.__vue_app__?.config?.globalProperties?.$pinia;
                    const ls = pinia?._s?.get('lists');
                    const cl = ls?.currentList;
                    if (!cl?.army) return null;

                    window.__bsspec = {
                        army: cl.army,
                        book: cl.book,
                        row: cl.row,
                    };

                    return cl.row?.list_key || 'ui-created';
                } catch(e) {
                    return null;
                }
            }
            """));

        // Returns with NR's own navigation to the editor possibly still in flight: creating the list
        // routes the page to /app/Lists/<key>, nothing here asked for it, and it usually — not
        // always — lands before this returns. That is the one remaining source of the drift
        // LoadGameDataAsync retries; left to that retry deliberately (docs/nr-ui-roster-coverage.md
        // §5), because awaiting it means naming a route NR is free to move, to remove a race the
        // guard there already absorbs.
        return listKey;
    }

    /// <summary>
    /// Chooses the faction in the open Create List dialog: the book named <paramref name="bookName"/>,
    /// or the last one on offer when none is named (typically the non-library catalogue).
    /// </summary>
    /// <remarks>
    /// By the option's whole name, which is the book's name as the spec wrote it: the field shows a
    /// shortened form of it, and the picker groups books under their common prefix, so neither the
    /// visible text nor the position says which book an option is.
    /// </remarks>
    private static async Task SelectFactionAsync(IPage page, string? bookName)
    {
        await ClickWhenReadyAsync(page, NrCreateListDialog.FactionField(page), "the Create List dialog's faction field");

        var option = bookName is null
            ? NrCreateListDialog.FactionOptions(page).Last
            : NrCreateListDialog.FactionOption(page, bookName);
        try
        {
            await option.ClickAsync(new() { Timeout = NrUiTimeouts.Interaction });
        }
        catch (TimeoutException)
        {
            var offered = await NrCreateListDialog.FactionOptions(page).EvaluateAllAsync<string[]>(
                "els => els.map(e => e.getAttribute('aria-label') || (e.textContent || '').trim())");
            throw new InvalidOperationException(
                $"NR Create List: the faction picker offers no book named '{bookName ?? "(any)"}'. "
                + $"Offered: [{string.Join(", ", offered)}].");
        }

        // The picker closes itself on a choice; wait for that, so nothing of it lies over the dialog.
        await NrCreateListDialog.FactionOptions(page).First.WaitForAsync(
            new() { State = WaitForSelectorState.Detached, Timeout = NrUiTimeouts.Interaction });
    }

    /// <summary>
    /// Chooses the force the list is created with, when the book offers more than one and a force was
    /// asked for. A requested force that is not on offer leaves NR's own choice standing: the caller
    /// compares the force NR built with the one it asked for, and adds that one afterwards.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The choice is a set of buttons, one per force, and they carry the force's NAME — the id this
    /// driver holds is on the component, not in the DOM, and the build ships no devtools hooks to go up
    /// from an element to its component. So the AddList component is found by walking DOWN from the
    /// container's root vnode, and its <c>forces</c> — the array the buttons are rendered from, in order
    /// — answers which button is the force asked for, provided it still describes what is on screen.
    /// </para>
    /// <para>
    /// Choosing no longer creates the list, so the choice is made with a real click and then checked:
    /// NR's own <c>selectedForceId</c> must name the force asked for before the create button is
    /// pressed. Clicking a guessed button builds a wrong roster at a distance, so anything this cannot
    /// resolve throws instead.
    /// </para>
    /// </remarks>
    private static async Task ChooseForceAsync(IPage page, string? wantEntryId, string? catalogueName)
    {
        var buttons = page.Locator(NrCreateListDialog.ForceChoiceSelector);
        if (wantEntryId is null || await buttons.CountAsync() == 0)
        {
            // No force asked for, or one on offer (NR then offers no choice and builds that one).
            return;
        }

        var before = await ReadForceChoiceAsync(page);
        if (before.Index is null)
        {
            if (before.Mode == "not-offered")
            {
                return;
            }

            throw new InvalidOperationException(
                $"NR Create List: could not tell which force button is force entry '{wantEntryId}' "
                + $"(catalogue '{catalogueName}'): {before.Mode} — {before.Detail}.");
        }

        await buttons.Nth(before.Index.Value).ClickAsync(new() { Timeout = NrUiTimeouts.Interaction });

        var after = await ReadForceChoiceAsync(page);
        if (after.Selected != wantEntryId)
        {
            throw new InvalidOperationException(
                $"NR Create List: clicked the button for force entry '{wantEntryId}' (catalogue "
                + $"'{catalogueName}'), and NR's choice is '{after.Selected}'. The list was not created.");
        }

        async Task<(int? Index, string Mode, string Detail, string? Selected)> ReadForceChoiceAsync(IPage p)
        {
            var r = await p.EvaluateAsync<string[]>(
                """
                ([wantEntryId, buttonSelector]) => {
                    const buttons = [...document.querySelectorAll(buttonSelector)];
                    const names = buttons.map(b => (b.querySelector('.al-cell-name')?.textContent || '').trim());

                    // Walk DOWN from the container's root vnode. Teleport keeps its children in
                    // `vnode.children`, which is how this reaches a dialog in the popup layer.
                    const nuxt = document.querySelector('#__nuxt');
                    const seen = new Set();
                    const stack = nuxt && nuxt._vnode ? [nuxt._vnode] : [];
                    let addList = null;
                    let budget = 200000;
                    while (stack.length && budget-- > 0 && !addList) {
                        const v = stack.pop();
                        if (!v || typeof v !== 'object' || seen.has(v)) { continue; }
                        seen.add(v);
                        if (v.component) {
                            if (v.component.type && v.component.type.name === 'AddList') {
                                addList = v.component;
                                break;
                            }
                            stack.push(v.component.subTree);
                        }
                        if (v.suspense) {
                            stack.push(v.suspense.activeBranch, v.suspense.pendingBranch);
                        }
                        if (Array.isArray(v.children)) {
                            for (const c of v.children) {
                                if (c && typeof c === 'object') { stack.push(c); }
                            }
                        }
                    }
                    const proxy = addList && addList.proxy;
                    if (!proxy) { return ['no-component', names.join(' | '), '']; }

                    let forces = [];
                    try { forces = proxy.forces || []; } catch (e) { forces = []; }
                    const selected = String(proxy.selectedForceId ?? '');
                    if (forces.length !== buttons.length
                        || !forces.every((f, i) => (f.name || '').trim() === names[i])) {
                        return ['mismatch', 'buttons [' + names.join(' | ') + '], forces ['
                            + forces.map(f => f.name).join(' | ') + ']', selected];
                    }
                    const at = forces.findIndex(f => f.id === wantEntryId);
                    if (at < 0) { return ['not-offered', forces.map(f => f.id).join(', '), selected]; }
                    return ['index', String(at), selected];
                }
                """,
                new object[] { wantEntryId, NrCreateListDialog.ForceChoiceSelector });

            var mode = r.Length > 0 ? r[0] : "no-result";
            var detail = r.Length > 1 ? r[1] : "";
            var selected = r.Length > 2 && r[2].Length > 0 ? r[2] : null;
            return mode == "index"
                ? (int.Parse(detail, System.Globalization.CultureInfo.InvariantCulture), mode, detail, selected)
                : (null, mode, detail, selected);
        }
    }

    /// <summary>
    /// Waits out NR's page transitions, so a click is not aimed at a moving target.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Playwright refuses to click an element whose bounding box is still changing, and reports it
    /// as <c>element is not stable</c> after burning its full 30s default. That is exactly what 11
    /// of 363 specs did once the fixed sleeps came out of this file: the sleeps had been sitting
    /// through NR's route transitions, so nothing ever clicked mid-animation. The clicks were not
    /// blocked by an overlay and were not too early in any state sense — the target was moving.
    /// </para>
    /// <para>
    /// Running animations are the precise condition, so wait for those rather than for a duration.
    /// Infinite ones are excluded deliberately: a spinner never ends, and waiting for it would
    /// convert a 30s flake into a guaranteed hang.
    /// </para>
    /// <para>
    /// Tolerated rather than asserted. If something does animate forever, the click's own
    /// actionability check is still there and still reports it — this is a way to arrive at a good
    /// moment, not another thing that can fail setup.
    /// </para>
    /// </remarks>
    /// <summary>
    /// Clicks <paramref name="locator"/>, falling back to a dispatched event if NR will not hold it
    /// still.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Playwright will not click an element whose bounding box is still changing, and says so —
    /// <c>element is not stable</c> — after burning its full 30s default. Waiting for CSS animations
    /// to finish (<see cref="WaitForTransitionsAsync"/>) removed most of it, 11 failing specs down to
    /// 3, but not all: the remaining movement is LAYOUT REFLOW as NR's lists fill in, which runs no
    /// animation and so is invisible to <c>document.getAnimations()</c>.
    /// </para>
    /// <para>
    /// A forced click is the obvious next step and the wrong one: <c>Force = true</c> still clicks a
    /// screen COORDINATE, so against a moving target it lands wherever the element used to be.
    /// Dispatching the event to the element instead removes position from the question entirely —
    /// the handler runs on the node we resolved, whatever it is doing on screen.
    /// </para>
    /// <para>
    /// The normal path stays first and stays honest: a real click, with its full actionability
    /// checks, bounded by <see cref="NrUiTimeouts.BeforeFallback"/> because its failure is handled —
    /// the dispatch takes over — so a moving target costs seconds rather than the full
    /// <see cref="NrUiTimeouts.Interaction"/> ceiling. The dispatch is the fallback, not the default,
    /// because a real click is what a user does and it catches things a synthetic event cannot — an
    /// element covered by an overlay, for one.
    /// </para>
    /// </remarks>
    private static async Task ClickWhenReadyAsync(IPage page, ILocator locator, string what)
    {
        await WaitForTransitionsAsync(page);
        try
        {
            await locator.ClickAsync(new() { Timeout = NrUiTimeouts.BeforeFallback });
            return;
        }
        catch (TimeoutException)
        {
            // Falls through to the dispatch below.
        }

        // Re-establish the element before dispatching.
        //
        // A click can fail here for two different reasons and they need different handling. Most are
        // a MOVING target — NR reflowing — and a dispatch fixes those, since it delivers the event to
        // the node rather than to a screen coordinate. But three specs failed the dispatch too, which
        // a moving element cannot cause: dispatch only needs the node ATTACHED. Those had lost it
        // entirely between the visibility wait above and this click, because NR re-rendered the page
        // in between.
        //
        // So wait for it again rather than assuming it is still there. Locators re-resolve, so if NR
        // put the control back this finds it; the earlier version went straight to dispatch and
        // reported a 5s timeout whose message blamed reflow — a cause it had never checked.
        try
        {
            await locator.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = NrUiTimeouts.Interaction });
        }
        catch (TimeoutException)
        {
            throw new InvalidOperationException(
                $"NR UI: '{what}' did not come back after the click failed — it was visible a moment "
                + $"earlier and is now gone for {NrUiTimeouts.Interaction / 1000}s (page: {page.Url}). "
                + "This is NR re-rendering the page out from under the step, not a slow animation.");
        }

        Console.Error.WriteLine(
            $"[nr-ui] '{what}' would not take a real click within {NrUiTimeouts.BeforeFallback / 1000}s "
            + "— dispatching the event directly.");

        // Bounded too. DispatchEventAsync carries the same 30s default as ClickAsync, so leaving it
        // open turned an element that was genuinely absent into 8s + 30s = 38s of waiting rather
        // than the 30s it cost before this fallback existed — measured, on the run that added it.
        // Interaction, not OptionalProbe: this one is NOT tolerated — if the dispatch fails the
        // click fails, so it gets the same ceiling as any other interaction rather than the short
        // bound reserved for probes whose failure is handled.
        await locator.DispatchEventAsync(
            "click", eventInit: null, options: new() { Timeout = NrUiTimeouts.Interaction });
    }

    /// <summary>
    /// Waits for the page's running animations to finish, so a click does not land on a moving target.
    /// </summary>
    /// <remarks>
    /// Only animations on the document's clock count. New Recruit 39.17 gives its main scroll
    /// container three scroll-driven animations (<c>scroll-fade-vars</c>, <c>scroll-line-top</c>,
    /// <c>scroll-line-btm</c>, on a <c>ScrollTimeline</c>). Such an animation follows the scroll
    /// position, not time: it reports <c>running</c> for as long as the page exists and never
    /// finishes. Counting them turned this wait into a flat 5s every time it ran, four times per
    /// roster, which was 20 of the 24s each spec took on the first 39.17 lane. Infinite animations
    /// are left out for the same reason.
    /// </remarks>
    private static async Task WaitForTransitionsAsync(IPage page, int timeoutMs = 5_000)
    {
        try
        {
            await page.WaitForFunctionAsync(
                """
                () => {
                    if (!document.getAnimations) { return true; }
                    return !document.getAnimations().some(a => {
                        if (a.playState !== 'running') { return false; }
                        if (a.timeline !== document.timeline) { return false; }
                        const t = a.effect && a.effect.getComputedTiming
                            ? a.effect.getComputedTiming() : null;
                        return !t || t.iterations !== Infinity;
                    });
                }
                """,
                null,
                new() { Timeout = timeoutMs });
        }
        catch (TimeoutException)
        {
            // Something is animating indefinitely. Let the click speak for itself.
        }
    }

    /// <summary>
    /// Waits for the roster editor to fully load after navigating to /app/Lists/{listKey}.
    /// Once loaded, syncs window.__bsspec.army to currentList.army (the re-hydrated roster).
    /// </summary>
    /// <summary>
    /// Waits for NR to finish the catalogue work it starts when a faction is chosen.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is what the 1500ms sleep during roster creation was really buying, and it is why deleting
    /// that sleep broke 8 specs on the FIRST action rather than during creation: NR renders and wires
    /// the unit list before it has finished, so a '+' clicked in that window is silently discarded —
    /// not delayed, discarded, with a 10s wait proving it.
    /// </para>
    /// <para>
    /// Up to New Recruit 37.6, `manager.loadedCatalogues` draining to empty was the observable end of
    /// that work. It was found by snapshotting the whole store graph at the race and again 1500ms
    /// later, in the sequential context where the failure lives: of ~98,000 facts it was the only one
    /// that moved.
    /// </para>
    /// <para>
    /// The drain was a side effect, not the meaning. `loadedCatalogues` is NR's cache of processed
    /// books, emptied only by `unloadAll()`, which 37.6's create flow happened to call and 39.17's
    /// does not: 39.17 keeps the game system and the catalogue there, so "empty" never came and this
    /// wait cost its full bound on every spec. What the cache does say, in both versions, is whether
    /// each book is processed: a book's `process()` sets `loaded` and `init()` sets `initialized`, in
    /// one synchronous run, so a book with both set is done. "Every cached book is processed" is
    /// true of an empty cache too, which keeps the 37.6 meaning.
    /// </para>
    /// <para>
    /// Bounded and TOLERATED, because not every spec populates `loadedCatalogues` the same way, and a
    /// hard wait would hang one that never does; this costs such a spec the bound and everyone else
    /// milliseconds.
    /// </para>
    /// </remarks>
    public static Task WaitForCatalogueWorkSettledAsync(IPage page, int timeoutMs = 2_500)
        => NrUiTiming.MeasureAsync("wait-catalogue-work-settled", async () =>
        {
            try
            {
                await page.WaitForFunctionAsync(
                    """
                    () => {
                        const pinia = document.querySelector('#__nuxt')
                            ?.__vue_app__?.config?.globalProperties?.$pinia;
                        const mgr = pinia?._s?.get('systemsStore')?._selectedSystem?.manager;
                        if (!mgr) { return true; }
                        return Object.values(mgr.loadedCatalogues || {}).every(c =>
                            c.initialized === true && (!('loaded' in c) || c.loaded === true));
                    }
                    """,
                    null,
                    new() { Timeout = timeoutMs });
            }
            catch (TimeoutException)
            {
                // Never settled within the bound. Proceed.
            }
        });

    public static async Task WaitForEditorLoadedAsync(IPage page, int timeoutMs = 30_000)
    {
        // Wait for the editor to have both book and army loaded
        await page.WaitForFunctionAsync(
            """
            () => {
                const pinia = document.querySelector('#__nuxt')?.__vue_app__?.config?.globalProperties?.$pinia;
                const ls = pinia?._s?.get('lists');
                return ls?.currentList?.book != null && ls?.currentList?.army != null;
            }
            """,
            null,
            new() { Timeout = timeoutMs });

        // Sync __bsspec.army to the re-hydrated roster from the editor
        await page.EvaluateAsync("""
            () => {
                const pinia = document.querySelector('#__nuxt')?.__vue_app__?.config?.globalProperties?.$pinia;
                const ls = pinia?._s?.get('lists');
                if (window.__bsspec && ls?.currentList?.army) {
                    window.__bsspec.army = ls.currentList.army;
                    window.__bsspec.book = ls.currentList.book;
                    window.__bsspec.row = ls.currentList.row;
                }
            }
            """);
    }

    /// <summary>
    /// Bypasses NR's supporter/premium paywall by setting a fake user with supporter:true.
    /// This enables Custom Names/Notes editing in the UI which is otherwise locked behind a paywall.
    /// Call once after the editor is loaded.
    /// </summary>
    public static async Task BypassSupporterPaywallAsync(IPage page)
    {
        await page.EvaluateAsync("""
            () => {
                const pinia = document.querySelector('#__nuxt')
                    ?.__vue_app__?.config?.globalProperties?.$pinia;
                const userStore = pinia?._s?.get('userStore');
                if (userStore) {
                    userStore.user = { supporter: true, name: 'SpecTest', _id: 'spec-test-supporter' };
                }
            }
            """);
    }

    /// <summary>
    /// Stops NR reporting the server-save refusal that frozen replay manufactures, so its message bar
    /// never covers the controls setup has to click. Idempotent; call once Pinia exists.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Frozen replay fulfils every <c>/api/</c> call with <c>{}</c> because there is no server, so
    /// every list save comes back "rejected" and NR reports it. The notice is never news here, and it
    /// is expensive: Playwright will not click an element the banner covers.
    /// </para>
    /// <para>
    /// Silenced at NR's reporter rather than by clearing the message bar, which cannot distinguish a
    /// manufactured notice from a message a spec asserts on. Throws rather than skipping if it cannot
    /// install — a suppression that quietly does nothing costs the lane twice its runtime with
    /// nothing to point at. See docs/nr-ui-roster-coverage.md.
    /// </para>
    /// </remarks>
    public static async Task SuppressServerSaveNoticeAsync(IPage page)
    {
        var status = await page.EvaluateAsync<string>("""
            () => {
                const pinia = document.querySelector('#__nuxt')
                    ?.__vue_app__?.config?.globalProperties?.$pinia;
                const lists = pinia?._s?.get('lists');
                if (!lists) { return 'no-store'; }
                if (lists.__bsspecServerSaveNoticeSuppressed) { return 'already'; }
                if (typeof lists.reportListSaveRejected !== 'function') { return 'no-reporter'; }
                const stub = function (row) {
                    console.warn('[bsspec] server-save refusal suppressed (frozen replay has no server): '
                        + (row && row.list_key));
                };
                stub.__bsspecStub = true;
                lists.reportListSaveRejected = stub;
                // Pinia hands out a proxy; a write it declines to keep would suppress nothing. Read
                // back by marker as well as by identity, because a store that re-binds its actions
                // would hand back a different function object having kept the write.
                const back = lists.reportListSaveRejected;
                if (back !== stub && back?.__bsspecStub !== true) { return 'write-ignored'; }
                lists.__bsspecServerSaveNoticeSuppressed = true;
                return 'installed';
            }
            """);

        if (status is "installed" or "already")
        {
            return;
        }

        throw new InvalidOperationException(status switch
        {
            "no-store" => "NR UI: no 'lists' Pinia store, so NR's server-save refusal could not be "
                + "silenced. The store id is what moved — every other step that reaches this store "
                + "is about to fail too.",
            "no-reporter" => "NR UI: lists.reportListSaveRejected is gone. If NR renamed it, find the "
                + "new name and stub that — the banner it posts covers the controls setup clicks, "
                + "and waiting each one out costs the lane roughly double its runtime. If NR stopped "
                + "reporting refusals at all, delete this method and its caller.",
            "write-ignored" => "NR UI: assigning lists.reportListSaveRejected did not stick, so the "
                + "refusal banner will still be posted. NR's store proxy now refuses the write.",
            _ => $"NR UI: server-save notice suppression reported '{status}'.",
        });
    }
}
