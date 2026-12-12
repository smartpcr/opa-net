# -----------------------------------------------------------------------
# <copyright file="verify-gate-legs.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

<#
.SYNOPSIS
    Post-run, read-only check that one completed build.yml run on a head concluded success on all eight gate legs and
    that each e2e leg's OpaNet.E2E.Tests TRX passed.

.DESCRIPTION
    Story harness:IMPLEMENT-E2E-USING- Stage 3.6 (D-35 (b)). Runs after build.yml, never inside it: it reads the run
    with gh and never waits for it (no `gh run watch`), so a test that runs this script inside the run it checks gets
    "pending" instead of waiting on itself.

    The run is -RunId, or else the latest -Event run of build.yml on -HeadSha. Checks, every one named on failure:
      - the run's headSha is -HeadSha and its status is completed;
      - each of 'build-and-test (<os>, <configuration>)' and 'e2e (<os>, <configuration>)', for ubuntu-latest and
        windows-latest in Debug and Release, appears once and concluded success (none cancelled);
      - each e2e leg's e2e-results-<os>-<configuration> artifact holds exactly one OpaNet.E2E.Tests TRX with executed
        above 0, failed 0 and no Failed, Error, Timeout or Aborted result, and every -RequiredE2ETest has exactly one
        result there, Passed.
    It writes nothing outside a temporary download folder, which it removes.

    Exit codes: 0 verified, 1 violation, 2 pending (no such run yet, or the run has not completed), 3 gh unavailable.

.EXAMPLE
    pwsh scripts/verify-gate-legs.ps1 -HeadSha (git rev-parse HEAD) -RequiredE2ETest 'The environment read check waits in PG-13'
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9a-f]{40}$')]
    [string] $HeadSha,

    [string] $Repo = 'smartpcr/opa-net',

    [string] $Workflow = 'build.yml',

    [string] $Event = 'pull_request',

    [long] $RunId = 0,

    [string[]] $RequiredE2ETest = @()
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)

