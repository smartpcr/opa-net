@story-harness:PORT-OPA-TO-.NET @phase-web-designer @stage-designer-shell-and-monaco-editor @setup-inline @e2e
Feature: Designer Shell and Monaco Editor
    Stage 8.1 of Phase "Web Designer": the web/designer single-page app (React + Monaco through monaco-languageclient)
    opens one shared JSON-RPC connection to ws://<host>/lsp, initializes it with
    initializationOptions { workspaceId, defaultRegoVersion: 2 }, reconnects and replays didOpen after close code 1011,
    loads and saves workspace files through /api/v1/workspaces with etags, and is compiled into the designer host's
    wwwroot by `dotnet publish src/OpaNet.Designer.Host -c Release -p:BuildDesigner=true`.
    The three in-process scenarios run QA-owned Vitest + jsdom specs (web-designer/vitest/*.e2e.test.ts[x]) against the
    real web/designer modules with the browser globals WebSocket and fetch stubbed, so the production default socket
    factory and fetch wiring are exercised. Each spec records what it observed to a JSON file that these steps assert.
    node_modules is restored with `npm ci` from the committed package-lock.json when it is absent (pre-test bootstrap).
    Strong etags are written without their quotes: etag "v1" is the header value "v1" in double quotes.

    @E2E-P8-01 @web-designer @in-process @gate
    Scenario: initialize options
        Given the designer node_modules restored by npm ci
        And a mocked browser WebSocket
        And the open workspace "ws-e2e-orders"
        When the editor adapter starts against "ws://designer.test/lsp"
        Then exactly one WebSocket was opened, to "ws://designer.test/lsp"
        And the first JSON-RPC message is "initialize"
        And its initializationOptions.defaultRegoVersion is 2
        And its initializationOptions.workspaceId is "ws-e2e-orders"
        And the session became ready and the second message is "initialized"

    @E2E-P8-02 @web-designer @in-process @gate
    Scenario: reconnect replays documents
        Given the designer node_modules restored by npm ci
        And a mocked browser WebSocket
        And the open workspace "w"
        And an open Monaco model "policies/authz.rego" with the text:
            """
            package authz

            allow if input.user.admin
            """
        And an open Monaco model "policies/roles.rego" with the text:
            """
            package roles

            default allow := false
            """
        And after connecting, "policies/authz.rego" is edited to:
            """
            package authz

            allow if input.user.admin
            allow if input.user.role == "owner"
            """
        When the mocked socket closes with code 1011
        Then the client opened a second WebSocket
        And the second socket's messages are "initialize", "initialized", "textDocument/didOpen", "textDocument/didOpen"
        And didOpen was sent for "policies/authz.rego" with its current text and version
        And didOpen was sent for "policies/roles.rego" with its current text and version
        And the first socket received no didOpen replay
        And the session is ready again

    @E2E-P8-03 @web-designer @in-process @gate
    Scenario: save conflict surfaced
        Given the designer node_modules restored by npm ci
        And a mocked fetch serving workspace "w1" with "policies/authz.rego" at etag "v1" and the text:
            """
            package authz
            """
        And the mocked PUT of "policies/authz.rego" returns 412 with code "opanet_etag_mismatch"
        And the file list is rendered and "policies/authz.rego" is opened and edited to:
            """
            package authz

            allow if input.user.admin
            """
        When the user clicks save on "policies/authz.rego"
        Then exactly one PUT was sent with If-Match "v1" and the edited text as its body
        And the file list shows "policies/authz.rego" with status "conflict"
        And the file list item shows the text "conflict" and an alert
        And the buffer of "policies/authz.rego" still holds the edited text
        And the last saved text and etag "v1" of "policies/authz.rego" are unchanged
        And no request re-read "policies/authz.rego" after the PUT

    @E2E-P8-04 @web-designer @local-fs @gate
    Scenario: published host contains the designer
        Given the CI workflow runs "dotnet publish src/OpaNet.Designer.Host -c Release -p:BuildDesigner=true -o artifacts/designer-host" and the assertion step on the Release-ubuntu leg
        And "dotnet publish src/OpaNet.Designer.Host -c Release -p:BuildDesigner=true -o artifacts/designer-host" has run from the repository root
        When the CI assertion step inspects "artifacts/designer-host"
        Then "wwwroot/index.html" exists and hosts the designer root element
        And index.html references at least one "assets/*.js" file
        And every "assets/*.js" and "assets/*.css" file index.html references exists in "wwwroot/assets"
