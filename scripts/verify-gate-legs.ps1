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

    -Event is exactly 'push' or 'pull_request' (case-sensitive); any other value fails at parameter binding.
    The run is -RunId, or else the latest -Event run of build.yml on -HeadSha. Checks, every one named on failure:
      - the run's headSha is -HeadSha and its status is completed;
      - each of 'build-and-test (<os>, <configuration>)' and 'e2e (<os>, <configuration>)', for ubuntu-latest and
        windows-latest in Debug and Release, appears once and concluded success (none cancelled);
      - each e2e leg's e2e-results-<os>-<configuration> artifact holds exactly one OpaNet.E2E.Tests TRX with executed
        above 0, failed 0 and no Failed, Error, Timeout or Aborted result, and every -RequiredE2ETest has exactly one
        result there, Passed.
      - the run's event is -Event.
    It writes nothing outside a temporary download folder, which it removes, except with -RecordDirectory.

    -RecordDirectory (online): once the run is verified, and only then, writes the record of it into that folder:
    run-view.json (and, for pull_request, pr-view.json) exactly as gh printed them, each e2e leg's TRX gzipped as
    <artifact>.trx.gz, and manifest.json naming the head, branch, run, pull request and the SHA-256 of every recorded
    file (of each TRX before compression). With -Event pull_request it needs -PullRequest, whose head must be -HeadSha.
    With -Event push (D-37 (d)) it refuses -PullRequest, the run's headBranch must be main, and the manifest has
    pullRequest null and headBranch main.
    -FromRecord (offline): never runs gh. Reads the run view and TRX from a record written by -RecordDirectory, checks
    every SHA-256 against its manifest and the manifest's event, head, branch, run and pull request against the
    recorded gh output, then makes the same checks as an online run. A missing or altered record is a violation.

    Exit codes: 0 verified, 1 violation, 2 pending (no such run yet, or the run has not completed), 3 gh unavailable.

.EXAMPLE
    pwsh scripts/verify-gate-legs.ps1 -HeadSha (git rev-parse HEAD) -RequiredE2ETest 'The environment read check waits in PG-13'

.EXAMPLE
    pwsh scripts/verify-gate-legs.ps1 -HeadSha <pr-head> -PullRequest <n> -RequiredE2ETest 'The environment read check waits in PG-13' -RecordDirectory <dir>

.EXAMPLE
    pwsh scripts/verify-gate-legs.ps1 -HeadSha <Stage 8.2 merge commit> -Event push -RunId <run> -RequiredE2ETest 'The environment read check waits in PG-13,The PG-13 owed count in the H3 feature matches the ledger again,Provider closure holds on the H5 candidate' -RecordDirectory tests/e2e/corpus-and-golden-actions-h2/evidence/h2-gate-recovery

.EXAMPLE
    pwsh scripts/verify-gate-legs.ps1 -HeadSha eeceee920ac638dfd6fcb03d884102f5ff99ab14 -Event push -RequiredE2ETest 'The environment read check waits in PG-13,The PG-13 owed count in the H3 feature matches the ledger again,Provider closure holds on the H5 candidate' -FromRecord tests/e2e/corpus-and-golden-actions-h2/evidence/h2-gate-recovery
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9a-f]{40}$')]
    [string] $HeadSha,

    [string] $Repo = 'smartpcr/opa-net',

    [string] $Workflow = 'build.yml',

    # Case-sensitive so 'Push' fails here instead of silently taking the pull_request path.
    [ValidateSet('push', 'pull_request', IgnoreCase = $false)]
    [string] $Event = 'pull_request',

    [long] $RunId = 0,

    [string[]] $RequiredE2ETest = @(),

    [string] $RecordDirectory = '',

    [int] $PullRequest = 0,

    [string] $FromRecord = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)

