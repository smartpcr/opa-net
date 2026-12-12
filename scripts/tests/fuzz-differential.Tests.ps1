# -----------------------------------------------------------------------
# <copyright file="fuzz-differential.Tests.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

# Regression tests for scripts/fuzz-differential.ps1 (Pester 5, Stage 6.5): equal outputs, exact numeric comparison,
# one mismatch saved as a candidate fixture, a missing-builtin exit counted apart, a crash, a timeout killed and counted as a
# crash, a stale -OutDir emptied, an
# unsafe -OutDir refused, and the pinned exact-1.23.0 refusal, against fake `opa` and `opanet` scripts under TestDrive:
# (no real opa, no network). Runs on the gate
# (build.yml).
#   pwsh -c "Invoke-Pester scripts/tests/fuzz-differential.Tests.ps1 -Output Detailed"

BeforeAll {
    $script:DiffScript = Join-Path $PSScriptRoot '..' 'fuzz-differential.ps1'

    # A fake tool: `version` prints `Version: $Version`; any other call appends its arguments to calls.log beside it
    # and answers for the program in its fifth argument (`eval --format json -d <name>.rego ...`) from
    # responses/<name>.out (stdout), .err (stderr) and .exit (exit code, 0 when absent), first sleeping for the seconds
    # in responses/<name>.sleep when present.
    function New-FakeTool {
        param([string] $Name, [string] $Version = '1.23.0')

        $dir = Join-Path $TestDrive "$Name-$([guid]::NewGuid().ToString('N'))"
        New-Item -ItemType Directory -Path (Join-Path $dir 'responses') -Force | Out-Null
        if ($IsWindows) {
            $path = Join-Path $dir "$Name.cmd"
            $text = "@echo off`r`nif `"%~1`"==`"version`" (`r`n  echo Version: $Version`r`n  exit /b 0`r`n)`r`n" +
                ">>`"%~dp0calls.log`" echo %*`r`nset `"r=%~dp0responses\%~n5`"`r`n" +
                "set s=0`r`nif exist `"%r%.sleep`" set /p s=<`"%r%.sleep`"`r`nif not `"%s%`"==`"0`" ping -n %s% 127.0.0.1 >nul`r`n" +
                "if exist `"%r%.out`" type `"%r%.out`"`r`nif exist `"%r%.err`" type `"%r%.err`" 1>&2`r`n" +
                "set code=0`r`nif exist `"%r%.exit`" set /p code=<`"%r%.exit`"`r`nexit /b %code%`r`n"
            [System.IO.File]::WriteAllText($path, $text)
        }
        else {
            $path = Join-Path $dir $Name
            $text = "#!/bin/sh`nd=`$(dirname `"`$0`")`nif [ `"`$1`" = version ]; then echo 'Version: $Version'; exit 0; fi`n" +
                "echo `"`$*`" >> `"`$d/calls.log`"`nr=`"`$d/responses/`$(basename `"`$5`" .rego)`"`n" +
                "if [ -f `"`$r.sleep`" ]; then sleep `"`$(cat `"`$r.sleep`")`"; fi`n" +
                "if [ -f `"`$r.out`" ]; then cat `"`$r.out`"; fi`nif [ -f `"`$r.err`" ]; then cat `"`$r.err`" >&2; fi`n" +
                "code=0`nif [ -f `"`$r.exit`" ]; then code=`$(cat `"`$r.exit`")`; fi`nexit `$code`n"
            [System.IO.File]::WriteAllText($path, $text)
            & chmod +x $path
        }

        return $path
    }

    function Set-Response {
        param([string] $Tool, [string] $Program, [string] $Stdout, [string] $Stderr, [int] $ExitCode = 0, [int] $SleepSec = 0)

        $responses = Join-Path (Split-Path -Parent $Tool) 'responses'
        [System.IO.File]::WriteAllText((Join-Path $responses "$Program.out"), $Stdout)
        if ($Stderr) { [System.IO.File]::WriteAllText((Join-Path $responses "$Program.err"), $Stderr) }
        if ($SleepSec -gt 0) { [System.IO.File]::WriteAllText((Join-Path $responses "$Program.sleep"), "$SleepSec") }
        [System.IO.File]::WriteAllText((Join-Path $responses "$Program.exit"), "$ExitCode")
    }

    function Get-Calls {
        param([string] $Tool)

        $log = Join-Path (Split-Path -Parent $Tool) 'calls.log'
        if (-not (Test-Path -LiteralPath $log)) { return @() }
        return @(Get-Content -LiteralPath $log | Where-Object { $_.Trim() })
    }

    # Three programs, p1 with an input; both tools answer {"result":true} for each unless a test says otherwise.
    function New-Programs {
        param([string] $Opa, [string] $Opanet)

        $dir = Join-Path $TestDrive "programs-$([guid]::NewGuid().ToString('N'))"
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
        foreach ($name in 'p1', 'p2', 'p3') {
            [System.IO.File]::WriteAllText((Join-Path $dir "$name.rego"), "package fuzz`n`n$name := true`n")
            Set-Response -Tool $Opa -Program $name -Stdout '{"result":true}'
            Set-Response -Tool $Opanet -Program $name -Stdout '{"result":true}'
        }

        [System.IO.File]::WriteAllText((Join-Path $dir 'p1.input.json'), '{"a": 1}')
        [System.IO.File]::WriteAllText((Join-Path $dir 'notes.txt'), 'not a program')
        return $dir
    }

    function Invoke-Diff {
        param([string] $Opa, [string] $Opanet, [string] $ProgramsDir, [string] $OutDir, [string[]] $Extra = @())

        $stderrFile = Join-Path $TestDrive "stderr-$([guid]::NewGuid().ToString('N')).txt"
        $stdout = & pwsh -NoProfile -NonInteractive -File $script:DiffScript -ProgramsDir $ProgramsDir -Opanet $Opanet -Opa $Opa -OutDir $OutDir @Extra 2> $stderrFile
        $exitCode = $LASTEXITCODE
        $lines = @($stdout | Where-Object { $_ -and $_.Trim() })
        return [pscustomobject]@{
            ExitCode = $exitCode
            Stdout   = $lines
            Stderr   = if (Test-Path -LiteralPath $stderrFile) { Get-Content -LiteralPath $stderrFile -Raw } else { '' }
            Summary  = if ($lines.Count -gt 0) { $lines[-1] | ConvertFrom-Json } else { $null }
        }
    }
}

