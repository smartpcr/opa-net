@story-harness:IMPLEMENT-E2E-USING- @phase-integration-fixtures-h6 @stage-infrastructure-and-pipeline-fixtures @setup-compose @e2e
Feature: integration_fixtures_h6_infrastructure_and_pipeline_fixtures
    Infrastructure and Pipeline Fixtures, Stage 7.3 of Phase "Integration Fixtures H6" (story harness:IMPLEMENT-E2E-USING-).
    testdata/integration/terraform, cicd and cloud hold the policies that suite 28's AUTH-032 to AUTH-034 copy with
    fixture.copy, and IntegrationFixtureTests (OpaNet.Acceptance.UnitTest) proves that every policy compiles through
    RegoEngineBuilder with OpaNet's registered builtins only, that each denies exactly what its case asserts, and that
    `testdata/** -text` (HC-13) leaves every file under testdata/integration/ unconverted (git check-attr text: unset).
    Gate provisioning: no docker, no Terraform binary, no cloud account and no service. The checkout and its git metadata
    are read read-only (service:repo-tree); the built OpaNet.Acceptance binding and the OpaNet.Acceptance.UnitTest helpers
    are loaded from OpaNet.Acceptance.UnitTest's output folder, and the real IntegrationFixtureTests methods and
    OpaNetActions handlers run in-process. Case workspaces and the scratch git repository are TempDirFixtures, under
    OPANET_E2E_FS_ROOT when it is set and the OS temp directory otherwise. Nothing skips.

    @repo-tree @gate @ES-7.07
    Scenario: Infrastructure fixtures compile
        Given the checked-out "testdata/integration/terraform, testdata/integration/cicd, testdata/integration/cloud" hold exactly the policies "terraform.rego, deploy.rego, storage.rego"
        When IntegrationFixtureTests compiles every infrastructure policy
        Then "terraform, cicd, cloud" each compile with ok true, 0 errors and 0 missing builtins
        And the "cicd" build profile holds the builtins "sprintf, count, object.get" the policy calls
        And the "cloud" build profile holds the builtins "sprintf, object.get" the policy calls
        And every infrastructure path the cases "AUTH-032, AUTH-033, AUTH-034" copy is one of "testdata/integration/terraform, testdata/integration/cicd, testdata/integration/cloud" and is committed
        And IntegrationFixtureTests' own check "EveryInfrastructurePathACaseCopies_ExistsUnderItsFixtureDirectory" passes

    @local-fs @gate @ES-7.07
    Scenario Outline: An infrastructure policy copied by its case denies exactly what the case asserts
        Given a fresh case workspace holding the files "<case>" writes with "fixture.writeFiles"
        When the case "<case>" runs its "fixture.copy" of "testdata/integration/<directory>"
        And "engine.build" builds the copied "<directory>" policies and "engine.eval" evaluates "data.<directory>.deny" with input "<input>"
        Then the evaluation has no error and denies exactly [<denies>]
        And IntegrationFixtureTests' own data row for "<case>" and "<input>" passes and expects [<denies>]
        And every file the "fixture.copy" wrote is byte for byte the committed file
        And "case.end" removes the case's workspace

        Examples:
            | case                                          | directory | input                        | denies                                                                                    |
            | auth-032-terraform-configuration-validation   | terraform | inputs/plan.json             | "aws_s3_bucket.logs must not be public"                                                   |
            | auth-033-ci-cd-deployment-policy-validation   | cicd      | deploys/deploy.json          | "deployment to prod requires 1 approval"                                                  |
            | auth-033-ci-cd-deployment-policy-validation   | cicd      | deploys/deploy-approved.json |                                                                                           |
            | auth-034-cloud-resource-compliance-validation | cloud     | inputs/resources.json        | "storage account \"st1\" must require HTTPS", "storage account \"st1\" must use TLS1_2" |

    @repo-tree @gate @ES-7.08
    Scenario: Fixtures keep raw line endings
        Given the checked-out ".gitattributes" declares "testdata/** -text"
        When "git check-attr text" runs in the checkout for every file under "testdata/integration/"
        Then the attribute is "unset" for each of them, including "terraform/terraform.rego, cicd/deploy.rego, cloud/storage.rego"
        And the control path "scripts/control.sh" reports "set"
        And IntegrationFixtureTests' own check "EveryIntegrationFixture_HasTheTextAttributeUnset" passes

    @local-fs @gate @ES-7.08
    Scenario: Without the testdata rule the same fixture path is no longer unset
        Given a scratch git repository whose ".gitattributes" is the checked-out one without the line "testdata/** -text"
        When "git check-attr text" runs there for "testdata/integration/terraform/terraform.rego"
        Then the attribute is "unspecified"
        And with the checked-out ".gitattributes" restored the attribute is "unset"
