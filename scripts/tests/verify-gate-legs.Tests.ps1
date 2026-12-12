# -----------------------------------------------------------------------
# <copyright file="verify-gate-legs.Tests.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

# Regression tests for scripts/verify-gate-legs.ps1 (Pester 5; D-37 (d)). gh is a shim under TestDrive: placed at the
# front of PATH: it logs argv and replays canned run JSON, pull-request JSON and e2e TRX artifacts. Records are written
# and replayed under TestDrive:. No network.
#   pwsh -c "Invoke-Pester scripts/tests/verify-gate-legs.Tests.ps1 -Output Detailed"
# CI runs this file on the Release/ubuntu leg of build.yml, beside finalize-closing-pr.Tests.ps1.

BeforeAll {
    $script:VerifyScript = (Resolve-Path (Join-Path $PSScriptRoot '..' 'verify-gate-legs.ps1')).Path
    $script:Pwsh = (Get-Process -Id $PID).Path
    $script:Utf8 = [System.Text.UTF8Encoding]::new($false)
    $script:Head = 'a' * 40
    $script:OtherHead = 'b' * 40
    $script:RunUrl = 'https://github.com/smartpcr/opa-net/actions/runs/1001'
    $script:Required = @('The environment read check waits in PG-13', 'The PG-13 owed count in the H3 feature matches the ledger again')
    $script:Legs = @('ubuntu-latest Debug', 'ubuntu-latest Release', 'windows-latest Debug', 'windows-latest Release')

    # gh: logs argv as one JSON line to gh.log; replays run-view.json, pr-view.json and artifacts/<name>/.
    $script:GhShim = @'
Set-StrictMode -Off
$argv = @($args | ForEach-Object { "$_" })
$state = $env:VERIFY_GATE_LEGS_SHIM_STATE
Add-Content -LiteralPath (Join-Path $state 'gh.log') -Value (ConvertTo-Json -Compress -InputObject $argv)
switch ("$($argv[0]) $($argv[1])") {
    'run view' { [System.IO.File]::ReadAllText((Join-Path $state 'run-view.json')); exit 0 }
    'pr view' { [System.IO.File]::ReadAllText((Join-Path $state 'pr-view.json')); exit 0 }
    'run download' {
        $dir = $argv[[array]::IndexOf($argv, '--dir') + 1]
        $names = @(for ($i = 0; $i -lt $argv.Count - 1; $i++) { if ($argv[$i] -ceq '--name') { $argv[$i + 1] } })
        foreach ($name in $names) {
            [void] (New-Item -ItemType Directory -Path (Join-Path $dir $name) -Force)
            Copy-Item -Path (Join-Path $state "artifacts/$name/*") -Destination (Join-Path $dir $name)
        }
        exit 0
    }
}

exit 9
'@

    function Write-Text([string] $Path, [string] $Text) {
        [void] (New-Item -ItemType Directory -Path (Split-Path -Parent $Path) -Force)
        [System.IO.File]::WriteAllText($Path, $Text, $script:Utf8)
    }

    # A completed run 1001 of build.yml on $HeadSha from $Event on $Branch, all eight legs success, each e2e leg's
    # artifact one OpaNet.E2E.Tests TRX with both required scenarios Passed; and pull request 42 on $PrHead.
    function New-Scenario([string] $Event = 'push', [string] $Branch = 'main', [string] $HeadSha = $script:Head, [string] $PrHead = $script:Head) {
        $state = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        Write-Text (Join-Path $state 'bin/gh.ps1') $script:GhShim
        $jobs = foreach ($prefix in 'build-and-test', 'e2e') {
            foreach ($leg in $script:Legs) {
                $os, $configuration = $leg -split ' '
                [ordered]@{ name = "$prefix ($os, $configuration)"; status = 'completed'; conclusion = 'success'; url = "$script:RunUrl/job/1" }
            }
        }
        $view = [ordered]@{
            databaseId = 1001; status = 'completed'; conclusion = 'success'; url = $script:RunUrl; headSha = $HeadSha
            headBranch = $Branch; event = $Event; workflowName = 'Build, Test, and Publish Package'; jobs = @($jobs)
        }
        Write-Text (Join-Path $state 'run-view.json') (ConvertTo-Json -InputObject $view -Depth 5)
        Write-Text (Join-Path $state 'pr-view.json') (ConvertTo-Json -InputObject ([ordered]@{ number = 42; headRefOid = $PrHead; url = 'https://github.com/smartpcr/opa-net/pull/42' }))
        $results = ($script:Required | ForEach-Object { "<UnitTestResult testName=`"$_`" outcome=`"Passed`" />" }) -join ''
        foreach ($leg in $script:Legs) {
            $os, $configuration = $leg -split ' '
            Write-Text (Join-Path $state "artifacts/e2e-results-$os-$configuration/e2e.trx") @"
<?xml version="1.0" encoding="utf-8"?>
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Results>$results</Results>
  <TestDefinitions><UnitTest name="t" storage="/repo/bin/$configuration/net10.0/OpaNet.E2E.Tests.dll" /></TestDefinitions>
  <ResultSummary outcome="Completed"><Counters total="2" executed="2" passed="2" failed="0" notExecuted="0" /></ResultSummary>
</TestRun>
"@
        }

        return $state
    }

    function Invoke-Verify([string] $State, [string[]] $Arguments) {
        $savedPath = $env:PATH
        $env:PATH = (@(Join-Path $State 'bin') + $savedPath) -join [System.IO.Path]::PathSeparator
        $env:VERIFY_GATE_LEGS_SHIM_STATE = $State
        try {
            $lines = @(& $script:Pwsh -NoProfile -NonInteractive -File $script:VerifyScript @Arguments 2>&1 | ForEach-Object { "$_" })
            $exitCode = $LASTEXITCODE
        }
        finally {
            $env:PATH = $savedPath
            Remove-Item Env:VERIFY_GATE_LEGS_SHIM_STATE -ErrorAction SilentlyContinue
        }

        return [pscustomobject]@{ ExitCode = $exitCode; Output = ($lines -join "`n") }
    }

    function Get-GhCalls([string] $State) {
        $log = Join-Path $State 'gh.log'
        if (-not (Test-Path -LiteralPath $log)) { return , @() }
        return , @(Get-Content -LiteralPath $log)
    }

    function Get-RecordArguments([string] $Record, [string] $Event = 'push', [string] $HeadSha = $script:Head) {
        return @('-HeadSha', $HeadSha, '-Event', $Event, '-RunId', '1001', '-RequiredE2ETest') + @($script:Required -join ',') + @('-RecordDirectory', $Record)
    }

    function Get-ReplayArguments([string] $Record, [string] $Event = 'push', [string] $HeadSha = $script:Head) {
        return @('-HeadSha', $HeadSha, '-Event', $Event, '-RequiredE2ETest') + @($script:Required -join ',') + @('-FromRecord', $Record)
    }

    # Writes a push record of the default scenario and returns its folder; the gh log is cleared afterwards.
    function New-PushRecord {
        $state = New-Scenario
        $record = Join-Path $state 'record'
        $result = Invoke-Verify $state (Get-RecordArguments $record)
        $result.ExitCode | Should -Be 0 -Because $result.Output
        Remove-Item -LiteralPath (Join-Path $state 'gh.log') -Force
        return [pscustomobject]@{ State = $state; Record = $record }
    }
}

Describe 'verify-gate-legs.ps1 -Event push' {
    It 'records a push run on main without -PullRequest and replays it offline with no gh call' {
        $state = New-Scenario
        $record = Join-Path $state 'record'
        $recorded = Invoke-Verify $state (Get-RecordArguments $record)
        $recorded.ExitCode | Should -Be 0 -Because $recorded.Output
        $recorded.Output | Should -Match "recorded run .* of the push to 'main'"
        @(Get-GhCalls $state | Where-Object { $_ -match '"pr"' }).Count | Should -Be 0
        @(Get-ChildItem -LiteralPath $record -Name | Sort-Object) | Should -Not -Contain 'pr-view.json'
        $manifest = Get-Content -LiteralPath (Join-Path $record 'manifest.json') -Raw | ConvertFrom-Json
        $manifest.event | Should -BeExactly 'push'
        $manifest.headBranch | Should -BeExactly 'main'
        $manifest.headSha | Should -BeExactly $script:Head
        $manifest.pullRequest | Should -BeNullOrEmpty

        Remove-Item -LiteralPath (Join-Path $state 'gh.log') -Force
        $replayed = Invoke-Verify $state (Get-ReplayArguments $record)
        $replayed.ExitCode | Should -Be 0 -Because $replayed.Output
        $replayed.Output | Should -Match 'verified'
        foreach ($prefix in 'build-and-test', 'e2e') {
            foreach ($leg in $script:Legs) {
                $os, $configuration = $leg -split ' '
                $replayed.Output | Should -Match ([regex]::Escape("ok job '$prefix ($os, $configuration)' concluded 'success'"))
            }
        }

        (Get-GhCalls $state).Count | Should -Be 0
    }

    It 'refuses <Case> and writes nothing' -ForEach @(
        @{ Case = 'a push run on another branch'; Event = 'push'; Branch = 'feature'; RunHead = 'a' * 40; Extra = @(); Expected = "is on branch 'feature', expected 'main'" }
        @{ Case = 'a run on another headSha'; Event = 'push'; Branch = 'main'; RunHead = 'b' * 40; Extra = @(); Expected = 'is on headSha' }
        @{ Case = 'a pull_request run passed as -Event push'; Event = 'pull_request'; Branch = 'main'; RunHead = 'a' * 40; Extra = @(); Expected = "triggered by 'pull_request', expected 'push'" }
        @{ Case = '-PullRequest with -Event push'; Event = 'push'; Branch = 'main'; RunHead = 'a' * 40; Extra = @('-PullRequest', '42'); Expected = '-PullRequest does not apply to -Event push' }
    ) {
        $state = New-Scenario -Event $Event -Branch $Branch -HeadSha $RunHead
        $record = Join-Path $state 'record'
        $result = Invoke-Verify $state ((Get-RecordArguments $record) + $Extra)
        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match ([regex]::Escape($Expected))
        Test-Path -LiteralPath $record | Should -BeFalse
    }

    It 'refuses a push record replayed with -Event pull_request' {
        $push = New-PushRecord
        $result = Invoke-Verify $push.State (Get-ReplayArguments $push.Record -Event 'pull_request')
        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match "record manifest event is 'push', expected 'pull_request'"
        (Get-GhCalls $push.State).Count | Should -Be 0
    }

    It 'refuses a push record replayed for another commit' {
        $push = New-PushRecord
        $result = Invoke-Verify $push.State (Get-ReplayArguments $push.Record -HeadSha $script:OtherHead)
        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match "record manifest headSha is '$script:Head'"
    }

    It 'refuses a record file whose SHA-256 differs from the manifest' {
        $push = New-PushRecord
        $view = Join-Path $push.Record 'run-view.json'
        [System.IO.File]::AppendAllText($view, ' ')
        $result = Invoke-Verify $push.State (Get-ReplayArguments $push.Record)
        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match "record file 'run-view.json' has SHA-256"
        (Get-GhCalls $push.State).Count | Should -Be 0
    }
}

Describe 'verify-gate-legs.ps1 -Event validation' {
    It 'rejects -Event <Event> at the parameter with no gh call and no record' -ForEach @(
        @{ Event = 'Push' }
        @{ Event = 'workflow_dispatch' }
    ) {
        $state = New-Scenario
        $record = Join-Path $state 'record'
        $result = Invoke-Verify $state ((Get-RecordArguments $record -Event $Event) + @('-PullRequest', '42'))
        $result.ExitCode | Should -Not -Be 0 -Because $result.Output
        $result.Output | Should -Match "Cannot validate argument on parameter 'Event'"
        (Get-GhCalls $state).Count | Should -Be 0
        Test-Path -LiteralPath $record | Should -BeFalse
    }
}

Describe 'verify-gate-legs.ps1 -Event pull_request' {
    It 'still requires -PullRequest with -RecordDirectory' {
        $state = New-Scenario -Event 'pull_request' -Branch 'ws/x'
        $record = Join-Path $state 'record'
        $result = Invoke-Verify $state (Get-RecordArguments $record -Event 'pull_request')
        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match '-RecordDirectory needs -PullRequest'
        Test-Path -LiteralPath $record | Should -BeFalse
    }

    It 'still refuses a pull request whose head differs' {
        $state = New-Scenario -Event 'pull_request' -Branch 'ws/x' -PrHead $script:OtherHead
        $record = Join-Path $state 'record'
        $result = Invoke-Verify $state ((Get-RecordArguments $record -Event 'pull_request') + @('-PullRequest', '42'))
        $result.ExitCode | Should -Be 1 -Because $result.Output
        $result.Output | Should -Match 'pull request #42 has head'
        Test-Path -LiteralPath $record | Should -BeFalse
    }

    It 'still records and replays a valid pull request record' {
        $state = New-Scenario -Event 'pull_request' -Branch 'ws/x'
        $record = Join-Path $state 'record'
        $recorded = Invoke-Verify $state ((Get-RecordArguments $record -Event 'pull_request') + @('-PullRequest', '42'))
        $recorded.ExitCode | Should -Be 0 -Because $recorded.Output
        Test-Path -LiteralPath (Join-Path $record 'pr-view.json') | Should -BeTrue

        Remove-Item -LiteralPath (Join-Path $state 'gh.log') -Force
        $replayed = Invoke-Verify $state (Get-ReplayArguments $record -Event 'pull_request')
        $replayed.ExitCode | Should -Be 0 -Because $replayed.Output
        $replayed.Output | Should -Match 'record .* of pull request #42'
        (Get-GhCalls $state).Count | Should -Be 0
    }
}
