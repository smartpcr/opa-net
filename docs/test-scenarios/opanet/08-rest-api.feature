@opanet @ts_08 @api @rest-api
Feature: REST API
  OpaNet acceptance scenarios for catalog TS-08. Coverage map: docs/test-scenarios/coverage-map.md
  OPA's REST API is excluded by D6. Every server step below runs against the scope-gated OpaNet.Server (PG-25),
  started as "opanet run --server --addr 127.0.0.1:0 --log-format json" in a fresh temp directory, with readiness
  polled on GET /health. The designer host's /api/v1/eval and /healthz are OpaNet-only routes, not OPA's API.

  @API-001 @p0 @PAR-SRV-04 @process @ci-only @planned
  Scenario: API-001 - GET /v1/policies
    Given OpaNet.Server with policies "a.rego" and "b/c.rego" uploaded through PUT /v1/policies
    When the client sends GET /v1/policies
    Then the status is 200 and "result" lists exactly the ids "a.rego" and "b/c.rego" with their raw text and AST, as upstream

  @API-002 @p0 @PAR-SRV-04 @process @ci-only @planned
  Scenario: API-002 - GET /v1/policies/{id}
    Given OpaNet.Server with policy "a.rego" uploaded through PUT /v1/policies/a.rego
    When the client sends GET /v1/policies/a.rego and GET /v1/policies/missing.rego
    Then the first returns 200 with "result.id" = "a.rego" and the uploaded "raw" text
    And the second returns 404 with code "resource_not_found"

  @API-003 @p0 @PAR-SRV-04 @process @ci-only @planned
  Scenario: API-003 - PUT /v1/policies/{id}
    Given OpaNet.Server with no policies
    When the client PUTs a valid policy, a policy with a parse error, a policy with a compile error and the valid policy again
    Then the valid PUTs return 200 with an empty object body and are idempotent
    And the invalid PUTs return 400 with OPA's error list and leave GET /v1/policies unchanged

  @API-004 @p0 @PAR-SRV-04 @process @ci-only @planned
  Scenario: API-004 - DELETE /v1/policies/{id}
    Given OpaNet.Server with policy "a.rego" defining data.a.allow := true
    When the client sends DELETE /v1/policies/a.rego and then POST /v1/data/a/allow
    Then the delete returns 200 and the decision has no "result"

  @API-005 @p0 @PAR-SRV-01 @process @ci-only @planned
  Scenario: API-005 - GET /v1/data/{path}
    Given OpaNet.Server with policy "x.rego" (allow if input.user == "alice") and a data file
    When the client sends GET /v1/data/x/allow?input=..., GET /v1/data/missing and GET /v1/data/x/allow?pretty&provenance
    Then the results equal upstream's: the decision value, "{}" for the undefined path, indented JSON and provenance with version and bundle revisions

  @API-006 @p0 @PAR-SRV-01 @process @ci-only @planned
  Scenario: API-006 - POST /v1/data/{path}
    Given OpaNet.Server with policy "x.rego"
    When the client POSTs {"input": {"user": "alice"}} and then a body without "input" to /v1/data/x/allow
    Then the first returns 200 {"result": true}
    And the second returns 200 with upstream's "api_usage_warning" warning

  @API-007 @p0 @PAR-SRV-02 @process @ci-only @planned
  Scenario: API-007 - PUT /v1/data/{path}
    Given OpaNet.Server with a bundle whose roots are ["app"]
    When the client PUTs /v1/data/cfg as JSON, then as YAML, then again with "If-None-Match: *", then PUTs /v1/data/app/x
    Then the writes are visible to the next read
    And "If-None-Match: *" on the existing document returns 304
    And the write under the bundle root returns 400 with upstream's error and changes nothing

  @API-008 @p0 @PAR-SRV-02 @process @ci-only @planned
  Scenario: API-008 - PATCH /v1/data/{path}
    Given OpaNet.Server with /v1/data/cfg = {"a": 1}
    When the client PATCHes /v1/data/cfg with [{"op": "add", "path": "/b", "value": 2}]
    Then the status is 204 and GET /v1/data/cfg returns {"result": {"a": 1, "b": 2}}

  @API-009 @p0 @PAR-SRV-02 @process @ci-only @planned
  Scenario: API-009 - DELETE /v1/data/{path}
    Given OpaNet.Server with /v1/data/cfg written by PUT
    When the client sends DELETE /v1/data/cfg and then GET /v1/data/cfg
    Then the delete returns 204 and the read has no "result"

  @API-010 @p0 @PAR-SRV-05 @process @ci-only @planned
  Scenario: API-010 - GET/POST /v1/query
    Given OpaNet.Server with data {"x": {"a": 1, "b": 2}}
    When the client sends GET /v1/query?q=data.x[k], POST /v1/query with input, a malformed query and a query calling http.send
    Then the bindings equal upstream's
    And the malformed query returns 400 with OPA's parse error
    And the http.send query is rejected as an unsafe builtin

  @API-011 @p0 @PAR-CMP-01 @process @ci-only @planned
  Scenario: API-011 - POST /v1/compile
    Given OpaNet.Server with the PAR-LANG-08 policy set and console decision logs (needs partial evaluation, PG-24)
    When the client POSTs /v1/compile with query, input, unknowns and options.disableInlining, sequentially and from 8 concurrent tasks
    Then each result equals its partial-evaluation golden from opa 1.23.0
    And no concurrent request fails, and each compile is decision-logged with its result

  @API-012 @p0 @PAR-SRV-06 @process @ci-only @planned
  Scenario: API-012 - GET /health
    Given OpaNet.Server that has finished starting
    When the client sends GET /health
    Then the status is 200 with body {}

  @API-013 @p0 @PAR-SRV-06 @PAR-CP-01 @process @ci-only @planned
  Scenario: API-013 - GET /health?bundles
    Given OpaNet.Server configured with bundle "main" from a loopback bundle service that delays its first response
    When the client polls GET /health?bundles before and after the bundle activates
    Then the status is 500 naming the not-yet-activated bundle, then 200 after activation

  @API-014 @p0 @PAR-SRV-06 @process @ci-only @planned
  Scenario: API-014 - GET /health?plugins
    Given OpaNet.Server with the decision_logs plugin enabled and not yet OK
    When the client sends GET /health?plugins and GET /health?plugins&exclude-plugin=decision_logs
    Then the results follow plugin state as upstream, and the excluded plugin does not affect the second call

  @API-015 @p1 @PAR-SRV-11 @PAR-CP-09 @process @ci-only @planned
  Scenario: API-015 - GET /v1/config
    Given OpaNet.Server started with a config file holding a service bearer token and "--set" overrides
    When the client sends GET /v1/config
    Then the status is 200 and the merged config is returned without the token

  @API-016 @p1 @PAR-SRV-11 @PAR-OBS-10 @process @ci-only @planned
  Scenario: API-016 - GET /v1/status
    Given one OpaNet.Server without the status plugin and one with status.console enabled and an active bundle
    When the client sends GET /v1/status to each
    Then the first returns 500 as upstream, and the second returns the last status report

  @API-017 @p1 @PAR-OBS-01 @process @ci-only @planned
  Scenario: API-017 - GET /metrics
    Given OpaNet.Server after PUT /v1/policies/x and POST /v1/data/x
    When the client sends GET /metrics
    Then http_request_duration_seconds_count has series with handler "v1/policies" and "v1/data" and "code" and "method" labels

  @API-018 @p0 @PAR-SRV-03 @process @ci-only @planned
  Scenario: API-018 - Default decision endpoint
    Given OpaNet.Server with data.system.main defined
    When the client POSTs a bare input to / and to /v0/data/x/allow, and sends GET /
    Then POST / evaluates system.main, /v0/data returns the bare value, an undefined v0 decision returns 404, and GET / returns the HTML query page

  @API-019 @p0 @PAR-SRV-20 @process @ci-only @scope-gated
  Scenario: API-019 - Unsupported HTTP method
    Given OpaNet.Server with policy "x.rego" and a recorded GET /v1/data/x baseline
    When the client sends PATCH /v1/query and TRACE /v1/data/x/allow
    Then both return 405
    And GET /v1/data/x still equals the baseline

  @API-020 @p1 @PAR-SRV-20 @process @ci-only @scope-gated
  Scenario: API-020 - Invalid content type
    Given OpaNet.Server with policy "x.rego" (allow if input.user == "alice")
    When the client POSTs {"input": {"user": "alice"}} to /v1/data/x/allow with "Content-Type: text/plain"
    Then the status is 200 with {"result": true}, because upstream changes decoder only for a YAML content type

  @API-021 @p0 @PAR-SRV-20 @process @ci-only @scope-gated
  Scenario Outline: API-021 - Malformed request body
    Given OpaNet.Server with policy "x.rego"
    When the client POSTs "<body>" to /v1/data/x/allow with content type "<type>"
    Then the status is 400 with code "invalid_parameter" and a message starting "body contains malformed input document"

    Examples:
      | type               | body        |
      | application/json   | {"input": { |
      | application/x-yaml | input: [    |

  @API-022 @p0 @PAR-SRV-01 @PAR-SRV-20 @process @ci-only @scope-gated
  Scenario: API-022 - Missing request parameters
    Given OpaNet.Server with policy "x.rego"
    When the client sends GET /v1/query without "q" and POST /v1/data/x/allow without "input"
    Then the first returns 400 with code "invalid_parameter" naming the missing "q"
    And the second returns 200 with the "api_usage_warning" warning

  @API-023 @p0 @PAR-SRV-01 @PAR-SRV-02 @PAR-SRV-03 @PAR-SRV-04 @PAR-SRV-05 @PAR-SRV-11 @process @ci-only @planned
  Scenario Outline: API-023 - HTTP status code correctness
    Given OpaNet.Server set up as in <scenario>
    When the client sends <request>
    Then the status is <status>, as upstream

    Examples:
      | scenario   | request                                             | status |
      | PAR-SRV-01 | GET /v1/data/x/allow with input                     | 200    |
      | PAR-SRV-02 | PUT /v1/data/cfg with If-None-Match: * on existing  | 304    |
      | PAR-SRV-02 | PUT /v1/data/app/x under a bundle root              | 400    |
      | PAR-SRV-03 | POST /v0/data/missing                               | 404    |
      | PAR-SRV-04 | PUT /v1/policies/bad.rego with a parse error        | 400    |
      | PAR-SRV-05 | GET /v1/query with a malformed query                | 400    |
      | PAR-SRV-11 | GET /v1/status without the status plugin            | 500    |

  @API-024 @p0 @PAR-SRV-02 @PAR-SRV-04 @PAR-SRV-05 @process @ci-only @planned
  Scenario: API-024 - Error response schema
    Given OpaNet.Server with no policies
    When the client PUTs a policy with a parse error, sends a malformed query and writes under a bundle root
    Then each body is upstream's error object with "code", "message" and, for compile and parse failures, an "errors" list with code, message and location

  @API-025 @p1 @PAR-SRV-08 @PAR-NET-09 @process @ci-only @scope-gated
  Scenario: API-025 - Large request body
    Given OpaNet.Server with server.decoding.max_length = 1048576 and policy n := count(input.items)
    When the client POSTs uncompressed bodies of exactly 1,048,576 bytes and 1,048,577 bytes to /v1/data/x/n
    Then the first returns 200 with the item count
    And the second returns 400 with code "invalid_parameter" and upstream's "request body too large" message, and the next small request returns 200

  @API-026 @p1 @PAR-SRV-08 @process @ci-only @planned
  Scenario: API-026 - Compressed request and response handling
    Given OpaNet.Server with gzip.max_length set low and server.encoding.gzip.min_length = 1024
    When the client sends a gzip body under the limit, one over the limit, and requests a large and a small result with "Accept-Encoding: gzip"
    Then the first succeeds, the second is rejected with upstream's error naming size and limit
    And only the large response is gzip-encoded

  @API-027 @p1 @PAR-NET-10 @process @ci-only @scope-gated
  Scenario: API-027 - HTTP keep-alive
    Given OpaNet.Server and a client with MaxConnectionsPerServer = 1 that counts TCP connections
    When the client sends 50 sequential HTTP/1.1 requests, then one with "Connection: close", then one more
    Then the 50 requests use exactly 1 connection, and the last request opens a second one

  @API-028 @p0 @PAR-SRV-10 @process @ci-only @planned
  Scenario: API-028 - Concurrent API requests
    Given OpaNet.Server with the in-memory store and policy test.p := true
    When Environment.ProcessorCount tasks each send 1,000 POST /v1/data/test/p
    Then every response is 200 with {"result": true} and no error is logged

  @API-029 @p1 @PAR-OBS-06 @PAR-OBS-12 @process @ci-only @scope-gated
  Scenario: API-029 - Decision ID generation
    Given OpaNet.Server with decision_logs.console = true
    When the client sends 100 POST /v1/data/x/allow requests and 1 GET /v1/data/x
    Then all 101 responses carry distinct RFC 4122 version-4 "decision_id" values
    And each id appears in exactly one console decision-log entry

  @API-030 @p1 @PAR-SRV-07 @PAR-OBS-02 @process @ci-only @planned
  Scenario: API-030 - Metrics and explanation parameters
    Given OpaNet.Server with a labelled policy and a rule that divides by zero
    When the client calls /v1/data with ?explain=full, ?explain=notes, ?metrics, ?instrument, ?strict-builtin-errors and ?rule_labels
    Then each response carries the upstream-shaped "explanation", "metrics", error or "rule_labels" field
    And a second identical ?metrics&instrument request has no compile-stage timers and counter_server_query_cache_hit = 1

  @API-031 @p1 @PAR-DES-02 @designer-host @gate @new
  Scenario: API-031 - Client disconnect during evaluation
    Given a DesignerHostFactory host with a FakeTimeProvider and the test builtin test.block() registered through ConfigureBuiltins
    And a MeterListener on "OpaNet.Rego"
    When the client POSTs /api/v1/eval calling test.block() with timeoutMs 30000 and cancels the request after the builtin is entered
    Then the builtin observes cancellation without any fake-time advance
    And opanet.eval.duration records one measurement tagged outcome=cancelled
    And the rego.eval activity ends with status Error and description "eval_cancel_error"
    And a following E2E-P7-08 request returns 200 with results[0] = true

  @API-032 @p0 @E2E-P7-09 @PAR-SRV-08 @PAR-NET-09 @process @ci-only @scope-gated
  Scenario: API-032 - Request size limits
    Given OpaNet.Server with server.decoding.max_length = 1048576
    When the client POSTs an uncompressed 1,048,577-byte body to /v1/data/x/n
    Then the status is 400 with code "invalid_parameter" and nothing is evaluated
    And the designer host's own 1 MiB limit (413 opanet_body_too_large) stays proven by E2E-P7-09

  @API-033 @p1 @PAR-SRV-04 @PAR-NET-04 @PAR-SRV-21 @process @ci-only @scope-gated
  Scenario Outline: API-033 - URL encoding and special characters
    Given OpaNet.Server with data {"a b": {"x/y": 1, "é": 2, "100%": 3}}
    When the client sends GET <path>
    Then the response is {"result": <value>}, as recorded from opa 1.23.0

    Examples:
      | path                    | value |
      | /v1/data/a%20b/x%2Fy    | 1     |
      | /v1/data/a%20b/%C3%A9   | 2     |
      | /v1/data/a%20b/100%25   | 3     |