$E2EAssembly = 'OpaNet.E2E.Tests.dll'
# pwsh -File passes one string per parameter, so a comma-separated list names several required tests.
$RequiredE2ETest = @($RequiredE2ETest | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$IsPush = $Event -ceq 'push'
$PushBranch = 'main'
$ManifestSchema = 'opanet.gate-legs-record/v1'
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

function ConvertFrom-RecordedJson([string] $Name, [string] $Text) {
    try {
        return $Text | ConvertFrom-Json -NoEnumerate
    }
    catch {
        Stop-Verify 1 'violation' "record ${Name} is not JSON: $($_.Exception.Message)"
    }
}

# A property of a gh or record JSON object, or $null when it is absent (StrictMode throws on a missing property).
function Get-Field([object] $Object, [string] $Name) {
    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) { return $null }
    return $property.Value
}

function Get-Sha256([byte[]] $Bytes) {
    return [Convert]::ToHexString([System.Security.Cryptography.SHA256]::HashData($Bytes)).ToLowerInvariant()
}

function Expand-Gzip([string] $Path) {
    $source = [System.IO.File]::OpenRead($Path)
    try {
        $gzip = [System.IO.Compression.GZipStream]::new($source, [System.IO.Compression.CompressionMode]::Decompress)
        $buffer = [System.IO.MemoryStream]::new()
        $gzip.CopyTo($buffer)
        $gzip.Dispose()
        return $buffer.ToArray()
    }
    finally {
        $source.Dispose()
    }
}