Describe 'fuzz-differential.ps1' {
    BeforeEach {
        $opa = New-FakeTool -Name 'opa'
        $opanet = New-FakeTool -Name 'opanet'
        $programs = New-Programs -Opa $opa -Opanet $opanet
        $outDir = Join-Path $TestDrive "out-$([guid]::NewGuid().ToString('N'))"
    }

    It 'passes equal outputs, comparing JSON-normalised stdout' {
        # Key order, whitespace, line ends and number spelling are not differences.
        Set-Response -Tool $opa -Program 'p2' -Stdout '{"result":[{"b":1,"a":[1,"x"]}]}'
        Set-Response -Tool $opanet -Program 'p2' -Stdout "{ `"result`": [ { `"a`": [1.0, `"x`"],`r`n `"b`": 1e0 } ] }`r`n"

        $r = Invoke-Diff -Opa $opa -Opanet $opanet -ProgramsDir $programs -OutDir $outDir

        $r.ExitCode | Should -Be 0 -Because $r.Stderr
        $r.Stdout.Count | Should -Be 1 -Because 'the summary is the only stdout line'
        $r.Summary.iterations | Should -Be 3
        $r.Summary.crashes | Should -Be 0
        @($r.Summary.findings).Count | Should -Be 0
        $r.Summary.missingBuiltins | Should -Be 0
        $outDir | Should -Exist
        @(Get-ChildItem -LiteralPath $outDir -Force).Count | Should -Be 0
        $calls = Get-Calls $opanet
        $calls.Count | Should -Be 3
        $calls[0] | Should -Match '^eval --format json -d p1\.rego -i p1\.input\.json data\s*$'
        $calls[1] | Should -Match '^eval --format json -d p2\.rego data\s*$'
        (Get-Calls $opa) | Should -Be $calls
    }

    It 'saves a mismatch as a candidate fixture and fails the run' {
        Set-Response -Tool $opanet -Program 'p2' -Stdout '{"result":false}'

        $r = Invoke-Diff -Opa $opa -Opanet $opanet -ProgramsDir $programs -OutDir $outDir

        $r.ExitCode | Should -Not -Be 0
        $r.ExitCode | Should -Be 1 -Because $r.Stderr
        $r.Summary.iterations | Should -Be 3
        $r.Stdout[-1] | Should -Match '"findings":\[\{' -Because 'one finding is still a JSON array'
        $findings = @($r.Summary.findings)
        $findings.Count | Should -Be 1
        $findings[0].program | Should -Be 'p2.rego'
        $findings[0].reason | Should -Be 'stdout'
        $candidates = @(Get-ChildItem -LiteralPath $outDir)
        $candidates.Count | Should -Be 1
        $candidates[0].Name | Should -Be 'p2'
        $findings[0].fixture | Should -Be $candidates[0].FullName
        Join-Path $candidates[0].FullName 'p2.rego' | Should -Exist
        (Get-Content -Raw (Join-Path $candidates[0].FullName 'opa.json') | ConvertFrom-Json).stdout | Should -Be '{"result":true}'
        (Get-Content -Raw (Join-Path $candidates[0].FullName 'opanet.json') | ConvertFrom-Json).stdout | Should -Be '{"result":false}'
    }

    It 'reports a differing exit code as a finding' {
        Set-Response -Tool $opa -Program 'p3' -Stdout '{"errors":[]}' -ExitCode 1
        Set-Response -Tool $opanet -Program 'p3' -Stdout '{"errors":[]}' -ExitCode 0

        $r = Invoke-Diff -Opa $opa -Opanet $opanet -ProgramsDir $programs -OutDir $outDir

        $r.ExitCode | Should -Be 1
        $findings = @($r.Summary.findings)
        $findings.Count | Should -Be 1
        $findings[0].reason | Should -Be 'exitCode'
        $findings[0].opaExitCode | Should -Be 1
        $findings[0].opanetExitCode | Should -Be 0
        Join-Path $outDir 'p3' 'p3.rego' | Should -Exist
    }

    It 'counts a missing-builtin exit separately and passes' {
        Set-Response -Tool $opanet -Program 'p3' -Stdout '' -Stderr 'error: opanet_missing_builtins: http.send' -ExitCode 2

        $r = Invoke-Diff -Opa $opa -Opanet $opanet -ProgramsDir $programs -OutDir $outDir

        $r.ExitCode | Should -Be 0 -Because $r.Stderr
        $r.Summary.missingBuiltins | Should -Be 1
        $r.Summary.iterations | Should -Be 3
        @($r.Summary.findings).Count | Should -Be 0
        @(Get-ChildItem -LiteralPath $outDir -Force).Count | Should -Be 0
    }

    It 'counts an opanet exit outside 0, 1 and 2 as a crash and a finding' {
        Set-Response -Tool $opanet -Program 'p1' -Stdout '' -Stderr 'Unhandled exception.' -ExitCode 3

        $r = Invoke-Diff -Opa $opa -Opanet $opanet -ProgramsDir $programs -OutDir $outDir

        $r.ExitCode | Should -Be 1
        $r.Summary.crashes | Should -Be 1
        @($r.Summary.findings).Count | Should -Be 1
        @($r.Summary.findings)[0].reason | Should -Be 'crash'
        Join-Path $outDir 'p1' 'p1.input.json' | Should -Exist
    }

    It 'kills an opanet that outlives -TimeoutSec, counts it as a crash and runs the remaining programs' {
        Set-Response -Tool $opanet -Program 'p2' -Stdout '{"result":true}' -SleepSec 30

        $watch = [System.Diagnostics.Stopwatch]::StartNew()
        $r = Invoke-Diff -Opa $opa -Opanet $opanet -ProgramsDir $programs -OutDir $outDir -Extra @('-TimeoutSec', '1')
        $watch.Stop()

        $r.ExitCode | Should -Be 1 -Because $r.Stderr
        $watch.Elapsed.TotalSeconds | Should -BeLessThan 25 -Because 'the sleeping process tree is killed at the timeout'
        $r.Summary.iterations | Should -Be 3
        $r.Summary.crashes | Should -Be 1
        $findings = @($r.Summary.findings)
        $findings.Count | Should -Be 1
        $findings[0].program | Should -Be 'p2.rego'
        $findings[0].reason | Should -Be 'crash'
        $findings[0].opanetExitCode | Should -Be -1
        $findings[0].opaExitCode | Should -Be 0
        $opanetRecord = Get-Content -Raw (Join-Path $outDir 'p2' 'opanet.json') | ConvertFrom-Json
        $opanetRecord.timedOut | Should -BeTrue
        $opanetRecord.exitCode | Should -Be -1
        (Get-Content -Raw (Join-Path $outDir 'p2' 'opa.json') | ConvertFrom-Json).timedOut | Should -BeFalse
        $calls = Get-Calls $opanet
        $calls.Count | Should -Be 3 -Because 'the programs after the timed-out one still run'
        $calls[2] | Should -Match '^eval --format json -d p3\.rego data\s*$'
        @(Get-Calls $opa).Count | Should -Be 3
    }

    It 'compares numbers by exact value: equal spellings pass' {
        # Beyond decimal's 28-29 digits: 1e29 is 100000000000000000000000000000, and 5e-1 is 0.5.
        Set-Response -Tool $opa -Program 'p2' -Stdout '{"result":[100000000000000000000000000000,0.5,-0.0,1.000000000000000000000000000010]}'
        Set-Response -Tool $opanet -Program 'p2' -Stdout '{"result":[1e29,5E-1,0,100000000000000000000000000001e-29]}'

        $r = Invoke-Diff -Opa $opa -Opanet $opanet -ProgramsDir $programs -OutDir $outDir

        $r.ExitCode | Should -Be 0 -Because $r.Stderr
        @($r.Summary.findings).Count | Should -Be 0
    }

    It 'compares numbers by exact value: <OpaNumber> and <OpanetNumber> differ' -ForEach @(
        @{ OpaNumber = '1.00000000000000000000000000001'; OpanetNumber = '1.00000000000000000000000000002' }
        @{ OpaNumber = '1.00000000000000000000000000001'; OpanetNumber = '1000000000000000000000000000001e-30' }
        @{ OpaNumber = '100000000000000000000000000000'; OpanetNumber = '100000000000000000000000000001' }
        @{ OpaNumber = '1e400'; OpanetNumber = '1e401' }
    ) {
        Set-Response -Tool $opa -Program 'p2' -Stdout "{`"result`":$OpaNumber}"
        Set-Response -Tool $opanet -Program 'p2' -Stdout "{`"result`":$OpanetNumber}"

        $r = Invoke-Diff -Opa $opa -Opanet $opanet -ProgramsDir $programs -OutDir $outDir

        $r.ExitCode | Should -Be 1 -Because $r.Stderr
        $findings = @($r.Summary.findings)
        $findings.Count | Should -Be 1
        $findings[0].program | Should -Be 'p2.rego'
        $findings[0].reason | Should -Be 'stdout'
    }

    It 'refuses opa <version> before running any program' -ForEach @(@{ Version = '1.22.0' }, @{ Version = '1.23.1' }) {
        $wrongOpa = New-FakeTool -Name 'opa' -Version $Version

        $r = Invoke-Diff -Opa $wrongOpa -Opanet $opanet -ProgramsDir $programs -OutDir $outDir

        $r.ExitCode | Should -Not -Be 0
        $r.Stderr | Should -Match "requires opa 1\.23\.0, but .* reports version $([regex]::Escape($Version))\. No program was run\."
        $r.Stdout.Count | Should -Be 0
        Get-Calls $wrongOpa | Should -BeNullOrEmpty
        Get-Calls $opanet | Should -BeNullOrEmpty
        $outDir | Should -Not -Exist
    }

    It 'cannot be told to accept another opa version' {
        $wrongOpa = New-FakeTool -Name 'opa' -Version '1.22.0'

        $r = Invoke-Diff -Opa $wrongOpa -Opanet $opanet -ProgramsDir $programs -OutDir $outDir -Extra @('-RequiredVersion', '1.22.0')

        $r.ExitCode | Should -Not -Be 0
        $r.Stdout.Count | Should -Be 0
        Get-Calls $wrongOpa | Should -BeNullOrEmpty
        Get-Calls $opanet | Should -BeNullOrEmpty
        $outDir | Should -Not -Exist
    }

    It 'empties a stale -OutDir so only this run''s candidates remain' {
        $stale = Join-Path $outDir 'old-candidate'
        New-Item -ItemType Directory -Path $stale -Force | Out-Null
        [System.IO.File]::WriteAllText((Join-Path $stale 'opa.json'), '{}')
        [System.IO.File]::WriteAllText((Join-Path $outDir 'stale.txt'), 'from an earlier run')

        $r = Invoke-Diff -Opa $opa -Opanet $opanet -ProgramsDir $programs -OutDir $outDir

        $r.ExitCode | Should -Be 0 -Because $r.Stderr
        @($r.Summary.findings).Count | Should -Be 0
        $outDir | Should -Exist
        @(Get-ChildItem -LiteralPath $outDir -Force).Count | Should -Be 0

        New-Item -ItemType Directory -Path $stale -Force | Out-Null
        Set-Response -Tool $opanet -Program 'p2' -Stdout '{"result":false}'

        $r = Invoke-Diff -Opa $opa -Opanet $opanet -ProgramsDir $programs -OutDir $outDir

        $r.ExitCode | Should -Be 1 -Because $r.Stderr
        @(Get-ChildItem -LiteralPath $outDir -Force).Name | Should -Be @('p2')
    }

    It 'leaves a stale -OutDir untouched when it refuses' {
        $stale = Join-Path $outDir 'old-candidate'
        New-Item -ItemType Directory -Path $stale -Force | Out-Null
        $wrongOpa = New-FakeTool -Name 'opa' -Version '1.22.0'

        $r = Invoke-Diff -Opa $wrongOpa -Opanet $opanet -ProgramsDir $programs -OutDir $outDir

        $r.ExitCode | Should -Be 2
        $stale | Should -Exist
    }

    It 'refuses an -OutDir that contains -ProgramsDir, deleting nothing' {
        $r = Invoke-Diff -Opa $opa -Opanet $opanet -ProgramsDir $programs -OutDir (Split-Path -Parent $programs)

        $r.ExitCode | Should -Be 2
        $r.Stderr | Should -Match "-OutDir '.*' contains '.*programs-.*', and every run empties -OutDir\. No program was run\."
        $r.Stdout.Count | Should -Be 0
        Get-Calls $opa | Should -BeNullOrEmpty
        Get-Calls $opanet | Should -BeNullOrEmpty
        Join-Path $programs 'p1.rego' | Should -Exist
        $opa | Should -Exist
    }

    It 'refuses an -OutDir that is a file' {
        [System.IO.File]::WriteAllText($outDir, 'a file')

        $r = Invoke-Diff -Opa $opa -Opanet $opanet -ProgramsDir $programs -OutDir $outDir

        $r.ExitCode | Should -Be 2
        $r.Stderr | Should -Match 'is a file\. No program was run\.'
        Get-Calls $opanet | Should -BeNullOrEmpty
        Test-Path -LiteralPath $outDir -PathType Leaf | Should -BeTrue
    }

    It 'refuses a missing opa binary' {
        $r = Invoke-Diff -Opa (Join-Path $TestDrive 'no-such-opa') -Opanet $opanet -ProgramsDir $programs -OutDir $outDir

        $r.ExitCode | Should -Be 2
        $r.Stderr | Should -Match 'was not found\. OPA 1\.23\.0 is required'
        Get-Calls $opanet | Should -BeNullOrEmpty
        $outDir | Should -Not -Exist
    }

    It 'refuses a missing opanet tool' {
        $r = Invoke-Diff -Opa $opa -Opanet (Join-Path $TestDrive 'no-such-opanet') -ProgramsDir $programs -OutDir $outDir

        $r.ExitCode | Should -Be 2
        $r.Stderr | Should -Match "the opanet tool '.*no-such-opanet' was not found"
        Get-Calls $opa | Should -BeNullOrEmpty
        $outDir | Should -Not -Exist
    }
}
