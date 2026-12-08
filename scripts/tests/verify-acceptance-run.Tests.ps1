# -----------------------------------------------------------------------
# <copyright file="verify-acceptance-run.Tests.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

# Regression tests for scripts/verify-acceptance-run.ps1 (Pester 5): sample acceptance-expected.json, journal and TRX
# files under TestDrive:, no build and no network.
#   pwsh -c "Invoke-Pester scripts/tests/verify-acceptance-run.Tests.ps1 -Output Detailed"
# CI runs this file on the Release/ubuntu leg of build.yml, beside verify-packages.Tests.ps1.

BeforeAll {
    $script:VerifyScript = Join-Path $PSScriptRoot '..' 'verify-acceptance-run.ps1'
    $script:Class = 'OpaNet.Acceptance.Suites.Suite_RegoLanguage'
    $script:Dll = 'OpaNet.Acceptance.MsTest.dll'

    # One expanded case: the journal entry and the generated TRX test that both stand for it.
    function New-Case([string] $Name, [object] $Row = $null, [string] $CatalogId = $Name) {
        $testName = if ($null -ne $Row) { "$Name [n=$Row]" } else { $Name }
        return [pscustomobject]@{ CatalogId = $CatalogId; Suite = 'rego-language'; Case = $testName; Row = $Row; Test = $testName }
    }

    function Write-Expected([string] $Directory, [object[]] $Cases, [int] $LedgerCases) {
        $manifest = [ordered]@{
            schema           = 'opanet-acceptance-expected/v1'
            selection        = 'gate'
            headSha          = 'hhh111'
            ledgerCases      = $LedgerCases
            expectedCaseRows = @($Cases | ForEach-Object { [ordered]@{ catalogId = $_.CatalogId; suite = $_.Suite; case = $_.Case; row = $_.Row; stage = 'stage-h1' } })
            expectedTrxTests = @($Cases | ForEach-Object { [ordered]@{ testClass = $script:Class; displayName = $_.Test } })
        }
        Set-Content -LiteralPath (Join-Path $Directory 'acceptance-expected.json') -Value ($manifest | ConvertTo-Json -Depth 5)
    }

    function Write-Journal([string] $Directory, [object[]] $Cases) {
        $lines = @($Cases | ForEach-Object { [ordered]@{ suite = $_.Suite; case = $_.Case; row = $_.Row } | ConvertTo-Json -Compress })
        Set-Content -LiteralPath (Join-Path $Directory 'acceptance-executed.jsonl') -Value $lines
    }

    # A TRX of $Dll with one result per case ($Outcomes overrides an outcome by test name); with no case, a zero-test
    # TRX whose RunInfo names the assembly, as VSTest writes when the project filter matches nothing.
    function Write-Trx([string] $Directory, [object[]] $Cases, [hashtable] $Outcomes = @{}, [int] $NotExecuted = 0,
        [string] $Dll = $script:Dll, [string] $FileName = 'acceptance.trx') {
        $results = [System.Text.StringBuilder]::new()
        $definitions = [System.Text.StringBuilder]::new()
        $passed = 0
        $failed = 0
        foreach ($case in @($Cases)) {
            $id = [guid]::NewGuid()
            $outcome = if ($Outcomes.ContainsKey($case.Test)) { $Outcomes[$case.Test] } else { 'Passed' }
            if ($outcome -eq 'Passed') { $passed++ } elseif ($outcome -eq 'Failed') { $failed++ }
            $name = [System.Security.SecurityElement]::Escape($case.Test)
            [void] $results.Append("<UnitTestResult executionId=`"$([guid]::NewGuid())`" testId=`"$id`" testName=`"$name`" outcome=`"$outcome`" />")
            [void] $definitions.Append("<UnitTest name=`"$name`" storage=`"/repo/bin/release/net10.0/$($Dll.ToLowerInvariant())`" id=`"$id`"><TestMethod codeBase=`"/repo/bin/Release/net10.0/$Dll`" className=`"$script:Class`" name=`"M$($id.ToString('N'))`" /></UnitTest>")
        }

        $total = @($Cases).Count + $NotExecuted
        $runInfo = if (@($Cases).Count -eq 0) {
            "<RunInfos><RunInfo computerName=`"ci`" outcome=`"Warning`"><Text>No test matches the given testcase filter ``TestCategory=active&amp;TestCategory=gate`` in /repo/bin/Release/net10.0/$Dll</Text></RunInfo></RunInfos>"
        }
        else { '' }
        $xml = @"
<?xml version="1.0" encoding="utf-8"?>
<TestRun id="$([guid]::NewGuid())" name="sample" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Results>$results</Results>
  <TestDefinitions>$definitions</TestDefinitions>
  <ResultSummary outcome="Completed">
    <Counters total="$total" executed="$(@($Cases).Count)" passed="$passed" failed="$failed" error="0" notExecuted="$NotExecuted" />
    $runInfo
  </ResultSummary>
</TestRun>
"@
        Set-Content -LiteralPath (Join-Path $Directory $FileName) -Value $xml
    }

    # Rewrites acceptance-expected.json through $Edit, which receives the manifest as a hashtable.
    function Edit-Expected([string] $Directory, [scriptblock] $Edit) {
        $path = Join-Path $Directory 'acceptance-expected.json'
        $manifest = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json -AsHashtable
        & $Edit $manifest
        Set-Content -LiteralPath $path -Value ($manifest | ConvertTo-Json -Depth 5)
    }

    # Replaces the ResultSummary/Counters element of a TRX written by Write-Trx.
    function Set-TrxCounters([string] $Directory, [string] $Element, [string] $FileName = 'acceptance.trx') {
        $path = Join-Path $Directory $FileName
        $text = (Get-Content -LiteralPath $path -Raw) -replace '<Counters [^>]*/>', $Element
        Set-Content -LiteralPath $path -Value $text
    }

    function Invoke-Verify([string] $Directory) {
        $lines = @(& pwsh -NoProfile -File $script:VerifyScript -ResultsDirectory $Directory 2>&1 | ForEach-Object { "$_" })
        $exitCode = $LASTEXITCODE
        $start = [array]::LastIndexOf($lines, '{')
        $start | Should -BeGreaterOrEqual 0 -Because "the script prints a RunVerification JSON object:`n$($lines -join "`n")"
        return [pscustomobject]@{
            ExitCode = $exitCode
            Log      = $lines -join "`n"
            Result   = ($lines[$start..($lines.Count - 1)] -join "`n") | ConvertFrom-Json
        }
    }
}

