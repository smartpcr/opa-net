@story-harness:IMPLEMENT-E2E-USING- @phase-integration-fixtures-h6 @stage-kubernetes-admission-fixtures @setup-compose @e2e
Feature: integration_fixtures_h6_kubernetes_admission_fixtures
    Kubernetes Admission Fixtures, Stage 7.1 of Phase "Integration Fixtures H6" (story harness:IMPLEMENT-E2E-USING-).
    testdata/integration/k8s holds the AdmissionReview input, policies and settings that the stage-h6 cases of suite 27
    (K8S-001, K8S-002) copy with fixture.copy, and IntegrationFixtureTests (OpaNet.Acceptance.UnitTest) proves that every
    policy compiles through RegoEngineBuilder with OpaNet's registered builtins only and that every path those cases
    copy exists (HC-14, AC-06).
    Gate provisioning: no docker, no cluster and no service. The checkout is read read-only (service:repo-tree); the built
    OpaNet.Acceptance binding, its Smartpcr.BddSuite runtime and the OpaNet.Acceptance.UnitTest helpers (IntegrationFixtureTests,
    GuardSuite, GuardRules, FakeActionRequest, CatalogShape) are loaded from OpaNet.Acceptance.UnitTest's output folder,
    and the real IntegrationFixtureTests methods and OpaNetActions handlers run in-process. Scratch copies and case
    workspaces are TempDirFixtures, under OPANET_E2E_FS_ROOT when it is set and the OS temp directory otherwise. Nothing
    skips.

    @repo-tree @gate @ES-7.03
    Scenario: Kubernetes fixtures use registered builtins only
        Given the checked-out "testdata/integration/k8s" holds the policies "admission.rego, audit.rego"
        When IntegrationFixtureTests compiles every policy
        Then each fixture directory compiles with ok true, 0 errors and 0 missing builtins
        And the "k8s" build profile holds the builtins "sprintf, concat, object.get, array.concat" the policies call
        And K8S-001's build of "k8s/admission.rego, k8s/audit.rego" with data "k8s/config.json", copied with "fixture.copy", has ok true, 0 errors and 0 missing builtins
        And "case.end" removes that case's workspace

    @local-fs @gate @ES-7.03
    Scenario: A Kubernetes policy calling an unregistered builtin is rejected, naming the file and the builtin
        Given a scratch copy of "testdata/integration/k8s" with "extra.rego" calling "unregistered.builtin"
        When "engine.build" compiles every policy of the scratch copy
        Then the build is rejected, naming "extra.rego" and "unregistered.builtin"
        And no diagnostic names the committed "admission.rego, audit.rego"
        And IntegrationFixtureTests' own scratch check "AScratchPolicyCallingAnUnregisteredBuiltin_FailsNamingTheFileAndTheBuiltin" passes

    @repo-tree @gate @ES-7.04
    Scenario: Every Kubernetes path named by a case exists
        Given the checked-out suite "27-kubernetes-integration" parsed by GuardSuite
        When IntegrationFixtureTests collects the "fixture.copy" sources of its "stage-h6" cases
        Then the sources belong exactly to the cases "K8S-001, K8S-002"
        And each source path exists under "testdata/integration/k8s/"
        And GuardRules.FixtureCopiesExist names no missing "stage-h6" path in the suite
        And "fixture.copy" copies each source into a fresh case workspace with every committed file byte for byte

    @in-process @gate @ES-7.04
    Scenario: A stage-h6 case copying a missing Kubernetes path is named with its case, step and path
        Given an in-memory variant of suite "27-kubernetes-integration" whose first "fixture.copy" is from "testdata/integration/k8s/nosuch.json"
        When GuardRules.FixtureCopiesExist checks the variant's "stage-h6" cases against the checkout
        Then exactly one violation names "K8S-001", "setup[1]" and "'testdata/integration/k8s/nosuch.json'"
        And the checked-out suite itself has no violation
        And IntegrationFixtureTests' own variant check "AStageH6CaseCopyingAMissingKubernetesPath_IsNamedWithItsCaseStepAndPath" passes
