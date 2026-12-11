@story-harness:IMPLEMENT-E2E-USING- @phase-network-host-telemetry-and-store-actions-h4 @stage-designer-host-factory-move @setup-compose @e2e
Feature: network_host_telemetry_and_store_actions_h4_designer_host_factory_move
    Designer Host Factory Move, Stage 5.3 of Phase "Network Host Telemetry and Store Actions H4" (story
    harness:IMPLEMENT-E2E-USING-). DesignerHostFactory moved from tests/OpaNet.Designer.Host.Tests into the product-side
    OpaNet.TestFixtures.Designer library behind the preservation baselines of architecture 9.5 (move
    H4-designer-host-factory), captured off-gate at the capture commit C and embedded from
    testdata/harness-baselines/designer-host/ into OpaNet.Designer.Host.Tests. HarnessBaselineTests compares them with
    fresh output; OpaNet.TestFixtures, which the harness loads, keeps no designer reference (D-33 (a)).
    Gate provisioning: no docker, no socket and no service. HarnessBaselineTests runs in-process from the built
    OpaNet.Designer.Host.Tests; the factory serves on ASP.NET Core TestServer (in memory) and every probe root is a
    TempDirFixture. tests/OpaNet.Designer.Host.Tests and the HarnessDependencyClosureTests and FixtureAssemblyReferenceTests
    of OpaNet.Acceptance.UnitTest run as child `dotnet test --no-build` processes (built in this configuration by this
    project's references) writing their TRX into a TempDirFixture. The two Stage 5.2 scenarios are replayed step by step,
    from the committed designer-host-capture-tooling.feature, through that feature's own bindings. The moved source and
    the git history are read from the checkout. OPANET_CAPTURE_BASELINES stays unset. Nothing skips.

    @golden @gate
    Scenario: Factory behaviour is byte-identical after the move
        Given the embedded "designer-host-factory-behavior.v1.txt" captured at the capture commit C
        And DesignerHostFactory compiled into "OpaNet.TestFixtures.Designer", not into "OpaNet.Designer.Host.Tests"
        When HarnessBaselineTests reruns the probe against the moved factory under a TempDirFixture root
        Then GoldenComparer reports match true with no normalizer
        And HarnessBaselineTests.CompareBehavior passes

    @golden @gate
    Scenario: Moved source differs only by namespace
        Given the embedded "designer-host-factory.premove.cs.txt" captured at the capture commit C
        When the test reads the moved "tests/OpaNet.TestFixtures.Designer/DesignerHostFactory.cs" from the checkout and replaces only its namespace line
        Then the bytes are equal after line-ending normalisation
        And the only line that differs is "namespace OpaNet.Designer.Host.Tests;" against "namespace OpaNet.TestFixtures.Designer;"
        And HarnessBaselineTests.CompareSource passes

    @service-designer-host @gate
    Scenario: Existing designer tests still pass
        Given the moved factory referenced by "tests/OpaNet.Designer.Host.Tests"
        When tests/OpaNet.Designer.Host.Tests runs on the gate
        Then 0 tests fail and at least one test passes
        And InventoryContainsBaseline passes and finds every original test of "moved-test-inventory.v1.txt"
        And every original test of the inventory ran in that run without failing

    @service-local-fs @gate
    Scenario: The Stage 5.2 capture scenario holds after the move
        Given the moved factory and the retargeted HarnessBaselineCapture.SourcePath()
        When the Stage 5.2 "Capture is deterministic" E2E scenario runs on the gate
        Then every step of it passes, in the feature's order
        And it checked DesignerHostFactory in "OpaNet.TestFixtures.Designer", none in "OpaNet.TestFixtures" and the capture in "OpaNet.Designer.Host.Tests"
        And it checked the four files non-empty and byte-equal across two runs
        And it checked HarnessBaselineCapture.CurrentSourcePath against the feature's "tests/OpaNet.TestFixtures.Designer/DesignerHostFactory.cs"
        And a fresh source baseline equals that moved file byte for byte

    @service-designer-host @gate
    Scenario: The Stage 5.2 probe scenario holds after the move
        Given the moved factory
        When the Stage 5.2 "Probe exercises every factory branch" E2E scenario runs on the gate
        Then every step of it passes, in the feature's order
        And BaselineSentinel is in DesignerHostBehaviorProbe's assembly and not in DesignerHostFactory's
        And the probe still emits all nine keys with "services.sentinel" "same-instance"

    @golden @gate
    Scenario: The committed designer baselines keep their provenance
        Given the branch head with "testdata/harness-baselines/designer-host" and the capture commit C as its ancestor
        When HarnessBaselineTests.MetaMatchesFiles runs
        Then it passes
        And movedPaths equals [HarnessBaselineTests.PreMoveSourcePath], which equals HarnessBaselineCapture.MovedSourcePath "tests/OpaNet.Designer.Host.Tests/DesignerHostFactory.cs"
        And each entry's captureTest is "CaptureDesignerHostFactoryBaselines"
        And every embedded file's SHA-256 equals its entry's sha256

    @service-local-fs @gate
    Scenario: The harness closure tests pass unchanged after the move
        Given the gate build of "OpaNet.Acceptance.UnitTest" and "OpaNet.Acceptance.MsTest", which completes with no "NU1107" or "MSB3277"
        And HarnessDependencyClosureTests unchanged since the capture commit C
        When the HarnessDependencyClosureTests class runs, enumerating the "product" folder and loading the referenced assemblies from the build output
        Then every test of the class passes, "TheHarness_ReferencesNoProductAssembly" included

    @in-process @gate
    Scenario: The loaded fixture assembly carries no designer reference
        Given the "OpaNet.TestFixtures" assembly already loaded in the UnitTest process
        When a test reads its GetReferencedAssemblies() metadata
        Then it names none of these assemblies
            | assembly                         |
            | OpaNet.Designer.Host             |
            | OpaNet.TestFixtures.Designer     |
            | Microsoft.AspNetCore.Mvc.Testing |
            | JsonSchema.Net                   |
