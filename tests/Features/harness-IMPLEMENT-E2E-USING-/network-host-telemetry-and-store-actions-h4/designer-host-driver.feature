@story-harness:IMPLEMENT-E2E-USING- @phase-network-host-telemetry-and-store-actions-h4 @stage-designer-host-driver @setup-compose @e2e
Feature: network_host_telemetry_and_store_actions_h4_designer_host_driver
    Designer Host Driver, Stage 5.4 of Phase "Network Host Telemetry and Store Actions H4" (story
    harness:IMPLEMENT-E2E-USING-). host.start, host.request, host.lsp and host.stop drive the designer host: mode
    testServer runs it in memory through DesignerHostFactory on TestServer (no socket), loaded from the product\ folder
    by ProductLoadContext; mode process runs the published OpaNet.Designer.Host.dll on 127.0.0.1:0 and fails before any
    process starts when the host is not published. A case runs one host, registered on its ResourceStack, so case.end
    closes its LSP sessions and stops it.
    Gate provisioning: no docker and no service. The built OpaNet.Acceptance binding and its Smartpcr.BddSuite runtime
    are loaded from OpaNet.Acceptance.UnitTest's output folder and the real case.*, fixture.workspace and host.* handlers
    run in-process. The process scenario publishes the host into a TempDirFixture folder with `dotnet publish --no-build`
    (as acceptance-process publishes it to artifacts/designer-host) and runs the ci-only HostDriverProcessIntegrationTests
    class in a child `dotnet test --no-build`; the closure scenario reads the gate build's own output, read-only. Fake
    time only (NG-8): no assertion depends on the wall clock. Nothing skips.

    @service-designer-host @gate
    Scenario: Request through the in-memory host
        Given an AcceptanceRun with case "host-healthz" begun through "case.begin"
        And a workspace from "fixture.workspace" holding "policy.rego"
        And "host.start" ran with "mode: testServer"
        When "host.request" sends "GET /healthz"
        Then the capture has status 200
        And "json.status" equals "ok" with a non-empty "json.version" and "json.opaCapabilities"
        And "/healthz" is the route "src/OpaNet.Designer.Host/Program.cs" maps to "HealthResponse"
        And the "host.start" capture is started true on an in-memory host with that workspace as its root and no pid
        And "case.end" reports no leaks

    @service-designer-host @gate
    Scenario: LSP session opens and closes
        Given an AcceptanceRun with case "host-lsp" begun through "case.begin"
        And "host.start" ran with "mode: testServer"
        When "host.lsp" runs "initialize" on session "s1"
        And "host.lsp" closes session "s1" with "shutdown"
        Then the "initialize" capture shows the server capabilities and no error
        And the "shutdown" capture reports close code 1000 and the host holds no open LSP session
        And "case.end" reports no leaks

    @service-local-fs @gate
    Scenario: The designer fixture ships only on the product side
        Given the "product" folder that "AcceptanceProduct.targets" copies beside the "OpaNet.Acceptance.UnitTest" output
        When the closure test reads it and the loaded harness roots' GetReferencedAssemblies()
        Then "product" holds "OpaNet.TestFixtures.Designer.dll" and "OpaNet.Designer.Host.dll"
        And the output root holds "OpaNet.Designer.Host.deps.json" but not "OpaNet.TestFixtures.Designer.dll"
        And no harness root references "OpaNet.TestFixtures.Designer" or "OpaNet.Designer.Host"
        And "HostDriverTests.DesignerFixture_ShipsOnlyOnTheProductSide" passes in a child "dotnet test --no-build" of "OpaNet.Acceptance.UnitTest"

    @service-designer-host @gate
    Scenario: Host services carry test builtins and auto-advancing time
        Given an AcceptanceRun with case "host-services" begun through "case.begin"
        And "host.start" ran with "mode: testServer" and services "{ timeProvider: fake, autoAdvanceMs: 100, customBuiltins: [{ name: test.ok, decl: { args: [], result: boolean }, behavior: return, returns: true }] }"
        When "host.request" posts "POST /api/v1/eval" with a module whose rule calls "test.ok()"
        Then the status is 200 and the result is true
        And "json.durationMs" is at least 100 and a whole multiple of 100
        When "host.stop" runs
        And a control "host.start" ran with "mode: testServer" and services "{ timeProvider: fake, customBuiltins: [{ name: test.ok, decl: { args: [], result: boolean }, behavior: return, returns: true }] }"
        And "host.request" posts the same request to the control host
        Then the status is 200 and the result is true
        And only then is "json.durationMs" asserted equal to 0
        And after "host.stop", a host started with services "{ timeProvider: fake }" answers the same request 422 with no "json.durationMs"
        And "host.start" with services "{ autoAdvanceMs: 100 }" fails the step naming "services.autoAdvanceMs"
        And "case.end" reports no leaks

    @service-designer-host @gate
    Scenario: Stop allows a restart and a cleanup stop
        Given an AcceptanceRun with case "host-restart" begun through "case.begin"
        And "host.start" ran with "mode: testServer"
        When "host.stop" runs
        And "host.start" runs
        And "host.request" sends "GET /healthz"
        And "host.stop" runs
        And "host.stop" runs
        Then the second "host.start" captures started true on a new host that answered "GET /healthz" with 200
        And the last "host.stop" is a no-op capturing the previous exitCode with durationMs 0
        And "case.end" reports no leaks
        And "host.stop" in a fresh case "host-never-started" that started no host fails the step naming "no designer host was started in this case"

    @service-designer-host @gate
    Scenario: Waiting for diagnostics before initialize fails at once
        Given an AcceptanceRun with case "host-lsp-early" begun through "case.begin"
        And "host.start" ran with "mode: testServer"
        When "host.lsp" sends "textDocument/didOpen" with waitForNotification "textDocument/publishDiagnostics" on session "early" that never sent "initialize"
        Then the step fails naming the session "early" and "initialize"
        And it failed as a step failure before its step timeout fired, not as a timeout
        And session "early" is still open and not initialized
        And "case.end" reports no leaks
        And session "early" was closed by "case.end"

    @in-process @gate
    Scenario: Process mode fails fast without a published host
        Given an AcceptanceRun whose "OPANET_DESIGNER_HOST_DIR" names an empty folder, with case "host-process-missing" begun through "case.begin"
        When "host.start" runs with "mode: process" and no published host
        Then ActionException.Failed names the missing host path "OpaNet.Designer.Host.dll" in that folder
        And no child process was started
        And "case.end" reports no leaks with nothing disposed

    @service-designer-host-process @gate
    Scenario: Process mode serves on loopback in CI
        Given the published host, from "dotnet publish src/OpaNet.Designer.Host --no-build" into a TempDirFixture folder as "acceptance-process" publishes it
        And "HostDriverProcessIntegrationTests" is a test class tagged "ci-only"
        When "HostDriverProcessIntegrationTests" runs in a child "dotnet test --no-build" with "OPANET_DESIGNER_HOST_DIR" set to the published host
        And an AcceptanceRun on the published host with case "host-process" starts "mode: process" and requests "GET /healthz"
        Then every "HostDriverProcessIntegrationTests" test passed
        And the base address is "127.0.0.1" with an OS-assigned port and a pid
        And the status is 200 and "json.status" equals "ok"
        And "case.end" reports no leaks
