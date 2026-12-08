@opanet @ts_22 @nonfunctional @performance
Feature: Performance
  OpaNet acceptance scenarios for catalog TS-22. Coverage map: docs/test-scenarios/coverage-map.md
  Performance is measured, never gated (NG-8). Numbers come from tests/OpaNet.Benchmarks (BenchmarkDotNet) in the
  non-gating "benchmarks" CI job; the only gate check is BenchmarkSmokeTests, which runs each benchmark body once and
  asserts its decision (E2E-P9-12). No scenario compares a number with a threshold.

  @PERF-001 @p1 @PAR-PERF-08 @E2E-P9-12 @in-process @ci-only @new
  Scenario: PERF-001 - Single simple policy evaluation
    Given the benchmark AuthzAdminAllowed over "allow if input.user.admin or not (input.user.suspended or input.user.locked)"
    When the "benchmarks" job runs "dotnet run -c Release --project tests/OpaNet.Benchmarks -- --filter '*' --job short --exporters json"
    Then the "benchmark-results" artifact reports Mean, P50, P95, P99, Op/s, Gen0 and Allocated for AuthzAdminAllowed with the environment block
    And the gate smoke test asserts the body returns Allowed = true

  @PERF-002 @p1 @PAR-PERF-09 @E2E-P9-12 @in-process @ci-only @new
  Scenario: PERF-002 - Complex policy evaluation
    Given the benchmark RestAuthzWorkload over the PAR-ENG-05 REST-authz policy and its 6 input profiles
    When the "benchmarks" job runs it
    Then P50, P95, P99 and Allocated are reported per profile
    And the gate smoke test asserts each profile's decision equals PAR-ENG-05's expected decision

  @PERF-003 @p1 @PAR-PERF-09 @in-process @ci-only @new
  Scenario: PERF-003 - Prepared versus unprepared query
    Given the benchmarks PrepareAndEvaluate (Prepare("data.authz.allow") plus one evaluation per operation) and AuthzAdminAllowed (prepared once)
    When the "benchmarks" job runs both
    Then both are reported with P50, P95, P99 and Allocated
    And the job summary prints the ratio PrepareAndEvaluate / AuthzAdminAllowed with no threshold

  @PERF-004 @p1 @PAR-PERF-09 @E2E-P3-14 @in-process @ci-only @new
  Scenario: PERF-004 - Indexed versus unindexed rules
    Given Indexed1000 with 1,000 rules "allow if input.id == \"<n>\"" and Unindexed1000 with 1,000 rules "allow if lower(input.id) == \"<n>\""
    When the "benchmarks" job runs both with input {"id": "742"}
    Then both are reported and the job summary prints Unindexed1000 / Indexed1000
    And the gate smoke test asserts both return true and a Full trace's Index event reports 1 candidate for Indexed1000 and 1,000 for Unindexed1000

  @PERF-005 @p1 @PAR-PERF-10 @process @ci-only @scope-gated
  Scenario: PERF-005 - Native versus Wasm evaluation
    Given a Wasm target exists only if PD-4 is reversed and PG-32 is delivered
    When the benchmark policy set is evaluated through the Wasm target and through PreparedQuery
    Then both are reported with P50, P95, P99 and throughput in "server-overheads.json"
    And every Wasm decision equals the native decision

  @PERF-006 @p1 @PAR-PERF-10 @PAR-SRV-12 @process @ci-only @scope-gated
  Scenario: PERF-006 - REST versus embedded Go SDK
    Given OpaNet.Server on 127.0.0.1:0 and an in-process PreparedQuery for data.authz.allow (the embedded equivalent of the Go SDK)
    When the same inputs are evaluated through POST /v1/data/authz/allow and through PreparedQuery.EvaluateAsync
    Then both are reported side by side with P50, P95, P99 and throughput
    And every REST decision equals the in-process decision

  @PERF-007 @p1 @PAR-PERF-11 @process @ci-only @new
  Scenario: PERF-007 - Cold startup
    Given the packed opanet tool installed offline and the published designer host
    When "opanet eval -d authz.rego -i admin.json 'data.authz.allow'" runs 20 times and the host is started 10 times
    Then process-start-to-exit times and start-to-first-200 /healthz times are written to "cold-start.json" as P50, P95 and maximum
    And every eval prints true and exits 0, and every /healthz reports opaCapabilities "1.23.0"

  @PERF-008 @p1 @PAR-PERF-11 @process @ci-only @new
  Scenario: PERF-008 - First query after startup
    Given the benchmarks ColdBuildAndFirstEval and SecondEval under RunStrategy.ColdStart with 10 launches
    When the "benchmarks" job runs them
    Then both return Allowed = true
    And the job summary shows the first-to-second evaluation ratio with no threshold

  @PERF-009 @p1 @PAR-PERF-08 @E2E-P9-12 @in-process @ci-only @new
  Scenario: PERF-009 - Warm query execution
    Given AuthzAdminAllowed, AuthzSuspendedUndefined, RbacGrantAllowed and InventoryPackage, each compiled in [GlobalSetup]
    When the "benchmarks" job runs them
    Then each reports P50, P95, P99, Op/s and Allocated
    And the gate smoke tests assert true, undefined, true and {"expensive": ["chair", "desk"], "total": 466}

  @PERF-010 @p1 @PAR-PERF-08 @E2E-P9-12 @in-process @ci-only @new
  Scenario: PERF-010 - Policy compilation
    Given the benchmark CompilePolicySet, which parses, compiles and type-checks the authz, rbac and inventory modules with their data
    When the "benchmarks" job runs it
    Then P50, P95, P99 and Allocated are reported
    And the gate smoke test asserts the returned engine prepares data.authz.allow

  @PERF-011 @p1 @PAR-PERF-10 @process @ci-only @scope-gated
  Scenario: PERF-011 - Partial evaluation
    Given partial evaluation is available (PG-24)
    When Partial with unknown "input" plus evaluation of the residual is timed against full evaluation for the same inputs
    Then both are reported side by side
    And every residual decision equals the full decision

  @PERF-012 @p1 @PAR-PERF-10 @process @ci-only @scope-gated
  Scenario: PERF-012 - Bundle download
    Given OpaNet.Server polling a loopback bundle service (PG-29)
    When 1 MiB and 10 MiB bundles are published and activated
    Then download-to-activation times are reported per size
    And decisions after activation match the bundle

  @PERF-013 @p1 @PAR-PERF-12 @in-process @ci-only @new
  Scenario: PERF-013 - Bundle activation
    Given bundles generated from seed 42 with 1 MiB and 10 MiB of data and 10 or 100 modules, written by BundleWriter
    When ActivateBundle opens TarGzBundleSource, calls AddBundle, Build and the first Prepare for each size
    Then time, allocated bytes, GC counts and peak working set are reported per size

  @PERF-014 @p1 @PAR-PERF-12 @in-process @ci-only @new
  Scenario: PERF-014 - Large data loading
    Given data documents of 1 MiB and 10 MiB generated from seed 42
    When LoadData parses them with RegoJson.Parse, calls AddData and Build
    Then time and allocated bytes are reported per size
    And the gate smoke test asserts data.users.u42.roles equals the generated value for the 1 MiB document

  @PERF-015 @p1 @PAR-PERF-13 @E2E-P6-03 @in-process @ci-only @new
  Scenario: PERF-015 - High-frequency policy updates
    Given a policy set of 100 modules, updated by rebuilding and swapping the engine
    When RebuildAfterPolicyChange changes one module and rebuilds, and a language-server driver sends 100 didChange notifications 10 ms apart
    Then time per rebuild, implied updates per second, time to final diagnostics and the number of compilations run are reported
    And the rebuilt engine returns the updated decision and the final diagnostics belong to the last version

  @PERF-016 @p1 @PAR-PERF-13 @in-process @ci-only @new
  Scenario: PERF-016 - High-frequency data updates
    Given 10 MiB of data, updated by rebuilding and swapping the engine
    When RebuildAfterDataChange changes one key, calls AddData and Build
    Then time and allocated bytes per rebuild are reported
    And the rebuilt engine returns the updated value

  @PERF-017 @p1 @PAR-PERF-14 @E2E-P4-05 @in-process @ci-only @new
  Scenario Outline: PERF-017 - Concurrent query load
    Given one PreparedQuery for data.authz.allow shared by <parallelism> tasks
    When each task runs 1,000 evaluations with alternating admin and suspended inputs
    Then throughput and P50, P95, P99 are reported for parallelism <parallelism> with the processor count
    And every admin decision is true and every suspended decision is undefined

    Examples:
      | parallelism |
      | 1           |
      | 8           |
      | 64          |

  @PERF-018 @p1 @PAR-PERF-10 @process @ci-only @scope-gated
  Scenario: PERF-018 - Decision logging overhead
    Given OpaNet.Server with decision logs off, console, and remote to a loopback service (PG-28)
    When the same request load runs in each mode
    Then P50, P95, P99 and throughput are reported per mode
    And every decision equals the in-process decision

  @PERF-019 @p1 @PAR-PERF-15 @E2E-P4-19 @in-process @ci-only @new
  Scenario: PERF-019 - OpenTelemetry overhead
    Given AuthzAdminAllowed with no listener, with an ActivityListener plus MeterListener, and with the OpenTelemetry .NET SDK and an in-memory exporter in the benchmark project only
    When the "benchmarks" job runs the three variants
    Then their P50, P95, P99 and allocated bytes are reported side by side with the overhead ratio
    And the listener variants observe exactly one "rego.eval" activity per operation

  @PERF-020 @p1 @PAR-PERF-10 @process @ci-only @scope-gated
  Scenario: PERF-020 - Prometheus metrics overhead
    Given OpaNet.Server with /metrics (PG-27)
    When the same load runs with /metrics scraped every second and without scraping
    Then P50, P95, P99 and throughput are reported for both
    And every decision equals the in-process decision

  @PERF-021 @p1 @PAR-PERF-16 @loopback-http @ci-only @new
  Scenario: PERF-021 - External HTTP built-in calls
    Given AddNetBuiltins() with a stub handler and LoopbackHttpFixture on 127.0.0.1:0, both returning the same 1 KiB JSON
    When HttpSendStub and HttpSendLoopback run
    Then P50, P95, P99 and allocated bytes are reported for both
    And the gate smoke tests assert the decoded body equals the fixed JSON

  @PERF-022 @p1 @PAR-PERF-16 @loopback-http @ci-only @new
  Scenario: PERF-022 - Cache hit versus cache miss
    Given the fixture of PERF-021 with "Cache-Control: max-age=600" and an inter-query cache warmed in [GlobalSetup]
    When HttpSendCacheHit ("cache": true, one URL) and HttpSendCacheMiss (a unique URL per operation) run
    Then both are reported side by side
    And the fixture counts 0 hits during HttpSendCacheHit and one per operation during HttpSendCacheMiss

  @PERF-023 @p1 @PAR-PERF-17 @E2E-P9-12 @in-process @ci-only @new
  Scenario: PERF-023 - Garbage collection pressure
    Given the PolicyBenchmarks with [MemoryDiagnoser] under workstation GC and under server GC
    When the "benchmarks" job runs them
    Then Gen0, Gen1 and Gen2 collections per 1,000 operations and allocated bytes per operation are reported for each GC mode
    And allocated bytes per operation for AuthzAdminAllowed appear in the job summary

  @PERF-024 @p1 @PAR-PERF-17 @in-process @ci-only @new
  Scenario: PERF-024 - CPU and memory constrained runtime
    Given a BenchmarkDotNet job with DOTNET_GCHeapHardLimit=0x4000000 and DOTNET_PROCESSOR_COUNT=1
    When the "Constrained" category runs
    Then every benchmark completes without OutOfMemoryException and with correct decisions
    And P50, P95, P99 and allocations are reported next to the unconstrained job

  @PERF-025 @p1 @PAR-PERF-18 @in-process @off-gate @new
  Scenario: PERF-025 - Long-running memory stability
    Given the benchmark project's soak mode "--soak 1h", evaluating the five policy-set queries from ProcessorCount tasks and swapping the engine every 10,000 evaluations
    When it runs for the chosen duration
    Then the post-gen-2 heap size, allocated bytes, gen-2 count and working set are written each minute to "soak-engine.csv" with an hourly trend
    And every decision is correct and the first engine is collected after it was swapped out
