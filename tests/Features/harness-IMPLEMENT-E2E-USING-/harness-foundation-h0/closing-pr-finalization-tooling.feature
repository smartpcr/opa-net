@story-harness:IMPLEMENT-E2E-USING- @phase-harness-foundation-h0 @stage-closing-pr-finalization-tooling @setup-compose @e2e
Feature: harness_foundation_h0_closing_pr_finalization_tooling
    Closing PR Finalization Tooling, Stage 1.9 of Phase "Harness Foundation H0" (story harness:IMPLEMENT-E2E-USING-).
    scripts/finalize-closing-pr.ps1 is the only tool for the D-13 and D-14 steps of a closing PR. -Phase PreMerge checks
    that every stage the PR closes carries closedIn: pr-<n> (D-14; -FixClosedIn rewrites only those closedIn lines and
    the PR body field, runs suiterun ledger check, commits, pushes and exits 3), then requires the four build-and-test
    legs of the pull_request run of build.yml on headRefOid to be green, each leg's acceptance-expected.json to carry
    headSha = headRefOid (D-12), and replaces the gate-evidence block of the PR body with headSha, gateRuns[],
    gateDurations[] (from the acceptance TRX TestRun/Times) and, over 600 seconds, a budgetOverrun line (HC-25).
    -Phase PostMerge records mergeCommit and mainGateRun in one PR comment. Exit codes: 0 done, 1 violation (nothing
    edited), 2 run not completed without -Wait, 3 closedIn corrected and pushed.
    Gate provisioning: no docker, no network and no GitHub login. Each scenario builds a fresh TempDirFixture in the OS
    temp directory holding gh, git and suiterun shims (PowerShell scripts put at the front of PATH for the child pwsh
    that runs the committed script); they log argv and replay canned PR JSON, run JSON, artifacts (manifest and TRX),
    the merge base and stages.yaml, and `gh pr edit` / `gh pr comment` store the body and update the canned PR, so a
    second run reads what the first one wrote. The -FixClosedIn scenario uses a real git repository and a bare origin
    in the same directory, with a git shim that logs argv and forwards to the real git. Each scenario then runs the
    matching committed Pester test of scripts/tests/finalize-closing-pr.Tests.ps1 (which builds its own files in
    TestDrive:). Nothing is skipped: a missing pwsh, git or Pester 5 fails.

    @service:local-fs @gate
    Scenario: Mismatched closedIn is refused
        Given a fresh finalize-closing-pr shim directory with "gh", "git" and "suiterun" shims first on PATH
        And the shimmed "gh pr view 97" returns an "OPEN" PR on head "hhh111" of branch "ws/stage-h0" into "main"
        And the shimmed "git merge-base origin/main hhh111" prints the merge base "mmm000"
        And the shimmed "git show" returns a stages.yaml where "stage-h0" is "open" with closedIn "null" at "mmm000"
        And the shimmed "git show" returns a stages.yaml where "stage-h0" is "closed" with closedIn "pr-96" at "hhh111"
        When finalize-closing-pr.ps1 runs with "-PullRequest 97 -Phase PreMerge"
        Then the run exits 1
        And the run's output names each of "stage 'stage-h0'; pr-96; pr-97"
        And the run's gh log has no "pr edit" call
        And the run's gh log has no "run list" call
        And the run's git log shows "show" of "hhh111:tests/bdd/stages.yaml" and "mmm000:tests/bdd/stages.yaml"
        When the committed Pester test "refuses a mismatched closedIn, naming the stage, the found value and pr-<n>, and edits nothing" of "scripts/tests/finalize-closing-pr.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped

    @service:local-fs @gate
    Scenario: FixClosedIn rewrites only the closing stage
        Given a fresh finalize-closing-pr shim directory with "gh" and "suiterun" shims and a logging "git" shim over the real git first on PATH
        And a git repository with a bare origin whose "main" holds a stages.yaml where "stage-h0" is "open" with closedIn "null"
        And its branch "ws/stage-h0" commits and pushes a stages.yaml where "stage-h0" is "closed" with closedIn "pr-96" while "stage-h1" stays "open" with closedIn "null"
        And the shimmed "gh pr view 97" returns an "OPEN" PR on that branch's head into "main" with the body:
            """
            ## Evidence

            stage: stage-h0
            closedIn: pr-96

            <!-- gate-evidence:begin -->pending-ci<!-- gate-evidence:end -->
            """
        When finalize-closing-pr.ps1 runs in the git repository with "-PullRequest 97 -Phase PreMerge -FixClosedIn"
        Then the run exits 3
        And stages.yaml differs from before only in the "stage-h0" "closedIn:" line, which now reads "pr-97"
        And "stage-h1" still reads closedIn "null"
        And the run passed 1 body to "gh pr edit", reading "closedIn: pr-97" and never "pr-96"
        And the run's suiterun log shows exactly "ledger check"
        And the run's git log shows a "commit" call and then a "push" call
        And the repository's last commit is "fix(stages): closedIn pr-97", is pushed to origin's "ws/stage-h0" and leaves a clean checkout
        And the run's gh log has no "run list" call
        When the committed Pester test "rewrites only the closing stage's closedIn line and the PR body, checks the ledger, commits, pushes and exits 3" of "scripts/tests/finalize-closing-pr.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped

    @service:local-fs @gate
    Scenario: Four green legs fill the gate-evidence block
        Given a fresh finalize-closing-pr shim directory with "gh", "git" and "suiterun" shims first on PATH
        And an "OPEN" PR 97 on head "hhh111" whose stages.yaml closes "stage-h0" with closedIn "pr-97"
        And the shimmed run metadata has a completed pull_request run on "hhh111" whose four "build-and-test" jobs concluded "success"
        And the shimmed artifacts carry manifests with headSha "hhh111" and acceptance TRX Times apart by:
            | os             | configuration | seconds |
            | ubuntu-latest  | Debug         | 240     |
            | ubuntu-latest  | Release       | 300     |
            | windows-latest | Debug         | 360     |
            | windows-latest | Release       | 420     |
        When finalize-closing-pr.ps1 runs with "-PullRequest 97 -Phase PreMerge"
        Then the run exits 0
        And the run passed 1 body to "gh pr edit"
        And the gate-evidence block of that body reads "headSha: hhh111"
        And the gate-evidence block lists 4 gateRuns URLs and 4 gateDurations entries, in this order:
            | os             | configuration | seconds |
            | ubuntu-latest  | Debug         | 240     |
            | ubuntu-latest  | Release       | 300     |
            | windows-latest | Debug         | 360     |
            | windows-latest | Release       | 420     |
        And the gate-evidence block has no "budgetOverrun" line
        And the body outside the gate-evidence block is unchanged
        When finalize-closing-pr.ps1 runs again with "-PullRequest 97 -Phase PreMerge"
        Then the run exits 0
        And the second run read the body written by the first through the gh shim
        And the body passed to "gh pr edit" by the second run is byte-identical to the first
        When the committed Pester test "fills the gate-evidence block from four green legs, and a rerun writes an identical body" of "scripts/tests/finalize-closing-pr.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped

    @service:local-fs @gate
    Scenario Outline: A red leg, a foreign manifest or an unfinished run edits nothing
        Given a fresh finalize-closing-pr shim directory with "gh", "git" and "suiterun" shims first on PATH
        And an "OPEN" PR 97 on head "hhh111" whose stages.yaml closes "stage-h0" with closedIn "pr-97"
        And the shimmed run metadata has a completed pull_request run on "hhh111" whose four "build-and-test" jobs concluded "success"
        And the shimmed artifacts carry manifests with headSha "hhh111" and acceptance TRX Times 240 to 420 seconds apart
        And the gate fault "<fault>"
        When finalize-closing-pr.ps1 runs with "-PullRequest 97 -Phase PreMerge"
        Then the run exits <exit>
        And the run's output names each of "<named>"
        And the run's gh log has no "pr edit" call
        When the committed Pester test "<pester>" of "scripts/tests/finalize-closing-pr.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped

        Examples:
            | case             | fault                                                                | exit | named                                                    | pester                                                                  |
            | red leg          | the windows-latest Release build-and-test job concluded failure     | 1    | build-and-test (windows-latest, Release); failure        | exits 1 naming a red build-and-test leg and edits nothing               |
            | foreign manifest | the ubuntu-latest Debug manifest carries headSha mmm000              | 1    | test-results-ubuntu-latest-Debug; mmm000; hhh111         | exits 1 naming a foreign manifest headSha and the head, and edits nothing |
            | unfinished run   | the pull_request run is still in_progress                            | 2    | in_progress; -Wait                                       | exits 2 on an unfinished run without -Wait, and edits nothing           |

    @service:local-fs @gate
    Scenario: An overrun reminder survives reruns
        Given a fresh finalize-closing-pr shim directory with "gh", "git" and "suiterun" shims first on PATH
        And an "OPEN" PR 97 on head "hhh111" whose stages.yaml closes "stage-h0" with closedIn "pr-97"
        And the shimmed run metadata has a completed pull_request run on "hhh111" whose four "build-and-test" jobs concluded "success"
        And the shimmed artifacts carry manifests with headSha "hhh111" and acceptance TRX Times apart by:
            | os             | configuration | seconds |
            | ubuntu-latest  | Debug         | 240     |
            | ubuntu-latest  | Release       | 660     |
            | windows-latest | Debug         | 360     |
            | windows-latest | Release       | 420     |
        And the PR body has no "budget-overrun-note" markers
        When finalize-closing-pr.ps1 runs with "-PullRequest 97 -Phase PreMerge"
        And finalize-closing-pr.ps1 runs again with "-PullRequest 97 -Phase PreMerge"
        Then both runs exit 0 and each passed 1 body to "gh pr edit"
        And the second run read the body written by the first through the gh shim
        And the gate-evidence block of each body contains "budgetOverrun: required (ubuntu-latest Release)"
        And the body passed to "gh pr edit" by the second run is byte-identical to the first
        When the committed Pester test "names the overrun legs as required without a reviewed note, and the reminder survives a rerun byte for byte" of "scripts/tests/finalize-closing-pr.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped

    @service:local-fs @gate
    Scenario: A reviewed note is recognised but never edited
        Given a fresh finalize-closing-pr shim directory with "gh", "git" and "suiterun" shims first on PATH
        And an "OPEN" PR 97 on head "hhh111" whose stages.yaml closes "stage-h0" with closedIn "pr-97"
        And the shimmed run metadata has a completed pull_request run on "hhh111" whose four "build-and-test" jobs concluded "success"
        And the shimmed artifacts carry manifests with headSha "hhh111" and acceptance TRX Times apart by:
            | os             | configuration | seconds |
            | ubuntu-latest  | Debug         | 240     |
            | ubuntu-latest  | Release       | 660     |
            | windows-latest | Debug         | 360     |
            | windows-latest | Release       | 420     |
        And the PR body adds, outside the gate-evidence markers, the reviewed note:
            """
            <!-- budget-overrun-note:begin -->
            Reviewed: ubuntu-latest Release ran 11 minutes because of a cold NuGet cache.
            Remedy: cache ~/.nuget/packages in build.yml.
            <!-- budget-overrun-note:end -->
            """
        When finalize-closing-pr.ps1 runs with "-PullRequest 97 -Phase PreMerge"
        And finalize-closing-pr.ps1 runs again with "-PullRequest 97 -Phase PreMerge"
        Then both runs exit 0 and each passed 1 body to "gh pr edit"
        And the gate-evidence block of each body contains "budgetOverrun: see reviewed note (ubuntu-latest Release)"
        And the gate-evidence block of no body contains "budgetOverrun: required"
        And the reviewed note in each body is byte-identical to the input
        And the body passed to "gh pr edit" by the second run is byte-identical to the first
        When the PR body instead places the reviewed note markers inside the gate-evidence block
        And finalize-closing-pr.ps1 runs with "-PullRequest 97 -Phase PreMerge"
        Then the run exits 1
        And the run's output names each of "budget-overrun-note:begin; sits inside the generated gate-evidence block"
        And the run's gh log has no "pr edit" call
        When the committed Pester test "points at a reviewed note outside the block, never edits it, and reruns identically" of "scripts/tests/finalize-closing-pr.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped
        When the committed Pester test "exits 1 without editing when the note markers sit inside the generated block" of "scripts/tests/finalize-closing-pr.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped

    @service:local-fs @gate
    Scenario: PostMerge comments once
        Given a fresh finalize-closing-pr shim directory with "gh", "git" and "suiterun" shims first on PATH
        And the shimmed "gh pr view 97" returns a "MERGED" PR with mergeCommit "ccc333"
        And the shimmed run metadata has a completed push run on "ccc333" that concluded "success"
        When finalize-closing-pr.ps1 runs with "-PullRequest 97 -Phase PostMerge"
        And finalize-closing-pr.ps1 runs again with "-PullRequest 97 -Phase PostMerge"
        Then both runs exit 0
        And the first run posted 1 comment containing "<!-- post-merge-evidence -->", "mergeCommit: ccc333" and the run URL
        And the second run posted no comment
        When the shimmed "gh pr view 97" instead returns an "OPEN" PR with mergeCommit "ccc333" and no comment
        And finalize-closing-pr.ps1 runs with "-PullRequest 97 -Phase PostMerge"
        Then the run exits 1
        And the run's output names each of "'OPEN'; needs it MERGED"
        And the run posted no comment
        And the run's gh log has no "run list" call
        When the shimmed "gh pr view 97" instead returns a "MERGED" PR with mergeCommit "ccc333" and no comment
        And the shimmed push run on "ccc333" instead concludes "failure" at the same run URL
        And finalize-closing-pr.ps1 runs with "-PullRequest 97 -Phase PostMerge"
        Then the run exits 1
        And the run posted 1 comment containing "<!-- post-merge-evidence -->", "mergeCommit: ccc333", the run URL and "conclusion: failure"
        And the run's output names each of "concluded 'failure'"
        When the shimmed push run on "ccc333" instead concludes "success" at the same run URL
        And finalize-closing-pr.ps1 runs again with "-PullRequest 97 -Phase PostMerge"
        Then the run exits 0
        And the run posted 1 comment containing "<!-- post-merge-evidence -->", "mergeCommit: ccc333", the run URL and "conclusion: success"
        When finalize-closing-pr.ps1 runs again with "-PullRequest 97 -Phase PostMerge"
        Then the run exits 0
        And the run posted no comment
        And the PR carries 2 "<!-- post-merge-evidence -->" comments whose conclusion lines read "conclusion: failure; conclusion: success"
        When the committed Pester test "posts one post-merge-evidence comment, and none on a rerun" of "scripts/tests/finalize-closing-pr.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped
        When the committed Pester test "exits 1 when the PR is not merged, posting nothing" of "scripts/tests/finalize-closing-pr.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped
        When the committed Pester test "posts the comment for a red main run and exits 1" of "scripts/tests/finalize-closing-pr.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped
        When the committed Pester test "records a red-then-green rerun of the same main run with a new comment, then posts none" of "scripts/tests/finalize-closing-pr.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped
