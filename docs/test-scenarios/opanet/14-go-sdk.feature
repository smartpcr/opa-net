@opanet @ts_14 @embedding @sdk
Feature: Go SDK (mapped to the OpaNet .NET embedding facade)
  OpaNet acceptance scenarios for catalog TS-14. Coverage map: docs/test-scenarios/coverage-map.md
  Go's v1/rego maps to RegoEngineBuilder -> RegoEngine -> PreparedQuery -> ResultSet with EvalOptions.
  Go's v1/sdk (decisions with plugins), custom stores and custom plugins are scope-gated by D6.

  Background:
    Given "authz.rego" is the brief's v2 policy deciding "data.authz.allow" from input.user

  @SDK-001 @p0 @E2E-P4-01 @in-process @gate @existing
  Scenario: SDK-001 - Initialize embedded OPA instance
    Given a RegoEngineBuilder with default options (Rego v2, Capabilities.Supported)
    When "authz.rego" is added and Build() is called
    Then a RegoEngine is returned whose DefaultRegoVersion is V2
    And Prepare("data.authz.allow") followed by EvaluateAsync({"user":{"admin":true}}) gives ResultSet.Allowed = true

  @SDK-002 @p0 @E2E-P4-01 @in-process @gate @existing
  Scenario: SDK-002 - Load policy programmatically
    Given a RegoEngineBuilder
    When AddModule("authz.rego", text) is called and the engine is built
    Then "data.authz.allow" with {"user":{"locked":true}} is undefined and with {} is true

  @SDK-003 @p0 @E2E-P4-07 @PAR-EMB-08 @in-process @gate @new
  Scenario: SDK-003 - Load data programmatically
    Given AddData({"a": {"x": 1}}), AddData({"y": 2}, "a") and AddData({"z": 3}, "b/c"), each JsonDocument disposed after the call
    And the module "package q" with "r := [data.a.x, data.a.y, data.b.c.z]"
    When the engine is built and "data.q.r" is evaluated
    Then the result is [1, 2, 3]
    And AddData([1]) throws ArgumentException "Data mounted at the root of data must be a JSON object."
    And AddData({"x": 2}, "a") after AddData({"a": {"x": 1}}) throws ArgumentException "Data conflict: data.a.x is already defined."

  @SDK-004 @p0 @E2E-P4-01 @in-process @gate @existing
  Scenario: SDK-004 - Evaluate policy through rego package
    Given an engine built from "authz.rego"
    When "data.authz.allow" is prepared and evaluated with {"user":{"admin":false,"suspended":true}}
    Then ResultSet.Allowed is false and ResultSet.IsUndefined is true

  @SDK-005 @p0 @PAR-EMB-02 @in-process @gate @planned @scope-gated
  Scenario: SDK-005 - Evaluate decision through SDK
    Given an OpaNet SDK object configured with a bundle on disk and console decision logging
    When Decision(path, input) is called with a custom decision-id factory
    Then the result, decision id, provenance and metrics match upstream's shape
    And one decision-log event with the same id is emitted

  @SDK-006 @p0 @E2E-P4-01 @E2E-P4-02 @in-process @gate @existing
  Scenario: SDK-006 - Prepare query
    Given an engine built from "authz.rego"
    When RegoEngine.Prepare("data.authz.allow") is called
    Then a PreparedQuery is returned whose Query is "data.authz.allow"
    And a builder holding "p if { x > 1 }" throws RegoCompileException with code "rego_unsafe_var_error" on Build()

  @SDK-007 @p0 @E2E-P4-05 @in-process @gate @existing
  Scenario: SDK-007 - Reuse prepared query with different inputs
    Given one PreparedQuery for "data.authz.allow"
    When it is evaluated with {"user":{"admin":true}} and with {"user":{"suspended":true}} in alternation
    Then every admin call returns Allowed = true and every suspended call is undefined

  @SDK-008 @p0 @E2E-P4-05 @in-process @gate @existing
  Scenario: SDK-008 - Execute prepared query concurrently
    Given one PreparedQuery for "data.authz.allow"
    When 64 EvaluateAsync calls run in parallel with alternating admin and suspended inputs
    Then every admin call returns true, every suspended call is undefined, and no call throws

  @SDK-009 @p0 @E2E-P4-11 @PAR-EMB-04 @in-process @gate @new
  Scenario: SDK-009 - Cancel evaluation using Go context
    Given the test-only builtin "test.block()" that waits on BuiltinContext.CancellationToken, declared through a custom capabilities file
    When EvaluateAsync runs with an already-cancelled CancellationToken, and again with a token cancelled once the builtin is entered
    Then both tasks fault with RegoEvalException code "eval_cancel_error" and Task.IsCanceled is false
    And no OperationCanceledException reaches the caller
    And "opanet.eval.duration" records two measurements tagged outcome=cancelled

  @SDK-010 @p0 @E2E-P4-11 @in-process @gate @existing
  Scenario: SDK-010 - Configure evaluation timeout
    Given the test-only builtin "test.block()" and EvalOptions.Timeout = 100 ms driven by a fake TimeProvider
    When evaluation enters the builtin and the fake time advances 100 ms
    Then RegoEvalException with code "eval_cancel_error" is thrown
    And "opanet.eval.duration" records one measurement tagged outcome=cancelled

  @SDK-011 @p1 @E2E-P4-08 @PAR-LANG-06 @in-process @gate @planned
  Scenario: SDK-011 - Register custom built-in function
    Given a builder that declares "acme.lookup(string) => string" with an implementation, without a capabilities file
    When a module calling acme.lookup("k") is evaluated
    Then the implementation's value is returned and the argument is type-checked
    And a module calling "http.send" while "http.send" is listed as unsafe fails with "unsafe built-in function calls in expression: http.send"

  @SDK-012 @p1 @PAR-STO-11 @in-process @gate @scope-gated
  Scenario: SDK-012 - Supply custom storage implementation
    Given a builder configured with a caller-supplied store (PG-31 seam) serving "/users/alice" = {"role": "admin"} and recording transactions
    When "data.users.alice.role" is evaluated 3 times and a missing path once
    Then the results are "admin" three times and undefined once
    And every transaction opened is closed and no write transaction is opened

  @SDK-013 @p1 @PAR-EXT-02 @in-process @gate @scope-gated
  Scenario: SDK-013 - Supply custom plugin
    Given the PG-28 plugin manager with a registered factory "test_plugin" requiring a "greeting"
    When the manager starts with {"greeting": "hi"}, is reconfigured with {"greeting": "bye"} and is stopped
    Then the plugin records Start, Reconfigure(bye) and Stop in that order
    And starting with {} fails with the factory's validation error and creates no plugin

  @SDK-014 @p0 @PAR-EMB-02 @PAR-EMB-10 @in-process @gate @new
  Scenario: SDK-014 - Reconfigure embedded instance
    Given engine A built with data {"cfg": {"mode": "a"}} and its prepared query "data.cfg.mode"
    When engine A2 is built from A's inputs with data {"cfg": {"mode": "a2"}}
    Then A's prepared query still returns "a"
    And A2's prepared query returns "a2"

  @SDK-015 @p0 @PAR-EMB-10 @in-process @gate @new
  Scenario: SDK-015 - Initialize multiple isolated instances
    Given engine A (default v2, "negation.rego", data mode "a") and engine B (WithRegoVersion(V1), the same module, data mode "b", test builtin "t.count()")
    When both are evaluated alternately on 4 threads with "data.neg.deny" and input {"user": {}}, and with "data.cfg.mode"
    Then A returns true and "a", and B returns undefined and "b", on every call
    And a module calling "t.count()" fails to build with A's configuration with "rego_type_error" and builds with B's

  @SDK-016 @p0 @PAR-EMB-11 @in-process @gate @new
  Scenario: SDK-016 - Shut down embedded instance
    Given an engine and prepared query created in a non-inlined helper that runs 100 evaluations and returns only weak references
    When the helper returns and the test forces a full garbage collection
    Then both weak references report IsAlive = false
    And RegoEngine and PreparedQuery implement neither IDisposable nor IAsyncDisposable

  @SDK-017 @p1 @PAR-EMB-11 @in-process @gate @new
  Scenario: SDK-017 - Verify goroutine cleanup
    Given an ActivityListener on "OpaNet.Rego" and 100 completed evaluations, some with Trace = Full and Metrics = true
    When all evaluation tasks have been awaited
    Then every task is RanToCompletion
    And every "rego.compile" and "rego.eval" activity that started has stopped

  @SDK-018 @p1 @PAR-REL-04 @local-fs @gate @new
  Scenario: SDK-018 - Verify resource cleanup after initialization failure
    Given a TempDirFixture with "corrupt.tar.gz" holding the ASCII bytes "not a gzip" and a bundle directory "bad/" with an unparsable "p.rego"
    When TarGzBundleSource(File.OpenRead("corrupt.tar.gz")) and BundleReader.Read(DirectoryBundleSource("bad/")) are called
    Then they throw "opanet_invalid_bundle" and "rego_parse_error"
    And File.Delete("corrupt.tar.gz") and Directory.Delete("bad/", true) then succeed on Windows and Linux
    And a failed Build() records one "opanet.compile.duration" measurement tagged outcome=error

  @SDK-019 @p1 @E2E-P4-19 @E2E-P7-15 @E2E-P7-08 @in-process @designer-host @gate @existing
  Scenario: SDK-019 - Propagate metrics and tracing
    Given an ActivityListener and a MeterListener subscribed to "OpaNet.Rego"
    When one engine is built and one query evaluated successfully
    Then activities "rego.compile" and "rego.eval" are observed
    And "opanet.compile.duration" (outcome=ok, rego_version=2) and "opanet.eval.duration" (outcome=ok) each record one measurement
    And the designer host propagates the caller's trace context and returns "metrics" in the /api/v1/eval response

  @SDK-020 @p0 @E2E-P4-02 @E2E-P4-10 @in-process @gate @existing
  Scenario: SDK-020 - Handle evaluation errors programmatically
    Given the module "p := 1 if true" and "p := 2 if true" in package x
    When "data.x.p" is evaluated
    Then RegoEvalException with code "eval_conflict_error" is thrown with upstream's message
    And a module "p if { x > 1 }" throws RegoCompileException whose Errors[0] has code "rego_unsafe_var_error", message "var x is unsafe" and row 2
