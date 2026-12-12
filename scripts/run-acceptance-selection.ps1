# -----------------------------------------------------------------------
# <copyright file="run-acceptance-selection.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

<#
.SYNOPSIS
    Runs and verifies one non-gate acceptance selection (ci-only or off-gate) by identity (Stage 6.7).

.DESCRIPTION
    The only supported ci-only and off-gate verification command. Neither the ci-only filter nor the MsTest-only
    off-gate run executes AcceptanceGuardTests, so the expected manifest comes from `suiterun expected` instead. From
    -RepositoryRoot (default: the checkout of this script), in order:
      1. deletes and recreates TestResults/<selection>, so the journal starts empty;
      2. dotnet build tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest -c <Configuration>;
      3. dotnet run --project tests/bdd/bindings/dotnet/OpaNet.Acceptance.Cli -c <Configuration> -- expected
         --selection <selection> --assembly <the built OpaNet.Acceptance.MsTest.dll>
         --out TestResults/<selection>/acceptance-expected.json;
      4. dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest -c <Configuration> --no-build
         --filter "TestCategory=active&TestCategory=<selection>" --logger trx --results-directory TestResults/<selection>,
         with OPANET_ACCEPTANCE_JOURNAL=TestResults/<selection>/acceptance-executed.jsonl for that child process only;
      5. <RepositoryRoot>/scripts/verify-acceptance-run.ps1 -Selection <selection> -ResultsDirectory TestResults/<selection>:
         the verifier of the checkout under test, so its code and its D-12 `git rev-parse HEAD` fallback (no GITHUB_*
         event) describe the same commit `suiterun expected` stamped, not the checkout this script runs from.
    Exits 1 when any step fails. A non-zero `dotnet test` exit is excused only when the manifest's expectedTrxTests is
    empty and the one acceptance TRX shows a clean run whose filter matched no test (no counted, errored or aborted
    result, and VSTest's "No test matches the given testcase filter" message); a crash, abort or any other failure of
    the test process fails the run. The verifier still requires the zero-result TRX.

.PARAMETER Selection
    ci-only or off-gate. The gate is verified by the plain `dotnet test` of build.yml, not by this script.

.PARAMETER Configuration
    Debug or Release (default Release, D-40: the value every CI caller passes, and the configuration ./packages and
    the designer host are packed and published in). The one value reaches the build, run and test calls and the
    --assembly path, so the manifest comes from the assembly the test call runs.

.PARAMETER RepositoryRoot
    The checkout to build, test and verify in; TestResults/<selection> is created under it, and its
    scripts/verify-acceptance-run.ps1 checks the run.

.EXAMPLE
    pwsh scripts/run-acceptance-selection.ps1 -Selection off-gate

.EXAMPLE
    pwsh scripts/run-acceptance-selection.ps1 -Selection ci-only -Configuration Debug
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('ci-only', 'off-gate')]
    [string] $Selection,
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',
    [ValidateNotNullOrEmpty()]
    [string] $RepositoryRoot = (Join-Path $PSScriptRoot '..')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$MsTestProject = 'tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest'
$CliProject = 'tests/bdd/bindings/dotnet/OpaNet.Acceptance.Cli'
$ResultsDirectory = "TestResults/$Selection"
$ManifestPath = "$ResultsDirectory/acceptance-expected.json"
$JournalPath = "$ResultsDirectory/acceptance-executed.jsonl"
$JournalVariable = 'OPANET_ACCEPTANCE_JOURNAL'

function Write-Step([string] $Message) {
    Write-Host "run-acceptance-selection [$Selection]: $Message"
}

function Fail([string] $Message) {
    Write-Host "::error::run-acceptance-selection [$Selection]: $Message"
    exit 1
}

