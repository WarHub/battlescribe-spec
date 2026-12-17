<#
.SYNOPSIS
    Sets up external dependencies needed for the full test suite.

.DESCRIPTION
    Initializes git submodules (wham — build dependency at .deps/wham).

    Downloads external test data into .testdata/ and other configured locations:
    - Artifacts pinned in testdata.json (e.g., newrecruit-har — frozen HAR snapshot,
      nr-editor — the saved NR Editor deployment, battlescribe-app — extracted to lib/battlescribe)

    A release entry may pin the asset it downloads ("assetSha256": asset name to sha256), and the
    asset must match before it is extracted; "sha256" pins files as they are on disk afterwards.

    testdata.json entries with "type": "archive" (none today) are checked out at the
    EXACT pinned commit, not at the tip of "ref" — that field only names the branch used to
    recover the commit if the host refuses fetch-by-SHA. If the pinned commit cannot be
    obtained, setup fails and tells you to re-pin; it never falls back to the branch tip.

    Installs Playwright browsers needed for New Recruit adapter tests.

    Test data is downloaded/cloned into .testdata/<key>/ unless testdata.json overrides
    the destination path.
    Already-present items are skipped.

    Requires the GitHub CLI (gh) for test data downloads (not with -LinkFrom).
    Requires the .NET SDK (dotnet) for Playwright browser installation.

.PARAMETER Force
    Re-download test data and re-install Playwright browsers even if already present.
    With -LinkFrom, re-link instead of re-downloading.

.PARAMETER SkipPlaywright
    Skip Playwright browser installation.

.PARAMETER SkipJavaAgent
    Skip Liberica JDK download and bs-ui-java-agent.jar build.
    Set automatically when running in CI (CI=true env var).

.PARAMETER SkipWh40k
    Do not look for the wh40k-9e real-world test data at all. There is nothing left to clone: it
    came from BSData/wh40k-9e, and the BSData organisation was deleted on 2026-11-13. Without the
    switch a copy already in .testdata/wh40k-9e is kept and reported; otherwise the tests that read
    it skip with a reason (WH40K_DATA_DIR points them at a directory you provide).

