# -----------------------------------------------------------------------
# <copyright file="replay-baseline-capture.Tests.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

# Regression tests for scripts/replay-baseline-capture.ps1 and scripts/lib/BaselineReplay.ps1 (Pester 5): sample TRX
# files, produced and committed baseline directories, and a fixture git repository, all under TestDrive:. The fixture's
# recorded command is a small PowerShell script, so no build and no network is needed; git must be on PATH.
#   pwsh -c "Invoke-Pester scripts/tests/replay-baseline-capture.Tests.ps1 -Output Detailed"

BeforeAll {
    $script:ReplayScript = Join-Path $PSScriptRoot '..' 'replay-baseline-capture.ps1'
    . (Join-Path $PSScriptRoot '..' 'lib' 'BaselineReplay.ps1')
    $script:Shell = (Get-Process -Id $PID).Path
    $script:CaptureTest = 'Fixture.Capture.HarnessBaselineCapture.CaptureFixtureBaselines'

    # A TRX as VSTest writes it: one result per test (Name = <className>.<method>), and the Counters of the run.
    function Write-SampleTrx([string] $Path, [object[]] $Tests = @(), [int] $NotExecuted = 0) {
        $results = [System.Text.StringBuilder]::new()
        $definitions = [System.Text.StringBuilder]::new()
        foreach ($test in $Tests) {
            $id = [guid]::NewGuid()
            $dot = $test.Name.LastIndexOf('.')
            $class = $test.Name.Substring(0, $dot)
            $method = $test.Name.Substring($dot + 1)
            [void] $results.Append("<UnitTestResult executionId=`"$([guid]::NewGuid())`" testId=`"$id`" testName=`"$method`" outcome=`"$($test.Outcome)`" />")
            [void] $definitions.Append("<UnitTest name=`"$method`" storage=`"/repo/bin/fixture.dll`" id=`"$id`"><TestMethod codeBase=`"/repo/bin/Fixture.dll`" className=`"$class`" name=`"$method`" /></UnitTest>")
        }

        $passed = @($Tests | Where-Object Outcome -eq 'Passed').Count
        $failed = @($Tests | Where-Object Outcome -eq 'Failed').Count
        $xml = @"
<?xml version="1.0" encoding="utf-8"?>
<TestRun id="$([guid]::NewGuid())" name="sample" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Results>$results</Results>
  <TestDefinitions>$definitions</TestDefinitions>
  <ResultSummary outcome="Completed">
    <Counters total="$(@($Tests).Count + $NotExecuted)" executed="$(@($Tests).Count)" passed="$passed" failed="$failed" error="0" notExecuted="$NotExecuted" />
  </ResultSummary>
</TestRun>
"@
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Path) | Out-Null
        Set-Content -LiteralPath $Path -Value $xml
    }

    function Write-Bytes([string] $Path, [string] $Text) {
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Path) | Out-Null
        [System.IO.File]::WriteAllBytes($Path, [System.Text.UTF8Encoding]::new($false).GetBytes($Text))
    }

    function Get-TextSha256([string] $Text) {
        $bytes = [System.Text.UTF8Encoding]::new($false).GetBytes($Text)
        return [System.Convert]::ToHexString([System.Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant()
    }

    function New-Entry([string] $File, [string] $Text, [string] $CaptureTest = $script:CaptureTest) {
        return [pscustomobject]@{ file = $File; sha256 = (Get-TextSha256 $Text); captureTest = $CaptureTest }
    }
}

Describe 'Read-BaselineMeta' {
    BeforeAll {
        function Write-Meta([hashtable] $Overrides = @{}) {
            $entry = [ordered]@{
                file             = 'a.txt'
                capturedAtCommit = '0123456789abcdef0123456789abcdef01234567'
                captureTest      = $script:CaptureTest
                command          = "dotnet test --results-directory <out>/trx"
                sha256           = (Get-TextSha256 "alpha`n")
            }
            foreach ($key in $Overrides.Keys) { $entry[$key] = $Overrides[$key] }
            $meta = [ordered]@{ schema = 'opanet-harness-baselines/v1'; move = 'fixture-move'; movedPaths = @('src/moved.txt'); entries = @($entry) }
            $path = Join-Path $TestDrive "meta-$([guid]::NewGuid().ToString('N')).json"
            Set-Content -LiteralPath $path -Value ($meta | ConvertTo-Json -Depth 5)
            return $path
        }
    }

    It 'accepts a full commit id, a lowercase sha256 and a relative file' -TestCases @(
        @{ Overrides = @{} }
        @{ Overrides = @{ capturedAtCommit = '0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef'; file = 'sub/a.v1.txt' } }
    ) {
        (Read-BaselineMeta (Write-Meta $Overrides)).entries[0].file | Should -Not -BeNullOrEmpty
    }

    It 'rejects capturedAtCommit <Commit>, which is not a pinned commit id' -TestCases @(
        @{ Commit = 'origin/main' }
        @{ Commit = 'HEAD' }
        @{ Commit = '--output=x' }
        @{ Commit = '0123456' }
        @{ Commit = '0123456789ABCDEF0123456789ABCDEF01234567' }
    ) {
        { Read-BaselineMeta (Write-Meta @{ capturedAtCommit = $Commit }) } |
            Should -Throw "*$([WildcardPattern]::Escape("entries[0].capturedAtCommit '$Commit' is not a full lowercase commit id"))*"
    }

    It 'rejects sha256 <Sha>' -TestCases @(
        @{ Sha = 'abc' }
        @{ Sha = '6F2B7A0F7D5E7E5CC9E4A3A0B8F1D2C3B4A5968778695A4B3C2D1E0F1A2B3C4D' }
    ) {
        { Read-BaselineMeta (Write-Meta @{ sha256 = $Sha }) } |
            Should -Throw "*$([WildcardPattern]::Escape("entries[0].sha256 '$Sha' is not 64 lowercase hex digits"))*"
    }

    It 'rejects file <File>, which is not inside the baseline directory' -TestCases @(
        @{ File = '../a.txt' }
        @{ File = 'sub/../../a.txt' }
        @{ File = './a.txt' }
        @{ File = '/etc/a.txt' }
        @{ File = 'C:\a.txt' }
        @{ File = 'sub\a.txt' }
        @{ File = 'sub//a.txt' }
    ) {
        { Read-BaselineMeta (Write-Meta @{ file = $File }) } |
            Should -Throw "*$([WildcardPattern]::Escape("entries[0].file '$File' is not a relative path inside the baseline directory"))*"
    }
}

