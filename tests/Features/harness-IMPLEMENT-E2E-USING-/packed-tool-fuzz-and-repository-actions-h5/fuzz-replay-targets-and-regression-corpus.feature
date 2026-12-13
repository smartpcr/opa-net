@story-harness:IMPLEMENT-E2E-USING- @phase-packed-tool-fuzz-and-repository-actions-h5 @stage-fuzz-replay-targets-and-regression-corpus @setup-compose @e2e
Feature: packed_tool_fuzz_and_repository_actions_h5_fuzz_replay_targets_and_regression_corpus
    Fuzz Replay Targets and Regression Corpus, Stage 6.4 of Phase "Packed Tool Fuzz and Repository Actions H5" (story
    harness:IMPLEMENT-E2E-USING-). FuzzTargets registers every target of the catalog's fuzz.run target enum except
    differential (Stage 6.5); every input under testdata/fuzz/<target>/regressions/ has a sibling <input>.meta.json
    (fixedIn, expectedOutcome ok or error:<code>) and replays through its target to that outcome; FuzzRegressionTests
    checks the corpus and FuzzFixtureReferenceTests checks every stage-h5 testdata/ reference of suite 30.
    Gate provisioning: no docker and no service. The built OpaNet.Acceptance binding, its Bdd.Suite runtime and the
    OpaNet.Acceptance.UnitTest helpers (FuzzRegressionTests.Check, FuzzFixtureReferenceTests.Check) are loaded from
    OpaNet.Acceptance.UnitTest's output folder; the real case.* and fuzz.run handlers run in-process and the product
    (OpaNet.Fuzz included) loads from that folder's product\ closure. The repo-tree scenarios read the checkout
    read-only (service:repo-tree); the fake testdata/fuzz and repository roots are TempDirFixture directories under the
    OS temp folder, or under OPANET_E2E_FS_ROOT when set (service:local-fs). The hostApi replay starts a default
    in-memory designer host on TestServer for the step. Nothing skips.

    @gate @in-process
    Scenario: Registry matches the catalog
        Given the embedded copy of "schema/actions.catalog.yaml" in OpaNet.Acceptance.UnitTest
        When the test compares the "fuzz.run" "target" enum with the FuzzDriver registry
        Then they are equal apart from "differential", registered by Stage 6.5
        And the registry is OpaNet.Fuzz's FuzzTargets.Names, 15 targets in catalog order, none of them "differential"

    @gate @service-local-fs
    Scenario: Input without meta fails naming the file
        Given a TempDirFixture as a fake "testdata/fuzz" root
        And the fake root holds "parser/regressions/a.rego" with "package p" and no "a.rego.meta.json"
        When FuzzRegressionTests' replay check runs with that root
        Then it fails with one problem naming "parser/regressions/a.rego" and "a.rego.meta.json"

    @gate @service-local-fs
    Scenario: Different outcome fails naming the file
        Given a TempDirFixture as a fake "testdata/fuzz" root
        And the fake root holds "parser/regressions/a.rego", an input the parser rejects with "error:rego_parse_error", and a ".meta.json" with expectedOutcome "ok"
        And the fake root holds "parser/regressions/b.rego", an input the parser accepts, and a ".meta.json" with expectedOutcome "ok"
        When FuzzRegressionTests' replay check runs with that root
        Then it fails with one problem naming "parser/regressions/a.rego", "expected ok" and "got error:rego_parse_error"

    # Since Stage 6.9 FUZ-017 copies testdata/fuzz into its workspace with fixture.copy (fs.list resolves a relative path
    # against the case's workspace, never the repository), so its corpus reference is a "from".
    @gate @service-repo-tree
    Scenario: Owed fuzz fixture references resolve
        Given the checked-out suite "tests/bdd/suites/30-fuzz-and-regression-testing.yml" and "testdata/fuzz", whose working tree is read and never written
        When FuzzFixtureReferenceTests runs its reference check over the checkout with the registered fuzz targets
        Then it reports no problems
        And the "stage-h5" references include FUZ-001's "from" "testdata/fuzz/parser/seeds.txt" and FUZ-017's "from" "testdata/fuzz", and every "testdata/" reference resolves in the checkout
        And FUZ-017's "requireMeta" glob "testdata/fuzz/*/regressions/*" matches inputs, each with a sibling ".meta.json", in all 15 target directories
        And the checkout's "testdata/fuzz" files are unchanged

    @gate @service-local-fs
    Scenario: A missing fixture reference is named
        Given in-memory suite text with a "stage-h5" case "fuz-901-missing-seeds" whose "fixture.copy" "from" is "testdata/fuzz/parser/nosuch.txt" at "steps[1]"
        And the same suite text has a "stage-h3" case "fuz-902-other-stage" whose "fixture.copy" "from" is "testdata/fuzz/parser/alsomissing.txt"
        And a TempDirFixture as a fake repository root without "testdata/fuzz/parser/nosuch.txt"
        When the reference check runs over that suite text and root
        Then it fails with one problem naming "fuz-901-missing-seeds", "steps[1]" and "testdata/fuzz/parser/nosuch.txt"
        And no problem names the "stage-h3" case "fuz-902-other-stage"

    @gate @service-repo-tree
    Scenario: Every committed regression replays clean
        Given the checked-out "testdata/fuzz/*/regressions/" for the 15 targets FUZ-017 lists, whose working tree is read and never written
        And an AcceptanceRun with case "fuz-017-replay" begun through "case.begin"
        When "fuzz.run" with "replay: true" runs per target
        Then 15 captures report "crashes: 0", "timeouts: 0" and empty "findings", each replaying every committed input of its target
        And FuzzRegressionTests' replay check over the checkout reports every input at its recorded outcome
        And the checkout's "testdata/fuzz" files are unchanged
        And "case.end" reports no leaks
