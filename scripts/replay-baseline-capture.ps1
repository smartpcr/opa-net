# -----------------------------------------------------------------------
# <copyright file="replay-baseline-capture.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

<#
.SYNOPSIS
    Re-captures a preservation-baseline directory at its recorded capture commit and checks the result (architecture 9.5,
    "Replay"). Off-gate review tooling: a reviewer other than the author records the passing verdict as
    baselineCapture[].reproducedBy in the move PR's evidence record.

.DESCRIPTION
    Reads <Directory>/baselines.meta.json (schema opanet-harness-baselines/v1) and rejects it, before any git command,
    unless every entry's capturedAtCommit is a full lowercase commit id (never a ref such as origin/main), its sha256 is
    64 lowercase hex digits and its file is a relative path inside <Directory>. For each distinct capturedAtCommit C of
    its entries the script:
      1. requires C to be an ancestor of -MainRef (git merge-base --is-ancestor);
      2. requires the capture-tooling source of every captureTest to exist at C (git cat-file -e C:tests/<namespace>/<class>.cs);
      3. requires movedPaths to be unchanged between C and -PreMoveCommit (git diff --quiet C <pre-move> -- <movedPaths>);
      4. requires every entry's command to be exactly
           dotnet test tests/<namespace of its captureTest> -c Release --filter "FullyQualifiedName~HarnessBaselineCapture" --logger "trx;LogFileName=capture.trx" --results-directory <out>/trx
         and its environment to be exactly {"OPANET_CAPTURE_BASELINES": "<out>/files"}; the meta file is input from the
         PR under review, so a command or environment of any other shape (an appended `; ...`, DOTNET_STARTUP_HOOKS, an
         MSBuild property variable) is reported and never run. It then runs each distinct recorded command, with its
         environment, in a fresh detached worktree of C, with <out> replaced by a new scratch directory (unique per run,
         so a reused -ScratchDirectory never supplies an earlier run's output);
      5. requires <out>/trx/**/capture.trx to report at least one executed test and notExecuted = 0, and every captureTest
         of those entries to be present (ordinal, case-sensitive identity) and Passed;
      6. requires every file of those entries to exist in <out>/files, to be byte-equal to the committed file in
         -Directory, and both to hash to the entry's sha256;
      7. removes the worktree; a worktree that cannot be removed, or stays registered, fails the verdict.
    Checks 4-6 are skipped (and the verdict fails) when any of checks 1-3 fails or a command or environment does not
    have the recorded shape. The script prints one JSON verdict on stdout (commandAllowlist, and per commit: commit,
    verdict, ancestorOfMain, toolingPresent, movedPathsUnchanged, commandAllowed, commandExitCode, testsExecuted,
    testsPassed, filesExpected, filesProduced, filesMatched, worktreeRemoved, outDirectory, problems) and exits 0 when
    every commit passes, 1 otherwise. The command's own output and progress go to stderr, never to
    stdout. Run `git fetch origin` first so -MainRef is current.

.PARAMETER Directory
    The baseline directory, such as testdata/harness-baselines/conformance.

.PARAMETER MainRef
    The ref every capture commit must be an ancestor of. Default origin/main.

.PARAMETER PreMoveCommit
    The parent of the move PR's first move commit. Default: the commit that added <Directory>/baselines.meta.json
    (git log --diff-filter=A), which is the move PR's capture commit, the commit right before its first move commit;
    later append-only entries (a .v2 baseline) modify the file and do not move this default. After a squash merge the
    commit that added the file is the squashed commit, which already contains the move: when the resolved commit itself
    changes any movedPath (git diff --quiet <commit>^ <commit> -- <movedPaths>) the script stops with an error instead
    of a verdict. Pass the pre-move commit explicitly then, such as the move PR's capture commit from its branch or the
    parent of the squash commit (main before the merge).

.PARAMETER ScratchDirectory
    Where the worktrees and <out> directories are created. Default: a new directory under the OS temp directory. The
    <out> directories are kept for inspection; the worktrees are always removed.

.PARAMETER CommandAllowlist
    Test-only. A JSON file {"command": "<regex>", "environment": {"<name>": "<regex>"}} that replaces the recorded shape
    of check 4, so the Pester fixture can run its own capture script. Each regex must match the whole value. A real
    replay never passes it; the verdict's commandAllowlist is 'recorded-shape' only without it, and only such a verdict
    may be recorded as reproducedBy.

.EXAMPLE
    git fetch origin
    pwsh scripts/replay-baseline-capture.ps1 -Directory testdata/harness-baselines/conformance
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $Directory,
    [string] $MainRef = 'origin/main',
    [string] $PreMoveCommit,
    [string] $ScratchDirectory,
    [string] $CommandAllowlist
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'lib' 'BaselineReplay.ps1')

