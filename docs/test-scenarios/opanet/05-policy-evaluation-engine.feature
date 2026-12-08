@opanet @ts_05 @rego @evaluation
Feature: Policy evaluation engine
  OpaNet acceptance scenarios for catalog TS-05. Coverage map: docs/test-scenarios/coverage-map.md
  The engine is reached through RegoEngineBuilder -> RegoEngine -> PreparedQuery.EvaluateAsync -> ResultSet,
  with Rego v2 and Capabilities.Supported by default. "authz.rego" is the story's public-API sample (E2E-P4-01).

  @EVA-001 @p0 @E2E-P4-01 @in-process @gate @existing
  Scenario: EVA-001 - Evaluate policy returning true
    Given a default RegoEngineBuilder with authz.rego and a prepared query "data.authz.allow"
    When it is evaluated with input {"user":{"admin":true}}
    Then ResultSet.Allowed is true
    And ResultSet.IsUndefined is false

  @EVA-002 @p0 @E2E-P4-16 @in-process @gate @existing
  Scenario: EVA-002 - Evaluate policy returning false
    Given the runnable corpus directory "completedoc" run through FacadeConformanceTarget
    When case test-completedoc-0498 is evaluated
    Then its result binding x is the defined value false, not undefined
    And the case passes, so E2E-P4-16 reports zero failures

  @EVA-003 @p0 @E2E-P4-01 @in-process @gate @existing
  Scenario: EVA-003 - Evaluate undefined decision
    Given a default RegoEngineBuilder with authz.rego and a prepared query "data.authz.allow"
    When it is evaluated with input {"user":{"locked":true}}
    Then ResultSet.IsUndefined is true
    And ResultSet.Allowed is false and the result set contains no value (neither false nor null)

  @EVA-004 @p0 @E2E-P4-14 @E2E-P4-16 @in-process @gate @existing
  Scenario: EVA-004 - Evaluate scalar result
    Given an empty policy
    When the query format_int(255, 16) is evaluated
    Then the single result value is the string "ff"
    And corpus case helloworld/test_case binds x to the number 7

  @EVA-005 @p0 @E2E-P4-14 @E2E-P4-18 @E2E-P5-06 @in-process @gate @existing
  Scenario: EVA-005 - Evaluate structured JSON result
    Given an empty policy
    When the query object.union({"a":1}, {"a":2,"b":3}) is evaluated
    Then the single result value is the object {"a":2,"b":3} with number values
    And every policy in testdata/opa-1.23.0/differential serializes equal to its opa eval golden

  @EVA-006 @p0 @E2E-P4-16 @in-process @gate @existing
  Scenario: EVA-006 - Evaluate multiple matching rules
    Given the runnable corpus directories "partialsetdoc", "partialobjectdoc" and "example"
    When they run through FacadeConformanceTarget
    Then every case passes, so each matching contains or partial-object rule contributes its element
    And example/public servers returns exactly the servers on a public network

  @EVA-007 @p0 @E2E-P4-10 @in-process @gate @existing
  Scenario: EVA-007 - Evaluate conflicting rule results
    Given the module "p := 1 if true" and "p := 2 if true"
    When data.x.p is evaluated
    Then RegoEvalException with code "eval_conflict_error" is thrown
    And its message equals upstream's text

  @EVA-008 @p0 @PAR-EMB-03 @in-process @gate @new
  Scenario: EVA-008 - Evaluate missing input
    Given module "kind := type_name(input)" and "missing if not input" in package x
    When data.x is evaluated with EvaluateAsync((JsonDocument?)null)
    Then the result is {"missing": true} with no "kind" key
    And "opanet eval -d x.rego data.x" without -i prints the same result as the opa eval golden

  @EVA-009 @p0 @PAR-EMB-03 @in-process @gate @new
  Scenario: EVA-009 - Evaluate null input
    Given module "kind := type_name(input)" and "missing if not input" in package x
    When data.x is evaluated with input JsonDocument.Parse("null")
    Then the result is {"kind": "null"}
    And with input {} the result is {"kind": "object"}

  @EVA-010 @p0 @PAR-CLI-24 @local-fs @gate @new
  Scenario: EVA-010 - Evaluate malformed input
    Given TempDirFixture with policy.rego and bad.json containing the truncated text {"user":
    When "opanet eval -d policy.rego -i bad.json data.x.allow" runs through CliApp
    Then the exit code equals the opa eval golden's exit code and stdout has no result
    And stderr names bad.json and the position of the syntax error

  @EVA-011 @p1 @PAR-ENG-07 @E2E-P7-09 @in-process @gate @new
  Scenario: EVA-011 - Evaluate large input document
    Given module "n := count(input.items)" and an input of 100,000 items {"id": i, "role": "r<i mod 10>"}
    When data.x.n and the count of items with role "r3" are evaluated through one PreparedQuery
    Then n is 100000 and the "r3" count is 10000
    And the designer host rejects a body over 1 MiB with 413 "opanet_body_too_large"

  @EVA-012 @p1 @PAR-ENG-07 @in-process @gate @new
  Scenario: EVA-012 - Evaluate deeply nested input
    Given module "deepest := max({count(p) | walk(input, [p, _])})" and an input nested 500 levels deep
    When it is evaluated through the facade and through "opanet eval -i"
    Then deepest is 500 in both
    And an input nested 513 levels deep is rejected while parsing with an error naming the maximum depth 512

  @EVA-013 @p0 @E2E-P4-16 @in-process @gate @existing
  Scenario: EVA-013 - Evaluate cross-package dependencies
    Given corpus case keywordrefs/test-keyword-import with package foo importing data.foo.import.bar
    When data.foo.p is evaluated through FacadeConformanceTarget
    Then the result is true via both the import alias and the full data path
    And every case of "keywordrefs" and "virtualdocs" passes

  @EVA-014 @p0 @E2E-P4-16 @in-process @gate @existing
  Scenario: EVA-014 - Evaluate with overridden data
    Given the "with data.*" cases of corpus directory "withkeyword" (test-withkeyword-1022, 1023, 1025, 1030, 1031)
    When they run through FacadeConformanceTarget
    Then every case passes, so the replacement data applies only to the expression carrying "with"

  @EVA-015 @p0 @PAR-ENG-01 @E2E-P4-16 @in-process @gate @planned
  Scenario: EVA-015 - Evaluate with mocked functions
    Given corpus file withkeyword/test-with-builtin-mock.yaml and the full profile including http.send (PG-12)
    When every case runs through FacadeConformanceTarget with no HTTP handler able to reach the mocked URL
    Then every case passes, including "count" mocked by a function and "http.send" mocked by a value
    And the "http.send example" case returns the mock's decision, which proves no real call was made

  @EVA-016 @p1 @PAR-ENG-08 @E2E-P3-14 @in-process @gate @new
  Scenario: EVA-016 - Evaluate indexed rules
    Given 100 rules "allow if input.method == \"<M_i>\"" and EvalOptions with rule indexing on (default)
    When data.x.allow is evaluated with input.method "GET" and Trace = Full
    Then the Index event reports 1 candidate rule and the result is true
    And every runnable corpus case gives the same results as with indexing disabled

  @EVA-017 @p1 @PAR-ENG-08 @PAR-BI-05 @in-process @gate @new
  Scenario: EVA-017 - Evaluate unindexed rules
    Given the same 100 rules and EvalOptions with rule indexing disabled (PG-17)
    When data.x.allow is evaluated with input.method "GET" and Trace = Full
    Then the Index event reports 100 candidate rules and the result is true
    And all 27 "indexing" corpus cases pass with indexing disabled

  @EVA-018 @p1 @PAR-ENG-08 @PAR-CLI-04 @in-process @gate @new
  Scenario: EVA-018 - Early-exit optimization
    Given three rules "p := true if input.a", "p := true if input.b", "p := true if input.c" and all three inputs true
    When data.x.p is evaluated with Trace = Full, with early exit on (default) and then disabled (PG-17)
    Then both return true
    And the default trace has one Exit for p and the early-exit-disabled trace has three

  @EVA-019 @p0 @PAR-EMB-04 @E2E-P4-11 @in-process @gate @new
  Scenario: EVA-019 - Query cancellation
    Given a test builtin test.block() that waits on BuiltinContext.CancellationToken
    When EvaluateAsync is called with a CancellationToken that is cancelled after the builtin is entered
    Then the task faults with RegoEvalException code "eval_cancel_error", not OperationCanceledException
    And a pre-cancelled token gives the same error without invoking test.block()
    And opanet.eval.duration records the measurements with outcome=cancelled

  @EVA-020 @p0 @E2E-P4-11 @E2E-P7-10 @E2E-P7-16 @in-process @gate @existing
  Scenario: EVA-020 - Query timeout
    Given test.block() and EvalOptions.Timeout = 100 ms driven by a fake TimeProvider
    When evaluation enters the builtin and the fake time advances 100 ms
    Then RegoEvalException with code "eval_cancel_error" is thrown
    And the designer host maps the same timeout to 408 "eval_cancel_error"

  @EVA-021 @p0 @PAR-ENG-09 @E2E-P4-10 @in-process @gate @new
  Scenario: EVA-021 - Built-in execution failure
    Given module "default allow := false", "allow if to_number(input.limit) > 10" and "other := 1"
    When data.x is evaluated with input {"limit": "abc"} and default options
    Then the result is {"allow": false, "other": 1}
    When it is evaluated again with StrictBuiltinErrors = true
    Then RegoEvalException with code "eval_builtin_error" is thrown with a message ending in "invalid syntax"

  @EVA-022 @p0 @E2E-P4-05 @E2E-P4-01 @in-process @gate @existing
  Scenario: EVA-022 - Reuse prepared query
    Given one PreparedQuery for "data.authz.allow"
    When it is evaluated for each of the 5 inputs of E2E-P4-01 and then 64 times in parallel
    Then every evaluation returns the result expected for its own input

  @EVA-023 @p1 @PAR-LANG-05 @in-process @gate @planned
  Scenario: EVA-023 - Inter-query caching
    Given an engine with an inter-query builtin cache of max_size_bytes 1024 and a stub HTTP handler (PG-17)
    When one prepared query calling http.send with "cache": true is evaluated 3 times
    Then the handler sees 1 request
    And the oldest entry is evicted once the size limit is exceeded

  @EVA-024 @p0 @PAR-EMB-05 @in-process @gate @new
  Scenario: EVA-024 - Cache invalidation
    Given a stub handler answering {"v": 1} with "Cache-Control: max-age=60" and an inter-query cache
    When the query is evaluated at T0, the stub switches to {"v": 2}, and it is evaluated at T0+30 s and T0+61 s
    Then the results are 1, 1 and 2
    And the stub's request counts after each evaluation are 1, 1 and 2

  @EVA-025 @p1 @PAR-BI-14 @in-process @gate @planned
  Scenario: EVA-025 - Nondeterministic built-in evaluation
    Given EvalOptions.Seed = 42 and an ND builtin cache
    When a query calling rand.intn("x", 100), uuid.rfc4122("k") and time.now_ns() is evaluated twice with the same seed and clock
    Then both evaluations return identical values and the ND cache holds one entry per call
    And with a different seed rand.intn changes

  @EVA-026 @p0 @PAR-CMP-07 @in-process @gate @scope-gated
  Scenario: EVA-026 - Partial evaluation equivalence
    Given a policy with three allow rules, unknowns ["input"] and 20 inputs (PG-24, excluded by D6)
    When data.x.allow is partially evaluated and the residual is compiled into a new engine
    Then for every input the residual engine and the original engine return the same decision, including undefined

  @EVA-027 @p1 @E2E-P4-09 @E2E-P4-12 @E2E-P4-13 @in-process @gate @existing
  Scenario: EVA-027 - Evaluation tracing
    Given "s contains 1 if input.a or input.b" at v2 and input {"a":true,"b":true}
    When data.x.s is evaluated with Trace = Full
    Then the trace shows exactly one Exit for the rule body
    And Exit events carry locations on the evaluated expressions and the trace is capped at 50,000 events

  @EVA-028 @p1 @PAR-CLI-04 @in-process @gate @planned
  Scenario: EVA-028 - Evaluation profiling
    Given a policy with 3 rules
    When "opanet eval --profile --profile-sort num_eval --profile-limit 2 --count 3" runs (PG-18)
    Then the profile has 2 rows sorted by num_eval whose locations and counts equal the opa eval golden
    And timing columns are present but not compared

  @EVA-029 @p0 @E2E-P4-05 @in-process @gate @existing
  Scenario: EVA-029 - Input isolation between concurrent queries
    Given one PreparedQuery for "data.authz.allow"
    When 64 EvaluateAsync calls run in parallel, alternating {"user":{"admin":true}} and {"user":{"suspended":true}}
    Then every admin call returns Allowed = true and every suspended call returns undefined
    And no call throws

  @EVA-030 @p0 @E2E-P4-05 @E2E-P4-18 @E2E-P1-12 @in-process @gate @existing
  Scenario: EVA-030 - Deterministic results for deterministic policies
    Given every policy in testdata/opa-1.23.0/differential and one shared PreparedQuery
    When each is evaluated and serialized in the opa eval JSON shape, and the authz query is evaluated 64 times
    Then each serialized output equals its golden byte for byte, so set and object order follow OPA's total order
    And all 64 repeated results are identical
