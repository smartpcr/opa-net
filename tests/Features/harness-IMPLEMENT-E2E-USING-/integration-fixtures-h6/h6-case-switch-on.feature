@story-harness:IMPLEMENT-E2E-USING- @phase-integration-fixtures-h6 @stage-h6-case-switch-on @setup-compose @e2e
Feature: integration_fixtures_h6_h6_case_switch_on
    H6 Case Switch On, Stage 7.4 of Phase "Integration Fixtures H6" (story harness:IMPLEMENT-E2E-USING-, HD-10, HC-23,
    HC-26, D-19, D-49 (b)). The H6 closing candidate (#214) ported upstream's authz workload (v1/test/authz) into
    OpaNet.Conformance.Core, moved AUTH-013 and AUTH-014 to stage-pg-06 under the operator's answer A to
    `h6-hc23-escalation` (HC-23 moves 21 and 22: their `policy.restauthz` module calls `regex.match`, which is PG-06's),
    switched on the other 8 stage-h6 cases with one `suiterun ledger apply --activate stage-h6` run and closed stage-h6.
    Gate provisioning: no docker and no service. The gate scenarios share one run per test run of the real gate on this
    runner's OS and configuration: OpaNet.Acceptance.MsTest with its own default filter (TestCategory=active&TestCategory=gate)
    and OpaNet.Acceptance.UnitTest with its own default filter (TestCategory!=ci-only), both as child
    `dotnet test --no-build` processes with the TRX logger, OPANET_ACCEPTANCE_JOURNAL, and OPANET_E2E_FS_ROOT in a
    TempDirFixture into whose case workspaces `fixture.copy` copies the committed testdata/integration fixtures
    (service:local-fs), then scripts/verify-acceptance-run.ps1 over those results (service:vstest-trx). The ledger and
    fixture scenarios read the checkout and its git history read-only (service:repo-tree) through the built suiterun and
    the GuardSuite and GuardRules of the built OpaNet.Acceptance.UnitTest; the authz workload is generated in memory
    in-process. The e2e workflow runs every scenario on ubuntu-latest and windows-latest, Debug and Release. Nothing
    skips: a missing dotnet, pwsh, git or build output fails.

    @local-fs @gate
    Scenario: H6 integration cases pass
        Given the active "stage-h6" cases are exactly "K8S-001, K8S-002, AUTH-001, AUTH-002, AUTH-004, AUTH-005, AUTH-007, AUTH-011", each tagged "gate"
        And "AUTH-013, AUTH-014" are each tagged "pending, stage-pg-06" and not "active, stage-h6"
        When the gate runs the acceptance projects on this leg
        Then the acceptance TRX holds at least one test for each of those cases and every one of them is "Passed"
        And the gate's journal names every expanded row the gate manifest lists for those cases
        And no "AUTH-013, AUTH-014" test is in the gate's acceptance TRX
        And every "IntegrationFixtureTests" test in the UnitTest TRX is "Passed"

    @in-process
    Scenario: The authz workload carries upstream's cases
        Given the cases of ConformanceCorpus.Load of "Authz"
        When AuthzWorkloadTests reads the six cases
        Then the ids are "forbid-identity, forbid-path, forbid-method, allow-10-paths, allow-100-paths, allow-1000-paths"
        And each case has the one module "policy.restauthz" calling "regex.match" and the query "data.policy.restauthz.allow = x"
        And the datasets hold 1000 tokens each, with "10, 10, 10, 10, 100, 1000" paths per token
        And the "forbid-" cases want x false and the "allow-" cases want x true
        And a second Load returns the same instance
        And every AuthzWorkloadTests test method passes in-process, each data row included

    @repo-tree @gate
    Scenario: The H6 escalation is carried out as answered
        Given the "D-49" row of "docs/stories/harness-IMPLEMENT-E2E-USING/implementation-plan.md" records the answer "A: Allow moves 21 and 22 for these two cases only" to "h6-hc23-escalation"
        When the built "suiterun ledger check" runs over the checkout
        And the built "suiterun ledger report --stage stage-h6" runs over the checkout
        Then every suiterun run exits 0, printing "0 error(s)", "HC-26 preflight of stage-h6 (8 case(s))" and "no violations"
        And "stage-h6" is closed and owes 8
        And "AUTH-013, AUTH-014" of "28-application-and-authorization-integration.yml" are each "pending" in "stage-pg-06" and not in "stage-h6"
        And "stage-pg-06" owes 6, needs "stage-h6" and lists "AUTH-013, AUTH-014"
        And the HC-23 move table of "docs/test-scenarios/implementation.md" has 22 rows, row 21 starting "| AUTH-013 (28) | H6 | PG-06 |" and row 22 starting "| AUTH-014 (28) | H6 | PG-06 |"
        And the commit that closed "stage-h6" left "testdata/harness-baselines" byte-identical to its first parent on main
        And the checkout's "testdata/harness-baselines" is byte-identical to main's
        And no suiterun run changed a file under "tests/bdd"

    @repo-tree @gate
    Scenario: H6 fixtures come from the tree
        Given the active "stage-h6" cases of the checked-out suites
        When GuardRules collects their "fixture.copy" sources as AcceptanceGuardTests walks them
        Then every one of those cases copies at least one source
        And every source is under "testdata/integration/" and exists in the checkout
        And GuardRules' "ActiveFixtureCopiesExist" rule reports 0 violations over every committed suite
        When the gate runs the acceptance projects on this leg
        Then every "AcceptanceGuardTests" test in the UnitTest TRX is "Passed", including "EveryGuardRule_HoldsOverTheCommittedTree"

    @vstest-trx @gate
    Scenario: Gate executed exactly the active set after H6
        Given "stage-h0, stage-h1, stage-h2, stage-h3, stage-h4, stage-h5, stage-h6" are closed in the checked-out "tests/bdd/stages.yaml"
        And the gate part of the "stage-h1, stage-h2, stage-h3, stage-h4, stage-h5, stage-h6" owes is every active gate case
        When the gate runs the acceptance projects on this leg
        And "scripts/verify-acceptance-run.ps1" verifies the gate's results directory
        Then the verifier exits 0 with no violation
        And its "ledgerCases" and "journalCases" equal the gate part of those owes
        And its journal and TRX "missing", "unexpected" and "duplicates" lists and its "failed" list are all empty
