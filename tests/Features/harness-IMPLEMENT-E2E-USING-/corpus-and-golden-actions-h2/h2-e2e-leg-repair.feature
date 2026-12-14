@story-harness:IMPLEMENT-E2E-USING- @phase-corpus-and-golden-actions-h2 @stage-h2-e2e-leg-repair @setup-compose @e2e
Feature: corpus_and_golden_actions_h2_h2_e2e_leg_repair
    H2 E2E Leg Repair, Stage 3.7 of Phase "Corpus and Golden Actions H2" (story harness:IMPLEMENT-E2E-USING-, D-37 (c),
    D-39, D-41, D-45). A replay checkout is a ReplayWorktree that is added and removed with core.longpaths=true and is gone and
    unlisted after its removal; the runner's file commands (GITHUB_ENV, GITHUB_OUTPUT, GITHUB_PATH, GITHUB_STATE,
    GITHUB_STEP_SUMMARY) are isolated by AmbientRunnerFileCommands, in a child's environment and, through the E2E
    assembly's module initializer, in this test process, so no process the suite starts writes the runner's files; the
    gating scenarios no longer replay a record of a run that contains them; and the opt-in scan, the Pester table and the
    unknown-case fixture row match the branch.
    Gate provisioning: no docker, no opa binary, no gh token and no network. Temp repositories, sentinels and isolation
    directories are TempDirFixture folders under OPANET_E2E_FS_ROOT when set, else the OS temp directory
    (service:local-fs). The round trip seeds tests/bdd/stages.yaml and tests/bdd/suites/*.yml with git show from #170's
    immutable merge 77a003394a15218f48b777cb62bc03d0feee0c6f (fetch-depth: 0) and runs the built suiterun with --repo
    there. The repo-tree scenarios read the checkout, and the opt-in scan also reads ddfd7b7's tree with git. Nested runs
    of this project are narrow: --no-build in this configuration with -p:OpaNetRunE2E=true on the command line, a
    --filter and their own results folder. The full-run TRX (service:vstest-trx) is .forge/e2e-full/e2e-full.trx, written
    only by the stage's local full run (D-41 (e)), which keeps the previous file in place (D-45 (b)); no step starts a
    full run, and outcomes are read only from that file. The stage agent records the time just before its full run and,
    after it, requires the TRX's TestRun/Times/@start at or after that time and reads every result, this scenario's
    included. Inside the full run the file is still the previous full run's, which vstest overwrites when the run ends,
    so the in-suite binding reads that completed run and leaves its own result out of the every-result check. A hosted
    leg, which has no .forge folder, reports the scenario Inconclusive, never Passed; verify-gate-legs.ps1 checks that
    leg's own TRX after the run (D-13, D-38 (b)). Anywhere else a missing file fails the scenario. Nothing else skips.

    @service:local-fs @gate
    Scenario: A replay worktree on a long path is removed and unlisted
        Given a temp repository and a worktree added through ReplayWorktree whose checkout holds an untracked file at a path longer than 260 characters
        When ReplayWorktree removes it
        Then the call returns without error
        And the worktree directory no longer exists
        And "git worktree list --porcelain" does not list it

    @service:local-fs @gate
    Scenario: A child process writes runner file commands only to the isolated files
        Given a sentinel file holding one known line
        And a child "pwsh" start info whose environment has "GITHUB_ACTIONS" set to "true" and "GITHUB_ENV" naming the sentinel
        When AmbientRunnerFileCommands.Isolate is applied to that environment with a temp directory
        And the child appends "OPANET_PROBE=1" to "GITHUB_ENV" and to "GITHUB_OUTPUT"
        Then the child exits 0
        And the sentinel is byte-unchanged
        And the isolated "GITHUB_ENV" and "GITHUB_OUTPUT" files each hold "OPANET_PROBE=1"
        And all five of "GITHUB_ENV, GITHUB_OUTPUT, GITHUB_PATH, GITHUB_STATE, GITHUB_STEP_SUMMARY" name files in the temp directory

    @in-process @gate
    Scenario: The E2E assembly isolates file commands before any test runs
        Given the loaded "OpaNet.E2E.Tests" assembly
        When a test reads "GITHUB_ENV, GITHUB_OUTPUT, GITHUB_PATH, GITHUB_STATE, GITHUB_STEP_SUMMARY" from its own process environment
        Then each names a file in the per-process isolation directory under the OS temp dir

    @service:local-fs @gate
    Scenario: H2's re-closing round trip on #170's merged ledger leaves the active set unchanged
        Given a temp repository seeded with "tests/bdd/stages.yaml" and "tests/bdd/suites/*.yml" by git show from "77a003394a15218f48b777cb62bc03d0feee0c6f"
        And its "stage-h2" is "closed" with closedIn "pr-170" and owes 54, the number of cases carrying "stage-h2" and "active"
        When the built "suiterun ledger apply --reopen stage-h2" runs in the temp repository
        Then it exits 0, names no dependent stage and returns exactly the 54 "stage-h2" cases to pending
        When the built "suiterun ledger apply --activate stage-h2 --closed-in pr-901" runs in the temp repository
        Then it exits 0 and activates the same 54 cases
        And the final files equal the seeded files byte for byte except the "stage-h2" closedIn line, now "pr-901"

    @service:local-fs @gate
    Scenario: The suite's processes write nothing to the runner's GITHUB_ENV
        Given "OpaNet.E2E.Tests" built on this branch, and a child environment with neither "GITHUB_ACTIONS" nor "GITHUB_ENV" set
        And a sentinel file holding one known line
        When the no-build E2E run filtered to "FullyQualifiedName~Corpus_And_Golden_Actions_H2_H2_Case_Switch_OnFeature" runs with "GITHUB_ACTIONS" set to "true" and "GITHUB_ENV" naming the sentinel
        Then the run exits 0, every scenario it ran is "Passed"
        And the sentinel is byte-unchanged

    # D-45 (a): the count is 13, the 11 of ddfd7b7's tree (D-39 (b)),
    # tests/e2e/packed-tool-fuzz-and-repository-actions-h5/azure-pipeline.yml, added by #181 (9e88a8f), and
    # tests/e2e/story-close-out/azure-pipeline.yml, added by the Stage 8.2 E2E. A PR that adds or removes a dotnet test of
    # the E2E project under tests/e2e/ changes this count in the same PR.
    @service:repo-tree @gate
    Scenario: The opt-in scan accepts exactly the two Steps files that run the E2E project
        Given the committed files of this branch, which contains "ddfd7b7"
        When every "tests/e2e/" script and every "tests/Steps/" C# file is scanned for a "dotnet test" of the E2E project
        Then the scan finds 13 commands under "tests/e2e/" and exactly 1 child in each of "h1-case-switch-onSteps.cs, h2-gate-recoverySteps.cs"
        And the 13 are the 11 of "ddfd7b7"'s tree and these, each added by its commit:
            | file                                                                    | commands | added by    |
            | tests/e2e/packed-tool-fuzz-and-repository-actions-h5/azure-pipeline.yml | 1        | 9e88a8f     |
            | tests/e2e/story-close-out/azure-pipeline.yml                            | 1        | this branch |
        And each of them passes "-p:OpaNetRunE2E=true" with a "--filter"
        And no other Steps file has a hit
        And the scan started no child process other than "git"

    @service:local-fs @gate
    Scenario: The Pester scenario names the 13 tests the verifier's file runs
        Given "scripts/tests/verify-gate-legs.Tests.ps1" unchanged from "ddfd7b7" and the table of "The gate-legs verifier records and replays a push run and keeps its pull-request checks"
        When Pester 5 runs the file in a child pwsh
        Then it exits 0 and its 13 test names equal the table's 13 rows, each "Passed"

    @service:vstest-trx @gate
    Scenario: No gating scenario replays a record of a run that contains it
        Given this branch's "h2-gate-recovery.feature" and the full local E2E run's ".forge/e2e-full/e2e-full.trx"
        When they are read after that full run, whose TRX "TestRun/Times/@start" the stage agent checks is at or after the time it recorded just before the run
        Then the feature has no scenario "The recorded push run on Stage 3.7's merge commit has every leg green" and no step reading "tests/e2e/corpus-and-golden-actions-h2/evidence"
        And the TRX has no result named "The recorded push run on Stage 3.7's merge commit has every leg green"
        And counting each UnitTestResult outcome other than this scenario's own, every result is "Passed" except that these may each be "NotExecuted" with a message starting "Assert.Inconclusive failed. No matching step definition found for one or more steps."
            | scenario                                                        |
            | completion on broken file                                       |
            | M0 NotReadyTarget reports zero passing without failing the gate |
            | schema $ref                                                     |

    @service:repo-tree @gate
    Scenario: The unknown-case fixture row names an open stage read from the ledger
        Given this branch's "tests/bdd/stages.yaml", where "stage-h3" is "closed" with closedIn "pr-175"
        And the corrected "missing-goldens-and-vendored-testdataSteps.cs"
        When "A pending CLI golden cannot outlive its stage" runs in "OpaNet.E2E.Tests"
        Then it is "Passed"
        And the unknown-case row reports exactly one problem, "unknown-case.json: case 'par-999-no-such-case' is not a case name in tests/bdd/suites", and no "is closed" problem
        And the row's stage is the first stage of "tests/bdd/stages.yaml" that is not closed
        And the Steps file contains no fixture-row literal whose "stage" is "stage-h3"
