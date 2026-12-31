# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

### Added

- **wham's roster exports have snapshots of their own.** `roster-fractional-cost-export` and
  `protocol-kitchen-sink` (step `exported-roster`) now carry a `.wham.ros` override, so wham's
  conformance suite compares its export with its own record instead of with NewRecruit's base. The
  fractional-cost one is the BattleScribe document byte for byte. The kitchen-sink one differs from
  BattleScribe's where wham does not yet write what BattleScribe does — rules, profiles, force
  publications, and a zero cost for every cost type an entry does not declare — and in writing whole
  numbers without `.0`, as NewRecruit does.

- **Specs can address New Recruit's live client alone, as `newrecruit-live`.** The live roster lane
  (`nr-live-conformance`) reads that `engines:` key first and `newrecruit` after it, as the UI lanes do
  with theirs, and hands it to `RosterRunner` as its concrete identity; no other lane reads it. The first
  record is `roundtrip-load-schema-version-mismatch`: the live client (39.17) runs BattleScribe's old
  format upgrades on a roster that declares `battleScribeVersion="1.15b"`, and the 2.01 one puts a new,
  empty `<selections>` ahead of the file's own, so the roster loads with none. Once the frozen snapshot
  reached the same client every NR lane saw it, and the record moved to a step-level `newrecruit`
  override (see Changed).

