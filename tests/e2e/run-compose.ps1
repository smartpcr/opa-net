# -----------------------------------------------------------------------
# <copyright file="run-compose.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

<#
.SYNOPSIS
    Runs one phase's E2E compose file (e2e-scenarios.md section 0.1) and returns the `tests` container's exit code.

.EXAMPLE
    pwsh tests/e2e/run-compose.ps1 -Phase foundations-and-harness
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[a-z0-9-]+$')]
    [string] $Phase
)

$ErrorActionPreference = 'Stop'

$composeFile = Join-Path $PSScriptRoot $Phase 'docker-compose.yml'
if (-not (Test-Path $composeFile)) {
    Write-Error "No compose file for phase '$Phase' at $composeFile"
    exit 2
}

# Long-running services per phase; volume-init (Phases 7, 9) is never part of the monitored `up`.
$services = @('tests')
if (Select-String -Path $composeFile -Pattern '^\s{2}designer-host:' -Quiet) {
    $services = @('designer-host', 'tests')
}

$hasVolumeInit = Select-String -Path $composeFile -Pattern '^\s{2}volume-init:' -Quiet

# Phase 9's `tests` image is the Playwright image matching the @playwright/test version the designer locks.
if (Select-String -Path $composeFile -Pattern 'PLAYWRIGHT_VERSION' -Quiet) {
    $lockFile = Join-Path $PSScriptRoot '..' '..' 'web' 'designer' 'package-lock.json'
    $lock = Get-Content $lockFile -Raw | ConvertFrom-Json -AsHashtable
    $env:PLAYWRIGHT_VERSION = $lock['packages']['node_modules/@playwright/test']['version']
    if (-not $env:PLAYWRIGHT_VERSION) {
        Write-Error "@playwright/test is not locked in $lockFile"
        exit 2
    }
}
$exitCode = 1
try {
    docker compose -f $composeFile build
    if ($LASTEXITCODE -ne 0) {
        $exitCode = $LASTEXITCODE
        return
    }

    if ($hasVolumeInit) {
        docker compose -f $composeFile --profile init run --rm volume-init
        if ($LASTEXITCODE -ne 0) {
            $exitCode = $LASTEXITCODE
            return
        }
    }

    docker compose -f $composeFile up --no-deps --abort-on-container-exit --exit-code-from tests @services
    $exitCode = $LASTEXITCODE
}
finally {
    docker compose -f $composeFile --profile init down -v --remove-orphans
    exit $exitCode
}
