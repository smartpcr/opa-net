# -----------------------------------------------------------------------
# <copyright file="finalize-closing-pr.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

<#
.SYNOPSIS
    Finalizes a closing PR: checks closedIn (D-14), records the gate evidence before merge (D-13) and the main run
    after merge.

.DESCRIPTION
    The only tool for the D-13 and D-14 steps of a closing PR. It calls only gh and git (and `suiterun ledger check`
    after a closedIn correction). Run by the party that creates and merges the PR (tests/bdd/README.md).

    -Phase PreMerge
      1. closedIn (D-14): the PR must be OPEN. The stages it closes are those with `status: closed` in
         tests/bdd/stages.yaml at headRefOid and, at the merge base (`git merge-base origin/<baseRefName> headRefOid`),
         either not `closed` or `closed` with a different closedIn (a re-closure, D-15); a stage closed with the same
         closedIn at the merge base and at head is not closed by this PR, even when the base branch changed that stage
         after the PR branched. Each stage it closes must carry `closedIn: pr-<n>`.
         A mismatch exits 1, as does a stale `closedIn: pr-<m>` field of a closing stage's record in the PR body (the
         nearest `stage:` field before it in the same paragraph names one of those stages; a cited earlier stage's
         closedIn is history and left alone). With -FixClosedIn (on a clean checkout of headRefName at headRefOid) only
         the closedIn: line of each such stage and those PR body fields are rewritten; then
         `suiterun ledger check`, commit `fix(stages): closedIn pr-<n>`, push, exit 3.
      2. Gate evidence (D-13, D-12): the latest pull_request run of build.yml on headRefOid must be completed (or is
         watched with -Wait), its four build-and-test jobs and every acceptance-process job must have concluded
         success, and each leg's test-results artifact must hold acceptance-expected.json with headSha = headRefOid
         and one OpaNet.Acceptance.MsTest TRX, whose TestRun/Times start to finish is the leg duration. Each of the
         four e2e (<os>, <configuration>) jobs must appear once and have concluded success, and its
         e2e-results-<os>-<configuration> artifact must hold exactly one TRX whose UnitTest@storage names
         OpaNet.E2E.Tests.dll, with ResultSummary/Counters failed 0 and executed above 0 (Stage 5.7, D-28 (4)).
      3. The text between <!-- gate-evidence:begin --> and <!-- gate-evidence:end --> in the PR body is replaced
         with headSha, gateRuns[], gateDurations[], acceptanceProcessRun (when the run has one), e2eRuns[] (one entry
         per e2e leg, OS then configuration, with the job url and the TRX total, passed and failed counters) and,
         when a build-and-test leg ran over 600 seconds (HC-25; the e2e legs never count, D-28 (7)), one
         budgetOverrun line: `required (<legs>)`, or `see reviewed note (<legs>)` when
         the body holds a reviewed note between <!-- budget-overrun-note:begin --> and
         <!-- budget-overrun-note:end --> outside the generated block. The script never reads the generated block
         as input and never edits the note, so a rerun on the same head and note state writes a byte-identical body.
         The PR is read again just before the body is saved: when headRefOid moved meanwhile (for example during
         -Wait) the script exits 2 and edits nothing; otherwise the block and any closedIn correction are applied to
         the fresh body, so an edit made during the wait (a reviewed note, checklist ticks) is kept.

    -Phase PostMerge
      The PR must be MERGED. The push run of build.yml on main for mergeCommit must be completed (or is watched
      with -Wait). One PR comment beginning <!-- post-merge-evidence --> records mergeCommit, mainGateRun and its
      conclusion. Nothing is posted when the latest such comment already records the same mergeCommit, mainGateRun
      and conclusion; otherwise a new comment is posted, so a rerun that turns the same run from red to green (or
      back) is recorded and the latest comment always matches the exit code. A run that did not succeed exits 1
      after the comment is posted.

    Exit codes: 0 done; 1 violation (nothing edited); 2 the required run has not completed and -Wait is absent, or
    the PR head moved while the gate was checked (nothing edited); 3 closedIn corrected and pushed (run again once the
    gate has run on the new head).

.EXAMPLE
    pwsh scripts/finalize-closing-pr.ps1 -PullRequest 123 -Phase PreMerge -Wait

.EXAMPLE
    pwsh scripts/finalize-closing-pr.ps1 -PullRequest 123 -Phase PreMerge -FixClosedIn

.EXAMPLE
    pwsh scripts/finalize-closing-pr.ps1 -PullRequest 123 -Phase PostMerge -Wait
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateRange(1, [int]::MaxValue)]
    [int] $PullRequest,

    [Parameter(Mandatory = $true)]
    [ValidateSet('PreMerge', 'PostMerge')]
    [string] $Phase,

    [switch] $Wait,

    [switch] $FixClosedIn,

    [string] $Repo = 'smartpcr/opa-net',

    # The suiterun used after a closedIn correction; default: suiterun on PATH, else the built acceptance CLI.
    [string] $Suiterun
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
$OutputEncoding = [System.Text.UTF8Encoding]::new($false)