function Write-Verdict([System.Collections.IDictionary] $Verdict, [int] $ExitCode) {
    Write-Output ($Verdict | ConvertTo-Json -Depth 6)
    exit $ExitCode
}

$baselineDirectory = (Resolve-Path -LiteralPath $Directory).Path
$repoRoot = (& git -C $baselineDirectory rev-parse --show-toplevel 2>$null)
if ($LASTEXITCODE -ne 0 -or -not $repoRoot) {
    throw "'$Directory' is not inside a git repository."
}

$repoRoot = (Resolve-Path -LiteralPath $repoRoot).Path
$metaPath = Join-Path $baselineDirectory 'baselines.meta.json'
$meta = Read-BaselineMeta $metaPath
$allowlist = Get-CaptureAllowlist $CommandAllowlist
$movedPaths = [string[]] @($meta.movedPaths)

if (-not $PreMoveCommit) {
    # The commit that added the meta file, not the last one to change it: later append-only entries modify it.
    $relativeMeta = [System.IO.Path]::GetRelativePath($repoRoot, $metaPath).Replace('\', '/')
    $PreMoveCommit = (& git -C $repoRoot log -1 --diff-filter=A --format=%H -- $relativeMeta 2>$null)
    if ($LASTEXITCODE -ne 0 -or -not $PreMoveCommit) {
        throw "No commit added $relativeMeta; commit it or pass -PreMoveCommit."
    }

    # A commit that adds the meta file and changes a movedPath (a squash merge) already contains the move, so check 3
    # against it would report a provenance failure that is only a wrong default.
    $moveCheck = Invoke-BaselineGit $repoRoot (@('diff', '--quiet', "$PreMoveCommit^", $PreMoveCommit, '--') + $movedPaths)
    if ($moveCheck.ExitCode -eq 1) {
        throw "The commit that added $relativeMeta ($PreMoveCommit) also changes movedPaths, so it already contains the move (such as a squash merge of the move PR); pass -PreMoveCommit explicitly."
    }
    elseif ($moveCheck.ExitCode -ne 0) {
        throw "Cannot check whether $PreMoveCommit changes movedPaths: $($moveCheck.Output); pass -PreMoveCommit explicitly."
    }
}

if (-not $ScratchDirectory) {
    $ScratchDirectory = Join-Path ([System.IO.Path]::GetTempPath()) "opanet-replay-$([guid]::NewGuid().ToString('N'))"
}

New-Item -ItemType Directory -Force -Path $ScratchDirectory | Out-Null
$ScratchDirectory = (Resolve-Path -LiteralPath $ScratchDirectory).Path

$results = [System.Collections.Generic.List[object]]::new()
$commits = @($meta.entries | ForEach-Object capturedAtCommit | Sort-Object -Unique -CaseSensitive)
foreach ($commit in $commits) {
    $entries = @($meta.entries | Where-Object capturedAtCommit -ceq $commit)
    $captureTests = [string[]] @($entries | ForEach-Object captureTest | Sort-Object -Unique -CaseSensitive)
    $problems = [System.Collections.Generic.List[string]]::new()
    $result = [ordered]@{
        commit              = $commit
        verdict             = 'fail'
        ancestorOfMain      = $false
        toolingPresent      = $false
        movedPathsUnchanged = $false
        commandAllowed      = $false
        commandExitCode     = $null
        testsExecuted       = 0
        testsPassed         = 0
        filesExpected       = $entries.Count
        filesProduced       = 0
        filesMatched        = 0
        worktreeRemoved     = $false
        outDirectory        = $null
        problems            = $problems
    }
    $results.Add($result)

    $ancestor = Test-CommitAncestorOfMain $repoRoot $commit $MainRef
    $result.ancestorOfMain = $ancestor.Passed
    $problems.AddRange([string[]] $ancestor.Problems)

    $toolingPaths = [string[]] @($captureTests | ForEach-Object { Get-CaptureToolingPath $_ } | Sort-Object -Unique -CaseSensitive)
    $tooling = Test-CaptureToolingPresent $repoRoot $commit $toolingPaths
    $result.toolingPresent = $tooling.Passed
    $problems.AddRange([string[]] $tooling.Problems)

    $unchanged = Test-MovedPathsUnchanged $repoRoot $commit $PreMoveCommit $movedPaths
    $result.movedPathsUnchanged = $unchanged.Passed
    $problems.AddRange([string[]] $unchanged.Problems)

    $allowed = Test-RecordedCommand $entries $allowlist
    $result.commandAllowed = $allowed.Passed
    $problems.AddRange([string[]] $allowed.Problems)

    if ($problems.Count -gt 0) {
        $problems.Add('capture not replayed: a check before the run failed')
        continue
    }

    # A fresh <out> and worktree per replay: a reused -ScratchDirectory never lends a previous run's TRX or files.
    $short = $commit.Substring(0, [Math]::Min(12, $commit.Length))
    $unique = [guid]::NewGuid().ToString('N')
    $worktree = Join-Path $ScratchDirectory "worktree-$short-$unique"
    $out = Join-Path $ScratchDirectory "out-$short-$unique"
    New-Item -ItemType Directory -Path $out | Out-Null
    $result.outDirectory = $out
    $added = Invoke-BaselineGit $repoRoot @('worktree', 'add', '--detach', $worktree, $commit)
    if ($added.ExitCode -ne 0) {
        $problems.Add("cannot create a worktree of ${commit}: $($added.Output)")
        continue
    }

    try {
        # One run per distinct (command, environment): the entries of one capture test share them.
        $runs = $entries | Group-Object -CaseSensitive -Property { "$($_.command)`n$(ConvertTo-Json -Compress -InputObject $_.environment)" }
        foreach ($run in $runs) {
            $exitCode = Invoke-RecordedCapture $worktree $run.Group[0].command $run.Group[0].environment $out
            if ($null -eq $result.commandExitCode -or $exitCode -ne 0) { $result.commandExitCode = $exitCode }
            if ($exitCode -ne 0) { $problems.Add("recorded command exited with $exitCode") }
        }
    }
    finally {
        # Step 7: a worktree left behind (or still registered) fails the verdict.
        $removal = Remove-ReplayWorktree $repoRoot $worktree
        $result.worktreeRemoved = $removal.Passed
        $problems.AddRange([string[]] $removal.Problems)
    }

    $trx = Test-CaptureTrx (Join-Path $out 'trx') $captureTests
    $result.testsExecuted = $trx.TestsExecuted
    $result.testsPassed = $trx.TestsPassed
    $problems.AddRange([string[]] $trx.Problems)

    $files = Test-CaptureFiles $entries (Join-Path $out 'files') $baselineDirectory
    $result.filesProduced = $files.FilesProduced
    $result.filesMatched = $files.FilesMatched
    $problems.AddRange([string[]] $files.Problems)

    if ($problems.Count -eq 0) { $result.verdict = 'pass' }
}

$failed = @($results | Where-Object { $_.verdict -ne 'pass' }).Count
$verdict = [ordered]@{
    schema           = 'opanet-baseline-replay/v1'
    verdict          = if ($failed -eq 0) { 'pass' } else { 'fail' }
    directory        = [System.IO.Path]::GetRelativePath($repoRoot, $baselineDirectory).Replace('\', '/')
    move             = $meta.move
    mainRef          = $MainRef
    preMoveCommit    = $PreMoveCommit
    commandAllowlist = if ($CommandAllowlist) { $CommandAllowlist } else { 'recorded-shape' }
    results          = $results
}

Write-Verdict $verdict ($(if ($failed -eq 0) { 0 } else { 1 }))
