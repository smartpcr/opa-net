@story-harness:IMPLEMENT-E2E-USING- @phase-corpus-and-golden-actions-h2 @stage-h2-gate-recovery @setup-compose @e2e
Feature: corpus_and_golden_actions_h2_h2_gate_recovery
    H2 Gate Recovery, Stage 3.6 of Phase "Corpus and Golden Actions H2" (story harness:IMPLEMENT-E2E-USING-, tech-spec
    section 9, D-14, D-35 (b)). `suiterun ledger apply --reopen <stage-id>` is the inverse of `--activate`: it returns a
    closed stage's cases to pending and sets the stage open with closedIn null, and refuses, writing nothing, while
    another closed stage needs the stage or has an active case using an action the stage provides. A recovery PR
    reopens and closes the stage again under its own closedIn, so its net ledger diff is that one closedIn line.
    Gate provisioning: no docker, no opa binary and no gh token. The ledger scenarios run the built suiterun (from
    OpaNet.Acceptance.Cli's output folder) as a child process with --repo over a TempDirFixture repository (under
    OPANET_E2E_FS_ROOT when set, else the OS temp directory; service:local-fs): a synthetic ledger shaped like the
    LedgerActivationTests fixture, or tests/bdd/stages.yaml and tests/bdd/suites/*.yml read with git show from #167's
    immutable merge f7f1c426c03b6f77e1edf5a7fb140e8d5b629bda (fetch-depth: 0). They never read the checkout's
    stages.yaml or a PR number. The gate scenario replays, on this runner's OS and configuration, the Restore
    dependencies, Build, Test, Verify acceptance run identity and Check the acceptance TRX files steps of build.yml's
    build-and-test job, then the Test E2E suite step of its e2e job narrowed to the PG-13 scenario, each read from the
    workflow at HEAD and run in a detached git worktree of HEAD inside a TempDirFixture, the TestResults folders in that
    fixture (service:vstest-trx). The e2e workflow runs every scenario on all four legs (ubuntu-latest and
    windows-latest, Debug and Release). Nothing skips.

    @service:local-fs @gate
    Scenario: A closed stage reopens and closes again through the ledger
        Given a temp repository where "stage-h1" is closed with closedIn "pr-9" and owes the 2 active cases "STO-001, STO-002", and no other stage is closed
        When the built "suiterun ledger apply --reopen stage-h1" runs in the temp repository
        Then it exits 0 and prints "ledger apply --reopen stage-h1: 2 case(s) returned to pending, stage reopened"
        And the cases "STO-001, STO-002" are "pending" and "stage-h1" is "open" with closedIn "null"
        And the built "suiterun ledger check" exits 0 in the temp repository
        When the built "suiterun ledger apply --activate stage-h1 --closed-in pr-10" runs in the temp repository
        Then it exits 0 and prints "ledger apply --activate stage-h1: 2 case(s) activated, stage closed in pr-10"
        And the cases "STO-001, STO-002" are "active" and "stage-h1" is "closed" with closedIn "pr-10"
        And the temp repository's files equal its starting files except one line, "    closedIn: pr-9 # set by apply --activate" now "    closedIn: pr-10 # set by apply --activate"

    @service:local-fs @gate
    Scenario: Reopening refuses to leave a dependent stage closed
        Given a temp repository where "stage-h1" and "stage-h2" are closed and "stage-h2" needs "stage-h1"
        And a second temp repository where "stage-h1" and "stage-h4" are closed and "stage-h4"'s active case "STO-005" uses "engine.eval", which "stage-h1" provides
        And the built "suiterun ledger check" exits 0 in each temp repository
        When the built "suiterun ledger apply --reopen stage-h1" runs in each temp repository
        Then it exits 1 in each and prints "ledger apply --reopen stage-h1: 1 dependent edge(s); nothing written"
        And the first names "stage-h2 is closed and needs stage-h1 (needs edge)" and no provider edge
        And the second names "stage-h4 is closed and its active case STO-005 (02-b/sto-005-host) uses 'engine.eval', which stage-h1 provides (provider edge)" and no needs edge
        And no file of either temp repository changed

    @service:local-fs @gate
    Scenario: H2's recovery round trip on #167's merged ledger leaves the active set unchanged
        Given a temp repository seeded with "tests/bdd/stages.yaml" and "tests/bdd/suites/*.yml" by git show from "f7f1c426c03b6f77e1edf5a7fb140e8d5b629bda"
        And its "stage-h2" is "closed" with closedIn "pr-167" and owes 54, the number of cases carrying "stage-h2" and "active"
        When the built "suiterun ledger apply --reopen stage-h2" runs in the temp repository
        Then it exits 0 and prints "ledger apply --reopen stage-h2: 54 case(s) returned to pending, stage reopened"
        And its output names no "needs edge" and no "provider edge"
        And it returned exactly the 54 seeded "stage-h2" cases to "pending" and "stage-h2" is "open" with closedIn "null"
        And the built "suiterun ledger check" exits 0 in the temp repository
        When the built "suiterun ledger apply --activate stage-h2 --closed-in pr-900" runs in the temp repository
        Then it exits 0 and prints "ledger apply --activate stage-h2: 54 case(s) activated, stage closed in pr-900"
        And it activated exactly the cases the reopen returned
        And the cases carrying "stage-h2" and "active" are the 54 seeded ones and "stage-h2" is "closed" with closedIn "pr-900"
        And the temp repository's files equal its starting files except one line, "    closedIn: pr-167" now "    closedIn: pr-900"

    @service:vstest-trx @gate
    Scenario: The gate and the E2E legs are green again
        Given this stage's PR head is the checkout's HEAD
        And the "build-and-test" and "e2e" jobs of ".github/workflows/build.yml" run on "ubuntu-latest, windows-latest" in "Debug, Release" and neither sets continue-on-error
        And the e2e workflow ".github/workflows/e2e-corpus-and-golden-actions-h2.yml" runs this scenario on "ubuntu-latest, windows-latest" in "Debug, Release"
        When the "build-and-test" job of ".github/workflows/build.yml" replays its "Restore dependencies", "Build", "Test", "Verify acceptance run identity" and "Check the acceptance TRX files" steps on this leg
        And the "e2e" job replays its "Test E2E suite" step on this leg for the scenario "The environment read check waits in PG-13" of "cli-and-bundle-drivers.feature"
        Then every replayed step concluded "success", none cancelled
        And the "Check the acceptance TRX files" step printed "Acceptance TRX checks passed."
        And the "OpaNet.E2E.Tests" TRX of the "e2e" step has "The environment read check waits in PG-13" "Passed" and no other result
