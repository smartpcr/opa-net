@story-harness:IMPLEMENT-E2E-USING- @phase-cli-bundle-and-key-actions-h3 @stage-cli-and-bundle-drivers @setup-compose @e2e
Feature: cli_bundle_and_key_actions_h3_cli_and_bundle_drivers
    CLI and Bundle Drivers, Stage 4.2 of Phase "CLI, Bundle and Key Actions H3" (story harness:IMPLEMENT-E2E-USING-).
    CliDriver backs cli.run over CliApp.Run(args, CliRunContext) with a StringConsole and an InMemoryFileSystemView (a
    case without a workspace) or a PhysicalFileSystemView of the case workspace; it captures exitCode, stdout, stderr
    and json. BundleDriver backs bundle.write over BundleWriter and bundle.read over BundleReader; bundle.sign,
    bundle.applyDelta and a verifying bundle.read fail with ActionException.Failed until PG-21, never a fabricated
    result (R-12). ES-4.02's observable environment check is two cli.run steps of BLT-038, which stays pending under
    stage-pg-13 (D-21 (c)).
    Gate provisioning: no docker, no child process, no network and no service. The real case.*, fixture.workspace,
    cli.run and bundle.* handlers and CliDriver run in the test process, loaded from OpaNet.Acceptance.UnitTest's
    output folder, with an AcceptanceRun whose case workspaces are TempDirFixture directories (under OPANET_E2E_FS_ROOT
    when set, else the OS temp directory); the ledger check reads the checkout read-only. Nothing skips.

    @in-process @gate
    Scenario: cli.run evaluates in memory
        Given a case begun without a workspace
        And an in-memory file view holding module "p.rego" with "package p\n\nallow if true\n"
        And cli.run of "eval --format json -d p.rego data.p.allow"
        When cli.run runs over the in-memory file view
        Then the cli.run capture has exitCode 0 and an empty stderr
        And the cli.run capture's json.result[0].expressions[0].value is true

    @service-local-fs @gate @ES-4.04
    Scenario: cli.run with files reads the workspace
        Given a case begun with a fixture.workspace
        And the workspace holds "policy.rego" with "package p\n\nallow if true\n"
        And cli.run of "check policy.rego"
        When cli.run runs through its handler
        Then the cli.run capture has exitCode 0 and an empty stderr
        When case.end runs
        Then case.end reports no leaked resources and the workspace no longer exists

    @service-local-fs @gate @ES-4.05
    Scenario: Bundle round trip on disk
        Given a case begun with a fixture.workspace
        And bundle.write of modules "authz/allow.rego" and "authz/deny.rego" and data {"authz":{"admins":["alice"]}} to "bundle.tar.gz"
        When bundle.write runs
        And bundle.read of "bundle.tar.gz" runs
        Then bundle.write wrote "bundle.tar.gz" in the workspace with entries ".manifest, authz/allow.rego, authz/deny.rego, data.json"
        And the bundle.read capture is ok with modules "authz/allow.rego, authz/deny.rego" and data {"authz":{"admins":["alice"]}}
        When case.end runs
        Then case.end reports no leaked resources and the workspace no longer exists

    @in-process @gate @ES-4.07
    Scenario: Signing fails loudly until PG-21
        Given a case begun with a fixture.workspace
        And a bundle.sign step of "bundle.tar.gz" with signing key "signer.pem"
        When bundle.sign runs
        Then the step fails with ActionException.Failed carrying "bundle.sign: not supported by OpaNet yet (PG-21)"
        And no capture is produced and the workspace is still empty

    @service-repo-tree @gate @ES-4.02
    Scenario: The environment read check waits in PG-13
        Given the checked-out suites and "tests/bdd/stages.yaml"
        When "suiterun ledger check" runs over the checked-out repository
        Then the ledger check exits 0 with no errors
        And BLT-038 carries a cli.run step with env OPANET_PROBE = "ctx" and one cli.run step without env
        And BLT-038 is still "pending" under "stage-pg-13"
        And "stage-pg-13" owes 3, which still equals the number of cases carrying its tag
