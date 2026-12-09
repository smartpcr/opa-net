@story-harness:IMPLEMENT-E2E-USING- @phase-engine-and-fixture-actions-h1 @stage-handler-support-types-and-service-seams @setup-compose @e2e
Feature: engine_and_fixture_actions_h1_handler_support_types_and_service_seams
    Handler Support Types and Service Seams, Stage 2.1 of Phase "Engine and Fixture Actions H1" (story
    harness:IMPLEMENT-E2E-USING-). StepReader reads a step's parameters against the embedded actions.catalog.yaml and
    fails the step, naming the parameter, on anything the driver cannot honour (HC-17); ServiceSeams turns a step's
    services into deterministic seams that never read the real clock (HC-8); CaptureBuilder and CatalogShape hold every
    capture to the catalog's keys (ID-7); AcceptanceRun roots case workspaces at OPANET_E2E_FS_ROOT when it is set (F-11);
    the harness closure loads from its own output at the referenced versions, holds no product assembly, and a version
    conflict in it (MSB3277) fails the build.
    Gate provisioning: no docker and no service. The built OpaNet.Acceptance binding, its Smartpcr.BddSuite runtime and
    the OpaNet.Acceptance.UnitTest helpers (FakeActionRequest, CatalogShape with its embedded catalog copy) are loaded from
    OpaNet.Acceptance.UnitTest's own output folder in a separate AssemblyLoadContext (this project keeps their YamlDotNet
    and JsonSchema.Net ranges out of its graph, NU1608) and run in-process. The workspace scenario hands
    OPANET_E2E_FS_ROOT to AcceptanceRun.Start through its environment function, pointing at a fresh directory under a
    TempDirFixture in the OS temp directory, so the process environment of an outer run is untouched.

    @in-process @gate @ES-2.04
    Scenario: Unsupported parameter fails the step
        Given a fake "engine.build" step with "interQueryCache: true"
        And the embedded catalog declares the parameter "interQueryCache" for "engine.build"
        When StepReader validates the step and the driver marks "interQueryCache" unsupported until "PG-17"
        Then ActionException.Failed is thrown with the message "engine.build.interQueryCache: not supported by OpaNet yet (PG-17)"
        And the same validation passes for a fake "engine.build" step without "interQueryCache"
        And StepReader fails a fake "engine.build" step with "interQueryCaches: true" naming "'interQueryCaches'" and "engine.build declares: "

    @in-process @gate @ES-2.07
    Scenario: Clock service never reads the real clock
        Given a fake "engine.build" step with "services: { clock: '2024-01-02T03:04:05Z' }"
        And a second fake "engine.build" step without "services"
        When ServiceSeams builds the seams from each step's services
        And each seams' IClock and TimeProvider are read twice, at least 1 second of wall time apart
        Then both IClock reads return exactly "2024-01-02T03:04:05Z"
        And the IClock is a ScriptedClock that served 2 reads
        And the seams' TimeProvider returns exactly "2024-01-02T03:04:05Z" on both reads
        And the default seams' IClock and TimeProvider return ServiceSeams.DefaultInstant "2026-01-01T00:00:00Z" on both reads, never the real time
        And the default IClock is a ScriptedClock that served 2 reads

    @in-process @gate @ES-2.06
    Scenario: Capture shape is enforced
        Given a CaptureBuilder for "engine.eval" declaring every catalog capture key except "traceCounts", each set to a value of its declared type
        When CatalogShape.AssertMatches checks the built capture against the embedded catalog copy
        Then it fails with an MSTest assertion naming "traceCounts"
        And CatalogShape.Check reports exactly "missing key 'traceCounts'"
        And the embedded catalog copy is byte-identical to "tests/bdd/schema/actions.catalog.yaml"
        And CaptureBuilder.For "engine.eval" with every key but "traceCounts" set fails Build with "engine.eval: capture does not match actions.catalog.yaml: missing key(s) 'traceCounts'"
        And the same capture with "traceCounts" set passes CatalogShape.AssertMatches

    @service:local-fs @gate @ES-2.12
    Scenario: Workspace root honours OPANET_E2E_FS_ROOT
        Given "OPANET_E2E_FS_ROOT" set to a fresh directory "fsroot" under a TempDirFixture
        And an AcceptanceRun started from that environment
        When case "rooted" begins through "case.begin" and the run creates a workspace holding "policy/a.rego"
        Then AcceptanceRun.FsRoot is that directory
        And the workspace path is under that root and holds "policy/a.rego"
        When "case.end" runs for case "rooted"
        Then the "case.end" capture is disposed 1 with leaks "[]"
        And the workspace directory no longer exists
        And the OPANET_E2E_FS_ROOT directory still exists and is empty
        And with "OPANET_E2E_FS_ROOT" unset a second run's workspace is under the OS temp directory's "opanet-tests" and is deleted when its case ends

    @in-process @gate
    Scenario: Harness closure loads and excludes the product
        Given the built "OpaNet.Acceptance.UnitTest" output loaded in its own AssemblyLoadContext
        When the references of "OpaNet.Acceptance", "OpaNet.Acceptance.MsTest" and "suiterun" are walked transitively through that output
        Then every reference resolves at its referenced version or later
        And every resolved assembly outside the shared framework is loaded in that context from the "OpaNet.Acceptance.UnitTest" output
        And the only "OpaNet" assemblies reached are "OpaNet.Acceptance, OpaNet.Acceptance.MsTest, OpaNet.TestFixtures"
        And the walk reaches "Bdd.Suite, YamlDotNet, JsonSchema.Net, NodaTime"
        And "YamlDotNet" resolves at major version 16 and "JsonSchema.Net" at major version 7
        And "OpaNet.Acceptance.MsTest.csproj" and "OpaNet.Acceptance.UnitTest.csproj" list "MSB3277" in MSBuildWarningsAsErrors
