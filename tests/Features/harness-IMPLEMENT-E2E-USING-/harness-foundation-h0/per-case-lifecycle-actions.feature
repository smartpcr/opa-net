@story-harness:IMPLEMENT-E2E-USING- @phase-harness-foundation-h0 @stage-per-case-lifecycle-actions @setup-compose @e2e
Feature: harness_foundation_h0_per_case_lifecycle_actions
    Per Case Lifecycle Actions, Stage 1.2 of Phase "Harness Foundation H0" (story harness:IMPLEMENT-E2E-USING-).
    Every case runs in its own AcceptanceCase: case.begin opens it under a CaseKey(Suite, Case, ExamplesRow) and appends
    one line to the execution journal, and case.end disposes the case's ResourceStack in reverse order and fails the case
    when a resource leaks.
    Gate provisioning: no docker and no service. The built OpaNet.Acceptance binding and its Smartpcr.BddSuite 0.8.1
    runtime are loaded from OpaNet.Acceptance.MsTest's own output folder in a separate AssemblyLoadContext (this project
    keeps their YamlDotNet and JsonSchema.Net ranges out of its graph), and the real handlers, AcceptanceRun and
    SuiteSession run in-process. The failing step is a core.set step whose own assert fails (the core catalog has no
    core.assert action; a step's asserts are how a suite asserts). The cleanup scenario registers a TempDirFixture
    workspace on the begun case's ResourceStack and proves case.end deleted it after the failed step (assumption A-3).
    The journal scenario writes under a TempDirFixture and
    hands OPANET_ACCEPTANCE_JOURNAL to AcceptanceRun.Start through its environment function, so the process environment
    and the journal of an outer CI run are untouched.

    @in-process @gate @ES-1.04
    Scenario: case.end disposes resources in reverse order
        Given an AcceptanceCase begun by "case.begin" for case "reverse-order"
        And the fake resources "A, B, C" are registered on its resource stack in that order
        When "case.end" runs for case "reverse-order"
        Then the disposal log is "C, B, A"
        And the "case.end" capture is disposed 3 with leaks "[]"
        And AcceptanceRun.Cases is empty

    @in-process @gate @ES-1.05
    Scenario: case.end fails the case when a resource's DisposeAsync throws and still disposes the rest
        Given an AcceptanceCase begun by "case.begin" for case "failing-dispose"
        And the fake resources "A" are registered on its resource stack in that order
        And the fake resource "disk B" is registered and its DisposeAsync throws "detach failed"
        When "case.end" runs for case "failing-dispose"
        Then "case.end" throws ActionException.Failed whose message names "disk B (InvalidOperationException: detach failed)"
        And the failure's capture is disposed 1 with leaks "disk B"
        And the disposal log is "disk B, A"
        And AcceptanceRun.Cases is empty

    @in-process @gate @ES-1.05
    Scenario: case.end fails the case when a resource is still running
        Given an AcceptanceCase begun by "case.begin" for case "leaky"
        And the fake resources "A" are registered on its resource stack in that order
        And the fake background resource "server background" is registered and reports itself running after disposal
        When "case.end" runs for case "leaky"
        Then "case.end" throws ActionException.Failed whose message names "server background (still running after disposal)"
        And the failure's capture is disposed 1 with leaks "server background"
        And the disposal log is "server background, A"
        And AcceptanceRun.Cases is empty

    @service:local-fs @gate @ES-1.06
    Scenario: Cleanup still runs after a failing step
        Given an in-memory suite whose only case has a failing asserting step between the "case.begin" and "case.end" hooks
        And a SuiteSession opened over it with the opanet extension and a step observer
        When the case begins through the SuiteSession beforeEach hook
        And a TempDirFixture workspace "workspace" holding a file is registered on the begun case's resource stack
        And the case's steps and afterEach hook run through the SuiteSession
        Then AcceptanceRun.Cases held the case's key while its steps ran
        And the case is reported "failed" with a message containing "deliberate failure"
        And the temp workspace still existed when the failing step finished
        And the afterEach hook did not fail
        And the trace shows "case.end" "passed" in phase "after-each"
        And the trace has no "core.noop" step
        And the disposal log is "workspace"
        And the temp workspace no longer exists
        And AcceptanceRun.Cases is empty

    @in-process @gate @ES-1.07
    Scenario: Examples rows get separate case contexts
        Given an in-memory suite whose case "outline" has 3 examples rows and a SuiteSession opened over it
        When each row calls "case.begin" through the beforeEach hook
        Then AcceptanceRun.Cases holds 3 distinct CaseKeys for case "outline" with ExamplesRow "0, 1, 2"
        When "case.begin" runs a second time for examples row 1
        Then it throws ActionException.Failed whose message contains "has already begun"
        And AcceptanceRun.Cases still holds 3 cases
        When "case.end" runs for case "never-begun"
        Then "case.end" throws ActionException.Failed whose message names "no active case"
        And AcceptanceRun.Cases still holds 3 cases
        When each row calls "case.end" through the afterEach hook
        Then AcceptanceRun.Cases is empty

    @service:local-fs @gate @ES-1.16
    Scenario: Journal records one line per case.begin
        Given "OPANET_ACCEPTANCE_JOURNAL" points at "journal/acceptance-executed.jsonl" under a TempDirFixture
        And an AcceptanceRun started from that environment
        When case "first" and examples row 2 of case "outline [n=2]" begin concurrently through "case.begin"
        Then the journal file holds exactly 2 lines
        And every journal line is one complete JSON object with keys "suite, case, row"
        And the journal lines are "journal|first|null" and "journal|outline [n=2]|2"
