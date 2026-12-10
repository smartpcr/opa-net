@story-harness:IMPLEMENT-E2E-USING- @phase-corpus-and-golden-actions-h2 @stage-conformance-capture-tooling @setup-compose @e2e
Feature: corpus_and_golden_actions_h2_conformance_capture_tooling
    Conformance Capture Tooling, Stage 3.1 of Phase "Corpus and Golden Actions H2" (story harness:IMPLEMENT-E2E-USING-).
    The preservation baselines of the conformance runner move (architecture 9.5) are captured by
    HarnessBaselineCapture.CaptureConformanceBaselines, which writes conformance-outcomes.v1.txt, conformance-api.v1.txt
    and moved-test-inventory.v1.txt twice and proves the two runs byte-equal. TestInventory lists every test method
    except those of a [BaselineInfrastructure] class and compares by containment. GoldenComparer never throws on a
    mismatch. scripts/replay-baseline-capture.ps1 (off-gate) fails a capture that executed nothing, and its Pester file
    runs on the gate in the build.yml "Test verify-packages script" step.
    Gate provisioning: no docker, no opa binary and no network. OPANET_CAPTURE_BASELINES stays unset, so the capture
    writes into a TempDirFixture; the corpus is embedded. The inventory samples are emitted in memory. Pester 5 runs as
    a child pwsh process with TestDrive: and a TestDrive: git repository (git on PATH); the build.yml step runs from a
    TempDirFixture (under OPANET_E2E_FS_ROOT when set, else the OS temp directory) so -CI writes testResults.xml there.
    Nothing skips.

    @service-local-fs @gate
    Scenario: Capture tooling is deterministic
        Given the moved conformance runner in "OpaNet.Conformance.Core", captured from "OpaNet.Conformance", with "OPANET_CAPTURE_BASELINES" unset
        When CaptureConformanceBaselines runs on the gate
        Then it passes and logs each of the three baseline files with a non-zero size, written into a temp directory
        And the three baseline files exist, are non-empty and are byte-equal across its two internal runs
        And the moved-test inventory leaves out the infrastructure class "OpaNet.Conformance.HarnessBaselineCapture"

    @in-process @gate
    Scenario: Inventory excludes infrastructure and catches a renamed test
        Given in-memory sample types where the test class "Sample.Capture" carries BaselineInfrastructure
        And the test method "Sample.SampleTests.Beta" is renamed to "Gamma" between two descriptions
        When TestInventory.Describe and the containment rule run
        Then "Sample.Capture" is absent from both descriptions
        And the renamed test "Sample.SampleTests.Beta" is reported missing
        And no other test is reported missing

    @in-process @gate
    Scenario: GoldenComparer reports a diff without throwing
        Given expected "a\nb\n" and actual "a\r\nb\n"
        When GoldenComparer.Compare runs with no normalizer
        Then it returns match false with a diff naming line 1
        When GoldenComparer.Compare runs with normalize "eol"
        Then it returns match true with an empty diff

    @service-local-fs @gate
    Scenario: Replay rejects a run that executed nothing
        Given a sample "capture.trx" with 0 executed tests under TestDrive:
        When the Pester test runs the replay's TRX check
        Then the verdict is "fail" with testsExecuted 0
        And the replay script's own zero-test case fails its verdict with testsExecuted 0

    @service-local-fs @gate
    Scenario: The gate runs the replay's Pester file
        Given build.yml after this stage
        When the "ubuntu-latest" Release leg runs the "Test verify-packages script" step
        Then its Invoke-Pester call includes "scripts/tests/replay-baseline-capture.Tests.ps1"
        And the step passes with 0 failed tests
        And the passing tests include the non-ancestor case on the TestDrive: fixture repository
