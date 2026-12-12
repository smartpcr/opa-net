@story-harness:IMPLEMENT-E2E-USING- @phase-packed-tool-fuzz-and-repository-actions-h5 @stage-repository-check-and-bench-drivers @setup-compose @e2e
Feature: packed_tool_fuzz_and_repository_actions_h5_repository_check_and_bench_drivers
    Repository Check and Bench Drivers, Stage 6.6 of Phase "Packed Tool Fuzz and Repository Actions H5" (story
    harness:IMPLEMENT-E2E-USING-). repo.check runs a static repository check (testHygiene, workflowGuard, exclusions,
    parityMap, apiBaseline) and captures ok, findings and findingCount; bench.run runs the [Benchmark] methods of
    tests/OpaNet.Benchmarks in process and reports numbers only, so no timing fails the step (NG-8), while a filter
    that selects nothing fails it (D-42 (a)).
    Gate provisioning: no docker and no service. The built OpaNet.Acceptance binding and its Bdd.Suite runtime are
    loaded from OpaNet.Acceptance.UnitTest's output folder and the real case.*, fixture.*, repo.check and bench.run
    handlers run in-process. A temp-tree check runs the real RepositoryCheckDriver rooted at the case's workspace, a
    TempDirFixture from fixture.workspace under the OS temp folder, or under OPANET_E2E_FS_ROOT when set; the checkout
    checks read the working tree, read-only. The smoke-guard scenario runs BenchmarkSmokeTests from the built
    OpaNet.Runtime.Tests. Nothing skips.

    @gate @service-local-fs
    Scenario: Hygiene check finds an injected violation
        Given an AcceptanceRun with case "hygiene-injected" begun through "case.begin"
        And a TempDirFixture workspace from "fixture.workspace" standing in for the repository root
        And "fixture.writeFiles" writes a test project whose "tests/Demo/Clock.cs" reads the real clock on line 7
        When "repo.check" runs "check: testHygiene" rooted at the workspace
        Then the capture has ok false and findingCount 1
        And the only finding names file "tests/Demo/Clock.cs", line 7 and the real-clock rule
        And "case.end" reports no leaks and deletes the workspace

    @gate @service-repo-tree
    Scenario: Checkout passes every repository check
        Given an AcceptanceRun with case "checkout-checks" begun through "case.begin"
        And the checked-out repository, whose working tree is read and never written
        When "repo.check" runs each of "testHygiene, workflowGuard, exclusions, parityMap" on the checkout
        Then each capture has ok true and findingCount 0
        And the checkout's tracked files are unchanged
        And "case.end" reports no leaks

    @gate @in-process
    Scenario: bench.run reports and never fails on time
        Given an AcceptanceRun with case "bench-dry" begun through "case.begin"
        When "bench.run" runs "filter: '*AuthzAdminAllowed*'" with job "dry"
        Then the step succeeds with one benchmark "OpaNet.Benchmarks.PolicyBenchmarks.AuthzAdminAllowed" of 1 invocation
        And its meanNs is a non-negative number in the capture and in the report at reportPath
        And decisionsCorrect is true, decided by the benchmark's decision "allowed=True, count=1" and not by its time
        And "case.end" reports no leaks and deletes the workspace

    @gate @in-process
    Scenario: apiBaseline reports a forbidden interface
        Given an AcceptanceRun with case "api-forbidden" begun through "case.begin"
        When "repo.check" runs "check: apiBaseline" with args "{ types: [System.IO.MemoryStream], mustNotImplement: [System.IDisposable] }"
        Then the capture has ok false and findingCount 1
        And the only finding names type "System.IO.MemoryStream" and interface "System.IDisposable"
        And "case.end" reports no leaks

    @gate @in-process
    Scenario: apiBaseline passes for the facade and rejects unknown names
        Given an AcceptanceRun with case "api-facade" begun through "case.begin"
        When "repo.check" runs "check: apiBaseline" with args "{ types: [OpaNet.Rego.RegoEngine, OpaNet.Rego.PreparedQuery], mustNotImplement: [System.IDisposable, System.IAsyncDisposable] }"
        Then the capture has ok true and findingCount 0
        When "repo.check" runs "check: apiBaseline" with args "{ types: [OpaNet.Rego.NoSuchType], mustNotImplement: [System.IDisposable] }"
        Then the capture has ok false and findingCount 1
        And the only finding names the unresolved type "OpaNet.Rego.NoSuchType"
        And "case.end" reports no leaks

    @gate @in-process
    Scenario: apiBaseline snapshot mode fails loudly
        Given an AcceptanceRun with case "api-snapshots" begun through "case.begin"
        When "repo.check" runs "check: apiBaseline" with args "{ snapshots: testdata/api, simulate: removeMember }" captured as "api"
        Then the step fails with ActionException.Failed naming "PG-40"
        And no capture was returned, so no ok false result is fabricated
        And "case.end" reports no leaks

    @gate @service-local-fs
    Scenario: requireMeta finds an input without meta
        Given an AcceptanceRun with case "require-meta" begun through "case.begin"
        And a TempDirFixture workspace from "fixture.workspace" standing in for the repository root
        And "fixture.writeFiles" writes "testdata/fuzz/json/regressions/x.json" without "x.json.meta.json", and "y.json" with its meta
        When "repo.check" runs "check: testHygiene" with args "{ requireMeta: 'testdata/fuzz/*/regressions/*' }" rooted at the workspace
        Then the capture has ok false and findingCount 1
        And the only finding names file "testdata/fuzz/json/regressions/x.json" and asks for "x.json.meta.json"
        And "case.end" reports no leaks and deletes the workspace

    @gate @in-process
    Scenario: bench.run fails loudly on a filter that matches nothing
        Given an AcceptanceRun with case "bench-no-match" begun through "case.begin"
        When "bench.run" runs "filter: '*ParseLargeModule*'" with job "dry" captured as "bench"
        Then the step fails with "bench.run: filter '*ParseLargeModule*' matches no benchmark in OpaNet.Benchmarks"
        And no bench capture was returned and the case's workspace holds no report
        And "case.end" reports no leaks and deletes the workspace

    @gate @service-local-fs
    Scenario: DAT-016's LoadLargeData step reports its three load paths
        Given an AcceptanceRun with case "dat-016" begun through "case.begin"
        And a TempDirFixture workspace from "fixture.workspace" standing in for the repository root
        When "bench.run" runs "filter: '*LoadLargeData*'" with job "dry"
        Then bench.benchmarks has 3 entries "LoadLargeDataEngine, LoadLargeDataFile, LoadLargeDataBundle" each deciding '[100000,"u99999",10000]'
        And bench.reportPath names an existing report in the workspace
        And bench.decisionsCorrect is true
        And "case.end" reports no leaks and deletes the workspace

    @gate @service-local-fs
    Scenario: parityMap reads the Markdown pages and finds an injected break
        Given an AcceptanceRun with case "parity-break" begun through "case.begin"
        And a TempDirFixture workspace from "fixture.workspace" standing in for the repository root
        And the workspace holds a copy of the three parity pages and "tests/bdd/suites" from the checkout
        And the workspace's "testdata/opa-1.23.0/parity/upstream-features.json" is unreadable JSON
        When "repo.check" runs "check: parityMap" rooted at the workspace
        Then the capture has ok true and findingCount 0
        When the parity page "docs/parity/feature-parity.md" is deleted and "repo.check" runs "check: parityMap" again
        Then the only finding is a "missing" finding naming "docs/parity/feature-parity.md"
        When the page is restored, the id heading "PAR-CLI-01" is duplicated and "repo.check" runs "check: parityMap" again
        Then the only finding is a "duplicate" finding naming "PAR-CLI-01"
        And "case.end" reports no leaks and deletes the workspace

    @gate @service-local-fs
    Scenario: The benchmark smoke guard covers every benchmark class
        Given the built OpaNet.Runtime.Tests with the widened BenchmarkSmokeTests inventory
        And the benchmark project "tests/OpaNet.Benchmarks" with "PolicyBenchmarks" and "LoadLargeDataBenchmarks"
        When "EveryBenchmarkMethod_IsCoveredBySmokeTest, LoadLargeDataEngine, LoadLargeDataFile, LoadLargeDataBundle" run from BenchmarkSmokeTests
        Then all 4 pass
        And reflection over the OpaNet.Benchmarks assembly finds 8 "Benchmark" methods in 2 classes, each with a smoke test of the same name
