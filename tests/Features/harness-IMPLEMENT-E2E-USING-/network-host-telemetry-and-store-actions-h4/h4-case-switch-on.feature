@story-harness:IMPLEMENT-E2E-USING- @phase-network-host-telemetry-and-store-actions-h4 @stage-h4-case-switch-on @setup-compose @e2e
Feature: network_host_telemetry_and_store_actions_h4_h4_case_switch_on
    H4 Case Switch On, Stage 5.6 of Phase "Network Host Telemetry and Store Actions H4" (story
    harness:IMPLEMENT-E2E-USING-, HD-10, D-19, D-44, D-46, D-47). The H4 closing candidate (#206) switched on the 42 owed
    stage-h4 cases with one `suiterun ledger apply --activate stage-h4 --closed-in pr-<number>` run and closed stage-h4,
    after five cases moved to product stages under HC-23 (D-47 (a)): OBS-008 to stage-pg-17, EVA-030, CPT-018 and
    DEP-016 to stage-pg-18, and PLG-017 to stage-pg-20, which makes 19 HC-23 moves, within D-11's 20.
    Gate provisioning: no docker and no service. The gate scenarios share one run per test run of the real gate on this
    runner's OS and configuration: the generated OpaNet.Acceptance.MsTest project with its own default filter
    (TestCategory=active&TestCategory=gate), then OpaNet.Acceptance.UnitTest with its own default filter
    (TestCategory!=ci-only: the guard, ledger, stub, host, telemetry, store and evalMany driver tests), both as child
    `dotnet test --no-build` processes with the TRX logger and OPANET_ACCEPTANCE_JOURNAL in a TempDirFixture under the OS
    temp directory, then scripts/verify-acceptance-run.ps1 over those results (service:vstest-trx). Every httpstub is a
    LoopbackHttpFixture on 127.0.0.1:0 inside its test process (service:loopback-http); every `host.*` mode testServer
    host is DesignerHostFactory over TestServer, with no socket (service:designer-host). The stub and fake-deadline
    scenarios also run the real httpstub.* and host.* handlers in this process through the binding loaded from
    OpaNet.Acceptance.UnitTest's output folder, with steps copied from the committed suites. The ledger scenarios run the
    built suiterun and the guard's own GuardRules over the checkout read-only (service:repo-tree). The e2e workflow runs
    every scenario on all four legs (ubuntu-latest and windows-latest, Debug and Release). Nothing skips.

    @service:loopback-http @gate
    # No owed stage-h4 case reaches httpstub.*: every suite case that starts a stub is pending in a product stage
    # (stage-pg-12, -13, -14, -17) or is defer/out. So the scenario declares the selection empty and fails if any active
    # stage-h4 case starts a stub, proves the gate runs none of the waiting stub cases, and starts the routes of a
    # committed suite step through the real handler on this leg.
    Scenario: H4 stub cases pass
        Given exactly 0 active "stage-h4" cases start "httpstub.start" routes
        And every other case that starts "httpstub.start" routes is "pending" in a product stage or carries "defer" or "out"
        When the gate runs the acceptance projects on this leg
        Then every expanded test of those cases in the acceptance TRX is "Passed"
        And every "HttpStubDriverTests" test in the UnitTest TRX is "Passed", including "Start_BindsLoopbackOnAnOsAssignedPort_JournalsRequests_AndCaseEndReleasesThePort"
        When the routes of the first "httpstub.start" step of "blt-030-external-http-calls" in "04-built-in-functions.yml" start through "httpstub.start" in a case of this process
        Then the captured url is "http" on "127.0.0.1" with an OS-assigned port and only "127.0.0.1" listens on it
        And every route of that step answers its status, headers and body over loopback
        When "case.end" runs
        Then it reports no leaks
        And a new TCP connection to the stub's port is refused
        And no TCP listener remains on the stub's port

    @service:designer-host @gate
    Scenario: H4 designer cases pass
        Given the active "stage-h4" cases that use "host.start", including "POL-001, POL-002, POL-004, POL-005, POL-010, POL-011"
        And every "host.start" step of those cases runs "mode: testServer"
        When the gate runs the acceptance projects on this leg
        Then the acceptance TRX holds at least one test for each of those cases and every one of them is "Passed"
        And every "HostDriverTests" test in the UnitTest TRX is "Passed", including "Request_OnAnAutoAdvancingHost_AdvancesFakeTimeWhileInFlight_SoTheDeadlineFires"

    @service:designer-host @gate
    Scenario: An in-flight request on an auto-advancing host reaches its fake deadline
        Given the "host.start" step of "sec-024-request-resource-exhaustion-protection" in "18-security.yml" with "mode: testServer" and services "timeProvider: fake" and "autoAdvanceMs: 100"
        And its "host.request" step that posts "/api/v1/eval" with the query "count([1 | some i in numbers.range(1, 10000); some j in numbers.range(1, 10000)])", "timeoutMs: 100" and "timeoutSec: 10"
        And an AcceptanceRun with case "h4-fake-deadline" begun through "case.begin"
        When "host.start" runs that step in this process
        And "host.request" runs that step in this process within its "timeoutSec" of wall time
        Then the capture has status 408 and a body containing "eval_cancel_error"
        And the host's fake clock moved forward by at least 100 ms while the request was in flight
        When "host.start" runs again with services "timeProvider: fake" only, after "host.stop"
        And "host.request" runs the same request with "cancelAfterMs: 300"
        Then that capture is cancelled, because fake time that never moves never fires the deadline
        And "case.end" reports no leaks
        When the gate runs the acceptance projects on this leg
        Then every expanded test of "SEC-024" in the acceptance TRX is "Passed"

    @in-process @gate
    Scenario: H4 telemetry, concurrency and store cases pass
        Given the active "stage-h4" cases that use "telemetry.listen, telemetry.collect, engine.evalMany, store.create, store.transact, store.contend"
        When the gate runs the acceptance projects on this leg
        Then the acceptance TRX holds at least one test for each of those cases and every one of them is "Passed"
        And every "TelemetryDriverTests, EvalManyTests, StoreDriverTests" test in the UnitTest TRX is "Passed"

    @service:repo-tree @gate
    Scenario: Provider closure holds on the H4 candidate
        Given the checkout's HEAD commit
        And the checked-out "tests/bdd/stages.yaml" has "stage-h4" closed with a closedIn matching "^pr-[0-9]+$" and owes 42
        And "stage-h4" provides "host.start, host.request, host.lsp, host.stop, httpstub.start, httpstub.requests, httpstub.update"
        When the gate runs the acceptance projects on this leg
        Then every "AcceptanceGuardTests" test in the UnitTest TRX is "Passed", including "EveryGuardRule_HoldsOverTheCommittedTree"
        And the guard's HC-26 rule over the checked-out suites and ledger reports 0 violations
        And active "stage-h4" cases reach "host.start, host.request, host.stop, host.lsp", each provided by "stage-h4"
        And with "stage-h4" reopened in memory the HC-26 rule reports each active "stage-h4" case's "host.start" as provided by a stage that is not closed

    # H5 joins the active set in Stage 6.9 and H6 in Stage 7.4 (D-19); H5's ci-only and off-gate cases stay off the gate, so ledgerCases is below the owes.
    @service:vstest-trx @gate
    Scenario: Gate executed exactly the active set after H4
        Given the checked-out "tests/bdd/stages.yaml" has "stage-h1, stage-h2, stage-h3, stage-h4" closed with a closedIn matching "^pr-[0-9]+$"
        And every case tagged "active" carries one of "stage-h1, stage-h2, stage-h3, stage-h4, stage-h5, stage-h6"
        When the gate runs the acceptance projects on this leg
        And "scripts/verify-acceptance-run.ps1" verifies the gate's results directory
        Then the verifier exits 0 with no violation
        And the verifier's "ledgerCases" equals the number of "gate"-tagged "stage-h1, stage-h2, stage-h3, stage-h4, stage-h5, stage-h6" cases, at most the "stage-h1, stage-h2, stage-h3, stage-h4, stage-h5, stage-h6" owes
        And the verifier's "missing", "unexpected", "duplicates" and "failed" lists are all empty
        And every test in the acceptance TRX belongs to an "active" case of "stage-h1, stage-h2, stage-h3, stage-h4, stage-h5, stage-h6"

    @service:repo-tree @gate
    Scenario: H4's five HC-23 moves reach their product stages
        Given the checked-out "tests/bdd/stages.yaml" and suites
        When the built "suiterun ledger check" runs over the checkout
        And the gate runs the acceptance projects on this leg
        Then it exits 0 and prints "0 error(s)"
        And every "LedgerTests" test in the UnitTest TRX is "Passed", including "SplitLedgerTotals_MatchStagesYaml"
        And "stage-h4" is closed with a closedIn matching "^pr-[0-9]+$" and owes 42
        And these cases carry their product stage and "pending" and not "stage-h4":
            | case                                                       | suite                           | stage       | catalog |
            | obs-008-policy-evaluation-timing                           | 24-observability.yml            | stage-pg-17 | OBS-008 |
            | eva-030-deterministic-results-for-deterministic-policies   | 05-policy-evaluation-engine.yml | stage-pg-18 | EVA-030 |
            | cpt-018-utf-8-and-unicode-interoperability                 | 25-compatibility.yml            | stage-pg-18 | CPT-018 |
            | dep-016-upgrade-policy-independently-of-opa                | 26-deployment-lifecycle.yml     | stage-pg-18 | DEP-016 |
            | plg-017-custom-built-in-cancellation                       | 29-extensibility-and-plugins.yml | stage-pg-20 | PLG-017 |
        And each of "stage-h4, stage-pg-17, stage-pg-18, stage-pg-20" owes the number of cases tagged with it
        # The cap is 22, not 20: D-49 (b) answer A allows moves 21 and 22 (AUTH-013, AUTH-014) only.
        And the HC-23 move table of "docs/test-scenarios/implementation.md" has 22 rows, at most 22, and lists each of those moves from "H4"
        And no suiterun run changed a file under "tests/bdd"