function Write-Gzip([string] $Path, [byte[]] $Bytes) {
    $target = [System.IO.File]::Create($Path)
    try {
        $gzip = [System.IO.Compression.GZipStream]::new($target, [System.IO.Compression.CompressionLevel]::SmallestSize)
        $gzip.Write($Bytes, 0, $Bytes.Length)
        $gzip.Dispose()
    }
    finally {
        $target.Dispose()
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

if ($FromRecord -and $RecordDirectory) {
    Stop-Verify 1 'violation' '-FromRecord reads a record and -RecordDirectory writes one; pass one of them'
}

if ($IsPush -and $PullRequest -gt 0) {
    Stop-Verify 1 'violation' "-PullRequest does not apply to -Event push; a push record binds the run's headSha and headBranch '$PushBranch'"
}

if ($RecordDirectory -and -not $IsPush -and $PullRequest -le 0) {
    Stop-Verify 1 'violation' '-RecordDirectory needs -PullRequest, the pull request whose head the record binds'
}

$names = @($Legs | ForEach-Object { "e2e-results-$($_.Os)-$($_.Configuration)" })
$prViewFile = if ($IsPush) { @() } else { @('pr-view.json') }
$manifest = $null
if ($FromRecord) {
    $manifestPath = Join-Path $FromRecord 'manifest.json'
    if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
        Stop-Verify 1 'violation' "no record at '$FromRecord': manifest.json is missing; record the verified run with -RecordDirectory"
    }

    $manifest = ConvertFrom-RecordedJson 'manifest.json' (Get-Content -LiteralPath $manifestPath -Raw)
    $expected = [ordered]@{ schema = $ManifestSchema; repo = $Repo; workflow = $Workflow; event = $Event; headSha = $HeadSha }
    foreach ($key in $expected.Keys) {
        if ("$($manifest.$key)" -cne $expected[$key]) {
            Stop-Verify 1 'violation' "record manifest $key is '$($manifest.$key)', expected '$($expected[$key])'"
        }
    }

    $recorded = @{}
    foreach ($file in @($manifest.files)) { $recorded["$($file.path)"] = "$($file.sha256)" }
    $wanted = @('run-view.json') + $prViewFile + @($names | ForEach-Object { "$_.trx.gz" })
    $present = @(Get-ChildItem -LiteralPath $FromRecord -File | Where-Object Name -cne 'manifest.json' | ForEach-Object Name)
    foreach ($name in @($present | Where-Object { $wanted -cnotcontains $_ })) {
        Stop-Verify 1 'violation' "record file '$name' is not part of a gate-legs record"
    }

    foreach ($name in $wanted) {
        $path = Join-Path $FromRecord $name
        if (-not $recorded.ContainsKey($name) -or -not (Test-Path -LiteralPath $path -PathType Leaf)) {
            Stop-Verify 1 'violation' "record file '$name' is missing from the folder or the manifest"
        }

        $bytes = if ($name.EndsWith('.gz', [StringComparison]::Ordinal)) { Expand-Gzip $path } else { [System.IO.File]::ReadAllBytes($path) }
        if ((Get-Sha256 $bytes) -cne $recorded[$name]) {
            Stop-Verify 1 'violation' "record file '$name' has SHA-256 $(Get-Sha256 $bytes), the manifest records $($recorded[$name])"
        }
    }

    if ($IsPush) {
        if ($null -ne $manifest.pullRequest -or "$(Get-Field $manifest 'headBranch')" -cne $PushBranch) {
            Stop-Verify 1 'violation' "record manifest names pull request '$($manifest.pullRequest)' and headBranch '$(Get-Field $manifest 'headBranch')', expected none and '$PushBranch' for a push record"
        }

        Write-Line "record '$FromRecord' of the push to '$PushBranch' on $HeadSha, recorded files match the manifest"
    }
    else {
        $pr = ConvertFrom-RecordedJson 'pr-view.json' (Get-Content -LiteralPath (Join-Path $FromRecord 'pr-view.json') -Raw)
        if ([int] $pr.number -ne [int] $manifest.pullRequest -or "$($pr.headRefOid)" -cne $HeadSha) {
            Stop-Verify 1 'violation' "recorded pull request #$($pr.number) has head '$($pr.headRefOid)'; the manifest names #$($manifest.pullRequest) on $HeadSha"
        }

        Write-Line "record '$FromRecord' of pull request #$($pr.number) ($($pr.url)), recorded files match the manifest"
    }

    $RunId = [long] $manifest.runId
}
elseif ($RunId -le 0) {
    $runs = @(Invoke-GhJson @('run', 'list', '--repo', $Repo, '--workflow', $Workflow, '--event', $Event, '--commit', $HeadSha,
            '--limit', '50', '--json', 'databaseId,status,conclusion,url,headSha') | ForEach-Object { $_ } |
            Where-Object { "$($_.headSha)" -ceq $HeadSha })
    $latest = $runs | Sort-Object { [long] $_.databaseId } -Descending | Select-Object -First 1
    if ($null -eq $latest) {
        Stop-Verify 2 'pending' "no $Event run of $Workflow on $HeadSha yet"
    }

    $RunId = [long] $latest.databaseId
}

$viewText = if ($FromRecord) {
    Get-Content -LiteralPath (Join-Path $FromRecord 'run-view.json') -Raw
}
else {
    Invoke-Gh @('run', 'view', "$RunId", '--repo', $Repo, '--json', 'databaseId,status,conclusion,url,headSha,headBranch,event,workflowName,jobs')
}

$run = if ($FromRecord) {
    ConvertFrom-RecordedJson 'run-view.json' $viewText
}
else {
    try { $viewText | ConvertFrom-Json -NoEnumerate } catch { Stop-Verify 3 'unavailable' "'gh run view $RunId' did not print JSON: $viewText" }
}
if ([long] $run.databaseId -ne $RunId) {
    Stop-Verify 1 'violation' "run view is run '$($run.databaseId)', expected $RunId"
}

if ("$($run.headSha)" -cne $HeadSha) {
    Stop-Verify 1 'violation' "run $($run.url) is on headSha '$($run.headSha)', expected $HeadSha"
}

if ("$($run.event)" -cne $Event) {
    Stop-Verify 1 'violation' "run $($run.url) was triggered by '$($run.event)', expected '$Event'"
}

if ($IsPush -and "$(Get-Field $run 'headBranch')" -cne $PushBranch) {
    Stop-Verify 1 'violation' "push run $($run.url) is on branch '$(Get-Field $run 'headBranch')', expected '$PushBranch'"
}

if ($FromRecord -and "$(Get-Field $manifest 'headBranch')" -cne "$(Get-Field $run 'headBranch')") {
    Stop-Verify 1 'violation' "record manifest headBranch is '$(Get-Field $manifest 'headBranch')', the recorded run view has '$(Get-Field $run 'headBranch')'"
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
    if ($FromRecord) {
        foreach ($name in $names) {
            [void] (New-Item -ItemType Directory -Path (Join-Path $download $name) -Force)
            [System.IO.File]::WriteAllBytes((Join-Path $download "$name/$name.trx"), (Expand-Gzip (Join-Path $FromRecord "$name.trx.gz")))
        }
    }
    else {
        # Several --name values: gh puts each artifact into <dir>/<name>, and fails only when no name matches.
        $arguments = @('run', 'download', "$RunId", '--repo', $Repo, '--dir', $download)
        foreach ($name in $names) { $arguments += @('--name', $name) }
        $global:LASTEXITCODE = 0
        & gh @arguments | Out-Host
        if ($LASTEXITCODE -ne 0) {
            $violations.Add("$($names -join ', '): 'gh run download' exited $LASTEXITCODE")
        }
    }

    if ($violations.Count -eq 0) {
        foreach ($name in $names) {
            foreach ($violation in @(Test-E2ELeg $name (Join-Path $download $name))) { $violations.Add($violation) }
        }
    }

    if ($violations.Count -eq 0 -and $RecordDirectory) {
        $entries = @(@{ Name = 'run-view.json'; Text = $viewText })
        if (-not $IsPush) {
            $prText = Invoke-Gh @('pr', 'view', "$PullRequest", '--repo', $Repo, '--json', 'number,headRefOid,url')
            $pr = $prText | ConvertFrom-Json
            if ("$($pr.headRefOid)" -cne $HeadSha) {
                Stop-Verify 1 'violation' "pull request #$PullRequest has head '$($pr.headRefOid)', expected $HeadSha; nothing recorded"
            }

            $entries += @{ Name = 'pr-view.json'; Text = $prText }
        }

        [void] (New-Item -ItemType Directory -Path $RecordDirectory -Force)
        Get-ChildItem -LiteralPath $RecordDirectory -File | Remove-Item -Force
        $files = [System.Collections.Generic.List[object]]::new()
        foreach ($entry in $entries) {
            $bytes = [System.Text.UTF8Encoding]::new($false).GetBytes($entry.Text)
            [System.IO.File]::WriteAllBytes((Join-Path $RecordDirectory $entry.Name), $bytes)
            $files.Add([ordered]@{ path = $entry.Name; sha256 = Get-Sha256 $bytes })
        }

        foreach ($name in $names) {
            $trx = @(Get-ChildItem -LiteralPath (Join-Path $download $name) -Filter '*.trx' -File -Recurse)[0]
            $bytes = [System.IO.File]::ReadAllBytes($trx.FullName)
            Write-Gzip (Join-Path $RecordDirectory "$name.trx.gz") $bytes
            $files.Add([ordered]@{ path = "$name.trx.gz"; sha256 = Get-Sha256 $bytes; trx = $trx.Name })
        }

        $record = [ordered]@{
            schema = $ManifestSchema; repo = $Repo; workflow = $Workflow; event = $Event; headSha = $HeadSha
            headBranch = "$(Get-Field $run 'headBranch')"; pullRequest = if ($IsPush) { $null } else { $PullRequest }
            runId = $RunId; runUrl = "$($run.url)"; requiredE2ETest = @($RequiredE2ETest); files = $files
        }
        [System.IO.File]::WriteAllText((Join-Path $RecordDirectory 'manifest.json'), (($record | ConvertTo-Json -Depth 5) -replace "`r`n", "`n") + "`n")
        $source = if ($IsPush) { "the push to '$PushBranch'" } else { "pull request #$PullRequest" }
        Write-Line "recorded run $($run.url) of $source into '$RecordDirectory'"
    }
}
finally {
    Remove-Item -LiteralPath $download -Recurse -Force -ErrorAction SilentlyContinue
}

if ($violations.Count -gt 0) { Stop-Verify 1 'violation' $violations }
Stop-Verify 0 'verified' "8 legs of $Workflow run $($run.url) concluded 'success' on $HeadSha and each e2e TRX passed"
