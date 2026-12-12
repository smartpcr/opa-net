@story-harness:IMPLEMENT-E2E-USING- @phase-corpus-and-golden-actions-h2 @stage-h2-gate-recovery @setup-compose @e2e
Feature: corpus_and_golden_actions_h2_h2_gate_recovery
    H2 Gate Recovery, Stage 3.6 of Phase "Corpus and Golden Actions H2" (story harness:IMPLEMENT-E2E-USING-, tech-spec
    section 9, D-14, D-35 (b)). `suiterun ledger apply --reopen <stage-id>` is the inverse of `--activate`: it returns a
    closed stage's cases to pending and sets the stage open with closedIn null, and refuses, writing nothing, while
    another closed stage needs the stage or has an active case using an action the stage provides. A recovery PR
    reopens and closes the stage again under its own closedIn, so its net ledger diff is that one closedIn line.
    Gate provisioning: no docker, no opa binary, no gh token and no network. The ledger scenarios run the built suiterun (from
    OpaNet.Acceptance.Cli's output folder) as a child process with --repo over a TempDirFixture repository (under
    OPANET_E2E_FS_ROOT when set, else the OS temp directory; service:local-fs): a synthetic ledger shaped like the
    LedgerActivationTests fixture, or tests/bdd/stages.yaml and tests/bdd/suites/*.yml read with git show from #167's
    immutable merge f7f1c426c03b6f77e1edf5a7fb140e8d5b629bda (fetch-depth: 0). They never read the checkout's
    stages.yaml or a PR number. The gate scenario replays, on this runner's OS and configuration, the Restore
    dependencies, Build, Test, Verify acceptance run identity and Check the acceptance TRX files steps of build.yml's
    build-and-test job, then the Test E2E suite step of its e2e job narrowed to the PG-13 scenario, each read from the
    workflow at HEAD and run in a detached git worktree of HEAD inside a TempDirFixture, the TestResults folders in that
    fixture (service:vstest-trx). The replay restores offline: a NuGet.config whose one source is the global packages
    folder, passed as -p:RestoreConfigFile to the restore and the build (so the product bridge's inner restore reads
    it too), NuGet audit off, checked in every project.assets.json it writes. The eight job conclusions and each e2e
    leg's TRX are checked after the run by scripts/verify-gate-legs.ps1 (the phase workflow's gate-legs job runs it on
    each completed pull_request run of build.yml). It reads the run with gh and never waits for it; its checks run here
    through a gh shim over green and red runs built from the replay's TRX. Once the run of the PR head is green,
    verify-gate-legs.ps1 -RecordDirectory commits its record (gh's run and pull request views as printed, the four e2e
    TRX gzipped, a manifest of SHA-256s) under tests/e2e/corpus-and-golden-actions-h2/evidence/h2-gate-recovery, and this
    scenario replays that record offline with -FromRecord, bound to the PR head that suiterun's HeadSha resolves (D-12).
    A missing, altered or unbound record fails the scenario; only build.yml's own run on a head without one, the run
    being recorded, checks its own leg and leaves the eight to the gate-legs job. The e2e
    workflow runs every scenario on all four legs (ubuntu-latest and windows-latest, Debug and Release). Nothing skips.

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
        Given this stage's PR head, resolved by suiterun's "HeadSha.FromProcess" (never a pull_request run's merge commit), and the checkout's HEAD the replay builds
        And the "build-and-test" and "e2e" jobs of ".github/workflows/build.yml" run on "ubuntu-latest, windows-latest" in "Debug, Release" and neither sets continue-on-error
        And the e2e workflow ".github/workflows/e2e-corpus-and-golden-actions-h2.yml" runs this scenario on "ubuntu-latest, windows-latest" in "Debug, Release"
        And its "gate-legs" job runs "scripts/verify-gate-legs.ps1" on the head of each completed pull_request run of build.yml, requiring "The environment read check waits in PG-13"
        And a cached-only NuGet configuration whose one enabled source is this host's global packages folder, with no audit source
        When the "build-and-test" job of ".github/workflows/build.yml" replays its "Restore dependencies", "Build", "Test", "Verify acceptance run identity" and "Check the acceptance TRX files" steps on this leg, restoring and building with "-p:RestoreConfigFile" set to that configuration, "-p:NuGetAudit=false" and "-p:DisableImplicitLibraryPacksFolder=true"
        And the "e2e" job replays its "Test E2E suite" step on this leg for the scenario "The environment read check waits in PG-13" of "cli-and-bundle-drivers.feature"
        Then every replayed step concluded "success", none cancelled
        And every project.assets.json of the replay, the product bridge's included, lists the global packages folder as its only source, read from that configuration alone, with enableAudit "false"
        And the "Check the acceptance TRX files" step printed "Acceptance TRX checks passed."
        And the "OpaNet.E2E.Tests" TRX of the "e2e" step has "The environment read check waits in PG-13" "Passed" and no other result
        When the post-run verifier "scripts/verify-gate-legs.ps1" requiring "The environment read check waits in PG-13" reads each build.yml run below on this head through a "gh" shim, every e2e TRX a copy of the replay's
            | run                                         | arguments    | exit | prints                                                                                         |
            | eight green legs                            |              | 0    | verify-gate-legs: verified                                                                     |
            | e2e (windows-latest, Release) cancelled     |              | 1    | job 'e2e (windows-latest, Release)' is 'completed' and concluded 'cancelled'                   |
            | build-and-test (ubuntu-latest, Debug) failed |              | 1    | job 'build-and-test (ubuntu-latest, Debug)' is 'completed' and concluded 'failure'             |
            | e2e (ubuntu-latest, Release) missing        |              | 1    | job 'e2e (ubuntu-latest, Release)' appears 0 time(s), expected once                            |
            | another e2e scenario failed                 |              | 1    | e2e-results-ubuntu-latest-Release: 'Another scenario' is Failed                                |
            | an e2e TRX counts a failure                 |              | 1    | has failed '1', expected 0                                                                     |
            | the PG-13 scenario missing                  |              | 1    | 0 result(s) for 'The environment read check waits in PG-13', expected 1                        |
            | an e2e artifact not uploaded                |              | 1    | e2e-results-windows-latest-Debug: expected one OpaNet.E2E.Tests.dll TRX, found 0               |
            | a run on another head                       | -RunId 1001  | 1    | is on headSha 'f7f1c426c03b6f77e1edf5a7fb140e8d5b629bda', expected                             |
            | a push run on this head                     | -RunId 1001  | 1    | was triggered by 'push', expected 'pull_request'                                               |
            | a run in progress                           |              | 2    | is 'in_progress'; not waited for                                                               |
            | no run yet                                  |              | 2    | no pull_request run of build.yml on                                                            |
        Then each run exits as listed, printing its line as its only finding, and the shim saw no "run watch" call
        When the verifier records the green shimmed run of its pull request with "-RecordDirectory", then replays each record below with "-FromRecord" through a gh that only logs
            | record                         | exit | prints                                                                        |
            | as recorded                    | 0    | verified                                                                      |
            | a recorded e2e TRX altered     | 1    | record file 'e2e-results-windows-latest-Debug.trx.gz' has SHA-256             |
            | the recorded run view altered  | 1    | record file 'run-view.json' has SHA-256                                       |
            | a record of another head       | 1    | record manifest headSha is 'f7f1c426c03b6f77e1edf5a7fb140e8d5b629bda'         |
            | no record                      | 1    | manifest.json is missing                                                      |
        Then each replay exits as listed, printing its line as its only finding, and no replay called gh
        When the verifier replays this stage's committed record "tests/e2e/corpus-and-golden-actions-h2/evidence/h2-gate-recovery" with "-FromRecord" through a gh that only logs, on the head its manifest names
        Then the record's head is this PR head, or an ancestor of it whose later commits change only the record, or the record was last changed by the squash commit of the pull request it names; only build.yml's own run on a head with no such record, the run being recorded, has none
        And the replay exits 0 "verified" naming the eight legs and four e2e TRX with that scenario "Passed", and called no gh
