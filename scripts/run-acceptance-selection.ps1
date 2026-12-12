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
      5. verify-acceptance-run.ps1 -Selection <selection> -ResultsDirectory TestResults/<selection>.
    Exits 1 when any step fails. A test run that matched no test is not a failure by itself only when the manifest's
    expectedTrxTests is empty; the verifier still requires its zero-result TRX.

.PARAMETER Selection
    ci-only or off-gate. The gate is verified by the plain `dotnet test` of build.yml, not by this script.

.PARAMETER Configuration
    Debug or Release (default Release, D-40: the value every CI caller passes, and the configuration ./packages and
    the designer host are packed and published in). The one value reaches the build, run and test calls and the
    --assembly path, so the manifest comes from the assembly the test call runs.

.PARAMETER RepositoryRoot
    The checkout to build and test in; TestResults/<selection> is created under it.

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
        if ($expectedTests -gt 0) {
            Write-Host "::error::run-acceptance-selection [$Selection]: dotnet test exited $testExit"
            $failed = $true
        }
        else {
            Write-Step "dotnet test exited $testExit with no expected test; the verifier decides"
        }
    }

    # 5. Identity: the journal and the TRX hold exactly the manifest's sets, all passed.
    Write-Step "verify-acceptance-run.ps1 -Selection $Selection -ResultsDirectory $ResultsDirectory"
    & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'verify-acceptance-run.ps1') -Selection $Selection -ResultsDirectory $ResultsDirectory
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
