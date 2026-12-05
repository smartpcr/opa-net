@story-harness:PORT-OPA-TO-.NET @phase-designer-host @stage-host-endpoints-and-lsp-bridge @setup-compose @e2e
Feature: Host Endpoints and LSP Bridge
    Stage 7.1 of Phase "Designer Host": OpaNet.Designer.Host serves /healthz, the static designer bundle with a
    single-page fallback, and the /lsp WebSocket bridge to LanguageServerSession (one JSON-RPC message per frame,
    at most 16 sessions, request failures isolated to the request).
    With OPANET_DESIGNER_HOST_URL unset (the gate) every scenario runs the real ASP.NET Core pipeline in-process on
    DesignerHostFactory (WebApplicationFactory + TestServer, in-memory transport, no socket); /lsp is reached through
    TestServer.CreateWebSocketClient(). Scenarios tagged @HostContract need no injected service, no configuration
    override and no host-global state, so when OPANET_DESIGNER_HOST_URL is set (the compose path) they run over real
    HTTP / WebSocket against that already-running host instead. Every other scenario always uses DesignerHostFactory.

    @E2E-P7-01 @A15a @designer-host @gate @HostContract
    Scenario: health endpoint
        Given the designer host started by DesignerHostFactory
        When GET "/healthz" is called
        Then the response status is 200
        And the health body has status "ok", a non-empty version and opaCapabilities "1.23.0"

    @E2E-P7-03 @A15a @designer-host @local-fs @gate
    Scenario: designer assets served
        Given a TempDirFixture web root holding "index.html" with the body:
            """
            <!doctype html><html><body><div id="root"></div></body></html>
            """
        And the web root holds "assets/app.js" with the body:
            """
            console.log('designer');
            """
        And the designer host started by DesignerHostFactory with that web root
        When GET "/", GET "/assets/app.js" and GET "/workspaces/w1" are requested
        Then every one of those responses is 200
        And "/" and "/workspaces/w1" return the index.html body
        And "/assets/app.js" has content type "text/javascript"

    @E2E-P7-04 @S4 @A15a @designer-host @gate @HostContract
    Scenario: A15a full S4 exchange
        Given the designer host started by DesignerHostFactory
        And a WebSocket client connected to "/lsp"
        When the client sends initialize
        And the client sends didOpen for "file:///workspace/roles.rego" at version 7 with the text:
            """
            package roles

            import rego.v2

            allow if {
                input.user.role == "admin"
                input.method == "GET" or input.method == "HEAD"
            }
            """
        And the client sends rego/blockModel
        Then the first rule's top group has 2 children
        When the client sends rego/applyBlockEdit inserting compare "input.user.role" "==" an empty slot at index 2 of the first rule's top group
        Then the block edit reply is "applied"
        When the client applies the returned edits locally and sends didChange for version 8
        And the client sends rego/blockModel
        Then the block model is at version 8
        And the first rule's top group has 3 children
        And child 2 of the first rule's top group is a "compare" block "input.user.role" "==" with an "empty" right operand
        And a publishDiagnostics for version 8 contains "Empty slot: choose a value"

    @E2E-P7-05 @A15a @designer-host @gate
    Scenario: request failure isolation
        Given the designer host started by DesignerHostFactory with a test-only throwing handler "test/throw" registered via ConfigureTestServices
        And a WebSocket client connected to "/lsp"
        And the client sends initialize
        And the client sends didOpen for "file:///workspace/roles.rego" at version 1 with the text:
            """
            package roles

            import rego.v2

            allow if {
                input.user.role == "admin"
                input.method == "GET" or input.method == "HEAD"
            }
            """
        When the client sends the request "test/throw"
        And the client sends textDocument/hover at line 5 character 6
        Then the "test/throw" request received a JSON-RPC error containing "test handler failure"
        And the hover succeeded on the same session
        And the WebSocket is still open
        And "opanet.lsp.request.duration" recorded exactly one "test/throw" measurement with outcome "error"

    @E2E-P7-07 @A15a @designer-host @gate
    Scenario: session limit
        Given the designer host started by DesignerHostFactory
        And 16 open "/lsp" sessions
        When a 17th WebSocket upgrade of "/lsp" is attempted
        Then the upgrade is refused with status 503
        And the same upgrade sent as a raw HTTP request to "/lsp" receives 503 with code "opanet_session_limit"
        And after one of the 16 sessions closes a new "/lsp" session initializes