$Workflow = 'build.yml'
$StagesPath = 'tests/bdd/stages.yaml'
$AcceptanceAssembly = 'OpaNet.Acceptance.MsTest.dll'
# Stage 5.7 (D-28 (4)): the opted-in E2E suite runs in build.yml's e2e job, one leg per gate leg.
$E2EAssembly = 'OpaNet.E2E.Tests.dll'
$BudgetSeconds = 600
$TrxNamespace = @{ t = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010' }
$GateBegin = '<!-- gate-evidence:begin -->'
$GateEnd = '<!-- gate-evidence:end -->'
$NoteBegin = '<!-- budget-overrun-note:begin -->'
$NoteEnd = '<!-- budget-overrun-note:end -->'
$PostMergeMarker = '<!-- post-merge-evidence -->'
# The four gate legs in the fixed order of every list the script writes: OS, then configuration.
$GateLegs = @(
    [pscustomobject]@{ Os = 'ubuntu-latest'; Configuration = 'Debug' }
    [pscustomobject]@{ Os = 'ubuntu-latest'; Configuration = 'Release' }
    [pscustomobject]@{ Os = 'windows-latest'; Configuration = 'Debug' }
    [pscustomobject]@{ Os = 'windows-latest'; Configuration = 'Release' }
)

$ExitDone = 0
$ExitViolation = 1
$ExitPending = 2
$ExitCorrected = 3

class FinalizeExit : System.Exception {
    [int] $Code
    FinalizeExit([int] $code, [string] $message) : base($message) { $this.Code = $code }
}

function Stop-Finalize([int] $Code, [string[]] $Messages) {
    throw [FinalizeExit]::new($Code, ($Messages -join [Environment]::NewLine))
}

function Write-Step([string] $Message) {
    Write-Host "finalize-closing-pr: $Message"
}

# Runs gh or git with the given argv; returns its exit code and its stdout as one "\n"-joined string.
function Invoke-Tool([string] $Tool, [string[]] $Arguments) {
    $global:LASTEXITCODE = 0
    $output = @(& $Tool @Arguments)
    $code = $LASTEXITCODE
    return [pscustomobject]@{
        ExitCode = $code
        Text     = (@($output | ForEach-Object { "$_" }) -join "`n")
    }
}

# Like Invoke-Tool, but a non-zero exit code is a violation naming the command.
function Invoke-Required([string] $Tool, [string[]] $Arguments) {
    $result = Invoke-Tool $Tool $Arguments
    if ($result.ExitCode -ne 0) {
        Stop-Finalize $ExitViolation "'$Tool $($Arguments -join ' ')' exited $($result.ExitCode)"
    }

    return $result.Text
}

function Invoke-GhJson([string[]] $Arguments) {
    $text = Invoke-Required 'gh' $Arguments
    try {
        return $text | ConvertFrom-Json -NoEnumerate
    }
    catch {
        Stop-Finalize $ExitViolation "'gh $($Arguments -join ' ')' did not print JSON: $text"
    }
}

function Get-Field([object] $Object, [string] $Name) {
    if ($null -eq $Object) { return $null }
    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) { return $null }
    return $property.Value
}

function Write-Utf8File([string] $Path, [string] $Text) {
    [System.IO.File]::WriteAllText($Path, $Text, [System.Text.UTF8Encoding]::new($false))
}

# --- stages.yaml (line-based: the ledger verb writes one `- id:` block per stage, keys indented below it) ---

# Splits text into lines that keep their terminators, so a rewrite can keep every other byte.
function Split-Lines([string] $Text) {
    return , [string[]] @([regex]::Split($Text, '(?<=\n)') | Where-Object { $_.Length -gt 0 })
}

function Get-ScalarValue([string] $Raw) {
    $value = $Raw.Trim()
    if ($value.Length -ge 2 -and (($value[0] -eq "'" -and $value[-1] -eq "'") -or ($value[0] -eq '"' -and $value[-1] -eq '"'))) {
        $value = $value.Substring(1, $value.Length - 2)
    }

    return $value
}

# Stage id -> { Id, Status, ClosedIn, ClosedInLine } where ClosedInLine indexes Split-Lines of the same text.
function Read-Stages([string] $Text) {
    $stages = [ordered]@{}
    $current = $null
    $dashIndent = -1
    $lines = Split-Lines $Text
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i].TrimEnd("`r", "`n")
        if ($line -match '^\s*(#.*)?$') { continue }
        $content = $line -replace '\s+#.*$', ''
        if ($content -match '^(?<indent>\s*)-\s+id:\s*(?<id>\S+)\s*$') {
            $dashIndent = $Matches.indent.Length
            $current = [pscustomobject]@{ Id = (Get-ScalarValue $Matches.id); Status = $null; ClosedIn = $null; ClosedInLine = -1 }
            $stages[$current.Id] = $current
            continue
        }

        $indent = $content.Length - $content.TrimStart().Length
        if ($null -eq $current -or $indent -le $dashIndent) {
            $current = $null
            continue
        }

        if ($content -match '^\s+status:\s*(?<value>.*)$') {
            $current.Status = Get-ScalarValue $Matches.value
        }
        elseif ($content -match '^\s+closedIn:\s*(?<value>.*)$') {
            $current.ClosedIn = Get-ScalarValue $Matches.value
            $current.ClosedInLine = $i
        }
    }

    return $stages
}

function Format-Found([object] $Value) {
    if ($null -eq $Value -or "$Value" -eq '') { return '(no closedIn line)' }
    return "$Value"
}

# The stages this PR closes: closed at head and, at the merge base, either not closed or closed with a different
# closedIn (a re-closure, D-15). A stage closed with the same closedIn at the merge base and at head is not closed by
# this PR. BaseText is read at the merge base, not the base tip: a stage the base branch re-closed after this PR
# branched differs between head and the base tip although this PR never touched it.
function Get-ClosingStages([string] $HeadText, [string] $BaseText) {
    $head = Read-Stages $HeadText
    $base = Read-Stages $BaseText
    $closing = @($head.Values | Where-Object {
            $_.Status -ceq 'closed' -and -not (
                $base.Contains($_.Id) -and $base[$_.Id].Status -ceq 'closed' -and "$($base[$_.Id].ClosedIn)" -ceq "$($_.ClosedIn)")
        })
    Write-Step "stages closed by this PR: $(if ($closing.Count) { ($closing | ForEach-Object Id) -join ', ' } else { '(none)' })"
    return , $closing
}

