@story-harness:IMPLEMENT-E2E-USING- @phase-harness-foundation-h0 @stage-h0-gate-recovery @setup-compose @e2e
Feature: harness_foundation_h0_h0_gate_recovery
    H0 Gate Recovery, Stage 1.10 of Phase "Harness Foundation H0" (story harness:IMPLEMENT-E2E-USING-; D-15).
    BddSuiteMsTest3Compatibility now rewrites each generated BddSuite/*.g.cs into BddSuite.MsTest3/ with the inline
    RoslynCodeTaskFactory task BddSuiteMsTest3Rewrite, which reads and writes the files itself, so the text never passes
    through an MSBuild item where MSBuild on Unix turned the backslash of an escaped quote into a slash (CS1026/CS1003 on
    every ubuntu-latest leg since Stage 1.1). GeneratedSuitesRewriteTests pins every copy to its source after the three
    AD-14 rewrites (the third, D-18, redirects BddSuiteRun to ObservedSuiteRun), byte for byte. The PreMerge closedIn check of scripts/finalize-closing-pr.ps1 now also checks a
    re-closure: a stage closed at head and, at the merge base, either not closed or closed with a different closedIn.
    Gate provisioning: no docker, and neither network nor a GitHub login is needed. The repo-tree scenario reads the obj output that the
    build-order reference of this project wrote for OpaNet.Acceptance.MsTest in this configuration, runs the committed
    rewrite task (copied verbatim from the csproj) under this OS's MSBuild over a synthetic source in a TempDirFixture,
    and runs the committed GeneratedSuitesRewriteTests with `dotnet test --no-build`. The gate scenario parses the
    copies with Roslyn, then runs this host's leg of build-and-test now (rebuild of OpaNet.Acceptance.MsTest, the
    gate's `dotnet test --no-build` of both acceptance projects with the TRX logger and OPANET_ACCEPTANCE_JOURNAL in a
    TempDirFixture, then the verifier) and checks it as the one leg it is. The four-leg evidence (job status and
    conclusion, log, test-results artifact; service:vstest-trx) is only ever the completed pull_request run of build.yml
    on this head, read with `gh`: the verdict is "verified" when that run concluded success with its four legs completed
    and successful, and its four legs are then checked like this host's leg; otherwise (no run, gh unavailable, or a red
    or incomplete run, whose non-green legs are named) it is "unverified", logged with its reason, and nothing claims the
    other legs ran
    (OPANET_E2E_REQUIRE_HOSTED_EVIDENCE=1 turns "unverified" into a failure). A validator replay of this host's leg under
    the four job names (replay:// URLs) exercises the checks and the committed gate check of finalize-closing-pr.ps1
    (D-13) through gh and git shims; it is coverage of the checks, never evidence of a leg, and a cancelled leg and a
    CS1026 log line are each shown to fail it. The closedIn scenarios run the
    committed script under pwsh with gh, git and suiterun shims (and, for -FixClosedIn, a git repository with a bare
    origin) in a TempDirFixture, then the matching committed Pester tests. The e2e workflow runs every scenario on
    ubuntu-latest and windows-latest, Debug and Release. Nothing is skipped: a missing pwsh, git or Pester 5 fails.

    @service:repo-tree @gate
    Scenario: MSTest 3 copies equal the rewritten source on every OS
        Given the OpaNet.Acceptance.MsTest project built in this run's configuration, with generated "BddSuite" and rewritten "BddSuite.MsTest3" folders under its obj
        When each "BddSuite.MsTest3" copy is compared with its "BddSuite" source after the three literal AD-14 rewrites
        Then every source has one copy of the same name and every pair is byte-equal
        And at least one copy contains an escaped double quote, and no copy contains "DisplayName =" or "Properties.TryGetValue"
        When the committed MSBuild task "BddSuiteMsTest3Rewrite" of "tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest/OpaNet.Acceptance.MsTest.csproj" rewrites a source with escaped quotes, both MSTest 4 constructs and a BddSuiteRun call under this OS's MSBuild
        Then MSBuild exits 0 and the target equals the source after the three rewrites byte for byte, keeping every escaped quote
        When the committed test class "GeneratedSuitesRewriteTests" of "OpaNet.Acceptance.UnitTest" runs with the TRX logger into a fresh results directory
        Then that run exits 0 and its TRX reports the tests "EveryMsTest3Copy_EqualsItsSourceAfterTheThreeRewrites, NoMsTest3Copy_CallsTheUpstreamSuiteRun, TheMsTest3Copies_ContainEscapedQuotes" Passed, with 0 failed and 0 not executed

    @service:vstest-trx @gate
    Scenario: The Linux legs compile and the gate is green
        Given the committed build.yml's "build-and-test" job builds and tests every combination of "ubuntu-latest, windows-latest" and "Debug, Release", testing with the TRX logger
        And the "BddSuite.MsTest3" copies this build wrote for this OS and configuration
        When each copy is parsed as C#
        Then no copy reports any of "CS1026, CS1003, CS1002, CS1513"
        When each copy's escaped quotes are turned into slash-quotes, as MSBuild on Unix did before D-15, and the copies are parsed again
        Then the corrupted copies report at least one of "CS1026, CS1003, CS1002, CS1513"
        When this host's leg of "build-and-test" runs now: "OpaNet.Acceptance.MsTest" rebuilt, then "OpaNet.Acceptance.MsTest, OpaNet.Acceptance.UnitTest" tested with the TRX logger and "scripts/verify-acceptance-run.ps1" over the results directory
        Then this host's leg carries only its own job name, for this OS and this run's configuration, and concluded "success"
        When the hosted evidence of this head is read with gh: the four "build-and-test" jobs of the completed pull_request run of "build.yml", each with its log and test-results artifact
        And a validator replay of this host's leg is built under the four job names, every URL starting "replay://"
        Then the four-leg verdict is "verified" only from that hosted run, else "unverified" with its reason, and no local or replayed leg counts as a hosted leg
        And the four-leg sets hold the jobs "build-and-test (ubuntu-latest, Debug); build-and-test (ubuntu-latest, Release); build-and-test (windows-latest, Debug); build-and-test (windows-latest, Release)" once each
        And every leg is "completed" and concluded "success", and no leg concluded "cancelled"
        And no leg's log reports any of "CS1026, CS1003, CS1002, CS1513" for a "BddSuite.MsTest3" file
        And every leg's "OpaNet.Acceptance.MsTest.dll" TRX reports 0 failed and 0 not executed
        And every leg's "OpaNet.Acceptance.UnitTest.dll" TRX reports 0 failed and the tests "EveryMsTest3Copy_EqualsItsSourceAfterTheThreeRewrites, NoMsTest3Copy_CallsTheUpstreamSuiteRun, TheMsTest3Copies_ContainEscapedQuotes" Passed
        And "scripts/verify-acceptance-run.ps1" exits 0 on every leg's artifact
        When the committed gate check of "scripts/finalize-closing-pr.ps1" reads the validator replay for PR 99 through shimmed "gh" and "git"
        Then the gate check exits 0 and its gate-evidence block reads this head and lists the four replayed legs
        When the replay's "build-and-test (ubuntu-latest, Release)" job instead concluded "cancelled"
        Then the evidence check names "build-and-test (ubuntu-latest, Release)" and "cancelled"
        And the committed gate check exits 1 naming "build-and-test (ubuntu-latest, Release)" and "cancelled"
        When the replay's "build-and-test (ubuntu-latest, Debug)" log instead reports "error CS1026: ) expected" for a "BddSuite.MsTest3" file
        Then the evidence check names "build-and-test (ubuntu-latest, Debug)" and "CS1026"

    @service:local-fs @gate
    Scenario: A re-closure on an already closed stage is checked
        Given a fresh finalize-closing-pr shim directory with "gh", "git" and "suiterun" shims first on PATH
        And the shimmed "gh pr view 99" returns an "OPEN" PR on head "hhh111" of branch "ws/stage-h0" into "main" with the body:
            """
            stage: stage-h0
            closedIn: pr-98

            <!-- gate-evidence:begin -->pending-ci<!-- gate-evidence:end -->
            """
        And the shimmed "git merge-base origin/main hhh111" prints the merge base "mmm000"
        And the shimmed "git show" returns a stages.yaml where "stage-h0" is "closed" with closedIn "pr-96" at "mmm000"
        And the shimmed "git show" returns a stages.yaml where "stage-h0" is "closed" with closedIn "pr-98" at "hhh111"
        When finalize-closing-pr.ps1 runs with "-PullRequest 99 -Phase PreMerge"
        Then the run exits 1
        And the run's output names each of "stages closed by this PR: stage-h0; stage 'stage-h0' is closed with closedIn pr-98, expected pr-99"
        And the run's gh log has no "pr edit" call
        And the run's gh log has no "run list" call
        When a git repository with a bare origin is set up whose "main" holds a stages.yaml where "stage-h0" is "closed" with closedIn "pr-96"
        And its branch "ws/stage-h0" commits and pushes a stages.yaml where "stage-h0" is "closed" with closedIn "pr-98" while "stage-h1" stays "open" with closedIn "null"
        And the shimmed "gh pr view 99" instead returns an "OPEN" PR on that branch's head into "main" with the body:
            """
            stage: stage-h0
            closedIn: pr-98

            <!-- gate-evidence:begin -->pending-ci<!-- gate-evidence:end -->
            """
        And finalize-closing-pr.ps1 runs in the git repository, through a logging "git" shim over the real git, with "-PullRequest 99 -Phase PreMerge -FixClosedIn"
        Then the run exits 3
        And stages.yaml differs from before only in the "stage-h0" "closedIn:" line, which now reads "pr-99"
        And "stage-h1" still reads closedIn "null"
        And the run passed 1 body to "gh pr edit", reading "closedIn: pr-99" and never "pr-98"
        And the run's suiterun log shows exactly "ledger check"
        And the repository's last commit is "fix(stages): closedIn pr-99", is pushed to origin's "ws/stage-h0" and leaves a clean checkout
        When the committed Pester test "checks a re-closure: a stage closed at base and at head with a different closedIn (D-15)" of "scripts/tests/finalize-closing-pr.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped
        When the committed Pester test "rewrites only the re-closed stage's closedIn line to pr-<n>, commits, pushes and exits 3" of "scripts/tests/finalize-closing-pr.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped

    @service:local-fs @gate
    Scenario: An unchanged closed stage is not treated as closed by the PR
        Given a fresh finalize-closing-pr shim directory with "gh", "git" and "suiterun" shims first on PATH
        And the shimmed "gh pr view 99" returns an "OPEN" PR on head "hhh111" of branch "ws/other" into "main" with the body:
            """
            ## Evidence

            stage: stage-h0
            closedIn: pr-96

            <!-- gate-evidence:begin -->pending-ci<!-- gate-evidence:end -->
            """
        And the shimmed "git merge-base origin/main hhh111" prints the merge base "mmm000"
        And the shimmed "git show" returns a stages.yaml where "stage-h0" is "closed" with closedIn "pr-96" at "mmm000"
        And the shimmed "git show" returns a stages.yaml where "stage-h0" is "closed" with closedIn "pr-96" at "hhh111"
        And no other stage is closed at "hhh111"
        And the shimmed run metadata has a completed pull_request run on "hhh111" whose four "build-and-test" jobs concluded "success", with each leg's manifest on "hhh111"
        When finalize-closing-pr.ps1 runs with "-PullRequest 99 -Phase PreMerge"
        Then the run exits 0
        And the run's output names each of "stages closed by this PR: (none)"
        And the run's output names no stage and no "expected pr-99"
        And the run's git log shows "show" of "hhh111:tests/bdd/stages.yaml" and "mmm000:tests/bdd/stages.yaml"
        And the run passed 1 body to "gh pr edit", whose gate-evidence block reads "headSha: hhh111" and whose text outside it is unchanged
        When the shimmed "git show" instead returns a stages.yaml where "stage-h0" is "closed" with closedIn "pr-98" at "origin/main"
        And finalize-closing-pr.ps1 runs with "-PullRequest 99 -Phase PreMerge -FixClosedIn"
        Then the run exits 0
        And the run's output names each of "stages closed by this PR: (none)"
        And the run's output names no stage and no "expected pr-99"
        And the run's git log has no "show" of "origin/main:tests/bdd/stages.yaml" and no "commit" or "push" call
        And the run's suiterun log is empty
        When the committed Pester test "does not treat a stage closed with the same closedIn at base and at head as closed by the PR" of "scripts/tests/finalize-closing-pr.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped
        When the committed Pester test "reads the merge base, closes nothing, leaves stages.yaml alone and records the gate evidence" of "scripts/tests/finalize-closing-pr.Tests.ps1" runs
        Then Pester 5 reports that test Passed as the only selected test, with 0 failed or skipped