Describe 'Test-CaptureTrx' {
    BeforeEach {
        $script:Trx = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
    }

    It 'fails a run that executed nothing, with testsExecuted 0' {
        Write-SampleTrx (Join-Path $Trx 'capture.trx') -Tests @()

        $result = Test-CaptureTrx $Trx @($CaptureTest)

        $result.Passed | Should -BeFalse
        $result.TestsExecuted | Should -Be 0
        $result.Problems | Should -Contain 'capture.trx reports 0 executed tests'
        $result.Problems | Should -Contain "captureTest $CaptureTest is not in capture.trx"
    }

    It 'fails when the captureTest is missing although another test passed' {
        Write-SampleTrx (Join-Path $Trx 'capture.trx') -Tests @(@{ Name = 'Fixture.Capture.Other.Test'; Outcome = 'Passed' })

        $result = Test-CaptureTrx $Trx @($CaptureTest)

        $result.Passed | Should -BeFalse
        $result.TestsExecuted | Should -Be 1
        $result.Problems | Should -Be @("captureTest $CaptureTest is not in capture.trx")
    }

    It 'fails when the captureTest failed' {
        Write-SampleTrx (Join-Path $Trx 'capture.trx') -Tests @(@{ Name = $CaptureTest; Outcome = 'Failed' })

        $result = Test-CaptureTrx $Trx @($CaptureTest)

        $result.Passed | Should -BeFalse
        $result.TestsPassed | Should -Be 0
        $result.Problems | Should -Be @("captureTest $CaptureTest outcome is Failed, expected Passed")
    }

    It 'fails when a test was not executed' {
        Write-SampleTrx (Join-Path $Trx 'capture.trx') -Tests @(@{ Name = $CaptureTest; Outcome = 'Passed' }) -NotExecuted 1

        (Test-CaptureTrx $Trx @($CaptureTest)).Problems | Should -Be @('capture.trx reports notExecuted = 1')
    }

    It 'fails when there is no capture.trx' {
        New-Item -ItemType Directory -Path $Trx | Out-Null

        $result = Test-CaptureTrx $Trx @($CaptureTest)

        $result.Passed | Should -BeFalse
        $result.TestsExecuted | Should -Be 0
        $result.Problems | Should -Be @("expected one capture.trx under $Trx, found 0")
    }

    It 'fails when the TRX names the captureTest only in another case (ordinal identity)' {
        Write-SampleTrx (Join-Path $Trx 'capture.trx') -Tests @(@{ Name = $CaptureTest.ToLowerInvariant(); Outcome = 'Passed' })

        $result = Test-CaptureTrx $Trx @($CaptureTest)

        $result.Passed | Should -BeFalse
        $result.TestsExecuted | Should -Be 1
        $result.Problems | Should -Be @("captureTest $CaptureTest is not in capture.trx")
    }

    It 'passes when every captureTest executed and passed' {
        Write-SampleTrx (Join-Path $Trx 'run' 'capture.trx') -Tests @(@{ Name = $CaptureTest; Outcome = 'Passed' })

        $result = Test-CaptureTrx $Trx @($CaptureTest)

        $result.Passed | Should -BeTrue
        $result.TestsExecuted | Should -Be 1
        $result.TestsPassed | Should -Be 1
        $result.Problems | Should -BeNullOrEmpty
    }
}

