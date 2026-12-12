# -----------------------------------------------------------------------
# <copyright file="run-acceptance-selection.Tests.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

# Regression tests for scripts/run-acceptance-selection.ps1 (Pester 5): a `dotnet` shim under TestDrive: logs each call's
# argv and OPANET_ACCEPTANCE_JOURNAL, writes an empty manifest for `run ... expected` and a zero-test TRX for `test`;
# no build and no network.
#   pwsh -c "Invoke-Pester scripts/tests/run-acceptance-selection.Tests.ps1 -Output Detailed"
# CI runs this file on the Release/ubuntu leg of build.yml, beside verify-acceptance-run.Tests.ps1.

BeforeAll {
    $script:Wrapper = Join-Path $PSScriptRoot '..' 'run-acceptance-selection.ps1'
    $script:Verifier = Join-Path $PSScriptRoot '..' 'verify-acceptance-run.ps1'

    # The shim body, run as dotnet.ps1 (resolved by PowerShell) or through an executable `dotnet` on Linux and macOS.
    $script:ShimBody = @'
$ErrorActionPreference = 'Stop'
$argv = @($args | ForEach-Object { "$_" })
$journal = $env:OPANET_ACCEPTANCE_JOURNAL
$stale = Join-Path (Get-Location).Path 'TestResults/off-gate/acceptance-executed.jsonl'
$entry = [ordered]@{
    argv           = $argv
    journal        = $journal
    staleJournal   = (Test-Path -LiteralPath $stale) -and ((Get-Content -LiteralPath $stale -Raw) -match 'stale')
}
Add-Content -LiteralPath $env:DOTNET_SHIM_LOG -Value ($entry | ConvertTo-Json -Compress)

if ($argv[0] -eq 'run' -and $argv -contains 'expected') {
    $out = $argv[[array]::IndexOf($argv, '--out') + 1]
    $selection = $argv[[array]::IndexOf($argv, '--selection') + 1]
    # As HeadSha.FromProcess() off GitHub: GITHUB_SHA, else git rev-parse HEAD of the checkout the CLI runs in.
    $headSha = $env:GITHUB_SHA
    if ([string]::IsNullOrWhiteSpace($headSha)) {
        $headSha = @(& git rev-parse HEAD 2>$null) | Select-Object -First 1
    }
    $manifest = [ordered]@{
        schema = 'opanet-acceptance-expected/v1'; selection = $selection; headSha = $headSha
        ledgerCases = 0; expectedCaseRows = @(); expectedTrxTests = @()
    }
    Set-Content -LiteralPath $out -Value ($manifest | ConvertTo-Json -Depth 5)
}
elseif ($argv[0] -eq 'test') {
    $results = $argv[[array]::IndexOf($argv, '--results-directory') + 1]
    $runOutcome = if ($env:DOTNET_SHIM_RUN_OUTCOME) { $env:DOTNET_SHIM_RUN_OUTCOME } else { 'Completed' }
    $runInfo = if ($env:DOTNET_SHIM_RUN_INFO) { $env:DOTNET_SHIM_RUN_INFO } else { 'No test matches the given testcase filter in /repo/bin/Debug/net10.0/OpaNet.Acceptance.MsTest.dll' }
    Set-Content -LiteralPath (Join-Path $results 'shim.trx') -Value @"
<?xml version="1.0" encoding="utf-8"?>
<TestRun id="$([guid]::NewGuid())" name="shim" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <ResultSummary outcome="$runOutcome">
    <Counters total="0" executed="0" passed="0" failed="0" error="0" notExecuted="0" />
    <RunInfos><RunInfo computerName="shim" outcome="Warning"><Text>$runInfo</Text></RunInfo></RunInfos>
  </ResultSummary>
</TestRun>
"@
    if ($env:DOTNET_SHIM_TEST_EXIT) {
        exit ([int] $env:DOTNET_SHIM_TEST_EXIT)
    }
}

exit 0
'@
}

