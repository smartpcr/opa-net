# -----------------------------------------------------------------------
# <copyright file="verify-acceptance-run.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

<#
.SYNOPSIS
    Checks that an acceptance run executed exactly the expected tests of its selection, by identity (architecture 2.13,
    C1c; Stage 6.7).

.DESCRIPTION
    Reads three files from -ResultsDirectory:
      * acceptance-expected.json (schema opanet-acceptance-expected/v1): ledgerCases, expectedCaseRows[] and
        expectedTrxTests[] of one selection on one commit. On the gate AcceptanceGuardTests writes it beside the
        journal; for ci-only and off-gate, scripts/run-acceptance-selection.ps1 writes it with `suiterun expected`.
        Its selection must equal -Selection and its headSha must equal -HeadSha;
      * acceptance-executed.jsonl, the journal of OPANET_ACCEPTANCE_JOURNAL: one { suite, case, row } line per
        case.begin. It is required when expectedCaseRows is non-empty; otherwise its absence reads as an empty journal;
      * the one *.trx file of the OpaNet.Acceptance.MsTest.dll run (the TRX whose UnitTest@storage, or whose RunInfo
        text when no test ran, names that assembly).
    The run passes only when all of these hold:
      1. the journal entries equal expectedCaseRows as a set: no missing, unexpected or duplicate entry;
      2. the TRX (className, testName) pairs equal expectedTrxTests as a set: no missing, unexpected or duplicate entry;
      3. every TRX result is Passed, and the TRX ResultSummary reports notExecuted = 0 and failed = 0, no non-zero
         error, timeout or aborted count, and no Aborted, Error or Timeout run outcome;
      4. the TRX result count equals the journal line count, and the distinct journal (suite, case) count equals
         ledgerCases.
    A TRX with 0 results fails when the selection's expected set is non-empty, so a filter that matched nothing cannot
    pass a selection that expects tests.
    Equal counts over a wrong subset fail rules 1 and 2. Nothing reads as zero or empty by default: a manifest missing
    ledgerCases, expectedCaseRows, expectedTrxTests or an entry field (or holding null or the wrong type there), and a
    TRX Counters element without a valid notExecuted or failed count, are violations. The script prints a RunVerification
    JSON object, reports each violation as a GitHub Actions ::error:: annotation, and exits 1 when there is any.

.PARAMETER Selection
    The selection the run executed: gate (the default, the plain gate of build.yml), ci-only or off-gate.

.PARAMETER HeadSha
    The commit the manifest must describe. Default, the D-12 order of HeadSha.FromProcess(): on a pull_request run
    (GITHUB_EVENT_NAME), pull_request.head.sha from the GITHUB_EVENT_PATH payload, a violation when that is missing
    (never git rev-parse HEAD, which is the merge commit there); else GITHUB_SHA; else git rev-parse HEAD of this
    checkout; else none, which matches only a manifest whose headSha is null.

.EXAMPLE
    pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults

.EXAMPLE
    pwsh scripts/verify-acceptance-run.ps1 -Selection off-gate -ResultsDirectory TestResults/off-gate
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $ResultsDirectory,
    [string] $AssemblyName = 'OpaNet.Acceptance.MsTest.dll',
    [ValidateSet('gate', 'ci-only', 'off-gate')]
    [string] $Selection = 'gate',
    [ValidateNotNullOrEmpty()]
    [string] $HeadSha
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$ExpectedSchema = 'opanet-acceptance-expected/v1'
$HeadShaBound = $PSBoundParameters.ContainsKey('HeadSha')
$TrxNamespace = @{ t = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010' }

$script:Violations = [System.Collections.Generic.List[string]]::new()

function Add-Violation([string] $Message) {
    $script:Violations.Add($Message)
    Write-Host "::error::$Message"
}

function Get-Field([object] $Object, [string] $Name) {
    if ($null -eq $Object) { return $null }
    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) { return $null }
    return $property.Value
}