Describe 'Test-CaptureFiles' {
    BeforeEach {
        $script:Produced = Join-Path $TestDrive "produced-$([guid]::NewGuid().ToString('N'))"
        $script:Committed = Join-Path $TestDrive "committed-$([guid]::NewGuid().ToString('N'))"
        Write-Bytes (Join-Path $Committed 'a.txt') "alpha`n"
        Write-Bytes (Join-Path $Committed 'b.txt') "beta`n"
    }

    It 'passes when every file is produced, byte-equal and matches its sha256' {
        Write-Bytes (Join-Path $Produced 'a.txt') "alpha`n"
        Write-Bytes (Join-Path $Produced 'b.txt') "beta`n"

        $result = Test-CaptureFiles @((New-Entry 'a.txt' "alpha`n"), (New-Entry 'b.txt' "beta`n")) $Produced $Committed

        $result.Passed | Should -BeTrue
        $result.FilesExpected | Should -Be 2
        $result.FilesProduced | Should -Be 2
        $result.FilesMatched | Should -Be 2
    }

    It 'fails a missing file' {
        Write-Bytes (Join-Path $Produced 'a.txt') "alpha`n"

        $result = Test-CaptureFiles @((New-Entry 'a.txt' "alpha`n"), (New-Entry 'b.txt' "beta`n")) $Produced $Committed

        $result.Passed | Should -BeFalse
        $result.FilesProduced | Should -Be 1
        $result.FilesMatched | Should -Be 1
        $result.Problems | Should -Be @('b.txt was not produced')
    }

    It 'fails a byte mismatch, even one that is only a line ending' {
        Write-Bytes (Join-Path $Produced 'a.txt') "alpha`r`n"

        $result = Test-CaptureFiles @((New-Entry 'a.txt' "alpha`n")) $Produced $Committed

        $result.Passed | Should -BeFalse
        $result.FilesMatched | Should -Be 0
        $result.Problems[0] | Should -BeLike 'a.txt produced bytes differ from the committed file*'
    }

    It 'fails a committed file whose sha256 differs from its meta entry' {
        Write-Bytes (Join-Path $Produced 'a.txt') "alpha`n"

        $result = Test-CaptureFiles @((New-Entry 'a.txt' "edited`n")) $Produced $Committed

        $result.Passed | Should -BeFalse
        $result.Problems[0] | Should -BeLike 'a.txt committed SHA-256 * does not match the meta entry *'
    }
}

