# Frozen New Recruit Testing

The frozen NR testing infrastructure allows running conformance tests against a snapshot of
the [New Recruit](https://newrecruit.eu) roster editor — fully offline, deterministic, and
immune to site downtime or breaking changes.

## How it Works

1. **HAR recording** — A Playwright browser session navigates newrecruit.eu, capturing all
   network traffic into an [HTTP Archive (HAR)](https://en.wikipedia.org/wiki/HAR_(file_format)) file.
   Only an allowlist of required domains is let through (`newrecruit.eu`, `raw.githubusercontent.com`,
   Google Fonts); everything else is refused while recording and stripped from the file, and duplicate
   requests are deduplicated.

2. **Snapshot storage** — HAR snapshots are published as GitHub Releases in
   [WarHub/newrecruit-har](https://github.com/WarHub/newrecruit-har), tagged by the NR client
   version (e.g. `v34.14`).

3. **Version pinning** — The file `testdata.json` in the repo root pins the exact release tag
   to use. The `setup.ps1` script reads it and downloads the pinned version.

4. **HAR replay** — During testing, Playwright's `Page.RouteFromHARAsync()` serves all
   requests from the downloaded snapshot. Unmatched requests are aborted (`HarNotFound.Abort`)
   ensuring true offline execution.

5. **Automated updates** — A daily GitHub Actions workflow records a fresh snapshot, compares
   it against the current release, and opens a PR if changes are detected.

## Architecture

```
┌──────────────────────────┐
│  WarHub/newrecruit-har   │  GitHub Releases (tagged by NR version)
│  (HAR snapshots)         │  ← recorded by bs-nr-har-tool
└────────────┬─────────────┘
             │ setup.ps1 (reads testdata.json)
             ▼
┌──────────────────────────┐
│  .testdata/newrecruit-har│  Local (gitignored)
│  ├── newrecruit.har      │
│  ├── metadata.json       │
│  └── .tag                │  ← pinned tag marker
└────────────┬─────────────┘
             │ RouteFromHARAsync
             ▼
┌──────────────────────────┐
│  Frozen NR test lanes    │  FrozenNrRoster, FrozenNrUiRoster
│  (offline Playwright)    │
└──────────────────────────┘
```

## Version Pinning

The `testdata.json` file pins the HAR release version:

```json
{
  "newrecruit-har": {
    "repo": "WarHub/newrecruit-har",
    "tag": "v34.53-20260506",
    "sha256": {
      "newrecruit.har": "<sha256 of the release asset>"
    }
  }
}
```

This ensures all developers and CI use the same snapshot. The pin has two halves: the `tag` names the
release, and `sha256` names the bytes it must contain. `setup.ps1` refuses a download that misses the
hash, and `TestDataPinDriftTests` fails a working copy whose fixture is not what the pin declares — so to
update, change the tag and the hash together (the snapshot bot's PR does both) and re-run `setup.ps1`.

## Recording a New Snapshot

Use the console tool to record a fresh HAR snapshot:

```bash
# Record (headless by default)
dotnet run --project src/BattleScribeSpec.NewRecruit.HarTool

# Record with visible browser
dotnet run --project src/BattleScribeSpec.NewRecruit.HarTool -- --headed

# Custom output directory
dotnet run --project src/BattleScribeSpec.NewRecruit.HarTool -- -o my-output/
```

The tool:
- Refuses every request outside the allowlist, so ads and the consent banner never load
  ([why](#why-the-recorder-refuses-third-parties))
- Navigates newrecruit.eu landing page and `/app` route
- **Loads a synthetic game system through `systemsStore.loadSystemFromFs`**, then selects it, opens
  its book, builds a roster and adds it to the lists store — the adapter's own setup sequence
  (see below)
- **Walks every route the drivers push** — `/app/MySystems`, `/app/MyLists`,
  `/app/Lists/{listKey}` — each of which is its own lazily-imported component
- **Opens the dialogs the roster UI driver works through** — My Systems' add-games dialog
  (`NrAddGamesDialog`), My Lists' Create List dialog with its faction picker (`NrCreateListDialog`)
  and the editor's Add Force dialog (`NrAddForceDialog`) — using the driver's own selectors
- Captures all network traffic
- Post-processes: keeps an allowlist of required domains (`newrecruit.eu`, `raw.githubusercontent.com`, Google Fonts), strips everything else (the refused requests), deduplicates requests
- **Replays the finished HAR offline and re-runs that setup sequence and the dialog walk**,
  refusing to write `metadata.json` if the snapshot cannot serve them
- Extracts the NR `clientVersion` from `__NUXT_CONFIG__`
- Computes and prints the SHA256 hash of the HAR file
- Writes `newrecruit.har` and `metadata.json`
- Prints a suggested `gh release create` command

### Why the recorder loads a system

A recording is a *guess* about which chunks NR loads eagerly, and the file-loading path is the one
the adapters depend on that no UI journey reaches — NR imports game data from GitHub or a directory
picker, neither of which a recorder can drive. Whichever chunks that path pulls were captured only
as long as NR happened to bundle them into the eager entry chunk.

v35.76 stopped doing that: it split the XML parser into a chunk fetched on first parse. The
recording never parsed anything, so the chunk never entered the snapshot, and offline replay aborted
the import. NR catches parse errors internally, so `loadSystemFromFs` returned an empty array rather
than surfacing the missing module, and all ~500 frozen NR specs failed at setup with
`System not found in localLibrary after load` — a message that points at the store, not at a
missing bundle.

Driving the same store call the adapters make keeps that class of split captured by construction,
and the offline replay afterwards proves it rather than assuming it: a snapshot with a hole fails
the recorder instead of turning CI red a day later.

The verification watches for the browser's own
`Failed to fetch dynamically imported module` rather than for aborted requests. Nuxt prefetches
route chunks it never uses, so a plain "did any `/_nuxt/` request fail" check reports every route
the recording did not visit; only code that actually awaited an import produces this message.

### Why the routes are a list

A missing route chunk does not always announce itself. When `/app/Lists/{listKey}`'s import is
aborted the export throws and the message names the module. When `/app/MyLists`' import is aborted,
Vue Router cannot complete the navigation and the app falls back to `/` — losing the loaded system,
the selection and the roster — so the driver's next step simply sees the wrong page. That one
surfaced as a Create List dialog offering Age of Sigmar factions to a spec whose own system had
been loaded and selected correctly moments earlier.

So the recorder walks the whole list of routes the drivers push and the verification re-walks it,
rather than each being extended whenever a particular route is missed.

### Why the recorder opens the driver's dialogs

Routes are not the only lazy imports. NR 39.17's dialogs are built from components whose parts load
on first open — the Create List dialog's faction picker is a popover whose content is a chunk of its
own. The first 39.17 snapshot was recorded by a recorder that clicked the previous UI's controls by
their wording; on the new page none of them existed, those hops were skipped, and the popover's
chunk never entered the recording. Replayed, the picker simply never opened. The recorder now opens
each dialog through the same selectors the driver uses (`NrAddGamesDialog`, `NrCreateListDialog`,
`NrAddForceDialog`), and the verification opens them again from the finished HAR, so a control the
driver cannot reach on replay fails the recording rather than the lane.

### Why the recorder refuses third parties

NR's pages load an ad network's scripts, and those load a consent script that picks its banner by the
visitor's region. On CI's runners, in the United States, that is a "Do Not Sell or Share My Personal
Information" bar across the page. On 2026-12-21 and 22 it covered My Lists' new-list button: the
recorder's click timed out, it stopped there, and the recording lacked the code behind the faction
picker. The job failed naming that chunk, and a run from Europe, where the banner is another one,
passed. A replay never loads any of this, so the recorder refuses what the snapshot would drop anyway
and records the page a replay serves. When the recording does stop early, the failure now says where.

### Publishing a Snapshot

After recording, publish to the HAR repository:

```bash
gh release create v<version> \
  .testdata/newrecruit-har/newrecruit.har \
  .testdata/newrecruit-har/metadata.json \
  -R WarHub/newrecruit-har \
  --title "NR snapshot v<version>"
```

## Running Frozen Tests

### Locally

```bash
# Download the pinned snapshot, and install the Playwright browsers (-SkipPlaywright skips them)
./setup.ps1

# Run the frozen NR roster lane
dotnet test --project tests/BattleScribeSpec.Tests.csproj -p:TestProfile=nr-frozen
```

`nr-ui-frozen` is the frozen NR UI roster lane (about 27 minutes), and `pre-push` runs both frozen roster
lanes — the UI one as its `KitchenSink` test alone — with everything else that is offline. The commands for
narrowing a run are in [running-tests.md](running-tests.md).

### In CI

Each job sets up through the repository's composite action (`.github/actions/setup`), which runs
`setup.ps1` — the pinned snapshot and the Playwright browsers among what it provisions. Then:

- the `smoke` job runs `smoke-nr-frozen` and `smoke-nr-ui` on every push: kitchen-sink through the
  frozen NR roster engine and the NR UI roster driver;
- `thorough-conformance` runs `nr-frozen`, every applicable roster spec through the frozen engine over a
  pool of browser contexts, and `thorough-nr-ui-roster` runs `nr-ui-frozen`, every one through the UI
  driver in one warm browser — both whenever the gate owes the thorough jobs ([`scripts/ci-gate.json`](../scripts/ci-gate.json)).

### Skipping

Without the HAR the frozen NR roster tests skip — the store-direct lane's and the UI driver's. Only an
unprofiled run takes that quietly. A profile that runs one of those lanes — `pre-push`, `nr-frozen`,
`nr-ui-frozen`, the smoke profiles — exits 8 when the HAR is missing, naming the lane and `setup.ps1`,
instead of passing on nothing ([running-tests.md](running-tests.md#the-engine-composition-check)).
To leave the frozen lanes out of a run on purpose, narrow it: `--filter "Engine!=FrozenNrRoster&Engine!=FrozenNrUiRoster"`.

## Automated Daily Updates

The `update-nr-snapshot.yml` workflow runs daily and on manual dispatch:

1. Records a fresh HAR from newrecruit.eu
2. Asks two independent questions:
   - **`content_new`** — does NR serve a different *app* than the newest release recorded?
     ([`scripts/har-changed.mjs`](../scripts/har-changed.mjs), see below)
   - **`pin_stale`** — is `testdata.json` pinned to something other than the newest release?
3. If neither, exits early (no action needed)
4. Otherwise:
   - Picks the target snapshot. A changed app earns a new release — `v{version}`, or
     `v{version}-{YYYYMMDD}` if the version is unchanged but the app differs. An unchanged one with a
     lagging pin adopts the release that already exists, with that release's hash.
   - Diffs the target HAR against **the release `testdata.json` currently pins** and writes the
     summary that becomes both the release notes and the PR body
   - Publishes a new release to [WarHub/newrecruit-har](https://github.com/WarHub/newrecruit-har)
     — only when `content_new`; there is nothing to publish when just the pin lagged
   - Opens a PR updating `testdata.json` with the target tag and hash, labelled `thorough-ci`

"The app" is what newrecruit.eu serves outside `/api/`: its pages, scripts, styles and assets. The job
used to compare the files' hashes, and no two recordings are the same bytes, so it published a release
and started a full CI run every night. Comparing every response would have changed little, because the API
serves the community's game library, and somebody edits that nearly every day; no spec reads it. Of the 27
releases it published for an unchanged client version from October to December 2026, 26 held the app of
the one before. A request the browser dropped while recording (status -1, typically an icon still loading
when the recorder moved on) is left out too, whichever side dropped it. To publish a snapshot of an
unchanged app anyway, do it by hand ([Publishing a Snapshot](#publishing-a-snapshot)).

`pin_stale` is what lets the pin catch up on its own. Without it the workflow could only react to
NR: close a snapshot PR unmerged and the pin stays behind indefinitely, because every later run
compares the recording against a release that already exists, finds the same app, and exits. Any
closed snapshot PR is re-proposed by the next run.

The workflow compares against two different things on purpose. Change detection and tag naming
use the **newest release** — they ask "is this snapshot new to the world?", and anchoring them to
the pin instead would republish the same app under a fresh date-suffixed tag every night that
a snapshot PR sat unmerged. The **diff** uses the pin, because that is the snapshot the frozen
suites replay today and the one the reviewer is being asked to stop replaying. The two agree on
the common path and diverge the moment a PR waits a day.

The diff baseline is downloaded fresh into `.har-old/` on every run, and a download that fails
means *no baseline* — a summary with no comparison — rather than a fallback to whatever is on
disk. #443 is why that is spelled out: `.har-old/` was committed to the repo by the bot's own #80,
`gh release download` will not overwrite an existing file without `--clobber`, and the step that
consumed it only checked that the file existed. Every PR body and release note from `v34.21` to
`v35.28` claimed a diff against `v34.18`, describing five months of accumulated change as if it
were one night's.

A snapshot bump changes what every frozen suite replays, and the every-push CI lanes trim those
suites to kitchen-sink — so the bump PR must run the full ones or it proves nothing. `ci.yml`
turns the thorough jobs (`thorough-conformance`, `thorough-nr-ui-roster`, `thorough-ui-bs`) on
for **any** PR whose diff touches `testdata.json`, whether the bot or a maintainer made the edit;
the `thorough-ci` label the bot applies is the visible marker of the same decision. #301 (`v34.93-20260708` → `v35.12`) is why: it was green
through three weeks of daily bot re-runs, merged, and broke the NR-UI roster driver and the
store-direct roster export.

## Key Design Decisions

- **Separate test collection** — Frozen tests run independently from live NR tests, in their
  own xUnit collection (`FrozenNrRoster`) with a dedicated fixture (`FrozenNrRosterFixture`, a pool of
  browser contexts over one browser).
- **External HAR storage** — HAR files (~11 MB) are stored as GitHub Releases in a separate
  repo to keep the spec repository lightweight.
- **Version pinning** — `testdata.json` pins the exact release tag, ensuring reproducible
  test runs across all environments.
- **`HarNotFound.Abort`** — Unmatched requests fail immediately rather than falling through
  to the network, ensuring true offline testing.
- **`WaitUntilState.Load`** — Frozen mode uses `Load` instead of `NetworkIdle` to avoid
  hanging on aborted requests that would never complete.
- **Version tagging** — Snapshots are tagged with the NR `clientVersion` (e.g. `v34.14`)
  extracted from the app's `__NUXT_CONFIG__`. Same-version changes get a date suffix.
- **App comparison** — Change detection compares the app's own responses rather than versions,
  catching a changed app even when the NR version stays the same.

## Project Layout

| Path | Description |
|------|-------------|
| `testdata.json` | Pinned HAR release version |
| `setup.ps1` | Clones dependencies and downloads pinned test data |
| `src/BattleScribeSpec.NewRecruit/HarRecorder.cs` | Recording, post-processing, version extraction |
| `src/BattleScribeSpec.NewRecruit.HarTool/` | Console app for recording HAR snapshots |
| `tests/Infrastructure/FrozenNrRosterFixture.cs` | xUnit fixture (browser context pool for parallel execution) |
| `tests/Conformance/FrozenNrRosterConformanceTests.cs` | The frozen NR roster lane: two `[Fact]`s, `KitchenSink` and `OtherSpecs`, that partition the applicable specs over the pool |
| `tests/Conformance/FrozenNrUiRosterConformanceTests.cs` | The frozen NR UI roster lane, through the UI driver |
| `tests/TestProfiles/TestProfiles.cs` | The `nr-frozen`, `nr-ui-frozen` and smoke profiles |
| `.github/workflows/ci.yml` | The `smoke`, `thorough-conformance` and `thorough-nr-ui-roster` jobs |
| `.github/workflows/update-nr-snapshot.yml` | Daily snapshot update workflow |
| `scripts/har-changed.mjs` | Whether NR's app changed since a snapshot: what that workflow publishes on |
| `scripts/har-diff.mjs` | What changed between two snapshots: the release notes and the PR body |
| `.testdata/newrecruit-har/` | Downloaded HAR files (gitignored) |
