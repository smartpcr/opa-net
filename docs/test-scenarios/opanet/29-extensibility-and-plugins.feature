@opanet @ts_29 @integration @extensibility
Feature: Extensibility and plugins
  OpaNet acceptance scenarios for catalog TS-29. Coverage map: docs/test-scenarios/coverage-map.md
  In scope today: custom builtins (IBuiltinImplementation via ConfigureBuiltins), builtin plug-in packages and
  capabilities files. Runtime plugins (plugin manager, decision-log, status, authentication and storage plugins)
  need OpaNet.Server, excluded by D6, so those scenarios are scope-gated. Go plugin loading has no .NET meaning.

  @PLG-001 @p0 @PAR-EXT-03 @in-process @gate @scope-gated
  Scenario: PLG-001 - Register custom plugin
    Given an in-process OpaNet.Server host with factory "recorder" registered and config plugins: {recorder: {x: 1}}
    When the host starts
    Then the recorder logs Validate(recorder) followed by New(recorder) with config {"x": 1}

  @PLG-002 @p0 @PAR-EXT-04 @in-process @gate @scope-gated
  Scenario: PLG-002 - Validate plugin configuration
    Given the PLG-001 host with config recorder: {x: "bad"}
    When the host starts
    Then startup fails with an error naming plugin "recorder" and field "x"
    And no New or Start call is recorded

  @PLG-003 @p0 @PAR-EXT-03 @in-process @gate @scope-gated
  Scenario: PLG-003 - Initialize plugin
    Given the PLG-001 host with factories "recorder" and "recorder2"
    When the host starts
    Then New(recorder) and New(recorder2) are recorded after both Validate calls and before any Start call

  @PLG-004 @p0 @PAR-EXT-03 @in-process @gate @scope-gated
  Scenario: PLG-004 - Start plugin
    Given the PLG-001 host
    When the host starts and one decision is requested
    Then Start(recorder) is recorded once
    And the decision is served only after Start returned

  @PLG-005 @p0 @PAR-EXT-03 @in-process @gate @scope-gated
  Scenario: PLG-005 - Stop plugin
    Given the started PLG-001 host
    When the host is disposed
    Then Stop(recorder) is recorded once, followed by Dispose(recorder) once

  @PLG-006 @p0 @PAR-CP-06 @loopback-http @ci-only @planned @scope-gated
  Scenario: PLG-006 - Reconfigure plugin
    Given a loopback service serving a discovery bundle whose decision enables a bundle and console decision logs
    When OpaNet.Server starts with only the discovery config, then the discovery bundle changes
    Then the configured bundle activates and decisions are logged, and the new config applies without restart

  @PLG-007 @p0 @PAR-EXT-04 @in-process @gate @scope-gated
  Scenario: PLG-007 - Handle plugin initialization failure
    Given the PLG-001 host with recorder2 depending on recorder, and recorder2.Start throwing InvalidOperationException("boom")
    When the host starts
    Then startup fails with an error containing "recorder2" and "boom"
    And Stop(recorder) and one Dispose per created plugin are recorded

  @PLG-008 @p0 @PAR-EXT-04 @in-process @gate @scope-gated
  Scenario: PLG-008 - Handle plugin runtime failure
    Given the started PLG-001 host where recorder2 then reports status ERROR with message "lost connection"
    When a decision, GET /health?plugins and GET /health are requested
    Then the decision is served, /health?plugins is 500 naming recorder2, and /health is 200
    And recorder stays in state OK

  @PLG-009 @p1 @PAR-OBS-10 @PAR-SRV-06 @loopback-http @ci-only @planned @scope-gated
  Scenario: PLG-009 - Report plugin state
    Given OpaNet.Server with a loopback status service, status.console true, and a bundle
    When the bundle activates and a decision is made
    Then the status report lists every plugin state in upstream's shape, GET /v1/status returns it, and /health?plugins follows the plugin states

  @PLG-010 @p1 @PAR-EXT-03 @in-process @gate @scope-gated
  Scenario: PLG-010 - Plugin lifecycle dependency ordering
    Given factories "recorder" and "recorder2", where recorder2 declares a dependency on recorder
    When the host starts and is then disposed
    Then the calls are Start(recorder), Start(recorder2), Stop(recorder2), Stop(recorder) in that order

  @PLG-011 @p1 @PAR-EXT-05 @in-process @gate @scope-gated
  Scenario: PLG-011 - Custom decision logging
    Given an in-process OpaNet.Server host with a custom decision-logger plugin set as decision_logs.plugin
    When 3 decisions are requested on POST /v1/data/x/allow
    Then the logger receives exactly 3 events whose decision_id equals the one in each response, with path "x/allow", input and result
    And a logger that throws on one event does not fail that request

  @PLG-012 @p1 @PAR-EXT-05 @in-process @gate @scope-gated
  Scenario: PLG-012 - Custom status reporting
    Given the PLG-011 host with a status listener registered and bundle "b" at revision "r1"
    When the bundle activates
    Then the listener receives a report naming bundle "b" at revision "r1" and every plugin in state OK

  @PLG-013 @p0 @PAR-EXT-06 @loopback-http @gate @scope-gated
  Scenario: PLG-013 - Custom authentication plugin
    Given a loopback bundle service requiring header "X-Test-Auth: token-1" and OpaNet.Server using credentials.plugin "testauth" that adds it
    When the bundle is downloaded, then the plugin is reconfigured to send "token-2"
    Then the first download activates the bundle; the next poll gets 401, the old revision stays active and status reports code 401
    And client logs contain neither token

  @PLG-014 @p1 @PAR-EXT-07 @in-process @gate @scope-gated
  Scenario: PLG-014 - Custom storage provider
    Given an in-process OpaNet.Server host with a recording custom store holding {"users": {"ann": {"role": "admin"}}}
    When GET /v1/data/users/ann, PUT /v1/data/users/bob {"role": "dev"}, and a PUT that the store rejects in commit are sent
    Then the read returns {"result": {"role": "admin"}}, the first write is committed and visible, and the rejected write leaves the data unchanged with an abort recorded

  @PLG-015 @p1 @PAR-EXT-08 @PAR-LANG-06 @in-process @gate @new
  Scenario: PLG-015 - Custom built-in function
    Given a test package AddAcmeBuiltins() that adds acme.lookup returning "v" for "k", and a capabilities file of the supported profile plus the acme.lookup(string) => string declaration
    When an engine is built with ConfigureBuiltins(b => b.AddAcmeBuiltins()) and WithCapabilities(Capabilities.Load(file)) and acme.lookup("k") is evaluated
    Then the result is "v"
    And acme.lookup(1) fails to compile with rego_type_error naming acme.lookup with have: (number) and want: (string)
    And with the default profile acme.lookup is an undefined-function rego_type_error
    And with the capabilities file but no implementation Build() throws RegoConfigurationException opanet_missing_builtins listing acme.lookup
    And an implementation throwing BuiltinException("lookup failed") makes the call undefined, or eval_builtin_error "acme.lookup: lookup failed" with StrictBuiltinErrors true

  @PLG-016 @p0 @PAR-EXT-09 @E2E-P4-05 @in-process @gate @new
  Scenario: PLG-016 - Custom built-in concurrency
    Given one PreparedQuery for "x := acme.echo(input.n)" where acme.echo returns its argument and records its BuiltinContext
    When 64 EvaluateAsync calls run in parallel with n from 0 to 63, one with an already-cancelled CancellationToken
    Then each of the 63 uncancelled calls returns x equal to its own n and the cancelled call throws eval_cancel_error
    And no two evaluations observed the same BuiltinContext.QueryCache instance

  @PLG-017 @p0 @E2E-P4-11 @in-process @gate @existing
  Scenario: PLG-017 - Custom built-in cancellation
    Given a test-only builtin that waits on BuiltinContext.CancellationToken and EvalOptions.Timeout 100 ms driven by a fake TimeProvider
    When evaluation enters the builtin and the fake time advances 100 ms
    Then RegoEvalException with code eval_cancel_error is thrown
    And opanet.eval.duration records one measurement tagged outcome=cancelled

  @PLG-018 @p1 @PAR-EXT-03 @in-process @gate @scope-gated
  Scenario: PLG-018 - Plugin resource cleanup
    Given the started PLG-001 host with recorder and recorder2
    When the host is disposed
    Then each plugin's Dispose is recorded exactly once and both plugins report 0 active timers and 0 open handles