# The id of an expanded case: suite/case, or suite/case#row for an examples row (the CaseKey format of case.begin).
function Format-CaseRowId([object] $Suite, [object] $Case, [object] $Row) {
    $id = "$Suite/$Case"
    if ($null -ne $Row -and "$Row" -ne '') { $id += "#$Row" }
    return $id
}

function Format-TrxTestId([string] $ClassName, [string] $TestName) {
    return "${ClassName}::$TestName"
}

# Set identity of $Actual against $Expected: ids absent from $Actual, ids absent from $Expected, ids $Actual repeats.
function Compare-IdentitySet([string[]] $Expected, [string[]] $Actual) {
    $expectedSet = [System.Collections.Generic.HashSet[string]]::new([string[]] @($Expected), [System.StringComparer]::Ordinal)
    $actualSet = [System.Collections.Generic.HashSet[string]]::new([string[]] @($Actual), [System.StringComparer]::Ordinal)
    $missing = @($Expected | Where-Object { -not $actualSet.Contains($_) } | Sort-Object -Unique -CaseSensitive)
    $unexpected = @($Actual | Where-Object { -not $expectedSet.Contains($_) } | Sort-Object -Unique -CaseSensitive)
    $duplicates = @($Actual | Group-Object -CaseSensitive | Where-Object Count -gt 1 | ForEach-Object Name | Sort-Object -CaseSensitive)
    return [ordered]@{
        missing    = [string[]] $missing
        unexpected = [string[]] $unexpected
        duplicates = [string[]] $duplicates
    }
}

function Test-NamesAssembly([string] $Text) {
    return (($Text -split '[\\/]')[-1]) -ieq $AssemblyName
}

function Test-JsonInteger([object] $Value) {
    return ($Value -is [int] -or $Value -is [long]) -and $Value -ge 0
}

function Test-JsonText([object] $Value) {
    return $Value -is [string] -and $Value.Length -gt 0
}

# Every field AcceptanceExpected.ToJson writes must be present with its type: a missing or null field is an error, never
# an empty selection. Returns one message per problem; the caller makes no comparison when there is any.
function Get-ManifestProblems([object] $Manifest) {
    $problems = [System.Collections.Generic.List[string]]::new()
    if ($Manifest -isnot [System.Management.Automation.PSCustomObject]) {
        $problems.Add('is not a JSON object')
        return , $problems
    }

    $ledgerCases = $Manifest.PSObject.Properties['ledgerCases']
    if ($null -eq $ledgerCases) { $problems.Add('ledgerCases is missing') }
    elseif (-not (Test-JsonInteger $ledgerCases.Value)) { $problems.Add("ledgerCases is '$($ledgerCases.Value)', expected a non-negative integer") }

    $rowFields = @{ catalogId = 'text'; suite = 'text'; case = 'text'; row = 'row' }
    $testFields = @{ testClass = 'text'; displayName = 'text' }
    foreach ($set in @(@{ Name = 'expectedCaseRows'; Fields = $rowFields }, @{ Name = 'expectedTrxTests'; Fields = $testFields })) {
        $property = $Manifest.PSObject.Properties[$set.Name]
        if ($null -eq $property) {
            $problems.Add("$($set.Name) is missing")
            continue
        }

        if ($property.Value -isnot [array]) {
            $problems.Add("$($set.Name) is $(if ($null -eq $property.Value) { 'null' } else { "'$($property.Value)'" }), expected an array")
            continue
        }

        $index = 0
        foreach ($item in $property.Value) {
            foreach ($field in $set.Fields.Keys | Sort-Object) {
                $entry = if ($item -is [System.Management.Automation.PSCustomObject]) { $item.PSObject.Properties[$field] } else { $null }
                $valid = switch ($set.Fields[$field]) {
                    'text' { $null -ne $entry -and (Test-JsonText $entry.Value) }
                    'row' { $null -ne $entry -and ($null -eq $entry.Value -or (Test-JsonInteger $entry.Value)) }
                }

                if (-not $valid) {
                    $expectedType = if ($set.Fields[$field] -eq 'row') { 'null or a non-negative integer' } else { 'a non-empty string' }
                    $problems.Add("$($set.Name)[$index].$field is $(if ($null -eq $entry) { 'missing' } else { "'$($entry.Value)'" }), expected $expectedType")
                }
            }

            $index++
        }
    }

    return , $problems
}