$E2EAssembly = 'OpaNet.E2E.Tests.dll'
$TrxNamespace = @{ t = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010' }
$RedOutcomes = @('Failed', 'Error', 'Timeout', 'Aborted')
$Legs = @(
    foreach ($os in 'ubuntu-latest', 'windows-latest') {
        foreach ($configuration in 'Debug', 'Release') { [pscustomobject]@{ Os = $os; Configuration = $configuration } }
    }
)

function Write-Line([string] $Message) {
    Write-Host "verify-gate-legs: $Message"
}

function Stop-Verify([int] $Code, [string] $Verdict, [string[]] $Messages) {
    foreach ($message in $Messages) { Write-Line $message }
    Write-Line $Verdict
    exit $Code
}

# gh with the given argv; stdout as one "\n"-joined string. gh missing or failing is "unavailable", not a violation.
function Invoke-Gh([string[]] $Arguments) {
    $global:LASTEXITCODE = 0
    try {
        $output = @(& gh @Arguments)
    }
    catch {
        Stop-Verify 3 'unavailable' "'gh $($Arguments -join ' ')' could not run: $($_.Exception.Message)"
    }

    if ($LASTEXITCODE -ne 0) {
        Stop-Verify 3 'unavailable' "'gh $($Arguments -join ' ')' exited $LASTEXITCODE"
    }

    return (@($output | ForEach-Object { "$_" }) -join "`n")
}

function Invoke-GhJson([string[]] $Arguments) {
    $text = Invoke-Gh $Arguments
    try {
        return $text | ConvertFrom-Json -NoEnumerate
    }
    catch {
        Stop-Verify 3 'unavailable' "'gh $($Arguments -join ' ')' did not print JSON: $text"
    }
}

# The violations of one e2e leg's downloaded artifact folder; prints the leg's counters when it is green.
function Test-E2ELeg([string] $Artifact, [string] $Directory) {
    $trx = @()
    if (Test-Path -LiteralPath $Directory) {
        $trx = @(Get-ChildItem -LiteralPath $Directory -Filter '*.trx' -File -Recurse | Where-Object {
                $xml = [xml] (Get-Content -LiteralPath $_.FullName -Raw)
                @(Select-Xml -Xml $xml -XPath '//t:UnitTest/@storage' -Namespace $TrxNamespace |
                        Where-Object { (($_.Node.Value -split '[\\/]')[-1]) -ieq $E2EAssembly }).Count -gt 0
            })
    }

    if ($trx.Count -ne 1) {
        return @("${Artifact}: expected one $E2EAssembly TRX, found $($trx.Count)")
    }

    $xml = [xml] (Get-Content -LiteralPath $trx[0].FullName -Raw)
    $violations = [System.Collections.Generic.List[string]]::new()
    $counters = Select-Xml -Xml $xml -XPath '/t:TestRun/t:ResultSummary/t:Counters' -Namespace $TrxNamespace | Select-Object -First 1
    $executed = if ($counters) { "$($counters.Node.GetAttribute('executed'))" } else { '' }
    $failed = if ($counters) { "$($counters.Node.GetAttribute('failed'))" } else { '' }
    if ($executed -notmatch '^\d+$' -or [int] $executed -le 0) {
        $violations.Add("${Artifact}: $($trx[0].Name) has executed '$executed', expected above 0")
    }

    if ($failed -cne '0') {
        $violations.Add("${Artifact}: $($trx[0].Name) has failed '$failed', expected 0")
    }

    $results = @(Select-Xml -Xml $xml -XPath '//t:UnitTestResult' -Namespace $TrxNamespace | ForEach-Object {
            [pscustomobject]@{ Name = $_.Node.GetAttribute('testName'); Outcome = $_.Node.GetAttribute('outcome') }
        })
    foreach ($red in @($results | Where-Object { $RedOutcomes -ccontains $_.Outcome })) {
        $violations.Add("${Artifact}: '$($red.Name)' is $($red.Outcome)")
    }

    foreach ($name in $RequiredE2ETest) {
        $found = @($results | Where-Object { $_.Name -ceq $name })
        if ($found.Count -ne 1) {
            $violations.Add("${Artifact}: $($trx[0].Name) has $($found.Count) result(s) for '$name', expected 1")
        }
        elseif ($found[0].Outcome -cne 'Passed') {
            $violations.Add("${Artifact}: '$name' is $($found[0].Outcome), expected Passed")
        }
    }

    if ($violations.Count -eq 0) {
        Write-Line "ok ${Artifact}: $($trx[0].Name) executed $executed, failed 0$(@($RequiredE2ETest | ForEach-Object { ", '$_' Passed" }) -join '')"
    }

    return @($violations)
}

if ($RunId -le 0) {
    $runs = @(Invoke-GhJson @('run', 'list', '--repo', $Repo, '--workflow', $Workflow, '--event', $Event, '--commit', $HeadSha,
            '--limit', '50', '--json', 'databaseId,status,conclusion,url,headSha') | ForEach-Object { $_ } |
            Where-Object { "$($_.headSha)" -ceq $HeadSha })
    $latest = $runs | Sort-Object { [long] $_.databaseId } -Descending | Select-Object -First 1
    if ($null -eq $latest) {
        Stop-Verify 2 'pending' "no $Event run of $Workflow on $HeadSha yet"
    }

    $RunId = [long] $latest.databaseId
}

$run = Invoke-GhJson @('run', 'view', "$RunId", '--repo', $Repo, '--json', 'databaseId,status,conclusion,url,headSha,jobs')
if ("$($run.headSha)" -cne $HeadSha) {
    Stop-Verify 1 'violation' "run $($run.url) is on headSha '$($run.headSha)', expected $HeadSha"
}

if ("$($run.status)" -cne 'completed') {
    Stop-Verify 2 'pending' "run $($run.url) on $HeadSha is '$($run.status)'; not waited for, run this check again once it completes"
}

Write-Line "run $($run.url) on $HeadSha"
$violations = [System.Collections.Generic.List[string]]::new()
$jobs = @($run.jobs | Where-Object { $null -ne $_ })
foreach ($prefix in 'build-and-test', 'e2e') {
    foreach ($leg in $Legs) {
        $name = "$prefix ($($leg.Os), $($leg.Configuration))"
        $job = @($jobs | Where-Object { "$($_.name)" -ceq $name })
        if ($job.Count -ne 1) {
            $violations.Add("job '$name' appears $($job.Count) time(s), expected once")
        }
        elseif ("$($job[0].status)" -cne 'completed' -or "$($job[0].conclusion)" -cne 'success') {
            $violations.Add("job '$name' is '$($job[0].status)' and concluded '$($job[0].conclusion)' ($($job[0].url)), expected 'success'")
        }
        else {
            Write-Line "ok job '$name' concluded 'success' ($($job[0].url))"
        }
    }
}

if ($violations.Count -gt 0) { Stop-Verify 1 'violation' $violations }

$download = Join-Path ([System.IO.Path]::GetTempPath()) "verify-gate-legs-$([guid]::NewGuid().ToString('N'))"
try {
    # Several --name values: gh puts each artifact into <dir>/<name>, and fails only when no name matches.
    $names = @($Legs | ForEach-Object { "e2e-results-$($_.Os)-$($_.Configuration)" })
    $arguments = @('run', 'download', "$RunId", '--repo', $Repo, '--dir', $download)
    foreach ($name in $names) { $arguments += @('--name', $name) }
    $global:LASTEXITCODE = 0
    & gh @arguments | Out-Host
    if ($LASTEXITCODE -ne 0) {
        $violations.Add("$($names -join ', '): 'gh run download' exited $LASTEXITCODE")
    }
    else {
        foreach ($name in $names) {
            foreach ($violation in @(Test-E2ELeg $name (Join-Path $download $name))) { $violations.Add($violation) }
        }
    }
}
finally {
    Remove-Item -LiteralPath $download -Recurse -Force -ErrorAction SilentlyContinue
}

if ($violations.Count -gt 0) { Stop-Verify 1 'violation' $violations }
Stop-Verify 0 'verified' "8 legs of $Workflow run $($run.url) concluded 'success' on $HeadSha and each e2e TRX passed"
