@story-harness:IMPLEMENT-E2E-USING- @phase-engine-and-fixture-actions-h1 @stage-h1-case-switch-on @setup-compose @e2e
Feature: engine_and_fixture_actions_h1_h1_case_switch_on
    H1 Case Switch On, Stage 2.4 of Phase "Engine and Fixture Actions H1" (story harness:IMPLEMENT-E2E-USING-, HD-10,
    D-17, D-19, D-20). The H1 closing candidate switches on the 30 owed stage-h1 cases with one
    `suiterun ledger apply --activate stage-h1 --closed-in pr-<number>` run and closes stage-h1 in the same commit, after
    three cases moved to product stages under HC-23 (SEC-027 to stage-pg-17, CMP-014 to stage-pg-06, EVA-007 to
    stage-pg-14). StepReader accepts exactly the nine step markers Smartpcr.BddSuite 0.8.1 writes on an expanded step.
    Gate provisioning: no docker and no service. The gate scenarios share one run per test run of the real gate on this
    runner's OS and configuration: the generated OpaNet.Acceptance.MsTest project with no command-line filter (its own
    TestCategory=active&TestCategory=gate default), then AcceptanceGuardTests of OpaNet.Acceptance.UnitTest, both as child
    `dotnet test --no-build` processes with the TRX logger and OPANET_ACCEPTANCE_JOURNAL in a TempDirFixture under the OS
    temp directory, then scripts/verify-acceptance-run.ps1 over those results (service:vstest-trx). OPANET_E2E_FS_ROOT is
    a fresh TempDirFixture under the OS temp directory for that run, so the workspaces of the file cases are observed
    while they exist and checked gone afterwards (service:local-fs). The ledger scenarios run the built suiterun over the
    checkout read-only and prove each dry run wrote nothing (service:repo-tree). The H0 scenario runs the five D-19 H0
    features of this project as a child `dotnet test --no-build`. The StepReader scenario runs in-process against the
    binding loaded from OpaNet.Acceptance.UnitTest's own output folder. The e2e workflow runs every scenario on all four
    legs (ubuntu-latest and windows-latest, Debug and Release).

    @in-process @gate
    Scenario: H1 engine cases pass on the gate
        Given the "stage-h1" cases tagged "active" whose actions are only "engine.*, compile.check, syntax.*" besides the core and case hooks, including "STO-001"
        And the e2e workflow ".github/workflows/e2e-engine-and-fixture-actions-h1.yml" runs these scenarios on "ubuntu-latest, windows-latest" in "Debug, Release"
        When the gate runs the acceptance projects on this leg
        Then the acceptance TRX holds at least one test for each of those cases and every one of them is "Passed"

    @service:local-fs @gate
    Scenario: H1 file cases pass on the gate
        Given the "stage-h1" cases tagged "active" that use "fixture.*" or "fs.*"
        When the gate runs the acceptance projects on this leg
        Then the acceptance TRX holds at least one test for each of those cases and every one of them is "Passed"
        And the gate created at least one workspace under its TempDirFixture root for each expanded test of a case using "fixture.workspace"
        And no workspace remains under that root afterwards

    @service:vstest-trx @gate
    # Since the H2 closing candidate (Stage 3.5) the active set is the cases of every closed harness stage (D-19); H3 joins it in Stage 4.4, H4 in Stage 5.6, H5 in Stage 6.9 (CPT-001 and DEP-009 ci-only; FUZ-019 moved to stage-pg-18 under HC-23) and H6 in Stage 7.4 (AUTH-013 and AUTH-014 moved to stage-pg-06 under HC-23).
    Scenario: Gate executed exactly the H1 set
        Given the checked-out "tests/bdd/stages.yaml" has "stage-h1" closed with a closedIn matching "^pr-[0-9]+$" and owes 30
        And every case tagged "active" carries one of "stage-h1, stage-h2, stage-h3, stage-h4, stage-h5, stage-h6"
        When the gate runs the acceptance projects on this leg
        And "scripts/verify-acceptance-run.ps1" verifies the gate's results directory
        Then the verifier exits 0 with no violation
        And the verifier's "ledgerCases" equals the number of "gate"-tagged "stage-h1, stage-h2, stage-h3, stage-h4, stage-h5, stage-h6" cases, which is the "stage-h1, stage-h2, stage-h3, stage-h4, stage-h5, stage-h6" owes less their 2 active cases off the gate
        And the verifier's "missing", "unexpected", "duplicates" and "failed" lists are all empty

    @service:repo-tree @gate
    Scenario: No active H1 case reaches a stub
        Given the checked-out suites with the "stage-h1" cases tagged "active"
        When the gate runs the acceptance projects on this leg
        Then every "OpaNet.Acceptance.UnitTest.AcceptanceGuardTests" test in the UnitTest TRX is "Passed", including "EveryGuardRule_HoldsOverTheCommittedTree" and "Implemented_ListsExactlyTheHandlersThatAreNotStubs"
        And every action the "active" cases use is in "OpaNetActions.Implemented" or is a BddSuite runtime action "core.*"
        And "stage-h1" is closed and "stage-h0" is closed in the checked-out "tests/bdd/stages.yaml"

    @service:repo-tree @gate
    Scenario: SEC-027 is derived into PG-17 by the ledger
        Given the checked-out "tests/bdd/stages.yaml" and suites
        When the built "suiterun ledger check" runs over the checkout
        Then it exits 0 and prints "0 error(s)"
        And "stage-pg-17" lists "SEC-027" in its cases
        And "SEC-027" in "18-security.yml" carries "stage-pg-17" and "pending" and not "stage-h1"
        And "stage-h1" owes 30

    @service:repo-tree @gate
    Scenario: CMP-014 and EVA-007 are derived into their product stages
        Given the checked-out "tests/bdd/stages.yaml" and suites
        When the built "suiterun ledger check" runs over the checkout
        And the built "suiterun ledger apply tests/bdd/suites/03-compiler.yml --dry-run" runs over the checkout
        And the built "suiterun ledger apply tests/bdd/suites/05-policy-evaluation-engine.yml --dry-run" runs over the checkout
        Then every suiterun run exited 0 and "ledger check" printed "0 error(s)"
        And "stage-pg-06" lists "CMP-014" in its cases and owes 6
        And "stage-pg-14" lists "EVA-007" in its cases and owes 7
        And "CMP-014" in "03-compiler.yml" carries "stage-pg-06" and "pending" and not "stage-h1"
        And "EVA-007" in "05-policy-evaluation-engine.yml" carries "stage-pg-14" and "pending" and not "stage-h1"
        And each dry run printed "ledger apply: 0 suite(s) changed of 1"
        And no dry run printed a "would rewrite" or "would update owes" line
        And no suiterun run changed a file under "tests/bdd"

    @service:repo-tree @gate
    Scenario: H0 scenarios follow the closed stages
        Given the checked-out "tests/bdd/stages.yaml" and suites
        And the five H0 features named in D-19 are compiled into this project:
            | feature                            |
            | acceptance-test-host-project       |
            | gate-execution-identity-check      |
            | process-rules-and-h0-closure       |
            | ledger-tool-and-case-tagging       |
            | scope-gated-case-split             |
        When this project's "dotnet test" runs those five features
        And the gate runs the acceptance projects on this leg
        And "scripts/verify-acceptance-run.ps1" verifies the gate's results directory
        Then that run exits 0 and every scenario of each of the five features is "Passed"
        And the cases tagged "active" are exactly the cases of "stage-h0" and "stage-h1, stage-h2, stage-h3, stage-h4, stage-h5, stage-h6", 183 cases
        And the cases tagged both "active" and "gate" are those cases except "CPT-001, DEP-009", 181 cases
        And the gate's "OpaNet.Acceptance.MsTest.dll" TRX executed 221 tests and the verifier counts 221 TRX results and "ledgerCases" 181
        And the harness stages "stage-h1, stage-h2, stage-h3, stage-h4, stage-h5, stage-h6" owe "30, 54, 36, 42, 13, 8"

    @service:repo-tree @gate
    Scenario: SEC-027 move is re-derived, not hand-edited
        Given the checked-out "tests/bdd/stages.yaml" and suites
        When the built "suiterun ledger apply tests/bdd/suites/18-security.yml --dry-run" runs over the checkout
        Then every suiterun run exited 0
        And it printed "ledger apply: 0 suite(s) changed of 1"
        And no dry run printed a "would rewrite" or "would update owes" line
        And no suiterun run changed a file under "tests/bdd"

    @service:vstest-trx @gate
    Scenario: Generated H1 tests start their cases
        Given the generated OpaNet.Acceptance.MsTest project built in this configuration
        When the gate runs the acceptance projects on this leg
        # Since Stage 3.5 the gate runs the cumulative active set of the closed stages (D-19), H3 included since Stage 4.4, H4 since Stage 5.6, H5 since Stage 6.9 and H6 since Stage 7.4.
        Then every test in the "OpaNet.Acceptance.MsTest.dll" TRX belongs to an "active" case of "stage-h1, stage-h2, stage-h3, stage-h4, stage-h5, stage-h6"
        And the TRX holds no test that failed at "case.begin"
        And the journal holds one distinct CaseKey per expanded test of that TRX

    @in-process @gate
    Scenario: StepReader accepts exactly the nine BddSuite step markers
        Given a "fixture.workspace" step with name "ws"
        And the nine D-20 step markers "__provenance, __stepId, __stepFile, __stepPointer, __keyword, __sentence, __row, __rowIndex, __rowCount"
        When StepReader.For reads the step with all nine markers added
        And StepReader.For reads the step with the nine markers and "__origin" added
        And StepReader.For reads the step with the nine markers and "__testIndex" added
        And StepReader.For reads the step with the nine markers and "__examplesRow" added
        Then the first read succeeds and reads name "ws"
        And each of the other reads throws ActionException naming only its added key as an unknown parameter
