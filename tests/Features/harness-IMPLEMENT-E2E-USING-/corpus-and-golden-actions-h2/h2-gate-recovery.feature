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
    stages.yaml or a PR number. The local gate replay (D-37 (b)) clones the checked-out head into a TempDirFixture and
    replays, on this runner's OS and configuration, the Restore dependencies, Build, Test, Verify acceptance run identity
    and Check the acceptance TRX files steps of build.yml's build-and-test job, then the Test E2E suite step of its e2e job
    narrowed to the PG-13 scenario, each read from the clone's build.yml. The restore is offline: a NuGet.config whose one
    source is the global packages folder, passed as -p:RestoreConfigFile to the restore and the build (so the product
    bridge's inner restore reads it too), NuGet audit off, checked in every project.assets.json it writes. No step gets a
    GitHub token, and gh is a shim first on PATH that only logs, so the replay reads no hosted run. The eight job
    conclusions of a hosted run are proven by a record, not by this run waiting on itself (D-37 (d)): the stage owner
    records the completed build.yml push run on Stage 3.7's merge commit with scripts/verify-gate-legs.ps1 -Event push
    -RecordDirectory under tests/e2e/corpus-and-golden-actions-h2/evidence/h2-gate-recovery (gh's run view as printed, the
    four e2e TRX gzipped, a manifest of SHA-256s), and a scenario here replays it offline with -FromRecord on the commit
    it finds in the checked-out history (service:repo-tree). A missing or altered record, or a record of another commit
    or of a pull_request run, fails it; until Stage 3.7 merges and the record is committed it fails at its Given. The
    verifier's own record, replay and refusal checks run under Pester in scripts/tests/verify-gate-legs.Tests.ps1, as
    build.yml's Pester step runs them. Nothing skips.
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

    @service:local-fs @gate
    Scenario: The local gate replay and the PG-13 e2e step pass on the host leg
        Given a fresh clone of the checked-out head under the OS temp dir, with no gh token and "gh" first on PATH as a shim that only logs
        And a cached-only NuGet configuration whose one enabled source is this host's global packages folder, with no audit source
        When the "build-and-test" job of ".github/workflows/build.yml" replays its "Restore dependencies", "Build", "Test", "Verify acceptance run identity" and "Check the acceptance TRX files" steps on this leg, restoring and building with "-p:RestoreConfigFile" set to that configuration, "-p:NuGetAudit=false" and "-p:DisableImplicitLibraryPacksFolder=true"
        And the "e2e" job replays its "Test E2E suite" step on this leg for the scenario "The environment read check waits in PG-13" of "cli-and-bundle-drivers.feature"
        Then every replayed step concluded "success", none cancelled
        And every project.assets.json of the replay, the product bridge's included, lists the global packages folder as its only source, read from that configuration alone, with enableAudit "false"
        And the "Check the acceptance TRX files" step printed "Acceptance TRX checks passed."
        And the "OpaNet.E2E.Tests" TRX of the "e2e" step has "The environment read check waits in PG-13" "Passed", no other result and notExecuted 0
        And no replayed step had a gh token or a NuGet source credential, and the "gh" shim logged no call

    @service:repo-tree @gate
    Scenario: The recorded push run on Stage 3.7's merge commit has every leg green
        Given the "build-and-test" and "e2e" jobs of ".github/workflows/build.yml" run on "ubuntu-latest, windows-latest" in "Debug, Release" and neither sets continue-on-error
        And Stage 3.7's merge commit, the newest first-parent commit of the checked-out HEAD that removes "closedIn: pr-170" from "tests/bdd/stages.yaml"
        And the record "tests/e2e/corpus-and-golden-actions-h2/evidence/h2-gate-recovery" of the build.yml push run on that commit, with "gh" first on PATH as a shim that only logs
        When "scripts/verify-gate-legs.ps1" replays it with "-HeadSha" that commit, "-Event push" and "-FromRecord", requiring "The environment read check waits in PG-13" and "The PG-13 owed count in the H3 feature matches the ledger again"
        Then it exits 0 "verified" naming all four "build-and-test" legs and all four "e2e" legs "success", none cancelled, and each e2e TRX with both scenarios "Passed"
        And the record's manifest names event "push", headBranch "main" and that commit
        And the gh shim logged no call
        When each copy of the record below is replayed the same way
            | record                          | exit | prints                                                                                   |
            | a record file missing           | 1    | record file 'e2e-results-ubuntu-latest-Debug.trx.gz' is missing from the folder or the manifest |
            | a recorded e2e TRX altered      | 1    | record file 'e2e-results-windows-latest-Debug.trx.gz' has SHA-256                        |
            | the recorded run view altered   | 1    | record file 'run-view.json' has SHA-256                                                  |
            | a record of another commit      | 1    | record manifest headSha is 'f7f1c426c03b6f77e1edf5a7fb140e8d5b629bda'                    |
            | a record of a pull_request run  | 1    | record manifest event is 'pull_request', expected 'push'                                 |
        Then each copy exits as listed, printing its line as its only finding, and no copy called gh

    @service:local-fs @gate
    Scenario: The gate-legs verifier records and replays a push run and keeps its pull-request checks
        Given "scripts/tests/verify-gate-legs.Tests.ps1" with "gh" as a shim that replays canned run and pull-request JSON and TRX
        When Pester 5 runs it in a child pwsh
        Then it exits 0 with exactly these tests, each "Passed"
            | test                                                                                                              |
            | verify-gate-legs.ps1 -Event push / records a push run on main without -PullRequest and replays it offline with no gh call |
            | verify-gate-legs.ps1 -Event push / refuses a push run on another branch and writes nothing                         |
            | verify-gate-legs.ps1 -Event push / refuses a run on another headSha and writes nothing                             |
            | verify-gate-legs.ps1 -Event push / refuses a pull_request run passed as -Event push and writes nothing             |
            | verify-gate-legs.ps1 -Event push / refuses -PullRequest with -Event push and writes nothing                        |
            | verify-gate-legs.ps1 -Event push / refuses a push record replayed with -Event pull_request                         |
            | verify-gate-legs.ps1 -Event push / refuses a push record replayed for another commit                               |
            | verify-gate-legs.ps1 -Event push / refuses a record file whose SHA-256 differs from the manifest                    |
            | verify-gate-legs.ps1 -Event validation / rejects -Event Push at the parameter with no gh call and no record        |
            | verify-gate-legs.ps1 -Event validation / rejects -Event workflow_dispatch at the parameter with no gh call and no record |
            | verify-gate-legs.ps1 -Event pull_request / still requires -PullRequest with -RecordDirectory                       |
            | verify-gate-legs.ps1 -Event pull_request / still refuses a pull request whose head differs                         |
            | verify-gate-legs.ps1 -Event pull_request / still records and replays a valid pull request record                   |