# A ResultSummary/Counters attribute as a non-negative integer, or $null (and a violation) when absent or not a count.
function Get-TrxCounter([System.Xml.XmlElement] $Counters, [string] $Name, [string] $TrxName) {
    $text = $Counters.GetAttribute($Name)
    $value = 0
    if (-not $Counters.HasAttribute($Name) -or
        -not [int]::TryParse($text, [System.Globalization.NumberStyles]::None, [System.Globalization.CultureInfo]::InvariantCulture, [ref] $value)) {
        Add-Violation "${TrxName}: ResultSummary/Counters@$Name is $(if ($Counters.HasAttribute($Name)) { "'$text'" } else { 'missing' }), expected a non-negative integer"
        return $null
    }

    return $value
}

# The D-12 head commit, mirroring HeadSha.FromProcess(): on a pull_request run GITHUB_SHA and git rev-parse HEAD both
# name GitHub's merge commit, so the PR head comes from the event payload, with no fallback.
function Resolve-HeadSha {
    if ($env:GITHUB_EVENT_NAME -ceq 'pull_request') {
        $eventPath = $env:GITHUB_EVENT_PATH
        if ([string]::IsNullOrWhiteSpace($eventPath)) {
            throw 'GITHUB_EVENT_NAME is pull_request but GITHUB_EVENT_PATH is not set; the PR head commit cannot be read (pass -HeadSha)'
        }

        if (-not (Test-Path -LiteralPath $eventPath -PathType Leaf)) {
            throw "the pull_request event file '$eventPath' does not exist; the PR head commit cannot be read (pass -HeadSha)"
        }

        try {
            $payload = Get-Content -LiteralPath $eventPath -Raw | ConvertFrom-Json
        }
        catch {
            throw "the pull_request event file '$eventPath' is not valid JSON: $($_.Exception.Message)"
        }

        $sha = Get-Field (Get-Field (Get-Field $payload 'pull_request') 'head') 'sha'
        if ($sha -isnot [string] -or [string]::IsNullOrWhiteSpace($sha)) {
            throw "the pull_request event file '$eventPath' has no pull_request.head.sha"
        }

        return $sha.Trim()
    }

    if (-not [string]::IsNullOrWhiteSpace($env:GITHUB_SHA)) {
        return $env:GITHUB_SHA.Trim()
    }

    try {
        $head = @(& git -C $PSScriptRoot rev-parse HEAD 2>$null)
        if ($LASTEXITCODE -eq 0 -and $head.Count -gt 0 -and -not [string]::IsNullOrWhiteSpace($head[0])) {
            return "$($head[0])".Trim()
        }
    }
    catch {
        # git is not installed: no head commit, as HeadSha.FromProcess() returns null.
    }

    return $null
}

$verification = [ordered]@{
    resultsDirectory = $ResultsDirectory
    selection        = $Selection
    expectedHeadSha  = $null
    headSha          = $null
    trxFile          = $null
    ledgerCases      = $null
    journalCases     = 0
    journalLines     = 0
    trxResults       = 0
    caseRows         = Compare-IdentitySet @() @()
    trxTests         = Compare-IdentitySet @() @()
    failed           = [string[]] @()
    notExecuted      = $null
    failedCount      = $null
    violations       = [string[]] @()
    passed           = $false
}

# The commit the manifest must describe; a pull_request run without a usable payload is a violation, never a fallback.
$headShaResolved = $true
if ($HeadShaBound) {
    $verification.expectedHeadSha = $HeadSha
}
else {
    try {
        $verification.expectedHeadSha = Resolve-HeadSha
    }
    catch {
        $headShaResolved = $false
        Add-Violation "verify-acceptance-run: -HeadSha default (D-12): $($_.Exception.Message)"
    }
}

