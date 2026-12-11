@story-harness:IMPLEMENT-E2E-USING- @phase-network-host-telemetry-and-store-actions-h4 @stage-designer-host-capture-tooling @setup-compose @e2e
Feature: network_host_telemetry_and_store_actions_h4_designer_host_capture_tooling
    Designer Host Capture Tooling, Stage 5.2 of Phase "Network Host Telemetry and Store Actions H4" (story
    harness:IMPLEMENT-E2E-USING-). DesignerHostFactory lives in OpaNet.TestFixtures.Designer since Stage 5.3 (move
    H4-designer-host-factory, architecture 9.5, D-33); DesignerHostBehaviorProbe exercises every branch of the factory's ConfigureWebHost and
    ConnectLspAsync on TestServer and describes them as nine ordinal-sorted "key<TAB>value" lines, with paths written
    relative to the probe root as <root>/... HarnessBaselineCapture.CaptureDesignerHostFactoryBaselines writes the four
    preservation baselines (behaviour, pre-move source, namespace-neutral API, moved-test inventory) twice and proves the
    two runs byte-equal; with OPANET_CAPTURE_BASELINES set it writes them into that directory instead of a temp one.
    Gate provisioning: no docker, no socket and no service. The probe and the capture run in-process from the built
    OpaNet.Designer.Host.Tests, the factory from the built OpaNet.TestFixtures.Designer (D-26 (c), D-33 (c)); the host
    runs on ASP.NET Core TestServer (in memory). The probe roots and OPANET_CAPTURE_BASELINES directories the steps create
    are TempDirFixtures under OPANET_E2E_FS_ROOT when set, else the OS temp directory. The capture's own scratch output
    directory (the gate run's and each rerun's) and the probe roots inside each capture are TempDirFixtures it creates
    itself, always under the OS temp directory. Nothing skips.

    @service-designer-host @gate
    Scenario: Probe exercises every factory branch
        Given a TempDirFixture as the probe root
        And the probe's DesignerHostFactory is built with the sentinel setting "Harness:Sentinel" = "s-1", the web root "<root>/web", the workspace root "<root>/ws" and a BaselineSentinel registered through configureTestServices
        When DesignerHostBehaviorProbe runs under that probe root
        Then it emits all nine keys, each once, as ordinal-sorted key-tab-value lines with LF line ends
        And the keys carry these values
            | key                               | value                                      |
            | default.settings.Harness:Sentinel | <null>                                     |
            | default.webRootIsProjectWwwroot   | true                                       |
            | lsp.connect                       | Open Closed /lsp                           |
            | services.sentinel                 | same-instance                              |
            | settings.Harness:Sentinel         | s-1                                        |
            | settings.Workspace:Root           | <root>/ws                                  |
            | static.probe                      | 200 <sha256 of probe.txt>                  |
            | staticWebAssets                   | <root>/web/no.staticwebassets.runtime.json |
            | webRoot                           | <root>/web                                 |
        And the probe text names no absolute path of the probe root
        And a second probe root gives byte-identical text
        And DesignerHostFactory serves through an in-memory TestServer, so the probe opened no socket

    @service-local-fs @gate
    Scenario: Capture is deterministic
        Given the DesignerHostFactory in "OpaNet.TestFixtures.Designer", the capture in "OpaNet.Designer.Host.Tests", and no DesignerHostFactory in "OpaNet.TestFixtures"
        And "OPANET_CAPTURE_BASELINES" unset, as on the gate
        When CaptureDesignerHostFactoryBaselines runs on the gate
        Then it passes and logs each of the four baseline files with a non-zero size, written into a temp directory
        When CaptureDesignerHostFactoryBaselines runs twice more with "OPANET_CAPTURE_BASELINES" set to a new TempDirFixture directory each time
        Then both runs pass and each directory holds exactly these four non-empty files
            | file                                  |
            | designer-host-factory-behavior.v1.txt |
            | designer-host-factory.premove.cs.txt  |
            | designer-host-factory-api.v1.txt      |
            | moved-test-inventory.v1.txt           |
        And each file is byte-equal across the two runs and has the size and SHA-256 the gate run logged
        And the source baseline is a byte copy of "tests/OpaNet.TestFixtures.Designer/DesignerHostFactory.cs" and the other three are UTF-8 without a BOM with LF line ends
        And the behaviour baseline lists the probe's nine keys with webRoot "<root>/web", services.sentinel "same-instance" and lsp.connect "Open Closed /lsp"
        And the API baseline writes every moved type as "<ns>.<name>", including "<ns>.DesignerHostFactory"
        And the moved-test inventory lists "OpaNet.Designer.Host.Tests.DesignerHostBehaviorProbeTests.Probe_EmitsEveryKeyWithTheValueOfEachFactoryBranch" and leaves out the infrastructure class "OpaNet.Designer.Host.Tests.HarnessBaselineCapture"