.PARAMETER SkipNrEditor
    Do not provide the frozen NR Editor snapshot (testdata.json's "nr-editor" entry), for a run
    that drives no NR Editor lane. The snapshot is the web app inside the editor's desktop release
    (the editor ships only as a desktop app now, and carries no licence), mirrored as a release asset
    of the PRIVATE WarHub/nr-editor-archive by scripts/nr-editor-mirror.mjs, so only an account that
    can read that repository can download it: any other passes this switch, and the NR Editor lanes
    then report that the snapshot is missing.

.PARAMETER SkipDataSources
    Do not fetch the data sources the roster specs name (`setup.dataSource: "github:Org/Repo@Ref"`), for
    a run that drives none of those specs. Without the switch each one is fetched into the cache the
    tests read (.testdata/datasource-cache/github/Org/Repo/Ref, or BSSPEC_DATASOURCE_CACHE_DIR) with
    your gh login, so no test step clones anything or needs a credential. The real-world specs read
    WarHub/wh40k-10e, a private copy of BSData/wh40k-10e (the BSData organisation was deleted on
    2026-11-13): an account that cannot read it gets a [SKIP] here, and those specs skip with the same
    explanation. Under CI (CI=true) a source that cannot be fetched fails setup instead.

.PARAMETER LinkFrom
    Take what this script downloads — the test data, the BattleScribe app, ASM and the Liberica
    JDK — from another checkout it has already set up, as hard links: a new worktree is ready in
    seconds, with no GitHub token. Each item must pass the check that lets one already on disk
    stand without a download, against THIS checkout's pins; one the other checkout lacks or holds
    at another pin is refused. The submodule, the Java builds and Playwright run as usual. Both
    checkouts must be on one volume, and the links share their bytes: write nothing into lib/ or
    .testdata/, and run ./setup.ps1 without -LinkFrom to replace them with downloads of your own.

.EXAMPLE
    ./setup.ps1

.EXAMPLE
    ./setup.ps1 -Force

.EXAMPLE
    ./setup.ps1 -SkipPlaywright

.EXAMPLE
    ./setup.ps1 -SkipJavaAgent

.EXAMPLE
    ./setup.ps1 -LinkFrom ../../..

    In a worktree under .claude/worktrees/: link what the main checkout downloaded.
#>
param(
    [switch]$Force,
    [switch]$SkipPlaywright,
    [switch]$SkipJavaAgent,
    [switch]$SkipWh40k,
    [switch]$SkipNrEditor,
    [switch]$SkipDataSources,
    [string]$LinkFrom
)

$ErrorActionPreference = 'Stop'

$repoRoot = $PSScriptRoot

if ($LinkFrom) {
    $LinkFrom = (Resolve-Path $LinkFrom).Path
    if ($LinkFrom.TrimEnd('\', '/') -eq $repoRoot.TrimEnd('\', '/')) { throw "-LinkFrom names this checkout itself" }
}

# Locate a JDK home under $root, tolerating the three extraction layouts we produce:
#   - bin directly under $root            (Linux: tar --strip-components=1)
#   - <subdir>/bin                        (Windows: zip)
#   - <subdir>/Contents/Home/bin          (macOS: zip, .jdk app bundle)
function Resolve-JdkHome {
    param([string]$root)
    if (Test-Path (Join-Path $root 'bin')) { return $root }
    foreach ($dir in (Get-ChildItem $root -Directory -ErrorAction SilentlyContinue)) {
        if (Test-Path (Join-Path $dir.FullName 'bin')) { return $dir.FullName }
        $macHome = Join-Path $dir.FullName 'Contents/Home'
        if (Test-Path (Join-Path $macHome 'bin')) { return $macHome }
    }
    return $null
}

# Materialize $Repo at exactly $Commit under $Destination.
#
# A pin is a CONTRACT, not a hint. The suites that consume these archives are advertised as
# frozen, and a fixture that quietly follows a third party's branch tip is not frozen — it is a
# test against whatever someone else published last night, and the substitution is invisible in
# the results. So this resolves the pinned OBJECT and never the branch, and it throws when it
# cannot: a hard error at setup time is strictly better than a green suite that proves nothing.
function Install-PinnedArchive {
    param(
        [Parameter(Mandatory)][string]$Repo,
        [Parameter(Mandatory)][string]$Commit,
        [Parameter(Mandatory)][string]$Destination,
        [string]$Ref
    )

    $remote = "https://github.com/$Repo.git"
    $refLabel = if ($Ref) { $Ref } else { 'the default branch' }
    $short = $Commit.Substring(0, 12)

    New-Item -ItemType Directory -Path $Destination -Force | Out-Null

    # core.autocrlf/core.eol are pinned off: this is a byte-for-byte snapshot served to a
    # browser, and it must be the same bytes on Windows, Linux and macOS.
    $git = @('-C', $Destination, '-c', 'init.defaultBranch=main', '-c', 'core.autocrlf=false', '-c', 'core.eol=lf')

    git @git init --quiet
    if ($LASTEXITCODE -ne 0) { throw "Failed to initialize a git repository at $Destination" }
    git @git remote add origin $remote
    if ($LASTEXITCODE -ne 0) { throw "Failed to add remote $remote" }

    # Preferred: ask for the object by SHA. GitHub serves fetch-by-SHA
    # (uploadpack.allowAnySHA1InWant), so one shallow fetch lands the pinned commit even after
    # it has stopped being the branch tip — which `clone --depth 1 --branch <ref>` can never do,
    # because a depth-1 clone of a branch only ever contains that branch's newest commit.
    Write-Host "  Fetching $Repo @ $short..." -ForegroundColor Yellow
    $shaLog = (git @git fetch --depth 1 --no-tags origin $Commit 2>&1) -join [Environment]::NewLine
    $refLog = $null

    # `not our ref` is the server saying the object is not in the repository at all — a full
    # history fetch cannot conjure it either, so skip straight to the re-pin error instead of
    # dragging down every commit on $Ref first. Any OTHER failure (a host that refuses
    # unadvertised objects, a network blip) still gets the fallback: keying on the message
    # costs us a slow path if git ever rewords it, never a wrong answer.
    if ($LASTEXITCODE -ne 0 -and $shaLog -notmatch 'not our ref') {
        # The full history of $Ref still contains the pin whenever it is an ancestor of the tip.
        Write-Host "  Fetch-by-SHA did not succeed — retrying with the full history of $refLabel..." -ForegroundColor Yellow
        $fetchArgs = @('fetch', '--no-tags', 'origin')
        if ($Ref) { $fetchArgs += $Ref }
        $refLog = (git @git @fetchArgs 2>&1) -join [Environment]::NewLine
    }

    # One checkout covers both paths: after the SHA fetch the object is present outright, and
    # after the history fetch it is present iff the pin is reachable from $Ref. Either way this
    # is where an unobtainable pin becomes a hard failure.
    git @git checkout --quiet --detach $Commit 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) {
        $indent = { param($t) ($t -split "`r?`n" | ForEach-Object { "      $($_.TrimEnd())" }) -join [Environment]::NewLine }
        $tried = @("  - fetch by SHA (--depth 1 origin $short)", (& $indent $shaLog))
        $tried += if ($refLog) {
            @("  - full history of $refLabel", (& $indent $refLog))
        } else {
            "  - full history of ${refLabel}: skipped, the server reports the object is not in this repository"
        }

        $tip = (git ls-remote $remote ($Ref ? "refs/heads/$Ref" : 'HEAD') 2>&1) -split '\s+' | Select-Object -First 1
        if ($tip -match '^[0-9a-f]{40}$') { $tried += "", "  $refLabel is currently at $tip" }

        throw @"
Could not obtain the pinned commit $Commit of $Repo.

$($tried -join [Environment]::NewLine)

The pin is unreachable upstream — most likely $refLabel was force-pushed and the commit was
garbage-collected. setup.ps1 will NOT substitute the branch tip: a frozen fixture that tracks
someone else's HEAD is not frozen, and nothing downstream can tell the difference.

Re-pin it:
  1. pick a commit from https://github.com/$Repo/commits/$Ref
  2. update "commit" for this entry in testdata.json
  3. re-run ./setup.ps1
"@
    }

    $actual = "$(git @git rev-parse HEAD)".Trim()
    if ($LASTEXITCODE -ne 0 -or $actual -ne $Commit) {
        throw "Checked out $Commit of $Repo but HEAD is $actual — refusing to treat this as the pinned snapshot"
    }

    # Only the static files are needed; drop the object store.
    $gitDir = Join-Path $Destination '.git'
    if (Test-Path $gitDir) { Remove-Item $gitDir -Recurse -Force }
}

# Checks the SHA-256 content pins an entry declares, and returns the first mismatch as a sentence
# or $null when every declared file matches.
#
# A release tag is a label the publisher can move, and the marker beside a fixture records the tag
# that was ASKED for, not the bytes that arrived — so a fixture edited in place, half-downloaded, or
# served from a re-cut release passes a tag check and replays as if it were the pin. A hash is the
# only part of this that the fixture itself has to satisfy.
#
# Archive entries need none: a commit SHA already is a content hash, and Install-PinnedArchive
# refuses any checkout that is not at it. A content pin covers exactly the files it names.
function Get-ContentPinMismatch {
    param(
        [Parameter(Mandatory)]$Sha256,
        [Parameter(Mandatory)][string]$Destination
    )

    foreach ($file in $Sha256.PSObject.Properties.Name) {
        $path = Join-Path $Destination $file
        if (-not (Test-Path $path)) { return "'$file' is missing" }

        $expected = "$($Sha256.$file)".Trim()
        $actual = (Get-FileHash $path -Algorithm SHA256).Hash
        if ($actual -ne $expected.ToUpperInvariant()) {
            return "'$file' is sha256 $($actual.ToLowerInvariant()), the pin is $expected"
        }
    }

    return $null
}

# Why $Destination does not hold $Pin, as a sentence, or $null when it does: its .tag marker names
# the pin and every content pin matches. The check TestDataPinDriftTests applies to a working copy,
# and the one that decides whether a download is already present.
function Get-PinMismatch {
    param(
        [Parameter(Mandatory)][string]$Pin,
        $Sha256,
        [Parameter(Mandatory)][string]$Destination
    )

    $marker = Join-Path $Destination '.tag'
    if (-not (Test-Path $marker)) { return "'$Destination' has no .tag marker" }
    $actual = "$(Get-Content $marker -Raw)".Trim()
    if ($actual -cne $Pin) { return "'$Destination' holds '$actual', the pin is '$Pin'" }
    if ($Sha256) { return Get-ContentPinMismatch $Sha256 $Destination }
    return $null
}

# -LinkFrom: provide $Destination from the same place in the provisioned checkout, once $Mismatch —
# the check that decides whether a download of it is already present — passes there. Never
# downloads: a fixture the source lacks or holds at another pin is a refusal, because linking it
# would replay a snapshot this checkout does not pin (the fixture lookups stop at the checkout's own
# root, so nothing else would notice).
#
# Hard links, file by file, rather than one junction per directory: `git worktree remove` follows a
# junction and empties the directory it points to, while deleting a hard link deletes only its name.
function Install-FromLinkSource {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Destination,
        [Parameter(Mandatory)][scriptblock]$Mismatch,
        [string]$SkipWith
    )

    $source = Join-Path $LinkFrom ([IO.Path]::GetRelativePath($repoRoot, $Destination))
    $why = if (Test-Path $source) { & $Mismatch $source } else { "'$source' does not exist" }
    if ($why) {
        throw "[$Name] refusing to link from ${LinkFrom}: $why. Link from a checkout provisioned at " +
            "this checkout's pin, or run ./setup.ps1 without -LinkFrom to download it" +
            $(if ($SkipWith) { ", or pass $SkipWith to do without it." } else { "." })
    }

    if (Test-Path $Destination) { Remove-Item $Destination -Recurse -Force }
    try {
        New-Item -ItemType Directory -Path $Destination -Force | Out-Null
        foreach ($item in Get-ChildItem $source -Recurse -Force) {
            $path = Join-Path $Destination ([IO.Path]::GetRelativePath($source, $item.FullName))
            if ($item.PSIsContainer) { New-Item -ItemType Directory -Path $path -Force | Out-Null }
            else { New-Item -ItemType HardLink -Path $path -Target $item.FullName | Out-Null }
        }
    } catch {
        Remove-Item $Destination -Recurse -Force -ErrorAction SilentlyContinue   # a partial copy may already carry a valid .tag
        throw "[$Name] could not hard-link $source into ${Destination} (both checkouts must be on one volume): $_"
    }
    Write-Host "  [OK] Linked from $source" -ForegroundColor Green
}

# Fetch $Org/$Repo at $Ref into $Destination with the gh login, and return $null, or why it could not
# as one line. Into a sibling first, so a failed fetch leaves whatever $Destination held as it was.
#
# `gh repo clone` hands git the credential for this one command (a credential helper on its command
# line), so it never appears in a URL, a git config or the log; the checkout's .git is dropped anyway,
# which takes the remote with it. Prompts are off: an account without access must fail here with a
# reason, not wait at a credential prompt nobody in CI can answer. core.autocrlf is off so the files
# are the tag's bytes on every OS.
function Save-DataSource {
    param(
        [Parameter(Mandatory)][string]$Org,
        [Parameter(Mandatory)][string]$Repo,
        [Parameter(Mandatory)][string]$Ref,
        [Parameter(Mandatory)][string]$Destination
    )

    $partial = "$Destination.partial"
    if (Test-Path $partial) { Remove-Item $partial -Recurse -Force }
    New-Item -ItemType Directory -Path (Split-Path $partial -Parent) -Force | Out-Null

    $prompts = @{ GIT_TERMINAL_PROMPT = $env:GIT_TERMINAL_PROMPT; GCM_INTERACTIVE = $env:GCM_INTERACTIVE }
    $env:GIT_TERMINAL_PROMPT = '0'
    $env:GCM_INTERACTIVE = 'never'
    try {
        $log = (gh repo clone "$Org/$Repo" $partial -- --depth 1 --branch $Ref --quiet --config core.autocrlf=false 2>&1) -join "`n"
        $failed = $LASTEXITCODE -ne 0
    } catch {
        $log = "$_"
        $failed = $true
    } finally {
        foreach ($name in $prompts.Keys) {
            if ($null -eq $prompts[$name]) { Remove-Item "env:$name" -ErrorAction SilentlyContinue }
            else { Set-Item "env:$name" $prompts[$name] }
        }
    }

    if ($failed) {
        if (Test-Path $partial) { Remove-Item $partial -Recurse -Force }
        $lines = @($log -split "`r?`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ })
        $reason = @($lines | Where-Object { $_ -match '^(fatal|error|GraphQL|HTTP|remote):' }) + $lines | Select-Object -First 1
        return $(if ($reason) { $reason } else { 'gh repo clone failed' })
    }

    $commit = "$(git -C $partial rev-parse HEAD)".Trim()
    Remove-Item (Join-Path $partial '.git') -Recurse -Force
    # Written last, as for the testdata.json fixtures: the marker says the pinned ref is on disk.
    $Ref | Out-File -FilePath (Join-Path $partial '.tag') -NoNewline -Encoding utf8
    if (Test-Path $Destination) { Remove-Item $Destination -Recurse -Force }
    Move-Item $partial $Destination
    Write-Host "  [OK] Fetched to $Destination ($($commit.Substring(0, [Math]::Min(12, $commit.Length))))" -ForegroundColor Green
    return $null
}

Write-Host "Setting up battlescribe-spec dependencies..." -ForegroundColor Cyan
Write-Host "  Repo root: $repoRoot"
Write-Host ""

# --- Git submodules ---

Write-Host "Initializing git submodules (wham)..." -ForegroundColor Cyan
git -C $repoRoot submodule update --init --recursive
if ($LASTEXITCODE -ne 0) { throw "Failed to initialize git submodules" }
Write-Host "[OK] Git submodules initialized" -ForegroundColor Green

# --- Test data ---

$configPath = Join-Path $repoRoot 'testdata.json'
$testdataDir = Join-Path $repoRoot '.testdata'

# wh40k-9e — real-world test data, no longer downloadable.
#
# It was a shallow clone of BSData/wh40k-9e at v9.8.0. The BSData organisation was deleted on
# 2026-11-13, so that clone can never succeed again, and it failed every setup that did not pass
# -SkipWh40k (the nightly snapshot workflow among them). The tests that read the data
# (RealWorldDataTests, RealWorldBattleScribeTests, ComplexRealWorldRosterTests) skip with a reason
# when it is absent, and WH40K_DATA_DIR still points them at a directory you provide. A copy already
# here is kept as it is, under -Force too: nothing could download it again.
$wh40kTag = 'v9.8.0'
$wh40kDir = Join-Path $testdataDir 'wh40k-9e'
$wh40kMismatch = { param($dir) Get-PinMismatch $wh40kTag $null $dir }

if ($SkipWh40k) {
    Write-Host "[SKIP] wh40k-9e (-SkipWh40k)" -ForegroundColor DarkGray
} elseif (-not (& $wh40kMismatch $wh40kDir)) {
    Write-Host "[OK] wh40k-9e present ($wh40kTag)" -ForegroundColor Green
} elseif ($LinkFrom -and (Test-Path (Join-Path $LinkFrom '.testdata/wh40k-9e'))) {
    Install-FromLinkSource 'wh40k-9e' $wh40kDir $wh40kMismatch -SkipWith '-SkipWh40k'
} else {
    Write-Host "[SKIP] wh40k-9e: BSData/wh40k-9e can no longer be cloned (the BSData organisation was deleted on 2026-11-13)." -ForegroundColor DarkGray
    Write-Host "       The real-world tests that read it skip; WH40K_DATA_DIR points them at a directory you provide." -ForegroundColor DarkGray
}

# Spec data sources — the `github:Org/Repo@Ref` repositories roster specs name as setup.dataSource.
#
# Fetched here, into the cache DataSourceResolver reads, so that no test step clones anything or holds a
# credential: in CI only this step has the token. The real-world specs read WarHub/wh40k-10e, a PRIVATE
# copy of BSData/wh40k-10e at the same tag (the BSData organisation was deleted on 2026-11-13). Without
# read access to a source, a contributor gets a [SKIP] here, and the specs that name it skip saying why
# (DataSourcePolicy) — as the wh40k-9e tests do without their data. Under CI both are failures: its
# token can read every source the specs name, so a copy missing there is a broken setup, never a skip.
# A copy put at the destination by hand (no .tag marker) is used as it is when it cannot be fetched.
$dataSourceCache = if ($env:BSSPEC_DATASOURCE_CACHE_DIR) { $env:BSSPEC_DATASOURCE_CACHE_DIR } else { Join-Path $testdataDir 'datasource-cache' }
$dataSources = @(Get-ChildItem (Join-Path $repoRoot 'specs') -Recurse -File -Filter '*.yaml' |
    Select-String -Pattern '^\s*dataSource:\s*["'']?github:([\w.-]+)/([\w.-]+)@([^"''\s#]+)["'']?\s*(#.*)?$' |
    ForEach-Object { [pscustomobject]@{ Org = $_.Matches[0].Groups[1].Value; Repo = $_.Matches[0].Groups[2].Value; Ref = $_.Matches[0].Groups[3].Value } } |
    Sort-Object Org, Repo, Ref -Unique)

if ($SkipDataSources) {
    Write-Host "[SKIP] spec data sources (-SkipDataSources)" -ForegroundColor DarkGray
} else {
    foreach ($ds in $dataSources) {
        $dsName = "github:$($ds.Org)/$($ds.Repo)@$($ds.Ref)"
        $dsRef = $ds.Ref
        $dsDest = Join-Path $dataSourceCache 'github' $ds.Org $ds.Repo $ds.Ref
        $dsMismatch = { param($dir) Get-PinMismatch $dsRef $null $dir }
        Write-Host "[$dsName] data source" -ForegroundColor Cyan

        if (-not $Force -and -not (& $dsMismatch $dsDest)) {
            Write-Host "  [OK] Already fetched ($dsRef)" -ForegroundColor Green
            continue
        }

        $why = if ($LinkFrom) {
            # Like every other -LinkFrom item: linked when the other checkout has it, never downloaded.
            $dsLinkSource = Join-Path $LinkFrom ([IO.Path]::GetRelativePath($repoRoot, $dsDest))
            if (-not $env:BSSPEC_DATASOURCE_CACHE_DIR -and (Test-Path $dsLinkSource)) {
                Install-FromLinkSource $dsName $dsDest $dsMismatch -SkipWith '-SkipDataSources'
                $null
            } else {
                "-LinkFrom never downloads, and $LinkFrom has no copy to link"
            }
        } elseif ($ds.Org -eq 'BSData') {
            # Never fetched (-eq ignores case): the organisation was deleted on 2026-11-13, and anyone may
            # register its name again from about 2027-02-11, so a clone could fetch the new owner's data.
            # DataSourceResolver refuses it too; a copy put at the destination by hand is still used.
            "the BSData organisation on GitHub was deleted on 2026-11-13 and its name can be registered by anyone, so it is never fetched"
        } else {
            Save-DataSource -Org $ds.Org -Repo $ds.Repo -Ref $ds.Ref -Destination $dsDest
        }
        if (-not $why) { continue }

        $retired = $ds.Org -eq 'BSData'
        if ($env:CI -eq 'true') {
            $remedy = if ($retired) { 'Name a source you trust in those specs instead' } else {
                "Give the setup action's token read access to $($ds.Org)/$($ds.Repo) (its ``repositories`` in .github/actions/setup/action.yml)"
            }
            throw "[$dsName] could not be fetched: $why. Under CI (CI=true) every data source the specs name " +
                "must be fetched here — the specs that name it would otherwise fail. $remedy, " +
                "or pass -SkipDataSources in a job that runs none of those specs."
        }
        $handPlaced = (Test-Path $dsDest) -and @(Get-ChildItem $dsDest -Force | Where-Object Name -ne '.git').Count -gt 0
        if ($handPlaced) {
            Write-Host "  [OK] Could not fetch it ($why); the copy already at $dsDest is used as it is." -ForegroundColor Yellow
            continue
        }
        Write-Host "[SKIP] $dsName could not be fetched: $why" -ForegroundColor DarkGray
        if ($retired) {
            Write-Host "       The specs that read it skip, saying so; a copy of its tree you trust at $dsDest is used as it is." -ForegroundColor DarkGray
        } else {
            Write-Host "       If $($ds.Org)/$($ds.Repo) is private, only an account with read access to it can fetch it:" -ForegroundColor DarkGray
            Write-Host "       log gh in with one (gh auth login) and run ./setup.ps1 again. Until then the specs that" -ForegroundColor DarkGray
            Write-Host "       read it skip, saying so; a copy of its tree at $dsDest is used as it is." -ForegroundColor DarkGray
        }
    }
}

if (Test-Path $configPath) {
    Write-Host ""
    Write-Host "Downloading test data from testdata.json..." -ForegroundColor Cyan

    $config = Get-Content $configPath -Raw | ConvertFrom-Json

    foreach ($key in $config.PSObject.Properties.Name) {
        if ($SkipNrEditor -and $key -eq 'nr-editor') {
            Write-Host "[SKIP] nr-editor (-SkipNrEditor)" -ForegroundColor DarkGray
            continue
        }
        $entry = $config.$key
        $repo = $entry.repo
        $destDir = if ($entry.PSObject.Properties['path']) {
            Join-Path $repoRoot $entry.path
        } else {
            Join-Path $testdataDir $key
        }

        $entryType = if ($entry.PSObject.Properties['type']) { $entry.type } else { 'release' }

        switch ($entryType) {
            'release' {
                $tag = $entry.tag
                $pattern = if ($entry.PSObject.Properties['pattern']) { $entry.pattern } else { $null }
                Write-Host "[$key] release: $repo @ $tag" -ForegroundColor Cyan

                $contentPins = if ($entry.PSObject.Properties['sha256']) { $entry.sha256 } else { $null }
                $assetPins = if ($entry.PSObject.Properties['assetSha256']) { $entry.assetSha256 } else { $null }
                $pinMismatch = { param($dir) Get-PinMismatch $tag $contentPins $dir }

                $tagMarker = Join-Path $destDir '.tag'
                $mismatch = & $pinMismatch $destDir
                if (-not $Force -and -not $mismatch) {
                    Write-Host "  [OK] Already downloaded ($tag)" -ForegroundColor Green
                    continue
                }
                if ($LinkFrom) {
                    Install-FromLinkSource $key $destDir $pinMismatch
                    continue
                }
                if (-not $Force -and (Test-Path $destDir)) {
                    # The checkout holds something other than the pin — a marker that claims it over
                    # bytes that say otherwise, or another pin. Re-download rather than trust either.
                    Write-Warning "[$key] $mismatch — re-downloading."
                }

                if (Test-Path $destDir) { Remove-Item $destDir -Recurse -Force }
                New-Item -ItemType Directory -Path $destDir -Force | Out-Null

                Write-Host "  Downloading release $tag from $repo..." -ForegroundColor Yellow
                $dlArgs = @('release', 'download', $tag, '-R', $repo, '-D', $destDir)
                if ($pattern) { $dlArgs += @('--pattern', $pattern) }
                gh @dlArgs
                if ($LASTEXITCODE -ne 0) {
                    $hint = if ($key -eq 'nr-editor') { ', or pass -SkipNrEditor for a run without the NR Editor lanes' } else { '' }
                    throw "Failed to download release $tag from $repo. If $repo is private, only an account that " +
                        "can read it can download it: log gh in with one (gh auth login)$hint."
                }

                # The asset as downloaded, before anything is extracted from it: once it is unpacked and
                # deleted, only the files a "sha256" pin names are left to check.
                if ($assetPins) {
                    $mismatch = Get-ContentPinMismatch $assetPins $destDir
                    if ($mismatch) {
                        throw "[$key] release $tag of $repo does not match its asset pin: $mismatch. " +
                            "Refusing to extract it: either the asset was replaced under the same tag, or " +
                            "the download is damaged. Fix the pin in testdata.json (both 'tag' and " +
                            "'assetSha256') rather than the fixture."
                    }
                }

                # Extract ZIP archives and remove the archive file
                $zipFiles = Get-ChildItem -Path $destDir -Filter '*.zip'
                foreach ($zip in $zipFiles) {
                    Write-Host "  Extracting $($zip.Name)..." -ForegroundColor Yellow
                    if ($IsLinux -or $IsMacOS) {
                        # Use system unzip to preserve execute permissions
                        & unzip -q $zip.FullName -d $destDir
                        if ($LASTEXITCODE -ne 0) { throw "Failed to extract $($zip.Name)" }
                    } else {
                        Expand-Archive -Path $zip.FullName -DestinationPath $destDir -Force
                    }
                    Remove-Item $zip.FullName -Force
                }

                if ($contentPins) {
                    $mismatch = Get-ContentPinMismatch $contentPins $destDir
                    if ($mismatch) {
                        throw "[$key] release $tag of $repo does not match its content pin: $mismatch. " +
                            "Refusing to write the marker: either the release was re-cut under the same " +
                            "tag, or the download is damaged. Fix the pin in testdata.json (both 'tag' " +
                            "and 'sha256') rather than the fixture."
                    }
                }

                # Written last, and only after both the tag and the declared bytes are accounted for:
                # the marker is an assertion that the pin is on disk, not a log of what was fetched.
                $tag | Out-File -FilePath $tagMarker -NoNewline -Encoding utf8
                Write-Host "  [OK] Downloaded to $destDir" -ForegroundColor Green
            }
            'archive' {
                $commit = $entry.commit
                $ref = if ($entry.PSObject.Properties['ref']) { $entry.ref } else { $null }
                # Fetch-by-SHA needs a full SHA over the wire, and only a full SHA can be
                # compared exactly against the resulting HEAD. Reject anything else up front
                # rather than discovering it as a mismatch after the download.
                if ($commit -notmatch '^[0-9a-f]{40}$') {
                    throw "[$key] testdata.json pins commit '$commit' — an archive pin must be a full 40-character lowercase commit SHA"
                }
                Write-Host "[$key] archive: $repo @ $($commit.Substring(0, 12))" -ForegroundColor Cyan

                # The marker holds the PINNED commit, and it is written only after the checkout
                # has been verified to be at it — so a marker hit is proof that the pinned bytes
                # are on disk. It used to hold whatever had actually been cloned, i.e. a log of
                # what happened rather than an assertion of what was required; combined with a
                # warn-and-continue on mismatch, that is how a fixture documented as frozen came
                # to serve the upstream branch tip on every machine and every CI run.
                $tagMarker = Join-Path $destDir '.tag'
                $pinMismatch = { param($dir) Get-PinMismatch $commit $null $dir }
                if (-not $Force -and -not (& $pinMismatch $destDir)) {
                    Write-Host "  [OK] Already downloaded ($($commit.Substring(0, 12)))" -ForegroundColor Green
                    continue
                }
                if ($LinkFrom) {
                    Install-FromLinkSource $key $destDir $pinMismatch
                    continue
                }

                if (Test-Path $destDir) { Remove-Item $destDir -Recurse -Force }
                Install-PinnedArchive -Repo $repo -Commit $commit -Ref $ref -Destination $destDir

                $commit | Out-File -FilePath $tagMarker -NoNewline -Encoding utf8
                Write-Host "  [OK] Downloaded to $destDir" -ForegroundColor Green
            }
            default {
                Write-Warning "[$key] Unknown type '$entryType' — skipping"
            }
        }
    }
}

# --- ASM (vendored) ---
# Pinned by version and SHA-256, mirroring the download-then-verify contract the rest of this script
# uses for frozen fixtures: a bad or substituted download is a hard failure, never a silent build
# against unexpected bytecode. Vendored BEFORE anything that consumes it: the bs-ui-java-agent build
# below shades ASM into the agent jar, and the bs-engine-patch build after that compiles against it
# (both serve the engine-jar patch of issue #401 -- see src/bs-engine-patch). Not gated by
# -SkipJavaAgent: the offline lanes that skip the agent still build the .NET engine, whose patch
# step needs ASM.

Write-Host ""
Write-Host "Vendoring ASM..." -ForegroundColor Cyan

$asmVersion = '9.7'
$asmSha256 = 'ADF46D5E34940BDF148ECDD26A9EE8EEA94496A72034FF7141066B3EEA5C4E9D'
$asmDir = Join-Path $repoRoot 'lib/asm'
$asmJar = Join-Path $asmDir "asm-$asmVersion.jar"
$asmPath = "org/ow2/asm/asm/$asmVersion/asm-$asmVersion.jar"
# Maven Central answers shared CI addresses with 429 at times, so Google's mirror of it is the second
# source. The hash above decides what is accepted, whichever of them served it.
$asmUrls = @(
    "https://repo1.maven.org/maven2/$asmPath"
    "https://maven-central.storage-download.googleapis.com/maven2/$asmPath"
)

$asmMismatch = { param($dir) Get-ContentPinMismatch ([pscustomobject]@{ "asm-$asmVersion.jar" = $asmSha256 }) $dir }
if (-not $Force -and -not (& $asmMismatch $asmDir)) {
    Write-Host "  [OK] ASM $asmVersion already vendored" -ForegroundColor Green
} elseif ($LinkFrom) {
    Install-FromLinkSource 'asm' $asmDir $asmMismatch
} else {
    if (Test-Path $asmDir) { Remove-Item $asmDir -Recurse -Force }
    New-Item -ItemType Directory -Path $asmDir -Force | Out-Null
    Write-Host "  Downloading asm-$asmVersion.jar..." -ForegroundColor Yellow
    $ProgressPreference = 'SilentlyContinue'
    $asmErrors = @()
    foreach ($asmUrl in $asmUrls) {
        try {
            Invoke-WebRequest -Uri $asmUrl -OutFile $asmJar -UseBasicParsing -MaximumRetryCount 2 -RetryIntervalSec 5
            break
        } catch {
            $asmErrors += "${asmUrl}: $($_.Exception.Message)"
            Write-Host "  $($asmErrors[-1])" -ForegroundColor Yellow
        }
    }
    $ProgressPreference = 'Continue'
    if ($asmErrors.Count -eq $asmUrls.Count) {
        throw "ASM $asmVersion could not be downloaded:`n  $($asmErrors -join "`n  ")"
    }
    $actual = (Get-FileHash $asmJar -Algorithm SHA256).Hash
    if ($actual -ne $asmSha256) {
        Remove-Item $asmJar -Force
        throw "ASM $asmVersion checksum mismatch: expected $asmSha256, got $actual. Refusing to build against it."
    }
    Write-Host "  [OK] ASM $asmVersion vendored to $asmJar" -ForegroundColor Green
}

# --- Liberica JDK + bs-ui-java-agent build ---
# Skipped in CI (env var CI=true) because CI provisions Java via actions/setup-java.
# Also skipped if -SkipJavaAgent switch is passed.

if ($SkipJavaAgent -or $env:CI -eq 'true') {
    Write-Host ""
    Write-Host "Skipping Liberica JDK / Java agent build (CI or -SkipJavaAgent)" -ForegroundColor Yellow
} else {
    $libericaVersion = '11.0.31+11'
    $libericaDir = Join-Path $repoRoot 'lib/liberica-jdk'
    $libericaTagFile = Join-Path $libericaDir '.tag'

    Write-Host ""
    Write-Host "Setting up Liberica JDK $libericaVersion (for bs-ui-java-agent)..." -ForegroundColor Cyan

    # Re-extract if forced, version-mismatched, OR a legacy non-normalized layout is present
    # (correct version on .tag but no top-level bin/ — e.g. an install from before normalization).
    $libericaMismatch = {
        param($dir)
        $reason = Get-PinMismatch $libericaVersion $null $dir
        if (-not $reason -and -not (Test-Path (Join-Path $dir 'bin'))) { $reason = "'$dir' has no top-level bin/" }
        $reason
    }
    if (-not $Force -and -not (& $libericaMismatch $libericaDir)) {
        Write-Host "  [OK] Already downloaded ($libericaVersion)" -ForegroundColor Green
    } elseif ($LinkFrom) {
        Install-FromLinkSource 'liberica-jdk' $libericaDir $libericaMismatch -SkipWith '-SkipJavaAgent'
    } else {
        if (Test-Path $libericaDir) { Remove-Item $libericaDir -Recurse -Force }
        $staging = Join-Path $libericaDir '.staging'
        New-Item -ItemType Directory -Path $staging -Force | Out-Null

        $arch = if ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq [System.Runtime.InteropServices.Architecture]::Arm64) { 'aarch64' } else { 'amd64' }
        if ($IsLinux) {
            $assetName = "bellsoft-jdk${libericaVersion}-linux-${arch}-full.tar.gz"
        } elseif ($IsMacOS) {
            $assetName = "bellsoft-jdk${libericaVersion}-macos-${arch}-full.zip"
        } else {
            $assetName = "bellsoft-jdk${libericaVersion}-windows-${arch}-full.zip"
        }

        $downloadUrl = "https://download.bell-sw.com/java/${libericaVersion}/${assetName}"
        $archivePath = Join-Path $libericaDir $assetName

        Write-Host "  Downloading $assetName..." -ForegroundColor Yellow
        $ProgressPreference = 'SilentlyContinue'
        Invoke-WebRequest -Uri $downloadUrl -OutFile $archivePath -UseBasicParsing -MaximumRetryCount 2 -RetryIntervalSec 5
        $ProgressPreference = 'Continue'

        # Extract into staging, then normalize so the JDK home is ALWAYS $libericaDir itself
        # (i.e. $libericaDir/bin/java exists on every OS). The archive's internal layout differs
        # per OS — Linux/Windows wrap the JDK in a jdk-*-full/ dir, macOS in a
        # jdk-*-full.jdk/Contents/Home/ app bundle — but downstream consumers see one path.
        Write-Host "  Extracting..." -ForegroundColor Yellow
        if ($assetName.EndsWith('.tar.gz')) {
            tar -xzf $archivePath -C $staging
            if ($LASTEXITCODE -ne 0) { throw "Failed to extract Liberica JDK" }
        } else {
            Expand-Archive -Path $archivePath -DestinationPath $staging -Force
        }
        Remove-Item $archivePath -Force

        $extractedHome = Resolve-JdkHome $staging
        if (-not $extractedHome) {
            throw "Could not locate JDK home inside the extracted archive — extraction may have failed"
        }
        Get-ChildItem -LiteralPath $extractedHome -Force | Move-Item -Destination $libericaDir -Force
        Remove-Item $staging -Recurse -Force

        $libericaVersion | Out-File -FilePath $libericaTagFile -NoNewline -Encoding utf8
        Write-Host "  [OK] Liberica JDK ready at $libericaDir" -ForegroundColor Green
    }

    # Layout is normalized above: the JDK home is $libericaDir, with bin/ directly under it.
    if (-not (Test-Path (Join-Path $libericaDir 'bin'))) {
        throw "Liberica JDK at $libericaDir is missing bin/ — delete it and re-run with -Force"
    }

    Write-Host ""
    Write-Host "Building bs-ui-java-agent..." -ForegroundColor Cyan
    $buildScript = Join-Path $repoRoot 'src/bs-ui-java-agent/build.ps1'
    pwsh -File $buildScript -JavaHome $libericaDir
    if ($LASTEXITCODE -ne 0) { throw "bs-ui-java-agent build failed" }
    Write-Host "[OK] bs-ui-java-agent.jar built" -ForegroundColor Green
}

# --- bs-engine-patch tool ---
# The in-process BattleScribe engine is IKVM-compiled from a COPY of BattleScribeEngine.jar that the
# PatchBattleScribeEngineJar MSBuild target rewrites so validation errors carry their constraint id
# (see src/bs-engine-patch and issue #401). That target runs `java PatchJarMain`, which needs the
# patch tool compiled against the ASM vendored above — produced here so a plain `dotnet build` has
# it. Not gated by -SkipJavaAgent: every lane that builds the .NET engine needs the patched jar,
# including CI's offline `checks` lane. It only needs a plain JDK (no JavaFX); resolve one below.

Write-Host ""
Write-Host "Building bs-engine-patch tool..." -ForegroundColor Cyan

# Resolve a JDK: the in-repo Liberica if the Java-agent block installed it,
# else JAVA_HOME (CI's offline lanes provision one via actions/setup-java). No JavaFX needed.
$patchJdk = if (Test-Path (Join-Path $repoRoot 'lib/liberica-jdk/bin')) {
    Join-Path $repoRoot 'lib/liberica-jdk'
} elseif ($env:JAVA_HOME -and (Test-Path (Join-Path $env:JAVA_HOME 'bin'))) {
    $env:JAVA_HOME
} else {
    $null
}
if (-not $patchJdk) {
    throw "bs-engine-patch needs a JDK 11+ to compile: neither lib/liberica-jdk nor JAVA_HOME is available. In CI, add an actions/setup-java step before setup.ps1 on any lane that builds the .NET engine."
}
$patchBuild = Join-Path $repoRoot 'src/bs-engine-patch/build.ps1'
pwsh -File $patchBuild -JavaHome $patchJdk
if ($LASTEXITCODE -ne 0) { throw "bs-engine-patch build failed" }
Write-Host "[OK] bs-engine-patch tool built" -ForegroundColor Green

# --- Playwright browsers ---

if ($SkipPlaywright) {
    Write-Host ""
    Write-Host "Skipping Playwright browser installation (-SkipPlaywright)" -ForegroundColor Yellow
} else {
    Write-Host ""
    Write-Host "Installing Playwright browsers..." -ForegroundColor Cyan

    $nrProject = Join-Path $repoRoot 'src/BattleScribeSpec.NewRecruit/BattleScribeSpec.NewRecruit.csproj'

    # Restore NuGet packages so we can evaluate the Playwright package path
    dotnet restore $nrProject -v q
    if ($LASTEXITCODE -ne 0) { throw "Failed to restore NR project" }

    # Get the Playwright NuGet package path via GeneratePathProperty
    $pkg = (dotnet msbuild $nrProject -getProperty:PkgMicrosoft_Playwright -nologo -restore:false 2>$null `
        | Where-Object { $_.Trim() -ne '' } | Select-Object -Last 1).Trim()
    if (-not $pkg -or -not (Test-Path $pkg)) {
        throw "Could not resolve PkgMicrosoft_Playwright (got: '$pkg')"
    }

    # Read chromium revision from the package's browsers.json
    $browsersJson = Get-Content (Join-Path $pkg '.playwright/package/browsers.json') -Raw | ConvertFrom-Json
    $chromiumRev = ($browsersJson.browsers | Where-Object { $_.name -eq 'chromium' }).revision

    # Determine browser cache directory (same logic as Playwright's registry)
    if ($Env:PLAYWRIGHT_BROWSERS_PATH) {
        $cacheDir = $Env:PLAYWRIGHT_BROWSERS_PATH
    } elseif ($IsLinux) {
        $cacheDir = Join-Path ($Env:XDG_CACHE_HOME ?? (Join-Path $HOME '.cache')) 'ms-playwright'
    } elseif ($IsMacOS) {
        $cacheDir = Join-Path $HOME 'Library/Caches/ms-playwright'
    } else {
        $cacheDir = Join-Path ($Env:LOCALAPPDATA ?? (Join-Path $HOME 'AppData/Local')) 'ms-playwright'
    }

    $chromiumDir = Join-Path $cacheDir "chromium-$chromiumRev"

    if (-not $Force -and (Test-Path $chromiumDir)) {
        Write-Host "  [OK] Playwright browsers already installed (chromium-$chromiumRev)" -ForegroundColor Green
    } else {
        Write-Host "  Installing browsers (chromium-$chromiumRev)..." -ForegroundColor Yellow
        $Env:PLAYWRIGHT_DRIVER_SEARCH_PATH = $pkg
        $dll = Join-Path $pkg 'lib/netstandard2.0/Microsoft.Playwright.dll'
        [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($dll)) | Out-Null
        # Chromium only: every driver launches it, and nothing else. `chromium` also brings the
        # headless shell a headless launch runs and ffmpeg; Firefox and WebKit would go unused.
        $exitCode = [Microsoft.Playwright.Program]::Main(@('install', '--with-deps', 'chromium'))
        if ($exitCode -ne 0) { throw "Playwright browser install failed (exit code $exitCode)" }
        Write-Host "  [OK] Playwright browsers installed" -ForegroundColor Green
    }
}

Write-Host ""
Write-Host "Setup complete. All dependencies are ready." -ForegroundColor Cyan
Write-Host ""
Write-Host "To run the offline gate CI runs on every PR (both test projects):" -ForegroundColor White
Write-Host "  dotnet test -p:TestProfile=pre-push" -ForegroundColor White
Write-Host "To run all tests (including real-world data tests):" -ForegroundColor White
Write-Host "  dotnet test" -ForegroundColor White
