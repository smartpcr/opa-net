@opanet @ts_24 @nonfunctional @observability
Feature: Observability
  OpaNet acceptance scenarios for catalog TS-24. Coverage map: docs/test-scenarios/coverage-map.md
  In scope: the engine's ActivitySource and Meter "OpaNet.Rego" (rego.compile, rego.eval, opanet.compile.duration,
  opanet.eval.duration, opanet.builtin.errors), the language server's "OpaNet.Rego.LanguageServer" instruments, and the
  designer host's OpenTelemetry wiring, /healthz and logs (docs/runbooks/designer-host.md). OPA server telemetry
  (/metrics, decision-log and bundle metrics, distributed_tracing config) is excluded by D6 and runs against the
  scope-gated OpaNet.Server (PG-25, PG-27).

  @OBS-001 @p1 @PAR-SRV-11 @PAR-DES-05 @process @ci-only @new
  Scenario: OBS-001 - Structured JSON logging
    Given the published designer host started with --urls http://127.0.0.1:0 --Logging:Console:FormatterName json and no Workspace:Root
    When the client calls GET /api/v1/workspaces/w1/files and GET /healthz
    Then every stdout line is one JSON object with EventId, LogLevel, Category and Message
    And exactly one line has LogLevel "Warning", Category "OpaNet.Rego.Designer.WorkspaceEndpoints" and State.Key "Workspace:Root"

  @OBS-002 @p1 @PAR-SRV-09 @PAR-SRV-11 @PAR-DES-05 @process @ci-only @new
  Scenario: OBS-002 - Log severity filtering
    Given the published designer host started as in OBS-001 plus --Logging:LogLevel:OpaNet Error
    When the client calls GET /api/v1/workspaces/w1/files
    Then no stdout line has a Category starting "OpaNet." at a level below Error
    And the Microsoft.Hosting.Lifetime information lines are still written

  @OBS-003 @p1 @PAR-OBS-01 @process @ci-only @planned
  Scenario: OBS-003 - Prometheus metrics endpoint
    Given OpaNet.Server after PUT /v1/policies/x and POST /v1/data/x
    When the client sends GET /metrics
    Then the response is Prometheus text exposition with http_request_duration_seconds series using the configured buckets

  @OBS-004 @p1 @PAR-OBS-01 @PAR-DES-06 @designer-host @gate @new
  Scenario Outline: OBS-004 - HTTP request counter
    Given a DesignerHostFactory host with an in-memory span processor<config>
    When the client sends POST /api/v1/eval with <request>
    Then exactly one Microsoft.AspNetCore span is recorded with http.request.method POST, http.route /api/v1/eval and http.response.status_code <status>
    And its opanet.error.code tag is <code>

    Examples:
      | config                            | request                      | status | code                   |
      |                                   | the E2E-P7-08 request        | 200    | absent                 |
      |                                   | a module p if { x > 1 }      | 422    | rego_unsafe_var_error  |
      |                                   | the body { not json          | 400    | opanet_invalid_request |
      |  and Designer:EvalEnabled=false   | the E2E-P7-08 request        | 503    | opanet_eval_disabled   |

  @OBS-005 @p1 @PAR-OBS-01 @process @ci-only @planned
  Scenario: OBS-005 - HTTP request latency histogram
    Given OpaNet.Server with configured histogram buckets
    When the client sends PUT /v1/policies/x and POST /v1/data/x
    Then http_request_duration_seconds_bucket series exist for both handlers with exactly the configured bucket bounds

  @OBS-006 @p1 @na
  Scenario: OBS-006 - Go runtime metrics
    Given the behavior is not applicable to OpaNet: go_* runtime series have no .NET meaning; the equivalent is the System.Runtime meter and dotnet-counters

  @OBS-007 @p1 @PAR-OBS-22 @process @ci-only @scope-gated
  Scenario: OBS-007 - Process CPU and memory metrics
    Given OpaNet.Server after 10 POST /v1/data/x/allow requests
    When the client sends GET /metrics
    Then process_cpu_seconds_total, process_resident_memory_bytes and process_start_time_seconds each have one non-negative sample
    And on Linux process_open_fds is present

  @OBS-008 @p1 @E2E-P4-19 @E2E-P4-11 @E2E-P7-08 @PAR-CLI-04 @PAR-OBS-02 @in-process @gate @existing
  Scenario: OBS-008 - Policy evaluation timing
    Given a MeterListener subscribed to "OpaNet.Rego"
    When one query is evaluated successfully, and one is cancelled by EvalOptions.Timeout = 100 ms on a fake TimeProvider
    Then opanet.eval.duration records one measurement tagged outcome=ok and one tagged outcome=cancelled
    And POST /api/v1/eval on the designer host returns "metrics" and "durationMs"

  @OBS-009 @p1 @E2E-P4-19 @PAR-OBS-02 @in-process @gate @existing
  Scenario: OBS-009 - Policy compilation timing
    Given an ActivityListener and a MeterListener subscribed to "OpaNet.Rego"
    When one engine is built at the default Rego version
    Then a rego.compile activity is observed
    And opanet.compile.duration records one measurement tagged outcome=ok and rego_version=2

  @OBS-010 @p1 @PAR-OBS-10 @PAR-OBS-23 @process @ci-only @scope-gated
  Scenario: OBS-010 - Bundle download and activation metrics
    Given OpaNet.Server with status.prometheus true and bundle "main" whose r1 activates and whose r2 has a parse error
    When the client sends GET /metrics
    Then bundle_loaded_counter{name="main"} is 1 and bundle_failed_load_counter{name="main"} is 1
    And last_success_bundle_activation, last_success_bundle_download and bundle_loading_duration_ns are present for "main"

  @OBS-011 @p1 @PAR-OBS-24 @process @ci-only @scope-gated
  Scenario: OBS-011 - Decision-log delivery metrics
    Given OpaNet.Server with a log service answering 500 then 204, status.service and status.prometheus true
    When 3 decisions are made and all are delivered
    Then a status report during the failure has decision_logs.code "decision_log_error" with http_code 500 and a later one has none
    And the decision-log counters, named as at the pin, count 1 failed and at least 1 successful upload

  @OBS-012 @p1 @PAR-OBS-25 @process @ci-only @scope-gated
  Scenario: OBS-012 - Decision-log dropped-event metrics
    Given OpaNet.Server with reporting.buffer_type "event", buffer_size_limit_events 2 and a log service that always answers 500
    When 6 decisions are made
    Then the status report and GET /metrics give the buffer-drop counter the value 4

  @OBS-013 @p1 @E2E-P7-15 @PAR-OBS-03 @PAR-OBS-04 @PAR-DES-07 @loopback-http @gate @new
  Scenario: OBS-013 - OpenTelemetry trace export
    Given a fake OTLP/HTTP collector on 127.0.0.1:0 and a DesignerHostFactory host with Telemetry:OtlpEndpoint pointing at it and OTEL_EXPORTER_OTLP_PROTOCOL http/protobuf
    When the E2E-P7-08 request is sent with a traceparent of trace id T and the TracerProvider and MeterProvider are force-flushed
    Then the collector received spans rego.compile, rego.eval and the http.server span with trace id T and service.name "opanet-designer-host"
    And it received opanet.compile.duration and opanet.eval.duration on /v1/metrics
    And a host with only OTEL_EXPORTER_OTLP_TRACES_ENDPOINT set exports traces and no metrics
    And a host with Telemetry:OtlpEndpoint "not-a-uri" fails to start with InvalidOperationException naming Telemetry:OtlpEndpoint

  @OBS-014 @p1 @E2E-P7-15 @PAR-OBS-04 @designer-host @gate @existing
  Scenario: OBS-014 - Incoming trace-context propagation
    Given a DesignerHostFactory host and an ActivityListener on "OpaNet.Rego"
    When one POST /api/v1/eval is served with a traceparent header
    Then the rego.eval activity's trace id equals the traceparent's trace id

  @OBS-015 @p1 @PAR-OBS-04 @PAR-OBS-26 @loopback-http @gate @new
  Scenario: OBS-015 - Outgoing HTTP trace propagation
    Given an engine with AddNetBuiltins() using a real SocketsHttpHandler and a loopback stub that records headers
    And an ActivityListener sampling "OpaNet.Rego" and "System.Net.Http"
    When http.send to the stub is evaluated inside a parent activity with trace id T
    Then the stub saw exactly one request whose traceparent has trace id T
    And its parent span id is the client HTTP span, which descends from the rego.eval activity

  @OBS-016 @p1 @PAR-OBS-05 @process @ci-only @planned
  Scenario: OBS-016 - Correlate traces with decision ID
    Given OpaNet.Server exporting spans to an in-test collector with console decision logs and a system.authz policy denying one path
    When the client calls an allowed and a denied path
    Then the allowed decision's log entry has decision_id, and trace_id and span_id equal to its server span
    And the denied call still has a server span with status 401

  @OBS-017 @p1 @PAR-REL-15 @loopback-http @gate @new
  Scenario: OBS-017 - OTLP collector unavailable
    Given a DesignerHostFactory host with Telemetry:OtlpEndpoint pointing at a 127.0.0.1 port with nothing listening
    When the E2E-P7-08 request is sent 20 times and both providers are force-flushed with a 5,000 ms limit
    Then all 20 evaluations return 200 with results[0] = true and GET /healthz returns 200
    And both ForceFlush calls return without throwing and no OpaNet.* log entry is at level Error

  @OBS-018 @p1 @PAR-OBS-27 @process @ci-only @scope-gated
  Scenario Outline: OBS-018 - Trace sampling configuration
    Given OpaNet.Server exporting spans to an in-test collector with distributed_tracing.sample_percentage <percent>
    When it receives 10 requests without traceparent and 1 with a sampled traceparent
    Then the collector receives <spans> server spans

    Examples:
      | percent | spans |
      | 0       | 1     |
      | 100     | 11    |

  @OBS-019 @p1 @PAR-CLI-03 @PAR-SRV-07 @golden @gate @planned
  Scenario: OBS-019 - Query explanation output
    Given a policy with a failing and a succeeding rule
    When opanet eval runs with --explain full, notes, fails and debug, with and without --var-values, in pretty and json formats
    Then each output equals the golden from opa 1.23.0 after path normalisation

  @OBS-020 @p1 @PAR-CLI-04 @in-process @gate @planned
  Scenario: OBS-020 - Evaluation profiling
    Given a policy with 3 rules
    When opanet eval runs with --profile --profile-sort num_eval --profile-limit 2 --count 3
    Then the profile has 2 rows sorted by num_eval with locations and counts equal to the golden

  @OBS-021 @p1 @PAR-OBS-28 @in-process @gate @new
  Scenario: OBS-021 - Metric cardinality under load
    Given a MeterListener on "OpaNet.Rego" and "OpaNet.Rego.LanguageServer" recording every tag set
    When 500 distinct engines are built (100 failing), each built engine evaluates a distinct input, and 200 hovers run on distinct documents
    Then opanet.compile.duration has at most 4 tag sets and opanet.eval.duration only outcome values ok, undefined, error and cancelled
    And opanet.builtin.errors has the single tag set builtin=json.unmarshal
    And no tag value contains a package name, input value, document URI or query text

  @OBS-022 @p1 @PAR-PERF-26 @in-process @ci-only @new
  Scenario: OBS-022 - Telemetry resource consumption
    Given the benchmark TelemetryOverheadBenchmarks evaluating the E2E-P4-01 query with and without telemetry listeners
    When BenchmarkSmokeTests runs on the gate and the benchmarks CI job runs it with --filter "*TelemetryOverhead*"
    Then both variants return Allowed = true and the smoke test passes
    And mean time and allocated bytes per operation are uploaded for both variants without a threshold
