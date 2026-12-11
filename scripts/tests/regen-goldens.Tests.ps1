# -----------------------------------------------------------------------
# <copyright file="regen-goldens.Tests.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

# Regression tests for scripts/regen-goldens.ps1 (Pester 5): the exact-1.23.0 refusal and the -Kind argument parsing,
# against fake `opa` scripts under TestDrive: (no real opa, no network). Runs on the gate (build.yml).
#   pwsh -c "Invoke-Pester scripts/tests/regen-goldens.Tests.ps1 -Output Detailed"

BeforeAll {
    $script:RegenScript = Join-Path $PSScriptRoot '..' 'regen-goldens.ps1'
    . (Join-Path $PSScriptRoot '..' 'lib' 'DeterministicArchive.ps1')

    # A fake opa: `version` prints $Version; any other command writes `fake-out` to stdout when it is `eval`, echoes
    # its arguments to stderr (the way `opa check --format json` reports), lists a staged `set` directory of its cwd
    # to stderr, and exits 1.
    function New-FakeOpa {
        param([string] $Version)

        $dir = Join-Path $TestDrive "opa-$Version"
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
        if ($IsWindows) {
            $path = Join-Path $dir 'opa.cmd'
            $text = "@echo off`r`nif `"%~1`"==`"version`" (`r`n  echo Version: $Version`r`n  exit /b 0`r`n)`r`n" +
                "if `"%~1`"==`"eval`" echo fake-out`r`necho fake-opa %* 1>&2`r`nif exist set\ (for %%f in (set\*) do echo staged %%~nxf 1>&2)`r`nexit /b 1`r`n"
            [System.IO.File]::WriteAllText($path, $text)
        }
        else {
            $path = Join-Path $dir 'opa'
            [System.IO.File]::WriteAllText($path, "#!/bin/sh`nif [ `"`$1`" = version ]; then echo 'Version: $Version'; exit 0; fi`n" +
                "if [ `"`$1`" = eval ]; then echo fake-out; fi`necho `"fake-opa `$*`" >&2`nif [ -d set ]; then for f in set/*; do echo `"staged `$(basename `"`$f`")`" >&2; done; fi`nexit 1`n")
            & chmod +x $path
        }

        return $path
    }

    # A test-data tree the script accepts: a cases.tar.gz recorded in SOURCE.txt, one capabilities command, and one
    # check command (cli/compile-errors) that stages its set as `set`.
    function New-TestData {
        $root = Join-Path $TestDrive "testdata-$([guid]::NewGuid().ToString('N'))"
        $fixture = Join-Path $root 'capabilities' 'fixture'
        New-Item -ItemType Directory -Path $fixture -Force | Out-Null
        $cases = [System.Text.Encoding]::UTF8.GetBytes('not really an archive')
        [System.IO.File]::WriteAllBytes((Join-Path $root 'cases.tar.gz'), $cases)
        [System.IO.File]::WriteAllText((Join-Path $root 'SOURCE.txt'), "archive_sha256: $(Get-Sha256Hex -Bytes $cases)`n")
        [System.IO.File]::WriteAllText((Join-Path $fixture 'caps.json'), "{}`n")
        [System.IO.File]::WriteAllText((Join-Path $root 'capabilities' 'commands.json'), (@'
{ "commands": [
  { "name": "report.json", "cwd": "fixture", "stream": "stderr", "args": ["check", "--capabilities", "caps.json"], "inputs": ["fixture/caps.json"] }
] }
'@))
        $set = Join-Path $root 'cli' 'compile-errors' 'recursion'
        New-Item -ItemType Directory -Path $set -Force | Out-Null
        [System.IO.File]::WriteAllText((Join-Path $set 'a.rego'), "package a`n")
        [System.IO.File]::WriteAllText((Join-Path $set 'b.rego'), "package b`n")
        [System.IO.File]::WriteAllText((Join-Path $root 'cli' 'compile-errors' 'commands.json'), (@'
{ "commands": [
  { "name": "recursion.json", "stage": { "from": "recursion", "to": "set" }, "stream": "stderr", "args": ["check", "--format", "json", "set"] },
  { "name": "recursion.all.txt", "stage": { "from": "recursion", "to": "set" }, "stream": "all", "args": ["eval", "-d", "set", "data"] }
] }
'@))
        return $root
    }

    function Get-TreeSnapshot {
        param([string] $Root)

        return @(Get-ChildItem -LiteralPath $Root -Recurse -File -Force | Sort-Object FullName |
                ForEach-Object { "$([System.IO.Path]::GetRelativePath($Root, $_.FullName))|$($_.Length)|$($_.LastWriteTimeUtc.Ticks)" })
    }

    function Invoke-Regen {
        param([string] $Opa, [string] $TestData, [string] $Kind)

        # A parameter-binding failure (-Kind outside the ValidateSet) is a terminating error, not an exit code.
        $command = "try { & '$($script:RegenScript)' -Opa '$Opa' -TestData '$TestData' -Kind $Kind } " +
            "catch { [Console]::Error.WriteLine(`$_.Exception.Message); exit 1 }; exit `$LASTEXITCODE"
        $log = & pwsh -NoProfile -Command $command 2>&1 | Out-String
        return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Log = $log }
    }
}

Describe 'regen-goldens.ps1' {
    It 'refuses opa <version> with -Kind cli and writes no file' -ForEach @(@{ Version = '1.22.0' }, @{ Version = '1.23.1' }) {
        $opa = New-FakeOpa -Version $Version
        $testData = New-TestData
        $before = Get-TreeSnapshot $testData

        $r = Invoke-Regen -Opa $opa -TestData $testData -Kind 'cli'

        $r.ExitCode | Should -Not -Be 0
        $r.Log | Should -Match "requires opa 1\.23\.0, but .* reports version $([regex]::Escape($Version))\. No goldens were modified\."
        Get-TreeSnapshot $testData | Should -Be $before
        Join-Path $testData 'goldens' | Should -Not -Exist
    }

    It 'refuses a missing opa binary' {
        $testData = New-TestData

        $r = Invoke-Regen -Opa (Join-Path $TestDrive 'no-such-opa') -TestData $testData -Kind 'cli'

        $r.ExitCode | Should -Be 1
        $r.Log | Should -Match 'was not found'
        Join-Path $testData 'goldens' | Should -Not -Exist
    }

    It 'accepts the new kind <kind> before the version check' -ForEach @(
        @{ Kind = 'capabilities' }, @{ Kind = 'cli,capabilities' }, @{ Kind = 'check' }, @{ Kind = 'eval,cli,check' }) {
        $r = Invoke-Regen -Opa (New-FakeOpa -Version '1.22.0') -TestData (New-TestData) -Kind $Kind

        $r.ExitCode | Should -Be 1
        $r.Log | Should -Match 'requires opa 1\.23\.0'
        $r.Log | Should -Not -Match 'ValidateSet|does not belong to the set'
    }

    It 'rejects the unknown kind <kind>' -ForEach @(@{ Kind = 'compile-errors' }, @{ Kind = 'nope' }) {
        $r = Invoke-Regen -Opa (New-FakeOpa -Version '1.23.0') -TestData (New-TestData) -Kind $Kind

        $r.ExitCode | Should -Not -Be 0
        $r.Log | Should -Match 'does not belong to the set'
    }

    It 'regenerates every kind by default, capabilities and check included' {
        $parameter = (Get-Command $script:RegenScript).Parameters['Kind']
        $valid = ($parameter.Attributes | Where-Object { $_ -is [System.Management.Automation.ValidateSetAttribute] }).ValidValues
        $ast = [System.Management.Automation.Language.Parser]::ParseFile($script:RegenScript, [ref] $null, [ref] $null)
        $default = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'Kind' } | ForEach-Object { $_.DefaultValue.Extent.Text }

        $valid | Should -Be @('parse', 'fmt', 'eval', 'cli', 'capabilities', 'check')
        $default | Should -Be "@('parse', 'fmt', 'eval', 'cli', 'capabilities', 'check')"
    }

    It 'runs a "stage" command in a temporary directory holding a copy of its set, recording every staged file' {
        $testData = New-TestData

        $r = Invoke-Regen -Opa (New-FakeOpa -Version '1.23.0') -TestData $testData -Kind 'check'

        $r.ExitCode | Should -Be 0 -Because $r.Log
        $goldens = Join-Path $testData 'goldens' 'check'
        $report = [System.IO.File]::ReadAllText((Join-Path $goldens 'recursion.json')) -split '\r?\n' | ForEach-Object { $_.Trim() } | Where-Object { $_ }
        $report | Should -Be @('fake-opa check --format json set', 'staged a.rego', 'staged b.rego')
        Join-Path $testData 'cli' 'compile-errors' 'set' | Should -Not -Exist
        $sidecar = Get-Content -LiteralPath (Join-Path $testData 'goldens' 'check.meta.json') -Raw | ConvertFrom-Json
        $sidecar.kind | Should -Be 'check'
        $sidecar.inputRoot | Should -Be 'cli/compile-errors'
        $sidecar.golden | Should -Be 'check/'
        @($sidecar.inputs.PSObject.Properties.Name) | Should -Be @('commands.json', 'recursion/a.rego', 'recursion/b.rego')
        @($sidecar.goldens.'recursion.json'.inputs) | Should -Be @('commands.json', 'recursion/a.rego', 'recursion/b.rego')
        $sidecar.goldens.'recursion.json'.stream | Should -Be 'stderr'
        $sidecar.goldens.'recursion.json'.exitCode | Should -Be 1
        $sidecar.goldens.'recursion.json'.stage.from | Should -Be 'recursion'
        $sidecar.goldens.'recursion.json'.stage.to | Should -Be 'set'
        $sidecar.goldens.'recursion.json'.PSObject.Properties['cwd'] | Should -BeNullOrEmpty
    }

    It 'stores exit code, stdout and stderr as the golden of a "stream": "all" command' {
        $testData = New-TestData

        $r = Invoke-Regen -Opa (New-FakeOpa -Version '1.23.0') -TestData $testData -Kind 'check'

        $r.ExitCode | Should -Be 0 -Because $r.Log
        $golden = [System.IO.File]::ReadAllText((Join-Path $testData 'goldens' 'check' 'recursion.all.txt'))
        $golden | Should -Match '^exit: 1\n--- stdout\nfake-out\s*\n--- stderr\nfake-opa eval -d set data'
        $golden | Should -Match 'staged b\.rego'
        Join-Path $testData 'goldens' 'check' 'recursion.all.txt.stderr' | Should -Not -Exist
        $sidecar = Get-Content -LiteralPath (Join-Path $testData 'goldens' 'check.meta.json') -Raw | ConvertFrom-Json
        $sidecar.goldens.'recursion.all.txt'.stream | Should -Be 'all'
        $sidecar.goldens.'recursion.all.txt'.exitCode | Should -Be 1
    }

    It 'stores the stderr report as the golden of a "stream": "stderr" command run in its cwd' {
        $testData = New-TestData

        $r = Invoke-Regen -Opa (New-FakeOpa -Version '1.23.0') -TestData $testData -Kind 'capabilities'

        $r.ExitCode | Should -Be 0 -Because $r.Log
        $golden = Join-Path $testData 'goldens' 'capabilities' 'report.json'
        [System.IO.File]::ReadAllText($golden).Trim() | Should -Be 'fake-opa check --capabilities caps.json'
        Join-Path $testData 'goldens' 'capabilities' 'report.json.stderr' | Should -Not -Exist
        $sidecar = Get-Content -LiteralPath (Join-Path $testData 'goldens' 'capabilities.meta.json') -Raw | ConvertFrom-Json
        $sidecar.kind | Should -Be 'capabilities'
        $sidecar.inputRoot | Should -Be 'capabilities'
        $sidecar.golden | Should -Be 'capabilities/'
        @($sidecar.inputs.PSObject.Properties.Name) | Should -Be @('commands.json', 'fixture/caps.json')
        $sidecar.goldens.'report.json'.stream | Should -Be 'stderr'
        $sidecar.goldens.'report.json'.exitCode | Should -Be 1
        @($sidecar.goldens.'report.json'.args) | Should -Be @('check', '--capabilities', 'caps.json')
        $sidecar.goldens.'report.json'.cwd | Should -Be 'fixture'
        $sidecar.goldens.'report.json'.PSObject.Properties['stage'] | Should -BeNullOrEmpty
    }

    It 'fails, writing no golden, when a command names an input that does not exist' {
        $testData = New-TestData
        Remove-Item -LiteralPath (Join-Path $testData 'capabilities' 'fixture' 'caps.json')

        $r = Invoke-Regen -Opa (New-FakeOpa -Version '1.23.0') -TestData $testData -Kind 'capabilities'

        $r.ExitCode | Should -Not -Be 0
        $r.Log | Should -Match "references missing file 'fixture/caps.json'"
        Join-Path $testData 'goldens' | Should -Not -Exist
    }
}
