@story-harness:IMPLEMENT-E2E-USING- @phase-story-close-out @stage-closing-pr-number-correction @setup-compose @e2e
Feature: story_close_out_closing_pr_number_correction
    Closing PR Number Correction, Stage 8.2 of Phase "Story Close-Out" (story harness:IMPLEMENT-E2E-USING-, D-51, D-54).
    The recovery candidate is the first-parent commit of this checkout that wrote "closedIn: pr-183" to
    tests/bdd/stages.yaml; its subject names its pull request, whose head is "refs/pull/<n>/head". The ledger round trip
    of D-51 (b) corrected stage-h2's pr-173 to pr-183 and stage-h5's pr-208 to pr-211 and changed nothing else.
    Gate provisioning: no docker, no gh token and no network for the repo-tree scenarios when the pull request's head
    is in the clone (the workflows fetch "refs/pull/<n>/head" read-only after a fetch-depth 0 checkout; elsewhere a
    step fetches that one ref read-only when the head object is absent). Ledgers and suites at other commits are read
    with "git show" and parsed with the built OpaNet.Acceptance ledger (service:repo-tree). The built suiterun and the
    built OpaNet.Acceptance.UnitTest run as child processes, "--no-build" in this configuration, with their results in
    a TempDirFixture. The recovery head's completed pull_request run of build.yml is replayed offline from the records
    under tests/e2e/story-close-out/evidence/closing-pr-number-correction, written after that run completed by
    verify-gate-legs.ps1 -RecordDirectory (gate-legs) and from "gh run view" and "gh run download" of the same run
    (acceptance-process, with a SHA-256 manifest); the replays run verify-gate-legs.ps1 -FromRecord and
    verify-acceptance-run.ps1 -Selection ci-only, and need no gh (service:vstest-trx, service:opanet-tool). The D-54
    scenario reads the stage worktree's .forge files (service:vstest-trx); a hosted leg, which has no .forge folder,
    reports it Inconclusive, never Passed (D-54 (d)). Inside the recorded full run, whose TRX vstest writes only when the
    run ends, it checks the recorded start and the draft and leaves the TRX reads to the post-run read; anywhere else a
    missing file fails the scenario. Nothing else skips.

    @service:repo-tree @gate
    Scenario: Corrected identities retain the original authorized closures
        Given the recovery candidate, the first-parent commit of this checkout that wrote "closedIn: pr-183" to "tests/bdd/stages.yaml"
        When its ledger is read and its "tests/bdd/stages.yaml" and "tests/bdd/suites" are diffed against its first parent, origin/main before it
        Then the checkout's ledger has these stages closed under these closedIn values, each naming the pull request whose first-parent merge commit wrote the stage's closedIn line before the candidate
            | stage    | closedIn | writer  |
            | stage-h0 | pr-103   | ae4dce4 |
            | stage-h1 | pr-118   | c938e64 |
            | stage-h2 | pr-183   | e700089 |
            | stage-h3 | pr-175   | b06228c |
            | stage-h4 | pr-206   | 5b8a978 |
            | stage-h5 | pr-211   | 8d52603 |
            | stage-h6 | pr-214   | a7c8236 |
        And the diff changes exactly two lines, "stage-h2" from "closedIn: pr-173" to "closedIn: pr-183" and "stage-h5" from "closedIn: pr-208" to "closedIn: pr-211"
        And the diff changes no file under "tests/bdd/suites"

    @service:repo-tree @gate
    Scenario: The correction preserves ownership and provider closure
        Given the candidate's "tests/bdd/stages.yaml" and "tests/bdd/suites", and the acceptance assemblies built from this checkout
        When the built "suiterun ledger check" runs
        And the built "suiterun ledger report --stage <stage>" runs for each of "stage-h1, stage-h2, stage-h3, stage-h4, stage-h5, stage-h6"
        And the built "OpaNet.Acceptance.UnitTest" runs filtered to "AcceptanceGuardTests"
        Then ledger check exits 0 and reports "0 error(s)"
        And every "AcceptanceGuardTests" result is "Passed", "EveryGuardRule_HoldsOverTheCommittedTree" among them
        And the 183 cases tagged with a harness stage are all "active": 181 carry "gate" and exactly "CPT-001, DEP-009" carry "ci-only"
        And each of the 22 cases of the HC-23 move table in "docs/test-scenarios/implementation.md" is "pending" in its product stage, which is not closed, and no case of it is "active" in its old harness stage
        And the harness stages still owe, each the number of cases tagged with it
            | stage    | owes |
            | stage-h0 | 0    |
            | stage-h1 | 30   |
            | stage-h2 | 54   |
            | stage-h3 | 36   |
            | stage-h4 | 42   |
            | stage-h5 | 13   |
            | stage-h6 | 8    |
        And each ledger report prints "no violations", and GuardRules.ActiveProvidersClosed over the checkout reports none
        And no run changed a file under "tests/bdd"

    @service:repo-tree @gate
    Scenario: No correction iteration publishes a reversal-only state
        Given the correction candidate's first-parent commits not already in origin/main: those of its pull request's head not reachable from the candidate's first parent, and the candidate itself
        When "tests/bdd/stages.yaml" and every "tests/bdd/suites/*.yml" at each of those commits are parsed with the built ledger
        Then every one keeps "stage-h0" to "stage-h6" closed, each with a "pr-<n>" closedIn
        And every one has all 183 owed cases "active", and no case tagged with a harness stage "pending"
        And the pull request head's tree is the candidate's tree
        And the candidate's diff against its first parent has no "stage-h0" line and no "status:" line

    @service:vstest-trx @gate
    Scenario: The full local E2E run is one run, then the two readers alone
        Given ".forge/e2e-full/recorded-start.txt", ".forge/e2e-full/e2e-full.trx", ".forge/trx/e2e-post/e2e-post.trx" and ".forge/pr-description.md" in the stage worktree
        When they are read after the stage agent's D-54 runs
        Then the full-run TRX's "TestRun/Times/@start" is at or after the recorded time
        And the full-run TRX has no result named "No gate scenario of the E2E suite is left unbound" or "No gating scenario replays a record of a run that contains it", and every other result is "Passed"
        And the post TRX's "TestRun/Times/@start" is at or after the full-run TRX's "TestRun/Times/@finish"
        And the post TRX holds exactly the two results "No gate scenario of the E2E suite is left unbound" and "No gating scenario replays a record of a run that contains it", both "Passed"
        And the draft names both D-54 commands and no seed run

    @service:vstest-trx @gate
    Scenario: All recovery E2E legs pass without cancellation
        Given the record "tests/e2e/story-close-out/evidence/closing-pr-number-correction/gate-legs" of the recovery head's completed "pull_request" run of "build.yml"
        And the recorded head's tree is the recovery candidate's tree
        When "scripts/verify-gate-legs.ps1" replays it with "-FromRecord", requiring "The environment read check waits in PG-13,The PG-13 owed count in the H3 feature matches the ledger again,Provider closure holds on the H5 candidate"
        Then it exits 0 and reports "verified"
        And the recorded run lists each of the four "e2e" jobs once, "completed" and "success", and no "e2e" or "build-and-test" job "cancelled"
        And each of the four "e2e-results" TRX of "OpaNet.E2E.Tests.dll" has no red result and these scenarios "Passed"
            | scenario                                                        |
            | The environment read check waits in PG-13                       |
            | The PG-13 owed count in the H3 feature matches the ledger again |
            | Provider closure holds on the H5 candidate                      |

    @service:opanet-tool @gate
    Scenario: Both process legs verify the real ci-only cases on the recovery head
        Given the record "tests/e2e/story-close-out/evidence/closing-pr-number-correction/acceptance-process" of the same completed run, whose files match its manifest's SHA-256
        When its "acceptance-process" jobs and each OS's "TestResults/ci-only" files are read
        And "scripts/verify-acceptance-run.ps1 -Selection ci-only" runs over each OS's files with the recorded head SHA
        Then the record names the gate-legs record's run id and head SHA, with event "pull_request"
        And it lists exactly "acceptance-process (ubuntu-latest), acceptance-process (windows-latest)", each "completed" and "success"
        And on each OS the verifier exits 0 with "notExecuted" 0 and "failed" empty
        And on each OS "CPT-001" and "DEP-009" each have a result in the "OpaNet.Acceptance.MsTest" TRX, every one "Passed"
