@story-harness:PORT-OPA-TO-.NET @phase-designer-host @stage-workspace-store-and-eval-api @setup-compose @e2e
Feature: Workspace Store and Eval API
    Stage 7.2 of Phase "Designer Host": POST /api/v1/eval evaluates unsaved buffers (optionally over a saved workspace)
    and maps every outcome to a contracted status code; /api/v1/workspaces reads and writes real files through
    FileSystemWorkspaceStore with strong etags, If-Match and path confinement.
    With OPANET_DESIGNER_HOST_URL unset (the gate) every scenario runs the real ASP.NET Core pipeline in-process on
    DesignerHostFactory (TestServer, in-memory transport, no socket). @HostContract scenarios need no injected service,
    no configuration override beyond the per-test workspace root and no host-global state, so on the compose path they
    run over real HTTP against the already-running host, with each workspace a fresh directory under
    OPANET_E2E_FS_ROOT. The timeout scenario injects a FakeTimeProvider and a blocking builtin, so it always uses
    DesignerHostFactory.

    @E2E-P7-08 @S6 @A15a @designer-host @gate @HostContract
    Scenario: eval success with trace
        Given the designer host started by DesignerHostFactory with an in-memory workspace store
        And a host workspace whose saved "authz.rego" is:
            """
            package authz

            allow := false
            """
        When POST "/api/v1/eval" runs "data.authz.allow" over that workspace with trace "full", input {"user":{"admin":true}} and the unsaved module "authz.rego":
            """
            package authz

            allow if input.user.admin == true
            """
        Then the API response status is 200
        And results[0] is true
        And the trace is non-empty
        And the eval body carries metrics and durationMs

    @E2E-P7-09 @S6 @A15a @designer-host @gate @HostContract
    Scenario: slots block eval
        Given the designer host started by DesignerHostFactory with default configuration
        When POST "/api/v1/eval" runs "data.authz.allow" with the module "authz.rego":
            """
            package authz

            allow if input.user.role == __slot_3__
            """
        Then the API response status is 422
        And every error has code "rego_unsafe_var_error" and the first error is located in "authz.rego"

    @E2E-P7-16 @S6 @A15a @designer-host @gate
    Scenario: timeout
        Given the designer host started by DesignerHostFactory with a FakeTimeProvider and the test-only blocking builtin "test.block" registered via ConfigureTestServices
        When POST "/api/v1/eval" runs "data.t.allow" with timeoutMs 100 and the module "t.rego":
            """
            package t

            allow if test.block()
            """
        And the blocking builtin has been entered
        And the FakeTimeProvider is advanced by 99 ms
        Then the eval request is still pending
        When the FakeTimeProvider is advanced by 1 ms
        Then the API response status is 408
        And the API body has code "eval_cancel_error"

    @E2E-P7-11 @A15b @designer-host @local-fs @gate @HostContract
    Scenario: A15b etag on real files
        Given the designer host started by DesignerHostFactory with Workspace:Root on a TempDirFixture
        And an empty host workspace on disk
        When "authz.rego" is PUT with the content "package authz\n\nallow := false\n" and no If-Match
        Then that PUT returns 201 with etag E1
        When "authz.rego" is PUT with the content "package authz\n\nallow := true\n" and If-Match E1
        Then that PUT returns 200 with etag E2 different from E1
        When "authz.rego" is PUT with the content "package authz\n\nallow := 42\n" and If-Match E1
        Then that PUT returns 412 with code "opanet_etag_mismatch"
        And "authz.rego" on disk holds "package authz\n\nallow := true\n"
        And the workspace file list is exactly "authz.rego" with etag E2
        And after the host workspace is disposed its directory no longer exists

    @E2E-P7-12 @A15b @designer-host @local-fs @gate @HostContract
    Scenario: path confinement
        Given the designer host started by DesignerHostFactory with Workspace:Root on a TempDirFixture
        And an empty host workspace on disk
        When "..%2Fescape-{g}.rego" is PUT raw into the workspace
        Then the API response status is 400
        And the API body has code "opanet_invalid_path"
        And "escape-{g}.rego" does not exist next to or above the workspace directory
        And the workspace directory is still empty
