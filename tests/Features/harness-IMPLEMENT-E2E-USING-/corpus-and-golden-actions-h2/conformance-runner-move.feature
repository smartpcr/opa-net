@story-harness:IMPLEMENT-E2E-USING- @phase-corpus-and-golden-actions-h2 @stage-conformance-runner-move @setup-compose @e2e
Feature: corpus_and_golden_actions_h2_conformance_runner_move
    Conformance Runner Move, Stage 3.2 of Phase "Corpus and Golden Actions H2" (story harness:IMPLEMENT-E2E-USING-).
    The conformance runner moved from tests/OpaNet.Conformance into the OpaNet.Conformance.Core library behind the
    preservation baselines of architecture 9.5 (move H2-conformance-core), captured off-gate at the capture commit C and
    embedded from testdata/harness-baselines/conformance/ into OpaNet.Conformance. HarnessBaselineTests compares them
    with fresh output; Core is product, reached by the harness only through OpaNet.Acceptance.ProductBridge (D-26 (d)).
    Gate provisioning: no docker, no opa binary and no network. The baselines and the corpus are embedded resources and
    OPANET_CAPTURE_BASELINES stays unset. HarnessBaselineTests runs in-process; tests/OpaNet.Conformance and the
    HarnessDependencyClosureTests of OpaNet.Acceptance.UnitTest run as child `dotnet test --no-build` processes (built
    in this configuration by this project's references) writing their TRX into a TempDirFixture. The author's replay
    runs off-gate in a scratch worktree of C (architecture 9.5); its verdict is committed beside this feature as the
    "authorReplay" section of the PR evidence (conformance-runner-move.pr-evidence.md, the scratch root of outDirectory
    redacted) and checked against the committed baselines and git on the gate. Nothing skips.

    @golden @gate
    Scenario: Conformance outcomes are byte-identical after the move
        Given the embedded "conformance-outcomes.v1.txt" captured at the capture commit C
        When HarnessBaselineTests.CompareOutcomes reruns the moved runner over the embedded corpus
        Then GoldenComparer reports match true with no normalizer
        And CompareOutcomes passes

    @golden @gate
    Scenario: Public surface changes only by the declared additions
        Given the embedded "conformance-api.v1.txt" and "conformance-api.additions.txt"
        When CompareApi describes the moved types
        Then the new surface equals the baseline plus exactly the declared lines
        And the declared lines are only "ConformanceCorpus.Load(ConformanceSource)" and the "ConformanceSource" enum
        And CompareApi passes

    @golden @gate
    Scenario: No original conformance test disappears
        Given the embedded "moved-test-inventory.v1.txt"
        When InventoryContainsBaseline describes the moved test assembly
        Then every baseline line is present
        And added tests are only logged
        And InventoryContainsBaseline passes

    @in-process @gate
    Scenario: Existing conformance tests still pass
        Given the moved runner in "OpaNet.Conformance.Core" referenced by "tests/OpaNet.Conformance"
        When tests/OpaNet.Conformance runs on the gate
        Then 0 tests fail and at least one test passes
        And skipped tests are only the rows classified by "exclusions.json" or "unsupported_builtin"

    @in-process @gate
    Scenario: The infrastructure marker cannot hide tests
        Given the moved test assembly "OpaNet.Conformance"
        When InfrastructureMarkerIsClosed reflects over it
        Then exactly "OpaNet.Conformance.HarnessBaselineCapture" and "OpaNet.Conformance.HarnessBaselineTests" carry BaselineInfrastructure
        And no type of the runner library carries BaselineInfrastructure

    @in-process @gate
    Scenario: The harness roots do not reference Core
        Given the three harness roots "OpaNetExtension", "Suite_RegoLanguage" and "AcceptanceExpected" built into the OpaNet.Acceptance.UnitTest output
        When TheHarnessRoots_DoNotReferenceConformanceCore reads each root's referenced assemblies
        Then it passes
        And no reference of the three roots is "OpaNet.Conformance.Core"

    @service-local-fs @gate
    Scenario: Core ships and loads in the product folder
        Given the "product" folder that AcceptanceProduct.targets copies beside the OpaNet.Acceptance.UnitTest output
        When TheProductClosure_LoadsInTheProductContext enumerates its OpaNet*.dll files and loads each in ProductLoadContext
        Then "OpaNet.Conformance.Core" is among them and loads in the product context
        And TheHarness_ReferencesNoProductAssembly still passes

    @golden @gate
    Scenario: The author's replay passes before review
        Given the branch head with "testdata/harness-baselines/conformance" and the capture commit C as its ancestor
        When the stage owner's off-gate run of "replay-baseline-capture.ps1 -Directory testdata/harness-baselines/conformance" is read from the PR evidence
        Then the verdict is "pass" with commit equal to capturedAtCommit and testsExecuted greater than 0
        And every file of the baseline directory matched
        And it is recorded as "authorReplay" next to the "baseline-replay" placeholder block