Describe 'verify-acceptance-run.ps1' {
    BeforeEach {
        $script:Dir = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $script:Dir | Out-Null
        $script:A = New-Case 'PAR-001 parses a module'
        $script:B = New-Case 'PAR-002 parses a rule'
        $script:C = New-Case 'PAR-003 parses a comprehension'
    }

    It 'passes when the journal and the TRX are exactly the expected sets' {
        $outline = @((New-Case 'PAR-004 outline' 0 'PAR-004'), (New-Case 'PAR-004 outline' 1 'PAR-004'))
        $cases = @($script:A, $script:B) + $outline
        Write-Expected $script:Dir $cases 3
        Write-Journal $script:Dir $cases
        Write-Trx $script:Dir $cases
        Write-Trx $script:Dir @($script:C) -Dll 'OpaNet.Acceptance.UnitTest.dll' -FileName 'unit.trx'

        $run = Invoke-Verify $script:Dir

        $run.ExitCode | Should -Be 0 -Because $run.Log
        $run.Result.passed | Should -BeTrue
        $run.Result.ledgerCases | Should -Be 3
        $run.Result.journalCases | Should -Be 3 -Because 'two examples rows of one case count as one ledger case'
        $run.Result.journalLines | Should -Be 4
        $run.Result.trxResults | Should -Be 4 -Because 'only the OpaNet.Acceptance.MsTest.dll TRX is read'
        $run.Result.trxFile | Should -Be 'acceptance.trx'
        $run.Result.violations | Should -BeNullOrEmpty
    }

    It 'passes an empty active set with no journal and a zero-test TRX' {
        Write-Expected $script:Dir @() 0
        Write-Trx $script:Dir @()

        $run = Invoke-Verify $script:Dir

        $run.ExitCode | Should -Be 0 -Because $run.Log
        $run.Result.ledgerCases | Should -Be 0
        foreach ($set in $run.Result.caseRows, $run.Result.trxTests) {
            $set.missing | Should -BeNullOrEmpty
            $set.unexpected | Should -BeNullOrEmpty
            $set.duplicates | Should -BeNullOrEmpty
        }
        $run.Result.failed | Should -BeNullOrEmpty
    }

    It 'rejects an equal-count wrong subset' {
        Write-Expected $script:Dir @($script:A, $script:B) 2
        Write-Journal $script:Dir @($script:A, $script:C)
        Write-Trx $script:Dir @($script:A, $script:C)

        $run = Invoke-Verify $script:Dir

        $run.ExitCode | Should -Not -Be 0
        $run.Result.passed | Should -BeFalse
        $run.Result.caseRows.missing | Should -Be @("rego-language/$($script:B.Case)")
        $run.Result.caseRows.unexpected | Should -Be @("rego-language/$($script:C.Case)")
        $run.Result.trxTests.missing | Should -Be @("$($script:Class)::$($script:B.Test)")
        $run.Result.trxTests.unexpected | Should -Be @("$($script:Class)::$($script:C.Test)")
        $run.Result.trxResults | Should -Be $run.Result.journalLines -Because 'the counts agree; only identity catches it'
    }

    It 'rejects a duplicate journal entry and a not-executed result' {
        Write-Expected $script:Dir @($script:A, $script:B) 2
        Write-Journal $script:Dir @($script:A, $script:A, $script:B)
        Write-Trx $script:Dir @($script:A, $script:B) -NotExecuted 1

        $run = Invoke-Verify $script:Dir

        $run.ExitCode | Should -Not -Be 0
        $run.Result.caseRows.duplicates | Should -Be @("rego-language/$($script:A.Case)")
        $run.Result.notExecuted | Should -Be 1
        $run.Log | Should -Match ([regex]::Escape("journal duplicates: rego-language/$($script:A.Case)"))
        $run.Log | Should -Match 'notExecuted = 1'
    }

    It 'rejects a duplicate TRX result' {
        Write-Expected $script:Dir @($script:A, $script:B) 2
        Write-Journal $script:Dir @($script:A, $script:B)
        Write-Trx $script:Dir @($script:A, $script:B, $script:B)

        $run = Invoke-Verify $script:Dir

        $run.ExitCode | Should -Not -Be 0
        $run.Result.trxTests.duplicates | Should -Be @("$($script:Class)::$($script:B.Test)")
        $run.Log | Should -Match 'TRX result count 3 differs from journal line count 2'
    }

    It 'rejects a missing test' {
        Write-Expected $script:Dir @($script:A, $script:B) 2
        Write-Journal $script:Dir @($script:A)
        Write-Trx $script:Dir @($script:A)

        $run = Invoke-Verify $script:Dir

        $run.ExitCode | Should -Not -Be 0
        $run.Result.caseRows.missing | Should -Be @("rego-language/$($script:B.Case)")
        $run.Result.trxTests.missing | Should -Be @("$($script:Class)::$($script:B.Test)")
        $run.Log | Should -Match 'journal names 1 distinct \(suite, case\), expected ledgerCases 2'
    }

    It 'rejects an unexpected test' {
        Write-Expected $script:Dir @($script:A) 1
        Write-Journal $script:Dir @($script:A, $script:C)
        Write-Trx $script:Dir @($script:A, $script:C)

        $run = Invoke-Verify $script:Dir

        $run.ExitCode | Should -Not -Be 0
        $run.Result.caseRows.unexpected | Should -Be @("rego-language/$($script:C.Case)")
        $run.Result.trxTests.unexpected | Should -Be @("$($script:Class)::$($script:C.Test)")
        $run.Result.caseRows.missing | Should -BeNullOrEmpty
    }

    It 'rejects a failed result' {
        Write-Expected $script:Dir @($script:A, $script:B) 2
        Write-Journal $script:Dir @($script:A, $script:B)
        Write-Trx $script:Dir @($script:A, $script:B) -Outcomes @{ $script:B.Test = 'Failed' }

        $run = Invoke-Verify $script:Dir

        $run.ExitCode | Should -Not -Be 0
        $run.Result.failed | Should -Be @("$($script:Class)::$($script:B.Test): Failed")
        $run.Result.failedCount | Should -Be 1
        $run.Result.trxTests.missing | Should -BeNullOrEmpty
    }

    It 'rejects a not-executed result' {
        Write-Expected $script:Dir @($script:A) 1
        Write-Journal $script:Dir @($script:A)
        Write-Trx $script:Dir @($script:A) -NotExecuted 1

        $run = Invoke-Verify $script:Dir

        $run.ExitCode | Should -Not -Be 0
        $run.Result.notExecuted | Should -Be 1
        $run.Result.violations | Should -Be @('TRX ResultSummary notExecuted = 1, expected 0')
    }

    It 'rejects a run without acceptance-expected.json or without the acceptance TRX' {
        Write-Journal $script:Dir @($script:A)
        Write-Trx $script:Dir @($script:A)

        $noManifest = Invoke-Verify $script:Dir

        $noManifest.ExitCode | Should -Not -Be 0
        $noManifest.Log | Should -Match 'acceptance-expected.json'

        Remove-Item -LiteralPath (Join-Path $script:Dir 'acceptance.trx')
        Write-Expected $script:Dir @($script:A) 1

        $noTrx = Invoke-Verify $script:Dir

        $noTrx.ExitCode | Should -Not -Be 0
        $noTrx.Log | Should -Match 'expected exactly one TRX of OpaNet\.Acceptance\.MsTest\.dll'
    }

    # An empty set with no journal and a zero-test TRX passes (above); the same run must fail when the manifest only
    # omits or nulls a field that would otherwise read as zero or empty.
    It 'rejects a manifest whose <Name>' -ForEach @(
        @{ Name = 'ledgerCases is missing'; Edit = { param($m) $m.Remove('ledgerCases') }; Message = 'ledgerCases is missing' }
        @{ Name = 'ledgerCases is null'; Edit = { param($m) $m['ledgerCases'] = $null }; Message = "ledgerCases is '', expected a non-negative integer" }
        @{ Name = 'ledgerCases is a string'; Edit = { param($m) $m['ledgerCases'] = '0' }; Message = "ledgerCases is '0', expected a non-negative integer" }
        @{ Name = 'ledgerCases is negative'; Edit = { param($m) $m['ledgerCases'] = -1 }; Message = "ledgerCases is '-1', expected a non-negative integer" }
        @{ Name = 'expectedCaseRows is missing'; Edit = { param($m) $m.Remove('expectedCaseRows') }; Message = 'expectedCaseRows is missing' }
        @{ Name = 'expectedCaseRows is null'; Edit = { param($m) $m['expectedCaseRows'] = $null }; Message = 'expectedCaseRows is null, expected an array' }
        @{ Name = 'expectedTrxTests is missing'; Edit = { param($m) $m.Remove('expectedTrxTests') }; Message = 'expectedTrxTests is missing' }
        @{ Name = 'expectedTrxTests is null'; Edit = { param($m) $m['expectedTrxTests'] = $null }; Message = 'expectedTrxTests is null, expected an array' }
    ) {
        Write-Expected $script:Dir @() 0
        Edit-Expected $script:Dir $Edit
        Write-Trx $script:Dir @()

        $run = Invoke-Verify $script:Dir

        $run.ExitCode | Should -Not -Be 0
        $run.Result.passed | Should -BeFalse
        $run.Result.ledgerCases | Should -BeNullOrEmpty -Because 'an incomplete manifest establishes no count'
        $run.Result.violations | Should -Contain "acceptance-expected.json: $Message"
        $run.Log | Should -Match 'no identity comparison was made'
    }

    It 'rejects a manifest entry whose <Name>' -ForEach @(
        @{ Name = 'row is missing'; Edit = { param($m) $m['expectedCaseRows'][0].Remove('row') }; Message = 'expectedCaseRows[0].row is missing, expected null or a non-negative integer' }
        @{ Name = 'row is a string'; Edit = { param($m) $m['expectedCaseRows'][0]['row'] = '0' }; Message = "expectedCaseRows[0].row is '0', expected null or a non-negative integer" }
        @{ Name = 'catalogId is null'; Edit = { param($m) $m['expectedCaseRows'][0]['catalogId'] = $null }; Message = "expectedCaseRows[0].catalogId is '', expected a non-empty string" }
        @{ Name = 'suite is missing'; Edit = { param($m) $m['expectedCaseRows'][0].Remove('suite') }; Message = 'expectedCaseRows[0].suite is missing, expected a non-empty string' }
        @{ Name = 'displayName is missing'; Edit = { param($m) $m['expectedTrxTests'][0].Remove('displayName') }; Message = 'expectedTrxTests[0].displayName is missing, expected a non-empty string' }
    ) {
        # row null (a case without examples) is valid: the unedited manifest of this case passes.
        Write-Expected $script:Dir @($script:A) 1
        Edit-Expected $script:Dir $Edit
        Write-Journal $script:Dir @($script:A)
        Write-Trx $script:Dir @($script:A)

        $run = Invoke-Verify $script:Dir

        $run.ExitCode | Should -Not -Be 0
        $run.Result.violations | Should -Contain "acceptance-expected.json: $Message"
    }

    It 'rejects a TRX whose <Name>' -ForEach @(
        @{ Name = 'Counters has no attribute'; Counters = '<Counters />'; Messages = @('Counters@notExecuted is missing', 'Counters@failed is missing') }
        @{ Name = 'Counters lacks notExecuted'; Counters = '<Counters total="0" failed="0" />'; Messages = @('Counters@notExecuted is missing') }
        @{ Name = 'Counters lacks failed'; Counters = '<Counters total="0" notExecuted="0" />'; Messages = @('Counters@failed is missing') }
        @{ Name = 'notExecuted is empty'; Counters = '<Counters notExecuted="" failed="0" />'; Messages = @("Counters@notExecuted is ''") }
        @{ Name = 'notExecuted is not a number'; Counters = '<Counters notExecuted="x" failed="0" />'; Messages = @("Counters@notExecuted is 'x'") }
        @{ Name = 'failed is negative'; Counters = '<Counters notExecuted="0" failed="-1" />'; Messages = @("Counters@failed is '-1'") }
    ) {
        Write-Expected $script:Dir @() 0
        Write-Trx $script:Dir @()
        Set-TrxCounters $script:Dir $Counters

        $run = Invoke-Verify $script:Dir

        $run.ExitCode | Should -Not -Be 0
        $run.Result.passed | Should -BeFalse
        $run.Result.violations.Count | Should -Be $Messages.Count -Because $run.Log
        foreach ($message in $Messages) {
            $run.Log | Should -Match ([regex]::Escape("acceptance.trx: ResultSummary/$message"))
        }
    }
}
