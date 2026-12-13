@story-harness:IMPLEMENT-E2E-USING- @phase-integration-fixtures-h6 @stage-application-authorization-fixtures @setup-compose @e2e
Feature: integration_fixtures_h6_application_authorization_fixtures
    Application Authorization Fixtures, Stage 7.2 of Phase "Integration Fixtures H6" (story harness:IMPLEMENT-E2E-USING-).
    testdata/integration/authz holds the policy (app.rego, package app.authz) and the users, roles, groups and permissions
    (data.json) that the stage-h6 cases of suite 28 (AUTH-001, -002, -004, -005, -007, -011; AUTH-013 and -014 until
    Stage 7.4 moved them to stage-pg-06 under HC-23) copy with
    fixture.copy, and IntegrationFixtureTests (OpaNet.Acceptance.UnitTest) proves that the policy compiles through
    RegoEngineBuilder with OpaNet's registered builtins only, that every path those cases copy or name exists, and that
    the policy, copied into a workspace, allows and denies as the cases expect (ES-7.02).
    Gate provisioning: no docker, no identity provider and no service. The checkout is read read-only (service:repo-tree);
    the built OpaNet.Acceptance binding, its Smartpcr.BddSuite runtime and the OpaNet.Acceptance.UnitTest helpers
    (IntegrationFixtureTests, GuardSuite, GuardRules, FakeActionRequest, CatalogShape) are loaded from
    OpaNet.Acceptance.UnitTest's output folder, and the real IntegrationFixtureTests methods and the case.*, fixture.*,
    engine.build and engine.eval handlers run in-process. Case workspaces are TempDirFixtures (service:local-fs), under
    OPANET_E2E_FS_ROOT when it is set and the OS temp directory otherwise. Nothing skips.

    @repo-tree @gate @ES-7.02
    Scenario: Authorization fixtures compile
        Given the checked-out "testdata/integration/authz" holds the policies "app.rego" and the data "data.json"
        When IntegrationFixtureTests compiles every policy
        Then the "authz" policies build through "engine.build" with ok true, 0 errors and 0 missing builtins
        And the "authz" build profile holds the builtins "sprintf, object.get, sort, count" the policy calls
        And every committed fixture directory under "testdata/integration" builds with ok true and 0 errors
        And every path the "stage-h6" cases of suite "28-application-and-authorization-integration" copy or name exists under "testdata/integration/authz"

    @local-fs @gate @ES-7.02
    Scenario: Authorization fixtures evaluate as the cases expect
        Given a case workspace into which "fixture.copy" copies "testdata/integration/authz" as "authz"
        And "engine.build" builds an engine from "authz/app.rego" with data "authz/data.json" with ok true and 0 errors
        When "engine.eval" evaluates "data.app.authz.allow" for these inputs of case "AUTH-001":
            | user  | action | type | tenant | expected |
            | alice | write  | docs | t1     | true     |
            | bob   | write  | docs | t1     | false    |
        Then the results are true and false, each defined and with no error
        And suite "28-application-and-authorization-integration" case "AUTH-001" evaluates those inputs and asserts the same results
        And "case.end" removes that case's workspace
        And IntegrationFixtureTests' own check "AuthorizationFixtures_CopiedIntoAWorkspace_AllowAndDenyAsTheStageH6CasesExpect" passes

    @local-fs @gate @ES-7.02
    Scenario: An explicit denial takes precedence over every grant
        Given a case workspace into which "fixture.copy" copies "testdata/integration/authz" as "authz"
        And "engine.build" builds an engine from "authz/app.rego" with data "authz/data.json" with ok true and 0 errors
        When "engine.eval" evaluates "data.app.authz.decision" for these inputs:
            | input                                                                            | reasons                 |
            | { user: erin, action: write, resource: { type: docs, tenant: t1 } }              | user "erin" is blocked  |
            | { action: read, resource: { type: docs, tenant: t1 } }                           | missing identity        |
            | { user: mallory, action: read, resource: { type: docs, tenant: t1 } }            | unknown user "mallory"  |
            | { user: alice, action: update, resource: { type: docs, owner: alice, tenant: t2 } } | cross-tenant access  |
            | { user: alice, action: write, resource: { type: docs } }                         | cross-tenant access     |
        Then every decision has allow false and exactly its listed reasons, with no error
        And "case.end" removes that case's workspace
        And IntegrationFixtureTests' own check "AuthorizationDecision_ExplicitDenialsTakePrecedenceOverEveryGrant" passes