Describe 'Test-RecordedCommand' {
    BeforeAll {
        $script:Recorded = 'dotnet test tests/Fixture.Capture -c Release --filter "FullyQualifiedName~HarnessBaselineCapture" --logger "trx;LogFileName=capture.trx" --results-directory <out>/trx'

        function New-CommandEntry([string] $Command = $script:Recorded, [object] $Environment = @{ OPANET_CAPTURE_BASELINES = '<out>/files' }) {
            $entry = [pscustomobject]@{ file = 'a.txt'; captureTest = $script:CaptureTest; command = $Command }
            if ($null -ne $Environment) { $entry | Add-Member -NotePropertyName environment -NotePropertyValue ([pscustomobject] $Environment) }
            return $entry
        }
    }

    It 'accepts the recorded command for the captureTest''s project with exactly OPANET_CAPTURE_BASELINES' {
        $result = Test-RecordedCommand @(New-CommandEntry) (Get-CaptureAllowlist)

        $result.Passed | Should -BeTrue
        $result.Problems | Should -BeNullOrEmpty
    }

    It 'rejects command <Name>' -TestCases @(
        @{ Name = 'with an appended statement'; Suffix = '; Remove-Item -Recurse ~' }
        @{ Name = 'with a trailing newline'; Suffix = "`n" }
        @{ Name = 'with an extra MSBuild property'; Suffix = ' -p:RunCode=1' }
    ) {
        $command = "$Recorded$Suffix"

        $result = Test-RecordedCommand @(New-CommandEntry -Command $command) (Get-CaptureAllowlist)

        $result.Passed | Should -BeFalse
        $result.Problems | Should -Be @("a.txt command '$command' does not have the recorded capture shape; it was not run")
    }

    It 'rejects a command for another project than the captureTest''s namespace' {
        $result = Test-RecordedCommand @(New-CommandEntry -Command $Recorded.Replace('tests/Fixture.Capture', 'tests/Other')) (Get-CaptureAllowlist)

        $result.Problems | Should -Be @("a.txt command runs tests/Other, not tests/Fixture.Capture of captureTest $CaptureTest; it was not run")
    }

    It 'rejects an environment variable other than OPANET_CAPTURE_BASELINES' {
        $entry = New-CommandEntry -Environment ([ordered]@{ OPANET_CAPTURE_BASELINES = '<out>/files'; DOTNET_STARTUP_HOOKS = 'hook.dll' })

        (Test-RecordedCommand @($entry) (Get-CaptureAllowlist)).Problems |
            Should -Be @('a.txt environment variable DOTNET_STARTUP_HOOKS is not allowed; the command was not run')
    }

    It 'rejects a missing environment and an OPANET_CAPTURE_BASELINES value outside the out directory' {
        (Test-RecordedCommand @(New-CommandEntry -Environment $null) (Get-CaptureAllowlist)).Problems |
            Should -Be @('a.txt environment variable OPANET_CAPTURE_BASELINES is missing; the command was not run')
        (Test-RecordedCommand @(New-CommandEntry -Environment @{ OPANET_CAPTURE_BASELINES = '/tmp/x' }) (Get-CaptureAllowlist)).Problems |
            Should -Be @("a.txt environment OPANET_CAPTURE_BASELINES = '/tmp/x' does not have the recorded shape; the command was not run")
    }
}

