@story-harness:IMPLEMENT-E2E-USING- @phase-packed-tool-fuzz-and-repository-actions-h5 @stage-selection-scoped-run-verification @setup-compose @e2e
Feature: packed_tool_fuzz_and_repository_actions_h5_selection_scoped_run_verification
    Selection Scoped Run Verification, Stage 6.7 of Phase "Packed Tool Fuzz and Repository Actions H5" (story
    harness:IMPLEMENT-E2E-USING-). scripts/verify-acceptance-run.ps1 checks one selection (gate, ci-only or off-gate)
    on one commit by identity: the manifest's selection and headSha must equal -Selection and -HeadSha (default the
    D-12 head: pull_request.head.sha, else GITHUB_SHA, else git rev-parse HEAD), a zero-result TRX fails a non-empty
    selection, and a missing journal fails a selection with case rows. scripts/run-acceptance-selection.ps1 is the only
    ci-only and off-gate verification command: a fresh TestResults/<selection>, then build, `suiterun expected`, the
    journaled `dotnet test` of the selection's filter and the verifier, all in one -Configuration (Debug or Release,
    default Release, D-40). `suiterun expected` writes the selection's acceptance-expected.json from the checked-out
    suites and the built OpaNet.Acceptance.MsTest.dll.
    Gate provisioning: no docker and no service. The committed scripts run under pwsh as child processes over files in
    a TempDirFixture (the Pester TestDrive: of the plan) under the OS temp folder, or under OPANET_E2E_FS_ROOT when set;
    "Suite_<nn>.<catalog id>" names the case of tests/bdd/suites/<nn>-*.yml carrying that id, its suite and its
    generated class Suite_<PascalCase suite>. The wrapper runs against a scratch repository root with a `dotnet` shim
    first on the child's PATH that logs each call and writes no build output. GITHUB_* variables are set or removed on
    each child's environment only, never on this process. The expected-verb scenarios run the built suiterun.dll of this
    configuration over the read-only checkout: off-gate proves the inactive cases are excluded (no off-gate case is
        active: FUZ-019 moved to stage-pg-18 under HC-23 in Stage 6.9), and gate, whose active cases exist today, proves a non-empty projection of the built
    assembly. Nothing skips: a missing pwsh or build output fails.

    @gate @service-local-fs
    Scenario: Non-empty ci-only selection verifies
        Given a results directory "ci-only-run" whose manifest has selection "ci-only", headSha "abc123", ledgerCases 1 and one row and one TRX test for "Suite_26.DEP-009"
        And "ci-only-run" holds a journal and a TRX containing exactly that test "Passed"
        When "verify-acceptance-run.ps1 -Selection ci-only -HeadSha abc123" runs over "ci-only-run"
        Then the run over "ci-only-run" exits 0 with selection "ci-only", headSha "abc123", ledgerCases 1 and trxResults 1
        And the run over "ci-only-run" has empty missing, unexpected and duplicates for both case rows and TRX tests, and an empty failed

    @gate @service-local-fs
    Scenario: Zero-result TRX is rejected for a non-empty selection
        Given a results directory "zero-results" whose manifest has selection "off-gate", headSha "abc123", ledgerCases 1 and one row and one TRX test for "Suite_30.FUZ-019"
        And "zero-results" holds an empty journal and a TRX with 0 results whose run info names "OpaNet.Acceptance.MsTest.dll"
        When "verify-acceptance-run.ps1 -Selection off-gate -HeadSha abc123" runs over "zero-results"
        Then the run over "zero-results" exits non-zero with trxResults 0
        And the run over "zero-results" lists exactly "Suite_30.FUZ-019" as missing from both the TRX tests and the case rows
        And the run over "zero-results" has a violation containing "has 0 results of OpaNet.Acceptance.MsTest.dll but the off-gate selection expects 1 test(s)"

    @gate @service-local-fs
    Scenario: Manifest of another selection or commit is rejected
        Given a results directory "other-selection" whose manifest has selection "gate", headSha "abc123" and no cases, with a zero-result TRX
        And a results directory "other-commit" whose manifest has selection "gate", headSha "aaa111" and no cases, with a zero-result TRX
        When "verify-acceptance-run.ps1 -Selection off-gate -HeadSha abc123" runs over "other-selection"
        And "verify-acceptance-run.ps1 -Selection gate -HeadSha bbb222" runs over "other-commit"
        Then the run over "other-selection" exits non-zero with the only violation naming "'gate'" and "'off-gate'"
        And the run over "other-commit" exits non-zero with the only violation naming "'aaa111'" and "'bbb222'"

    @gate @service-local-fs
    Scenario: Missing journal is rejected
        Given a results directory "no-journal" whose manifest has selection "ci-only", headSha "abc123", ledgerCases 1 and one row and one TRX test for "Suite_26.DEP-009"
        And "no-journal" holds a TRX containing exactly that test "Passed" but no journal
        When "verify-acceptance-run.ps1 -Selection ci-only -HeadSha abc123" runs over "no-journal"
        Then the run over "no-journal" exits non-zero with a violation naming the missing "acceptance-executed.jsonl" and the 1 expected case row

    @gate @service-local-fs
    Scenario: Wrapper wires manifest, fresh journal and filter in order
        Given a scratch repository root holding the checked-out "scripts/verify-acceptance-run.ps1" and a "dotnet" shim first on the child's PATH
        And a stale line in "TestResults/off-gate/acceptance-executed.jsonl" under the scratch root
        When "run-acceptance-selection.ps1 -Selection off-gate" runs against the scratch root
        Then the wrapper exits 0 and the shim log shows "build", then "run", then "test"
        And the "build" call names "tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest"
        And the "run" call ends in "expected --selection off-gate --assembly", the built "OpaNet.Acceptance.MsTest.dll", "--out TestResults/off-gate/acceptance-expected.json"
        And the "test" call has OPANET_ACCEPTANCE_JOURNAL "TestResults/off-gate/acceptance-executed.jsonl", "--no-build", filter "TestCategory=active&TestCategory=off-gate" and results directory "TestResults/off-gate"
        And only the "test" call saw OPANET_ACCEPTANCE_JOURNAL
        And the stale journal line was gone before the "test" call

    @gate @service-local-fs
    Scenario: Configuration defaults to Release and reaches every call
        Given a scratch repository root holding the checked-out "scripts/verify-acceptance-run.ps1" and a "dotnet" shim first on the child's PATH
        When "run-acceptance-selection.ps1 -Selection ci-only" runs against the scratch root
        Then the wrapper exits 0 and the shim log shows "build", then "run", then "test"
        And every call passes "-c Release"
        And the "--assembly" path, with backslashes normalized to "/", ends in "OpaNet.Acceptance.MsTest/bin/Release/net10.0/OpaNet.Acceptance.MsTest.dll"
        When "run-acceptance-selection.ps1 -Selection ci-only -Configuration Debug" runs against the scratch root
        Then the wrapper exits 0 and the shim log shows "build", then "run", then "test"
        And every call passes "-c Debug"
        And the "--assembly" path, with backslashes normalized to "/", ends in "OpaNet.Acceptance.MsTest/bin/Debug/net10.0/OpaNet.Acceptance.MsTest.dll"
        When "run-acceptance-selection.ps1 -Selection ci-only -Configuration Retail" runs against the scratch root
        Then the wrapper exits non-zero with a parameter validation error naming "Configuration"
        And the shim log has no line

    @gate @service-local-fs
    Scenario: Verifier defaults headSha to the PR head
        Given a results directory "pr-head" whose manifest has selection "gate", headSha "hhh111", ledgerCases 1 and one row and one TRX test for "Suite_26.DEP-009"
        And "pr-head" holds a journal and a TRX containing exactly that test "Passed"
        And a results directory "merge-commit" whose manifest has selection "gate", headSha "mmm000", ledgerCases 1 and one row and one TRX test for "Suite_26.DEP-009"
        And "merge-commit" holds a journal and a TRX containing exactly that test "Passed"
        And a pull_request event file on the verifier's environment, with GITHUB_EVENT_NAME "pull_request" and GITHUB_SHA "mmm000":
            """
            {"pull_request":{"head":{"sha":"hhh111"}}}
            """
        When "verify-acceptance-run.ps1" runs over "pr-head"
        And "verify-acceptance-run.ps1" runs over "merge-commit"
        Then the run over "pr-head" exits 0 with selection "gate", headSha "hhh111", ledgerCases 1 and trxResults 1
        And the run over "pr-head" expected headSha "hhh111"
        And the run over "merge-commit" exits non-zero with the only violation naming "'mmm000'" and "'hhh111'"
        And this process's GITHUB_EVENT_NAME, GITHUB_EVENT_PATH and GITHUB_SHA are unchanged

    @gate @service-local-fs
    Scenario: expected verb writes a selection manifest from the built assembly
        Given the built "OpaNet.Acceptance.MsTest.dll" and "suiterun.dll" of this configuration and the checked-out suites
        When "suiterun expected --selection off-gate --out m.json" runs as a child process with GITHUB_EVENT_NAME, GITHUB_EVENT_PATH and GITHUB_SHA removed from its environment
        Then it exits 0 and "m.json" has schema "opanet-acceptance-expected/v1" and selection "off-gate"
        And the headSha of "m.json" is "git rev-parse HEAD" of the checkout
        And the expectedTrxTests of "m.json" equal the generated methods of the built assembly carrying "active" and "off-gate"
        And no generated method carrying "off-gate" without "active" is in "m.json", and the built assembly has at least one "off-gate" method
        And the ledgerCases of "m.json" equal its distinct suite and catalog id pairs
        And the checked-out suites are unchanged

    @gate @service-local-fs
    Scenario: expected verb projects the active gate cases of the built assembly
        Given the built "OpaNet.Acceptance.MsTest.dll" and "suiterun.dll" of this configuration and the checked-out suites
        When "suiterun expected --selection gate --out g.json" runs as a child process with GITHUB_EVENT_NAME, GITHUB_EVENT_PATH and GITHUB_SHA removed from its environment
        Then it exits 0 and "g.json" has schema "opanet-acceptance-expected/v1" and selection "gate"
        And the expectedTrxTests of "g.json" are not empty and equal the generated methods of the built assembly carrying "active" and "gate"
        And no generated method carrying "gate" without "active" is in "g.json", and the built assembly has at least one "gate" method
        And the ledgerCases of "g.json" are positive and equal its distinct suite and catalog id pairs
        And the expectedCaseRows of "g.json" are as many as its expectedTrxTests
        And the checked-out suites are unchanged
