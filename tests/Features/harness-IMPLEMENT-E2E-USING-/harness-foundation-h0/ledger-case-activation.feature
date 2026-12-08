@story-harness:IMPLEMENT-E2E-USING- @phase-harness-foundation-h0 @stage-ledger-case-activation @setup-compose @e2e
Feature: harness_foundation_h0_ledger_case_activation
    Ledger Case Activation, Stage 1.8 of Phase "Harness Foundation H0" (story harness:IMPLEMENT-E2E-USING-).
    `suiterun ledger apply --activate <stage-id> --closed-in pr-<number>` is the only way a closing candidate flips its
    stage's cases from `pending` to `active`. It runs the HC-26 preflight of the stage (assumed closed), then in memory
    `LedgerRules.Activate` over every suite and `StageLedger.WithClosed` over `stages.yaml`, then `ledger check` of the
    result, and only then writes what changed (`--dry-run` writes nothing). A refusal at any step exits 1 with nothing
    written; a malformed command line exits 2. A rerun with the same `--closed-in` is allowed, a different one is refused.
    Gate provisioning: no docker and no service. The built OpaNet.Acceptance binding (its Ledger types and
    LedgerCommand.Run, the code behind `suiterun ledger`) is loaded from OpaNet.Acceptance.MsTest's output folder in a
    separate AssemblyLoadContext. The in-process scenarios use in-memory strings. The command scenarios write a minimal
    synthetic repository (tests/bdd/stages.yaml and two suites) to a TempDirFixture in the OS temp dir and call
    LedgerCommand.Run with an injected implemented-action set, so none depends on the handlers the checkout implements.
    The minimal repository: stage-h0 closed in pr-1; stage-h1 (engine.eval), stage-h2 (conformance.run) and stage-h4
    (host.start) open. Suite 01-a holds two stage-h1 cases using engine.eval (one with a wrapped tags sequence), one
    stage-h2 case and one Out case; suite 02-b holds one stage-h4 case using host.start. Every case is `pending`.

    @in-process @gate
    Scenario: Activation flips only the stage's switch tags
        Given the in-memory activation suite with CRLF line ends, comments and a wrapped tags flow sequence:
            | case           | vote  | stage    | switch  |
            | sto-001-first  | cover | stage-h1 | pending |
            | sto-002-second | cover | stage-h1 | pending |
            | sto-003-third  | cover | stage-h2 | pending |
            | sto-004-fourth | out   |          | pending |
        When "LedgerRules.Activate" runs over the suite for "stage-h1"
        Then the activation reports no errors
        And the switch tags of the cases now read "active, active, pending, pending"
        And the output differs from the input only inside the tags spans of "sto-001-first, sto-002-second", where "pending" became "active"
        And the output keeps every CRLF line end and has no bare LF

    @in-process @gate
    Scenario: Activation is idempotent
        Given the output of "LedgerRules.Activate" for "stage-h1" over the in-memory activation suite
        When "LedgerRules.Activate" runs over that output for "stage-h1"
        Then the activation reports no errors
        And the text is byte-equal to its input

    @in-process @gate
    Scenario: Closing writes only the stage entry
        Given an in-memory stages.yaml with CRLF line ends where "stage-h1" is "open" with closedIn "null"
        When "WithClosed" closes "stage-h1" in "pr-123"
        Then the output differs from the input only in the "status" and "closedIn" values of "stage-h1", now "closed" and "pr-123"
        And the result parses with "stage-h1" closed in "pr-123" and every other stage as it was
        And on that result "WithClosed" of "stage-h1" in "pr-123" returns the text byte-equal
        And on that result "WithClosed" of "stage-h1" in "pr-124" throws InvalidOperationException naming "pr-123"
        And on that result "WithClosed" of "stage-h1" in "123" throws InvalidOperationException naming "pr-<number>"

    @service:local-fs @gate
    Scenario: Preflight violation refuses activation and writes nothing
        Given a TempDirFixture copy of the minimal repository
        And "stage-h1" is "open" in its stages.yaml
        And "stage-h4" owes a "pending" case whose steps use "host.start"
        And the injected implemented set is "engine.eval, conformance.run"
        When "ledger apply --activate stage-h4 --closed-in pr-7" runs over the repository
        Then it exits 1
        And its errors list exactly the HC-26 preflight violations of "stage-h4", naming "host.start"
        And its errors end with "ledger apply --activate stage-h4: 1 preflight violation(s); nothing written"
        And every file keeps its recorded SHA-256

    @service:local-fs @gate
    Scenario: Successful activation passes ledger check
        Given a TempDirFixture copy of the minimal repository
        And "stage-h0" is "closed" in its stages.yaml
        And the injected implemented set is "engine.eval"
        And the injected implemented set covers every action of the "stage-h1" cases
        When "ledger apply --activate stage-h1 --closed-in pr-9" runs over the repository
        Then it exits 0
        And its output lists every "pending" "stage-h1" case id as "activated"
        And its output ends with "ledger apply --activate stage-h1: 2 case(s) activated, stage closed in pr-9"
        And its stages.yaml shows "stage-h1" "closed" with closedIn "pr-9"
        And every "stage-h1" case of its suites is "active" and every other case is as it was
        And only the suite files holding "stage-h1" cases and stages.yaml changed
        When "ledger check" runs over the repository
        Then it exits 0

    @service:local-fs @gate
    Scenario Outline: Usage errors are rejected
        Given a TempDirFixture copy of the minimal repository
        And the injected implemented set is "engine.eval"
        When "<command>" runs over the repository
        Then it exits 2
        And its errors name "<problem>"
        And every file keeps its recorded SHA-256

        Examples:
            | case                 | command                                                        | problem              |
            | without --closed-in  | ledger apply --activate stage-h1                               | needs --closed-in    |
            | unknown stage        | ledger apply --activate stage-h99 --closed-in pr-9             | stage-h99            |
            | with a suite file    | ledger apply --activate stage-h1 --closed-in pr-9 {suite-file} | takes no suite files |

    @service:local-fs @gate
    Scenario: Rerun with the same closure is a no-op; a different closure is refused
        Given a TempDirFixture copy of the minimal repository
        And the injected implemented set is "engine.eval"
        And the injected implemented set covers every action of the "stage-h1" cases
        And "ledger apply --activate stage-h1 --closed-in pr-9" has run over the repository and exited 0
        And the SHA-256 of every file is recorded
        When "ledger apply --activate stage-h1 --closed-in pr-9" runs over the repository
        Then it exits 0
        And its output ends with "ledger apply --activate stage-h1: 0 case(s) activated, stage already closed in pr-9"
        And every file keeps its recorded SHA-256
        When "ledger apply --activate stage-h1 --closed-in pr-10" runs over the repository
        Then it exits 1
        And its errors name "pr-9"
        And every file keeps its recorded SHA-256

    @service:local-fs @gate
    Scenario: Dry run reports but writes nothing
        Given a TempDirFixture copy of the minimal repository
        And "stage-h0" is "closed" in its stages.yaml
        And "stage-h1" owes 2 "pending" cases whose steps use "engine.eval"
        And the injected implemented set is "engine.eval"
        When "ledger apply --activate stage-h1 --closed-in pr-3 --dry-run" runs over the repository
        Then it exits 0
        And its output lists every "pending" "stage-h1" case id as "would activate"
        And its output ends with "ledger apply --activate stage-h1: 2 case(s) activated, stage closed in pr-3 (dry run, nothing written)"
        And every file keeps its recorded SHA-256
        When the same command runs with the injected implemented set "conformance.run, host.start", which lacks "engine.eval"
        Then it exits 1
        And its errors list exactly the HC-26 preflight violations of "stage-h1", naming "engine.eval"
        And every file keeps its recorded SHA-256
