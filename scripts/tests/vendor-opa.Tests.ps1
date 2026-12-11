# -----------------------------------------------------------------------
# <copyright file="vendor-opa.Tests.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

# Off-gate regression tests for scripts/vendor-opa.ps1 (Pester 5). Needs git; no network.
#   pwsh -c "Invoke-Pester scripts/tests/vendor-opa.Tests.ps1 -Output Detailed"

BeforeAll {
    $script:VendorScript = Join-Path $PSScriptRoot '..' 'vendor-opa.ps1'
    . (Join-Path $PSScriptRoot '..' 'lib' 'DeterministicArchive.ps1')

    function New-UpstreamFixture {
        $repo = Join-Path ([System.IO.Path]::GetTempPath()) "opanet-vendor-test-$([guid]::NewGuid().ToString('N'))"
        $corpus = Join-Path $repo 'v1' 'test' 'cases' 'testdata' 'v1'
        New-Item -ItemType Directory -Path (Join-Path $corpus 'logic') -Force | Out-Null
        [System.IO.File]::WriteAllText((Join-Path $corpus 'logic' 'test-and.yaml'), "cases: []`n")
        [System.IO.File]::WriteAllText((Join-Path $corpus 'test-root.yaml'), "cases:`r`n- note: crlf kept`r`n")
        foreach ($name in 'capabilities.json', 'builtin_metadata.json', 'LICENSE') {
            [System.IO.File]::WriteAllText((Join-Path $repo $name), "upstream $name`n")
        }

        $compileCases = Join-Path $repo 'v1' 'test' 'compilecases' 'testdata' 'v1'
        New-Item -ItemType Directory -Path (Join-Path $compileCases 'safety') -Force | Out-Null
        [System.IO.File]::WriteAllText((Join-Path $compileCases 'safety' 'test-safety.yaml'), "cases: []`n")
        $scheduler = Join-Path $repo 'v1' 'test' 'scheduler'
        New-Item -ItemType Directory -Path (Join-Path $scheduler 'testdata') -Force | Out-Null
        [System.IO.File]::WriteAllText((Join-Path $scheduler 'scheduler_test.go'), "package scheduler`n")
        [System.IO.File]::WriteAllText((Join-Path $scheduler 'testdata' 'data_10nodes_30pods.json'), "{}`n")

        & git -c init.defaultBranch=main init --quiet $repo
        & git -C $repo -c core.autocrlf=false add --all
        & git -C $repo -c user.name=t -c user.email=t@example.com commit --quiet -m upstream
        return [pscustomobject]@{ Repo = $repo; Corpus = $corpus; Commit = (& git -C $repo rev-parse HEAD).Trim() }
    }

    function Invoke-Vendor {
        param($Fixture, [string] $Commit = $Fixture.Commit)

        $destination = "$($Fixture.Repo)-out"
        # Prints the terminating error's message unwrapped (the default error view wraps at console width).
        $runner = 'param($s, $src, $c, $d) try { & $s -SourceDir $src -Commit $c -Destination $d } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }'
        $log = & pwsh -NoProfile -Command "& { $runner } '$($script:VendorScript)' '$($Fixture.Repo)' '$Commit' '$destination'" 2>&1 | Out-String
        return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Log = $log; Destination = $destination }
    }
}

Describe 'vendor-opa.ps1' {
    BeforeEach { $script:fixture = New-UpstreamFixture }

    AfterEach {
        Remove-Item -LiteralPath $script:fixture.Repo, "$($script:fixture.Repo)-out" -Recurse -Force -ErrorAction SilentlyContinue
    }

    It 'vendors the committed bytes of a clean checkout' {
        $r = Invoke-Vendor $script:fixture

        $r.ExitCode | Should -Be 0 -Because $r.Log
        $entries = Read-TarGzEntries -Bytes ([System.IO.File]::ReadAllBytes((Join-Path $r.Destination 'cases.tar.gz')))
        @($entries.Keys) | Should -Be @('logic/test-and.yaml', 'test-root.yaml')
        [System.Text.Encoding]::UTF8.GetString($entries['test-root.yaml']) | Should -Be "cases:`r`n- note: crlf kept`r`n"
        Get-Content -Raw (Join-Path $r.Destination 'SOURCE.txt') | Should -Match "commit: $($script:fixture.Commit)"
    }

    It 'copies the compile cases and scheduler sources verbatim and records their hashes' {
        $r = Invoke-Vendor $script:fixture

        $r.ExitCode | Should -Be 0 -Because $r.Log
        Get-Content -Raw (Join-Path $r.Destination 'compilecases' 'safety' 'test-safety.yaml') | Should -Be "cases: []`n"
        Get-Content -Raw (Join-Path $r.Destination 'scheduler' 'scheduler_test.go') | Should -Be "package scheduler`n"
        Test-Path -LiteralPath (Join-Path $r.Destination 'scheduler' 'testdata' 'data_10nodes_30pods.json') | Should -BeTrue
        $source = Get-Content -Raw (Join-Path $r.Destination 'SOURCE.txt')
        $source | Should -Match '(?m)^compilecases_entries: 1$'
        $source | Should -Match '(?m)^compilecases/safety/test-safety\.yaml_sha256: [0-9a-f]{64}$'
        $source | Should -Match '(?m)^scheduler/testdata/data_10nodes_30pods\.json_sha256: [0-9a-f]{64}$'
        Get-Content -Raw (Join-Path $r.Destination 'NOTICE') | Should -Match 'Apache License, Version 2\.0'
    }

    It 'refuses a modified scheduler source' {
        Add-Content -LiteralPath (Join-Path $script:fixture.Repo 'v1' 'test' 'scheduler' 'scheduler_test.go') -Value '// local edit'

        $r = Invoke-Vendor $script:fixture

        $r.ExitCode | Should -Not -Be 0
        $r.Log | Should -Match 'scheduler_test\.go'
        Test-Path -LiteralPath $r.Destination | Should -BeFalse
    }

    It 'refuses a modified tracked corpus file and writes nothing' {
        Add-Content -LiteralPath (Join-Path $script:fixture.Corpus 'logic' 'test-and.yaml') -Value '# local edit'

        $r = Invoke-Vendor $script:fixture

        $r.ExitCode | Should -Not -Be 0
        $r.Log | Should -Match 'local changes to pinned inputs'
        $r.Log | Should -Match 'test-and\.yaml'
        Test-Path -LiteralPath $r.Destination | Should -BeFalse
    }

    It 'refuses an untracked corpus file' {
        [System.IO.File]::WriteAllText((Join-Path $script:fixture.Corpus 'logic' 'test-extra.yaml'), "cases: []`n")

        $r = Invoke-Vendor $script:fixture

        $r.ExitCode | Should -Not -Be 0
        $r.Log | Should -Match 'test-extra\.yaml'
        Test-Path -LiteralPath $r.Destination | Should -BeFalse
    }

    It 'refuses a modified verbatim file' {
        Add-Content -LiteralPath (Join-Path $script:fixture.Repo 'LICENSE') -Value 'changed'

        $r = Invoke-Vendor $script:fixture

        $r.ExitCode | Should -Not -Be 0
        $r.Log | Should -Match 'LICENSE'
        Test-Path -LiteralPath $r.Destination | Should -BeFalse
    }

    It 'refuses a checkout that is not the pinned commit' {
        $r = Invoke-Vendor $script:fixture -Commit '7c0ba9d'

        $r.ExitCode | Should -Not -Be 0
        $r.Log | Should -Match 'Refusing to vendor'
        Test-Path -LiteralPath $r.Destination | Should -BeFalse
    }
}