Describe 'replay-baseline-capture.ps1 against a fixture repository' {
    BeforeAll {
        $script:Repo = Join-Path $TestDrive 'repo'
        function Invoke-FixtureGit {
            $output = & git -C $script:Repo @args 2>&1
            if ($LASTEXITCODE -ne 0) { throw "git $($args -join ' ') failed: $output" }
            return $output
        }

        function Add-FixtureCommit([string] $Message, [hashtable] $Files) {
            foreach ($path in $Files.Keys) { Write-Bytes (Join-Path $script:Repo $path) $Files[$path] }
            Invoke-FixtureGit add -A | Out-Null
            Invoke-FixtureGit commit -q -m $Message | Out-Null
            return (Invoke-FixtureGit rev-parse HEAD)
        }

        New-Item -ItemType Directory -Path $Repo | Out-Null
        Invoke-FixtureGit init -q | Out-Null
        Invoke-FixtureGit config user.email 'fixture@example.invalid' | Out-Null
        Invoke-FixtureGit config user.name 'fixture' | Out-Null
        Invoke-FixtureGit config core.autocrlf false | Out-Null
        Invoke-FixtureGit config commit.gpgsign false | Out-Null
        Invoke-FixtureGit checkout -q -b main | Out-Null

        # C: the capture tooling, the code that moves, and the recorded command's script. The script writes what the
        # test's environment tells it to: CAPTURE_FILES (copied into OPANET_CAPTURE_BASELINES), CAPTURE_TRX (copied to
        # <out>/trx/capture.trx) and CAPTURE_EXIT; CAPTURE_LOCK locks its own worktree so the replay cannot remove it.
        $captureScript = @'
param([string] $Out)
$files = $env:OPANET_CAPTURE_BASELINES
New-Item -ItemType Directory -Force -Path $files, (Join-Path $Out 'trx') | Out-Null
if ($env:CAPTURE_FILES) { Copy-Item -Path (Join-Path $env:CAPTURE_FILES '*') -Destination $files }
if ($env:CAPTURE_TRX) { Copy-Item -LiteralPath $env:CAPTURE_TRX -Destination (Join-Path $Out 'trx' 'capture.trx') }
if ($env:CAPTURE_LOCK) { git worktree lock --reason 'fixture lock' (Get-Location).Path }
Write-Output 'fixture capture ran'
exit [int] $env:CAPTURE_EXIT
'@
        $script:C = Add-FixtureCommit 'capture tooling' @{
            'tests/Fixture.Capture/HarnessBaselineCapture.cs' = "// capture tooling`n"
            'src/moved.txt'                                   = "v1`n"
            'capture.ps1'                                     = $captureScript
        }
        $script:PreMove = Add-FixtureCommit 'capture commit' @{ 'README.md' = "baselines`n" }
        $script:Moved = Add-FixtureCommit 'move' @{ 'src/moved.txt' = "v2`n" }
        Invoke-FixtureGit checkout -q -b side $C | Out-Null
        $script:Side = Add-FixtureCommit 'side branch, never merged' @{ 'side.txt' = "side`n" }
        Invoke-FixtureGit checkout -q main | Out-Null

        # Writes a baseline directory (untracked) whose committed file is a.txt = "alpha\n", plus what the recorded
        # command will produce (-NoTrx: no capture.trx; -Lock: the command locks its worktree), and returns its path.
        function New-BaselineCase([string] $Name, [string] $Commit = $script:C, [string] $Produced = "alpha`n",
            [object[]] $Tests = @(@{ Name = $script:CaptureTest; Outcome = 'Passed' }), [int] $Exit = 0,
            [string] $CaptureTest = $script:CaptureTest, [switch] $NoTrx, [switch] $Lock) {
            $directory = Join-Path $script:Repo 'testdata' 'harness-baselines' $Name
            $inputs = Join-Path $TestDrive "inputs-$Name"
            Write-Bytes (Join-Path $directory 'a.txt') "alpha`n"
            New-Item -ItemType Directory -Force -Path (Join-Path $inputs 'files') | Out-Null
            if ($Produced) { Write-Bytes (Join-Path $inputs 'files' 'a.txt') $Produced }
            Write-SampleTrx (Join-Path $inputs 'capture.trx') -Tests $Tests
            $meta = [ordered]@{
                schema     = 'opanet-harness-baselines/v1'
                move       = 'fixture-move'
                movedPaths = @('src/moved.txt')
                entries    = @([ordered]@{
                        file             = 'a.txt'
                        capturedAtCommit = $Commit
                        captureTest      = $CaptureTest
                        command          = "& ./capture.ps1 -Out '<out>'"
                        environment      = [ordered]@{
                            OPANET_CAPTURE_BASELINES = '<out>/files'
                            CAPTURE_FILES            = (Join-Path $inputs 'files')
                            CAPTURE_TRX              = $(if ($NoTrx) { '' } else { Join-Path $inputs 'capture.trx' })
                            CAPTURE_EXIT             = "$Exit"
                            CAPTURE_LOCK             = $(if ($Lock) { '1' } else { '' })
                        }
                        sha256           = (Get-TextSha256 "alpha`n")
                    })
            }
            Set-Content -LiteralPath (Join-Path $directory 'baselines.meta.json') -Value ($meta | ConvertTo-Json -Depth 5)
            return $directory
        }

        # The fixture's command is its capture script, not the recorded dotnet test shape, so its replays pass this
        # test-only allowlist; one case replays without it to show the recorded shape refuses the script.
        $script:FixtureAllowlist = Join-Path $TestDrive 'fixture-allowlist.json'
        Set-Content -LiteralPath $FixtureAllowlist -Value ([ordered]@{
                command     = [regex]::Escape("& ./capture.ps1 -Out '<out>'")
                environment = [ordered]@{
                    OPANET_CAPTURE_BASELINES = '<out>/files'
                    CAPTURE_FILES            = '.*'
                    CAPTURE_TRX              = '.*'
                    CAPTURE_EXIT             = '[0-9]+'
                    CAPTURE_LOCK             = '1?'
                }
            } | ConvertTo-Json -Depth 3)

        function Invoke-Replay([string] $Directory, [string] $PreMoveCommit = $script:PreMove,
            [string] $Scratch = (Join-Path $TestDrive "scratch-$([guid]::NewGuid().ToString('N'))"),
            [string] $Allowlist = $script:FixtureAllowlist) {
            $arguments = @('-Directory', $Directory, '-MainRef', 'main', '-ScratchDirectory', $Scratch)
            if ($PreMoveCommit) { $arguments += @('-PreMoveCommit', $PreMoveCommit) }
            if ($Allowlist) { $arguments += @('-CommandAllowlist', $Allowlist) }
            $stderrPath = Join-Path $TestDrive "stderr-$([guid]::NewGuid().ToString('N')).txt"
            $stdout = & $script:Shell -NoProfile -NonInteractive -File $script:ReplayScript @arguments 2>$stderrPath
            $exitCode = $LASTEXITCODE
            $verdict = if ($stdout) { ($stdout -join "`n") | ConvertFrom-Json } else { $null }
            return [pscustomobject]@{ ExitCode = $exitCode; Verdict = $verdict; Stderr = (Get-Content -Raw -LiteralPath $stderrPath) }
        }

        # Commits the baseline directory of a case on a new branch from the pre-move commit (optionally with the move in
        # the same commit, as a squash merge does), and returns that commit.
        function Add-BaselineCommit([string] $Directory, [string] $Message, [switch] $WithMove) {
            if ($WithMove) { Write-Bytes (Join-Path $script:Repo 'src' 'moved.txt') "v2`n" }
            Invoke-FixtureGit add -- $Directory 'src/moved.txt' | Out-Null
            Invoke-FixtureGit commit -q -m $Message | Out-Null
            return (Invoke-FixtureGit rev-parse HEAD)
        }
    }

    AfterEach {
        @(& git -C $Repo worktree list --porcelain | Where-Object { $_ -like 'worktree *' }).Count | Should -Be 1 -Because 'the replay removes its worktree'
    }

    It 'passes a faithful capture and prints every verdict field' {
        $run = Invoke-Replay (New-BaselineCase 'faithful')

        $run.ExitCode | Should -Be 0
        $run.Verdict.verdict | Should -Be 'pass'
        $run.Verdict.directory | Should -Be 'testdata/harness-baselines/faithful'
        @($run.Verdict.results) | Should -HaveCount 1
        $result = $run.Verdict.results[0]
        $result.commit | Should -Be $C
        $result.verdict | Should -Be 'pass'
        $result.ancestorOfMain | Should -BeTrue
        $result.toolingPresent | Should -BeTrue
        $result.movedPathsUnchanged | Should -BeTrue
        $result.commandAllowed | Should -BeTrue
        $result.commandExitCode | Should -Be 0
        $result.testsExecuted | Should -Be 1
        $result.testsPassed | Should -Be 1
        $result.filesExpected | Should -Be 1
        $result.filesProduced | Should -Be 1
        $result.filesMatched | Should -Be 1
        $result.worktreeRemoved | Should -BeTrue
        $result.problems | Should -BeNullOrEmpty
    }

    It 'does not run a recorded command that lacks the recorded shape' {
        $run = Invoke-Replay (New-BaselineCase 'not-recorded-shape') -Allowlist ''

        $run.ExitCode | Should -Be 1
        $run.Verdict.verdict | Should -Be 'fail'
        $run.Verdict.commandAllowlist | Should -Be 'recorded-shape'
        $result = $run.Verdict.results[0]
        $result.ancestorOfMain | Should -BeTrue
        $result.commandAllowed | Should -BeFalse
        $result.commandExitCode | Should -BeNullOrEmpty
        $result.outDirectory | Should -BeNullOrEmpty
        $result.problems | Should -Contain "a.txt command '& ./capture.ps1 -Out '<out>'' does not have the recorded capture shape; it was not run"
        $result.problems | Should -Contain 'a.txt environment variable CAPTURE_FILES is not allowed; the command was not run'
        $result.problems | Should -Contain 'capture not replayed: a check before the run failed'
    }

    It 'does not let a reused scratch directory lend an earlier run''s output to a capture that produced nothing' {
        $scratch = Join-Path $TestDrive "scratch-reused-$([guid]::NewGuid().ToString('N'))"
        $first = Invoke-Replay (New-BaselineCase 'reused-first') -Scratch $scratch
        $first.Verdict.verdict | Should -Be 'pass'

        $second = Invoke-Replay (New-BaselineCase 'reused-second' -Produced '' -NoTrx) -Scratch $scratch

        $second.ExitCode | Should -Be 1
        $second.Verdict.verdict | Should -Be 'fail'
        $result = $second.Verdict.results[0]
        $result.outDirectory | Should -Not -Be $first.Verdict.results[0].outDirectory
        $result.testsExecuted | Should -Be 0
        $result.filesProduced | Should -Be 0
        $result.problems | Should -Contain 'a.txt was not produced'
        $result.problems | Should -Contain "expected one capture.trx under $(Join-Path $result.outDirectory 'trx'), found 0"
    }

    It 'fails the verdict when the worktree cannot be removed' {
        try {
            $run = Invoke-Replay (New-BaselineCase 'locked-worktree' -Lock)

            $run.ExitCode | Should -Be 1
            $run.Verdict.verdict | Should -Be 'fail'
            $result = $run.Verdict.results[0]
            $result.filesMatched | Should -Be 1
            $result.worktreeRemoved | Should -BeFalse
            @($result.problems | Where-Object { $_ -like 'cannot remove worktree *' }) | Should -HaveCount 1
            @($result.problems | Where-Object { $_ -like 'worktree * is still registered' }) | Should -HaveCount 1
        }
        finally {
            foreach ($line in @(& git -C $Repo worktree list --porcelain | Where-Object { $_ -like 'worktree *' } | Select-Object -Skip 1)) {
                $path = $line.Substring('worktree '.Length)
                & git -C $Repo worktree unlock $path 2>&1 | Out-Null
                & git -C $Repo worktree remove --force $path 2>&1 | Out-Null
            }
        }
    }

    It 'fails a run that executed nothing, with testsExecuted 0' {
        $run = Invoke-Replay (New-BaselineCase 'zero-tests' -Tests @())

        $run.ExitCode | Should -Be 1
        $run.Verdict.verdict | Should -Be 'fail'
        $run.Verdict.results[0].testsExecuted | Should -Be 0
        $run.Verdict.results[0].problems | Should -Contain 'capture.trx reports 0 executed tests'
    }

    It 'fails a failed captureTest' {
        $run = Invoke-Replay (New-BaselineCase 'failed-test' -Tests @(@{ Name = $CaptureTest; Outcome = 'Failed' }) -Exit 1)

        $run.Verdict.verdict | Should -Be 'fail'
        $run.Verdict.results[0].commandExitCode | Should -Be 1
        $run.Verdict.results[0].problems | Should -Contain "captureTest $CaptureTest outcome is Failed, expected Passed"
    }

    It 'fails a missing file' {
        $run = Invoke-Replay (New-BaselineCase 'missing-file' -Produced '')

        $run.Verdict.verdict | Should -Be 'fail'
        $run.Verdict.results[0].filesProduced | Should -Be 0
        $run.Verdict.results[0].problems | Should -Contain 'a.txt was not produced'
    }

    It 'fails a byte mismatch' {
        $run = Invoke-Replay (New-BaselineCase 'byte-mismatch' -Produced "alpha`r`n")

        $run.Verdict.verdict | Should -Be 'fail'
        $run.Verdict.results[0].filesProduced | Should -Be 1
        $run.Verdict.results[0].filesMatched | Should -Be 0
    }

    It 'fails a capture commit that is not an ancestor of main, without replaying it' {
        $run = Invoke-Replay (New-BaselineCase 'non-ancestor' -Commit $Side)

        $run.ExitCode | Should -Be 1
        $run.Verdict.verdict | Should -Be 'fail'
        $run.Verdict.results[0].ancestorOfMain | Should -BeFalse
        $run.Verdict.results[0].toolingPresent | Should -BeTrue
        $run.Verdict.results[0].testsExecuted | Should -Be 0
        $run.Verdict.results[0].problems | Should -Contain "capturedAtCommit $Side is not an ancestor of main"
    }

    It 'fails when the capture tooling does not exist at the capture commit' {
        $run = Invoke-Replay (New-BaselineCase 'no-tooling' -CaptureTest 'Fixture.Capture.Missing.Capture')

        $run.Verdict.verdict | Should -Be 'fail'
        $run.Verdict.results[0].ancestorOfMain | Should -BeTrue
        $run.Verdict.results[0].toolingPresent | Should -BeFalse
        $run.Verdict.results[0].problems | Should -Contain "capture tooling tests/Fixture.Capture/Missing.cs does not exist at $C"
    }

    It 'fails when movedPaths changed between the capture commit and the pre-move commit' {
        $run = Invoke-Replay (New-BaselineCase 'moved-changed') -PreMoveCommit $Moved

        $run.Verdict.verdict | Should -Be 'fail'
        $run.Verdict.results[0].movedPathsUnchanged | Should -BeFalse
        $run.Verdict.results[0].problems | Should -Contain "movedPaths differ between $C and $Moved"
    }

    It 'defaults -PreMoveCommit to the commit that added the meta file, not a later append to it' {
        $directory = New-BaselineCase 'default-after-append'
        Invoke-FixtureGit checkout -q -b default-after-append $PreMove | Out-Null
        try {
            $added = Add-BaselineCommit $directory 'capture commit: add baselines'
            Add-BaselineCommit $directory 'move' -WithMove | Out-Null
            Add-Content -LiteralPath (Join-Path $directory 'baselines.meta.json') -Value ''
            Add-BaselineCommit $directory 'append a .v2 entry' | Out-Null

            $run = Invoke-Replay $directory -PreMoveCommit ''

            $run.ExitCode | Should -Be 0
            $run.Verdict.preMoveCommit | Should -Be $added
            $run.Verdict.results[0].movedPathsUnchanged | Should -BeTrue
        }
        finally {
            Invoke-FixtureGit checkout -q -f main | Out-Null
        }
    }

    It 'stops with an error, not a verdict, when the commit that added the meta file also changes movedPaths' {
        $directory = New-BaselineCase 'default-squashed'
        Invoke-FixtureGit checkout -q -b default-squashed $PreMove | Out-Null
        try {
            $squashed = Add-BaselineCommit $directory 'squash merge of the move PR' -WithMove

            $run = Invoke-Replay $directory -PreMoveCommit ''

            $run.ExitCode | Should -Not -Be 0
            $run.Verdict | Should -BeNullOrEmpty
            $run.Stderr | Should -BeLike "*($squashed) also changes movedPaths*pass -PreMoveCommit explicitly*"
        }
        finally {
            Invoke-FixtureGit checkout -q -f main | Out-Null
        }
    }
}
