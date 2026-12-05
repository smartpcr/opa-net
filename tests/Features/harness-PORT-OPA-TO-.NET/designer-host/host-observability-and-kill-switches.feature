@story-harness:PORT-OPA-TO-.NET @phase-designer-host @stage-host-observability-and-kill-switches @setup-compose @e2e
Feature: Host Observability and Kill Switches
    Stage 7.3 of Phase "Designer Host": the Designer:EvalEnabled and Designer:CanvasEnabled kill switches are
    config-only rollbacks, and the host exports the opanet.lsp.sessions.active gauge and propagates W3C trace context
    into rego.eval (A18).
    None of these scenarios is @HostContract: each needs an in-memory configuration override or a MeterListener /
    ActivityListener on the host's own meters, which the published container cannot accept. They always run the real
    ASP.NET Core pipeline in-process on DesignerHostFactory (TestServer, in-memory transport, no socket), whether or
    not OPANET_DESIGNER_HOST_URL is set.

    @E2E-P7-16 @S6 @A15a @designer-host @gate
    Scenario: eval kill switch
        Given the designer host started by DesignerHostFactory with the in-memory configuration override "Designer:EvalEnabled" = "false"
        When the kill-switch eval request runs "data.authz.allow" with input {"user":{"admin":true}} and the module "authz.rego":
            """
            package authz

            allow if input.user.admin == true
            """
        Then the kill-switch eval response is 503 with code "opanet_eval_disabled"
        And the same eval request against a default-configured DesignerHostFactory returns 200 with results[0] true

    @E2E-P7-14 @A15a @designer-host @gate
    Scenario: canvas kill switch advertised
        Given the designer host started by DesignerHostFactory with the in-memory configuration override "Designer:CanvasEnabled" = "false"
        And a kill-switch LSP session connected to "/lsp"
        When the kill-switch LSP session sends initialize
        Then the initialize result's experimental capabilities report canvasEnabled false
        And after didOpen of "file:///workspace/authz.rego" the kill-switch LSP session's rego/blockModel is refused with RequestFailed
        And a default-configured DesignerHostFactory advertises canvasEnabled true

    @E2E-P7-15 @A18 @designer-host @gate
    Scenario: A18 host metrics
        Given the designer host started by DesignerHostFactory with default configuration and no overrides
        And a MeterListener on the host's "opanet.lsp.sessions.active" instrument
        When a kill-switch LSP session opens on "/lsp" and initializes
        Then "opanet.lsp.sessions.active" has recorded exactly +1
        When the kill-switch LSP session closes
        Then "opanet.lsp.sessions.active" records +1 then -1
        And a traced eval request with a traceparent header yields a "rego.eval" activity on the same trace id
