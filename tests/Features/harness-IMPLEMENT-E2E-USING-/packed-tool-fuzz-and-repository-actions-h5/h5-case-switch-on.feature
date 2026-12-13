@story-harness:IMPLEMENT-E2E-USING- @phase-packed-tool-fuzz-and-repository-actions-h5 @stage-h5-case-switch-on @setup-compose @e2e
Feature: packed_tool_fuzz_and_repository_actions_h5_h5_case_switch_on
    H5 Case Switch On, Stage 6.9 of Phase "Packed Tool Fuzz and Repository Actions H5" (story harness:IMPLEMENT-E2E-USING-,
    HD-10, HC-23, HC-26, D-19, ES-6.03). The H5 closing candidate (#211) switched on the 13 owed stage-h5 cases with one
    `suiterun ledger apply --activate stage-h5` run and closed stage-h5, after FUZ-019 (off-gate, needs opa 1.23.0) moved
    to stage-pg-18 under HC-23, which makes 20 HC-23 moves. CPT-001 is tagged ci-only (ES-6.03), so with DEP-009 the
    two packed-tool cases run only in the acceptance-process job.
    Gate provisioning: no docker and no service. The gate scenarios share one run per test run of the real gate on this
    runner's OS and configuration: OpaNet.Acceptance.MsTest with its own default filter (TestCategory=active&TestCategory=gate)
    and OpaNet.Acceptance.UnitTest with its own default filter (TestCategory!=ci-only), both as child
    `dotnet test --no-build` processes with the TRX logger, OPANET_ACCEPTANCE_JOURNAL and OPANET_E2E_FS_ROOT in a
    TempDirFixture, then scripts/verify-acceptance-run.ps1 over those results (service:vstest-trx). The gate's fuzz.run and
    repo.check cases read the checkout read-only (service:repo-tree); the hostApi fuzz target uses the in-memory TestServer.
    The ci-only scenarios share one run per test run of the acceptance-process job's own steps from the checked-out
    build.yml, in a scratch `git clone --shared` of this commit in a TempDirFixture: its pack step's projects packed
    --no-build from this build into the clone's ./packages, src/OpaNet.Designer.Host published into the clone's
    artifacts/designer-host, then its "Run ci-only acceptance selection" and "Run ci-only harness unit tests" steps with the
    job's env (OPANET_ACCEPTANCE_PROCESS=1, BDD_SUITE_OPTION_PACKAGES_DIR, OPANET_DESIGNER_HOST_DIR) in this leg's
    configuration (service:opanet-tool, service:local-fs). The e2e workflow runs every scenario on ubuntu-latest and
    windows-latest, Debug and Release. Nothing skips: a missing dotnet, pwsh, git or build output fails.

    @in-process @gate
    # No active case reaches cli.start/cli.output/cli.stop (CLI-025 and TST-020 are deferred), so DAT-016's bench.run is the
    # only gate case of these actions; the cli.* handlers are proven by BackgroundCliDriverTests in the same gate.
    Scenario: H5 gate cases pass
        Given the active "stage-h5" "gate" cases that use "cli.start, cli.output, cli.stop, bench.run" are exactly "DAT-016"
        And "stage-h5" provides "cli.start, cli.output, cli.stop, bench.run"
        When the gate runs the acceptance projects on this leg
        Then the acceptance TRX holds at least one test for each of those cases and every one of them is "Passed"
        And every "BackgroundCliDriverTests, BenchDriverTests" test in the UnitTest TRX is "Passed"

    @service:repo-tree @gate
    Scenario: H5 fuzz and repository cases pass
        Given the checkout's "testdata/fuzz" tree
        And the active "stage-h5" "gate" cases that use "fuzz.run, repo.check", including "FUZ-001, FUZ-002, FUZ-003, FUZ-004, FUZ-006, FUZ-017, FUZ-018, REGO-035, SDK-016, CPT-003"
        When the gate runs the acceptance projects on this leg
        Then the acceptance TRX holds at least one test for each of those cases and every one of them is "Passed"
        And every "FuzzDriverTests, FuzzRegressionTests, RepositoryCheckDriverTests" test in the UnitTest TRX is "Passed"
        When the "repo.check" step with "check: apiBaseline" of "SDK-016" runs through the real handler in a case of this process
        Then its capture has ok true and findingCount 0
        And the checkout's "testdata/fuzz" tree is unchanged

    @service:local-fs @ci-only
    Scenario: Non-process ci-only case runs in the CI job
        Given "DEP-009" is "active" and tagged "local-fs, ci-only, stage-h5" and not "gate"
        When the "acceptance-process" job's ci-only selection runs in a scratch clone of this commit on this leg
        And the gate runs the acceptance projects on this leg
        Then the wrapper exits 0 and reports "verified"
        And every expanded test of "DEP-009" in the ci-only TRX is "Passed"
        And no test of "DEP-009" is in the gate's acceptance TRX

    @service:opanet-tool @ci-only
    Scenario: Packed-tool cases pass in the CI job
        Given the active "stage-h5" cases that use "tool.install, tool.run" are exactly "CPT-001, DEP-009", each tagged "ci-only"
        And "WASM-013" is tagged "ci-only" and not "active"
        When the "acceptance-process" job's ci-only selection runs in a scratch clone of this commit on this leg
        Then the wrapper exits 0 and reports "verified"
        And the clone's "packages" holds the job's packed set and its "artifacts/designer-host" holds "OpaNet.Designer.Host.dll"
        And the ci-only manifest's case rows are exactly those of "CPT-001, DEP-009"
        And every expanded test of "CPT-001, DEP-009" in the ci-only TRX is "Passed"
        And the ci-only verifier reports "notExecuted" 0 and empty "failed", "missing" and "unexpected" lists
        And no "WASM-013" row is in the ci-only manifest or the ci-only TRX

    @service:vstest-trx @gate
    Scenario: No packed-tool case runs on the gate
        Given "CPT-001, DEP-009" are each tagged "ci-only" and not "gate"
        And every case tagged "stage-h5" is "active"
        When the gate runs the acceptance projects on this leg
        And "scripts/verify-acceptance-run.ps1" verifies the gate's results directory
        Then the verifier exits 0 with no violation
        And the verifier's "missing", "unexpected" and "failed" lists are all empty
        And no "CPT-001, DEP-009" row is in the gate's acceptance TRX or its manifest

    @service:opanet-tool @ci-only
    Scenario: Override selects the ci-only unit tests
        When the "acceptance-process" job's ci-only selection runs in a scratch clone of this commit on this leg
        And the job's "Run ci-only harness unit tests" step runs in the clone with the job's env
        And the gate runs the acceptance projects on this leg
        Then that step exits 0 and its TRX holds "CiOnlyFilterCanaryTests, ToolDriverIntegrationTests, HostDriverProcessIntegrationTests", every test "Passed"
        And that TRX's counters report notExecuted 0
        And none of "CiOnlyFilterCanaryTests, ToolDriverIntegrationTests, HostDriverProcessIntegrationTests" is in the gate's UnitTest TRX

    @service:repo-tree @gate
    Scenario: Provider closure holds on the H5 candidate
        Given the checkout's HEAD commit
        And the checked-out "tests/bdd/stages.yaml" has "stage-h5" closed with a closedIn matching "^pr-[0-9]+$" and owes 13
        And "stage-h5" provides "fuzz.run, repo.check, tool.install, tool.run, tool.uninstall"
        When the gate runs the acceptance projects on this leg
        Then every "AcceptanceGuardTests" test in the UnitTest TRX is "Passed", including "EveryGuardRule_HoldsOverTheCommittedTree"
        And the guard's HC-26 rule over the checked-out suites and ledger reports 0 violations
        And active "stage-h5" cases reach "fuzz.run, repo.check, tool.install, tool.run", each provided by "stage-h5"
        And with "stage-h5" reopened in memory the HC-26 rule reports each active "stage-h5" case's "fuzz.run" as provided by a stage that is not closed

    @service:repo-tree @gate
    Scenario: FUZ-019's move leaves no active off-gate case
        Given the checked-out "tests/bdd/stages.yaml" and suites
        When the built "suiterun ledger check" runs over the checkout
        And the gate runs the acceptance projects on this leg
        Then it exits 0 and prints "0 error(s)"
        And every "LedgerTests" test in the UnitTest TRX is "Passed"
        And "fuz-019-differential-testing-across-opa-versions" in "30-fuzz-and-regression-testing.yml" carries "FUZ-019, off-gate, pending, stage-pg-18" and not "stage-h5, active"
        And "stage-h5" owes 13
        And "stage-pg-18" owes 14, needs "stage-h5" and lists "FUZ-019"
        And the HC-23 move table of "docs/test-scenarios/implementation.md" has 20 rows and one starts "| FUZ-019 (30) | H5 | PG-18 |"
        When the built "suiterun expected --selection off-gate" projects the built "OpaNet.Acceptance.MsTest.dll"
        Then it exits 0 and every set of the off-gate manifest is empty
        And no suiterun run changed a file under "tests/bdd"
