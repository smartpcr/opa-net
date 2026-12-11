# -----------------------------------------------------------------------
# <copyright file="finalize-closing-pr.Tests.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

# Regression tests for scripts/finalize-closing-pr.ps1 (Pester 5). gh, git and suiterun are shims under TestDrive:
# placed at the front of PATH: they log argv and replay canned PR JSON, run JSON, TRX and stages.yaml. The FixClosedIn
# cases use a real git repository (and a bare origin) under TestDrive: instead of the git shim. No network.
#   pwsh -c "Invoke-Pester scripts/tests/finalize-closing-pr.Tests.ps1 -Output Detailed"
# CI runs this file on the Release/ubuntu leg of build.yml, beside verify-acceptance-run.Tests.ps1.

BeforeAll {
    $script:FinalizeScript = (Resolve-Path (Join-Path $PSScriptRoot '..' 'finalize-closing-pr.ps1')).Path
    $script:Pwsh = (Get-Process -Id $PID).Path
    $script:GateBegin = '<!-- gate-evidence:begin -->'
    $script:GateEnd = '<!-- gate-evidence:end -->'
    $script:NoteBegin = '<!-- budget-overrun-note:begin -->'
    $script:NoteEnd = '<!-- budget-overrun-note:end -->'
    $script:RunUrl = 'https://github.com/smartpcr/opa-net/actions/runs/1001'
    $script:Utf8 = [System.Text.UTF8Encoding]::new($false)

    # gh: logs argv as one JSON line to gh.log; replays pr.json, run-list.json, run-view.json and artifacts/<name>/;
    # `pr view` replays pr.json; a pr.next.json then replaces it, so the next view sees an edit made meanwhile.
    # `pr edit` and `pr comment` store the body file under edits/ or comments/ and update pr.json, so a second run
    # reads what the first one wrote. An edit.fail file makes the next `pr edit` fail once.
    $script:GhShim = @'
Set-StrictMode -Off
$ErrorActionPreference = 'Continue'
$argv = @($args | ForEach-Object { "$_" })
$state = $env:FINALIZE_SHIM_STATE
Add-Content -LiteralPath (Join-Path $state 'gh.log') -Value (ConvertTo-Json -Compress -InputObject $argv)
function Get-Option([string] $Name) {
    $index = [array]::IndexOf($argv, $Name)
    if ($index -ge 0 -and $index + 1 -lt $argv.Count) { return $argv[$index + 1] }
    return $null
}

$utf8 = [System.Text.UTF8Encoding]::new($false)
$prPath = Join-Path $state 'pr.json'
function Save-Into([string] $Folder) {
    $directory = Join-Path $state $Folder
    [void] (New-Item -ItemType Directory -Path $directory -Force)
    $text = [System.IO.File]::ReadAllText((Get-Option '--body-file'), $utf8)
    $count = @(Get-ChildItem -LiteralPath $directory -File).Count + 1
    [System.IO.File]::WriteAllText((Join-Path $directory "$count.md"), $text, $utf8)
    return $text
}

switch ("$($argv[0]) $($argv[1])") {
    'pr view' {
        [System.IO.File]::ReadAllText($prPath, $utf8)
        $next = Join-Path $state 'pr.next.json'
        if (Test-Path -LiteralPath $next) { Move-Item -LiteralPath $next -Destination $prPath -Force }
        exit 0
    }
    'pr edit' {
        $fail = Join-Path $state 'edit.fail'
        if (Test-Path -LiteralPath $fail) { Remove-Item -LiteralPath $fail; [Console]::Error.WriteLine('HTTP 502'); exit 1 }
        $pr = [System.IO.File]::ReadAllText($prPath, $utf8) | ConvertFrom-Json -AsHashtable
        $pr.body = Save-Into 'edits'
        [System.IO.File]::WriteAllText($prPath, ($pr | ConvertTo-Json -Depth 10), $utf8)
        exit 0
    }
    'pr comment' {
        $pr = [System.IO.File]::ReadAllText($prPath, $utf8) | ConvertFrom-Json -AsHashtable
        $pr.comments = @($pr.comments) + @(@{ body = (Save-Into 'comments') })
        [System.IO.File]::WriteAllText($prPath, ($pr | ConvertTo-Json -Depth 10), $utf8)
        exit 0
    }
    'run list' { [System.IO.File]::ReadAllText((Join-Path $state 'run-list.json'), $utf8); exit 0 }
    'run view' { [System.IO.File]::ReadAllText((Join-Path $state 'run-view.json'), $utf8); exit 0 }
    'run watch' { exit 0 }
    'run download' {
        # As gh does: several --name values download into <dir>/<name>, one into <dir>; no matching name fails.
        $names = @(for ($i = 0; $i -lt $argv.Count - 1; $i++) { if ($argv[$i] -ceq '--name') { $argv[$i + 1] } })
        $found = @($names | Where-Object { Test-Path -LiteralPath (Join-Path $state "artifacts/$_") })
        if ($found.Count -eq 0) { [Console]::Error.WriteLine("no artifact $($names -join ', ')"); exit 1 }
        foreach ($name in $found) {
            $destination = if ($names.Count -gt 1) { Join-Path (Get-Option '--dir') $name } else { Get-Option '--dir' }
            [void] (New-Item -ItemType Directory -Path $destination -Force)
            Copy-Item -Path (Join-Path $state "artifacts/$name/*") -Destination $destination -Recurse
        }
        exit 0
    }
}

exit 9
'@

    # git: logs argv to git.log; `git merge-base` prints mmm000; `git show <rev>:<path>` replays
    # git-show/<rev with / as _>.yaml; everything else succeeds.
    $script:GitShim = @'
Set-StrictMode -Off
$ErrorActionPreference = 'Continue'
$argv = @($args | ForEach-Object { "$_" })
$state = $env:FINALIZE_SHIM_STATE
Add-Content -LiteralPath (Join-Path $state 'git.log') -Value (ConvertTo-Json -Compress -InputObject $argv)
if ($argv[0] -eq 'merge-base') { 'mmm000'; exit 0 }
if ($argv[0] -eq 'show') {
    $revision = ($argv[1] -split ':', 2)[0]
    $file = Join-Path $state "git-show/$($revision -replace '[\\/]', '_').yaml"
    if (-not (Test-Path -LiteralPath $file)) { exit 128 }
    [System.IO.File]::ReadAllText($file)
}

exit 0
'@

    # suiterun: logs argv to suiterun.log and exits with the content of suiterun.exit (default 0).
    $script:SuiterunShim = @'
Set-StrictMode -Off
$state = $env:FINALIZE_SHIM_STATE
Add-Content -LiteralPath (Join-Path $state 'suiterun.log') -Value (ConvertTo-Json -Compress -InputObject @($args | ForEach-Object { "$_" }))
$exitFile = Join-Path $state 'suiterun.exit'
exit $(if (Test-Path -LiteralPath $exitFile) { [int] (Get-Content -LiteralPath $exitFile -Raw) } else { 0 })
'@

    function Write-Text([string] $Path, [string] $Text) {
        [void] (New-Item -ItemType Directory -Path (Split-Path -Parent $Path) -Force)
        [System.IO.File]::WriteAllText($Path, $Text, $script:Utf8)
    }

    function Write-Json([string] $Path, [object] $Value) {
        Write-Text $Path (ConvertTo-Json -InputObject $Value -Depth 10)
    }

    # A two-stage ledger; stage-h0's status and closedIn vary, stage-h1 stays open with closedIn: null.
    function New-StagesYaml([string] $H0Status = 'open', [string] $H0ClosedIn = 'null') {
        return @"
# test ledger
stages:
  - id: stage-h0
    kind: harness
    status: $H0Status
    closedIn: $H0ClosedIn
    needs: []
    owes: 0
    provides: [core.*, wait, case.begin, case.end]
  - id: stage-h1
    kind: harness
    status: open
    closedIn: null
    needs: [stage-h0]
    owes: 1
    provides: [engine.eval]

"@
    }

    function New-Body([string] $Block = 'pending-ci', [string] $Extra = '') {
        return "## Evidence`n`nstage: stage-h0`nclosedIn: pr-97`n`n$script:GateBegin$Block$script:GateEnd`n$Extra`nTrailing text.`n"
    }

    # A fresh scenario directory with the shims under bin/ (gh, suiterun) and bin-git/ (git).
    function New-Scenario {
        $state = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        Write-Text (Join-Path $state 'bin/gh.ps1') $script:GhShim
        Write-Text (Join-Path $state 'bin/suiterun.ps1') $script:SuiterunShim
        Write-Text (Join-Path $state 'bin-git/git.ps1') $script:GitShim
        return $state
    }

    function Set-Pr([string] $State, [hashtable] $Fields, [string] $File = 'pr.json') {
        $pr = [ordered]@{
            number = 97; state = 'OPEN'; headRefOid = 'hhh111'; headRefName = 'ws/stage-h0'; baseRefName = 'main'
            body = (New-Body); comments = @(); mergeCommit = $null
        }
        foreach ($key in $Fields.Keys) { $pr[$key] = $Fields[$key] }
        Write-Json (Join-Path $State $File) $pr
    }

    # $Base is stages.yaml at the merge base (mmm000); $BaseTip, when given, at origin/main.
    function Set-Stages([string] $State, [string] $Base, [string] $Head, [string] $HeadSha = 'hhh111', [string] $BaseTip) {
        Write-Text (Join-Path $State 'git-show/mmm000.yaml') $Base
        Write-Text (Join-Path $State "git-show/$HeadSha.yaml") $Head
        if ($BaseTip) { Write-Text (Join-Path $State 'git-show/origin_main.yaml') $BaseTip }
    }

    function New-Trx([double] $Seconds, [string] $Assembly = 'opanet.acceptance.mstest.dll', [int] $Total = 1, [int] $Passed = 1, [int] $Failed = 0) {
        $start = [DateTimeOffset]::new(2026, 12, 8, 10, 0, 0, [TimeSpan]::Zero)
        $finish = $start.AddSeconds($Seconds)
        return @"
<?xml version="1.0" encoding="utf-8"?>
<TestRun id="$([guid]::NewGuid())" name="sample" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Times creation="$($start.ToString('o'))" queuing="$($start.ToString('o'))" start="$($start.ToString('o'))" finish="$($finish.ToString('o'))" />
  <TestDefinitions><UnitTest name="t" storage="/repo/bin/release/net10.0/$Assembly" id="$([guid]::NewGuid())"><TestMethod codeBase="/repo/$Assembly" className="C" name="t" /></UnitTest></TestDefinitions>
  <ResultSummary outcome="Completed"><Counters total="$Total" executed="$($Passed + $Failed)" passed="$Passed" failed="$Failed" error="0" notExecuted="$($Total - $Passed - $Failed)" /></ResultSummary>
</TestRun>
"@
    }

    # A completed pull_request run 1001 on $HeadSha (plus an older failed run 900 that must not be picked) whose four
    # build-and-test jobs concluded success unless $Conclusions overrides one ("os configuration" -> conclusion), and
    # whose four e2e jobs (Stage 5.7, job/11 to job/14) concluded success unless $E2EConclusions overrides one;
    # -NoE2E leaves the e2e jobs out.
    function Set-Run([string] $State, [string] $HeadSha = 'hhh111', [string] $Status = 'completed', [hashtable] $Conclusions = @{},
        [object[]] $ExtraJobs = @(), [string] $Event = 'pull_request', [string] $RunConclusion = 'success', [hashtable] $E2EConclusions = @{}, [switch] $NoE2E) {
        $older = [ordered]@{ databaseId = 900; status = 'completed'; conclusion = 'failure'; url = 'https://github.com/smartpcr/opa-net/actions/runs/900'; headSha = $HeadSha }
        $latest = [ordered]@{ databaseId = 1001; status = $Status; conclusion = $(if ($Status -eq 'completed') { $RunConclusion } else { '' }); url = $script:RunUrl; headSha = $HeadSha }
        Write-Json (Join-Path $State 'run-list.json') @($latest, $older)
        $jobs = [System.Collections.Generic.List[object]]::new()
        $number = 1
        foreach ($os in 'ubuntu-latest', 'windows-latest') {
            foreach ($configuration in 'Debug', 'Release') {
                $conclusion = if ($Conclusions.ContainsKey("$os $configuration")) { $Conclusions["$os $configuration"] } else { 'success' }
                $jobs.Add([ordered]@{ name = "build-and-test ($os, $configuration)"; status = 'completed'; conclusion = $conclusion; url = "$script:RunUrl/job/$number" })
                if (-not $NoE2E) {
                    $conclusion = if ($E2EConclusions.ContainsKey("$os $configuration")) { $E2EConclusions["$os $configuration"] } else { 'success' }
                    $jobs.Add([ordered]@{ name = "e2e ($os, $configuration)"; status = 'completed'; conclusion = $conclusion; url = "$script:RunUrl/job/$($number + 10)" })
                }

                $number++
            }
        }

        $jobs.Add([ordered]@{ name = 'playwright'; status = 'completed'; conclusion = 'failure'; url = "$script:RunUrl/job/90" })
        foreach ($job in $ExtraJobs) { $jobs.Add($job) }
        Write-Json (Join-Path $State 'run-view.json') ([ordered]@{
                databaseId = 1001; status = 'completed'; conclusion = $RunConclusion; url = $script:RunUrl; headSha = $HeadSha; jobs = $jobs.ToArray()
            })
    }

    # The four test-results artifacts: each an acceptance-expected.json on $ManifestSha (per-leg override in
    # $ManifestShas), the acceptance TRX $Seconds apart (per-leg override in $Durations), and an unrelated TRX. And the
    # four e2e-results artifacts (Stage 5.7): each one OpaNet.E2E.Tests TRX with total 351, passed 348 and failed 0
    # (per-leg failed count in $E2EFailed); a leg in $NoE2ETrx holds only an unrelated TRX.
    function Set-Artifacts([string] $State, [string] $ManifestSha = 'hhh111', [hashtable] $ManifestShas = @{}, [hashtable] $Durations = @{},
        [hashtable] $E2EFailed = @{}, [string[]] $NoE2ETrx = @()) {
        $defaults = @{ 'ubuntu-latest Debug' = 240; 'ubuntu-latest Release' = 300; 'windows-latest Debug' = 360; 'windows-latest Release' = 420 }
        foreach ($leg in $defaults.Keys) {
            $os, $configuration = $leg -split ' '
            $directory = Join-Path $State "artifacts/test-results-$os-$configuration"
            $sha = if ($ManifestShas.ContainsKey($leg)) { $ManifestShas[$leg] } else { $ManifestSha }
            $seconds = if ($Durations.ContainsKey($leg)) { $Durations[$leg] } else { $defaults[$leg] }
            Write-Json (Join-Path $directory 'acceptance-expected.json') ([ordered]@{ schema = 'opanet-acceptance-expected/v1'; selection = 'gate'; headSha = $sha; ledgerCases = 0 })
            Write-Text (Join-Path $directory 'runner_acceptance.trx') (New-Trx $seconds)
            Write-Text (Join-Path $directory 'runner_runtime.trx') (New-Trx 5000 'opanet.runtime.tests.dll')

            $e2e = Join-Path $State "artifacts/e2e-results-$os-$configuration"
            if ($NoE2ETrx -contains $leg) {
                Write-Text (Join-Path $e2e 'runner_other.trx') (New-Trx 30 'opanet.runtime.tests.dll')
            }
            else {
                $failed = if ($E2EFailed.ContainsKey($leg)) { $E2EFailed[$leg] } else { 0 }
                Write-Text (Join-Path $e2e 'runner_e2e.trx') (New-Trx 2000 'OpaNet.E2E.Tests.dll' -Total 351 -Passed (348 - $failed) -Failed $failed)
            }
        }
    }

    # A PreMerge scenario that passes the closedIn check: stage-h0 closes in pr-97 at head.
    function New-GreenScenario([hashtable] $Durations = @{}, [string] $Body = (New-Body)) {
        $state = New-Scenario
        Set-Pr $state @{ body = $Body }
        Set-Stages $state (New-StagesYaml) (New-StagesYaml 'closed' 'pr-97')
        Set-Run $state
        Set-Artifacts $state -Durations $Durations
        return $state
    }

    # Runs the script in a child pwsh with the scenario's shims first on PATH (bin-git too, unless -RealGit).
    function Invoke-Finalize([string] $State, [string[]] $Arguments, [string] $WorkingDirectory = $State, [switch] $RealGit) {
        $bins = @(Join-Path $State 'bin')
        if (-not $RealGit) { $bins += Join-Path $State 'bin-git' }
        $savedPath = $env:PATH
        $env:PATH = (@($bins) + $savedPath) -join [System.IO.Path]::PathSeparator
        $env:FINALIZE_SHIM_STATE = $State
        Push-Location -LiteralPath $WorkingDirectory
        try {
            $lines = @(& $script:Pwsh -NoProfile -NonInteractive -File $script:FinalizeScript @Arguments 2>&1 | ForEach-Object { "$_" })
            $exitCode = $LASTEXITCODE
        }
        finally {
            Pop-Location
            $env:PATH = $savedPath
            Remove-Item Env:FINALIZE_SHIM_STATE -ErrorAction SilentlyContinue
        }

        return [pscustomobject]@{ ExitCode = $exitCode; Output = ($lines -join "`n") }
    }

    function Get-Calls([string] $State, [string] $Tool = 'gh') {
        $log = Join-Path $State "$Tool.log"
        if (-not (Test-Path -LiteralPath $log)) { return , @() }
        $calls = [System.Collections.Generic.List[object]]::new()
        foreach ($line in Get-Content -LiteralPath $log) { $calls.Add([string[]] @($line | ConvertFrom-Json)) }
        return , $calls.ToArray()
    }

    function Get-CallsOf([string] $State, [string] $Command) {
        $calls = [System.Collections.Generic.List[object]]::new()
        foreach ($call in (Get-Calls $State)) { if ("$($call[0]) $($call[1])" -eq $Command) { $calls.Add($call) } }
        return , $calls.ToArray()
    }

    # The bodies passed to `gh pr edit` (or `gh pr comment`), in call order, as raw bytes decoded once.
    function Get-Written([string] $State, [string] $Folder = 'edits') {
        $directory = Join-Path $State $Folder
        if (-not (Test-Path -LiteralPath $directory)) { return , @() }
        return , @(Get-ChildItem -LiteralPath $directory -File | Sort-Object { [int] $_.BaseName } |
                ForEach-Object { [System.IO.File]::ReadAllText($_.FullName, $script:Utf8) })
    }

    function Get-Block([string] $Body) {
        $start = $Body.IndexOf($script:GateBegin) + $script:GateBegin.Length
        return $Body.Substring($start, $Body.IndexOf($script:GateEnd) - $start)
    }

    function Invoke-Git([string] $Directory, [string[]] $Arguments) {
        $location = if ($Directory.EndsWith('.git')) { @('--git-dir', $Directory) } else { @('-C', $Directory) }
        $output = @(& git @location @Arguments 2>&1 | ForEach-Object { "$_" })
        if ($LASTEXITCODE -ne 0) { throw "git $($Arguments -join ' ') failed: $($output -join "`n")" }
        return ($output -join "`n")
    }
}
Describe 'finalize-closing-pr.ps1 -Phase PreMerge: closedIn (D-14)' {
    It 'refuses a mismatched closedIn, naming the stage, the found value and pr-<n>, and edits nothing' {
        $state = New-Scenario
        Set-Pr $state @{}
        Set-Stages $state (New-StagesYaml) (New-StagesYaml 'closed' 'pr-96')

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match "stage 'stage-h0'"
        $result.Output | Should -Match 'pr-96'
        $result.Output | Should -Match 'pr-97'
        (Get-CallsOf $state 'pr edit').Count | Should -Be 0
        (Get-CallsOf $state 'run list').Count | Should -Be 0
        @((Get-Calls $state 'git') | Where-Object { $_[0] -eq 'merge-base' } | ForEach-Object { $_ -join ' ' }) |
            Should -Be @('merge-base origin/main hhh111')
        @((Get-Calls $state 'git') | Where-Object { $_[0] -eq 'show' } | ForEach-Object { $_[1] }) |
            Should -Be @('hhh111:tests/bdd/stages.yaml', 'mmm000:tests/bdd/stages.yaml')
    }

    It 'ignores a stage that was already closed at the base' {
        $state = New-GreenScenario
        Set-Stages $state (New-StagesYaml 'closed' 'pr-12') (New-StagesYaml 'closed' 'pr-12')

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 0 -Because $result.Output
    }

    It 'checks a re-closure: a stage closed at base and at head with a different closedIn (D-15)' {
        $state = New-Scenario
        Set-Pr $state @{ number = 99; body = "stage: stage-h0`nclosedIn: pr-98`n`n$script:GateBegin" + "pending-ci$script:GateEnd`n" }
        Set-Stages $state (New-StagesYaml 'closed' 'pr-96') (New-StagesYaml 'closed' 'pr-98')

        $result = Invoke-Finalize $state @('-PullRequest', '99', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match 'stages closed by this PR: stage-h0'
        $result.Output | Should -Match "stage 'stage-h0' is closed with closedIn pr-98, expected pr-99"
        (Get-CallsOf $state 'pr edit').Count | Should -Be 0
        (Get-CallsOf $state 'run list').Count | Should -Be 0
    }

    It 'does not treat a stage closed with the same closedIn at base and at head as closed by the PR' {
        $state = New-GreenScenario
        Set-Pr $state @{ number = 99 }
        Set-Stages $state (New-StagesYaml 'closed' 'pr-96') (New-StagesYaml 'closed' 'pr-96')

        $result = Invoke-Finalize $state @('-PullRequest', '99', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 0 -Because $result.Output
        $result.Output | Should -Match 'stages closed by this PR: \(none\)'
        $result.Output | Should -Not -Match "stage 'stage-h0'"
        $result.Output | Should -Not -Match 'expected pr-99'
    }

    It 'reads the base at the merge base: a stage the base branch re-closed after the PR branched is not closed by the PR' {
        $state = New-GreenScenario
        Set-Pr $state @{ number = 99; body = "## Evidence`n`n$script:GateBegin" + "pending-ci$script:GateEnd`n" }
        Set-Stages $state (New-StagesYaml 'closed' 'pr-96') (New-StagesYaml 'closed' 'pr-96') -BaseTip (New-StagesYaml 'closed' 'pr-98')

        $result = Invoke-Finalize $state @('-PullRequest', '99', '-Phase', 'PreMerge', '-FixClosedIn')

        $result.ExitCode | Should -Be 0 -Because $result.Output
        $result.Output | Should -Match 'stages closed by this PR: \(none\)'
        $result.Output | Should -Not -Match "stage 'stage-h0'"
        @((Get-Calls $state 'git') | Where-Object { $_[0] -eq 'show' } | ForEach-Object { $_[1] }) |
            Should -Not -Contain 'origin/main:tests/bdd/stages.yaml'
        @((Get-Calls $state 'git') | Where-Object { $_ -contains 'commit' -or $_ -contains 'push' }).Count | Should -Be 0
        (Get-Calls $state 'suiterun').Count | Should -Be 0
    }

    It 'refuses a stale PR body closedIn; -FixClosedIn edits nothing until the gate passes, then saves body and evidence once' {
        $note = "$script:NoteBegin`nhistory: closedIn: pr-5`n$script:NoteEnd"
        $body = "stage: stage-h0`nclosedIn: pr-96`n$note`n`n$script:GateBegin" + "pending-ci$script:GateEnd`n"
        $state = New-GreenScenario -Body $body
        $fix = @('-PullRequest', '97', '-Phase', 'PreMerge', '-FixClosedIn')

        $refused = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')
        Set-Run $state -Status 'in_progress'
        $pending = Invoke-Finalize $state $fix
        Set-Run $state -Conclusions @{ 'windows-latest Release' = 'failure' }
        $red = Invoke-Finalize $state $fix
        Set-Pr $state @{ body = $body.Replace($script:GateEnd, '') }
        Set-Run $state
        $noMarkers = Invoke-Finalize $state $fix

        $refused.ExitCode | Should -Be 1 -Because $refused.Output
        $refused.Output | Should -Match "the PR body reads 'closedIn: pr-96', expected pr-97"
        $pending.ExitCode | Should -Be 2 -Because $pending.Output
        $red.ExitCode | Should -Be 1 -Because $red.Output
        $noMarkers.ExitCode | Should -Be 1 -Because $noMarkers.Output
        (Get-CallsOf $state 'pr edit').Count | Should -Be 0 -Because 'no PR write before every check passes'

        Set-Pr $state @{ body = $body }
        $fixed = Invoke-Finalize $state $fix

        $fixed.ExitCode | Should -Be 0 -Because $fixed.Output
        $edits = Get-Written $state
        $edits.Count | Should -Be 1 -Because 'the closedIn correction is saved together with the gate evidence'
        $edits[0].Replace((Get-Block $edits[0]), 'pending-ci') | Should -BeExactly $body.Replace('closedIn: pr-96', 'closedIn: pr-97')
        $edits[0] | Should -Match 'headSha: hhh111'
        $edits[0].Contains($note) | Should -BeTrue
        @((Get-Calls $state 'git') | Where-Object { $_ -contains 'commit' -or $_ -contains 'push' }).Count | Should -Be 0
        (Get-Calls $state 'suiterun').Count | Should -Be 0
    }

    It 'leaves a closedIn cited for another stage alone, flagging and fixing only the closing stage''s record' {
        $history = "needs stage-pg-01 (closedIn: pr-95)`n`nstage: stage-pg-01`nclosedIn: pr-95`n"
        $current = "stage: stage-h0`nclosedIn: pr-97`n$history`n$script:GateBegin" + "pending-ci$script:GateEnd`n"
        $stale = $current.Replace('closedIn: pr-97', 'closedIn: pr-96')
        $state = New-GreenScenario -Body $current

        $plain = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $plain.ExitCode | Should -Be 0 -Because "pr-95 belongs to stage-pg-01, which this PR does not close: $($plain.Output)"
        $edits = Get-Written $state
        $edits[0].Replace((Get-Block $edits[0]), 'pending-ci') | Should -BeExactly $current

        Set-Pr $state @{ body = $stale }
        $refused = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')
        $fixed = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge', '-FixClosedIn')

        $refused.ExitCode | Should -Be 1 -Because $refused.Output
        $refused.Output | Should -Match "the PR body reads 'closedIn: pr-96', expected pr-97"
        $refused.Output | Should -Not -Match 'pr-95'
        $fixed.ExitCode | Should -Be 0 -Because $fixed.Output
        $edits = Get-Written $state
        $edits.Count | Should -Be 2
        $edits[1].Replace((Get-Block $edits[1]), 'pending-ci') | Should -BeExactly $current -Because 'only stage-h0''s closedIn is rewritten'
    }

    Context 'with -FixClosedIn on a real git checkout' {
        BeforeEach {
            $script:State = New-Scenario
            $script:Origin = Join-Path $script:State 'origin.git'
            $script:Work = Join-Path $script:State 'work'
            [void] (Invoke-Git $script:State @('init', '--quiet', '--bare', '-b', 'main', $script:Origin))
            [void] (Invoke-Git $script:State @('init', '--quiet', '-b', 'main', $script:Work))
            foreach ($setting in @('user.name=finalize-test', 'user.email=finalize-test@example.invalid', 'core.autocrlf=false', 'commit.gpgsign=false')) {
                $key, $value = $setting -split '=', 2
                [void] (Invoke-Git $script:Work @('config', $key, $value))
            }

            $script:StagesFile = Join-Path $script:Work 'tests/bdd/stages.yaml'
            Write-Text $script:StagesFile (New-StagesYaml)
            [void] (Invoke-Git $script:Work @('add', '.'))
            [void] (Invoke-Git $script:Work @('commit', '--quiet', '-m', 'base'))
            [void] (Invoke-Git $script:Work @('remote', 'add', 'origin', $script:Origin))
            [void] (Invoke-Git $script:Work @('push', '--quiet', 'origin', 'main'))
            [void] (Invoke-Git $script:Work @('checkout', '--quiet', '-b', 'ws/stage-h0'))
            Write-Text $script:StagesFile (New-StagesYaml 'closed' 'pr-96')
            [void] (Invoke-Git $script:Work @('commit', '--quiet', '-am', 'close stage-h0'))
            [void] (Invoke-Git $script:Work @('push', '--quiet', 'origin', 'ws/stage-h0'))
            $script:HeadSha = Invoke-Git $script:Work @('rev-parse', 'HEAD')
            $script:Before = [System.IO.File]::ReadAllText($script:StagesFile)
            Set-Pr $script:State @{ headRefOid = $script:HeadSha; body = "stage: stage-h0`nclosedIn: pr-96`n`n$script:GateBegin" + "pending-ci$script:GateEnd`n" }
        }

        It 'rewrites only the closing stage''s closedIn line and the PR body, checks the ledger, commits, pushes and exits 3' {
            $result = Invoke-Finalize $script:State @('-PullRequest', '97', '-Phase', 'PreMerge', '-FixClosedIn') -WorkingDirectory $script:Work -RealGit

            $result.ExitCode | Should -Be 3 -Because $result.Output
            $before = $script:Before -split "`r?`n"
            $after = [System.IO.File]::ReadAllText($script:StagesFile) -split "`r?`n"
            $after.Count | Should -Be $before.Count
            $changed = @(0..($before.Count - 1) | Where-Object { $before[$_] -cne $after[$_] })
            $changed.Count | Should -Be 1
            $before[$changed[0]] | Should -Be '    closedIn: pr-96'
            $after[$changed[0]] | Should -Be '    closedIn: pr-97'
            $after[$changed[0] - 3] | Should -Be '  - id: stage-h0'
            ($after | Where-Object { $_ -match 'closedIn: null' }).Count | Should -Be 1 -Because 'stage-h1 keeps closedIn: null'

            $edits = Get-Written $script:State
            $edits.Count | Should -Be 1
            $edits[0] | Should -Match 'closedIn: pr-97'
            $edits[0] | Should -Not -Match 'pr-96'
            (Get-Calls $script:State 'suiterun') | ForEach-Object { $_ -join ' ' } | Should -Be 'ledger check'

            Invoke-Git $script:Work @('log', '-1', '--format=%s') | Should -Be 'fix(stages): closedIn pr-97'
            Invoke-Git $script:Work @('status', '--porcelain') | Should -BeNullOrEmpty
            Invoke-Git $script:Origin @('rev-parse', 'refs/heads/ws/stage-h0') | Should -Be (Invoke-Git $script:Work @('rev-parse', 'HEAD'))
            (Get-CallsOf $script:State 'run list').Count | Should -Be 0
        }

        It 'restores stages.yaml and commits nothing when suiterun ledger check fails' {
            Write-Text (Join-Path $script:State 'suiterun.exit') '1'

            $result = Invoke-Finalize $script:State @('-PullRequest', '97', '-Phase', 'PreMerge', '-FixClosedIn') -WorkingDirectory $script:Work -RealGit

            $result.ExitCode | Should -Be 1 -Because $result.Output
            [System.IO.File]::ReadAllText($script:StagesFile) | Should -BeExactly $script:Before
            Invoke-Git $script:Work @('rev-parse', 'HEAD') | Should -Be $script:HeadSha
            Invoke-Git $script:Origin @('rev-parse', 'refs/heads/ws/stage-h0') | Should -Be $script:HeadSha
            (Get-CallsOf $script:State 'pr edit').Count | Should -Be 0
        }

        It 'refuses a dirty checkout and touches nothing' {
            Add-Content -LiteralPath (Join-Path $script:Work 'stray.txt') -Value 'x'

            $result = Invoke-Finalize $script:State @('-PullRequest', '97', '-Phase', 'PreMerge', '-FixClosedIn') -WorkingDirectory $script:Work -RealGit

            $result.ExitCode | Should -Be 1 -Because $result.Output
            $result.Output | Should -Match 'clean checkout'
            [System.IO.File]::ReadAllText($script:StagesFile) | Should -BeExactly $script:Before
            (Get-Calls $script:State 'suiterun').Count | Should -Be 0
            (Get-CallsOf $script:State 'pr edit').Count | Should -Be 0
        }

        It 'completes a PR body edit that failed after the push on a -FixClosedIn rerun, without another commit' {
            Write-Text (Join-Path $script:State 'edit.fail') '1'

            $first = Invoke-Finalize $script:State @('-PullRequest', '97', '-Phase', 'PreMerge', '-FixClosedIn') -WorkingDirectory $script:Work -RealGit

            $first.ExitCode | Should -Be 1 -Because $first.Output
            $first.Output | Should -Match 'committed and pushed'
            $fixedHead = Invoke-Git $script:Work @('rev-parse', 'HEAD')
            $fixedHead | Should -Not -Be $script:HeadSha
            Invoke-Git $script:Origin @('rev-parse', 'refs/heads/ws/stage-h0') | Should -Be $fixedHead
            (Get-Written $script:State).Count | Should -Be 0

            # GitHub now reports the pushed head, whose gate run has not completed yet.
            $pr = [System.IO.File]::ReadAllText((Join-Path $script:State 'pr.json')) | ConvertFrom-Json -AsHashtable
            $pr.headRefOid = $fixedHead
            Write-Json (Join-Path $script:State 'pr.json') $pr
            Set-Run $script:State -HeadSha $fixedHead -Status 'in_progress'

            $plain = Invoke-Finalize $script:State @('-PullRequest', '97', '-Phase', 'PreMerge') -WorkingDirectory $script:Work -RealGit
            $retry = Invoke-Finalize $script:State @('-PullRequest', '97', '-Phase', 'PreMerge', '-FixClosedIn') -WorkingDirectory $script:Work -RealGit

            $plain.ExitCode | Should -Be 1 -Because $plain.Output
            $plain.Output | Should -Match "the PR body reads 'closedIn: pr-96', expected pr-97"
            $retry.ExitCode | Should -Be 2 -Because "the new head's run is still in progress: $($retry.Output)"
            (Get-CallsOf $script:State 'pr edit').Count | Should -Be 1 -Because 'only the failed edit of the first run; a pending gate edits nothing'

            Set-Run $script:State -HeadSha $fixedHead
            Set-Artifacts $script:State -ManifestSha $fixedHead
            $green = Invoke-Finalize $script:State @('-PullRequest', '97', '-Phase', 'PreMerge', '-FixClosedIn') -WorkingDirectory $script:Work -RealGit

            $green.ExitCode | Should -Be 0 -Because $green.Output
            Invoke-Git $script:Work @('rev-parse', 'HEAD') | Should -Be $fixedHead
            Invoke-Git $script:Origin @('rev-parse', 'refs/heads/ws/stage-h0') | Should -Be $fixedHead
            $edits = Get-Written $script:State
            $edits.Count | Should -Be 1
            $edits[0] | Should -Match 'closedIn: pr-97'
            $edits[0] | Should -Not -Match 'pr-96'
            $edits[0] | Should -Match "headSha: $fixedHead"
            (Get-Calls $script:State 'suiterun').Count | Should -Be 1 -Because 'only the first run changed stages.yaml'
        }
    }

    Context 'with -FixClosedIn on a re-closure in a real git checkout (D-15)' {
        It 'rewrites only the re-closed stage''s closedIn line to pr-<n>, commits, pushes and exits 3' {
            $state = New-Scenario
            $origin = Join-Path $state 'origin.git'
            $work = Join-Path $state 'work'
            [void] (Invoke-Git $state @('init', '--quiet', '--bare', '-b', 'main', $origin))
            [void] (Invoke-Git $state @('init', '--quiet', '-b', 'main', $work))
            foreach ($setting in @('user.name=finalize-test', 'user.email=finalize-test@example.invalid', 'core.autocrlf=false', 'commit.gpgsign=false')) {
                $key, $value = $setting -split '=', 2
                [void] (Invoke-Git $work @('config', $key, $value))
            }

            $stagesFile = Join-Path $work 'tests/bdd/stages.yaml'
            Write-Text $stagesFile (New-StagesYaml 'closed' 'pr-96')
            [void] (Invoke-Git $work @('add', '.'))
            [void] (Invoke-Git $work @('commit', '--quiet', '-m', 'base: stage-h0 closed in pr-96'))
            [void] (Invoke-Git $work @('remote', 'add', 'origin', $origin))
            [void] (Invoke-Git $work @('push', '--quiet', 'origin', 'main'))
            [void] (Invoke-Git $work @('checkout', '--quiet', '-b', 'ws/stage-h0'))
            Write-Text $stagesFile (New-StagesYaml 'closed' 'pr-98')
            [void] (Invoke-Git $work @('commit', '--quiet', '-am', 'reclose stage-h0'))
            [void] (Invoke-Git $work @('push', '--quiet', 'origin', 'ws/stage-h0'))
            $before = [System.IO.File]::ReadAllText($stagesFile) -split "`r?`n"
            Set-Pr $state @{
                number = 99; headRefOid = (Invoke-Git $work @('rev-parse', 'HEAD'))
                body = "stage: stage-h0`nclosedIn: pr-98`n`n$script:GateBegin" + "pending-ci$script:GateEnd`n"
            }

            $result = Invoke-Finalize $state @('-PullRequest', '99', '-Phase', 'PreMerge', '-FixClosedIn') -WorkingDirectory $work -RealGit

            $result.ExitCode | Should -Be 3 -Because $result.Output
            $after = [System.IO.File]::ReadAllText($stagesFile) -split "`r?`n"
            $after.Count | Should -Be $before.Count
            $changed = @(0..($before.Count - 1) | Where-Object { $before[$_] -cne $after[$_] })
            $changed.Count | Should -Be 1
            $before[$changed[0]] | Should -Be '    closedIn: pr-98'
            $after[$changed[0]] | Should -Be '    closedIn: pr-99'
            $after[$changed[0] - 3] | Should -Be '  - id: stage-h0'
            $edits = Get-Written $state
            $edits.Count | Should -Be 1
            $edits[0] | Should -Match 'closedIn: pr-99'
            $edits[0] | Should -Not -Match 'pr-98'
            Invoke-Git $work @('log', '-1', '--format=%s') | Should -Be 'fix(stages): closedIn pr-99'
            Invoke-Git $origin @('rev-parse', 'refs/heads/ws/stage-h0') | Should -Be (Invoke-Git $work @('rev-parse', 'HEAD'))
        }
    }

    Context 'with -FixClosedIn when the base branch re-closed a stage after the PR branched, in a real git checkout' {
        It 'reads the merge base, closes nothing, leaves stages.yaml alone and records the gate evidence' {
            $state = New-Scenario
            $origin = Join-Path $state 'origin.git'
            $work = Join-Path $state 'work'
            [void] (Invoke-Git $state @('init', '--quiet', '--bare', '-b', 'main', $origin))
            [void] (Invoke-Git $state @('init', '--quiet', '-b', 'main', $work))
            foreach ($setting in @('user.name=finalize-test', 'user.email=finalize-test@example.invalid', 'core.autocrlf=false', 'commit.gpgsign=false')) {
                $key, $value = $setting -split '=', 2
                [void] (Invoke-Git $work @('config', $key, $value))
            }

            $stagesFile = Join-Path $work 'tests/bdd/stages.yaml'
            Write-Text $stagesFile (New-StagesYaml 'closed' 'pr-96')
            [void] (Invoke-Git $work @('add', '.'))
            [void] (Invoke-Git $work @('commit', '--quiet', '-m', 'base: stage-h0 closed in pr-96'))
            [void] (Invoke-Git $work @('remote', 'add', 'origin', $origin))
            [void] (Invoke-Git $work @('push', '--quiet', 'origin', 'main'))
            [void] (Invoke-Git $work @('checkout', '--quiet', '-b', 'ws/other'))
            Write-Text (Join-Path $work 'other.txt') 'unrelated'
            [void] (Invoke-Git $work @('add', '.'))
            [void] (Invoke-Git $work @('commit', '--quiet', '-m', 'unrelated change'))
            [void] (Invoke-Git $work @('push', '--quiet', 'origin', 'ws/other'))
            $headSha = Invoke-Git $work @('rev-parse', 'HEAD')
            [void] (Invoke-Git $work @('checkout', '--quiet', 'main'))
            Write-Text $stagesFile (New-StagesYaml 'closed' 'pr-98')
            [void] (Invoke-Git $work @('commit', '--quiet', '-am', 'main re-closes stage-h0 in pr-98'))
            [void] (Invoke-Git $work @('push', '--quiet', 'origin', 'main'))
            [void] (Invoke-Git $work @('checkout', '--quiet', 'ws/other'))
            $before = [System.IO.File]::ReadAllText($stagesFile)
            Set-Pr $state @{ number = 99; headRefOid = $headSha; headRefName = 'ws/other'; body = "## Evidence`n`n$script:GateBegin" + "pending-ci$script:GateEnd`n" }
            Set-Run $state -HeadSha $headSha
            Set-Artifacts $state -ManifestSha $headSha

            $result = Invoke-Finalize $state @('-PullRequest', '99', '-Phase', 'PreMerge', '-FixClosedIn') -WorkingDirectory $work -RealGit

            $result.ExitCode | Should -Be 0 -Because $result.Output
            $result.Output | Should -Match 'stages closed by this PR: \(none\)'
            $result.Output | Should -Not -Match "stage 'stage-h0'"
            [System.IO.File]::ReadAllText($stagesFile) | Should -BeExactly $before
            Invoke-Git $work @('rev-parse', 'HEAD') | Should -Be $headSha
            Invoke-Git $origin @('rev-parse', 'refs/heads/ws/other') | Should -Be $headSha
            (Get-Calls $state 'suiterun').Count | Should -Be 0
            $edits = Get-Written $state
            $edits.Count | Should -Be 1
            $edits[0] | Should -Match "headSha: $headSha"
            $edits[0] | Should -Not -Match 'closedIn'
        }
    }
}

Describe 'finalize-closing-pr.ps1 -Phase PreMerge: gate evidence (D-13)' {
    It 'fills the gate-evidence block from four green legs, and a rerun writes an identical body' {
        $state = New-GreenScenario

        $first = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')
        $second = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $first.ExitCode | Should -Be 0 -Because $first.Output
        $second.ExitCode | Should -Be 0 -Because $second.Output
        $edits = Get-Written $state
        $edits.Count | Should -Be 2
        $edits[1] | Should -BeExactly $edits[0]
        Get-Block $edits[0] | Should -BeExactly (@(
                ''
                'headSha: hhh111'
                'gateRuns[]:'
                "  - { os: ubuntu-latest, configuration: Debug, url: $script:RunUrl/job/1 }"
                "  - { os: ubuntu-latest, configuration: Release, url: $script:RunUrl/job/2 }"
                "  - { os: windows-latest, configuration: Debug, url: $script:RunUrl/job/3 }"
                "  - { os: windows-latest, configuration: Release, url: $script:RunUrl/job/4 }"
                'gateDurations[]:'
                '  - { os: ubuntu-latest, configuration: Debug, seconds: 240 }'
                '  - { os: ubuntu-latest, configuration: Release, seconds: 300 }'
                '  - { os: windows-latest, configuration: Debug, seconds: 360 }'
                '  - { os: windows-latest, configuration: Release, seconds: 420 }'
                'e2eRuns[]:'
                "  - { os: ubuntu-latest, configuration: Debug, url: $script:RunUrl/job/11, total: 351, passed: 348, failed: 0 }"
                "  - { os: ubuntu-latest, configuration: Release, url: $script:RunUrl/job/12, total: 351, passed: 348, failed: 0 }"
                "  - { os: windows-latest, configuration: Debug, url: $script:RunUrl/job/13, total: 351, passed: 348, failed: 0 }"
                "  - { os: windows-latest, configuration: Release, url: $script:RunUrl/job/14, total: 351, passed: 348, failed: 0 }"
                ''
            ) -join "`n")
        $edits[0] | Should -Not -Match 'budgetOverrun'
        $edits[0].Replace((Get-Block $edits[0]), 'pending-ci') | Should -BeExactly (New-Body)

        $list = (Get-CallsOf $state 'run list')[0] -join ' '
        $list | Should -Match '--workflow build\.yml'
        $list | Should -Match '--event pull_request'
        $list | Should -Match '--commit hhh111'
        @((Get-CallsOf $state 'run download') | ForEach-Object { $_[2] } | Sort-Object -Unique) | Should -Be @('1001')
    }

    It 'records acceptanceProcessRun when the run has an acceptance-process job' {
        $state = New-GreenScenario
        Set-Run $state -ExtraJobs @([ordered]@{ name = 'acceptance-process (ubuntu-latest)'; status = 'completed'; conclusion = 'success'; url = "$script:RunUrl/job/7" })

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 0 -Because $result.Output
        Get-Block (Get-Written $state)[0] | Should -Match ([regex]::Escape("acceptanceProcessRun:`n  - { job: `"acceptance-process (ubuntu-latest)`", url: $script:RunUrl/job/7 }"))
    }

    It 'exits 1 naming a red build-and-test leg and edits nothing' {
        $state = New-GreenScenario
        Set-Run $state -Conclusions @{ 'windows-latest Release' = 'failure' }

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match ([regex]::Escape("job 'build-and-test (windows-latest, Release)' concluded 'failure'"))
        (Get-CallsOf $state 'pr edit').Count | Should -Be 0
        (Get-CallsOf $state 'run download').Count | Should -Be 0
    }

    It 'exits 1 when an acceptance-process job did not succeed' {
        $state = New-GreenScenario
        Set-Run $state -ExtraJobs @([ordered]@{ name = 'acceptance-process (windows-latest)'; status = 'completed'; conclusion = 'cancelled'; url = "$script:RunUrl/job/8" })

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match 'acceptance-process \(windows-latest\)'
        (Get-CallsOf $state 'pr edit').Count | Should -Be 0
    }

    It 'exits 1 naming a foreign manifest headSha and the head, and edits nothing' {
        $state = New-GreenScenario
        Set-Artifacts $state -ManifestShas @{ 'ubuntu-latest Debug' = 'mmm000' }

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match "headSha is 'mmm000', expected headRefOid hhh111"
        $result.Output | Should -Match 'test-results-ubuntu-latest-Debug'
        (Get-CallsOf $state 'pr edit').Count | Should -Be 0
    }

    It 'exits 1 when a leg artifact is missing' {
        $state = New-GreenScenario
        Remove-Item -LiteralPath (Join-Path $state 'artifacts/test-results-windows-latest-Debug') -Recurse

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match 'test-results-windows-latest-Debug'
        (Get-CallsOf $state 'pr edit').Count | Should -Be 0
    }

    It 'records four green e2e legs in OS, then configuration order, with no budgetOverrun, and reruns identically (Stage 5.7)' {
        $state = New-GreenScenario -Durations @{ 'ubuntu-latest Debug' = 100 }
        # The e2e TRX spans 2000 s on every leg; only build-and-test legs carry the HC-25 budget (D-28 (7)).

        $first = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')
        $second = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $first.ExitCode | Should -Be 0 -Because $first.Output
        $second.ExitCode | Should -Be 0 -Because $second.Output
        $edits = Get-Written $state
        $edits.Count | Should -Be 2
        $edits[1] | Should -BeExactly $edits[0]
        $block = Get-Block $edits[0]
        $e2e = @($block.Split("`n") | Select-Object -Skip ([array]::IndexOf($block.Split("`n"), 'e2eRuns[]:') + 1) | Where-Object { $_ -ne '' })
        $e2e | Should -Be @(
            "  - { os: ubuntu-latest, configuration: Debug, url: $script:RunUrl/job/11, total: 351, passed: 348, failed: 0 }"
            "  - { os: ubuntu-latest, configuration: Release, url: $script:RunUrl/job/12, total: 351, passed: 348, failed: 0 }"
            "  - { os: windows-latest, configuration: Debug, url: $script:RunUrl/job/13, total: 351, passed: 348, failed: 0 }"
            "  - { os: windows-latest, configuration: Release, url: $script:RunUrl/job/14, total: 351, passed: 348, failed: 0 }"
        )
        $edits[0] | Should -Not -Match 'budgetOverrun'
        @((Get-CallsOf $state 'run download') | Where-Object { $_ -contains 'e2e-results-ubuntu-latest-Debug' }).Count | Should -Be 2 -Because 'each run fetches the four e2e artifacts in one call'
        @((Get-CallsOf $state 'run download') | ForEach-Object { $call = $_; for ($i = 0; $i -lt $call.Count - 1; $i++) { if ($call[$i] -ceq '--name') { $call[$i + 1] } } } | Where-Object { $_ -like 'e2e-results-*' } | Sort-Object -Unique) |
            Should -Be @('e2e-results-ubuntu-latest-Debug', 'e2e-results-ubuntu-latest-Release', 'e2e-results-windows-latest-Debug', 'e2e-results-windows-latest-Release')
    }

    It 'exits 1 naming a red, cancelled or missing e2e job, and edits nothing (Stage 5.7)' -ForEach @(
        @{ Case = 'failure'; Conclusions = @{ 'windows-latest Release' = 'failure' }; NoE2E = $false; Expected = "job 'e2e (windows-latest, Release)' concluded 'failure'" }
        @{ Case = 'cancelled'; Conclusions = @{ 'ubuntu-latest Debug' = 'cancelled' }; NoE2E = $false; Expected = "job 'e2e (ubuntu-latest, Debug)' concluded 'cancelled'" }
        @{ Case = 'no e2e jobs'; Conclusions = @{}; NoE2E = $true; Expected = "job 'e2e (ubuntu-latest, Debug)' appears 0 time(s)" }
    ) {
        $state = New-GreenScenario
        Set-Run $state -E2EConclusions $Conclusions -NoE2E:$NoE2E

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match ([regex]::Escape($Expected))
        if ($NoE2E) { $result.Output | Should -Match ([regex]::Escape("job 'e2e (windows-latest, Release)' appears 0 time(s)")) }
        (Get-CallsOf $state 'pr edit').Count | Should -Be 0
        (Get-CallsOf $state 'run download').Count | Should -Be 0
    }

    It 'exits 1 naming an e2e-results artifact without an OpaNet.E2E.Tests TRX, or whose TRX failed, and edits nothing (Stage 5.7)' -ForEach @(
        @{ Case = 'no E2E TRX'; NoE2ETrx = @('ubuntu-latest Release'); E2EFailed = @{}; Missing = $false; Expected = 'e2e-results-ubuntu-latest-Release: expected one OpaNet.E2E.Tests.dll TRX, found 0' }
        @{ Case = 'failed 2'; NoE2ETrx = @(); E2EFailed = @{ 'ubuntu-latest Release' = 2 }; Missing = $false; Expected = 'e2e-results-ubuntu-latest-Release: runner_e2e.trx has failed 2, expected 0' }
        @{ Case = 'artifact missing, the other three downloaded'; NoE2ETrx = @(); E2EFailed = @{}; Missing = $true; Expected = 'e2e-results-ubuntu-latest-Release: expected one OpaNet.E2E.Tests.dll TRX, found 0' }
    ) {
        $state = New-GreenScenario
        Remove-Item -LiteralPath (Join-Path $state 'artifacts/e2e-results-ubuntu-latest-Release') -Recurse
        Set-Artifacts $state -NoE2ETrx $NoE2ETrx -E2EFailed $E2EFailed
        if ($Missing) { Remove-Item -LiteralPath (Join-Path $state 'artifacts/e2e-results-ubuntu-latest-Release') -Recurse }

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match ([regex]::Escape($Expected))
        $result.Output | Should -Not -Match 'property Count cannot be found'
        (Get-CallsOf $state 'pr edit').Count | Should -Be 0
    }

    It 'exits 2 on an unfinished run without -Wait, and edits nothing' {
        $state = New-GreenScenario
        Set-Run $state -Status 'in_progress'

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 2 -Because $result.Output
        (Get-CallsOf $state 'run watch').Count | Should -Be 0
        (Get-CallsOf $state 'pr edit').Count | Should -Be 0
    }

    It 'watches an unfinished run with -Wait and then records it' {
        $state = New-GreenScenario
        Set-Run $state -Status 'in_progress'
        $view = Get-Content -LiteralPath (Join-Path $state 'run-view.json') -Raw | ConvertFrom-Json -AsHashtable
        $view.status | Should -Be 'completed' -Because 'the shim reports the run completed once watched'

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge', '-Wait')

        $result.ExitCode | Should -Be 0 -Because $result.Output
        (Get-CallsOf $state 'run watch')[0] -join ' ' | Should -Match '^run watch 1001 .*--exit-status'
        (Get-Written $state).Count | Should -Be 1
    }

    It 'saves onto the body as re-read after -Wait, keeping a note and ticks added meanwhile and reapplying the closedIn fix' {
        $body = "stage: stage-h0`nclosedIn: pr-96`n- [ ] reviewed`n`n$script:GateBegin" + "pending-ci$script:GateEnd`n"
        $state = New-GreenScenario -Durations @{ 'ubuntu-latest Release' = 660 } -Body $body
        Set-Run $state -Status 'in_progress'
        $note = "$script:NoteBegin`nbudgetOverrun: approvedBy reviewer`n$script:NoteEnd"
        $during = $body.Replace('- [ ] reviewed', '- [x] reviewed') + "$note`n"
        Set-Pr $state @{ body = $during } -File 'pr.next.json'

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge', '-Wait', '-FixClosedIn')

        $result.ExitCode | Should -Be 0 -Because $result.Output
        (Get-CallsOf $state 'pr view').Count | Should -Be 2
        $edits = Get-Written $state
        $edits.Count | Should -Be 1
        $edits[0].Replace((Get-Block $edits[0]), 'pending-ci') | Should -BeExactly $during.Replace('closedIn: pr-96', 'closedIn: pr-97')
        Get-Block $edits[0] | Should -Match ([regex]::Escape('budgetOverrun: see reviewed note (ubuntu-latest Release)'))
    }

    It 'exits 2 and edits nothing when the head moved while the gate was checked' {
        $state = New-GreenScenario
        Set-Run $state -Status 'in_progress'
        Set-Pr $state @{ headRefOid = 'hhh222' } -File 'pr.next.json'

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge', '-Wait')

        $result.ExitCode | Should -Be 2 -Because $result.Output
        $result.Output | Should -Match 'head moved from hhh111 to hhh222'
        (Get-CallsOf $state 'pr edit').Count | Should -Be 0
    }

    It 'exits 1 and edits nothing when a stale closedIn was added to the body meanwhile, without -FixClosedIn' {
        $state = New-GreenScenario
        Set-Pr $state @{ body = (New-Body).Replace('closedIn: pr-97', 'closedIn: pr-96') } -File 'pr.next.json'

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match "the PR body now reads 'closedIn: pr-96', expected pr-97"
        (Get-CallsOf $state 'pr edit').Count | Should -Be 0
    }

    It 'exits 1 when the gate-evidence markers are missing' {
        $state = New-GreenScenario -Body "No markers here.`n"

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match 'gate-evidence'
        (Get-CallsOf $state 'pr edit').Count | Should -Be 0
    }
}
Describe 'finalize-closing-pr.ps1 -Phase PreMerge: budget overrun (HC-25)' {
    BeforeAll {
        $script:Overrun = @{ 'ubuntu-latest Release' = 660 }
        $script:Note = "$script:NoteBegin`nbudgetOverrun:`n  legs: ubuntu-latest Release (660 s)`n  cause: slow fixtures`n  remedy: suite.setup`n  owner: someone`n  approvedBy: reviewer`n$script:NoteEnd"
    }

    It 'names the overrun legs as required without a reviewed note, and the reminder survives a rerun byte for byte' {
        $state = New-GreenScenario -Durations $script:Overrun

        $first = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')
        $second = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $first.ExitCode | Should -Be 0 -Because $first.Output
        $second.ExitCode | Should -Be 0 -Because $second.Output
        $edits = Get-Written $state
        $edits.Count | Should -Be 2
        $block = Get-Block $edits[0]
        $block | Should -Match '  - \{ os: ubuntu-latest, configuration: Release, seconds: 660 \}'
        $block.TrimEnd("`n").Split("`n")[-1] | Should -BeExactly 'budgetOverrun: required (ubuntu-latest Release)'
        ([regex]::Matches($edits[0], 'budgetOverrun')).Count | Should -Be 1
        $edits[1] | Should -BeExactly $edits[0]
    }

    It 'lists several overrun legs in OS, then configuration order' {
        $state = New-GreenScenario -Durations @{ 'windows-latest Debug' = 700; 'ubuntu-latest Release' = 601; 'ubuntu-latest Debug' = 600 }

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 0 -Because $result.Output
        Get-Block (Get-Written $state)[0] | Should -Match ([regex]::Escape("budgetOverrun: required (ubuntu-latest Release, windows-latest Debug)`n"))
    }

    It 'compares the exact duration with 600 seconds and only rounds the displayed value' {
        $state = New-GreenScenario -Durations @{ 'ubuntu-latest Debug' = 600; 'windows-latest Release' = 600.04 }

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 0 -Because $result.Output
        $block = Get-Block (Get-Written $state)[0]
        $block | Should -Match ([regex]::Escape('  - { os: ubuntu-latest, configuration: Debug, seconds: 600 }'))
        $block | Should -Match ([regex]::Escape('  - { os: windows-latest, configuration: Release, seconds: 600.1 }'))
        $block.TrimEnd("`n").Split("`n")[-1] | Should -BeExactly 'budgetOverrun: required (windows-latest Release)'
    }

    It 'exits 1 without editing when a note span encloses the generated block' {
        $body = "## Evidence`n$script:NoteBegin`nreviewed?`n$script:GateBegin" + "pending-ci$script:GateEnd`n$script:NoteEnd`n"
        $state = New-GreenScenario -Durations $script:Overrun -Body $body

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match 'encloses the generated gate-evidence block'
        (Get-CallsOf $state 'pr edit').Count | Should -Be 0
    }

    It 'points at a reviewed note outside the block, never edits it, and reruns identically' {
        $body = New-Body -Extra "`n$script:Note`n"
        $state = New-GreenScenario -Durations $script:Overrun -Body $body

        $first = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')
        $second = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $first.ExitCode | Should -Be 0 -Because $first.Output
        $second.ExitCode | Should -Be 0 -Because $second.Output
        $edits = Get-Written $state
        Get-Block $edits[0] | Should -Match ([regex]::Escape("budgetOverrun: see reviewed note (ubuntu-latest Release)`n"))
        $edits[0] | Should -Not -Match 'budgetOverrun: required'
        $edits[0].Contains($script:Note) | Should -BeTrue
        $edits[0].Replace((Get-Block $edits[0]), 'pending-ci') | Should -BeExactly $body
        $edits[1] | Should -BeExactly $edits[0]
    }

    It 'does not count an empty note pair as a reviewed note' {
        $state = New-GreenScenario -Durations $script:Overrun -Body (New-Body -Extra "$script:NoteBegin  `n$script:NoteEnd")

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 0 -Because $result.Output
        Get-Block (Get-Written $state)[0] | Should -Match 'budgetOverrun: required \(ubuntu-latest Release\)'
    }

    It 'exits 1 without editing when the note markers sit inside the generated block' {
        $state = New-GreenScenario -Durations $script:Overrun -Body (New-Body -Block "`n$script:Note`n")

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match 'inside the generated gate-evidence block'
        (Get-CallsOf $state 'pr edit').Count | Should -Be 0
    }

    It 'exits 1 without editing when a note marker is unpaired' {
        $state = New-GreenScenario -Durations $script:Overrun -Body (New-Body -Extra "$script:NoteBegin`nhalf a note`n")

        $result = Invoke-Finalize $state @('-PullRequest', '97', '-Phase', 'PreMerge')

        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match 'unpaired'
        (Get-CallsOf $state 'pr edit').Count | Should -Be 0
    }
}

Describe 'finalize-closing-pr.ps1 -Phase PostMerge' {
    BeforeEach {
        $script:State = New-Scenario
        Set-Pr $script:State @{ state = 'MERGED'; mergeCommit = @{ oid = 'ccc333' } }
        Set-Run $script:State -HeadSha 'ccc333' -Event 'push'
    }

    It 'posts one post-merge-evidence comment, and none on a rerun' {
        $first = Invoke-Finalize $script:State @('-PullRequest', '97', '-Phase', 'PostMerge')
        $second = Invoke-Finalize $script:State @('-PullRequest', '97', '-Phase', 'PostMerge')

        $first.ExitCode | Should -Be 0 -Because $first.Output
        $second.ExitCode | Should -Be 0 -Because $second.Output
        $comments = Get-Written $script:State 'comments'
        $comments.Count | Should -Be 1
        $comments[0] | Should -BeLike '<!-- post-merge-evidence -->*'
        $comments[0] | Should -Match 'mergeCommit: ccc333'
        $comments[0] | Should -Match ([regex]::Escape("mainGateRun: $script:RunUrl"))
        $comments[0] | Should -Match 'conclusion: success'
        $list = (Get-CallsOf $script:State 'run list')[0] -join ' '
        $list | Should -Match '--event push'
        $list | Should -Match '--branch main'
        $list | Should -Match '--commit ccc333'
        (Get-CallsOf $script:State 'pr edit').Count | Should -Be 0
    }

    It 'posts the comment for a red main run and exits 1' {
        Set-Run $script:State -HeadSha 'ccc333' -Event 'push' -RunConclusion 'failure'

        $result = Invoke-Finalize $script:State @('-PullRequest', '97', '-Phase', 'PostMerge')

        $result.ExitCode | Should -Be 1 -Because $result.Output
        $comments = Get-Written $script:State 'comments'
        $comments.Count | Should -Be 1
        $comments[0] | Should -Match 'conclusion: failure'
    }

    It 'records a red-then-green rerun of the same main run with a new comment, then posts none' {
        Set-Run $script:State -HeadSha 'ccc333' -Event 'push' -RunConclusion 'failure'
        $red = Invoke-Finalize $script:State @('-PullRequest', '97', '-Phase', 'PostMerge')
        # `gh run rerun --failed` keeps databaseId 1001 and its URL; only the conclusion turns green.
        Set-Run $script:State -HeadSha 'ccc333' -Event 'push' -RunConclusion 'success'
        $green = Invoke-Finalize $script:State @('-PullRequest', '97', '-Phase', 'PostMerge')
        $again = Invoke-Finalize $script:State @('-PullRequest', '97', '-Phase', 'PostMerge')

        $red.ExitCode | Should -Be 1 -Because $red.Output
        $green.ExitCode | Should -Be 0 -Because $green.Output
        $again.ExitCode | Should -Be 0 -Because $again.Output
        $comments = Get-Written $script:State 'comments'
        $comments.Count | Should -Be 2
        $comments[0] | Should -Match 'conclusion: failure'
        $comments[1] | Should -BeLike '<!-- post-merge-evidence -->*'
        $comments[1] | Should -Match 'mergeCommit: ccc333'
        $comments[1] | Should -Match ([regex]::Escape("mainGateRun: $script:RunUrl"))
        $comments[1] | Should -Match 'conclusion: success'
    }

    It 'exits 2 on an unfinished main run without -Wait, posting nothing' {
        Set-Run $script:State -HeadSha 'ccc333' -Event 'push' -Status 'in_progress'

        $result = Invoke-Finalize $script:State @('-PullRequest', '97', '-Phase', 'PostMerge')

        $result.ExitCode | Should -Be 2 -Because $result.Output
        (Get-CallsOf $script:State 'pr comment').Count | Should -Be 0
    }

    It 'exits 1 when the PR is not merged, posting nothing' {
        Set-Pr $script:State @{ state = 'OPEN' }

        $result = Invoke-Finalize $script:State @('-PullRequest', '97', '-Phase', 'PostMerge')

        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match 'MERGED'
        (Get-CallsOf $script:State 'pr comment').Count | Should -Be 0
        (Get-CallsOf $script:State 'run list').Count | Should -Be 0
    }
}