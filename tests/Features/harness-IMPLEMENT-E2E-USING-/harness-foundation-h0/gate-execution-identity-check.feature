@story-harness:IMPLEMENT-E2E-USING- @phase-harness-foundation-h0 @stage-gate-execution-identity-check @setup-compose @e2e
Feature: harness_foundation_h0_gate_execution_identity_check
    Gate Execution Identity Check, Stage 1.6 of Phase "Harness Foundation H0" (story harness:IMPLEMENT-E2E-USING-).
    scripts/verify-acceptance-run.ps1 proves a gate run executed exactly the expected acceptance tests by identity
    (architecture 2.13, C1c): the journal equals expectedCaseRows and the OpaNet.Acceptance.MsTest.dll TRX
    (className, testName) pairs equal expectedTrxTests as sets, with no missing, unexpected or duplicate entry, every
    result Passed, notExecuted = 0 and failed = 0, and the counts agree. An examples row is identified as
    suite/case#row, and the ledger-case count treats all expanded rows of one catalogId as one case. A count match alone never passes. The
    build-and-test job of build.yml logs TRX, sets OPANET_ACCEPTANCE_JOURNAL and runs the check right after the one
    dotnet test step, never with continue-on-error (HC-6); WorkflowGuardTests' gate identity rule enforces that wiring.
    Gate provisioning: no docker and no service. The verifier scenarios write a synthetic acceptance-expected.json,
    journal and TRX into a TempDirFixture in the OS temp directory and run the committed script with pwsh, then run the
    matching committed Pester case (which builds its own files in TestDrive:). The rule scenarios load the built
    OpaNet.Syntax.Tests in its own AssemblyLoadContext and evaluate in-memory variants of the committed build.yml. The
    gate-run scenario runs the real `dotnet test --no-build` of both acceptance projects (no command-line filter, as the
    gate runs them) with the TRX logger and OPANET_ACCEPTANCE_JOURNAL pointing into a TempDirFixture, then the verifier
    over that folder (service:vstest-trx); the outer run's journal is never written.

    @service:local-fs @gate @ES-1.17
    Scenario: Verifier passes a matching run whose examples rows count as one ledger case
        PAR-002 expands to 5 examples rows and STO-001 has none: 6 journal lines and 6 TRX results, but 2 ledger cases.
        Label P2-without-row is the P2 case name journaled without its row, so row identity alone tells them apart.
        Given a verification results directory with the sample cases of suite "rego-language" and test class "OpaNet.Acceptance.Suites.Suite_RegoLanguage":
            | label          | case                        | row |
            | P0             | PAR-002 parses a rule [n=0] | 0   |
            | P1             | PAR-002 parses a rule [n=1] | 1   |
            | P2             | PAR-002 parses a rule [n=2] | 2   |
            | P3             | PAR-002 parses a rule [n=3] | 3   |
            | P4             | PAR-002 parses a rule [n=4] | 4   |
            | S              | STO-001 stores a document   |     |
            | P2-without-row | PAR-002 parses a rule [n=2] |     |
        And an acceptance-expected.json for selection "gate" expecting the cases "P0, P1, P2, P3, P4, S" as 2 ledger cases
        And the acceptance journal holds the cases "P0, P1, P2, P3, P4, S"
        And the "OpaNet.Acceptance.MsTest.dll" TRX holds Passed results for the cases "P0, P1, P2, P3, P4, S" with notExecuted 0
        When "scripts/verify-acceptance-run.ps1" verifies the results directory
        Then the verifier exits 0 with no violation
        And the verifier counts 2 ledger cases over 6 journal lines and 6 TRX results
        When the acceptance journal holds the cases "P0, P1, P2-without-row, P3, P4, S"
        And "scripts/verify-acceptance-run.ps1" verifies the results directory
        Then the verifier exits non-zero
        And the verifier's caseRows comparison has missing "P2", unexpected "P2-without-row" and duplicates ""
        And the verifier's trxTests comparison has missing "", unexpected "" and duplicates ""
        When the acceptance journal holds the cases "P0, P1, P2, P3, P4, S"
        And an acceptance-expected.json for selection "gate" expecting the cases "P0, P1, P2, P3, P4, S" as 6 ledger cases
        And "scripts/verify-acceptance-run.ps1" verifies the results directory
        Then the verifier exits non-zero
        And the verifier annotates "journal names 2 distinct (suite, case), expected ledgerCases 6"
        When the committed Pester test "passes when the journal and the TRX are exactly the expected sets" of "scripts/tests/verify-acceptance-run.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped

    @service:local-fs @gate @ES-1.18
    Scenario: Verifier rejects an equal-count wrong subset
        Given a verification results directory with the sample cases of suite "rego-language" and test class "OpaNet.Acceptance.Suites.Suite_RegoLanguage":
            | label | case                           |
            | A     | PAR-001 parses a module        |
            | B     | PAR-002 parses a rule          |
            | C     | PAR-003 parses a comprehension |
        And an acceptance-expected.json for selection "gate" expecting the cases "A, B" as 2 ledger cases
        And the acceptance journal holds the cases "A, C"
        And the "OpaNet.Acceptance.MsTest.dll" TRX holds Passed results for the cases "A, C" with notExecuted 0
        When "scripts/verify-acceptance-run.ps1" verifies the results directory
        Then the verifier exits non-zero
        And the verifier's caseRows comparison has missing "B", unexpected "C" and duplicates ""
        And the verifier's trxTests comparison has missing "B", unexpected "C" and duplicates ""
        And the verifier reports 2 TRX results and 2 journal lines, so only identity catches the wrong subset
        And the verifier annotates the journal missing case "B" and the journal unexpected case "C"
        When the acceptance journal holds the cases "A, B"
        And the "OpaNet.Acceptance.MsTest.dll" TRX holds Passed results for the cases "A, B" with notExecuted 0
        And "scripts/verify-acceptance-run.ps1" verifies the results directory
        Then the verifier exits 0 with no violation
        When the committed Pester test "rejects an equal-count wrong subset" of "scripts/tests/verify-acceptance-run.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped

    @service:local-fs @gate @ES-1.19
    Scenario: Verifier rejects duplicates and not-executed results
        Given a verification results directory with the sample cases of suite "rego-language" and test class "OpaNet.Acceptance.Suites.Suite_RegoLanguage":
            | label | case                           |
            | A     | PAR-001 parses a module        |
            | B     | PAR-002 parses a rule          |
        And an acceptance-expected.json for selection "gate" expecting the cases "A, B" as 2 ledger cases
        And the acceptance journal holds the cases "A, A, B"
        And the "OpaNet.Acceptance.MsTest.dll" TRX holds Passed results for the cases "A, B" with notExecuted 1
        When "scripts/verify-acceptance-run.ps1" verifies the results directory
        Then the verifier exits non-zero
        And the verifier's caseRows comparison has missing "", unexpected "" and duplicates "A"
        And the verifier reports notExecuted 1
        And the verifier annotates the journal duplicate case "A"
        And the verifier annotates "TRX ResultSummary notExecuted = 1, expected 0"
        When the acceptance journal holds the cases "A, B"
        And the "OpaNet.Acceptance.MsTest.dll" TRX holds Passed results for the cases "A, B" with notExecuted 0
        And "scripts/verify-acceptance-run.ps1" verifies the results directory
        Then the verifier exits 0 with no violation
        When the committed Pester test "rejects a duplicate journal entry and a not-executed result" of "scripts/tests/verify-acceptance-run.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped

    @service:local-fs @gate @ES-1.20
    Scenario: Verifier rejects a failed acceptance test even when identities match
        Given a verification results directory with the sample cases of suite "rego-language" and test class "OpaNet.Acceptance.Suites.Suite_RegoLanguage":
            | label | case                           |
            | A     | PAR-001 parses a module        |
            | B     | PAR-002 parses a rule          |
        And an acceptance-expected.json for selection "gate" expecting the cases "A, B" as 2 ledger cases
        And the acceptance journal holds the cases "A, B"
        And the "OpaNet.Acceptance.MsTest.dll" TRX holds results for the cases "A, B" with case "B" Failed and notExecuted 0
        When "scripts/verify-acceptance-run.ps1" verifies the results directory
        Then the verifier exits non-zero
        And the verifier's caseRows comparison has missing "", unexpected "" and duplicates ""
        And the verifier's trxTests comparison has missing "", unexpected "" and duplicates ""
        And the verifier's failed list names the case "B" as Failed, with TRX failed count 1
        And the verifier annotates the TRX result of case "B" as not Passed
        And the verifier annotates "TRX ResultSummary failed = 1, expected 0"
        And every violation is an outcome violation, so only the failed outcome rejects the run
        When the "OpaNet.Acceptance.MsTest.dll" TRX holds Passed results for the cases "A, B" with notExecuted 0
        And "scripts/verify-acceptance-run.ps1" verifies the results directory
        Then the verifier exits 0 with no violation
        When the committed Pester test "rejects a failed result" of "scripts/tests/verify-acceptance-run.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped

    @in-process @gate @ES-1.21
    Scenario: Workflow rules for the verification step
        Given the gate identity rule "WorkflowGuardTests.GateIdentityFindings" of the built "OpaNet.Syntax.Tests"
        And the committed ".github/workflows/build.yml" yields no gate identity finding
        And an in-memory copy of the committed build.yml with the mutation "drop --logger trx from the gate dotnet test step"
        When the gate identity rule evaluates the in-memory build.yml
        Then it reports exactly 1 gate identity finding
        And the finding reads "the gate 'dotnet test' step 'Test' lacks --logger trx"

    @in-process @gate @ES-1.21
    Scenario Outline: Workflow rules reject a removed, unjournaled or non-blocking verification step
        Given the gate identity rule "WorkflowGuardTests.GateIdentityFindings" of the built "OpaNet.Syntax.Tests"
        And an in-memory copy of the committed build.yml with the mutation "<mutation>"
        When the gate identity rule evaluates the in-memory build.yml
        Then it reports exactly 1 gate identity finding
        And the finding reads "<finding>"

        Examples:
            | mutation                                         | finding                                                                                                                                       |
            | remove the verification step                     | the step after 'Test' is 'Check the acceptance TRX files'; it must run 'pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults' |
            | set continue-on-error on the verification step   | step 'Verify acceptance run identity' sets continue-on-error (HC-6)                                                                           |
            | drop the OPANET_ACCEPTANCE_JOURNAL env entry     | the gate 'dotnet test' step 'Test' lacks the env entry 'OPANET_ACCEPTANCE_JOURNAL: TestResults/acceptance-executed.jsonl'                     |
            | drop --results-directory TestResults             | the gate 'dotnet test' step 'Test' lacks --results-directory TestResults                                                                      |
            | set continue-on-error on the build-and-test job  | the 'build-and-test' job sets continue-on-error (HC-6)                                                                                        |

    # H0 closed with no case switched on (0 ledger cases); since the H1 closing candidate (Stage 2.4) the gate runs the
    # 30 stage-h1 cases, which expand to 34 generated tests (PAR-002 has 5 examples rows); since the H2 closing candidate
    # (Stage 3.5) also the 54 stage-h2 cases, 84 cases expanding to 88 generated tests; since the H3 closing candidate
    # (Stage 4.4) also the 36 stage-h3 cases, 120 cases expanding to 152 generated tests; since the H4 closing candidate
    # (Stage 5.6) also the 42 stage-h4 cases, 162 cases expanding to 198 generated tests; since the H5 closing candidate
    # (Stage 6.9) also the 13 stage-h5 cases, 175 active cases, of which the 173 gate cases expand to 213 generated tests
    # (CPT-001 and DEP-009 are ci-only; FUZ-019 moved to stage-pg-18 under HC-23); since the H6 closing candidate
    # (Stage 7.4) also the 8 stage-h6 cases, 183 active cases, of which the 181 gate cases expand to 221 generated tests
    # (AUTH-013 and AUTH-014 moved to stage-pg-06 under HC-23).
    @service:vstest-trx @gate @ES-1.21
    Scenario: Gate run verifies the active set of the closed stages
        Given the gate identity rule "WorkflowGuardTests.GateIdentityFindings" of the built "OpaNet.Syntax.Tests"
        And the committed ".github/workflows/build.yml" yields no gate identity finding
        And the cases under "tests/bdd/suites" carrying the "active" tag are exactly the 183 cases of the closed stages in "tests/bdd/stages.yaml"
        When the gate's dotnet test runs "OpaNet.Acceptance.MsTest, OpaNet.Acceptance.UnitTest" with the TRX logger into a fresh results directory, with OPANET_ACCEPTANCE_JOURNAL set to "acceptance-executed.jsonl" there
        And "scripts/verify-acceptance-run.ps1" verifies the results directory
        Then every gate dotnet test run exited 0
        And the results directory holds "acceptance-expected.json" with selection "gate", ledgerCases 181 and 221 expected case rows and TRX tests
        And the results directory holds exactly one TRX of "OpaNet.Acceptance.MsTest.dll", reporting total 221 and notExecuted 0
        And the verifier exits 0 with no violation
        And the verifier prints "ledgerCases": 181 with empty "missing", "unexpected", "duplicates" and "failed"
        And the verifier reports 221 journal lines and 221 TRX results