Describe 'run-acceptance-selection.ps1' {
    BeforeEach {
        $script:Root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $script:Bin = Join-Path $script:Root 'shim-bin'
        New-Item -ItemType Directory -Path $script:Bin | Out-Null
        Set-Content -LiteralPath (Join-Path $script:Bin 'dotnet.ps1') -Value $script:ShimBody
        # The wrapper runs the verifier of -RepositoryRoot, the checkout under test.
        New-Item -ItemType Directory -Path (Join-Path $script:Root 'scripts') | Out-Null
        Copy-Item -LiteralPath $script:Verifier -Destination (Join-Path $script:Root 'scripts')
        if (-not $IsWindows) {
            $launcher = Join-Path $script:Bin 'dotnet'
            Set-Content -LiteralPath $launcher -Value "#!/bin/sh`nexec pwsh -NoProfile -File `"`$(dirname `"`$0`")/dotnet.ps1`" `"`$@`"`n"
            & chmod +x $launcher
        }

        $script:Log = Join-Path $script:Root 'dotnet-shim.log'
        $script:SavedEnvironment = @{}
        foreach ($name in 'PATH', 'DOTNET_SHIM_LOG', 'OPANET_ACCEPTANCE_JOURNAL', 'GITHUB_EVENT_NAME', 'GITHUB_EVENT_PATH', 'GITHUB_SHA', 'DOTNET_SHIM_TEST_EXIT', 'DOTNET_SHIM_RUN_OUTCOME', 'DOTNET_SHIM_RUN_INFO') {
            $script:SavedEnvironment[$name] = [Environment]::GetEnvironmentVariable($name)
        }

        $env:PATH = $script:Bin + [IO.Path]::PathSeparator + $env:PATH
        $env:DOTNET_SHIM_LOG = $script:Log
        $env:OPANET_ACCEPTANCE_JOURNAL = $null
        $env:GITHUB_EVENT_NAME = 'push'
        $env:GITHUB_EVENT_PATH = $null
        $env:GITHUB_SHA = 'sss000'
        $env:DOTNET_SHIM_TEST_EXIT = $null
        $env:DOTNET_SHIM_RUN_OUTCOME = $null
        $env:DOTNET_SHIM_RUN_INFO = $null
    }

    AfterEach {
        foreach ($name in $script:SavedEnvironment.Keys) {
            [Environment]::SetEnvironmentVariable($name, $script:SavedEnvironment[$name])
        }
    }

    It 'wires the manifest, a fresh journal and the selection filter in order' {
        $results = Join-Path $script:Root 'TestResults' 'off-gate'
        New-Item -ItemType Directory -Path $results | Out-Null
        Set-Content -LiteralPath (Join-Path $results 'acceptance-executed.jsonl') -Value '{"suite":"stale","case":"stale","row":null}'

        $output = @(& pwsh -NoProfile -File $script:Wrapper -Selection off-gate -RepositoryRoot $script:Root 2>&1 | ForEach-Object { "$_" })
        $exitCode = $LASTEXITCODE

        $exitCode | Should -Be 0 -Because ($output -join "`n")
        $calls = @(Get-Content -LiteralPath $script:Log | ForEach-Object { $_ | ConvertFrom-Json })
        $calls.Count | Should -Be 3
        $calls[0].argv[0] | Should -Be 'build'
        $calls[0].argv | Should -Contain 'tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest'

        $calls[1].argv[0] | Should -Be 'run'
        ($calls[1].argv -join ' ') | Should -Match 'expected --selection off-gate --assembly \S*OpaNet\.Acceptance\.MsTest\.dll --out TestResults/off-gate/acceptance-expected\.json$'

        $test = $calls[2]
        $test.argv[0] | Should -Be 'test'
        $test.journal | Should -Be 'TestResults/off-gate/acceptance-executed.jsonl'
        $test.argv | Should -Contain '--no-build'
        $test.argv[[array]::IndexOf($test.argv, '--filter') + 1] | Should -Be 'TestCategory=active&TestCategory=off-gate'
        $test.argv[[array]::IndexOf($test.argv, '--results-directory') + 1] | Should -Be 'TestResults/off-gate'
        $test.staleJournal | Should -BeFalse

        foreach ($call in $calls[0], $calls[1]) {
            $call.journal | Should -BeNullOrEmpty
        }
        $env:OPANET_ACCEPTANCE_JOURNAL | Should -BeNullOrEmpty
        $output -join "`n" | Should -Match 'verified'
    }

    It 'checks the manifest against the HEAD of -RepositoryRoot, not of the script checkout, with GITHUB_SHA unset (D-12)' {
        $env:GITHUB_EVENT_NAME = $null
        $env:GITHUB_SHA = $null
        & git -C $script:Root init --quiet
        & git -C $script:Root -c user.name=shim -c user.email=shim@example.invalid commit --quiet --allow-empty -m 'scratch checkout'
        $rootHead = "$(& git -C $script:Root rev-parse HEAD)".Trim()
        $scriptHead = "$(& git -C $PSScriptRoot rev-parse HEAD 2>$null)".Trim()
        $rootHead | Should -Match '^[0-9a-f]{40}$'
        $rootHead | Should -Not -Be $scriptHead

        $output = @(& pwsh -NoProfile -File $script:Wrapper -Selection off-gate -RepositoryRoot $script:Root 2>&1 | ForEach-Object { "$_" })
        $text = $output -join "`n"

        $LASTEXITCODE | Should -Be 0 -Because $text
        $text | Should -Match ('"expectedHeadSha":\s*"' + $rootHead + '"')
        $text | Should -Match ('"headSha":\s*"' + $rootHead + '"')
    }

    It 'fails before verifying when -RepositoryRoot has no scripts/verify-acceptance-run.ps1' {
        Remove-Item -LiteralPath (Join-Path $script:Root 'scripts') -Recurse -Force

        $output = @(& pwsh -NoProfile -File $script:Wrapper -Selection off-gate -RepositoryRoot $script:Root 2>&1 | ForEach-Object { "$_" })

        $LASTEXITCODE | Should -Be 1
        $output -join "`n" | Should -Match 'verify-acceptance-run\.ps1'' does not exist'
    }

    It 'fails when a step fails and runs nothing after it' {
        Set-Content -LiteralPath (Join-Path $script:Bin 'dotnet.ps1') -Value ($script:ShimBody -replace 'exit 0\s*$', "if (`$argv[0] -eq 'run') { exit 3 }`nexit 0")

        $output = @(& pwsh -NoProfile -File $script:Wrapper -Selection ci-only -RepositoryRoot $script:Root 2>&1 | ForEach-Object { "$_" })
        $exitCode = $LASTEXITCODE

        $exitCode | Should -Be 1
        $output -join "`n" | Should -Match 'suiterun expected exited 3'
        $calls = @(Get-Content -LiteralPath $script:Log | ForEach-Object { $_ | ConvertFrom-Json })
        @($calls | ForEach-Object { $_.argv[0] }) | Should -Be @('build', 'run')
    }

    It 'fails a run whose TRX misses an expected test' {
        $withTest = $script:ShimBody -replace "expectedTrxTests = @\(\)", "expectedTrxTests = @([ordered]@{ testClass = 'OpaNet.Acceptance.Suites.Suite_DeploymentLifecycle'; displayName = 'dep-009-deploy-without-internet-access' })"
        Set-Content -LiteralPath (Join-Path $script:Bin 'dotnet.ps1') -Value $withTest

        $output = @(& pwsh -NoProfile -File $script:Wrapper -Selection ci-only -RepositoryRoot $script:Root 2>&1 | ForEach-Object { "$_" })

        $LASTEXITCODE | Should -Be 1
        $output -join "`n" | Should -Match 'verify-acceptance-run\.ps1 exited 1'
    }

    It 'excuses a non-zero test exit for an empty selection only when the TRX shows an unmatched filter' {
        $env:DOTNET_SHIM_TEST_EXIT = '1'

        $output = @(& pwsh -NoProfile -File $script:Wrapper -Selection off-gate -RepositoryRoot $script:Root 2>&1 | ForEach-Object { "$_" })

        $LASTEXITCODE | Should -Be 0 -Because ($output -join "`n")
        $output -join "`n" | Should -Match 'dotnet test exited 1 because the filter matched no test'
    }

    It 'fails an empty selection whose test process errored out with a zero-result TRX' {
        $env:DOTNET_SHIM_TEST_EXIT = '7'
        $env:DOTNET_SHIM_RUN_OUTCOME = 'Error'
        $env:DOTNET_SHIM_RUN_INFO = 'The active test run was aborted. Reason: Test host process crashed in /repo/bin/Release/net10.0/OpaNet.Acceptance.MsTest.dll'

        $output = @(& pwsh -NoProfile -File $script:Wrapper -Selection off-gate -RepositoryRoot $script:Root 2>&1 | ForEach-Object { "$_" })
        $text = $output -join "`n"

        $LASTEXITCODE | Should -Be 1 -Because $text
        $text | Should -Match 'dotnet test exited 7 and its TRX does not show a clean run whose filter matched no test'
        $text | Should -Match "ResultSummary outcome is 'Error'"
        $text | Should -Not -Match 'run-acceptance-selection \[off-gate\]: verified'
    }

    It 'passes -Configuration <Configuration> to every call and the assembly path (D-40)' -TestCases @(
        @{ Arguments = @(); Configuration = 'Release' }
        @{ Arguments = @('-Configuration', 'Debug'); Configuration = 'Debug' }
    ) {
        param($Arguments, $Configuration)

        $output = @(& pwsh -NoProfile -File $script:Wrapper -Selection ci-only @Arguments -RepositoryRoot $script:Root 2>&1 | ForEach-Object { "$_" })

        $LASTEXITCODE | Should -Be 0 -Because ($output -join "`n")
        $calls = @(Get-Content -LiteralPath $script:Log | ForEach-Object { $_ | ConvertFrom-Json })
        @($calls | ForEach-Object { $_.argv[0] }) | Should -Be @('build', 'run', 'test')
        foreach ($call in $calls) {
            $call.argv[[array]::IndexOf($call.argv, '-c') + 1] | Should -BeExactly $Configuration
        }

        $assembly = $calls[1].argv[[array]::IndexOf($calls[1].argv, '--assembly') + 1] -replace '\\', '/'
        $assembly | Should -BeLike "*OpaNet.Acceptance.MsTest/bin/$Configuration/net10.0/OpaNet.Acceptance.MsTest.dll"
    }

    It 'rejects a -Configuration outside Debug and Release before any call (D-40)' {
        $output = @(& pwsh -NoProfile -File $script:Wrapper -Selection ci-only -Configuration Retail -RepositoryRoot $script:Root 2>&1 | ForEach-Object { "$_" })

        $LASTEXITCODE | Should -Not -Be 0
        $output -join "`n" | Should -Match 'Configuration'
        Test-Path -LiteralPath $script:Log | Should -BeFalse
    }
}