- **Proof that a guard can fail, kept instead of rewritten (#529).** The MTP migration proved each new
  guard by hand: 22 one-off mutation scripts, and three agents who restored with `git checkout --` and
  lost uncommitted work. Now the spec, GameData-spec, test-data-pin and SDK-pin lints keep broken samples
  — a clean input, and one break per row they must reject — run through the function each lint applies to
  the repository, so the proof is a test in `lint`. For C# guard logic, `tools/mutate.mjs` applies a list
  of mutations, expects each named test red, restores from a byte copy and builds only when a mutation
  needs it. Stryker.NET was tried first: it mutates only projects that are not test projects, and the
  guards are compiled into the test apps.
- **`setup.ps1 -LinkFrom <checkout>`: a new worktree provisioned in seconds (#530)** — takes what
  `setup.ps1` downloads (the test data, the BattleScribe app, ASM, the Liberica JDK) from a checkout that
  already has it, as hard links, with no GitHub token; the Java agent and the engine-patch tool are still
  built from the worktree's own sources. Each item must first pass, in the other checkout, the check that
  lets a download already on disk stand — `testdata.json`'s tag and `sha256`, as `TestDataPinDriftTests`
  holds a working copy to — and one it lacks or holds at another pin is refused, by name: since #519 the
  fixture lookups stop at the worktree root, and an unverified link would replay a snapshot the worktree
  does not pin. Hard links, not junctions: `git worktree remove` follows a junction and empties the
  directory it points to. The patched engine jar the build makes moves from `lib/battlescribe/lib/` to
  `src/bs-engine-patch/out/`, so `lib/` holds only downloads — the patch rewrites its output in place, and
  through a link it would have rewritten the other checkout's jar.

- **The live NR Editor lanes run in CI (#522)** — `nr-conformance` now runs `nr-editor-live` and
  `nr-editor-ui-live` after its newrecruit.eu lanes, sequentially and one session each, and uploads the
  UI driver's diagnostics on failure. They were the only engine lanes no CI job ran; the frozen lanes
  replay a pinned snapshot, and only a live run notices when the deployment drifts from it. Their
  `CiExempt` rows are gone.

- **An MIT licence (#528).** The README pointed at a `LICENSE` file the repository did not have, so
  nobody had been granted any right to use the suite; `LICENSE` now grants MIT, as `wham` does.

- **CI runs `pre-push` on Windows (#535)** — a required `windows-pre-push` job runs the offline
  `pre-push` profile whole on `windows-latest` on every PR, a step per test project, beside the Linux
  jobs. Development happens on Windows and CI ran only on Linux, so the one Windows check was a local
  `pre-push`, run several times per layer of a stack. Local `pre-push` is now optional: run the tests
  you touched, `lint` or a smoke profile, and CI gives the Linux and Windows verdict. The setup
  action's cache keys carry `runner.os`, and its Playwright cache follows the OS's browser path.

- **What the engines do with invalid and edge-of-range input (#25)** — the spike #25 was rescoped
  into, and the specs and harness fixes it turned up. Every roster mutation was probed on all four
  lanes with inputs at or past the edge of what it takes (counts past a max, below a min, zero,
  negative, a thousand, on a root selection; cost limits of zero, below zero, fractional, a
  billion; adding and duplicating past a max; operations on an empty roster; orders of operations
  that leave an id stale). The matrix is `docs/invalid-input-behaviour.md`; sixteen new specs record
  what it found — a new `boundary` category (13) plus two `roundtrip` specs and one `force` spec.
  - **The engines refuse almost nothing.** They accept the input and change the roster — or change
    it less than asked — and a constraint reports on what results. BattleScribe clamps a count into
    the range its constraints allow, silently; NewRecruit takes the number and flags it
    (`boundary-count-above-max`, `boundary-count-below-min`). The one genuine refusal is reached by
    order of operations: remove the last force and `reload`, and every engine refuses to load back
    the roster it just wrote — BattleScribe because its writer omits the `<forces>` its reader
    requires, NewRecruit because it refuses a roster without forces
    (`roundtrip-reload-forceless-roster`).
  - **Recorded divergences**, each an `engines:` block with the reason beside it rather than a skip:
    clamp versus flag at a count's min and max; a max-1 child selected again, which both apps leave
    alone (it is a ticked checkbox) and both engine APIs double (`boundary-select-child-past-max`);
    a root selection's count, which BattleScribe's engine ignores and NewRecruit's store applies and
    neither app offers (`boundary-count-root-selection`); a 12.5 cost limit, which NewRecruit's own
    input truncates to 12 (`boundary-cost-limit-fractional`); and node ids across a reload, which
    BattleScribe keeps and NewRecruit re-mints (`roundtrip-reload-keeps-node-ids`, an expected
    failure on both NewRecruit lanes).

- **Roster load in all four engines (#450)** — `LoadRoster`/`ReloadRoster` shipped implemented in
  one engine of four, with the other three opted out of every spec that loads a roster. All four
  implement them now, no spec opts an engine out of the persistence actions, and
  `EveryRosterEngineTheHostCanServe_LoadsAndReloads` fails if a future engine quietly inherits the
  throwing default.
  - `newrecruit` loads through NewRecruit's own `listsStore.importBs(File)` — the action behind My
    Lists' "Import BattleScribe file". It answers a **string** for every file it declines and an
    object when it succeeds, so the adapter converts the string into a throw: read as a truthy
    result it would have made every refusal a silent pass. It also *adds* a list rather than
    replacing one, so the adapter re-points at the imported list and deletes the row it replaced.
  - `newrecruit-ui` does the same import through the real file input, and reads the outcome off
    NR's own message bar — the sentence a spec's `messageContains` matches is the one the user saw.
  - `battlescribe-ui` gains a `rosterLoadRosterAction`: the payload is staged into the app's roster
    folder and opened through `actLoadRoster`'s own sequence minus the native file chooser, so the
    force-to-catalogue mapping, the re-linking and the recalculation are all BattleScribe's. Where
    the app shows a dialog and returns, the action raises the app's own reasons — a dialog is not a
    result, and only a raised refusal can be asserted.
  - **Three engine differences the roundtrip specs now record**, each with a spec of its own rather
    than a skip: NewRecruit refuses a roster with no forces where BattleScribe loads it
    (`roundtrip-load-forceless-roster`); NewRecruit drops a selection carrying no primary
    `<category>` **silently** where BattleScribe restores it
    (`roundtrip-load-selection-no-primary-category`); and the desktop app closes the open roster
    *before* discovering it cannot load the replacement, so a refused load costs a
    `battlescribe-ui` user the roster they had.
  - **A reference-adapter gap the UI lane found.** `roundtrip-load-unknown-game-system` recorded
    that BattleScribe accepts a roster naming a game system it does not hold. It was the in-process
    adapter that accepted: the app answers "you do not have the right data files to be able to edit
    this roster", and `battlescribe-ui` refuses. `BattleScribeEngine.LoadRosterXml` now makes the
    same check, all four engines agree, and the spec lost an override instead of gaining one.
  - `protocol-kitchen-sink`'s load payload was a roster with no forces, which only the reference
    engine could take; it is now one every engine can load.
  - Also fixed on the way: the Java agent turned "the app has no roster open" — a state the app can
    genuinely be in — into `getValidationErrors failed: …`, because BattleScribe reports it by
    throwing from its roster getter.
  - **And a cleanup leak that only a load could see.** Both NewRecruit engines released a spec's
    synthetic game system from `localLibrary` and nowhere else; NR also registers it in the shared
    library, which was never cleared. Nothing resolved a system by id — until roster load, because
    NewRecruit's own importer reads `gameSystemId` out of the file and calls `selectSystem(id)`.
    `roundtrip-load-roster` then built its roster against a system left over from an earlier spec:
    right forces, right Squad, and the file's Trooper simply absent. It passed alone and failed in
    the lane, which is what the lane is for. Cleanup now releases the system from every registry it
    was registered in, and `NR_UI_ROSTER_FILTER` narrows that lane's spec set without changing its
    one-browser execution shape, so a warm-session failure costs 90 seconds to reproduce rather
    than half an hour.

- **Action-level failure primitive: `expectFailure` (#23, #25, #268)** — a step can now assert that
  the engine **refused** its action, which nothing in the spec model could say. The only failure
  expectation was spec-level `engines: {<name>: fail}` (whole-spec, per-engine), and
  `expectedState.errors` asserts the *validation list* of a roster the engine **accepted** — so a
  malformed `.ros`, which never becomes a roster, had nothing to assert against. Three issues in
  three epics each rediscovered this independently.

  Available on roster and gamedata action steps in three shapes — `true`, `false`, and a mapping
  with `messageContains` plus per-engine `engines:` overrides taking the same three. A refused step
  **does not end the run**, so a following `expectedState` asserts what the refusal left behind
  (whether a rejected load keeps the previous roster is the conformance question, and it is
  unanswerable if the harness stops at the refusal). An action that *succeeds* under a declared
  refusal fails the step: the assertion is two-sided.

  **Only an engine refusal satisfies it.** Four layers can make an action fail and they used to
  arrive at the runner as one thing — an exception message string. Now they are told apart, and the
  other three stay fatal: an id the spec named that the adapter could not resolve (a spec bug —
  every engine fails those identically, through its own adapter, so asserting one would make a typo
  pass), a `NotSupportedException` from an engine that does not implement the action (a capability
  gap — without this, the three engines that cannot load a roster (#450) would pass every
  malformed-input spec without parsing a byte, which is #309 at action level), and a harness fault.
  The classification is made adapter-side, the last place that still has the exception, and rides
  the wire as an optional `kind` on `actionResult`/`gamedataActionResult`. An adapter that omits it
  stays conformant and simply cannot have its refusals asserted — the spec fails naming the field
  rather than passing on an unexamined failure.

  Adapter id lookups now raise `SpecAddressingException` rather than `InvalidOperationException`,
  and IKVM binding failures raise `HarnessFaultException`; those two declarations are what let the
  classifier treat its remainder as engine behaviour. `SpecValidator` rejects `expectFailure` on a
  non-action step and an `id` on a step no engine accepts (it could never be referenced).
  Documented in `docs/error-assertions.md` and `docs/adapter-protocol.md`.
- **Roster load-failure specs (#23)** — five specs covering the malformed-input range, and one of
  them is a negative result recorded rather than assumed. BattleScribe refuses truncated XML and an
  empty payload (`ParseError`), refuses a roster naming a catalogue it does not hold, and refuses
  one naming an unknown `gameSystemId`; it **accepts** a foreign schema namespace with an
  out-of-range `battleScribeVersion`, its reader matching element names rather than namespaces.
  Each refusal spec also asserts what the refusal left behind. (The unknown-`gameSystemId` case was
  first recorded as an acceptance; #450 found that to be the in-process adapter missing a check the
  app makes, and corrected both.)
- **GameData `load` spec category (#268)** — the load-failure path, kept separate from
  `validation/` on purpose: a file the editor refuses to parse produces no validation list, which is
  why #268 was carved out of #173. Six specs, on **both BattleScribe engines** — the in-process
  reference reader and the real Data Editor — and the interesting result is where the refusals stop.

  **Malformed XML is refused at the parser, in every shape.** Truncated `.cat`
  (`load-malformed-catalogue`) and truncated `.gst` (`load-malformed-game-system`) — separate specs
  because the reader is chosen from the root element, so the two file types are read by two
  different deserializer entry points and a refusal on one is no evidence about the other. Plus the
  shapes that end where they should and are still not XML (`load-not-well-formed-catalogue`): an
  element closed by the wrong tag, a bare `&` that starts an entity reference and never names one,
  and the empty document. Both engines reach the same parser sentence, one wrapped in `ParseError at
  [row,col]` and the other in a `SAXParseException`, so the specs pin the sentence and not the
  wrapper. Each also asserts that the refusal left the open file alone.

  **Schema violations split three ways, and only the first two are refusals.** A root missing a
  required attribute is refused by the model binder rather than the parser — the message names the
  field, not a row and column — and the required set is per file type
  (`load-missing-required-attribute`, which also records `name` as *not* required: it is absent, the
  file loads, and the catalogue is simply nameless). A numeric attribute holding a non-number is
  refused too, quoting the string it could not convert. But a **boolean** attribute holding a
  non-boolean is absorbed (`load-wrong-attribute-type`): a boolean is compared rather than parsed,
  so anything that is not `"true"` becomes `false` and the file loads carrying a setting nobody
  wrote. The acceptances carry `expectFailure: false` rather than a skip: "we looked and it loads"
  and "we did not look" are different results.

  **#268's open question, answered by driving the lane rather than reasoning about it.** It asked
  whether UI-driven conformance can assert on a file the editor refuses to open at all. It can, by
  two routes: a payload the data source cannot read throws straight out of its own reader, and one
  that fails later is reported the way the app reports it to a user — a modal `Error` dialog saying
  `File was corrupted and has been deleted`, the underlying exception in its Details pane.
  `DataEditorActions` now dismisses that dialog and raises its text, because a dialog left on screen
  is not a result; it is the Data Editor's half of what `RosterActions.loadRosterAction` does with
  `LoadDataParams` (#469). Any *other* modal at that moment still fails loudly, and now carries an
  adapter-gap marker the driver turns into a harness fault — without it, an unexamined dialog
  satisfies `expectFailure` and every load spec on this lane passes without the app refusing
  anything.

  Two driver fixes came with it. `BsGameDataUiEngine.LoadFile` **rejected a payload whose root id it
  could not read**, so the one class of file this lane most needs to ask the editor about — one too
  broken to name itself — never reached the app; it is now staged under a spec-derived name, and
  never over a name setup staged, because the editor *deletes* a file it finds corrupt and a broken
  game system written to `system.gst` would take the spec's own with it. And `ParseRoot` matched only
  `catalogue|gameSystem` roots, which made the driver stricter than the engine it drives and picked
  the catalogue reader for a truncated `.gst`; it now reads the first element whatever it is called,
  and decides game-system-ness the way the in-process engine does.

  **Two divergences the UI lane found, and both ended in a fix rather than an override.** Before the
  binder runs, the Data Editor takes a shallow read of the root to build its file-list index entry,
  and two refusals live there: a `.gst` missing `revision`, because that read parses it as an int and
  dies at `Integer.parseInt(null)`; and any root element that is not `catalogue`/`gameSystem`, which
  the binder never asks about — it binds a root by its attributes, so a `<roster>` carrying a
  catalogue's attributes is `Invalid data XML` to the app. The in-process adapter skipped that read
  entirely: it reported a different reason for the first and **loaded** the second.
  `BattleScribeGameDataEngine.LoadFile` now takes the same pre-flight, so both engines agree and
  `load-wrong-root-element` carries no per-engine block at all — the shape #450 ended in for the
  roster reader, and what AGENTS.md asks for: one fewer override, not one more. It also renders a
  read failure's cause chain, because BattleScribe's index scan wraps that `NumberFormatException` in
  an exception whose own message is literally `"null"` — the sentence that says what happened was one
  link down, where no spec could match it.

  Note what the state assertions say differently: the Data Editor edits **one document at a time**
  and its state is that document, so a file it accepts replaces the open one rather than joining a
  list. That is a property of the lane, and the specs carry a `battlescribe-ui` `expectedState` for
  it.

- **NR Editor load failures, through NR's own importer (#268)** — `newrecruit-ui` now runs three of
  the six `load/` specs. It could run none of them, because a file NR declined surfaced as *our*
  30-second navigation timeout ("the row was located but the double-click never completed"), which
  describes this driver rather than anything NewRecruit did.

  NR's importer is quiet by design: it parses each uploaded file and keeps only what came back as a
  catalogue or a game system, dropping the rest with no dialog, no toast and no store state. The one
  place it says anything is a `console.error` from the single `catch` in its upload handler. So the
  driver now detects a refusal **structurally** — by diffing NR's file set across the upload — and
  describes it with the console error NR emitted, which is what a spec's `messageContains` matches.
  The payload is also handed over whatever shape it is in: a root id is only used to name the upload,
  and requiring one meant the files these specs are about never reached NR's importer at all.

  Three things had to be right for that to be true rather than merely green. A file NR **accepts**
  can take seconds to appear (IndexedDB plus Vue reactivity), so the wait ends early only on NR's own
  error and is otherwise generous — a short poll read late acceptance as refusal, which would have
  put a falsehood in a spec. `loadedCatalogues` holds only files the editor has *opened*, so the file
  list had to be read from `catalogueFiles` — the same mistake made name resolution fail from the
  list view, now fixed for every caller. And because uploading happens from the file list, a refusal
  left the editor there; it now reopens what was open, so the `expectedState` after a refusal has a
  page to read.

  **What NR does with these payloads** is a good deal more permissive than BattleScribe, and is
  recorded in `docs/gamedata-coverage.md` whether or not a spec runs it: NR recovers a document from
  a mismatched end tag and from a bare `&`, does not type-check `revision`, and files a catalogue
  with no `gameSystemId` under a game system whose key is the string `undefined` — which looks like
  an NR bug worth reporting upstream. The three specs containing a payload NR takes stay opted out,
  because opening a file NR has taken, mid-spec, is the flake `export/openfile-inline` is already out
  for. Store-direct `newrecruit` stays out of all six for an unrelated reason: its `LoadFile` parses
  with a `DOMParser` call inside our own adapter, so what it accepts or refuses is our parser's
  answer and not NewRecruit's.
- **The NR Editor file list was never flaky (#268)** — "mid-spec file load through the SPA file-list
  is flaky" had kept `export/openfile-inline` off `newrecruit-ui` since it was written, and three
  `load/` specs after it. It is not flaky, it is deterministic, and the cause is one line of NR's own
  upload handler: it ends in `$router.push('/?id=' + gameSystemIds)`, which for a **catalogue-only**
  import is a push to the route already showing. The list is built when its route is entered, not
  from the store, so no update fires and the imported file — which is in the store — has no row. The
  driver then waited for a row that would never exist, three times, and reported a lost double-click.

  Measured rather than assumed: the row is still absent twelve seconds later, one route push makes it
  appear at once, and a full reload is worse (the rows collapse to the game system alone).

  So the list route is now always **re-entered**, with a query that differs from the last one, which
  is what makes it an update rather than a no-op. That is strictly less machinery than before: it
  replaced the "am I on the editor route? then go back" question at both call sites, so `GoBackAsync`
  — which navigated by history depth rather than to a destination, and was right only as long as the
  step before it was the one that put us there — is gone from this driver. Import detection also
  keys on the file's name as well as its id, because a payload carrying an id the editor already
  holds is a legitimate load that a set-diff on id alone cannot see arrive.

  **Four specs come off the bench**, and NR disagrees with BattleScribe in both directions, all of it
  now recorded rather than skipped. `export/openfile-inline` runs with no per-engine block at all. NR
  accepts a mismatched end tag, a bare `&`, a non-numeric `revision`, a bad constraint `value`, and a
  `.gst` with no `revision` — and where BattleScribe *decides* a malformed boolean is `false`, NR
  keeps what was written, so the same accepted file leaves the two engines holding different values
  for one attribute. It is stricter in one place: a catalogue with no `name` is refused, because it
  derives a short name before checking there is one. And loading a `.gst` switches the session to
  that game system, which is why `load-missing-required-attribute` ends on a different system there.

  **`load-missing-game-system-id` is new, and exists to be opted out of one lane.** NR reads the
  absent `gameSystemId` as the string `undefined`, files the catalogue under a game system by that
  name and opens it — after which its editor throws `Cannot read properties of null (reading
  'showImported')` and its file list can no longer render, so nothing later in the session can be
  driven. Splitting that payload out of `load-missing-required-attribute` is what lets the rest of
  the missing-attribute family run on `newrecruit-ui` instead of being lost behind it.
- **Roster load + reload (#201, #279)** — the roster domain gains the persistence half of the
  gamedata lifecycle: `IRosterEngine.LoadRoster(xml)` replaces the engine's roster wholesale from
  a `.ros` payload and re-links it against the setup data, and `IRosterEngine.ReloadRoster()`
  serializes the current roster and loads it straight back. (Save already shipped as
  `ExportRosterXml()`.) Both surface as roster **actions** — `loadRoster` (with an inline `content`
  XML payload, mirroring gamedata `openFile`) and `reload` — dispatched inside the existing
  `action` command rather than as new top-level optional protocol commands: optional commands route
  through nullable `AdapterOptions` delegates whose "unsupported" signal is a `NotSupportedException`
  the runner *catches and passes over*, and a round-trip spec that vacuously passes is worse than no
  spec (#309). The runner deliberately does **not** catch `NotSupportedException` for these actions:
  an engine that cannot load makes the spec fail, and engines opt out explicitly via `engines:` /
  `skipEngines`. Implemented for the in-process `battlescribe` reference engine via DataUtils
  `g(InputStream)` — the roster-side counterpart of `e` (game system) / `f` (catalogue) — followed by
  the desktop app's own load sequence (`setRoster` with default-root-entry selection suppressed, as
  the app does for a saved roster). `battlescribe-ui`, `newrecruit` and `newrecruit-ui` kept the
  defaulted throw and were opted out per spec — #450, above, implemented all three. Covered by the
  new `roundtrip` roster category (`roundtrip-reload-roster`, `roundtrip-load-roster`) and by
  `protocol-kitchen-sink`.
- **Cross-engine roster export byte-compare** — roster specs now support `expectedFile`
  (mirroring gamedata), byte-comparing an engine's exported `.ros` XML against a
  per-engine snapshot. Adds `IRosterEngine.ExportRosterXml()` for **both** engines —
  BattleScribe via DataUtils `a(Roster, OutputStream)`; NewRecruit (store-direct) by
  invoking its `exportRos` serializer and capturing the `Blob`; NewRecruit UI by clicking
  the real **Export → .ros** toolbar button with the download mocked (Blob hook + swallowed
  anchor click) — locking each engine's exact roster serialization incl. non-integer cost
  formatting (BattleScribe writes `value="320.0"`, NewRecruit `value="320"`). Per-run
  instance ids are templated rather than blanket-wildcarded: ids a step produced resolve to
  `${{ steps.<id>.forceId|selectionId }}` references, and the remainder (roster/category ids)
  to a `${{ match('…') }}` regex (single-quoted, quote-free — the snapshot stays well-formed
  XML) — so snapshots stay deterministic **and** meaningful.
  NewRecruit's single-line `.ros` export is re-indented to a readable, git-diffable layout as a
  NewRecruit engine-adapter feature (attribute order/values preserved). Exercised by the dedicated
  `roster-fractional-cost-export` spec and by a trailing `expectedFile` step added to
  `protocol-kitchen-sink`, so the frozen NR-UI suite (which runs kitchen-sink) byte-compares the
  real Export-button flow.
- **Per-engine action-step overrides** — a step may carry an `engines:` map overriding its action
  inputs (e.g. a different `value`/`count`) for a given engine, the action-side counterpart to
  `expectedState.engines` / `skipEngines`. Covered by the `engine-action-override` spec.
- **`${{ match('regex') }}` expression** — a template token matching a volatile value by regex,
  used by roster `expectedFile` snapshots for ids no step captures (single-quoted so the token
  embeds in a double-quoted XML attribute without breaking well-formedness).
- **Engine-agnostic snapshot reads + smart writes** — `expectedFile` snapshot resolution now
  always prefers an override matching the running engine, then falls back to the base file,
  regardless of engine (a new engine is held to the base until it gets its own override). The
  base-engine name (`newrecruit`) is consulted **only** when generating/updating snapshots. On
  update, an existing override is rewritten in place; a non-base engine that newly diverges from
  the base prompts (interactively) or defaults to writing its own override — never silently
  clobbering the base. Base gamedata/roster snapshots are the NewRecruit form; BattleScribe carries
  `.battlescribe` overrides where it diverges.
- **Frozen NR replay resilience** — the HAR route now falls back to a benign empty-JSON response
  for un-recorded `/api/*` calls instead of aborting, so the SPA no longer hangs on background
  list-sync RPCs across repeated flows; the NR-UI engine also clears created lists between specs.
- **Non-integer cost conformance** (#277, #285, #286) — new fractional-cost specs
  across gamedata and roster: `cost-fractional-value`, `cost-fractional-modifier`,
  and byte-compare `cost-fractional-export` (gamedata); `cost-fractional-per-model`,
  `cost-fractional-aggregation`, `cost-fractional-over-limit`,
  `modifier-fractional-cost`, and `modifier-repeat-fractional-cost` (roster). Base
  assertions encode exact decimal arithmetic; where an engine's floating-point math drifts, a
  narrow per-engine override records its **raw** value — NewRecruit multiplies `cost × count` in
  JS `double` and surfaces the full-precision result (`0.1 × 3 = 0.30000000000000004`), which is
  exactly what NewRecruit's own `.ros` serializer writes (its JS export applies **no** rounding —
  only its UI display rounds), while BattleScribe's `(decimal)(double)` read-back collapses the
  same product to `0.3`. Adds `cost-fractional-double-divergence`, which documents this as an
  **undefined-default** case: no base value is asserted for the binary-inexact product (neither raw
  double is authoritative) — each engine's output is an override — alongside the binary-exact
  `0.125 × 3 = 0.375` both engines agree on. New research doc `docs/cost-number-formatting.md`
  (incl. a trace of NewRecruit's `fX`/`R_`/`ex` `.ros` serializer).
- **ID-based protocol** — all action addressing now uses definition IDs (`forceEntryId`,
  `entryId`, `catalogueId`) and instance IDs (`forceId`, `selectionId`) instead of
  array indices. Actions return `outputs` with created element IDs. Step expressions
  (`${{ steps.<id>.<field> }}`) allow chaining action results across steps.
- **`addChildForce` action** — add a child force under an existing force.
- **`duplicateForce` action** — deep-copy a force with all selections (NR only;
  BattleScribe Java engine throws NotSupportedException).
- **`duplicateSelection` await fix** — NR's `dupe()` is `async`; now properly awaited
  to get the stable MongoDB ObjectId uid instead of the temporary one.
- **`ForceState.Hidden` field** — both engines now expose the modifier-applied hidden
  state of forces. Oracle uses `_engine.a(forceContext, selection, entry, true)` for
  modifier-applied copies.
- **314 specs migrated** to ID-based protocol format.
- **`protocol-duplicate-force` spec** — tests force duplication (NR only).
- **`protocol-kitchen-sink` expansion** — now exercises deep selection duplication,
  original removal, and comprehensive final state assertions.
- **Hidden validation analysis** — documented in `docs/hidden-validation-analysis.md`.
  Deep-dive into BattleScribe's Java engine (f.java) and live NR Playwright investigation.
- **Visual debug mode** (`NR_VISUAL=true`) — after setup, navigates the browser to the
  roster editor page so the NR UI visually reflects roster state. Invaluable for debugging
  spec failures and demoing the conformance suite with `NR_HEADLESS=false`.
- **SlowMo support** (`NR_SLOW_MO=<ms>`) — adds a Playwright SlowMo delay between
  browser actions, making test execution watchable in real-time.
- **`publicationName` assertion field** on selections — engines now resolve publication
  references and expose the publication's `name`, proving the link was actually resolved
  (not just echoing back the `publicationId` from XML input).
- **`constraint-percent-value-at-limit` spec** — demonstrates percentValue constraint
  at the exact 50% boundary, showing error when over and no error when at limit.
- **`format-specs.ps1` formatting script** in `tools/` — auto-fixes spec YAML
  formatting (blank lines, trailing whitespace, newlines). Run with `-Check` to verify.
- **SpecLintTests** — 11 lint rules enforcing spec YAML formatting conventions.
  Includes `NoEmptyEnginesDeclaration` to flag redundant `engines: {}` (omit instead).
- **Collective flag spec suite** — 12 specs covering all collective behaviors:
  number propagation, per-model constraints, isDuplicate instancing, group defaults,
  sibling replication, deselect, and root-entry ignoring. All pass on both BS and NR
  engines with per-engine overrides documenting structural differences.
- **`docs/collective-flag.md`** — comprehensive deep-analysis document covering the
  BattleScribe collective flag implementation (decompiled Java), NR source code analysis,
  and NR export format comparison.
- **Engine difference tags** on 36 specs classifying behavioral divergences:
  `battlescribe-bug`, `newrecruit-bug`, `newrecruit-missing-feature`,
  `design-difference`, `undefined-behavior`.
- **Positive `instanceOf` specs** demonstrating working scope+childId combinations:
  - `condition-instance-of-self` — scope=self, childId=entry ID
  - `condition-instance-of-self-type` — scope=self, childId=type name
  - `condition-instance-of-self-category` — scope=self, childId=category ID
- **`instanceOf` scope × childId compatibility table** in coverage report and behavioral
  differences docs. Key finding: instanceOf works with self/parent/ancestor scope but NOT
  force (resolves to Force, not Selection) or roster (hardcoded false in c.java:1196-1197).
- **`modifier-field-constraint-value` enhanced** — now selects 3 times to verify the
  constraint value change from max=2 to max=5 is actually observable (no error at 3).

### Changed

- **The frozen NR lanes replay New Recruit 39.17, and the NR roster UI driver works its redesigned
  pages.** `testdata.json` pins `newrecruit-har` v39.17-20261217-2 (was v37.6-20261029). 39.17 rebuilt My Systems,
  My Lists and the editor's List Options menu, and the driver now finds each control by structure
  rather than by its wording: My Systems' add-games dialog by its folder-import body
  (`NrAddGamesDialog`); My Lists' Create List dialog by its own root (`NrCreateListDialog`), where the
  faction is a picker option matched by the book's full name, the force a button checked against NR's
  own `selectedForceId`, and the list is made with the dialog's create button; the List Options menu as
  an ARIA menu; cost limits through List settings, whose row for a cost type is found by its place in
  `getMaxCosts()` and checked against the cost type's name (the field has no id); and the roster import
  as the file input that accepts `.ros`, because the first file input on the page is now the folder
  picker. The first 39.17 snapshot (v39.17-20261217) could not serve the driver: the recorder still
  clicked the old controls by their wording, found none, and skipped the dialogs, so the faction
  picker's popover chunk was never recorded and the picker never opened on replay. The recorder now
  opens the add-games and Create List dialogs through the driver's own selectors, and its offline
  verification opens them again, so a snapshot the driver cannot use fails the recording.
  v39.17-20261217-2 is that recording. Two waits that 39.17 turned into flat timeouts are fixed, which took
  a spec from about 24s back to 2-3s: the wait for animations now counts only animations on the
  document's clock, because 39.17's scroll container carries three scroll-driven ones that report
  `running` forever, and the catalogue settle waits for every cached book to be processed instead of
  for NR's catalogue cache to empty, which 39.17 no longer does. The add-force panel's catalogue
  picker is found again (39.17 moved `faction-select` from the native `select` to the picker around
  it, and the driver, finding none, built a second catalogue's force against the first), and the
  driver now reads the catalogue back off every force it adds, so a picker it misses fails the step.
  On the live site the driver sets its supporter stand-in again right before names and notes:
  39.17's `autoLogin()` runs after setup, finds no login token and clears the user, so `nr-ui-live`
  stopped at "Rename Unit" behind the supporter dialog.
  Behaviour that changed between 37.6 and 39.17, as the specs show it:
  `roundtrip-load-schema-version-mismatch` — 39.17 runs BattleScribe's old format upgrades on a roster that declares
  `battleScribeVersion="1.15b"`, and loads it with its force and no selections (0 pts; 37.6 loaded it in
  full); it is now a step-level `engines: {newrecruit: …}` override asserting exactly that, in place of
  the live-only `fail`.

- **The NR Editor lanes run the editor's desktop release, and new versions arrive by pull request.**
  The editor ships only as an Electron app now (NewRecruit-eu/nr-editor, which keeps only its newest
  release), so the frozen lanes stopped at the last web deployment saved before it went (1.7.1). The
  desktop app's `app.asar` holds the same Nuxt/Pinia web app, and in a plain browser it takes its web
  code paths; `scripts/nr-editor-mirror.mjs` checks the Linux AppImage against the sha512 its release
  publishes, reads it without running it (squashfs, then asar, in plain Node) and writes the web app as
  a reproducible zip, which goes to the private `WarHub/nr-editor-archive` (`desktop-v<version>`) — the
  editor carries no licence, so none of it enters this repository. `testdata.json` pins `desktop-v1.9.1`.
  The weekly `update-nr-editor.yml` mirrors a newer release and opens a PR re-pinning `testdata.json`,
  which runs the thorough suites; it adopts an archive release only if it holds the same bytes, and
  never overwrites one. Its two bot tokens are each minted for the one repository they write. The
  desktop build routes by hash, where `location.search` is empty, so the 21 places that read the open
  file's `id` and `systemId` from it now read the editor's router (`NrEditorStore.RouteQueryJs`).
  Every import now feeds the file input in the add-system menu, never the first one on the page: the
  systems page is kept alive between visits, and on a revisit it shows its empty-state input until a
  refresh it starts on arrival removes it, so a driver that took that input could lose it before
  setting the file (`export/openfile-inline` timed out that way once in CI).
  `nr-editor-frozen` gives 114 passed and 7 skipped of 121 on both builds, `nr-editor-ui-frozen` 5 of 5,
  and `bs-spec run --all --gamedata` gives the same per-spec verdicts and failure texts on both, for
  both NR GameData engines.

- **.NET 11.** `global.json` pins SDK 11.0.101, and every project targets `net11.0` except
  `BattleScribeSpec.TestKit` and `BattleScribeSpec.Telemetry`, which target `net10.0;net11.0`
  (`LibraryTargetFrameworks` in `Directory.Build.props`): wham builds them from its
  `lib/battlescribe-spec` submodule for both, and a `net11.0`-only TestKit would leave its `net10.0`
  build with nothing to reference. .NET 10 (LTS) and .NET 11 (STS) both reach end of support on
  2028-11-14. The language stays C# 14 (`LangVersion`) for now: the two libraries' `net10.0` build
  compiles nothing newer, and the 11.0 SDK's analyzers would otherwise ask for C# 15's
  collection-expression arguments (IDE0028) at 23 sites. The BattleScribe engine, IKVM 8.16.3
  compiling the app's jars, builds and runs on `net11.0`, with one change to keep what it reports:
  .NET 11 made `(decimal)aDouble` correctly rounded, where it used to round to 15 significant digits,
  so a cost BattleScribe computes as 0.1 x 3 came out as 0.3000000000000000444089209850 instead of
  0.3 and six fractional-cost specs failed on the in-process engine. Its cost reads now go through
  `JavaDoubles.ToDecimal`, a port of .NET 10's conversion that gives the same decimal, bits and scale,
  on either runtime; the specs are unchanged. The docker image runs on
  `aspnet:11.0` (its build stage on `runtime-deps:11.0`); an adapter built for an earlier .NET starts
  in it only if it rolls forward, which the Dockerfile and `docs/ci-guide.md` now say. CI needs no
  change of its own: every job installs the SDK from `global.json`. The rest of the all-nuget group
  comes with it: JsonSchema.Net 9.7.3, and OpenTelemetry and its OTLP exporter 1.22.0, which bring
  `Microsoft.Extensions.*` 11.0.0 into the CLI and the engine host; at run time those load from the
  shared framework, 11.0.1 today.

- **CI runs on read-only tokens and locked actions.** `ci.yml` had no top-level `permissions`, so a job
  without a block of its own took the repository's default token; the default is now `contents: read`,
  and `gate` and `ci-gate` state the one extra scope each uses. The snapshot workflow drops from
  `contents: write` + `pull-requests: write` to read as well: everything it writes, it writes with the
  WarHub bot token. Every checkout sets `persist-credentials: false`. Each action is named by its full
  release tag (`actions/checkout@v7.0.1`), and `.github/workflows/actions.lock`, written by
  [`gh actions-lock`](https://github.com/github/gh-actions-lock), records the commit each tag resolves
  to — the same commits the `@v7`-style tags pointed at, so nothing CI runs has changed. Workflows
  reference the setup action as `$/.github/actions/setup` (this repository at the workflow's own
  commit) so the lockfile covers the actions it calls; after editing a `uses:` line, run
  `gh actions-lock` and commit the result. The snapshot workflow also stops splicing the client version
  newrecruit.eu reports into its shell and Python: it goes through `env`, as its other steps already
  did. Dependabot waits five days before proposing a release (`cooldown`) and now watches the
  `.deps/wham` submodule.

- **Setup and the aggregate lanes stop failing on inputs that no longer exist.** The BSData organisation
  was deleted on 2026-11-13, and `giloushaker/nr-editor` was replaced by a one-commit repository on
  2026-11-17 (the editor now ships as a desktop app), taking the NR Editor snapshot's pinned commit with
  it. `setup.ps1` no longer clones `BSData/wh40k-9e`: it keeps a copy already on disk, and the
  real-world tests that read one skip with that reason when there is none. The NR Editor snapshot is
  now a release asset of the private `WarHub/nr-editor-archive` — the gh-pages tree at `d756d17e`,
  zipped, the copy the frozen lanes always replayed — and `testdata.json` pins it by tag and by the
  asset's sha256 (`assetSha256`, checked before the asset is extracted); CI's setup token gains read
  access to it, still `contents: read`. `-SkipNrEditor` leaves the snapshot out, for a run without the
  NR Editor lanes or an account that cannot read the repository; the nightly snapshot workflow passes
  it, and skips wh40k-9e. It had been failing in its setup step, as had `checks`, `thorough-ui-bs` and
  `nr-conformance`, which now download the snapshot again. `DataSourceResolver.WarmCache` no longer throws: one uncloneable `dataSource`
  (`github:BSData/wh40k-10e@v10.6.0`) ended `FrozenNrRoster` and `FrozenNrUiRoster` in under a second,
  with none of their other specs run; now the lane runs, and a source that cannot be had fails only the
  specs that name it, in their own setup. The SDK pin moves to 10.0.405, the release with the 10.0.16
  runtime's security fixes.

- **CI downloads its private assets in each run rather than caching them, and keeps the NR Editor
  UI driver's dumps but its screenshots on the runner.** The setup action no longer caches the
  BattleScribe app, the frozen NR HAR or the NR Editor snapshot (`bsapp-*`, `nrhar-*`, `nreditor-*`):
  they come from private repositories, so `setup.ps1` downloads them with the setup token in every run,
  as it already did the data sources. The `nr-caches` input goes with them; the Playwright and BS UI
  agent caches, which hold public things only, stay. A run that is not given the bot app's credentials,
  as a pull request from a fork is not, stops in setup with a message saying so, rather than at the
  token step's complaint about an empty input. The NR Editor UI lanes' failure artifacts carry their
  screenshots alone: the DOM snapshot, store dump and console log come from the private editor copy,
  and anyone signed in to GitHub can download an artifact of this public repository.
  `EngineLane.DiagnosticsUploadOnly` records that, and `CiWorkflowTests.EveryUiLane_UploadsTheDiagnosticsItWrites`
  holds every job to it, refusing an upload path that takes more of the directory.

- **The real-world specs read a private copy of wh40k-10e, and CI fetches it in setup.** The two
  `real-world/` specs now name `github:WarHub/wh40k-10e@v10.6.0`, a private repository holding
  `BSData/wh40k-10e` at that tag, tree for tree. `setup.ps1` fetches every `github:` source the specs
  name into `.testdata/datasource-cache/` with the `gh` login (`gh repo clone`, which hands git the
  credential for that one command; the checkout's `.git` is dropped), so no test step clones anything or
  needs a credential; CI's setup token gains read access to `wh40k-10e` for it, and stays
  `contents: read`. An account without access gets a `[SKIP]` from `setup.ps1`, and the test lanes skip
  the specs that name the source with the same explanation (`SpecResult.MissingDataSource`,
  `DataSourcePolicy`) — as the wh40k-9e tests skip without their data. Under CI (`CI=true`) both are
  failures, never skips, whatever the spec expects of the engine: CI's token can read the source, so a
  copy missing there is a broken setup. `-SkipDataSources` leaves the sources out, for `checks`, `smoke`
  and the snapshot workflow, which run none of those specs. `DataSourceResolver` runs git with its
  credential prompts off and names, when a clone fails, the source, the path a copy would go to, git's
  reason and the two ways to get one.

- **The test app runs on server GC, which takes about a fifth off `pre-push` on an 8-thread laptop
  (#534).** The `BsRoster` lane — `pre-push`'s critical path — is its two real-world specs, and they
  spend their time allocating inside the BattleScribe engine: run serially in one process, the lane
  drops from 130–136 s to 85–89 s. On CI's 4-vCPU runners the change is inside the run-to-run
  spread. Running the lane's specs in parallel was measured and is not done: it is safe (every verdict
  identical at 1–8 workers, in one process and
  across processes), but splitting the lane only takes an xUnit thread from another lane, and
  `pre-push` did not get faster. A shared browser-context budget for the frozen NR pools was measured
  and is not built either: the pools barely overlap, and no NR UI interaction timed out under load even
  at the old 20 s ceiling. `battlescribe`'s process-axis sweep and memory are recorded in
  `docs/concurrency-policy-measurements.md` §12 and deliberately not transcribed into its profile.

- **A small test run re-runs without the build step (#531)** — AGENTS.md's one-spec command has a twin
  that starts the built test executable directly. Of a one-test `dotnet test`, about 70% is the restore
  and no-op build check that precede the run; discovering all 4,231 test cases is most of the rest. Specs
  are read from the checkout, so a re-run after a spec edit needs no build. Splitting the lint tests into
  a project of their own was measured too: it could cut at most part of discovery and of compiling, not
  the build check, so the lint tests stay where they are. The numbers are on #531.

- **The NR Editor snapshot is re-pinned to the redesigned app, and the drivers fail fast on the next
  move (#543).** The pin was 194 commits behind a deployment that moved its import from `/` to the
  Systems page, so every live NR Editor spec waited 30 s for an `input[type=file]` that was not
  there. `NrEditorStore` now imports on the `system` route, opens files through the store's own
  `goto_catalogue` instead of double-clicking file-list rows (the retry machinery for lost
  double-clicks is gone with them), clears the origin's storage between specs so a restored import
  cannot land on the next spec's, and hides `navigator.webdriver` so the editor's WebMCP bridge does
  not probe loopback ports for a relay. Opening the editor checks the store actions, routes and import
  it depends on and throws once, from the engine's creation, naming what moved. The UI driver's tree
  selectors follow the rows from `h3` to `div.title`. NR's exporter now writes attributes and child
  containers in its own canonical order, so the three NewRecruit base export snapshots were
  re-recorded — order only, the same nodes and values.

- **One home for running the tests, and the docs stop describing a runner the suites left** — the
  commands live in AGENTS.md's "Build & test", and the model behind them in a new
  `docs/running-tests.md`: the test app and its one entry point, test profiles and the registry, how a
  profiled run treats each kind of environment switch, the strict zero-tests policy and the
  engine-composition check, every refusal and exit code, why CI runs lanes with `dotnet run`, reporting,
  and the usage telemetry the test platform and the .NET SDK send by default (how to turn each off; CI
  turns off the platform's). The skills link there instead of carrying their own copies of the one-spec
  command, which had been copied into four places. **The one-spec command now narrows `pre-push`**
  (`-p:TestProfile=pre-push --filter "DisplayName~my-spec-id"`): the bare filter it replaces also
  selected the spec's `BsRosterUi` row, which launches the BattleScribe desktop app wherever `setup.ps1`
  provisioned it, and three sequential and live rows that skip without their switches. **Claims that
  were false, now true:** `dotnet run` shows every result only with `--output Detailed` (CI's host adds
  it; AGENTS.md and README said it streamed them anyway); `docs/frozen-nr-testing.md` and README named
  an `nr-frozen` CI job and test classes that do not exist, an unhashed `testdata.json` pin, a
  Playwright install path from before `artifacts/`, and a frozen lane that "gracefully skips" without
  its HAR (a profiled run exits 8, and refuses `NR_FROZEN_SKIP`); `docs/ci-guide.md`'s workflow
  installed a floating `10.0.x` SDK instead of the pinned band (it now installs from the spec repo's
  `global.json` and builds the CLI inside that checkout, where the pin applies), and claimed tag filters
  reach every conformance test when the five single-test aggregate lanes carry no `Tag`; the
  `newrecruit-adapter` skill and `docs/nr-behavioral-differences.md` named fixtures and classes renamed
  long ago; `docs/adapter-protocol.md` and `docs/gamedata-coverage.md` said `BSSPEC_UPDATE_SNAPSHOTS`
  works under `dotnet test` (an unprofiled run only; a profiled one refuses it); AGENTS.md said the
  desktop-app tests "self-skip" (a `bs-ui-*` profile exits 8, naming the fix); the `writing-specs` skill
  put a new spec under `specs/{category}/`, a path from before the roster/GameData split; and the
  `managing-skills` inventory listed a reference file that does not exist, left out one that does, and
  said nothing in CI reads the skills. That inventory is now checked: **`SkillInventoryLintTests`**
  fails when a skill's `name` differs from its directory or the table disagrees with `.agents/skills/`
  (a skill or a reference file added, removed or misnamed). AGENTS.md's `pre-push` figure — 2,571 tests
  in 4m27s, measured in August on VSTest — is re-measured on the new runner: 3,332 tests in 4m59s. The
  concurrency measurements say they were taken under VSTest, and the remarks that still described the
  VSTest world (`ConcurrencyPolicy`, `ConcurrencyPlan`, `Utf8Stdio`, the sequential live NR UI class's
  usage line) describe this one.

- **Tests find their checkout from their own binaries, never the working directory, and the compiler
  holds them to it** — test code located the repository root five different ways: `TestPaths`' own walk
  up from the binaries, four inline copies of it (each with a hard-coded `debug` pivot) in the adapter and
  engine-host suites, five walks up from the source file (`[CallerFilePath]`) in the lint classes,
  `RepoRoot.FromWorkingDirectory` in one more, and — the ones that mattered — the CLI's lookups, which
  walk up from the **working directory**: the five frozen NR fixtures and five pool and metrics tests
  found `.testdata/` that way, the BS Roster UI fixture its app and agent jar, and every fixture's pool
  size came from the nearest `engines.json` above it. That held only because xunit sets the working
  directory to the output folder, and a walk that escapes the checkout lands in whatever encloses it: a
  worktree under `.claude/worktrees/` with no `.testdata` of its own silently replayed the main checkout's
  snapshot, which `TestDataPinDriftTests` never checked. **Now there is one root,
  `RepoRoot.FromBinaries`** (`TestPaths.Root` where a test cannot run without a checkout), and the lookups
  gained explicit-root overloads for test code: `HarRecorder.FindFrozenHarFile(root)` and
  `NewRecruitGameDataEngine`/`NrGameDataUiEngine.FindFrozenStaticDir(root)` (exactly `<root>/.testdata/…`,
  no walk), `HostEngineFactory.ResolveBsUiOptions(root)` and `EngineRegistry.LoadDefault(directory)`, plus
  `EngineRegistry.BuiltInOnly`, which the fixtures and the profile tests resolve against now: they
  construct the built-in engines, and an operator's `engines.json` at the repo root — where
  docs/adapter-guide.md puts it — may register their own adapter under a built-in's name.
  `FrozenSnapshotLookupTests` pins the no-walk rule in a temp tree, since every lane stays green without
  it. Two routes reached the working directory through production code a test calls in process, and are
  closed: `bs-engine-host serve` reported its ceiling from the nearest `engines.json` (it now reads the
  built-in it serves — `serve` serves nothing else — so an operator's adapter registered as
  `battlescribe-ui` no longer makes it report that adapter's `maxParallel` for the one-app engine), and the
  CLI's engine options defaulted to the nearest `engines.json` (they take their registry explicitly now;
  every command passes `EngineRegistry.LoadDefault`, which a test cannot name). Otherwise the CLI is
  unchanged: its argument-less lookups still start where `bs-spec` was run, and so do the `bs-spec` and
  `bs-engine-host` processes tests start. **Banned at compile time:**
  `Microsoft.CodeAnalysis.BannedApiAnalyzers` (pinned centrally, referenced by both test projects so
  Dependabot sees it) reads `tests/BannedSymbols.txt`, which bans `Directory.GetCurrentDirectory`,
  `Directory.SetCurrentDirectory`, `Environment.CurrentDirectory`, `RepoRoot.FromWorkingDirectory` and the
  five argument-less lookups in test code (method groups included): error RS0030 with the replacement
  named, wherever analyzers run (local builds and CI's `checks`). `BannedSymbolsTests`, mutation-checked,
  reads each test project as MSBuild evaluates it and fails if one drops the analyzer or the list (a
  conditioned item group or a `Remove` in a targets file included), if anything keeps RS0030 from being an
  error — `NoWarn`, `WarningsNotAsErrors` (where `CodeAnalysisTreatWarningsAsErrors=false` puts it),
  `TreatWarningsAsErrors` off, `WarningLevel` 0, `RunAnalyzers` off, a `#pragma warning disable` naming it
  or nothing, a suppression attribute, or an `.editorconfig`/`.globalconfig` severity for the rule, its
  `ApiDesign` category or every analyzer (the last two never name it) — if an entry stops naming a real
  member (a renamed API would otherwise leave its ban matching nothing), or if a banned lookup has no
  overload to use instead. **For contributors:** a working-directory walk in test code is a compile error,
  and a worktree needs its own `setup.ps1` for the frozen NR lanes — `pre-push` names the empty lanes and
  that fix.

- **A profiled run proves each lane it claims executed; long lanes stream their progress** — the strict
  zero-tests policy fails a run that executed nothing at all, which `pre-push` (six lanes, three thousand
  tests) never is: on a machine where `setup.ps1` never fetched the HAR, both frozen NR roster lanes
  skipped whole and the gate stayed green. **The test app now checks the engine composition of every
  profiled run** (`tests/TestProfiles/LaneComposition.cs`): each lane the profile claims must execute at
  least one of its *own* tests (`EngineLane.LaneTests`), counted by a platform data consumer the host
  registers next to the project's extensions as results arrive — so the six `Engine=FrozenNrUiRoster`
  regression facts, which pass against a blank page with no HAR, cannot stand in for the lane — or the run
  exits 8 and prints each empty lane's new `EngineLane.EmptyHint` (required by the compiler: "run
  ./setup.ps1 — the frozen New Recruit snapshot … or the Playwright browsers are missing"). It does not
  apply to listings, help, an IDE's session, an unprofiled run or one narrowed with `--filter`; a lane
  the profile lets skip (`MaySkip`) is exempt, and a run that failed by itself keeps its exit code with
  the hints of the lanes that came up empty printed — never for a lane the caller's `--filter` or an
  aborted session simply did not reach, and a filter that selected nothing is named as the cause, not
  sent to `setup.ps1`. The verdict and a per-lane table follow the trace summary in `$GITHUB_STEP_SUMMARY`,
  and `artifacts/telemetry/xunit-<profile>-<ts>.composition.json` records it, swept with its set by
  `TelemetryRetention`. **Fixed with it: a spec a lane opts out of reported Passed.** The per-spec bases
  logged and returned for an `engines: <engine>: skip` spec, or an engine that was not there, and xunit
  records a returned test as passed — so `--filter "Engine=FrozenNrRoster&Mode=Sequential"` with
  `NR_SEQUENTIAL` unset "passed" two opted-out specs and exited 0, and the live `nr-live-conformance`
  step counted 3 executed where 1 ran (the aggregate, plus the same two rows). Those rows are skips now, with
  the reason: each per-spec lane's passed count drops, and its skipped count rises, by the specs its engine opts
  out of — `pre-push` 18 (BsRoster 1, BsGameData 10, FrozenNrGameData 7), `core` 22 (those, less FrozenNrGameData,
  plus 11 BsRosterUi rows that "passed" while the app was skipped), `bs-ui-roster` 11, `bs-ui-gamedata` 10,
  `nr-editor-frozen` 7, `bs` 1; no CI lane loses its last executed test.
  **The frozen UI fixtures skip only when the browsers are not installed**: they caught every
  `PlaywrightException` as that, so a bring-up the snapshot broke with one — a request the HAR or the
  static routes failed (`net::ERR_*`), a route handler's error, a closed page — skipped the lane; now it
  fails it. (A bring-up navigation that timed out already failed: Playwright for .NET raises
  `System.TimeoutException`, which those catches never matched.) **The five single-test aggregate lanes**
  report through `AggregateLaneRun`: `[lane] <Engine> mode=<full|smoke|filtered> selected=N applicable=M`
  first — a lane that selected no spec fails, in any mode, and a full lane that selects fewer than apply
  fails — then `[i/N] <spec> <verdict> <secs>s` per spec (live in
  Actions, so the 27-minute NR UI lane is no longer 27 silent minutes) and a stop check between specs
  ("stopped after k/N; last completed …"). In Actions a direct run also lists its ten slowest tests.
  **`ProfileSelectionAuditTests`** lists every profile through the test app itself (`--list-tests json`,
  each child with every registry switch and `GITHUB_*` variable removed) and holds the listings to the
  registry: non-empty, every claimed lane selected, each smoke profile inside its thorough lane, every
  engine reached by a CI profile or `CiExempt`, no machine path in a test's name, unique uids — and runs
  one profile for real to prove the platform feeds the host's tally. It takes 25–45 seconds of child
  processes (47 seconds held to a CI runner's four threads), so it carries `Category=SelectionAudit`,
  which `pre-push` and `core` exclude and CI's `checks` job runs on every push, in a collection of its own that runs after every parallel one (beside the suite, its children doubled
  other tests' times and timed one out). Lints and tests, each mutation-checked: `LaneCompositionTests`,
  `AggregateLaneRunTests`, `OptedOutSpecRegressionTests`,
  `TestProfileRegistryTests.EveryAggregateLane_ReportsItsSelectionAndProgress`, the retention test, and
  `TestHostWiringTests` requiring each `Program.cs` to hand the host its generated extensions (the host
  now registers them, then its tally); a passing run whose results never reached the tally also exits 8,
  naming the wiring. **For contributors:** an unprovisioned machine fails `pre-push` instead of passing
  without the frozen lanes — exit 8 with each empty lane's fix when a snapshot is missing; with no
  Playwright browsers the browser tests fail too (exit 2), and the empty lanes are still named.

- **The test suites run on Microsoft.Testing.Platform, and the test app resolves its own profiles
  (breaking for local workflows)** — both test projects move from VSTest to the platform: xUnit.net v3
  4.0.1 (the plain `xunit.v3` package, the platform-v2 flavour), `global.json` selecting the platform for
  `dotnet test`, and `Microsoft.NET.Test.Sdk`, `xunit.runner.visualstudio` and the unused
  `coverlet.collector` gone. It completes the move that started with xunit 4 on VSTest as
  `xunit.v3.mtp-off` — needed because Dependabot never offered xunit 4 (out since 2026-08-15): it
  requires the platform at 2.4.0 or later, a central pin held it at 2.2.1, restore failed NU1109, and
  Dependabot drops an update it cannot restore without a word, nor could it move a pin no project
  references. That pin went then, and there is still none: `Directory.Packages.props` pins no platform
  package. On the platform there are no runsettings, so a profile can no longer be a file VSTest reads:
  **each test project's `Main` is now one call to `tests/TestProfiles/TestHost.cs`**, which reads the
  registry. `-p:TestProfile=<name>` (mapped by the new `tests/Directory.Build.props`) and
  `--test-profile <name>` on the test app resolve the same profile under `dotnet test`, `dotnet run`
  and the executable; the host sets the profile's environment in its own process, ANDs a caller's
  `--filter` onto the profile's (it narrows; on VSTest it replaced), and runs under the **strict
  zero-tests policy: a run that executes no test exits 8**, every selected test skipping included —
  both historical silent greens were that shape. It **refuses with exit 5, saying why**: an unknown
  profile, a profile that does not cover the assembly (so a solution-wide `dotnet test` needs
  `--project` for a profile that covers one test project), a VSTest option (`--settings` — which
  `-p:RunSettingsFilePath` now becomes — `--logger`, `--collect`, `--blame*`),
  `TESTINGPLATFORM_EXITCODE_IGNORE`, an option given twice, `--ignore-exit-code`/`--config-file`/a
  response file/xunit's simple filters with a profile, a profiled `--filter` that is not one expression,
  and a `dotnet test` run whose MSBuild-carried arguments did not arrive. `--list-test-profiles [--json]`
  prints the registry (ask the app, through `dotnet run`: `dotnet test` refuses it). **Declared change to
  environment precedence:** under VSTest a profile's runsettings value won and every other variable
  passed through; now a lane-defining switch the profile does not allow — `NR_UI_ROSTER_FILTER`,
  `NR_FROZEN_SKIP`, `BSSPEC_UPDATE_SNAPSHOTS`, … — refuses a profiled run instead of silently narrowing,
  skipping or disarming it (`BS_UI_SKIP=true` with `core` stays allowed), and a default one such as a
  URL is the caller's where set, printed as `(caller)`. **CI:** every lane is `dotnet run --project
  tests/BattleScribeSpec.Tests.csproj --no-build -- --test-profile <name>`, so the log streams each
  result (the host adds `--output Detailed`, live output on the aggregate lanes, and the GitHub reporter
  with a failures-only summary in Actions); the CLI's tests are the one `dotnet test … -p:TestProfile=cli`
  step, which keeps the MSBuild channel exercised. The exit-code key is in `ci.yml`. CI opts out of the
  platform's usage telemetry (`TESTINGPLATFORM_TELEMETRY_OPTOUT`). The 25 generated runsettings files,
  `scripts/dotnet-test-step.ps1` (its executed-at-least-one guard is the strict policy now),
  `RunsettingsGenerationTests`, `TestProfileWellFormedTests` and the `_ValidateTestProfile` target are
  deleted; the trace-summary heading and telemetry artifact name the profile
  (`xunit-<profile>-<timestamp>`). New lints, each mutation-checked: `TestHostTests` (every host rule,
  with the input that trips it), `TestHostWiringTests` (every test project under `tests/` and wired
  through the host, `-p:TestProfile` mapped to `--test-profile`, one setter of the strict policy, no launch
  profile, `testconfig.json` or runsettings in this checkout),
  `CiProfileLaneTests.EveryCiTestRun_NamesAProfile` (one profile per step, one spelling per verb, no
  filter, policy, settings, logger, `--test-modules` or option the host refuses with a profile, a project
  named with `--project`, no run hidden in a shell's quoted string, at least one `dotnet test` step),
  `EveryTestAssembly_IsRunByACiProfile`, `DocumentedTestCommands_RunAsWritten` (the same rules for every
  command the docs give), `ToolchainPinDriftTests` (the runner in `global.json`, no VSTest package), and
  `TestProfileRegistryTests.EveryAggregateLane_IsDeclared`. **For contributors:** `dotnet test
  -p:TestProfile=pre-push` still works; for a lane in one project, name it —
  `dotnet test --project tests/BattleScribeSpec.Tests.csproj -p:TestProfile=<name>`, or
  `dotnet run --project tests/BattleScribeSpec.Tests.csproj -- --test-profile <name>` to see results as they
  finish; narrow with `--filter`; and to use a lane-defining variable, drop the profile.
- **Every CI lane runs through a profile, and a profile is the whole lane** — CI used to finish defining
  its lanes itself: eight test steps spelled their filters inline, and step `env:` blocks supplied
  `NR_FROZEN_SMOKE`, `NR_UI_SMOKE` and `NR_UI_ROSTER_FULL`, so `-p:TestProfile=nr-ui-frozen` ran one spec
  on a laptop and every applicable spec in the thorough job, under one name. Every CI step that runs
  `BattleScribeSpec.Tests` now runs a registry profile (`-TestProfile <name>` through the step script,
  the `thorough-ui-bs` matrix keyed by `suite.profile`) with no filter of its own, and the switches moved
  into the profiles. The redundant `NR_HEADLESS: true` entries went with them (headless is every
  fixture's default). `NR_GAMEDATA_UI_DIAGNOSTICS` stays on CI's two NR Editor UI steps: it changes what
  is recorded, not what runs. **Declared changes, each on purpose:** `nr-ui-frozen` sets
  `NR_UI_ROSTER_FULL=1` and is now the full NR UI roster lane locally too — **about 25–27 minutes where it
  used to be one spec**; `smoke-nr-ui` is the one-spec lane. `nr-editor-ui-live` sets `NR_EDITOR_URL`; it
  left the URL to the caller, and every test skipped without it. `nr-live-visible` and
  `nr-ui-live-visible` are deleted: set `NR_HEADLESS=false` (and `NR_VISUAL=true`) in your own
  environment with `nr-live`/`nr-ui-live`, which set neither, so your value reaches the run. `core` is
  unchanged. CI's selections are unchanged: every step lists the same tests through its profile as
  through the filter it replaces. Engine lanes gain `RequiredEnv` (the live lanes' endpoint URLs),
  `DiagnosticsDir`/`DiagnosticsSwitch` (where a UI driver writes, and what makes it write) and `CiExempt`
  (why no CI job runs a lane). New lints, each mutation-checked:
  `TestProfileRegistryTests.EveryProfile_SuppliesItsEnginesRequiredEnv` fails a profile that claims a
  live lane without its URL; `CiProfileLaneTests` requires every Tests-project CI step to name one
  registry profile that covers the project and add no filter or settings file (on VSTest those replace
  the profile's selection), bans every lane-defining and profile-owned switch anywhere under `.github/`
  (any `env:`, a `$GITHUB_ENV` write, a command line, the setup action), requires `xvfb-run` on every
  step that runs a desktop-app lane, derives which diagnostics each job must upload (and which capture
  switch it must set) from the lanes its steps run — replacing the hand-kept table in
  `ConcurrencyConfigurationDriftTests` — and bans a driver's diagnostics-directory switch under
  `.github/`, pins the full NR UI roster lane to its thorough step, and fails on a profile reference in
  the CI definition, AGENTS.md, README, `docs/` or the skills that names no profile. CI steps are read
  per matrix leg, and a `bs-spec` step's UI lane is resolved the way the CLI resolves its engine (an
  unmappable UI engine is refused, not ignored). AGENTS.md's table of lanes outside `pre-push` and its
  list of profiles are now generated from the registry and the workflow, and every engine lane is either
  run by a CI step's profile or says why not (`LiveNrUiRoster`, `LiveNrGameData`, `LiveNrGameDataUi`). **For
  contributors:** a lane is a profile; to change what CI runs, change the profile. If you ran
  `-p:TestProfile=nr-ui-frozen` for a quick check, run `smoke-nr-ui` instead.
- **Test profiles are a typed registry; the runsettings are generated from it** — four records described
  the same lanes (18 runsettings files, the CI step script, eight inline CI filters and the pre-push
  decision table in `ConcurrencyConfigurationDriftTests`), free to disagree. `tests/TestProfiles/` is now
  the one record: `TestProfiles.cs` holds every profile (name, purpose, selection, environment,
  assemblies, which engines may skip whole), `EngineLanes.cs` every `Engine` lane (what it needs, whether
  `pre-push` runs it and the measured cost behind that, its own test classes), `Knobs.cs` every
  `NR_*`/`BS_*`/`BSSPEC_*`/`BSUI_*` variable the code names, classified as lane-defining, default,
  internal or retired, and `Selection.cs` the filters (`Engines(…)`, `AllExcept(…)`, `PrePush()`,
  `Raw(…, claims)`, `Whole`, narrowed by `.Where(clause)`, which refuses a compound clause because it
  appends unparenthesised), each rendering one canonical filter and stating which engines it claims.
  `pre-push`'s filter is derived from the lanes' `InPrePush` column, so the decision and the filter can no
  longer disagree. **Zero selection change:** the 18 existing profiles are carried exactly — `nr-ui-frozen`
  still without `NR_UI_ROSTER_FULL`, `nr-editor-ui-live` still without its URL, the two `*-visible`
  profiles kept — and `--list-tests -p:TestProfile=<p>` lists the same tests before and after for every
  one of them, apart from the lint tests this change adds and removes. Ten profiles are new: `cli`
  (registry only, no runsettings file), `non-conformance`, six `smoke-*` lanes and
  `nr-frozen-sequential`/`nr-live-sequential`, each listing exactly what the inline CI filter or
  documented recipe it names selects. CI is untouched. The `.runsettings` files in `tests/test-profiles/`
  (27 now) are generated from the registry and committed, because VSTest still reads them;
  `RunsettingsGenerationTests.Runsettings_MatchTheRegistry` fails on a hand edit, a missing or a stray
  file, prints the expected text and writes every expected file under `artifacts/test-profiles-expected/`.
  New lints, each mutation-checked: `TestProfileRegistryTests` reads the `Engine`, `Category` and `Mode`
  values by reflection through xunit's own `ExtensibilityPointFactory` — the source regex it replaces had
  to exclude its own file because its prose invented a lane — and requires a lane for every `Engine`
  value and a trait for every lane, every engine-tagged class to be either a lane's own test class or
  declared not to be with a reason (the six `FrozenNrUiRoster` regression facts that pass without the HAR
  are the second kind), every filter clause to be `Property Operator Value` over a value the assembly
  carries (a bare word is `FullyQualifiedName~word` to VSTest), every environment key to be a classified
  switch, every assembly to be a solution test project, `MaySkip` to name only desktop-app engines with a
  reason, no data source or theory row to carry an `Engine`, `Category` or `Mode` trait (the registry reads
  those at the method level), and every selection to claim exactly the lanes its filter reaches — the filter
  is evaluated against the traits and names of each lane's own tests, so a claimed lane it cannot select
  (an aggregate `[Fact]` narrowed by `DisplayName~kitchen-sink`) fails, and so does a lane it reaches but
  does not claim, unless a `Raw` filter declares it incidental with the reason (`non-conformance` reaches
  `LiveNrRosterSmokeTests`, which carries `Category=Smoke`); `PrePushHonoursItsPromise` keeps every lane
  that needs the desktop app or a third party's site out of `pre-push` and pins its filter to the one
  derived from the lanes, a deny-list; `EveryKnobLiteral_IsClassified` fails on an unclassified switch
  literal anywhere under `src/` or `tests/`, and on a table row no code outside the registry, the lint
  tests and comments names any more. `BSSPEC_UPDATE_SNAPSHOTS` is classified lane-defining: set, every
  snapshot comparison rewrites what it was meant to check. `LintTestSkipTests.NoLintTestSkips` bans skips
  in `Category=Lint` tests — by attribute, on a data source or a row, and in source — with
  `TestDataPinDriftTests`' no-fixtures-present skip allowed and its reason recorded;
  `TestProfileWellFormedTests` now fails instead of skipping when it finds no runsettings.
  `ConcurrencyConfigurationDriftTests.RetiredKnobs` is the retired rows of the knob table, and the three
  knobs `ConcurrencyPolicy` retired stay pinned in its test, so un-retiring one takes an edit there.
  **For contributors:** a lane is defined in `tests/TestProfiles/`, not in a runsettings file; edit the
  registry and take the file the lint prints. `tests/TestProfiles/` joins the inputs that force the
  thorough suites.
- **Theory rows are named by spec id, not by checkout path** — the conformance, lint and schema theories
  took the spec's absolute path as their first argument and its name second. xunit renders a row's
  arguments into the test name, derives its uid from them and cuts each at 50 characters, so every one
  of ~4,000 names began with wherever the repo was checked out (two checkouts of one commit listed
  different tests), 76 names were cut short, and the four specs whose `category/id` runs past 50
  characters could not be selected at all: `--filter "DisplayName~<id>"`, AGENTS.md's recipe for one
  spec, matched none of their eight rows each. Rows now carry the spec's `category/id` alone and set
  xunit 4's `TheoryDataRow.Label` to it, which xunit renders in full instead of the argument list:
  `BattleScribeSpec.Tests.BsRosterConformanceTests.BsRosterEngine [roundtrip/roundtrip-load-selection-no-primary-category]`.
  The test resolves the file through `SpecLoader.ResolveRosterSpec`/`ResolveGameDataSpec`, a
  name → path index built once per process (an unknown or duplicated name throws, naming the directory).
  The same goes for `SpecLintTests`, `GameDataSpecLintTests`, `SpecSchemaTests`, `GeneratedXmlSchemaTests`
  and `JsonSchemaLintTests` (a repo-relative path). Class, method, traits and `FullyQualifiedName` are
  unchanged, so `DisplayName~SpecLint`, `DisplayName~kitchen-sink`, `Engine=…` and every CI filter select
  the same rows per class as before; the old and new lists pair 1:1 by class and id, and a listing taken
  from a second root (the same build, reached through a different path) is byte-identical. A new lint,
  `TheoryRowIdentityTests`, asks xunit's own data attributes for every computed row — as discovery
  does — and fails on a rooted or checkout path in an argument or label, a spec row (recognised by the
  `category/id` at the end of any path) that carries anything but that name or is not labelled with it,
  a row with a display name of its own, a source that yields no rows, or a spec on disk that no row
  carries; that structural check, not the second-root listing, is what covers names derived from
  `[CallerFilePath]`. It also keeps the class in every name: `methodDisplay` stays `ClassAndMethod` in
  the JSON, the runsettings and any inline `xUnit.MethodDisplay=`, and no fact attribute's
  `DisplayName` or data attribute's `TestDisplayName` replaces it. The roster and GameData conformance
  factories read each spec's tags once per process instead of once per lane. **For contributors:** test
  names change shape in Test Explorer and `--list-tests` — `--filter "DisplayName~<id>"` now selects
  every spec, whatever its length — and because xunit orders tests by uid, which includes the arguments,
  the order inside every lane changes once, the BS UI warm chains included. It still differs between
  checkouts: the uid also includes the assembly path.
- **xunit's parallelism is configured on its current key, in one place** — both `xunit.runner.json` files
  say `"parallelMode": "collections"` instead of `"parallelizeTestCollections": true`, which xunit 4
  marks obsolete and will stop reading in its next major version. Nothing changes: xunit's diagnostic
  messages report `parallel mode = collections [4 threads]` before and after on an 8-core box, and
  `"none"` is honoured where `"off"` is silently replaced by the default — which is why the new
  `ConcurrencyConfigurationDriftTests.XunitParallelism_IsDeclaredOnce_OnItsCurrentKeys` pins the value
  exactly. It also refuses a second record of the same setting: the obsolete key next to the new one,
  an `xUnit`-section parallelism element or `DisableParallelization` in a runsettings file (which
  overrides the JSON for that profile alone) or passed inline (`dotnet test -- xUnit.MaxParallelThreads=…`)
  by a workflow, script or MSBuild file, or an assembly-level `CollectionBehavior`/`Parallelization`
  attribute — found in source with or without its namespace, `global::` or `Attribute` suffix and
  wherever it sits in its list, and in the test assembly also by reflection, which an alias cannot escape.
- **A batch run that executes nothing exits 8** — `bs-spec run --all` used to exit 0 when its selection
  ran nothing: `SpecSuiteResult.ExitCode` was `Failed > 0 ? 1 : 0`, and the only emptiness check
  ("no spec files found") runs before any filter, so a `--filter` typo, the wrong `--specs` or a domain
  the engine does not serve printed `Results: 0 passed, 0 failed, 0 total` and passed, exactly as a green
  suite does. It now exits 8 — Microsoft.Testing.Platform's "zero tests ran" code — and the last line
  on stderr says `selected N of M specs, executed 0` and whether nothing matched or everything matched
  was skipped (`SpecSuiteResult.Selected`, `NothingExecutedMessage`). That line is printed unwrapped
  (`Ui.ErrorLine`): Spectre wraps markup at 80 columns on a redirected stderr, which would leave a CI
  log tail showing only the message's last fragment. "Executed" is the result list, not
  `Passed + Failed`: under `--expected-failures` an expected failure is counted in neither, and a run
  whose every spec failed as annotated still executed. `bs-spec compare` exits 8 too when neither arm
  executed a spec, instead of reporting identical verdicts across nothing — the claim it exists to make
  is "verdict-neutral", and an empty comparison is evidence of nothing. The reference adapter gains a
  test-only `BSSPEC_TEST_ROSTER_ONLY=1` hook, beside `BSSPEC_TEST_FORCE_FAIL`/`_KILL`, that makes it
  roster-only, so "selected, then skipped at the describe gate" is tested end to end rather than by a
  hand-built result. **A CI or script step whose filter matches nothing now goes red; that is
  intended.** `docs/ci-guide.md`'s exit-code table gains the row, and loses a code 2 the CLI never
  returned.
- **Cli.Tests starts `bs-spec` through one helper, `CliProcess`** — it replaced five copies of
  `RunCliAsync` and five walks up to the repository root, and states what they left implicit: the
  working directory is the test output folder (where `run --all`/`compare` write
  `artifacts/telemetry/`), `GITHUB_STEP_SUMMARY` and `GITHUB_ACTIONS` are withheld from the child (it
  is a fixture, not a CI step; inherited, every spawned batch appended its own "Trace summary" section
  to the summary of whichever CI step ran the tests), all three pipes are UTF-8, the child gets a
  console of its own, stdin is always redirected (and closed, so nothing can block reading the test
  runner's), and paths resolve through `RepoRoot.FromBinaries`. `CliProcessTests` holds it to that.
- **CI sets every job up through one composite action** — `.github/actions/setup` holds what five jobs
  each carried a copy of: setup-dotnet from `global.json`, the bot token, the caches, a JDK, `setup.ps1`
  and the BS UI agent build. Each job states what it needs (`java: none|plain|jdk-fx`, `nr-caches`,
  `playwright`, `agent-jar`, extra `setup-args`), and the action refuses anything but the exact values —
  its `if:` conditions compare strings ignoring case while its bash steps compare them exactly, so
  `playwright: True` would have restored the browser cache and still passed `-SkipPlaywright` (on a
  cache miss, no browser, and the frozen NR UI lanes skip), and `java: jdk+fx` would have matched no
  setup-java step. `-SkipPlaywright` follows `playwright` rather than being written beside it, and
  setup-java now runs before `setup.ps1` in every job (two ran it after, compiling the engine-jar patch
  tool with the runner's default JDK). Checkout and Build stay in the job, so `steps.build.outcome`
  still resolves. The scans that hold CI to its rules read the action as well as the workflows, through
  one enumerator (`CiDefinitionFiles`): the setup-dotnet pin check, the retired-knob scan, the
  step-reference lint, the test-step classifier and the ban on spelling out the functional-build
  properties — each fails if it read no action, and a new lint fails if an action ever runs a test or
  `bs-spec` step (its timeout, condition and uploads are only checked in a job). Dependabot's
  `github-actions` entry now lists `directories: ["/", "/.github/actions/*"]`, because `directory: "/"`
  never reads `.github/actions` and the action's own pins would never have been bumped;
  `EveryActionDirectory_IsWatchedByDependabot` keeps it so. `.github/actions/` joins the inputs that
  force the thorough suites.
- **One functional-build switch, and `checks` is the only analyzer gate** — `dotnet build
  -p:FunctionalBuild=true` (root `Directory.Build.props`) turns off the analyzers, code-style enforcement
  and XML doc generation in this repository's projects: the same binaries, about 25s sooner on a CI
  runner. The vendored `.deps/wham` keeps its own settings — its `Directory.Build.props` does not import
  ours — so its analyzers still run under the switch: ~2s that `smoke`'s raw flags, being global
  properties, used to save as well. Every `ci.yml` build except `checks` uses it; before, `smoke` spelled
  the three flags out and the other three jobs ran a second analyzer pass by omission. Three lints keep it
  that way: `checks` builds with the gates on (nothing on its build line or in an `env:` it inherits may
  set the switch, a property it controls, or another that turns a gate off — `TreatWarningsAsErrors`,
  `RunAnalyzersDuringBuild`, `EnableNETAnalyzers`, `AnalysisLevel*`, `AnalysisMode*`; MSBuild reads
  environment variables as properties), every other `ci.yml` build passes the switch, and no CI step
  spells out the switch's properties by hand (the list is read from the props group, which must keep the
  three, so it can grow but not quietly shrink).
- **The full frozen NR UI roster lane has a job of its own, `thorough-nr-ui-roster`** — it was one step
  of `thorough-conformance`, ~27 of that job's 36 minutes, which made it the critical path of every
  thorough run and held the four other lanes' verdicts until it finished. It moves unchanged (same step,
  same profile, same `NR_UI_ROSTER_FULL`, same 60-minute step bound) into a 75-minute job that uploads its
  own diagnostics as `thorough-nr-ui-roster-diagnostics`; `thorough-conformance` drops to 45 minutes and
  keeps the NR Editor GameData UI upload. The thorough critical path drops from about 36 minutes to about
  31, and a red NR UI roster lane is a red job of its own name. The new job is gated on `thorough`, needed
  by `ci-gate` and listed in `scripts/ci-gate.json`, which the existing lints require.
- **`ci-gate` is computed from what it needs, and stops reading a skip as a pass** — the one required
  check accepted `success` or `skipped` from every job, so it could not tell a decision from an
  accident. A draft PR read green (every job skips on a draft); a gate output that was missing or
  malformed would have skipped the thorough lanes on every PR, green; and the issue the weekly run opens
  listed its failed jobs by hand and had dropped `docker`. `scripts/ci-gate.mjs` now reads
  `toJSON(needs)`: every job must succeed, a thorough job may skip only when the gate said
  `thorough=false`, the live job only when it said `live=false`, the gate's outputs must be exactly
  `"true"` or `"false"` (and both `"true"` on a scheduled or manual run), and a draft is red with
  "draft: nothing ran". The issue's job list comes from the same verdict.
- **The gate has two outputs, its inputs live in one file, and every stack PR runs the thorough
  suites** — what forces the thorough lanes is `scripts/ci-gate.json`, read by the gate
  (`scripts/thorough-inputs.mjs`), by `ci-gate` and by the workflow lints; each entry carries its
  reason, the gate writes the reasons that fired to the job summary, and a node test fails on an entry
  that no longer matches a file. The list grows from three pins to the CI definition, the test profiles,
  the test projects, `xunit.runner.json`, `Directory.Build.props`, `setup.ps1` and the gate's own
  scripts. A renamed file counts under its old path too (the gate reads the PR-files API response,
  `previous_filename` included, where it used to keep only the new names), so moving a profile or a
  workflow out of an input path forces the suites like editing it does. A PR whose base is not the
  default branch — a layer of a stack — forces the thorough suites with no label, because label-only
  coverage failed open the moment a label was forgotten. The live NR lane (`nr-conformance`) is now its
  own output: schedule, manual dispatch, the `thorough-ci` label, or an input edit on a PR to `main` —
  not a stacked PR, so a restack cannot drive newrecruit.eu ten times at once. The label still asks for
  both.
- **Every job and every test step is bounded, and test steps no longer wait on each other** —
  `checks`, `docker`, `smoke`, `nr-conformance`, `gate`, `ci-gate` and the NR snapshot workflow ran on
  GitHub's six-hour default. Each job now has a `timeout-minutes`, and each test step its own (about
  2.5x its measured duration, at least 5; 60 for the full NR UI roster lane), so a hang fails the step
  and the `failure()`/`always()` uploads after it still run — and each job's bound holds all of its
  steps' bounds plus room for setup (`checks` 30, `smoke` 40), or the job timeout would fire first and
  take those uploads with it. Test steps run on
  `!cancelled() && steps.build.outcome == 'success'`, so one red lane no longer hides the next — the
  special case two NR Editor lanes had, made general (`nr-conformance` stays sequential, so a site
  that is down is not hammered). `smoke`, which drives all four UI drivers on every push, now uploads
  their diagnostics on failure and its telemetry always. The NR Editor GameData UI driver writes its
  diagnostics only with `NR_GAMEDATA_UI_DIAGNOSTICS` set, which no CI step did — so its uploads, in
  `smoke` and in `thorough-conformance`, had been empty; both steps set it now. The BS GameData UI
  driver still writes none (its capture has no caller), so that path is uploaded for when it does.
- **`CiWorkflowDriftTests` parses the workflows as YAML and holds them to that** — `ci-gate` needs
  every job; the jobs gated on `thorough` and `live` are exactly `scripts/ci-gate.json`'s; every job in
  every workflow and every test step has a timeout (a step's below its job's, and a job's above all its
  steps' together plus setup); every test step carries the independent-lane condition, except in
  `nr-conformance`, where none may; every `steps.<id>` and `needs.<job>` resolves (an unknown one is
  null, not an error, and would skip every test step behind it); a test step is one invocation with no
  `|`, `;`, `&&` or `||`, and names its project literally; nothing under `.github` uses
  `continue-on-error` on a test step or on a job that runs one or that `ci-gate` judges,
  `--ignore-exit-code`, `TESTINGPLATFORM_EXITCODE_IGNORE` or `|| true`. Test steps are found by
  `CiTestInvocations`, which recognises a run of a test project by
  the project — csproj, directory, or assembly from `BattleScribeSpec.slnx` — in any spelling, resolved
  against the step's `working-directory`, and follows the repo scripts a step calls; a run whose project
  is a `${{ }}` expression is reported as unresolved rather than read as the whole solution (which made
  every project look covered); `EveryCiTestStep_ExecutesAtLeastOneTest` and
  `EveryTestProject_IsRunBySomeCiStep` moved onto it from a line scan that only ever saw the wrapper
  script's spelling. Every rule was mutation-checked. "Run script tests" runs `scripts/*.test.mjs`.
- **Package and SDK bumps run the thorough suites** — CI's gate forced them for a PR editing
  `testdata.json`; it now does the same for `Directory.Packages.props` and `global.json`. Those
  files swap out what the engines are built from — IKVM compiles the BattleScribe engine the
  reference lanes run, Playwright ships the browser every NR UI driver drives, the SDK brings the
  runtime every lane runs on — and a weekly Dependabot bump of them was being trimmed to
  kitchen-sink like a docs change. As with `testdata.json`, the gate reads the changed files, so a
  hand edit gets the same coverage as the bot's.
- **SDK feature band moves to 10.0.400** — `global.json` goes from `10.0.300` to `10.0.400`, keeping
  `rollForward: latestPatch`. This is the bump path #312 pinned the band *for*: a pin with no bump
  path is a slower version of the same problem, so the band moves as a PR, tested, with a diff.

  The three SDK-derived pins that must agree, and do:
  - `global.json` — `sdk.version`.
  - `docker/bs-spec.Dockerfile` — `mcr.microsoft.com/dotnet/sdk:10.0.302` → `:10.0.400`. Invisible to
    the Dependabot updater (there is deliberately no `docker` ecosystem entry — two bots racing over
    two numbers that must agree), and asserted by
    `ToolchainPinDriftTests.DockerImagesUseTheSdkBandPinnedInGlobalJson`.
  - `Directory.Build.targets` — `KnownILLinkPack` `10.0.10` → `10.0.11`, the net10.0
    `ILLinkPackVersion` bundled with 10.0.400. Also invisible to Dependabot: the reference is implicit,
    so central package management cannot hold it down. Re-restored with `--force-evaluate`, which
    rewrites it in the three `IsAotCompatible` projects' lock files (Cli, TestKit, Telemetry) and
    nothing else.

  **The analyzer band did not widen anything.** That is the risk this pin exists to make visible —
  `AnalysisLevel=latest-recommended` + `TreatWarningsAsErrors` mean the enabled CA rule set is a
  function of the installed SDK — so it is worth recording that the build is clean rather than
  leaving a green run to imply it: solution build 0 warnings / 0 errors, `--locked-mode` restore
  clean, and the offline `pre-push` suite green on 10.0.400.

  Also corrects the `Directory.Build.targets` comment, which still described the pre-#312 world
  (`pins 10.0.100 with rollForward=latestFeature`, CI on a floating `10.0.x`) as the present tense.
  The churn it warns about is narrower now — any *patch* within the pinned band, rather than any SDK
  at all — and the pin still earns its place, because the bundled `ILLinkPackVersion` moves between
  patches.
- **Both Dockerfiles had been unbuildable for months, and the stale `10.0-preview` tag was the least
  of it** — nothing in CI, scripts, or tooling ever built them, so nobody found out.
  `reference-adapter.Dockerfile` copied `src/BattleScribeSpec.Oracle/`, a project renamed away on
  2026-04-23, and had been broken for four months; it also copied `lib/*.jar`, which is gitignored and
  where no jars have lived since they moved to `lib/battlescribe/lib/`. `bs-spec.Dockerfile` never
  copied the two Telemetry `.csproj` files the CLI has ProjectReferenced since 2026-07-13 (restore
  failed), and its `dotnet/runtime` base lacks the **ASP.NET Core** shared framework that
  `Telemetry.Collector`'s `FrameworkReference` pulls into `bs-spec.runtimeconfig.json` — so even a
  fixed restore would have produced an image that could not start. Its `CMD` defaulted to the built-in
  `battlescribe` engine, which this image cannot carry.
  **`reference-adapter.Dockerfile` is deleted** rather than repaired: its engine is IKVM-compiled from
  BattleScribe jars that `setup.ps1` fetches with an authenticated `gh release download` from a
  token-gated archive, so building it means carrying a GitHub App token into `docker build` and
  redistributing a third party's binaries. `docker-compose.yaml` loses that service and now builds the
  one image that can exist. **`bs-spec.Dockerfile` is repaired**: SDK `10.0.302` (inside the band
  `global.json` pins, which it now COPYs along with `Directory.Build.targets`), an `aspnet` runtime
  base, the two missing csproj copies, and `CMD ["--help"]` instead of a default engine it does not
  ship. A new **`docker` CI job** builds the image and runs it on every push — a stale `COPY` list is
  only wrong relative to a project graph that moves, so no lint rule can find it and only a build
  will. `ToolchainPinDriftTests.DockerImagesUseTheSdkBandPinnedInGlobalJson` catches the cheaper half
  in seconds: the image tag must stay inside `global.json`'s feature band, since the Dockerfile COPYs
  that file and a mismatch is a hard "no compatible SDK" failure.
- **`run --policy reuse=on` is refused on an engine that has not earned reuse-safety, instead of
  warned about (#313)** — `EngineProfile.ReuseSafeRoster`/`ReuseSafeGameData` are claims `bs-spec
  compare` has demonstrated against a cold arm, and `newrecruit-ui` declares its roster domain unsafe
  because enabling reuse there once silently changed **six** spec verdicts while a stopwatch reported
  success. `run --all --engine newrecruit-ui --roster --policy reuse=on` reproduced that exact
  configuration and emitted a warning, which is close enough to silence to count. Ask what forcing an
  unearned reuse is *for*: the only legitimate purpose is ablation — finding out whether verdicts
  change — and that requires two arms, which `run` does not have. So `run` now errors (exit 1),
  naming the engine, the domains, and the `compare` invocation that answers the question. **`compare`
  keeps allowing it**, deliberately: there the forced arm is the experiment, the other is the control,
  and per-spec verdict-equality is asserted before any timing is reported — closing that channel would
  leave no way for an engine to ever earn a `ReuseSafe*` flag. `--policy reuse=off` stays legal in
  every verb, since turning reuse off cannot invent a verdict. The allow/refuse choice is now an
  explicit `UnsafeReuse` argument at each of the four call sites rather than an implicit property of
  the shared helper, so a new verb has to state which it is.
- **The .NET SDK feature band is now a decision this repo makes, not one the runner image makes for
  it (#312)** — `global.json` moves from `rollForward: latestFeature` to `latestPatch` pinned at
  `10.0.300`, all six `actions/setup-dotnet` steps swap `dotnet-version: '10.0.x'` for
  `global-json-file: global.json`, and a new `dotnet-sdk` Dependabot ecosystem owns moving the band.
  The combination that made this urgent is `AnalysisLevel=latest-recommended` +
  `TreatWarningsAsErrors=true`: the set of CA rules able to fail the build was resolved from
  whatever SDK the runner fetched, so a stricter band arrives as a red build on a commit that
  changed nothing. **It had already happened, unnoticed** — SDK 10.0.400 shipped 2026-08-11 and CI
  built on it from 2026-08-13 onward (run 31746128450), on a feature band that appears in no commit
  and no review. That run was green, which is why nobody found out. Note what this deliberately does
  *not* do: `AnalysisLevel` stays `latest-recommended` rather than gaining a second pinned number
  free to drift from the first — with the SDK pinned, `latest` already resolves to a version we
  chose. The band still moves, through a Dependabot PR that CI builds; a widening rule set now lands
  as a reviewable diff. `ToolchainPinDriftTests` fails if a workflow step goes back to picking its
  own SDK, if `rollForward` loosens, or if the Dependabot entry is dropped, since a pin without a
  bump path is a slow leak rather than a fix.

### Fixed

- **The nightly job publishes a snapshot only when New Recruit's app changed.** It compared file hashes,
  and no two recordings are the same bytes, so every night brought a release and a pull request with a
  full CI run. `scripts/har-changed.mjs` now compares what newrecruit.eu serves outside `/api/`: the
  pages, scripts, styles and assets. The API is left out because it serves the community's game library,
  which changes nearly every day and which no spec reads. When only the pin is behind, the pull request
  now carries the hash of the release it adopts, not of that night's recording. And a run that cannot
  fetch the newest release fails, where it used to take that for a change.

- **A step that fails in a New Recruit dialog no longer slows down what follows.** The UI roster driver
  left the dialog open, and NR keeps it over the page through every change of route, so later clicks,
  mostly the next spec's, each waited 8 seconds before the driver got past it: 19 times in a full lane.
  `Cleanup` now closes every open dialog, and so does roster creation before it opens its own.

- **The frozen NR lanes replay New Recruit 39.22, and the snapshot job records again.** Two faults kept
  the snapshot on 39.17. From 39.18 the forces a roster can take are a dialog, no longer a panel in the
  page, so the UI driver waited out every added force and 14 specs failed on #605. It now works that
  dialog (`NrAddForceDialog`): it stays in the dialog's own list of forces, because the dialog lists child
  forces below it in the same kind of row, waits for a force's row to arrive before calling it hidden, and
  closes the dialog, which NR leaves open over the editor. And from 2026-12-21 the nightly recording failed
  with a missing chunk: on CI's runners the site's consent banner covered a button the recorder clicks.
  The recorder now refuses every request the snapshot would drop anyway, so no banner loads in any region;
  it opens the Add Force dialog too, and when it stops early the failure says where. (From 2026-12-23 the
  job stopped sooner, at the YamlDotNet advisory #610 fixed.) `testdata.json` pins `newrecruit-har` v39.22
  (was v39.17-20261217-2).

- **The BattleScribe UI driver lets a force removal finish before it closes Edit Roster.**
  `removeForceAction` pressed Done as soon as the confirmation closed, while BattleScribe was still
  removing the force behind a "Removing force..." dialog that Edit Roster owns. When the removal lost
  that race the dialog closed without a result, and the step failed with a `NullPointerException` from
  `EditRosterWindowController.removeForce`, sometimes followed by "Force not found" from the tree that
  still showed the force. It failed `thorough-ui-bs` on two Dependabot PRs in a row (#610, #608), on a
  different spec each time. The driver now waits for that dialog to close.

- **Nothing is cloned from the deleted BSData organisation any more.** GitHub lets anyone register a
  deleted organisation's name 90 days later, about 2027-02-11 for BSData, and a spec naming
  `github:BSData/…` would then have fetched the new owner's data: `DataSourceResolver` cloned whatever
  `github:` source a spec named, and `setup.ps1` fetched every one the specs name. Both now refuse that
  organisation, whatever its case, with the reason; the resolver throws `DataSourceUnavailableException`,
  so such a spec skips on a contributor's machine and fails under CI, as for any source that cannot be
  had. A copy already in the cache is still used: nothing is fetched for it, and muster seeds the cache
  that way from a data repository's own checkout. No spec here names BSData; older pins of this
  repository still do (`github:BSData/wh40k-10e@v10.6.0`).

- **`setup.ps1` survives a rate limit at Maven Central.** The ASM download had one attempt, so a 429
  failed whole CI jobs. It now retries, then falls back to Google's mirror of Maven Central; the
  pinned SHA-256 still decides what is accepted.

- **The live NR roster driver finds its roster in New Recruit's current client.** Before driving a roster,
  the driver checks that New Recruit's own route lookup (`lists.findListByKey`) resolves the row it
  wrote, and it asked with the `[id, bsid]` pair of the system — the one shape the client the frozen HAR
  pins accepts. The current client takes the selected system itself and matches it through
  `systemsStore.isRowOfGame`, so every roster a live spec loaded or reloaded was refused as "not
  reachable by NR's own route lookup", with the row present and its system selected. The check now asks
  both shapes, which is the client's own predicate on either.

- **A superseded CI run no longer leaves a red `ci-gate` on the PR** — `ci-gate` ran under `if: always()`,
  so it also ran inside a run that `cancel-in-progress` had stopped for a newer one, read every job it
  needs as `cancelled`, and failed: a red required check on the head commit beside the newer run's green
  one. Every Dependabot PR carried one (#559, #562, #564), because Dependabot opens a PR and then labels
  it, and the `labeled` trigger that exists for `thorough-ci` starts a run per event. `ci-gate` now runs
  under `if: ${{ !cancelled() }}`: still after a failed or timed-out job, and in a cancelled run it ends
  `cancelled`, which still blocks a merge. The default `success()` would be wrong the other way — it
  skips `ci-gate` when a job fails, and a skipped required check is a pass — so
  `CiWorkflowTests.CiGate_RunsAfterAFailure_ButNotInACancelledRun` holds the condition exactly.

- **The docker image installs the SDK `global.json` pins, so an SDK bump needs no edit under `docker/`
  (#559)** — `docker/bs-spec.Dockerfile` built `FROM mcr.microsoft.com/dotnet/sdk:<tag>`, a second
  record of the SDK that Dependabot's dotnet-sdk updater cannot see and that had to move by hand in
  every bump PR. `ToolchainPinDriftTests.DockerImagesUseTheSdkBandPinnedInGlobalJson` was meant to turn
  a forgotten tag into a red lint, and compared feature bands only; under `rollForward: latestPatch` an
  image in the right band but below the pinned patch cannot satisfy the pin either, so #559
  (10.0.400 → 10.0.402) passed the lint and failed the `docker` job with "A compatible .NET SDK was not
  found". The build stage now starts from `runtime-deps` and installs `global.json`'s `sdk.version`
  itself: the archive's URL and SHA-512 from the channel's `releases.json` (the record Dependabot reads
  to offer the bump), the hash checked before anything is unpacked, and the installed `dotnet` asked
  which SDK it resolves before restore runs. No installer script is downloaded and no build argument is
  needed — a plain `docker build` reads the pin, as CI's does. MCR's SDK tags were never a complete
  source anyway: it publishes SDK images for the newest feature band only. The lint is replaced by
  `DockerImages_TakeTheSdkFromGlobalJson_AndTheRuntimeFromTheTargetFramework`, which refuses any
  `dotnet/sdk` image whatever its tag (#559's is one of its broken samples), fails a Dockerfile that
  builds .NET without reading `global.json`, and holds the runtime images to the channel of the
  `TargetFramework` instead — an SDK of a later major still builds `net10.0`, and only a 10.0 runtime
  starts it. `global.json` moves to 10.0.402 in the same change, superseding #559, so the fix is proven
  on the case that failed.

- **Post-sweep cleanup** — `setup.ps1` installs Chromium alone (its headless shell comes with it), the
  one browser every driver launches. Without `-JavaHome`, the Java tools' `build.ps1` take this
  checkout's `lib/liberica-jdk` instead of walking up into the checkout a worktree sits in. The BS
  roster UI driver's diagnostics are anchored at the repo root by the assembly fixture that anchors the
  NR drivers', which also covers the tests that start an engine of their own. `nr-conformance` runs its
  NR Editor live steps when a newrecruit.eu step fails: they drive another host. And
  `load-missing-game-system-id` stays opted out of `newrecruit-ui`, re-checked against the editor #543
  pinned: NR still takes the file, then cannot open it or, after it, any other.

- **A test run ends when whatever started it dies (#527)** — outside an IDE the test app passes the
  platform's `--exit-on-process-exit` with its launcher's id (`tests/TestProfiles/Launcher.cs`): the
  `dotnet` of `dotnet test` or `dotnet run`, or the shell that started the executable, unless the caller
  passed one. A killed launcher now ends the run at once, exit 11, and the browsers and the BattleScribe
  app go with it — `BsRosterApp` kills its JVM when the process exits undisposed. Before, a killed
  `dotnet test` left the app running until it next reported a result, a whole aggregate test later, and
  a killed shell left it running to the end.

- **One spec's trouble no longer reaches the BattleScribe desktop-app specs after it (#526)** — the
  `BsRosterUi` and `BsGameDataUi` lanes reuse one running app across specs, and a failure could
  cascade: a createRoster cut off by BattleScribe's "Would you like to reload your roster?" prompt
  was retried on the same app, left a New Roster dialog open, and failed the next specs on it. That
  prompt came from the harness itself, restaging identical game data under the previous spec's open
  roster. Now any failed call, whatever it said, closes the app at the end of its spec, and nothing is
  retried (`BS_UI_MAX_RETRIES` is gone; a removeForce that BattleScribe completed before its own
  NullPointerException now fails with that error, not as "Force not found"). That includes a roster
  read, which answered an empty roster on any failure — passing a `forces: []` assertion, and sending
  the next addForce to create a roster over the spec's own; only the agent's "No roster loaded",
  which a refused load leaves behind, still reads as empty. A warm start refuses an app that is
  unresponsive or showing anything besides its main window, naming the spec that left it so.
  `BsUiDataStaging` renames each game system into and out of `data/` whole, writes nothing when the
  disk already holds the files, and the roster engine starts a fresh app rather than rewrite the data
  of a roster left open. The retry had also been hiding a driver defect on every run: the
  DELETE key takes one instance off a roster row, not the row, so removing a selection at number 2
  (`boundary-count-zero-below-min`) took the retry's second press. The agent now presses once per
  instance, and each press has to make progress. Tests: `BsUiDataStagingTests` (half-way failure,
  identical staging, `WouldReplaceAsync`) and `BsUiWarmReuseTests`.

- **Tests that failed only on a loaded machine (#525)**, each fixed where it broke rather than by
  running less at once. `AgentClientTests`' late-response test gives its 10ms timeout to the slow call
  alone; the next call used to inherit it. `HarnessTelemetryTests` assert on the span they started, not
  on a list a process-wide listener fills from other tests' threads ("Collection was modified"), and
  `SpecSuiteRunnerTelemetryTests` copies that list under its lock before reading it.
  **`describe` no longer mistakes a slow adapter for a legacy one**: it had a 10s ceiling of its own,
  and a timeout fell through to the legacy default, a nameless roster-only adapter whose gamedata specs
  the run then skipped (`EngineHostServeTests`, `SpecSuiteRunnerTests.MixedDomains_…`). It now has the
  3-minute ceiling every request has, and running out of it is an error. `CompareCommandTests` asserts
  the warm-up pass that fixed `compare`'s arm-order bias instead of a wall-clock ratio, which read 1.7
  for identical arms on a loaded machine. The NR UI roster driver's `NrUiTimeouts.Interaction` is the
  30s `Condition` ceiling (was 20s), for interactions that must happen. The one whose timeout is
  handled, the real click `ClickWhenReadyAsync` tries before it dispatches the event, gets its own
  short ceiling again, `NrUiTimeouts.BeforeFallback` (8s, its value before the timeouts were named).
- **Redirected stdio is UTF-8 at both ends, whatever the console code page** — on Windows .NET encodes a
  pipe with the console's code page, and the two ends of one pipe need not share a console: an adapter
  started with `CreateNoWindow` gets a hidden console on the OEM code page, while its parent follows
  whatever `chcp` left in the terminal. From a code-page-437 console the parent best-fit U+2014 to
  `-` on the way in, silently; 210 specs carry non-ASCII text, and `bs-spec run -` hands spec text
  over raw. VSTest hid it — the test process runs on a hidden console of its own, so parent and child
  agreed by accident — and Microsoft.Testing.Platform will not, because it keeps the terminal's input
  code page (both measured). One helper, `Utf8Stdio`, now decides: `AdapterProcess.BuildStartInfo`
  pins the parent's stdin, stdout and stderr to UTF-8 without a byte-order mark, and `bs-spec`,
  `bs-engine-host` and `bs-reference-adapter` re-open each redirected standard stream the same way
  as their first statement (`Utf8Stdio.UseForRedirectedStreams`), which covers the protocol, the
  stdin-YAML loaders and the stderr the parent forwards. A stream that is a console is left alone (the
  REPLs keep the console's `Console.In`), and `Console.InputEncoding` is never set — it would change
  the user's terminal. The protocol doc now says the wire is UTF-8 (rule 7), and the adapter guide how
  a Python or .NET adapter keeps to it. **`bs-spec`'s own piped or redirected output is UTF-8 too**, on
  every platform: on Windows it used to follow the console code page, where non-ASCII text such as
  `—`, `✓` and `✗` was best-fit to `-` or replaced with `?`. PowerShell decodes a native command's
  output with `[Console]::OutputEncoding`, so on a console still on an OEM code page (437, 850),
  piping `bs-spec` into a cmdlet or capturing it in a variable now shows `ΓÇö` instead; run
  `[Console]::OutputEncoding = [Text.UTF8Encoding]::new()` (or `chcp 65001`) first. Output to the
  console itself is unaffected. Tests: `RedirectedStdioEncodingTests` (the encodings, no BOM,
  every line flushed, only redirected streams re-opened, and both adapters fed raw UTF-8 from a
  code-page-437 console) and Cli.Tests' `StdinSpecEncodingTests` (an em-dash spec name through
  `run -`, read back from the JSON dump and the tree dump). Both start the child on a console of its
  own set to 437 (`tests/Infrastructure/LegacyCodePageConsole.cs`), because this repository's
  Windows box runs with the system-wide UTF-8 code page and a round trip there passes with or without
  the fix.
- **`expectFailure` could be satisfied by the spec's own mistakes (#25).** The action classifier
  reads any exception it does not recognise as the engine refusing, and three layers threw exactly
  that for failures that were never the engine's:
  - **The runner.** `${{ … }}` resolution, required-input checks and `catalogueId` resolution ran
    inside the same `try` as the engine call, so an index past the end of a `selections` list, a
    misspelled step id or an undeclared catalogue passed `expectFailure: true` on every engine at
    once. Both runners now resolve a step's inputs first, outside the declaration
    (`PrepareAction`), and hand the declaration nothing but the engine call.
    `ProtocolValidator.ResolveCatalogueId` raises `SpecAddressingException`, and the adapter
    handler answers a command missing a required field as `kind:"harness"`.
  - **The NewRecruit store-direct adapter** turned every JS lookup miss — a removed selection, a
    removed force, an unknown cost type — into a plain `InvalidOperationException`. Its snippets
    now tag a miss `ADDRESS:` and an adapter fault `HARNESS:`, and `FailureFor` maps the tag to the
    exception that says so. NewRecruit's own "Couldn't add Force" (its top-level force lookup coming
    back empty) is an addressing failure too, and a bare entry-group id handed to
    `selectChildEntry` — which minted "group" nodes no user could make — now fails as one.
  - **The BattleScribe desktop driver** returned every agent error as an `AgentException`. The
    agent now stamps lookup misses `[bs-ui-agent-address]` — including a panel, tree or dialog that
    never offers what the spec named — and its own failed expectations `[bs-ui-agent-gap]`, and
    the driver translates both. A root selection's count, which has no control to drive, is now a
    capability gap instead of "Spinner not found" read as a refusal.
  - `tests/Infrastructure/AddressingScenarios.cs` holds all four lanes to it: seven stale or
    foreign ids under `expectFailure: true`, each of which must fail as an addressing failure. On
    the two lanes above, every one of them used to pass.
- **The desktop driver's count and cost-limit spinners (#25).** A count spinner stops at the bounds
  the entry's constraints give it, and the driver waited for the number it asked for, timed out,
  and reported the clamp as BattleScribe refusing the count; it now waits for the value the control
  settled on. It also refused a negative count itself ("count must be >= 0"), classified as the
  app's refusal; a negative count now drives the spinner down to its floor, as typing one would. A
  cost limit is set rather than stepped one unit at a time on the JavaFX thread, which a limit of a
  billion turned into a hang that left the app unresponsive for the rest of the lane.
- **The in-process BattleScribe adapter's count at and below zero (#25).** Zero was asked through
  `getNumChanges`, which bounds it by the entry's min, so a min-constrained child survived a count
  of zero on this lane alone; the desktop app removes it through the roster's remove control and
  reports the shortfall, and the adapter now does the same. A negative count was handed to the
  engine as-is and answered "no change" — a value the app's spinner cannot hold — and is now asked
  as the spinner's floor. `docs/error-assertions.md` cited that no-op as BattleScribe's canonical
  one; it was the adapter, and the section now says what the engines actually do.
- **The NewRecruit UI driver's addressing (#25).** A stale force or selection id surfaced as a
  capability gap or a 20-second timeout, and a selection filed under another force was deselected
  regardless of the force the spec named — its row lookups took a selection uid and nothing else.
  Every action now checks the spec's ids against NR's store first (`RequireNodesAsync`). A count on
  a child that a min constraint auto-selected — one the driver never saw created — was treated as a
  root selection with no count control; its parent is now read from the store. An unknown cost
  type is an addressing failure instead of a timeout. A cost limit is typed exactly as written: a
  fractional one used to be truncated before NewRecruit saw it, and a negative one was typed as an
  EMPTY field, which NewRecruit stores as the string `""` — not a value its own "is there a limit?"
  test counts as none — and which then failed the shared state reader's decimal parse. The reader
  now reads a limit as the number NewRecruit compares it as.

- **`battlescribe-ui` read back an empty roster when a load was a spec's FIRST step** — the staged
  `.ros` was handed to the app, the action returned clean, and the roster afterwards was the empty
  one `Setup` created: right name, no forces, no cost types, no error.
  - The app was never at fault. The agent builds and applies BattleScribe's own `LoadDataParams`
    synchronously and raises the app's load errors before the apply, so a refused load reaches the
    driver as an exception rather than a return. What was missing was bookkeeping: `_engineLocated`
    is the flag saying a roster exists, every state read is gated on it
    (`ReadRosterStateOrEmptyAsync` answers `EmptyRosterState()` while it is false), and only an
    action returning a `ForceId` set it. `loadRoster` returns none — so the one action besides
    `addForce` that brings a roster into being was the one that could not say so.
  - It went unnoticed because every load spec written before this batch adds a force first, and
    that `addForce` is rerouted to `rosterCreateRosterAction` and sets the flag on the way past.
    `roundtrip-load-simple-roster`, written to exercise the first-step path, is what surfaced it.
  - One consequence is named rather than fixed: `setCostLimit` before a first-step load stashes a
    limit that `rosterCreateRosterAction` would have applied, and that reroute no longer fires once
    the load has filled the roster. No spec orders the two that way, and the previous behaviour was
    worse — the reroute fired and destroyed the roster the load had just brought in.

- **`newrecruit` read the roster NewRecruit's importer builds, not the one it opens** — a `.ros`
  whose selection carried `number > 1` and was not collective-recursive arrived on the store-direct
  lane as N nodes of one: a Veteran ×3 holding a Grenade ×3 became three Veterans of one with a
  Grenade of one each, where BattleScribe, `battlescribe-ui` and `newrecruit-ui` all reported one
  node of three. The roster cost 78 either way, so only a node-by-node assertion could see it.
  - The three nodes are NewRecruit's, and so is the collapse. Its BattleScribe converter
    materialises a quantity as nodes when the selector is instanced — `!collective_recursive`, the
    rule in docs/collective-flag.md, NOT merely "has children": `roundtrip-reload-roster`'s Trooper
    x3 owns a collective Weapon and stays one node. The stored list keeps the quantity as a
    number. Measured store-direct in one session: three nodes at `amount` 1 out of `importBs`, one
    node at `amount` 3 after `selectList`, a different object rather than a mutated one.
  - What was ours is which of the two the lane read. `importBs` ends in `addList(list, false)` —
    added, deliberately *not* selected — so its return value is a pre-storage intermediate that NR
    shows nobody; the roster a user sees comes from the list page's `updateRoute` →
    `selectList(row)` → `book.loadList` → `loadRosterFromJson`. The adapter kept the return value
    and reported the intermediate. It calls `selectList` now, so store-direct and app-driven open
    the imported list by the same action, and a `selectList` that cannot open what `importBs` just
    made is an adapter fault carrying NR's own `lastSelectFailure` rather than a silent fallback to
    the old shape.
  - `roundtrip-load-number-on-parent-selection` loses **both** per-engine override blocks — the
    `newrecruit:` one that recorded the split and the `newrecruit-ui:` one that existed only to
    stop inheriting it — and asserts one shape for all four lanes.

- **`on:` schema pattern rejects the retired entry-addressed dialect (#419, #424)** — the
  `errorAssertion.on` pattern was `^(roster|group)$|^(force|category|selection)( \S.*)?$`, which
  accepted any second token, so `on: selection se-unit-a` stayed schema-valid long after #419 made it
  meaningless. Its description still promised the form was "still accepted while the corpus migrates
  (#424)" — #424 closed 2026-08-13. A spec in that dialect passed schema validation and was then
  refused by the linter: two records of one rule, with the schema being the wrong one. The pattern now
  permits only a `${{ … }}` expression as the second token, and tolerates surrounding whitespace
  because `ErrorAddress.Parse` and `ExpressionResolver.Resolve` both trim before inspecting. It also
  now rejects a value whose expression is not the whole token (`selection ${{ a }} junk`,
  `selection sel-${{ x }}`) — `Resolve` returns those unchanged, so they resolved to a literal that
  matched nothing, silently. Bare `force`/`category`/`selection` stays valid: the matcher treats a
  null node id as match-on-kind. No corpus spec changes. `SpecSchemaTests` gains a theory that reads
  the pattern out of the shipped schema, since the corpus cannot catch a loosening of it.

- **A directory the spec merely lived under could decide which engine ran it (#311)** —
  `SpecLoading.InferEngineType` classified a spec by substring-scanning
  `Path.GetFullPath(input).ToLowerInvariant()`, i.e. the absolute path, which carries every directory
  above the checkout: a home directory, a CI workspace, an agent worktree. A repo cloned into
  `gamedata-tools/` routed every roster spec in it to the gamedata engine — on every platform, not
  just Linux. A spec inside `specs/` is now classified by **containment** in `specs/gamedata` or
  `specs/roster` (via `Path.GetRelativePath`, which applies the running platform's own casing rule
  instead of a hard-coded one), and only a spec outside that tree falls back to a hint — now an exact
  path **segment** rather than a substring, so `gamedata-tools/` is no longer `gamedata/`. The tail
  `return normalized.Contains("roster") ? "roster" : "roster"` went with it: both arms were identical,
  so the probe was evaluated and discarded, and roster has always been a fallback rather than a
  detection. Same treatment for the **directory-escape guard** in `NrEditorStore`'s static-file route
  (`fullPath.StartsWith(dir, OrdinalIgnoreCase)`), which on a case-sensitive filesystem let
  `/tmp/STATIC/x` — a genuinely different directory — past a guard rooted at `/tmp/static/`; and for
  the two `OrdinalIgnoreCase` full-path compares in `SpecLoader`'s spec discovery, where the fix is a
  no-op today (both operands derive from the same root) but removes the last hand-rolled path-casing
  decision from the code that decides which specs exist. The route guard is now
  `NrEditorStore.IsInsideRoot`, extracted so it can be tested rather than argued about — and its test
  derives the case-variant expectation *from the filesystem*, so it is falsifiable in opposite
  directions on the two platforms instead of being skipped on one. **Not changed, deliberately:**
  `DataSourceResolver.FindGameSystem`/`FindCatalogue` match a spec-authored game-system name against
  real-world data-repo filenames, `TagFilter` matches `--tag` tokens, and the `.gst`/`.cat`/`.yaml`
  extension checks tolerate mixed case in third-party data. Those compare *user input*, not paths, and
  their case-insensitivity is the feature — `DataSourceResolverTests` pins it.
- **An NR UI action timeout was anonymous, and its diagnostics never left the runner** — the two
  facts compound, and the NR snapshot bump to `v35.27` is what showed it. `thorough-conformance`
  failed one spec of 363 (`constraint/constraint-forces-field-on-forceentry`, run 31568343878) and
  the complete record of it was:
  `Step 4: TimeoutException: Timeout 20000ms exceeded.` — not which of that step's half-dozen waits,
  not what page it was on, not whether the roster held the two forces it should have by then. On a
  HAR bump the question is precisely *did NR change under us*, and that message cannot separate a
  changed UI from a lost page: a driver fix from a re-run. Three parts:
  - **The dumps were written to the wrong directory.** `NrUiDiagnostics`/`NrGameDataUiDiagnostics`
    default to `artifacts/<name>` *relative to the working directory*, which is right for `bs-spec`
    and wrong under `dotnet test`: VSTest sets the test host's working directory to the test
    assembly's output folder, so every screenshot, DOM snapshot, Pinia dump and console log landed in
    `artifacts/bin/BattleScribeSpec.Tests/debug/artifacts/`. The same trap, with the same cause and
    the same fix, is already written down in `BsRosterUiFixture` and `TelemetryAssemblyFixture`;
    `UiArtifactPathsAssemblyFixture` now anchors both NR directories at the repo root, leaving an
    explicit `NR_*_DIAGNOSTICS_DIR` alone. An assembly fixture and not the four NR UI fixtures that
    need it, because the override is an environment variable: writing one at collection init is a
    process-wide write landing mid-run, and `DiagnosticsIsolationTests` is a test that clears those
    exact variables and then reads them — an intermittent introduced by the fix for an intermittent.
  - **And then not uploaded.** `thorough-conformance` is the only job that runs either NR UI driver
    over its full spec set and it uploaded telemetry alone, while `thorough-ui-bs` next door
    uploads its BS equivalents — two jobs writing dumps, one collecting them. It now uploads both NR
    directories on failure, and `ConcurrencyConfigurationDriftTests.EveryUiLane_UploadsTheDiagnosticsItWrites`
    holds every UI lane to it.
  - **The message now carries the observation.** `WithDiagnosticsAsync` describes a bare Playwright
    timeout the way `NrUiSetup.WaitForSetupConditionAsync` already describes setup's — the action,
    the page URL, what the editor held instead (`forces=`, `forcesPanel=`, `forceRows=`,
    `unitRows=`, `popups=`) and the path of the saved report — asserting no cause, only what it read.
    A timeout that is already described passes through untouched, so a setup wait failing inside an
    action keeps its own, more specific observation rather than being buried under a second one.
- **A flake in one `thorough-conformance` lane skipped the two lanes after it** — the job's steps ran
  on the default `success()`, so the intermittent NR-UI roster failure above also skipped *Full
  frozen NR Editor GameData* and its UI counterpart. Those replay the NR Editor pin, not the HAR, so
  a red NR-UI roster lane says nothing about them — yet the v35.27 bump was reported red having
  never run two of the four lanes the job exists for, and the only way to learn their verdict was
  another hour of runner time. Both now run on `!cancelled()`; a failing lane still fails the job.
- **The frozen NR-UI lane's setup guard stopped one step short of the work it guards** — the
  sequence-level retry in `NrUiSetup.LoadGameDataAsync` wrapped three steps (be on MySystems, open
  the install popup, click Add From Folder), but those only establish that the *buttons were
  pressed*; the wait that says the system actually **installed** sat outside the loop, so a drift
  into that window — the same "previous spec's navigation lands and takes the page with it" race the
  loop exists for — was past the guard and unrecoverable. `thorough-conformance` was failing one
  spec out of 363 in Setup, a different spec each time, roughly one run in two (runs 31409213032 /
  31415790894, on PRs touching neither this driver nor NR), and re-running green.
  Measured over a clean 363-spec lane: `load-gamedata/wait-local-library` runs 363 times at avg 67ms
  / max 5066ms against a 30s ceiling — **six times of headroom**, which rules out the obvious reading
  that the ceiling is too tight under CI load, and with it both a targeted increase and a
  retry-on-setup. (It was already raised once, 10s → 30s, for this exact pair of specs.) The same run
  fires the race four times and the phase counts locate every one: `wait-mysystems-rendered` 367
  (= 363 + 4 retries), `click-add-more-games` 365, `click-add-from-folder` 363 — so every *local*
  drift lands during the guarded clicks, which is why the guard has always looked sufficient. Fixed
  by moving the install-landed wait inside the loop; its discriminator is unchanged, so an NR that
  genuinely fails to install still fails on the first attempt rather than three times as slowly.
  Stated as the inference it is: what is measured is the headroom, the race's frequency, and that
  this was the one step of the sequence outside the retry — the local lane reproduces the *race*
  several times a run but has never reproduced the *failure*, because locally the drift never lands
  late enough. Verified to `docs/nr-ui-roster-coverage.md` §5's standard: two consecutive fully-green
  363-spec lanes after the change.
- **A frozen NR-UI setup timeout named neither which wait failed nor what the page was doing** — its
  complete text was `Setup failed: TimeoutException: Timeout 30000ms exceeded.` Playwright names the
  target of a *locator* wait (which is why the v35 nav-link breakage arrived as
  `waiting for Locator("a[href*='MySystems']")` and was actionable) but has nothing to name for a
  `WaitForFunctionAsync`. Setup contains exactly two of those — they are the only two waits in the
  lane that can produce this message — and they mean opposite things: *the route never arrived*
  versus *NR never installed the game data*. One is a re-run, the other a regression, and the output
  distinguished them not at all; `NR_UI_TIMINGS` would have, but it is off in CI by design, and
  `WithDiagnosticsAsync` wraps the roster-creation and force paths rather than setup, so the one
  failure the lane kept producing was the one it captured nothing for. Both now report through
  `NrUiSetup.WaitForSetupConditionAsync`, which reads back the state the condition was testing and
  prints it with the page URL — `Observed: pathname=/app/MyLists, localLibrary=[],
  systemsStore=present` is the lost-page race, the same empty library on `/app/MySystems` is NR
  genuinely failing to install. Kept as a `TimeoutException` deliberately: the retry loop
  discriminates on that type, so a friendlier exception would have opted these waits out of the guard
  that makes them survivable. Guarded by `NrUiSetupFailureMessageRegressionTests`.
- **The roster lane's diagnostics artifact collected nothing** — `BsUiDiagnostics` defaults to
  `Directory.GetCurrentDirectory()/artifacts/bs-ui-diagnostics`, which is right for the CLI and wrong
  for the conformance lane: VSTest runs the test host with its working directory set to the test
  assembly's output folder, so a failing spec wrote its dump to
  `artifacts/bin/BattleScribeSpec.Tests/debug/artifacts/bs-ui-diagnostics/` while CI's "Upload
  diagnostics" step looked at the repo root. Measured locally: 19 dumps in the nested path, 1 at the
  root. The artifact would have been empty for exactly the failures it exists to explain, and
  `if-no-files-found: ignore` would have kept that quiet. `BsRosterUiFixture` now anchors the
  directory at the repo root, which is the fix `TelemetryAssemblyFixture` already documents for the
  telemetry artifact after the same trap; an explicit `BS_UI_DIAGNOSTICS_DIR` still wins.
- **Label ranking: a longer NAME is not decoration, and the rank is taken over what the caller can
  drive** — two defects in the ranking added earlier in this stack, both found by an independent
  review of it rather than by CI. `DECORATED` rejected only a letter-or-digit continuation, and a
  space is neither, so `Armor Type` ranked as decoration of `Armor` and tied with the real
  `Armor • 3pts` row — handing the choice back to `lookupAll` order, which is the tie the ranking
  exists to break. Measured: `Armor`/`Armor Type`, `Trooper`/`Trooper Support` and
  `Bolter`/`Bolter Modifications` all mis-ranked, and an append-name modifier manufactures the shape
  from a single entry. `DECORATED` now allows one space and then requires something that is not more
  name. Separately, the rank was chosen over checkboxes and radios even for callers that scan only
  labelled rows: because the rank is a hard filter, a self-labelled control could set a rank no
  reachable candidate matched and turn a spinner that was present into "Spinner not found" — the
  tree-row bug one population over. `bestLabelMatch` now ranks over the caller's own candidates.

### Removed

- **The live NR Editor lanes.** `nr-editor-live` and `nr-editor-ui-live` (lanes `LiveNrGameData` and
  `LiveNrGameDataUi`) drove the NR Editor's web deployment, `giloushaker.github.io/nr-editor`, which is
  gone: the editor ships only as a desktop app now, and since the deployment went both lanes failed in
  `nr-conformance` on every run, unable to mount the app. Their profiles, lanes, test classes and
  fixtures are removed, with their `nr-conformance` steps, the `NR_EDITOR_URL` switch, the live mode of
  `NewRecruitGameDataEngine` and `NrGameDataUiEngine`, and the probe's fallback to the live editor: the
  probe serves the saved copy and points to `./setup.ps1` when it is missing. The frozen NR Editor lanes
  keep running the same specs against that copy, in `smoke`, `windows-pre-push` and
  `thorough-conformance`. Driving the desktop app is separate work.
- **The test project's own way of loading the IKVM assemblies (#523)** — its `CopyIkvmAssemblies`
  target and `IkvmAssemblyResolver`, a second record of the six assemblies the IKVM runtime loads
  reflectively and a load hook needed only because the copy left them out of `deps.json`.
  `BattleScribeSpec.Tests` imports `BattleScribeIkvmConsumer.targets` as `EngineHost` and
  `ReferenceAdapter` do, which lists them as runtime dependencies so the host resolves them unaided.
- **Every environment switch that changed which tests a lane runs, and the refusal that guarded them
  (#532)** — instead of refusing a smoke, full, filter, skip, sequential or snapshot-update switch
  exported in a shell, there are none left to refuse. The three frozen NR aggregates are each two tests
  that partition the specs, `KitchenSink` and `OtherSpecs`: selecting the engine runs the lane whole,
  the smoke profiles and `pre-push`'s NR UI roster lane select it without `OtherSpecs` (derived from
  `EngineLanes`' `InPrePush`, now `None`/`Whole`/`KitchenSink`), and every profile selects the specs it
  did. A lane sits out with `--filter "Engine!=X"`; a few specs go through the NR UI driver with
  `bs-spec run --engine newrecruit --ui <spec>`; snapshots are rewritten by the new
  `bs-spec run --update-snapshots` (with `--on-diverge base|override`), never by a test run. The
  never-run `Mode=Sequential` classes and their profiles are gone, and with them `KnobKind.LaneDefining`,
  the host's environment refusal, the `BS_UI_SKIP`-with-`core` exception, the CI lint's ban on the
  lane-defining switches under `.github/` (it still bans the ones a profile sets), and the aggregates'
  full-mode shrink check.
- **The CI-workflow lint's shell parser, and every CI rule no incident backed (#533)** — a CI step that
  runs a test project or `bs-spec` must now be one of four fixed lines
  (`dotnet run … -- --test-profile <name>`, the same under `xvfb-run -a`, the CLI tests' one
  `dotnet test` line, a `bs-spec` run) with fixed keys, a step timeout below its job's and the
  independent `if:`; anything else that mentions a test run is refused, so nothing has to understand
  shell. The classifier, tokeniser, MSBuild-property
  parser and matrix expander went with 37 of the 42 tests (`CiWorkflowDriftTests`, `CiProfileLaneTests`
  and their helpers, about 3,300 lines). Six remain, in `CiWorkflowTests`: the step shapes; `ci-gate`
  needs every job; every test project and every engine lane is run by CI (or exempt); every UI lane's
  diagnostics are uploaded; and #532's ban on profile switches under `.github/`. `thorough-ui-bs`
  uploads both desktop-app diagnostics directories on each leg instead of a path from its matrix.
- **Post-migration overhead in the test suites** — the selection audit (`ProfileSelectionAuditTests`,
  `Category=SelectionAudit`), AGENTS.md's generated lanes-outside-`pre-push` table and profile list with
  their generator tests, the skills inventory and its checks, and all of `BannedSymbolsTests` but one
  wiring check (nothing shells out to MSBuild). The migration retrospective judged these guards of guards
  and generated blocks to cost more than they caught; `--list-test-profiles` documents the profiles.
  AGENTS.md drops machine-specific timings and says to run `pre-push` once per pushed tree.
- **The `[nr-test]` commit-message trigger** — it forced the thorough and live lanes from a commit
  message, which only a push to `main` carries (a PR's event has no head commit), so it could never
  fire on the PRs it would have been useful for. A manual `workflow_dispatch` run asks for the same
  thing explicitly; a PR uses the `thorough-ci` label.
- **NuGet lock files, and the `KnownILLinkPack` pin that existed to keep them stable** — all sixteen
  `packages.lock.json`, `RestorePackagesWithLockFile`, CI's `dotnet restore --locked-mode` step and
  `Directory.Build.targets` are gone. `Directory.Packages.props` already pins every version exactly
  with transitive pinning on, so the locks recorded the same graph a second time — and a second
  record drifts. Dependabot regenerates a lock only for a project that references a bumped package
  directly; `ReferenceAdapter` and `HarTool` have nothing but `ProjectReference`s, so the bump that
  moved IKVM and Playwright left both stale, NU1004 failed `checks` at restore, and #500, #501 and
  #503 each died there without their build or tests running. The step was the locks' only consumer
  (the "enables NuGet caching in CI" comment beside the property was never true — no cache read
  them). The ILLink pin's own comment gave keeping those locks stable as its reason for existing;
  without them the implicit `Microsoft.NET.ILLink.Tasks` follows the installed SDK patch like the
  rest of the analyzers, and an SDK bump has one hand-moved pin left (the `docker/` tag) instead of
  two.
- **The unscoped tree-lookup overloads, which nothing called and anything could have** —
  `waitForTreeItem(selector, id)` and `clickTreeItemById(selector, id, doubleClick)` were left behind
  when catalogue lookups gained a force scope, as delegators passing `null` for the container. Both
  had no callers; both were a way to ask the question without the scoping that is the only reason the
  answer can be trusted, and a click is where losing it is least visible — it lands on a real row, in
  a real force, and the caller finds out a poll timeout later while looking somewhere else.
  `clickControlByLabel(text, window, action)` goes with them for the same reason.

### Added

- **`protocol-kitchen-sink` takes a boolean option, and the smoke lane says which controls it drove**
  — kitchen-sink is the one spec the every-push `smoke` job runs against the real BattleScribe app,
  and it drove a spinner, an add button and a radio. Never a checkbox. So the driver's checkbox
  branch — the one control that answers both directions by toggling, and which was wrong in both of
  them until this stack — had no per-push coverage and, as far as the record goes, had never been
  observed running at all: it was written from JavaFX's class list rather than from a panel.
  `se-inf-banner` is max 1, min 0 and costless, which makes it the only child of Infantry Squad that
  can only be present or absent; the spec now takes it and gives it back, after the byte-compared
  export rather than before it — a costless option moves no cost VALUE, but BattleScribe rebuilds the
  roster's cost collection when a selection comes and goes, and it came back `power, pts` where the
  snapshot records `pts, power`. New `BS_UI_PANEL_TRACE=1` prints the control each labelled request
  resolved to, and the smoke step sets it — a passing spec proves an entry was reached, not what was
  clicked to reach it, so without it the coverage claim would be an assumption. It reports
  `'Squad Banner' -> CheckBox (DRIVEN)` on both directions, which is the first record in this repo of
  BattleScribe rendering that control at all. `newrecruit-ui` was opted out of the two steps here on
  the observation that NR's options panel rendered no row for the entry, with why left open; that
  turned out to be the NR-UI export step unmounting the editor, not anything about the entry, and
  both steps now run on every engine — see the Fixed entry below.
- **CI's `thorough-ui-bs` runs both halves of the BattleScribe desktop UI (#355)** — it filtered on
  `Engine=BsGameDataUi`, so the Data Editor had a lane and the Roster Editor had none: every change to
  `BsUiRosterEngine` and `RosterActions.java` reached `main` exercised by unit tests and one teardown
  test. `BsRosterUiConformanceTests` was written to shard on the same trait for exactly this and then
  held back (#355) until its failures were each fixed or declared, which #354 completed. The job gains
  a `suite` matrix axis — one job definition, not two, because the halves need identical artifacts,
  JDK, agent build and `xvfb`, and a copied fifty-line setup block is one that drifts — plus a
  90-minute ceiling where both halves previously inherited GitHub's six-hour default. Still opt-in on
  the same four triggers as every thorough lane. The diagnostics upload also stops pointing the
  gamedata leg at the roster driver's directory, which is what it had been collecting (nothing).

### Fixed

- **The NR-UI roster export navigated out of the editor, and everything after it in the spec had
  nowhere to click** — `ExportRosterXmlAsync` ended by going to `/app`, to leave the browser somewhere
  sane for the next spec. That unmounts NR's roster editor — no `.unitRow`, no `.inputOption` — while
  the Pinia model stays intact, so state READS kept working and only UI-driven mutations broke.
  `protocol-kitchen-sink` is the one spec with actions after its `expectedFile` export, and both of
  them (`selectChildEntry se-inf-banner`, and the `deselectSelection` giving it back) were opted out
  of `newrecruit-ui` as an NR rendering limitation of a costless max-1 upgrade. The entry's shape was
  never involved: NR renders it as a checkbox, and a variant catalogue varying one factor at a time
  (max-1/none/max-2, costed/costless, `upgrade`/`model`, min declared/absent) got a row for all eight
  variants. Replaying the spec's own steps to the failing step with and without the export step
  named it in one comparison — `route=/app unitRows=0` against
  `route=/app/Lists/<id>?view=main` with five rows, `Squad Banner` among them. The export now returns
  to the route it was invoked from (a Vue Router push, so nothing re-fetches and page globals
  survive), keeping `/app` only as the fallback for an export invoked from elsewhere; the next spec's
  clean start never depended on it, since the frozen lane gets that from `Cleanup` and the live lane
  from `Setup`. It also dismisses NR's export menu, which clicking `.ros` leaves mounted in `#popups`
  where it swallows every click aimed at the editor beneath — harmless only while the method
  navigated away afterwards. Both steps now run on every engine.
- **"Hidden entries cannot be selected via UI interaction" was an accusation, not an observation** —
  the message `SelectChildEntryByNameAsync` threw when no row carried the entry named a cause it had
  never checked, against an entry that is not hidden, and that is what kept the export bug above
  filed as an NR limitation. It now reports what the panel offers, the way `DescribeUnitListAsync`
  already does: `route=/app unitRows=0 editing=0 rows=[]` — which is the whole diagnosis, on the
  first run. Fourth occurrence of this defect recorded in `docs/nr-ui-roster-coverage.md`.
- **An edit-panel control is addressed by the closest spelling of a name, not the first one
  containing it** — label lookup matched with `contains`, and the spec corpus is full of names inside
  other names in the same panel: `Armor` inside `Light Armor`, `Heavy Armor` and `Armor Type` (and
  `Armor` is that group's auto-selected default, so all three are rendered at once); `Trigger` inside
  `Alpha Trigger` and `Beta Trigger`; `Unit 1` inside `Unit 10`; `HQ` inside `HQ Unit`; `Weapon`
  inside `Weapon Options`. The control driven was whichever node `lookupAll` yielded first. Candidates
  are now ranked — the label *is* the name, the name followed by decoration (`Sergeant • 12pts`), or
  the name somewhere inside — and only the best rank the window offers is considered. The rank is
  chosen before anything is driven and without consulting the action, so a control that declines to
  act cannot hand the request down to a worse rank — and only over things that carry a control, since
  the scene spells an entry's name in places that are not panel rows (the roster tree renders
  `Trooper` where the panel renders `Trooper • 10pts` beside its spinner). A name with no exact or
  decorated match and only containing ones now fails with the panel's contents listed, where it used
  to drive a neighbour.
- **A call that needs its own timeout passes one instead of re-tuning the shared client** —
  `AgentClient.CallTimeout` was a property seven call sites assigned, used and restored: the FX-thread
  probe (2s), both diagnostic captures (5s), and both drivers' action helpers (90s). Every one of
  them re-tuned a client the rest of the driver shares, for as long as its `finally` took to run —
  and a diagnostic capture that faulted before restoring would leave every later call on a 5s clock.
  `CallAsync` now takes an optional `timeout`, `CallTimeout` is documented as the default for calls
  that name none, and nothing assigns it. The 90s action timeout and the 5s diagnostic timeout become
  named constants next to the reasoning for their size.
- **A checkbox-rendered entry is driven towards the state that was asked for, not away from it** —
  the checkbox branch of `tryClickControlByLabel` never read `action`, so it fired blind and got both
  directions wrong from the wrong starting state. `deselectSelection` on such an entry **ticked an
  unticked box** — adding the selection the caller asked to remove — reported success, and thereby
  skipped the DELETE fallback that would have worked; `selectChildEntry` on an already-ticked one
  **unticked it**, removing the selection it was asked to make. Each then waited out its 10s poll for
  the opposite of what it had just caused. A checkbox is now driven only when it is on the wrong side
  of the request: already-ticked answers `ALREADY_SET` for a select, and already-unticked declines a
  decrement so the DELETE path runs. This is the rule the `"+"` button branch already had; the
  checkbox and radio branches sat directly beneath it without it. Also moves a misplaced
  `@SuppressWarnings("unchecked")` onto the overload that actually casts, which silences a real
  warning rather than an empty one.
- **`setSelectionCount` with a count of zero removes the selection instead of decrementing it** — it
  delegated to `deselectSelection`, and those are not the same operation. `deselectSelection` on a
  collective child steps the PER-MODEL count: one press takes `number` 6 to 3 and the selection
  stays, which is what `collective-per-model-operations` asserts and why its wait accepts
  fewer-than-there-were. Zero instances is not fewer instances, so the delegation reported
  `count: 0` about a selection sitting in the roster at 3. (Before the wait was relaxed it reached
  zero by accident — the wait timed out, the action layer retried, and the second press finished the
  job.) A count of zero now takes the row away through the one control that can, and the DELETE
  fallback both paths share is one method.
- **A control that was already in the asked-for state stopped being reported as a click** —
  grouped-control support gave `tryClickControlByLabel` a radio-button path that returns success
  without firing when the member is already chosen, on the correct grounds that the postcondition
  holds. Its caller then waited for a roster change, which could not come: a full 10s
  `STATE_POLL_TIMEOUT_MS` ending in "clicking control X left parent Y with the same child count" —
  true, and the opposite of what happened. The helper now answers `NOT_FOUND` / `DRIVEN` /
  `ALREADY_SET`, and `selectChildEntry` reads the roster once instead of polling for a delta. If the
  panel says the entry is chosen and the model holds no child for it, that disagreement is thrown
  rather than returned as a step with no `selectionId`. A decrement can no longer produce
  `ALREADY_SET` at all: a radio is a choice and not a count, so like the `"+"` button it declines a
  decrement and lets the DELETE path run.
- **A catalogue-tree lookup scoped to a force stops at that force's child forces** — confining the
  search to the target force's subtree fixed the sibling-force case that had 20 specs adding
  selections to the wrong force. It did not fix the nested case, because a force's subtree *contains*
  its child forces' subtrees, and each of those offers the same catalogue entries again: with a child
  force present, `selectEntry` on the parent could still click the child's copy, add the selection
  there, and time out looking in the parent. Which one it reached was whatever order BattleScribe
  built the tree in — so `force-nested-parent-child-selections` and the other 13 `addChildForce`
  specs were passing on tree order rather than on addressing. The search now refuses to descend into
  a nested force's subtree, with the ids taken from roster state because the tree cannot say which of
  its nodes is a force: every node renders the same `Name:id:…` shape.
- **The agent's object-graph walks answer the same way twice, and say when they gave up** — both
  walks enumerated fields with `Class.getDeclaredFields()`, whose order the JDK documents as
  unspecified, and both then answered order-sensitive questions off it: `findObjectById` returns the
  first match it reaches, and `matchConstraintOwner` keeps the first kind-match as its fallback. A
  run that attributed an error correctly was therefore no evidence about the next run. Fields are now
  taken in name order. Both walks also stopped at a 10 000-object ceiling and reported that as a
  plain negative — no instances, or no such id — so "not reached" and "not present" were the same
  answer; hitting the ceiling now prints which one it was. The two copies of the traversal are one
  method, which is what let their ceiling checks sit in different places to begin with.
- **Validation attribution stopped re-deriving the same answers per error** — resolving one error's
  `from` can reach `resolveRefFromMessage`, which asks for four classes by name and walks the object
  graph once per class; each ask was a linear scan of every class the JVM has loaded, and each walk
  was uncached. `constraintValuesOf` was a roster search per candidate constraint, per segment, per
  message check. A roster with N errors paid all of it N times over a model that cannot change while
  the call runs. `findClass` now remembers what it finds for the session (hits only — a class not
  loaded yet may be loaded later); `collectInstances` and `constraintValuesOf` remember for the
  duration of ONE `getValidationErrors` call and forget when it returns. Per call and not per
  session, because the roster changes between calls: an entry absent now exists after the next
  selection, and a session-scoped "not found" would outlive the fact that produced it. Widening the
  message-resolution fallback from "the id list is ambiguous" to "the message contradicts the id
  list" is what made this reachable often enough to matter.
- **A fractional cost limit is refused on both routes into BattleScribe, not one** — the New Roster
  dialog's spinner already declined a `defaultCostLimit` it could not spell, on the stated grounds
  that 0.25 entered as 0 puts every selection over a limit the game system never declared. The Edit
  Roster route reached by `setCostLimit` cast the same kind of value to `int` instead, so the answer
  the dialog refused to invent was invented the moment a roster already existed. Both now ask one
  rule, `BsUiCostLimits`, which also refuses a negative limit (the format's "no limit", which an
  untouched spinner already means, and which the spinner would clamp to a real 0) and a value past
  `Spinner<Integer>`'s range. A refusal is printed, because its only other symptom is a limit that is
  simply absent — indistinguishable from BattleScribe ignoring one. No spec sets a fractional limit
  through `setCostLimit` today; the rule is one file with its own tests precisely so the two routes
  cannot drift apart again, and so a route later found to carry a fractional or per-type limit is one
  edit rather than a hunt for call sites.
- **The BS Roster UI lane's last five failures (#354)** — all five turned out to be defects, not
  expectations to write down, and the lane reaches 367/367 with **no spec declared
  `battlescribe-ui: fail` for any of them**.
  - **Validation attribution stopped trusting an id list the app's own message refutes.**
    `getValidationErrorIds()` is not per-error — it lists ids an ELEMENT knows about, and one
    element carries every error raised under it. On `constraint-shared-flag` the force reports a
    single id naming `con-max-shared` while carrying three errors, two raised by `con-max-per-link`,
    which appears in no list anywhere. The value tiebreak was gated on `size() > 1`, so a
    one-element list skipped it and answered `con-max-shared` for a message reading `(maximum 2)` —
    a constraint whose limit is 3. The rendered value now decides at any list size, and
    message-resolution only wins when it can point at a constraint whose declared limit the text
    quotes, so hidden-entry errors (no value on either side) keep their path.
  - **The in-process adapter had the same defect in the other direction**, and it is fixed rather
    than documented: `ResolveEntryFromMessage` consulted entry links only when the target carried no
    kind-matching constraint of its own, so on `constraint-entry-link-merged` it returned the
    target's `con-shared-max` (value 4) for 3 selections and a `(maximum 2)` message. Links are now
    asked for a value match first. All three engines agree, so the spec's base expectation becomes
    the app's answer and the `newrecruit` override that existed to disagree with it is gone.
  - **`deselectSelection` destroyed what it was asked to decrement.** A collective child's control
    steps the per-model count, so one press takes `number` 6 to 3 and the selection stays — but the
    wait demanded it disappear, the action layer retried, and the second press took it to 0. Now the
    wait ends on gone *or* fewer-than-there-were, and `removed` reports which. The same helper would
    have fired an instanced entry's "+" for a decrement request, adding one while reporting a
    removal; it now declines and lets the DELETE fallback run.
  - **Two entry links onto one shared entry are two rows**, not one. They render spelled identically
    (BattleScribe labels a control with what a link RESOLVES to) and the panel exposes no id, so
    label lookup always drove the first. Recorded as possibly unfixable; it is not — the panel
    offers one row per child in declaration order, so the driver indexes how many earlier siblings
    share each entry's label and the agent skips that many controls. The `dataSource` path indexes
    names without tracking parents and keeps first-match behaviour.
  - **`collective-instance-amount` gains the one genuine expectation**, measured: asked for three of
    an instanced entry, the app's "+" makes three sibling selections costing 32, and only the
    COLLECTIVE child rides along into the copies — the gap to the 36 that store-direct semantics
    predict is exactly the two non-collective Badges it declines to duplicate.
- **An `expectedFile` step no longer passes when the engine cannot export (#309)** —
  `RosterRunner.ExecuteFileAssertion` opened with `catch (NotSupportedException) { return; }`, so an
  engine reporting no roster export made every byte-compare pass while comparing nothing. #326 fixed
  the *trigger* (the host wired `RosterXmlExporter` for `battlescribe-ui` only, so three of four
  engines reported "unsupported" over the protocol and every `expectedFile` assertion silently
  no-op'd) but left the swallow, which would restore the silence for the next engine, external
  adapter, or regression. An undeclared capability gap is now a **failure** naming the engine and
  both opt-outs, and opting out is the spec's job — step-level `skipEngines`, or spec-level
  `engines: {…: skip}` — exactly as `loadRoster`/`reload` already worked. No spec needed a new
  opt-out: all four engines export. Related repairs along the same path:
  - **`skipEngines` now applies to assertion steps.** The check lived inside `ExecuteAction`, so
    `skipEngines` on an `expectedState`/`expectedFile` step was silently inert — harmless while
    assertions could not trip over a capability gap, wrong now that they can, since it is the very
    declaration the new failure message asks for.
  - **`BsUiRosterEngine` implements `IRosterEngine.ExportRosterXml`** instead of exposing an
    async-only export that `ServeCommand` type-tested for. Driven in-process (any
    `new RosterRunner(engine)`, not just through `bs-engine-host`) it would otherwise have hit the
    interface default and failed every byte-compare. Its `ExportRosterXmlAsync` now throws instead of
    returning null when the agent answers without an `xml` field: null is the adapter layer's
    "unsupported" signal, so a malformed reply used to reach the runner as a capability gap — and
    silently pass. `ServeCommand`'s fork is gone, and the capability gate no longer accepts an
    async-only export as proof the host can export.
  - **The harness reports skipped steps.** `SpecResult.SkippedSteps` carries what a spec opted an
    engine out of, surfaced by `bs-spec run`, `run --all` (console, `--json`, GitHub step summary)
    and the xUnit conformance suites — so a spec that skipped half its assertions no longer reads
    exactly like one that ran them all.

  `GameDataRunner.ExecuteFileAssertion` never had the swallow (its `ExportActiveFile` call was
  unguarded, so the default throw was already recorded as a failure); it keeps that behaviour, now
  pinned by tests and with the same actionable message. It has no step-level `skipEngines` and needs
  none: all three gamedata export specs exist to byte-compare an export, so skipping the assertion
  would leave an empty spec behind.
- **NR roster export intermittently exported from the lists index instead of the editor** —
  `FrozenNrRosterConformanceTests` / `protocol/protocol-kitchen-sink` step 41 failed roughly a
  quarter of the time with `no mounted component exposes exportRos() after 15s at /app/MyLists`.
  The trailing pathname was the whole story: `exportRos()` is a method on NR's **editor page
  component** and exists nowhere else, so a 15-second hunt for it on the lists index could only
  ever end one way. The driver was not losing a mount race — it was on the wrong page, and the
  polled mount wait added in #328 could not help (measured 4/8 failures with it, 6/8 → 2/8 here).
  Cause, read out of the recorded app bundle and then confirmed at runtime: NR's editor page does
  not resolve the `:list` route param against the whole store. It calls
  `findListByKey(key, [selectedSystem.id, selectedSystem.bsid])`, which **first filters `listData`
  down to the rows owned by the currently selected game system**; a row owned by any other system
  is invisible to it, and the page then falls through `findMostRecentList(selectedSystem.id)` to
  `router.push({name:'app-MyLists'})`. So `router.push('/app/Lists/<key>')` was landing and being
  bounced straight back out. Instrumenting the store at the moment of failure showed exactly that:
  the roster's own system was the only entry in `localLibrary` and its row *was* present in
  `listData`, yet `selectedSystem` was a **previous spec's** game system (`gs-1` while the roster
  belonged to `ks-gs`), NR's own lookup returned null, and `router.afterEach` recorded the push to
  `/app/Lists/<key>` immediately followed by a redirect to `/app/MyLists`. The intermittency is
  engine reuse, not timing: a pooled browser context runs dozens of specs, `library.array` retains
  every system it ever loaded, and which stale system is selected when a given spec reaches its
  export step depends on the order `Parallel.ForEachAsync` happened to hand specs to that engine.
  The driver now re-asserts the selection to the system that owns the roster **before** pushing —
  and proves NR's own `findListByKey` resolves the key first, so the navigation is only attempted
  once it cannot bounce. After the push it confirms the app is actually on `app-Lists` with the
  expected `:list` param (re-read after a tick, since `router.push()` resolves before a page-level
  guard can redirect), and the mount wait is now bounded by the route as well as the clock: leaving
  the editor route fails immediately with the route it landed on instead of burning 15 seconds to
  report a component missing from a page that was never going to have it.
- **Lock files that nothing verified, and therefore lied** — `RestorePackagesWithLockFile` has been
  on since the start and no gate ever checked the result, so `main` shipped `packages.lock.json`
  files that disagreed with `Directory.Packages.props`: #287 bumped seven central versions and
  updated **zero** lock files, #323 bumped nine and updated the `src` locks while leaving both test
  projects' `CentralTransitive` entries on OpenTelemetry **1.16.0** / System.CommandLine **2.0.9**.
  Both merged green; four separate branches then hit a plain `dotnet restore` silently rewriting
  those files and each reverted the churn as unrelated noise. Regenerated against the central
  versions (`--force-evaluate`) — every lock is now OpenTelemetry 1.17.0 / System.CommandLine
  2.0.10 — and CI's `checks` job gained a **`dotnet restore --locked-mode`** step, so a lock file
  that disagrees with its project fails the PR that introduced it, naming the project and the
  package (NU1004). Locked mode is passed on the command line, **not** set as `RestoreLockedMode`
  in `Directory.Build.props`: a contributor adding a `PackageReference` must still be able to
  restore. Dependabot's lock updates for this repo are partial — the entries it misses are the
  `CentralTransitive` ones for packages a project reaches only through a `ProjectReference`, which
  is why the two test projects lagged while `src` did not — so an occasional bump PR will now go
  red; the fix is `dotnet restore --force-evaluate` on the branch, and that is a great deal cheaper
  than a lock file nobody can trust.
- **`Microsoft.NET.ILLink.Tasks` floated with the installed SDK** — the three `IsAotCompatible`
  projects (Cli, TestKit, Telemetry) get an *implicit* `PackageReference` to it, versioned from the
  SDK's `KnownILLinkPack` rather than from `Directory.Packages.props` (central package management
  does not manage implicit references). It is a `Direct` entry in the lock, so the lock encoded
  whichever SDK last wrote it: `main` carried **10.0.3** in the Cli lock and **10.0.10** in the
  other two, and a plain restore rewrote whichever disagreed with the local SDK — with `global.json`
  on `rollForward: latestFeature` and CI on `10.0.x`, that is every contributor on a different
  patch. Now pinned to **10.0.10** via `KnownILLinkPack` in a new `Directory.Build.targets` (it has
  to be `.targets`: the SDK defines the item *after* importing `Directory.Build.props`, so an
  `Update` there is silently ignored), making the restore a property of the repository instead of
  the machine — and making locked mode survivable on a floating CI SDK. Bumping it is a deliberate
  one-line edit; dependabot does not see the item.
- **Repo-root detection resolved to the wrong tree inside a git worktree** — four production sites
  walked up for a `.git` **directory**. In a worktree `.git` is a **file** holding a `gitdir:`
  pointer, so `Directory.Exists` was false, the walk sailed past the worktree root, and — because
  this repo's worktrees live at `.claude/worktrees/<name>` *inside* the main checkout — it landed on
  the main checkout. Every artifact path then resolved against the wrong tree: `bs-engine-host` was
  probed in the main checkout's stale `artifacts/`, so the CLI suite failed with "Could not locate
  bs-engine-host" (`EngineSpecTests.ResolveLaunch_*`, `CompareCommandTests`, `RunBatchSurfaceTests`)
  for anyone working in a worktree unless they set `BSSPEC_ENGINE_HOST` by hand. Detection now walks
  up for `BattleScribeSpec.slnx` — the marker the repo's test helpers already used. It is not merely
  worktree-safe: `.git` marks "some git checkout", so a walk starting inside a submodule
  (`.deps/wham`) or a cloned data directory (`.testdata/wh40k-9e`, `lib/nr-editor`) used to stop
  there too, at a directory with no `artifacts/` or `specs/` at all. Neither marker exists next to
  an installed `bs-spec`, so the published-layout fallbacks (env override, sibling assembly, PATH,
  current directory) are unaffected. The six hand-copied walks — `EngineHostLocator`,
  `HostSpecLoading`, `HostEngineFactory`, `Cli/SpecLoading` (dead code, deleted), `SchemaValidator`
  and `BsGameDataUiEngine` — collapse into one `BattleScribeSpec.RepoRoot` in the TestKit, which
  every other project already references; copy-paste divergence is what let this bug reach four
  sites in the first place.
- **The "frozen" NR Editor snapshot was not pinned — it tracked upstream's branch tip** —
  `testdata.json` names a commit for the `nr-editor` archive, and `setup.ps1` ignored it:
  it ran `git clone --depth 1 --branch gh-pages`, which by construction can only ever produce
  that branch's newest commit, then on mismatch printed `Write-Warning "The pinned commit may
  be outdated"` and carried on with whatever it had just downloaded. The pin was advisory.
  Measured on 2026-07-30: the pin was `74e2207` (2026-04-27) while `gh-pages` was at `6165dbb`
  (2026-07-26), so every machine and every CI job ran the `nr-editor-frozen` and
  `nr-editor-ui-frozen` suites against a third-party deployment three months newer than the
  one recorded in the repo — with nothing in the test output to say so. The `.tag` marker made
  it worse rather than better: it recorded the commit actually obtained instead of the one
  required, so it could never disagree with reality, the "[OK] Already downloaded" fast path
  never engaged while a pin lagged, and CI silently re-pulled the current tip on every run.
  `setup.ps1` now resolves the pinned **object** — `git fetch --depth 1 origin <sha>`, which
  GitHub serves (`uploadpack.allowAnySHA1InWant`) and which reaches a commit that is no longer
  a branch tip — falling back to a full-history fetch of `ref` for hosts that refuse
  fetch-by-SHA, and **failing** with re-pin instructions (including the branch's current tip)
  when the commit is genuinely gone. `ref` is now only a recovery hint, never a source of
  content. The pin is verified against `HEAD` after checkout, must be a full 40-character SHA,
  and `.tag` is written afterwards holding the **pinned** commit — so a marker hit is proof
  the pinned bytes are on disk. `core.autocrlf`/`core.eol` are forced off so the snapshot is
  the same bytes on every OS. `nr-editor` is re-pinned to `6165dbb`, the current `gh-pages`.
- **Snapshot-bump PRs did not run the suites they break** — `thorough-conformance` is gated on
  schedule / `workflow_dispatch` / `[nr-test]` / the `thorough-ci` label, so a PR editing
  `testdata.json` — which swaps out the very HAR, NR Editor snapshot and BattleScribe build the
  frozen suites replay — got only the every-push lanes, and those trim exactly those suites to
  kitchen-sink. #301 (HAR `v34.93-20260708` → `v35.12`) was green through three weeks of daily
  bot re-runs, merged, and broke the NR-UI roster driver and the store-direct NR roster export;
  bisecting the HAR tag with nothing else changed confirmed the NR client had dropped a navbar
  route and replaced every raster icon with an SVG component. `ci.yml`'s gate now turns the
  thorough lanes on for **any** PR whose diff touches `testdata.json`, bot or human: the
  exposure comes from the content change, not the author, and a maintainer hand-editing a pin
  has precisely the bot's exposure. `update-nr-snapshot.yml` additionally labels its PR
  `thorough-ci`, so the reason the deep suites ran is legible on the PR itself. The `gate` job
  was also missing from `ci-gate`'s result table — a failed gate skipped the thorough lanes and
  still aggregated green — and is now checked.
- **Both frozen-NR roster smoke steps executed ZERO tests and reported green** — the `smoke` job runs
  on every PR, so this was a hole in the checks gating all normal contributions, and it failed in two
  different ways that a single "did the filter match anything?" check does **not** cover:
  - `--filter "Engine=FrozenNrUiRoster&DisplayName~kitchen-sink"` matched **0 tests**.
    `FrozenNrUiRosterConformanceTests` is a single `[Fact] AllSpecs()`, so no test's display name
    carries a spec id and a `DisplayName` clause can never match it. VSTest printed "No test matches
    the given testcase filter", exited 0, green — right through the suite breaking on the v35.12 NR
    HAR client change, which is what the step existed to catch. The class already hardcodes
    `TargetSpecs = ["protocol/protocol-kitchen-sink"]`, so the class *is* the narrowing: the filter
    is now `Engine=FrozenNrUiRoster` (measured 1 test, and it runs).
  - `--filter "Engine=FrozenNrRoster&DisplayName~kitchen-sink"` matched **exactly 1** — and it was
    `SequentialFrozenNrRosterConformanceTests`, the `Mode=Sequential` debugging variant gated behind
    `NR_SEQUENTIAL`, which self-skips in CI. Measured: `Skipped! - Failed: 0, Passed: 0, Skipped: 1,
    Total: 1`, exit 0, green. The real suite was never selected at all. The step now filters
    `Engine=FrozenNrRoster&Mode!=Sequential` (the `nr-frozen` profile's own filter) and narrows to
    kitchen-sink from the engine side with a new `NR_FROZEN_SMOKE=1` knob on
    `FrozenNrRosterConformanceTests` — the same shape as the existing `NR_UI_SMOKE`, keeping the
    smoke lane on the pooled/parallel class the thorough lane also runs.
- **A CI test step that runs nothing can no longer pass** — every `dotnet test` step in `ci.yml` now
  goes through `scripts/dotnet-test-step.ps1`, which reads the run's TRX `<Counters>` and fails the
  step when **passed + failed == 0**. The invariant is "this step *executed* a test", not "the filter
  matched something": a non-empty selection that entirely skips is the more insidious failure and
  looks exactly like a real run. (`RunConfiguration.TreatNoTestsAsError=true` is passed too, purely
  so the empty-selection case fails with VSTest's own precise message.) It is a per-invocation
  wrapper rather than a runsettings setting because a runsettings would also bind
  `dotnet test -p:TestProfile=<x>` run against the *solution* — the form AGENTS.md documents — where
  a profile's engine filter legitimately matches nothing in `BattleScribeSpec.Cli.Tests`.
  `ConcurrencyConfigurationDriftTests.EveryCiTestStep_ExecutesAtLeastOneTest` forbids a bare
  `dotnet test` in any workflow, so a new step cannot silently opt out.
- **Per-engine declarations were inert for `-ui` engines under `bs-spec run`** — the CLI collapsed a
  UI engine to its base name before handing it to `RosterRunner` (`battlescribe-ui` → `battlescribe`),
  so step-level `skipEngines: [battlescribe-ui]` and step/state `engines: {battlescribe-ui: …}` never
  matched anything and were silently ignored. Collapsing is right for *expectations* — a UI driver
  produces what its base engine produces, and every spec relies on inheriting `engines: battlescribe:`
  — but wrong for *capabilities*, which genuinely differ between a driver and its base engine. The
  runner now carries both identities and resolves most-specific-first: a `skipEngines` entry matches
  either name, and a per-engine override prefers the concrete engine's entry and falls back to the
  base engine's. That is the same rule the batch runner already applied to spec-level `engines:`
  (which filters by the concrete name). Purely additive — every existing declaration keeps its
  current meaning — and it preserves honest failure: an action an engine cannot perform still fails
  loudly unless a spec explicitly names that engine. The xUnit conformance suites, which pass one
  full name for both roles, are unaffected.
- **`exportRosterXml` silently unsupported for 3 of 4 engines over the protocol** — `bs-engine-host`
  wired its roster-XML exporter as `e is BsUiRosterEngine ? … : null` and advertised
  `capabilities.rosterXml` from a `name is "battlescribe-ui"` match, although **all four** built-ins
  export (three implement `IRosterEngine.ExportRosterXml` directly; `BsUiRosterEngine` is merely
  async-only). Because a null exporter is the adapter's "unsupported" signal, `battlescribe`,
  `newrecruit` and `newrecruit-ui` answered `exportRosterXml` with a `ProtocolError`, which
  `JsonProtocolEngine` maps to `NotSupportedException`, which `RosterRunner.ExecuteFileAssertion`
  catches and `return`s from — so **every roster `expectedFile` byte-compare was a no-op** for those
  three engines whenever specs ran through the protocol (`bs-spec run`, hence all `--report`
  matrices and every external adapter). Nothing failed and nothing warned; the xUnit conformance
  tests construct engines in-process and bypass the protocol, which is why CI stayed green. This
  restores assertions that were already written and believed to be running — it adds no new
  capability. The exporter now falls through to the interface member for every engine and returns
  the unsupported signal **only** on a genuine `NotSupportedException`, so a real export failure
  surfaces as a protocol error instead of a skipped assertion. Same fix un-gates `--save-roster`,
  which `bs-spec run` had been disabling with a warning for every engine but `battlescribe-ui`.
- **Docs referenced a `--update-snapshots` flag that does not exist** — `bs-spec` registers only
  `run`/`compare`/`verify`/`probe`/`export-xml`/`format`/`discover`, and `BSSPEC_UPDATE_SNAPSHOTS=1`
  is the only switch (read by `RosterRunner`/`GameDataRunner`, so it works under both `bs-spec run`
  and `dotnet test`). Corrected in `docs/adapter-protocol.md`, `docs/gamedata-coverage.md`,
  `GameDataRunner`'s docstring and the "no expected file" error message, which had been telling
  people to pass a flag that would have been rejected as unrecognized.
- **NR UI roster driver vs. NR client v35** (#301) — the frozen NR-UI suite broke the moment
  `testdata.json`'s HAR tag moved from `v34.93-20260708` to `v35.12`, because the driver reached
  for UI chrome NR had changed. Two independent changes in that range: the **"Home" navbar link**
  to `/app/MySystems` was removed (setup clicked it, and timed out for 30s), and **every raster
  icon became an `<nr-icon>` SVG component**, taking `alt="list menu"`, `alt="Save unit"` and
  `alt="edit cost limits"` with it. The driver now navigates by **route** (`NewRecruitBrowser
  .PushRouteAsync`) instead of clicking a nav control, and identifies buttons by the element
  attributes that survived the icon swap — `[title=…]` (kept on `<nr-icon>`), the wrapper classes
  `.menu` / `.back`, and the menu item's own label — rather than by `<img>` alt text. `HarRecorder`
  made the same move: its `a[href*='MySystems']` hop was guarded by `IsVisibleAsync`, so it had
  silently stopped visiting the page it believed it was visiting.
- **Store-direct NR roster export raced the editor mount** — `NewRecruitRosterEngine`'s
  `.ros` capture pushed the editor route and then immediately walked the component tree for one
  exposing `exportRos()`. `router.push()` resolves when a route is *confirmed*, which is strictly
  earlier than when its component has *mounted*, so the walk could search the outgoing page and
  report — truthfully — `no mounted component exposes exportRos()`. The only thing covering the gap
  was an accident: `DismissDialogsAsync` spends ~1s waiting for a consent root the frozen HAR does
  not contain. Measured over 8 runs per snapshot with nothing else changed, the step failed 1/8 on
  `v34.93-20260708` and 3/8 on `v35.12` — a latent race the snapshot bump made frequent, not a new
  one. The walk now polls for the mounted component against a 15s deadline, and its failure message
  names `location.pathname` so a genuinely wrong page is distinguishable from a slow mount.
  (The polled wait is correct and stays, but it turned out **not** to be what made step 41 flaky —
  the `location.pathname` it started reporting is what identified the real cause; see *NR roster
  export intermittently exported from the lists index instead of the editor* above.)
- **BattleScribe gamedata cost parsing locale bug** — `BattleScribeGameDataEngine`
  parsed spec cost strings with the current culture, so on a locale using `,` as the
  decimal separator a value like `"0.5"` silently became `0`. Both numeric parse sites
  now use `NumberStyles.Float` + `InvariantCulture` to match the invariant-format protocol.
- **NR adapter `DeselectSelectionAsync`** — now uses `decrementAmount()` instead of
  `delete()`, matching BattleScribe's deselect semantics (decrement per-model count
  by 1). Previously `delete()` would completely remove the selection regardless of
  current amount, breaking collective entries with scaled counts.
- **NR adapter `getSelectionCount("root")` for number** — the adapter now reads
  selection number via `getSelectionCount("root")` which correctly multiplies through
  the parent chain. This handles collective entries (where internal `amount` stays at 1
  but displayed number should be parent-multiplied).
- **NR adapter `army.getErrors()` for group constraints** — error extraction now
  falls back to `army.getErrors()` to capture constraint errors on entry groups,
  which aren't attached to individual selection nodes.
- **Strict error assertion matching** — `from` field on error assertions is now a
  required string (not nullable). Assertion matching uses exact equality, not
  soft/substring matching.
- **Oracle `percentValue` wiring** — `JavaModelFactory.CreateConstraint` was missing
  the `percentValue` parameter, causing BS engine to treat all percent-based constraints
  as flat limits. Conditions and repeats were unaffected (they already passed it).
  The `constraint-percent-value` spec now correctly passes on both engines.
- **`condition-instance-of-ancestor`** — added `selectChildEntry` step so the child
  entry is actually selected and its ancestor condition evaluates. Was previously
  an untested stub.
- **Removed incorrect "synthetic data" comments** from 6 specs. Investigation of the
  decompiled BS Java engine revealed the real causes: instanceOf scope limitations
  (force/roster), not NR synthetic data loading.

### Changed

- **`format-specs.ps1` enhanced** — now also removes redundant `engines: {}` lines.
  The formatter keeps specs clean by removing declarations that are semantically
  identical to being omitted.
- **CI verbose test progress** — all `dotnet test` steps now include
  `--logger "console;verbosity=minimal"` alongside the existing GitHubActions logger,
  printing one line per completed test so CI output shows progress instead of silence.
- **Per-engine `expectedState` overrides** replace blunt `engines: {engineName: fail}`
  markers on 29 specs. Each spec now describes the *actual* per-engine behavior via
  `expectedState.engines.{engineName}` blocks, keeping all engines passing while
  documenting behavioral differences precisely. Includes collective specs documenting
  BS double-counting bug (`battlescribe` override on `group-default-scaling`) and NR
  single-node-increment model (`newrecruit` overrides on `is-duplicate`,
  `sibling-replication`). Only 1 real-world spec retains `newrecruit: fail`
  (wh40k-10e-space-marines-army) due to fundamental data incompatibilities that can't
  be expressed as state overrides.
- **Before/after coverage** added to 13 condition, modifier, and scope specs that
  previously only tested one side of their conditional behavior. Specs now assert
  both the triggered and non-triggered states, verifying the condition truly controls
  the modifier application.
- **Codebase reorganization** — every project now has its own subdirectory:
  - Moved root `src/BattleScribeSpec.csproj` + 8 .cs files into `src/BattleScribeSpec.Oracle/`.
  - Organized 32 flat test files into 6 subfolders: `Infrastructure/`, `Conformance/`, `Oracle/`,
    `Features/`, `Integration/`, `Regression/`.
  - Updated solution file, project references, Dockerfile paths.
- **DTO layer reduction** — eliminated 3 redundant model layers (~2,810 lines removed):
  - Deleted `SpecModels.cs` — all `*Spec` record types replaced by Protocol classes.
  - Deleted `ProtocolConverter.cs` — all conversion/mapping code eliminated.
  - Protocol setup types (`ProtocolGameSystem`, `ProtocolCatalogue`, etc.) are now the canonical model
    for YAML deserialization, JSON wire format, and engine input.
  - `EngineTypes.cs` records (`RosterState`, `ForceState`, `SelectionState`, etc.) now serve as both
    runtime state and JSON wire format (added `[JsonPropertyName]` attributes).
  - Deleted 7 Protocol state classes (`ProtocolForce`, `ProtocolSelection`, `ProtocolCost`, etc.)
    and 4 snapshot types (`RosterSnapshot`, `ForceSnapshot`, etc.).
  - `IRosterEngine.Setup()` now takes `(ProtocolGameSystem, ProtocolCatalogue[])` directly.
- Cost assertions in `SpecRunner` now match by `name` when `typeId` is not specified, allowing
  specs to use human-readable cost names (e.g., `name: "pts"`) instead of requiring UUIDs.
- `IRosterEngine.AddForceByName` signature updated to accept optional `catalogueName` parameter.
- `BattleScribeOracle` data loading switched from direct SimpleXML deserialization to DataUtils
  loader via reflection, with XML pre-processing for compatibility with modern data files.
- `BattleScribeSpec.Oracle.csproj`: `DataUtils` IKVM reference now includes `BattleScribeEngine.jar`
  dependency; added `CommonsIo` IKVM reference.
- **BREAKING:** `RosterState.ValidationErrors` is now `IReadOnlyList<ValidationErrorState>` instead of `IReadOnlyList<string>`.
- **BREAKING:** `IRosterEngine.GetValidationErrors()` returns `IReadOnlyList<ValidationErrorState>`.
- **BREAKING:** Protocol `errors` response now returns structured objects instead of plain strings.
- Oracle error extraction walks the roster tree per-element (mirrors BattleScribe's `rosterManager`).
- Updated `adapter-protocol.md` documentation with structured error format and cost limit convention.

### Removed

- **BREAKING: roster step field `path`** — a decoy that was registered nearly everywhere but usable
  nowhere. It existed on `StepDef`, in `SpecValidator`'s `ActionOnlyFields` / `GetSetFields` /
  `GetFieldValue`, in `StepDef.ForEngine`'s per-engine copy list, in the CLI timeline's step
  parameters, and in `docs/spec-schema.json` — but it had **no entry in any action's
  `ActionParams`**, so the "action 'x' does not accept 'path'" check rejected it on every action.
  No spec ever set it. It looked like the natural field for a load-from-file action, but roster
  `loadRoster` deliberately takes an inline `content` payload instead (mirroring how gamedata's
  `openFile` resolves a side-file by convention from the step `id`). With
  `additionalProperties: false` on the schema's step object, a spec using `path:` is now a hard
  schema error — which is the intent.
- **Dead code cleanup** (~800 lines of C# + 3,170 lines of debug JSON):
  - 4 `Debug_Probe*` exploratory methods from `NrIntegrationTests.cs` (617 lines).
  - 7 unused diagnostic methods from `BattleScribeOracle.cs` (185 lines).
  - `docs/nr-store-dump.json` debug artifact (insights already in `nr-store-mapping.md`).
- **BREAKING:** `IRosterEngine.HasValidationErrors()` — use `GetValidationErrors().Count > 0` instead.
- **BREAKING:** Legacy spec YAML assertion fields removed from the loader model:
  `hasValidationErrors`, `noValidationErrors`, `validationErrors`, `validationErrorCount`,
  `assert`, `expected`. Specs must use the new `errors` array format with `on`/`from` syntax.
  SpecStructureTests now rejects any YAML file still using these fields.