try {
    if (-not (Test-Path -LiteralPath $ResultsDirectory -PathType Container)) {
        throw "results directory '$ResultsDirectory' does not exist"
    }

    # --- expected sets ---
    $expectedPath = Join-Path $ResultsDirectory 'acceptance-expected.json'
    if (-not (Test-Path -LiteralPath $expectedPath -PathType Leaf)) {
        throw "'$expectedPath' is missing: AcceptanceGuardTests writes it beside OPANET_ACCEPTANCE_JOURNAL on the gate, and scripts/run-acceptance-selection.ps1 writes it with 'suiterun expected' for ci-only and off-gate"
    }

    $expected = Get-Content -LiteralPath $expectedPath -Raw | ConvertFrom-Json
    if ((Get-Field $expected 'schema') -ne $ExpectedSchema) {
        Add-Violation "acceptance-expected.json: schema is '$(Get-Field $expected 'schema')', expected '$ExpectedSchema'"
    }

    if ((Get-Field $expected 'selection') -ne $Selection) {
        Add-Violation "acceptance-expected.json: selection is '$(Get-Field $expected 'selection')', expected '$Selection'"
    }

    $problems = Get-ManifestProblems $expected
    if ($problems.Count -gt 0) {
        foreach ($problem in $problems) { Add-Violation "acceptance-expected.json: $problem" }
        throw "acceptance-expected.json is incomplete, so no identity comparison was made"
    }

    $verification.headSha = Get-Field $expected 'headSha'
    $verification.ledgerCases = [int] (Get-Field $expected 'ledgerCases')
    if ($headShaResolved -and $verification.headSha -cne $verification.expectedHeadSha) {
        $actualText = if ($null -eq $verification.headSha) { 'null' } else { "'$($verification.headSha)'" }
        $expectedText = if ($null -eq $verification.expectedHeadSha) { 'none (no GITHUB_SHA and no git HEAD)' } else { "'$($verification.expectedHeadSha)'" }
        Add-Violation "acceptance-expected.json: headSha is $actualText, expected $expectedText$(if (-not $HeadShaBound) { ' (D-12 default)' }): the manifest describes another commit"
    }

    # Expanded-row id -> its ledger case (suite/catalogId), so rule 4 counts ledger cases rather than examples rows.
    $ledgerCaseOf = [System.Collections.Generic.Dictionary[string, string]]::new([System.StringComparer]::Ordinal)
    $expectedRowIds = [System.Collections.Generic.List[string]]::new()
    foreach ($row in @(Get-Field $expected 'expectedCaseRows' | Where-Object { $null -ne $_ })) {
        $id = Format-CaseRowId (Get-Field $row 'suite') (Get-Field $row 'case') (Get-Field $row 'row')
        $expectedRowIds.Add($id)
        $ledgerCaseOf[$id] = "$(Get-Field $row 'suite')/$(Get-Field $row 'catalogId')"
    }

    $expectedTestIds = [System.Collections.Generic.List[string]]::new()
    foreach ($test in @(Get-Field $expected 'expectedTrxTests' | Where-Object { $null -ne $_ })) {
        $expectedTestIds.Add((Format-TrxTestId (Get-Field $test 'testClass') (Get-Field $test 'displayName')))
    }

    foreach ($set in @(@{ Name = 'expectedCaseRows'; Ids = $expectedRowIds }, @{ Name = 'expectedTrxTests'; Ids = $expectedTestIds })) {
        foreach ($group in @($set.Ids | Group-Object -CaseSensitive | Where-Object Count -gt 1)) {
            Add-Violation "acceptance-expected.json: $($set.Name) lists '$($group.Name)' $($group.Count) times"
        }
    }

    # --- executed journal ---
    $journalPath = Join-Path $ResultsDirectory 'acceptance-executed.jsonl'
    $journalIds = [System.Collections.Generic.List[string]]::new()
    $journalCases = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    if ($expectedRowIds.Count -gt 0 -and -not (Test-Path -LiteralPath $journalPath -PathType Leaf)) {
        Add-Violation "'$journalPath' is missing but the $Selection selection expects $($expectedRowIds.Count) case row(s): set OPANET_ACCEPTANCE_JOURNAL to it for the test run"
    }

    if (Test-Path -LiteralPath $journalPath -PathType Leaf) {
        $number = 0
        foreach ($line in [System.IO.File]::ReadAllLines((Resolve-Path -LiteralPath $journalPath).ProviderPath)) {
            $number++
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            try {
                $entry = $line | ConvertFrom-Json
            }
            catch {
                Add-Violation "acceptance-executed.jsonl line ${number}: not JSON: $line"
                continue
            }

            $suite = Get-Field $entry 'suite'
            $case = Get-Field $entry 'case'
            $row = Get-Field $entry 'row'
            $id = Format-CaseRowId $suite $case $row
            $journalIds.Add($id)
            if ($ledgerCaseOf.ContainsKey($id)) {
                [void] $journalCases.Add($ledgerCaseOf[$id])
            }
            else {
                # Not an expected row (already a rule 1 violation): fall back to the case name without its examples suffix.
                $base = "$case"
                if ($null -ne $row -and $base.Contains(' [')) { $base = $base.Substring(0, $base.IndexOf(' [')) }
                [void] $journalCases.Add("$suite/?$base")
            }
        }
    }

    $verification.journalLines = $journalIds.Count
    $verification.journalCases = $journalCases.Count

    # --- acceptance TRX ---
    $trxFiles = @(Get-ChildItem -LiteralPath $ResultsDirectory -Filter '*.trx' -File | Where-Object {
            $xml = [xml] (Get-Content -LiteralPath $_.FullName -Raw)
            $storages = @(Select-Xml -Xml $xml -XPath '//t:UnitTest/@storage' -Namespace $TrxNamespace | ForEach-Object { $_.Node.Value })
            $runInfos = @(Select-Xml -Xml $xml -XPath '//t:RunInfo/t:Text' -Namespace $TrxNamespace | ForEach-Object { $_.Node.InnerText })
            @($storages | Where-Object { Test-NamesAssembly $_ }).Count -gt 0 -or
            @($runInfos | Where-Object { $_ -match [regex]::Escape($AssemblyName) }).Count -gt 0
        })

    $trxIds = [System.Collections.Generic.List[string]]::new()
    $failed = [System.Collections.Generic.List[string]]::new()
    if ($trxFiles.Count -ne 1) {
        Add-Violation "expected exactly one TRX of $AssemblyName in '$ResultsDirectory', found $($trxFiles.Count)$(if ($trxFiles.Count) { ': ' + (($trxFiles | ForEach-Object Name) -join ', ') })"
    }
    else {
        $verification.trxFile = $trxFiles[0].Name
        $trx = [xml] (Get-Content -LiteralPath $trxFiles[0].FullName -Raw)
        $definitions = @{}
        foreach ($node in @(Select-Xml -Xml $trx -XPath '//t:TestDefinitions/t:UnitTest' -Namespace $TrxNamespace | ForEach-Object Node)) {
            $method = Select-Xml -Xml $node -XPath 't:TestMethod' -Namespace $TrxNamespace | Select-Object -First 1
            $definitions[$node.GetAttribute('id')] = [pscustomobject]@{
                Storage   = $node.GetAttribute('storage')
                ClassName = if ($method) { ($method.Node.GetAttribute('className') -split ',')[0].Trim() } else { '' }
            }
        }

        foreach ($result in @(Select-Xml -Xml $trx -XPath '/t:TestRun/t:Results/t:UnitTestResult' -Namespace $TrxNamespace | ForEach-Object Node)) {
            $definition = $definitions[$result.GetAttribute('testId')]
            if ($null -eq $definition) {
                Add-Violation "TRX result '$($result.GetAttribute('testName'))' has no UnitTest definition (testId $($result.GetAttribute('testId')))"
                continue
            }

            if (-not (Test-NamesAssembly $definition.Storage)) { continue }
            $id = Format-TrxTestId $definition.ClassName $result.GetAttribute('testName')
            $trxIds.Add($id)
            $outcome = $result.GetAttribute('outcome')
            if ($outcome -cne 'Passed') { $failed.Add("${id}: $outcome") }
        }

        $counters = Select-Xml -Xml $trx -XPath '//t:ResultSummary/t:Counters' -Namespace $TrxNamespace | Select-Object -First 1
        if ($null -eq $counters) {
            Add-Violation "$($trxFiles[0].Name): no ResultSummary/Counters"
        }
        else {
            $verification.notExecuted = Get-TrxCounter $counters.Node 'notExecuted' $trxFiles[0].Name
            $verification.failedCount = Get-TrxCounter $counters.Node 'failed' $trxFiles[0].Name

            # A run the test host aborted or errored out of can leave 0 results and 0 failed; it still fails.
            foreach ($name in 'error', 'timeout', 'aborted') {
                $count = 0
                if ($counters.Node.HasAttribute($name) -and
                    [int]::TryParse($counters.Node.GetAttribute($name), [ref] $count) -and $count -ne 0) {
                    Add-Violation "TRX ResultSummary $name = $count, expected 0"
                }
            }
        }

        $summary = Select-Xml -Xml $trx -XPath '//t:ResultSummary' -Namespace $TrxNamespace | Select-Object -First 1
        $runOutcome = if ($summary) { $summary.Node.GetAttribute('outcome') } else { '' }
        if ($runOutcome -in 'Aborted', 'Error', 'Timeout') {
            Add-Violation "TRX ResultSummary outcome is '$runOutcome': the test run did not complete"
        }
    }

    $verification.trxResults = $trxIds.Count
    $verification.failed = [string[]] @($failed)
    if ($trxFiles.Count -eq 1 -and $trxIds.Count -eq 0 -and $expectedTestIds.Count -gt 0) {
        Add-Violation "$($trxFiles[0].Name) has 0 results of $AssemblyName but the $Selection selection expects $($expectedTestIds.Count) test(s): the filter matched nothing"
    }

    # Rule 1 and 2: identity of both sets.
    $verification.caseRows = Compare-IdentitySet $expectedRowIds.ToArray() $journalIds.ToArray()
    $verification.trxTests = Compare-IdentitySet $expectedTestIds.ToArray() $trxIds.ToArray()
    foreach ($set in @(@{ Name = 'journal'; Key = 'caseRows' }, @{ Name = 'TRX'; Key = 'trxTests' })) {
        $comparison = $verification[$set.Key]
        foreach ($kind in 'missing', 'unexpected', 'duplicates') {
            if ($comparison[$kind].Count -gt 0) {
                Add-Violation "$($set.Name) ${kind}: $($comparison[$kind] -join ', ')"
            }
        }
    }

    # Rule 3: outcomes and counters.
    if ($failed.Count -gt 0) { Add-Violation "TRX results not Passed: $($failed -join ', ')" }
    # A null counter was absent or invalid and is already a violation.
    if ($null -ne $verification.notExecuted -and $verification.notExecuted -ne 0) { Add-Violation "TRX ResultSummary notExecuted = $($verification.notExecuted), expected 0" }
    if ($null -ne $verification.failedCount -and $verification.failedCount -ne 0) { Add-Violation "TRX ResultSummary failed = $($verification.failedCount), expected 0" }

    # Rule 4: counts.
    if ($verification.trxResults -ne $verification.journalLines) {
        Add-Violation "TRX result count $($verification.trxResults) differs from journal line count $($verification.journalLines)"
    }

    if ($verification.journalCases -ne $verification.ledgerCases) {
        Add-Violation "journal names $($verification.journalCases) distinct (suite, case), expected ledgerCases $($verification.ledgerCases)"
    }
}
catch {
    Add-Violation "verify-acceptance-run: $($_.Exception.Message)"
}

$verification.violations = [string[]] @($script:Violations)
$verification.passed = $script:Violations.Count -eq 0
Write-Output ($verification | ConvertTo-Json -Depth 5)
if ($script:Violations.Count -gt 0) {
    exit 1
}

exit 0
