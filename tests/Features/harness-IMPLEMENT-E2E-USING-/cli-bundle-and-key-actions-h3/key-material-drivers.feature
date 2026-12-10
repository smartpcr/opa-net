@story-harness:IMPLEMENT-E2E-USING- @phase-cli-bundle-and-key-actions-h3 @stage-key-material-drivers @setup-compose @e2e
Feature: cli_bundle_and_key_actions_h3_key_material_drivers
    Key Material Drivers, Stage 4.3 of Phase "CLI, Bundle and Key Actions H3" (story harness:IMPLEMENT-E2E-USING-).
    KeyMaterialDriver backs fixture.keys, fixture.certificates, fixture.jwt and fixture.patchJson. Key material is
    generated per case with System.Security.Cryptography and written only into the case's workspace, so case.end
    deletes it and none is committed (HC-11); certificates and tokens are dated by the step's services.clock, never by
    the real clock (HC-8). fixture.patchJson applies RFC 6902 operations in order; a failing operation fails the step
    naming patch[<index>].
    Gate provisioning: no docker and no service. The real case.*, fixture.* handlers run in the test process, loaded
    from OpaNet.Acceptance.UnitTest's output folder, with an AcceptanceRun whose case workspaces are TempDirFixture
    directories (under OPANET_E2E_FS_ROOT when set, else the OS temp directory). Nothing skips.

    @service-local-fs @gate @ES-4.09
    Scenario: Keys live only in the case workspace
        Given a case begun with a fixture.workspace
        And fixture.keys of an "rsa" 2048 pair with keyId "signer"
        And the private and public PEM files of "signer" exist in the workspace
        When case.end runs
        Then case.end reports no leaked resources
        And the workspace and every PEM and JWK file of "signer" no longer exist

    @service-local-fs @gate @ES-4.09
    Scenario: JWT verifies with the generated key
        Given a case begun with a fixture.workspace
        And fixture.keys of an "ecdsa-p256" key with keyId "es"
        And fixture.jwt "ES256" with claim "sub" = "alice" signed by "es" at clock "2024-01-01T00:00:00Z"
        When the token is verified with the public key read back from the workspace PEM file
        Then the signature is valid
        And the claim "sub" is "alice" and "iat" equals 1704067200
        And the token with one signature bit flipped does not verify
        When case.end runs
        Then case.end reports no leaked resources
        And the workspace and every PEM and JWK file of "es" no longer exist

    @service-local-fs @gate @ES-4.09
    Scenario: Certificate validity follows the injected clock
        Given a case begun with a fixture.workspace
        And fixture.certificates with a 1-day leaf "leaf" at services.clock "2030-06-01T00:00:00Z"
        When the leaf PEM file is loaded from the workspace
        Then the leaf NotBefore is "2030-06-01T00:00:00Z" and NotAfter is "2030-06-02T00:00:00Z"
        And the leaf chains to the generated root CA at "2030-06-01T12:00:00Z" but not at "2030-06-03T00:00:00Z"
                When case.end runs
                Then case.end reports no leaked resources
                And the workspace and every certificate and key PEM file no longer exist
    @in-process @gate @ES-4.10
    Scenario: JSON patch applies in order
        Given a case begun without a workspace
        And the JSON value { "a": 1 }
        And the patch operations
            | op      | path | value |
            | add     | /b   | 2     |
            | replace | /a   | 3     |
            | remove  | /b   |       |
        When fixture.patchJson runs
        Then the result is {"a":3}
        And a "test" operation at "/a" with value 2 fails the step naming "patch[0]"
