@story-harness:IMPLEMENT-E2E-USING- @phase-harness-foundation-h0 @stage-acceptance-test-host-project @setup-compose @e2e
Feature: harness_foundation_h0_acceptance_test_host_project
    Acceptance Test Host Project, Stage 1.1 of Phase "Harness Foundation H0" (story harness:IMPLEMENT-E2E-USING-).
    The YAML suites under tests/bdd/suites are generated into MSTest 3.6.4 tests by OpaNet.Acceptance.MsTest, every
    effective tag becomes a [TestCategory], and a plain gate run selects only switched-on gate cases (the cases of the
    closed stages: none at H0, the 30 stage-h1 cases, 34 generated tests, since Stage 2.4; with the 54 stage-h2 cases, 84 cases and 88 generated tests, since Stage 3.5; with the 36 stage-h3 cases, 120 cases and 152 generated tests, since Stage 4.4; with the 42 stage-h4 cases, 162 cases and 198 generated tests, since Stage 5.6; with the 13 stage-h5 cases, 175 cases and 215 generated tests, of which the 173 gate cases expand to 213, since Stage 6.9; with the 8 stage-h6 cases, 183 cases and 223 generated tests, of which the 181 gate cases expand to 221, since Stage 7.4) in that
    project and never the ci-only classes of OpaNet.Acceptance.UnitTest.
    Gate provisioning: no docker and no service. The generated assembly is loaded by reference; the TRX scenarios run
    the real `dotnet test --no-build` of each acceptance project (exactly as the solution gate runs it: no command-line
    filter, so the project's own VSTestTestCaseFilter applies) into a TempDirFixture and read the TRX it writes.
    The OTLP isolation scenario runs the [ModuleInitializer] hook of this E2E assembly (OpaNet.E2E.Tests) and starts the
    real designer host on TestServer (in-memory, no socket); the variables it sets are restored after the scenario. The
    same hook in OpaNet.Designer.Host.Tests is proved by AmbientTelemetryIsolationTests in that project.

    @in-process @gate @ES-1.01
    Scenario: Generated suites compile on MSTest 3.6.4
        Given the "OpaNet.Acceptance.MsTest" assembly built in the configuration of this test run
        When the "OpaNet.Acceptance.Suites" namespace and the loaded MSTest framework assembly are reflected over
        Then exactly 30 "Suite_" test classes are found, one per suite file in "tests/bdd/suites"
        And the loaded MSTest framework assembly version is "3.6.4"
        And the generated assembly references the loaded MSTest framework assembly
        And no .csproj under the repository sets a PackageReference Version or VersionOverride

    @in-process @gate @ES-1.01
    Scenario: Every generated method carries its effective tags as categories
        Given the generated suite class for "tests/bdd/suites/01-rego-language.yml" with suite tags "opanet, ts_01, rego, language"
        When the TestCategory attributes of the generated method for case "REGO-001" are read
        Then the category set contains "opanet, ts_01, rego, language, REGO-001, in-process, gate, cover"

    # Since Stage 6.9 two active methods are not gate tests: CPT-001 and DEP-009 (ci-only); FUZ-019 (off-gate) moved to stage-pg-18.
    @service:vstest-trx @gate @ES-1.02
    Scenario: Plain gate run executes exactly the switched-on acceptance tests and skips none
        Given the generated acceptance test methods carrying the "active" category are exactly the 223 methods of the cases of the closed stages in "tests/bdd/stages.yaml"
        When "OpaNet.Acceptance.MsTest" runs under dotnet test with the TRX logger and no command-line filter
        Then the TRX for "OpaNet.Acceptance.MsTest.dll" reports total 221 and notExecuted 0
        And the TRX for "OpaNet.Acceptance.MsTest.dll" reports 221 executed, 0 failed and 0 inconclusive
        And that dotnet test run exited 0
        When "OpaNet.Acceptance.UnitTest" runs under dotnet test with the TRX logger and no command-line filter
        Then the TRX for "OpaNet.Acceptance.UnitTest.dll" reports 0 failed out of at least 1 executed
        And that dotnet test run exited 0

    @service:vstest-trx @gate @ES-1.03
    Scenario: Plain gate run excludes ci-only unit tests
        Given "CiOnlyFilterCanaryTests" is committed in "OpaNet.Acceptance.UnitTest" with TestCategory "ci-only"
        And "OPANET_ACCEPTANCE_PROCESS" is unset for every dotnet test run of this scenario
        When "OpaNet.Acceptance.UnitTest" runs under dotnet test with the TRX logger and no command-line filter
        Then the TRX for "OpaNet.Acceptance.UnitTest.dll" contains no result for "CiOnlyFilterCanaryTests"
        And the TRX for "OpaNet.Acceptance.UnitTest.dll" reports 0 failed out of at least 1 executed
        And that dotnet test run exited 0
        When "OpaNet.Acceptance.UnitTest" runs under dotnet test with the TRX logger and the filter "FullyQualifiedName~CiOnlyFilterCanaryTests"
        Then the TRX for "OpaNet.Acceptance.UnitTest.dll" contains no result for "CiOnlyFilterCanaryTests"
        When "OpaNet.Acceptance.UnitTest" runs under dotnet test with the TRX logger and the filter "TestCategory=ci-only&FullyQualifiedName~CiOnlyFilterCanaryTests"
        Then the TRX for "OpaNet.Acceptance.UnitTest.dll" has exactly 1 "Failed" result for "CiOnlyFilterCanaryTests"
        And the TRX for "OpaNet.Acceptance.UnitTest.dll" reports 1 executed, 1 failed and 0 inconclusive
        And that dotnet test run exited non-zero

    @in-process @gate @ES-1.02
    Scenario: Runner OTLP variables do not reach the in-process host
        Given this E2E assembly declares a module initializer that calls "AmbientOtlpEnvironment.Clear"
        And the test process has no "OTEL_EXPORTER_OTLP_" variable left after this assembly loaded
        And the test process sets "OTEL_EXPORTER_OTLP_ENDPOINT" to "localhost:4317"
        And the test process sets "otel_exporter_otlp_traces_endpoint" to "localhost:4318"
        And the test process sets "OTEL_SERVICE_NAME" to "gate-runner"
        And environment-variable configuration would make the host export traces and metrics
        When this E2E assembly's module initializer method runs
        And an in-process designer host is started on TestServer
        Then "OTEL_EXPORTER_OTLP_ENDPOINT, otel_exporter_otlp_traces_endpoint" are removed from the test process
        And "OTEL_SERVICE_NAME" is still "gate-runner" in the test process
        And GET "/healthz" on the in-process host returns 200
        And the in-process host's configuration has no "OTEL_EXPORTER_OTLP_ENDPOINT"
        And HostTelemetry.ExportedSignals over the in-process host's configuration is (false, false)