# Whether the results folder holds exactly one TRX of the acceptance assembly, and it is a clean run whose filter matched
# no test: nothing counted, run outcome not Aborted/Error/Timeout/Failed, and VSTest's unmatched-filter message. Only that
# excuses a non-zero `dotnet test` exit, and only for an empty selection; a crash, abort or build error never does.
function Test-UnmatchedFilterRun([string] $Directory) {
    $namespace = @{ t = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010' }
    $runs = [System.Collections.Generic.List[xml]]::new()
    foreach ($file in @(Get-ChildItem -LiteralPath $Directory -Filter '*.trx' -File -ErrorAction SilentlyContinue)) {
        try { $runs.Add([xml] (Get-Content -LiteralPath $file.FullName -Raw)) } catch { return $false }
    }

    if ($runs.Count -ne 1) {
        return $false
    }

    $trx = $runs[0]
    $summary = Select-Xml -Xml $trx -XPath '/t:TestRun/t:ResultSummary' -Namespace $namespace | Select-Object -First 1
    $counters = Select-Xml -Xml $trx -XPath '/t:TestRun/t:ResultSummary/t:Counters' -Namespace $namespace | Select-Object -First 1
    if ($null -eq $summary -or $null -eq $counters) {
        return $false
    }

    if ($summary.Node.GetAttribute('outcome') -in 'Aborted', 'Error', 'Timeout', 'Failed') {
        return $false
    }

    foreach ($name in 'total', 'executed', 'failed', 'error', 'timeout', 'aborted') {
        $text = $counters.Node.GetAttribute($name)
        if ($text -ne '' -and $text -ne '0') {
            return $false
        }
    }

    if (@(Select-Xml -Xml $trx -XPath '/t:TestRun/t:Results/*' -Namespace $namespace).Count -ne 0) {
        return $false
    }

    $messages = @(Select-Xml -Xml $trx -XPath '//t:RunInfo/t:Text' -Namespace $namespace | ForEach-Object { $_.Node.InnerText })
    return @($messages | Where-Object { $_ -match 'No test matches the given testcase filter' -and $_ -match 'OpaNet\.Acceptance\.MsTest\.dll' }).Count -gt 0
}

Push-Location -LiteralPath $RepositoryRoot
try {
    # 1. A fresh results folder: a stale journal line or TRX of an earlier run must not count for this one.
    if (Test-Path -LiteralPath $ResultsDirectory) {
        Remove-Item -LiteralPath $ResultsDirectory -Recurse -Force
    }

    New-Item -ItemType Directory -Path $ResultsDirectory -Force | Out-Null

    # 2.
    Write-Step "dotnet build $MsTestProject -c $Configuration"
    & dotnet build $MsTestProject -c $Configuration
    if ($LASTEXITCODE -ne 0) {
        Fail "dotnet build exited $LASTEXITCODE"
    }

    # 3. The manifest of the selection over the committed suites and the assembly just built.
    $assembly = Join-Path (Get-Location).Path "$MsTestProject/bin/$Configuration/net10.0/OpaNet.Acceptance.MsTest.dll"
    Write-Step "suiterun expected --selection $Selection"
    & dotnet run --project $CliProject -c $Configuration -- expected --selection $Selection --assembly $assembly --out $ManifestPath
    if ($LASTEXITCODE -ne 0) {
        Fail "suiterun expected exited $LASTEXITCODE"
    }

    if (-not (Test-Path -LiteralPath $ManifestPath -PathType Leaf)) {
        Fail "suiterun expected wrote no '$ManifestPath'"
    }

    $manifest = Get-Content -LiteralPath $ManifestPath -Raw | ConvertFrom-Json
    $expectedTests = @($manifest.expectedTrxTests).Count

    # 4. The journal variable is set for the test process only, never left in this session.
    $savedJournal = [Environment]::GetEnvironmentVariable($JournalVariable)
    [Environment]::SetEnvironmentVariable($JournalVariable, $JournalPath)
    try {
        Write-Step "dotnet test $MsTestProject --filter TestCategory=active&TestCategory=$Selection"
        & dotnet test $MsTestProject -c $Configuration --no-build --filter "TestCategory=active&TestCategory=$Selection" --logger trx --results-directory $ResultsDirectory
        $testExit = $LASTEXITCODE
    }
    finally {
        [Environment]::SetEnvironmentVariable($JournalVariable, $savedJournal)
    }

    $failed = $false
    if ($testExit -ne 0) {
        if ($expectedTests -eq 0 -and (Test-UnmatchedFilterRun $ResultsDirectory)) {
            Write-Step "dotnet test exited $testExit because the filter matched no test, and the selection expects none"
        }
        else {
            Write-Host "::error::run-acceptance-selection [$Selection]: dotnet test exited $testExit$(if ($expectedTests -eq 0) { ' and its TRX does not show a clean run whose filter matched no test' })"
            $failed = $true
        }
    }

    # 5. Identity: the journal and the TRX hold exactly the manifest's sets, all passed. The verifier of -RepositoryRoot,
    # so its D-12 git HEAD fallback reads the commit `suiterun expected` stamped, and its code is that commit's.
    $verifier = Join-Path (Get-Location).Path 'scripts/verify-acceptance-run.ps1'
    if (-not (Test-Path -LiteralPath $verifier -PathType Leaf)) {
        Fail "'$verifier' does not exist: -RepositoryRoot must be a checkout with scripts/verify-acceptance-run.ps1"
    }

    Write-Step "$verifier -Selection $Selection -ResultsDirectory $ResultsDirectory"
    & pwsh -NoProfile -File $verifier -Selection $Selection -ResultsDirectory $ResultsDirectory
    if ($LASTEXITCODE -ne 0) {
        Write-Host "::error::run-acceptance-selection [$Selection]: verify-acceptance-run.ps1 exited $LASTEXITCODE"
        $failed = $true
    }

    if ($failed) {
        exit 1
    }

    Write-Step 'verified'
    exit 0
}
finally {
    Pop-Location
}