# A `key:` field of a PR body record: at the start of a line (after an optional list bullet or backtick) or after `{`
# or `,` of a flow mapping. Prose such as `needs stage-h0 (closedIn: pr-96)` is not a field.
$BodyFieldLead = '(?:^[ \t]*(?:[-*+][ \t]+)?`?|[{,][ \t]*)'
$BodyStageField = [regex]::new("(?m)$BodyFieldLead\bstage:[ \t]*['`"]?(?<id>[^\s'`"``,}#]+)")
$BodyClosedInField = [regex]::new("(?m)$BodyFieldLead\bclosedIn:[ \t]*(?<value>pr-\d+)(?!\d)")

# Each stale `closedIn: pr-<m>` (m != n) field of a closing stage's record in the PR body, skipping the gate-evidence
# block and any reviewed note (never edited). A closedIn field belongs to the nearest `stage:` field before it in the
# same paragraph (no blank line between); one whose stage this PR does not close (a cited earlier stage), or that has
# no such stage field, is historical and never flagged or rewritten.
function Find-StaleBodyClosedIn([string] $Body, [string] $Expected, [string[]] $StageIds) {
    $spans = [System.Collections.Generic.List[object]]::new()
    foreach ($pair in @(@($GateBegin, $GateEnd), @($NoteBegin, $NoteEnd))) {
        $at = $Body.IndexOf($pair[0], [System.StringComparison]::Ordinal)
        while ($at -ge 0) {
            $end = $Body.IndexOf($pair[1], $at, [System.StringComparison]::Ordinal)
            $stop = if ($end -ge 0) { $end + $pair[1].Length } else { $Body.Length }
            $spans.Add([pscustomobject]@{ Start = $at; Stop = $stop })
            $at = $Body.IndexOf($pair[0], $stop, [System.StringComparison]::Ordinal)
        }
    }

    $outside = { param([int] $At) @($spans | Where-Object { $At -ge $_.Start -and $At -lt $_.Stop }).Count -eq 0 }
    $stageFields = @($BodyStageField.Matches($Body) | Where-Object { & $outside $_.Index })
    $stale = [System.Collections.Generic.List[object]]::new()
    foreach ($field in $BodyClosedInField.Matches($Body)) {
        $value = $field.Groups['value']
        if ($value.Value -ceq $Expected -or -not (& $outside $value.Index)) { continue }
        $owner = $stageFields | Where-Object { $_.Index -lt $field.Index } | Select-Object -Last 1
        if ($null -eq $owner) { continue }
        $between = $Body.Substring($owner.Index, $field.Index - $owner.Index)
        if ($between -match '\n[ \t]*\r?\n') { continue }
        if ($StageIds -cnotcontains $owner.Groups['id'].Value) { continue }
        $stale.Add($value)
    }

    return , $stale.ToArray()
}

# The body with each stale `closedIn: pr-<old>` match (Find-StaleBodyClosedIn) set to pr-<n>. Pure; writes nothing.
function Get-CorrectedBody([string] $Body, [object[]] $Stale, [string] $Expected) {
    $builder = [System.Text.StringBuilder]::new()
    $at = 0
    foreach ($match in $Stale) {
        [void] $builder.Append($Body, $at, $match.Index - $at).Append($Expected)
        $at = $match.Index + $match.Length
    }

    [void] $builder.Append($Body, $at, $Body.Length - $at)
    return $builder.ToString()
}

# After the fix commit is pushed: saves the body with closedIn set to pr-<n>. A failed edit is retryable, since
# stages.yaml then already reads pr-<n> and -FixClosedIn corrects only the body, saved together with the gate evidence.
function Repair-BodyClosedIn([object] $Pr, [string] $Expected, [string[]] $StageIds) {
    $body = "$(Get-Field $Pr 'body')"
    $stale = Find-StaleBodyClosedIn $body $Expected $StageIds
    if ($stale.Count -eq 0) { return }

    try {
        Save-PrBody (Get-CorrectedBody $body $stale $Expected)
    }
    catch {
        Stop-Finalize $ExitViolation @(
            "the closedIn fix was committed and pushed to $($Pr.headRefName), but the PR body edit failed: $($_.Exception.Message)",
            "rerun -Phase PreMerge -FixClosedIn once build.yml has run on the new head: it corrects the PR body without another commit")
    }

    Write-Step "PR body: closedIn $(@($stale | ForEach-Object Value | Sort-Object -Unique) -join ', ') -> $Expected"
}

function Get-StagesAt([string] $Revision) {
    $result = Invoke-Tool 'git' @('show', "${Revision}:$StagesPath")
    if ($result.ExitCode -ne 0) {
        Stop-Finalize $ExitViolation "'git show ${Revision}:$StagesPath' exited $($result.ExitCode)"
    }

    return $result.Text
}

function Resolve-Suiterun([string] $Root) {
    if ($Suiterun) { return $Suiterun }
    $onPath = Get-Command 'suiterun' -CommandType Application, ExternalScript -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($onPath) { return $onPath.Source }
    foreach ($configuration in 'Debug', 'Release') {
        foreach ($name in 'suiterun', 'suiterun.exe') {
            $candidate = Join-Path $Root "tests/bdd/bindings/dotnet/OpaNet.Acceptance.Cli/bin/$configuration/net10.0/$name"
            if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $candidate }
        }
    }

    Stop-Finalize $ExitViolation 'suiterun was not found on PATH or under tests/bdd/bindings/dotnet/OpaNet.Acceptance.Cli/bin; build it (dotnet build OpaNet.sln) or pass -Suiterun'
}

# D-14 with -FixClosedIn: rewrite only the closedIn: line of each mismatched closing stage and the stale closedIn
# fields of the closing stages' records in the PR body, check the ledger, commit, push. Returns only by throwing (exit 3 or 1).
function Repair-ClosedIn([object] $Pr, [object[]] $Mismatches, [string] $Expected, [string[]] $StageIds) {
    $root = Invoke-Required 'git' @('rev-parse', '--show-toplevel')
    $branch = Invoke-Required 'git' @('-C', $root, 'rev-parse', '--abbrev-ref', 'HEAD')
    $head = Invoke-Required 'git' @('-C', $root, 'rev-parse', 'HEAD')
    $dirty = Invoke-Required 'git' @('-C', $root, 'status', '--porcelain')
    $problems = @()
    if ($branch -cne $Pr.headRefName) { $problems += "-FixClosedIn needs a checkout of '$($Pr.headRefName)', found '$branch'" }
    if ($head -cne $Pr.headRefOid) { $problems += "-FixClosedIn needs HEAD at $($Pr.headRefOid), found $head" }
    if ($dirty) { $problems += "-FixClosedIn needs a clean checkout; git status reports:`n$dirty" }
    if ($problems) { Stop-Finalize $ExitViolation $problems }

    $suiterun = Resolve-Suiterun $root
    $path = Join-Path $root $StagesPath
    $bytes = [System.IO.File]::ReadAllBytes($path)
    $hasBom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    $encoding = [System.Text.UTF8Encoding]::new($hasBom)
    $original = $encoding.GetString($bytes, $(if ($hasBom) { 3 } else { 0 }), $bytes.Length - $(if ($hasBom) { 3 } else { 0 }))
    $stages = Read-Stages $original
    $lines = Split-Lines $original
    foreach ($mismatch in $Mismatches) {
        $stage = $stages[$mismatch.Id]
        if ($null -eq $stage -or $stage.ClosedInLine -lt 0) {
            Stop-Finalize $ExitViolation "stage '$($mismatch.Id)' has no closedIn: line in $StagesPath to rewrite"
        }

        $line = $lines[$stage.ClosedInLine]
        $terminator = $line.Substring($line.TrimEnd("`r", "`n").Length)
        $text = $line.TrimEnd("`r", "`n")
        $match = [regex]::Match($text, '^(?<lead>\s+closedIn:\s*)(?<value>(''[^'']*''|"[^"]*"|[^\s#]+))(?<rest>.*)$')
        if (-not $match.Success) {
            Stop-Finalize $ExitViolation "stage '$($mismatch.Id)': cannot rewrite '$text'"
        }

        $lines[$stage.ClosedInLine] = $match.Groups['lead'].Value + $Expected + $match.Groups['rest'].Value + $terminator
    }

    $rewritten = -join $lines
    [System.IO.File]::WriteAllBytes($path, [byte[]] (@($encoding.GetPreamble()) + @($encoding.GetBytes($rewritten))))
    $after = Read-Stages $rewritten
    foreach ($mismatch in $Mismatches) {
        Write-Step "stage '$($mismatch.Id)': closedIn $(Format-Found $mismatch.ClosedIn) -> $Expected"
        if ($after[$mismatch.Id].ClosedIn -cne $Expected) {
            [System.IO.File]::WriteAllBytes($path, $bytes)
            Stop-Finalize $ExitViolation "stage '$($mismatch.Id)': the rewrite did not set closedIn to $Expected"
        }
    }

    Push-Location -LiteralPath $root
    try {
        $global:LASTEXITCODE = 0
        & $suiterun ledger check | ForEach-Object { Write-Host $_ }
        $ledgerExit = $LASTEXITCODE
    }
    finally {
        Pop-Location
    }

    if ($ledgerExit -ne 0) {
        [System.IO.File]::WriteAllBytes($path, $bytes)
        Stop-Finalize $ExitViolation "suiterun ledger check exited $ledgerExit on the corrected $StagesPath; it was restored and nothing was committed"
    }

    [void] (Invoke-Required 'git' @('-C', $root, 'add', '--', $StagesPath))
    [void] (Invoke-Required 'git' @('-C', $root, 'commit', '--quiet', '-m', "fix(stages): closedIn $Expected"))
    [void] (Invoke-Required 'git' @('-C', $root, 'push', '--quiet', 'origin', "HEAD:refs/heads/$($Pr.headRefName)"))
    Write-Step "committed and pushed 'fix(stages): closedIn $Expected' to $($Pr.headRefName)"

    [void] (Repair-BodyClosedIn $Pr $Expected $StageIds)
    Stop-Finalize $ExitCorrected "closedIn corrected to $Expected and pushed; run -Phase PreMerge again once build.yml has run on the new head"
}

# --- PR body ---

function Save-PrBody([string] $Body) {
    $temp = [System.IO.Path]::GetTempFileName()
    try {
        Write-Utf8File $temp $Body
        [void] (Invoke-Required 'gh' @('pr', 'edit', "$PullRequest", '--repo', $Repo, '--body-file', $temp))
    }
    finally {
        Remove-Item -LiteralPath $temp -Force -ErrorAction SilentlyContinue
    }
}

function Find-All([string] $Text, [string] $Marker) {
    $indexes = [System.Collections.Generic.List[int]]::new()
    $at = $Text.IndexOf($Marker, [System.StringComparison]::Ordinal)
    while ($at -ge 0) {
        $indexes.Add($at)
        $at = $Text.IndexOf($Marker, $at + $Marker.Length, [System.StringComparison]::Ordinal)
    }

    return , $indexes
}

# Splits the body around the generated block. Only the text outside the gate-evidence markers is read: Prefix ends
# with the begin marker, Suffix starts with the end marker, HasNote tells whether a reviewed note sits outside.
function Get-BodyLayout([string] $Body) {
    $begins = Find-All $Body $GateBegin
    $ends = Find-All $Body $GateEnd
    if ($begins.Count -ne 1 -or $ends.Count -ne 1 -or $ends[0] -lt $begins[0]) {
        Stop-Finalize $ExitViolation "the PR body needs exactly one '$GateBegin' followed by one '$GateEnd' (found $($begins.Count) and $($ends.Count))"
    }

    $blockStart = $begins[0] + $GateBegin.Length
    $blockEnd = $ends[0]
    $events = [System.Collections.Generic.List[object]]::new()
    foreach ($kind in 'begin', 'end') {
        $marker = if ($kind -eq 'begin') { $NoteBegin } else { $NoteEnd }
        foreach ($at in (Find-All $Body $marker)) {
            if ($at -ge $begins[0] -and $at -lt $blockEnd + $GateEnd.Length) {
                Stop-Finalize $ExitViolation "'$marker' sits inside the generated gate-evidence block; a reviewed note goes outside it"
            }

            $events.Add([pscustomobject]@{ At = $at; Kind = $kind; Length = $marker.Length })
        }
    }

    $hasNote = $false
    $open = $null
    foreach ($mark in @($events | Sort-Object At)) {
        if ($mark.Kind -eq 'begin') {
            if ($null -ne $open) { Stop-Finalize $ExitViolation "unpaired '$NoteBegin': a second one follows before '$NoteEnd'" }
            $open = $mark
        }
        else {
            if ($null -eq $open) { Stop-Finalize $ExitViolation "unpaired '$NoteEnd': no '$NoteBegin' before it" }
            if ($open.At -lt $begins[0] -and $mark.At -ge $blockEnd + $GateEnd.Length) {
                Stop-Finalize $ExitViolation "a '$NoteBegin' ... '$NoteEnd' span encloses the generated gate-evidence block; the reviewed note and the block are kept apart"
            }

            $start = $open.At + $open.Length
            if (-not [string]::IsNullOrWhiteSpace($Body.Substring($start, $mark.At - $start))) { $hasNote = $true }
            $open = $null
        }
    }

    if ($null -ne $open) { Stop-Finalize $ExitViolation "unpaired '$NoteBegin': no '$NoteEnd' after it" }

    $prefix = $Body.Substring(0, $blockStart)
    $suffix = $Body.Substring($blockEnd)
    return [pscustomobject]@{
        Prefix  = $prefix
        Suffix  = $suffix
        HasNote = $hasNote
        NewLine = if (($prefix + $suffix).Contains("`r`n")) { "`r`n" } else { "`n" }
    }
}

# Display only: tenths of a second rounded up, so a leg shown as over 600 is exactly a leg that is over 600. The budget
# comparison uses the exact ticks (Test-Overrun), never this rounded text.
function Format-Seconds([long] $Ticks) {
    $tenths = [Math]::Ceiling([decimal] $Ticks / [decimal] ([TimeSpan]::TicksPerSecond / 10))
    return ($tenths / 10).ToString('0.#', [System.Globalization.CultureInfo]::InvariantCulture)
}

function Test-Overrun([object] $Leg) {
    return $Leg.Ticks -gt $BudgetSeconds * [TimeSpan]::TicksPerSecond
}

# The generated block: a function of the gate data and of whether a reviewed note exists, nothing else.
function New-GateBlock([object] $Evidence, [bool] $HasNote, [string] $NewLine) {
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add("headSha: $($Evidence.HeadSha)")
    $lines.Add('gateRuns[]:')
    foreach ($leg in $Evidence.Legs) { $lines.Add("  - { os: $($leg.Os), configuration: $($leg.Configuration), url: $($leg.Url) }") }
    $lines.Add('gateDurations[]:')
    foreach ($leg in $Evidence.Legs) { $lines.Add("  - { os: $($leg.Os), configuration: $($leg.Configuration), seconds: $(Format-Seconds $leg.Ticks) }") }
    if ($Evidence.AcceptanceProcess.Count -gt 0) {
        $lines.Add('acceptanceProcessRun:')
        foreach ($job in $Evidence.AcceptanceProcess) { $lines.Add("  - { job: `"$($job.Name)`", url: $($job.Url) }") }
    }

    $lines.Add('e2eRuns[]:')
    foreach ($leg in $Evidence.E2ELegs) {
        $lines.Add("  - { os: $($leg.Os), configuration: $($leg.Configuration), url: $($leg.Url), total: $($leg.Total), passed: $($leg.Passed), failed: $($leg.Failed) }")
    }

    # Only the build-and-test legs carry the HC-25 budget; the e2e legs never produce a budgetOverrun line (D-28 (7)).
    $overrun = @($Evidence.Legs | Where-Object { Test-Overrun $_ } | ForEach-Object { "$($_.Os) $($_.Configuration)" })
    if ($overrun.Count -gt 0) {
        $state = if ($HasNote) { 'see reviewed note' } else { 'required' }
        $lines.Add("budgetOverrun: $state ($($overrun -join ', '))")
    }

    return $NewLine + ($lines -join $NewLine) + $NewLine
}

# --- gate runs ---

# The latest build.yml run matching $Filter, completed (watched first with -Wait), with its jobs.
function Get-CompletedRun([string[]] $Filter, [string] $What) {
    $listArguments = @('run', 'list', '--repo', $Repo, '--workflow', $Workflow) + $Filter + @('--limit', '50', '--json', 'databaseId,status,conclusion,url,headSha')
    $runs = @(Invoke-GhJson $listArguments | ForEach-Object { $_ })
    $latest = $runs | Sort-Object { [long] (Get-Field $_ 'databaseId') } -Descending | Select-Object -First 1
    if ($null -eq $latest) {
        Stop-Finalize $ExitViolation "no $What run of $Workflow was found ('gh $($listArguments -join ' ')')"
    }

    $id = "$($latest.databaseId)"
    if ($latest.status -cne 'completed') {
        if (-not $Wait) {
            Stop-Finalize $ExitPending "the $What run $($latest.url) is '$($latest.status)'; run again once it completes, or pass -Wait"
        }

        Write-Step "waiting for the $What run $($latest.url)"
        $global:LASTEXITCODE = 0
        & gh run watch $id --repo $Repo --exit-status | Out-Host
    }

    $run = Invoke-GhJson @('run', 'view', $id, '--repo', $Repo, '--json', 'databaseId,status,conclusion,url,headSha,jobs')
    if ($run.status -cne 'completed') {
        Stop-Finalize $ExitPending "the $What run $($run.url) is still '$($run.status)'"
    }

    return $run
}

function Test-NamesAssembly([string] $Text) {
    return (($Text -split '[\\/]')[-1]) -ieq $AcceptanceAssembly
}

# The OpaNet.Acceptance.MsTest TRX of one downloaded leg (by UnitTest@storage, or RunInfo text when no test ran).
function Find-AcceptanceTrx([string] $Directory) {
    return , @(Get-ChildItem -LiteralPath $Directory -Filter '*.trx' -File -Recurse | Where-Object {
            $xml = [xml] (Get-Content -LiteralPath $_.FullName -Raw)
            $storages = @(Select-Xml -Xml $xml -XPath '//t:UnitTest/@storage' -Namespace $TrxNamespace | ForEach-Object { $_.Node.Value })
            $runInfos = @(Select-Xml -Xml $xml -XPath '//t:RunInfo/t:Text' -Namespace $TrxNamespace | ForEach-Object { $_.Node.InnerText })
            @($storages | Where-Object { Test-NamesAssembly $_ }).Count -gt 0 -or
            @($runInfos | Where-Object { $_ -match [regex]::Escape($AcceptanceAssembly) }).Count -gt 0
        })
}

# The OpaNet.E2E.Tests TRX of one downloaded e2e leg (by UnitTest@storage only: a leg whose opt-in did not take
# effect ran no test and wrote no such TRX).
function Find-E2ETrx([string] $Directory) {
    return , @(Get-ChildItem -LiteralPath $Directory -Filter '*.trx' -File -Recurse | Where-Object {
            $xml = [xml] (Get-Content -LiteralPath $_.FullName -Raw)
            $storages = @(Select-Xml -Xml $xml -XPath '//t:UnitTest/@storage' -Namespace $TrxNamespace | ForEach-Object { $_.Node.Value })
            @($storages | Where-Object { (($_ -split '[\\/]')[-1]) -ieq $E2EAssembly }).Count -gt 0
        })
}

# D-28 (4): one 'gh run download' fetches every leg's e2e-results artifact. gh puts each artifact into <dir>/<name> when
# it is given several names, and into <dir> itself when it is given one; it fails only when no name matches, so a single
# missing artifact surfaces as a leg with no TRX. Returns the violations.
function Save-E2EArtifacts([object[]] $Legs, [string] $RunId, [string] $Download) {
    $names = @($Legs | ForEach-Object { "e2e-results-$($_.Os)-$($_.Configuration)" })
    if ($names.Count -eq 0) { return @() }

    $root = if ($names.Count -gt 1) { Join-Path $Download 'e2e' } else { Join-Path (Join-Path $Download 'e2e') $names[0] }
    [void] (New-Item -ItemType Directory -Path $root -Force)
    $arguments = @('run', 'download', $RunId, '--repo', $Repo)
    foreach ($name in $names) { $arguments += @('--name', $name) }
    $result = Invoke-Tool 'gh' ($arguments + @('--dir', $root))
    if ($result.ExitCode -ne 0) {
        return @("$($names -join ', '): 'gh run download' exited $($result.ExitCode)")
    }

    return @()
}

# D-28 (4): the leg's e2e-results artifact holds exactly one OpaNet.E2E.Tests TRX with failed 0 and executed above 0;
# records its counters on $Leg, or returns the violation.
function Read-E2ELeg([object] $Leg, [string] $Download) {
    $artifact = "e2e-results-$($Leg.Os)-$($Leg.Configuration)"
    $directory = Join-Path (Join-Path $Download 'e2e') $artifact
    $trx = @()
    if (Test-Path -LiteralPath $directory) { $trx = Find-E2ETrx $directory }
    if ($trx.Count -ne 1) {
        return "${artifact}: expected one $E2EAssembly TRX, found $($trx.Count)"
    }

    $counters = Select-Xml -Xml ([xml] (Get-Content -LiteralPath $trx[0].FullName -Raw)) -XPath '/t:TestRun/t:ResultSummary/t:Counters' -Namespace $TrxNamespace | Select-Object -First 1
    $values = @{}
    foreach ($name in 'total', 'executed', 'passed', 'failed') {
        $value = 0
        if ($null -eq $counters -or -not [int]::TryParse($counters.Node.GetAttribute($name), [System.Globalization.NumberStyles]::None, [System.Globalization.CultureInfo]::InvariantCulture, [ref] $value)) {
            return "${artifact}: $($trx[0].Name) has no ResultSummary/Counters $name"
        }

        $values[$name] = $value
    }

    if ($values.failed -ne 0) {
        return "${artifact}: $($trx[0].Name) has failed $($values.failed), expected 0"
    }

    if ($values.executed -le 0) {
        return "${artifact}: $($trx[0].Name) has executed $($values.executed), expected above 0"
    }

    $Leg.Total = $values.total
    $Leg.Passed = $values.passed
    $Leg.Failed = $values.failed
    return $null
}

function ConvertTo-Instant([string] $Text) {
    $value = [DateTimeOffset]::MinValue
    if (-not [DateTimeOffset]::TryParse($Text, [System.Globalization.CultureInfo]::InvariantCulture, [System.Globalization.DateTimeStyles]::AssumeUniversal, [ref] $value)) {
        return $null
    }

    return $value
}

# D-13 and D-12: every leg green on headRefOid, each manifest on headRefOid, each leg's acceptance duration.
function Get-GateEvidence([string] $HeadSha) {
    $run = Get-CompletedRun @('--event', 'pull_request', '--commit', $HeadSha) 'pull_request'
    $violations = [System.Collections.Generic.List[string]]::new()
    if ("$(Get-Field $run 'headSha')" -cne $HeadSha) {
        $violations.Add("run $($run.url) is on headSha '$(Get-Field $run 'headSha')', expected $HeadSha")
    }

    $jobs = @(Get-Field $run 'jobs' | Where-Object { $null -ne $_ })
    $legs = [System.Collections.Generic.List[object]]::new()
    foreach ($leg in $GateLegs) {
        $name = "build-and-test ($($leg.Os), $($leg.Configuration))"
        $job = @($jobs | Where-Object { $_.name -ceq $name })
        if ($job.Count -ne 1) {
            $violations.Add("job '$name' appears $($job.Count) time(s) in run $($run.url), expected once")
            continue
        }

        if ($job[0].conclusion -cne 'success') {
            $violations.Add("job '$name' concluded '$($job[0].conclusion)' ($($job[0].url)), expected 'success'")
            continue
        }

        $legs.Add([pscustomobject]@{ Os = $leg.Os; Configuration = $leg.Configuration; Url = $job[0].url; Ticks = [long] 0 })
    }

    $e2eLegs = [System.Collections.Generic.List[object]]::new()
    foreach ($leg in $GateLegs) {
        $name = "e2e ($($leg.Os), $($leg.Configuration))"
        $job = @($jobs | Where-Object { $_.name -ceq $name })
        if ($job.Count -ne 1) {
            $violations.Add("job '$name' appears $($job.Count) time(s) in run $($run.url), expected once (D-28 (4))")
            continue
        }

        if ($job[0].conclusion -cne 'success') {
            $violations.Add("job '$name' concluded '$($job[0].conclusion)' ($($job[0].url)), expected 'success' (D-28 (4))")
            continue
        }

        $e2eLegs.Add([pscustomobject]@{ Os = $leg.Os; Configuration = $leg.Configuration; Url = $job[0].url; Total = 0; Passed = 0; Failed = 0 })
    }

    $acceptanceProcess = [System.Collections.Generic.List[object]]::new()
    foreach ($job in @($jobs | Where-Object { $_.name -cmatch '^acceptance-process\b' } | Sort-Object { $_.name })) {
        if ($job.conclusion -cne 'success') {
            $violations.Add("job '$($job.name)' concluded '$($job.conclusion)' ($($job.url)), expected 'success'")
        }

        $acceptanceProcess.Add([pscustomobject]@{ Name = $job.name; Url = $job.url })
    }

    if ($violations.Count -gt 0) { Stop-Finalize $ExitViolation $violations }

    $download = Join-Path ([System.IO.Path]::GetTempPath()) "finalize-closing-pr-$PullRequest-$([guid]::NewGuid().ToString('N'))"
    try {
        foreach ($leg in $legs) {
            $artifact = "test-results-$($leg.Os)-$($leg.Configuration)"
            $directory = Join-Path $download $artifact
            [void] (New-Item -ItemType Directory -Path $directory -Force)
            $result = Invoke-Tool 'gh' @('run', 'download', "$($run.databaseId)", '--repo', $Repo, '--name', $artifact, '--dir', $directory)
            if ($result.ExitCode -ne 0) {
                $violations.Add("${artifact}: 'gh run download' exited $($result.ExitCode)")
                continue
            }

            $manifest = @(Get-ChildItem -LiteralPath $directory -Filter 'acceptance-expected.json' -File -Recurse)
            if ($manifest.Count -ne 1) {
                $violations.Add("${artifact}: expected one acceptance-expected.json, found $($manifest.Count)")
            }
            else {
                $manifestSha = "$(Get-Field (Get-Content -LiteralPath $manifest[0].FullName -Raw | ConvertFrom-Json) 'headSha')"
                if ($manifestSha -cne $HeadSha) {
                    $violations.Add("${artifact}: acceptance-expected.json headSha is '$manifestSha', expected headRefOid $HeadSha (D-12)")
                }
            }

            $trx = Find-AcceptanceTrx $directory
            if ($trx.Count -ne 1) {
                $violations.Add("${artifact}: expected one $AcceptanceAssembly TRX, found $($trx.Count)")
                continue
            }

            $times = Select-Xml -Xml ([xml] (Get-Content -LiteralPath $trx[0].FullName -Raw)) -XPath '/t:TestRun/t:Times' -Namespace $TrxNamespace | Select-Object -First 1
            $start = if ($times) { ConvertTo-Instant $times.Node.GetAttribute('start') } else { $null }
            $finish = if ($times) { ConvertTo-Instant $times.Node.GetAttribute('finish') } else { $null }
            if ($null -eq $start -or $null -eq $finish -or $finish -lt $start) {
                $violations.Add("${artifact}: $($trx[0].Name) has no valid TestRun/Times start and finish")
                continue
            }

            $leg.Ticks = ($finish - $start).Ticks
        }

        $e2eDownload = @(Save-E2EArtifacts @($e2eLegs) "$($run.databaseId)" $download)
        foreach ($violation in $e2eDownload) { $violations.Add($violation) }
        if ($e2eDownload.Count -eq 0) {
            foreach ($leg in $e2eLegs) {
                $violation = Read-E2ELeg $leg $download
                if ($null -ne $violation) { $violations.Add($violation) }
            }
        }
    }
    finally {
        Remove-Item -LiteralPath $download -Recurse -Force -ErrorAction SilentlyContinue
    }

    if ($violations.Count -gt 0) { Stop-Finalize $ExitViolation $violations }
    return [pscustomobject]@{ HeadSha = $HeadSha; Legs = $legs; AcceptanceProcess = $acceptanceProcess; E2ELegs = $e2eLegs }
}

# --- phases ---

function Invoke-PreMerge {
    $pr = Invoke-GhJson @('pr', 'view', "$PullRequest", '--repo', $Repo, '--json', 'number,state,headRefOid,headRefName,baseRefName,body')
    if ($pr.state -cne 'OPEN') {
        Stop-Finalize $ExitViolation "PR #$PullRequest is '$($pr.state)'; -Phase PreMerge needs it OPEN"
    }

    $expected = "pr-$PullRequest"
    [void] (Invoke-Required 'git' @('fetch', '--quiet', 'origin'))
    $probe = Invoke-Tool 'git' @('cat-file', '-e', "$($pr.headRefOid)^{commit}")
    if ($probe.ExitCode -ne 0) {
        [void] (Invoke-Required 'git' @('fetch', '--quiet', 'origin', "pull/$PullRequest/head"))
    }

    $mergeBase = Invoke-Required 'git' @('merge-base', "origin/$($pr.baseRefName)", $pr.headRefOid)
    if (-not $mergeBase) {
        Stop-Finalize $ExitViolation "'git merge-base origin/$($pr.baseRefName) $($pr.headRefOid)' printed no commit"
    }

    Write-Step "merge base of origin/$($pr.baseRefName) and $($pr.headRefOid): $mergeBase"
    $closing = Get-ClosingStages (Get-StagesAt $pr.headRefOid) (Get-StagesAt $mergeBase)
    $closingIds = [string[]] @($closing | ForEach-Object Id)
    $mismatches = @($closing | Where-Object { $_.ClosedIn -cne $expected })
    $body = "$(Get-Field $pr 'body')"
    $staleBody = @()
    if ($closing.Count -gt 0) { $staleBody = Find-StaleBodyClosedIn $body $expected $closingIds }
    if ($mismatches.Count -gt 0 -or $staleBody.Count -gt 0) {
        if (-not $FixClosedIn) {
            $hint = "D-14; rerun with -FixClosedIn on a clean checkout of $($pr.headRefName)"
            Stop-Finalize $ExitViolation @(@($mismatches | ForEach-Object {
                        "stage '$($_.Id)' is closed with closedIn $(Format-Found $_.ClosedIn), expected $expected ($hint)"
                    }) + @($staleBody | ForEach-Object Value | Sort-Object -Unique | ForEach-Object {
                        "the PR body reads 'closedIn: $_', expected $expected ($hint)"
                    }))
        }

        if ($mismatches.Count -gt 0) { Repair-ClosedIn $pr $mismatches $expected $closingIds }

        # stages.yaml already reads pr-<n> (an earlier -FixClosedIn pushed it, then its body edit failed): correct the
        # body in memory only, commit nothing, and save it together with the gate evidence once every check below
        # passes, so a failed or pending check still edits nothing.
        $body = Get-CorrectedBody $body $staleBody $expected
        Write-Step "PR body: closedIn $(@($staleBody | ForEach-Object Value | Sort-Object -Unique) -join ', ') -> $expected (saved with the gate evidence)"
    }

    [void] (Get-BodyLayout $body)
    $evidence = Get-GateEvidence $pr.headRefOid

    # The gate checks (and gh run watch with -Wait) can take many minutes: re-read the PR so a push made meanwhile is
    # not recorded as the old head's evidence, and a body edit made meanwhile (a reviewed note, checklist ticks) is
    # not overwritten by the first snapshot.
    $fresh = Invoke-GhJson @('pr', 'view', "$PullRequest", '--repo', $Repo, '--json', 'state,headRefOid,body')
    if ($fresh.state -cne 'OPEN') {
        Stop-Finalize $ExitViolation "PR #$PullRequest became '$($fresh.state)' while the gate was checked; nothing edited"
    }

    if ("$($fresh.headRefOid)" -cne "$($pr.headRefOid)") {
        Stop-Finalize $ExitPending "PR #$PullRequest head moved from $($pr.headRefOid) to $($fresh.headRefOid) while the gate was checked; nothing edited, run -Phase PreMerge again once build.yml has run on the new head"
    }

    $body = "$(Get-Field $fresh 'body')"
    if ($closing.Count -gt 0) {
        $staleBody = Find-StaleBodyClosedIn $body $expected $closingIds
        if ($staleBody.Count -gt 0) {
            if (-not $FixClosedIn) {
                Stop-Finalize $ExitViolation @($staleBody | ForEach-Object Value | Sort-Object -Unique | ForEach-Object {
                        "the PR body now reads 'closedIn: $_', expected $expected (D-14; rerun with -FixClosedIn)"
                    })
            }

            $body = Get-CorrectedBody $body $staleBody $expected
        }
    }

    $layout = Get-BodyLayout $body
    $block = New-GateBlock $evidence $layout.HasNote $layout.NewLine
    Save-PrBody ($layout.Prefix + $block + $layout.Suffix)
    Write-Host "$GateBegin$block$GateEnd"
    Write-Step "PR #$PullRequest gate evidence recorded for $($pr.headRefOid)"
}

function Invoke-PostMerge {
    $pr = Invoke-GhJson @('pr', 'view', "$PullRequest", '--repo', $Repo, '--json', 'state,mergeCommit')
    if ($pr.state -cne 'MERGED') {
        Stop-Finalize $ExitViolation "PR #$PullRequest is '$($pr.state)'; -Phase PostMerge needs it MERGED"
    }

    $mergeCommit = "$(Get-Field (Get-Field $pr 'mergeCommit') 'oid')"
    if (-not $mergeCommit) { Stop-Finalize $ExitViolation "PR #$PullRequest has no mergeCommit" }

    $run = Get-CompletedRun @('--event', 'push', '--branch', 'main', '--commit', $mergeCommit) 'push'
    $comment = "$PostMergeMarker`nmergeCommit: $mergeCommit`nmainGateRun: $($run.url)`nconclusion: $($run.conclusion)`n"
    $comments = Invoke-GhJson @('pr', 'view', "$PullRequest", '--repo', $Repo, '--json', 'comments')
    $existing = @(Get-Field $comments 'comments' | ForEach-Object { "$(Get-Field $_ 'body')" -replace "`r`n", "`n" } |
            Where-Object { $_.TrimStart().StartsWith($PostMergeMarker, [System.StringComparison]::Ordinal) })
    # Only the latest marker comment counts, and only when it records this mergeCommit, run and conclusion: a rerun of
    # the same run (same URL) can turn red into green, and the PR's last post-merge record must match the exit code.
    if ($existing.Count -gt 0 -and $existing[-1].Trim() -ceq $comment.Trim()) {
        Write-Step "PR #$PullRequest already records mainGateRun $($run.url) ($($run.conclusion)); nothing posted"
    }
    else {
        $temp = [System.IO.Path]::GetTempFileName()
        try {
            Write-Utf8File $temp $comment
            [void] (Invoke-Required 'gh' @('pr', 'comment', "$PullRequest", '--repo', $Repo, '--body-file', $temp))
        }
        finally {
            Remove-Item -LiteralPath $temp -Force -ErrorAction SilentlyContinue
        }

        Write-Step "PR #$PullRequest post-merge evidence posted: mainGateRun $($run.url) ($($run.conclusion))"
    }

    if ($run.conclusion -cne 'success') {
        Stop-Finalize $ExitViolation "the main run $($run.url) on $mergeCommit concluded '$($run.conclusion)'; a follow-up PR sets the stage back to open (architecture 3.6)"
    }
}

try {
    if ($FixClosedIn -and $Phase -ne 'PreMerge') {
        Stop-Finalize $ExitViolation '-FixClosedIn applies only to -Phase PreMerge'
    }

    if ($Phase -eq 'PreMerge') { Invoke-PreMerge } else { Invoke-PostMerge }
    exit $ExitDone
}
catch {
    $exception = $_.Exception
    if ($exception -is [FinalizeExit]) {
        $prefix = if ($exception.Code -eq $ExitViolation) { 'error' } else { 'note' }
        foreach ($line in $exception.Message -split '\r?\n') { Write-Host "finalize-closing-pr: ${prefix}: $line" }
        exit $exception.Code
    }

    Write-Host "finalize-closing-pr: error: $($exception.Message)"
    exit $ExitViolation
}
