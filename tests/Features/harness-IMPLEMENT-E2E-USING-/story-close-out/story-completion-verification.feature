@story-harness:IMPLEMENT-E2E-USING- @phase-story-close-out @stage-story-completion-verification @setup-compose @e2e
Feature: story_close_out_story_completion_verification
    Story Completion Verification, Stage 8.1 of Phase "Story Close-Out" (story harness:IMPLEMENT-E2E-USING-, D-51, D-55).
    The story main confirmation is the first-parent commit of this checkout that changed "closedIn: pr-208" in
    tests/bdd/stages.yaml: Stage 8.2's correction merge (#221, eeceee9), whose build.yml push run is 49263806213.
    Gate provisioning: no docker, no gh token and no network. The repo-tree scenarios read the checkout and its history
    with git and parse ledgers with the built OpaNet.Acceptance ledger; the built OpaNet.Acceptance.UnitTest runs as a
    child process, "--no-build" in this configuration, with its results in a TempDirFixture (service:repo-tree). The
    push run's build-and-test and acceptance-process artifacts were recorded once, after the run completed, with
    read-only "gh run view" and "gh run download" under tests/e2e/story-close-out/evidence/story-completion-verification
    (SHA-256 manifest; the files it names are packed in the record's evidence.tar.gz, unpacked into a TempDirFixture
    before they are checked) and are replayed offline with verify-acceptance-run.ps1 (service:vstest-trx, service:opanet-tool).
    The gate-legs record of the same run, committed by Stage 8.1's impl under
    tests/e2e/corpus-and-golden-actions-h2/evidence, is replayed with verify-gate-legs.ps1 -FromRecord. The closing
    draft is the stage worktree's .forge/pr-description.md when present, else its committed copy in the closing-draft
    record, which also holds the test-results acceptance TRX files of every closing PR's last pull_request run and of
    #221's run, downloaded read-only. Nothing skips.

    @service:repo-tree @gate
    Scenario: Every harness stage is closed and fully active
        Given the checked-out "tests/bdd/stages.yaml" and "tests/bdd/suites", and the acceptance assemblies built from this checkout
        When the built "OpaNet.Acceptance.UnitTest" runs filtered to "AcceptanceGuardTests"
        Then every "AcceptanceGuardTests" result is "Passed", "HarnessStagesH0ToH6_AreClosedAndFullyActive" among them
        And the ledger has "stage-h0, stage-h1, stage-h2, stage-h3, stage-h4, stage-h5, stage-h6" closed, each with a closedIn "pr-<number>"
        And no case tagged "stage-h1" to "stage-h6" is "pending"
        And every "active" case's stages are all closed
        And the harness stages owe 183 cases, the frozen 205 less the 22 HC-23 moves

    @service:vstest-trx @gate
    Scenario: Main gate executes exactly the owed gate set
        Given the record "tests/e2e/story-close-out/evidence/story-completion-verification" of build.yml's push run on the story main confirmation, whose files match its manifest's SHA-256
        When each "build-and-test" leg's "TestResults" files are restored and "scripts/verify-acceptance-run.ps1 -Selection gate" runs over them with the recorded head SHA
        Then the record names the story main confirmation, event "push" and branch "main"
        And the run view lists the four "build-and-test" jobs, each "completed" and "success"
        And at that commit every "active" "gate" case is a harness case, and this checkout has the same "gate" harness cases
        And on each of the four legs the verifier exits 0 with "ledgerCases" equal to those cases, "missing", "unexpected", "duplicates" and "failed" empty and "notExecuted" 0

    @service:opanet-tool @gate
    Scenario: CI-only harness cases pass on main
        Given the record "tests/e2e/story-close-out/evidence/story-completion-verification" of build.yml's push run on the story main confirmation, whose files match its manifest's SHA-256
        When each "acceptance-process" OS's "TestResults/ci-only" files are restored and "scripts/verify-acceptance-run.ps1 -Selection ci-only" runs over them with the recorded head SHA
        Then the run view lists exactly "acceptance-process (ubuntu-latest), acceptance-process (windows-latest)" of "acceptance-process", each "completed" and "success"
        And on each OS the verifier exits 0 with "notExecuted" 0 and "failed" empty
        And on each OS every "active" "ci-only" harness case has a result in the "OpaNet.Acceptance.MsTest" TRX, every one "Passed"

    @service:vstest-trx @gate
    Scenario: The story main confirmation has every gate leg green
        Given the story main confirmation, the first-parent commit of this checkout that changed "closedIn: pr-208" to "closedIn: pr-211" in "tests/bdd/stages.yaml"
        And the committed verifier record "tests/e2e/corpus-and-golden-actions-h2/evidence/h2-gate-recovery"
        When "scripts/verify-gate-legs.ps1" replays it with "-HeadSha <that SHA> -Event push -FromRecord <record>", requiring these scenarios
            | scenario                                                        |
            | The environment read check waits in PG-13                       |
            | The PG-13 owed count in the H3 feature matches the ledger again |
            | Provider closure holds on the H5 candidate                      |
        Then it exits 0 and reports "verified"
        And the recorded run lists each of the four "build-and-test" and four "e2e" jobs once, each "completed" and "success"
        And each of the four "e2e" TRX of "OpaNet.E2E.Tests.dll" has each required scenario "Passed"
        And the record's manifest names that SHA, event "push" and branch "main"
        And no acceptance suite under "tests/bdd/suites" and no "h2-gate-recovery.feature" step reads "tests/e2e/corpus-and-golden-actions-h2/evidence"

    @service:repo-tree @gate
    Scenario: Both process legs confirm the same recovery run
        Given the committed "tests/e2e/corpus-and-golden-actions-h2/evidence/h2-gate-recovery-acceptance-process.json" and the verifier record "tests/e2e/corpus-and-golden-actions-h2/evidence/h2-gate-recovery"
        When their identities and jobs are read
        Then the JSON names the record's run id and the story main confirmation, with event "push" and branch "main"
        And it lists exactly "acceptance-process (ubuntu-latest), acceptance-process (windows-latest)", each "completed" and "success"

    @service:repo-tree @gate
    Scenario: The index preserves the authorized closures and their failed history
        Given "docs/test-scenarios/closing-evidence.md", the checkout's ledger and its first-parent history
        When its entries are parsed
        Then its first line declares a supplemental index whose records are "the description of the pull request that adds this file" and "the post-merge-evidence comment on #221"
        And it lists exactly these closures, in this order, each closedIn the ledger's, its merge a first-parent commit of this checkout whose ledger gave the stage the written closedIn
            | stage    | pr   | written |
            | stage-h0 | #103 | pr-103  |
            | stage-h1 | #118 | pr-118  |
            | stage-h2 | #183 | pr-173  |
            | stage-h3 | #175 | pr-175  |
            | stage-h4 | #206 | pr-206  |
            | stage-h5 | #211 | pr-208  |
            | stage-h6 | #214 | pr-214  |
        And each entry has its own head, its PR run and push run with their conclusions, and four "gateDurations" legs each in seconds or "unavailable" with a reason, none naming recovery head "5a95fbe" or PR run "49263655821"
        And each entry's mainGateRun is the shared confirmation "eeceee9", push run "49263806213"
        And the "Recovery: #221" section follows every entry and names "5a95fbe425f335a742d135b297ab98850be08dc0", "49263655821", "eeceee920ac638dfd6fcb03d884102f5ff99ab14" and "49263806213"
        And no line labels a closure "new" or "reversed"

    @service:vstest-trx @gate
    Scenario: The draft carries seven records, the recovery section and measured durations
        Given the closing draft, ".forge/pr-description.md" when the worktree has one, else its copy in the record "tests/e2e/story-close-out/evidence/story-completion-verification/closing-draft", whose files match its manifest's SHA-256
        When its records, its recovery section and the downloaded "test-results-*" acceptance TRX files are read
        Then it has exactly one record for each of "#103, #118, #183, #175, #206, #211, #214", in that order
        And each record has every D-51 (e) field, each a value or "unavailable" with a reason
            | field                |
            | stage                |
            | closedIn             |
            | headSha              |
            | gateRuns[]           |
            | acceptanceProcessRun |
            | casesActivated[]     |
            | pendingByStage{}     |
            | movedCases[]         |
            | productDefects[]     |
            | baselineCapture[]    |
            | gateDurations[]      |
            | budgetOverrun        |
            | mergeCommit          |
            | pushRun              |
            | exceptionNote        |
            | mainGateRun          |
        And each record's stage, closedIn, headSha and mergeCommit match the ledger and "docs/test-scenarios/closing-evidence.md"
        And each "gateDurations[]" value equals that leg's "OpaNet.Acceptance.MsTest" TRX "TestRun/Times" finish minus start, and each leg without that TRX is "unavailable" with a reason
        And every record with a leg over 600 s has a "budgetOverrun" note naming its legs, slowest cases, cause, "5a95fbe" remedy, owner and approving reviewer, and every other record's is "none"
        And the recovery section names head "5a95fbe425f335a742d135b297ab98850be08dc0", PR run "49263655821", merge "eeceee920ac638dfd6fcb03d884102f5ff99ab14" and push run "49263806213", four durations under 600 s equal to #221's TRX, a "verify-gate-legs.ps1" exit 0 and both "acceptance-process" jobs "success"
        And the H2 record holds the "<!-- baseline-replay:begin -->pending-review<!-- baseline-replay:end -->" block and the draft has no crew verdict, approval or "<!-- post-merge-evidence" text

    @service:in-process @gate
    Scenario: Out-of-scope actions stay stubs and unused
        Given the loaded "OpaNet.Acceptance" assembly and its "OpaNetExtension" registrations
        When each of "server.start, server.request, server.signal, server.logs, container.start, container.exec, load.run" is invoked with a fake request
        Then each throws "NotImplementedException"
        And none is in "OpaNetActions.Implemented"
