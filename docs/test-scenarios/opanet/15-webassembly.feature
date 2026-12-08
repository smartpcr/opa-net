@opanet @ts_15 @embedding @wasm
Feature: WebAssembly
  OpaNet acceptance scenarios for catalog TS-15. Coverage map: docs/test-scenarios/coverage-map.md
  Wasm is excluded by D6 and PD-4 recommends keeping it excluded, so every applicable scenario is scope-gated.

  @WASM-001 @p0 @PAR-CMP-05 @PAR-CLI-23 @process @ci-only @planned @scope-gated
  Scenario: WASM-001 - Compile Rego policy to Wasm
    Given a corpus policy and the packed opanet tool in the parity-process CI job
    When "opanet build -t wasm -e x/allow -o b.tar.gz" runs on the policy directory
    Then the tarball contains "/policy.wasm" and "/.manifest"
    And the Wasm build of every corpus case gives the corpus expectation when evaluated

  @WASM-002 @p0 @PAR-CMP-05 @process @ci-only @planned @scope-gated
  Scenario: WASM-002 - Load compiled module
    Given the Wasm build of the corpus policies
    When each "policy.wasm" is loaded into the .NET Wasm host of PG-32
    Then every module loads without error and exposes its entrypoints

  @WASM-003 @p0 @PAR-CMP-05 @process @ci-only @planned @scope-gated
  Scenario: WASM-003 - Initialize Wasm runtime
    Given a loaded corpus module
    When the host instantiates it with the module's declared memory
    Then the instance is ready to evaluate and its first evaluation equals the corpus expectation

  @WASM-004 @p0 @PAR-CMP-05 @process @ci-only @planned @scope-gated
  Scenario: WASM-004 - Evaluate boolean decision
    Given the Wasm build of corpus cases whose expected result is a boolean
    When each case is evaluated through the Wasm target
    Then each returns exactly the corpus "want_result" boolean

  @WASM-005 @p0 @PAR-CMP-05 @process @ci-only @planned @scope-gated
  Scenario: WASM-005 - Evaluate structured decision
    Given the Wasm build of corpus cases whose expected result is an object, array or set
    When each case is evaluated through the Wasm target
    Then each result equals the corpus "want_result" value after sorting sets

  @WASM-006 @p0 @PAR-CMP-05 @process @ci-only @planned @scope-gated
  Scenario: WASM-006 - Evaluate undefined decision
    Given the Wasm build of corpus cases whose expected result is empty
    When each case is evaluated through the Wasm target
    Then each returns an empty result set, not an error

  @WASM-007 @p0 @PAR-CMP-05 @process @ci-only @planned @scope-gated
  Scenario: WASM-007 - Load input and data documents
    Given the Wasm build of corpus cases that set "input" and "data"
    When the host sets data once and passes input per evaluation
    Then each result equals the corpus expectation

  @WASM-008 @p0 @PAR-CMP-08 @in-process @gate @scope-gated
  Scenario: WASM-008 - Update data in running Wasm instance
    Given instance A of "x/allow" (allow if input.user in data.admins) with data {"admins":["ann"]}
    When A's data is replaced with {"admins":["bob"]}
    Then A returns true for input {"user":"bob"} and undefined for {"user":"ann"}
    And both results equal native evaluation with the same data

  @WASM-009 @p0 @PAR-CMP-05 @process @ci-only @planned @scope-gated
  Scenario: WASM-009 - Execute supported built-in functions
    Given the Wasm build of corpus cases that call builtins implemented inside the Wasm runtime
    When each case is evaluated through the Wasm target
    Then each result equals the corpus expectation

  @WASM-010 @p0 @PAR-CMP-09 @in-process @gate @scope-gated
  Scenario: WASM-010 - Execute host-provided built-in functions
    Given a Wasm build of "allow if time.now_ns() > 0" and a host with EvalOptions.Now 2026-01-01T00:00:00Z
    When the module is loaded and evaluated
    Then the module's "builtins" export lists "time.now_ns"
    And the host's time.now_ns implementation is called exactly once and the result is true

  @WASM-011 @p0 @PAR-CMP-09 @in-process @gate @scope-gated
  Scenario: WASM-011 - Handle unsupported built-in functions
    Given a Wasm build of a module calling "acme.unknown(1)" that the host does not implement
    When the host loads the module
    Then loading fails before any evaluation with an error naming "acme.unknown"
    And no instance is created

  @WASM-012 @p0 @PAR-CMP-10 @local-fs @gate @scope-gated
  Scenario: WASM-012 - Evaluate multiple entry points
    Given "opanet build -t wasm -e x/allow -e x/deny" output in TempDirFixture
    When the host loads "/policy.wasm" and evaluates entrypoint ids 0 and 1 with input {"user":"ann"}
    Then the "entrypoints" export is {"x/allow": 0, "x/deny": 1}
    And each result equals the native value of "data.x.allow" and "data.x.deny"
    And entrypoint "x/missing" fails with an error naming it

  @WASM-013 @p0 @PAR-CMP-05 @PAR-ENG-01 @process @ci-only @planned @scope-gated
  Scenario: WASM-013 - Compare Wasm and native evaluation results
    Given the vendored v1 corpus
    When every case is evaluated natively (PAR-ENG-01) and through the Wasm target (PAR-CMP-05)
    Then both runs give the corpus expectation for every case, so their results are equal

  @WASM-014 @p0 @PAR-CMP-11 @in-process @gate @scope-gated
  Scenario: WASM-014 - Handle invalid Wasm module
    Given the first 100 bytes of a valid "policy.wasm"
    When the host loads them
    Then loading fails with an invalid-module error and no instance is created

  @WASM-015 @p0 @PAR-CMP-11 @in-process @gate @scope-gated
  Scenario: WASM-015 - Handle Wasm ABI incompatibility
    Given a module whose "opa_wasm_abi_version" global is 2
    When the host loads it
    Then loading fails with an error naming ABI version 2 and supported major version 1

  @WASM-016 @p1 @PAR-CMP-11 @in-process @gate @scope-gated
  Scenario: WASM-016 - Handle runtime memory exhaustion
    Given a valid module loaded with a maximum memory of 2 pages
    When it evaluates "x := [i | numbers.range(1, 1000000)[i]]"
    Then evaluation fails with a controlled out-of-memory error and the test process keeps running
    And a new instance of the same module evaluates {"user":"ann"} correctly

  @WASM-017 @p0 @PAR-CMP-08 @in-process @gate @scope-gated
  Scenario: WASM-017 - Concurrent Wasm instances
    Given instances A and B of "x/allow" with different data
    When 8 tasks per instance each evaluate 1,000 times with alternating inputs
    Then all 16,000 results equal native PreparedQuery results and no evaluation throws

  @WASM-018 @p0 @PAR-CMP-08 @in-process @gate @scope-gated
  Scenario: WASM-018 - Wasm instance isolation
    Given instance A with data {"admins":["ann"]} and instance B with data {"admins":["bob"]}
    When A's data is replaced with {"admins":["carl"]}
    Then B still returns true for {"user":"bob"} and undefined for {"user":"carl"}

  @WASM-019 @p1 @PAR-CMP-08 @in-process @gate @scope-gated
  Scenario: WASM-019 - Wasm memory lifecycle
    Given one instance of "x/allow"
    When it evaluates 10,000 times
    Then its linear-memory size after evaluation 10,000 equals its size after evaluation 1
    And disposing the instance leaves the host with 0 live instances

  @WASM-020 @p1 @PAR-PERF-05 @in-process @off-gate @scope-gated
  Scenario: WASM-020 - Wasm evaluation performance
    Given the PAR-ENG-05 REST-authz workload built natively and as Wasm
    When the BenchmarkDotNet comparison runs off-gate
    Then mean time and allocations per decision are recorded with no threshold
    And the gate smoke test runs each benchmark body once and checks its decision

  @WASM-021 @p1 @na
  Scenario: WASM-021 - JavaScript host integration
    Given the behavior is not applicable to OpaNet: the JavaScript host is the separate npm-opa-wasm SDK; the .NET equivalent is the in-process engine

  @WASM-022 @p1 @na
  Scenario: WASM-022 - Go host integration
    Given the behavior is not applicable to OpaNet: the Go Wasm SDK is Go-only; the .NET equivalent is RegoEngineBuilder and PreparedQuery
