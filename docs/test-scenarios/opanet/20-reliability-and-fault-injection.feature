@opanet @ts_20 @nonfunctional @reliability
Feature: Reliability and fault injection
  OpaNet acceptance scenarios for catalog TS-20. Coverage map: docs/test-scenarios/coverage-map.md
  In scope: the engine and its injected seams (IClock, IDnsResolver, HttpMessageHandler, TimeProvider), CLI file writes,
  and the designer host's isolation and restart behavior. Bundle download, discovery, decision logs and status are
  scope-gated (D6, PG-28/PG-29).

  @REL-001 @p0 @PAR-REL-05 @E2E-P8-02 @process @ci-only @new
  Scenario: REL-001 - Unexpected process termination
    Given the published designer host started as a child process with "--urls http://127.0.0.1:0 --Workspace:Root <temp>/ws"
    And "d.rego" was saved with PUT and answered 201 with etag "Ed"
    When the process tree is killed with Process.Kill(entireProcessTree: true) and the host is started again on the same root
    Then GET /healthz returns 200
    And GET /api/v1/workspaces/{ws}/files lists "d.rego" with etag "Ed" and no temporary file
    And a new /lsp client completes "initialize"

  @REL-002 @p0 @PAR-REL-05 @E2E-P8-02 @process @ci-only @new
  Scenario: REL-002 - Graceful service restart
    Given the published designer host with saved files "a.rego", "b.rego", "c.rego" and an open /lsp session
    And an in-flight POST /api/v1/eval of count([1 | some i in numbers.range(1, 3000); some j in numbers.range(1, 3000)])
    When the platform interrupt is sent to the host process
    Then the in-flight eval returns 200 with results[0] = 9000000
    And the /lsp socket closes with status 1001 and new connections are refused
    And the process exits with code 0 within 35 seconds
    And after a restart the three files are listed with their previous etags

  @REL-003 @p0 @PAR-CP-04 @process @ci-only @planned
  Scenario: REL-003 - Host reboot
    Given the server with a loopback bundle service, "persist: true" and a persistence_directory, and the bundle activated
    When the server stops, the bundle service stops, and the server starts again
    Then decisions are served from the persisted bundle immediately after the restart

  @REL-004 @p0 @PAR-CP-21 @process @ci-only @scope-gated
  Scenario: REL-004 - Bundle server unavailable
    Given the server with revision "r1" active from a loopback bundle service, min_delay_seconds 1 and max_delay_seconds 4
    When the bundle service is stopped, then answers 500, 503 and 429 with "Retry-After: 1"
    Then POST /v1/data/x/allow keeps returning true and /health?bundles stays 200
    And the service's recorded request gaps are between 1 and 4 seconds and grow across consecutive failures
    And after the service serves revision "r2" the decision changes within 4 seconds

  @REL-005 @p0 @PAR-CP-22 @process @ci-only @scope-gated
  Scenario: REL-005 - Discovery server unavailable
    Given the server configured by a loopback discovery service that enabled bundle "b" (revision "r1") and console decision logs
    When the discovery service is stopped, then answers 503
    Then decisions keep coming from "r1" and each one is still written to the console decision log
    And GET /v1/config is unchanged

  @REL-006 @p0 @PAR-OBS-21 @process @ci-only @scope-gated
  Scenario: REL-006 - Decision-log server unavailable
    Given the server with decision_logs.reporting.buffer_type "event" and buffer_size_limit_events 5, and a log service answering 503
    When 10 decisions are made and the log service then recovers
    Then all 10 decisions return 200 with correct results
    And the log service receives exactly the 5 newest decision events
    And the next status report counts 5 dropped events

  @REL-007 @p0 @PAR-OBS-21 @process @ci-only @scope-gated
  Scenario: REL-007 - Status server unavailable
    Given the server with status.service pointing at a loopback status service answering 503
    When decisions are made and the status service then recovers
    Then every decision returns 200 and /health stays 200 while the service is down
    And the log has upstream's status-upload error, and after recovery the service receives a report with the active revision

  @REL-008 @p0 @PAR-REL-06 @PAR-BI-10 @in-process @gate @new
  Scenario: REL-008 - DNS failure
    Given AddNetBuiltins() with a fake IDnsResolver that throws SocketException(HostNotFound) twice and then returns "10.0.0.1"
    When net.lookup_ip_addr("svc.example.test") is evaluated non-strict, then with StrictBuiltinErrors = true, then non-strict
    Then the first result is undefined
    And the second fails with eval_builtin_error carrying upstream's lookup-failure text
    And the third returns {"10.0.0.1"}

  @REL-009 @p0 @PAR-REL-07 @E2E-P9-01 @E2E-P9-02 @in-process @gate @new
  Scenario: REL-009 - Network partition
    Given AddNetBuiltins() with an HttpMessageHandler and an IDnsResolver that throw on every call and count calls
    And the rule local_ok if input.user == "alice"
    When data.p.local_ok is evaluated 1,000 times with {"user": "alice"}
    Then every result is true
    And the handler and resolver call counts are 0

  @REL-010 @p0 @PAR-REL-08 @E2E-P4-11 @E2E-P7-10 @in-process @gate @new
  Scenario: REL-010 - High network latency
    Given a stub HttpMessageHandler that completes only when its CancellationToken fires, and one FakeTimeProvider for builtin timeouts and EvalOptions.Timeout
    When http.send with "timeout": "100ms" and "raise_error": false is evaluated and fake time advances 100 ms
    Then the result has status_code 0 and error.code "eval_http_send_network_error"
    When http.send with "timeout": "5s" runs under EvalOptions.Timeout = 1 s and fake time advances 1 s
    Then RegoEvalException with code "eval_cancel_error" is thrown
    And the handler saw its token cancelled in both cases

  @REL-011 @p0 @PAR-REL-06 @in-process @gate @new
  Scenario: REL-011 - Intermittent network failure
    Given a stub HttpMessageHandler that throws HttpRequestException once and then answers 200 {"ok": true} with "Cache-Control: max-age=60"
    When http.send({"method": "get", "url": "http://svc.example.test/x", "raise_error": false, "cache": true}) is evaluated twice
    Then the first result has status_code 0 and error.code "eval_http_send_network_error"
    And the second result has status_code 200 and body {"ok": true}
    And the handler saw 2 requests

  @REL-012 @p0 @PAR-REL-09 @in-process @gate @new
  Scenario: REL-012 - HTTP 429 response
    Given a stub handler answering 429 with "Retry-After: 1" and "Cache-Control: max-age=60" on "/rl"
    When http.send to "/rl" with "cache": true is evaluated twice
    Then each result has status_code 429 and no evaluation error is raised
    And the handler saw exactly 2 requests: a 429 is neither cached nor retried by http.send

  @REL-013 @p0 @PAR-REL-09 @in-process @gate @new
  Scenario Outline: REL-013 - HTTP 500/503 response
    Given a stub handler answering <status> with "Cache-Control: max-age=60" on "/e<status>"
    When http.send to "/e<status>" with "cache": true is evaluated twice
    Then each result has status_code <status> and the handler saw exactly 2 requests
    And a path "/flaky" that throws twice then answers 200 returns status_code 200 with "max_retry_attempts": 2, using fake-clock waits

    Examples:
      | status |
      | 500    |
      | 503    |

  @REL-014 @p0 @PAR-CP-21 @PAR-CP-05 @process @ci-only @scope-gated
  Scenario Outline: REL-014 - Management endpoint returns invalid content
    Given the server with revision "r1" active from a loopback bundle service
    When the service answers 200 with <body>
    Then the body is not activated and upstream's bundle error is logged
    And POST /v1/data/x/allow still returns the "r1" decision

    Examples:
      | body                                    |
      | bytes that are not gzip                 |
      | a truncated .tar.gz                     |
      | a tarball whose .manifest is not JSON   |
      | an HTML error page                      |

  @REL-015 @p0 @PAR-REL-10 @local-fs @gate @new
  Scenario: REL-015 - Disk full
    Given a TempDirFixture with a bundle directory "bundle/" on the Linux leg
    When "opanet build -b bundle/ -o /dev/full" runs
    Then the exit code is 1
    And stderr starts with "error: " and contains "No space left on device"
    And stdout is empty

  @REL-016 @p0 @PAR-REL-10 @local-fs @designer-host @gate @new
  Scenario: REL-016 - Disk permission failure
    Given a read-only file "ro.rego" with unformatted content, a read-only directory "ro-dir/", and a designer workspace saved with etag "E1" whose directory is then made read-only
    When "opanet fmt -w ro.rego" and "opanet build -b bundle/ -o ro-dir/b.tar.gz" run, and the workspace file is PUT with "If-Match: E1"
    Then both commands exit 1 with stderr naming the path and the access-denied reason
    And "ro.rego" keeps its original bytes and "ro-dir/" stays empty
    And the PUT returns a 5xx status, GET still returns etag "E1", and no temporary file remains
    And after permissions are restored the same PUT returns 200

  @REL-017 @p0 @PAR-REL-11 @process @ci-only @new
  Scenario: REL-017 - Memory pressure
    Given the packed opanet tool run with DOTNET_GCHeapHardLimit=0x8000000
    When "opanet eval -d big.rego 'data.big.allow'" runs on a policy that builds a 200,000,000-element array
    Then the exit code is not 0 and stdout contains no "\"value\": true"
    And 100 runs of "opanet eval -d authz.rego -i admin.json 'data.authz.allow'" under the same limit each print true and exit 0

  @REL-018 @p0 @PAR-PERF-06 @E2E-P4-05 @in-process @off-gate @new
  Scenario: REL-018 - CPU saturation
    Given the benchmark policy set prepared once and 2 × ProcessorCount busy background threads
    When 4 × ProcessorCount tasks each evaluate data.authz.allow 10,000 times with alternating admin and suspended inputs
    Then every admin evaluation is true, every suspended evaluation is undefined and none throws
    And p50, p95, p99 and throughput with and without load are written to "artifacts/benchmarks/cpu-saturation.json" with no threshold

  @REL-019 @p0 @PAR-DES-04 @E2E-P4-04 @E2E-P5-07 @designer-host @gate @new
  Scenario Outline: REL-019 - Invalid configuration at startup
    Given the designer host configured with <setting>
    When the host starts
    Then startup fails with OptionsValidationException naming "<key>"
    And no endpoint answers

    Examples:
      | setting                                                              | key                             |
      | Designer:MaxEvalTimeoutMs=0                                          | Designer:MaxEvalTimeoutMs       |
      | Designer:DefaultEvalTimeoutMs=60000 and Designer:MaxEvalTimeoutMs=30000 | Designer:DefaultEvalTimeoutMs |
      | Designer:MaxRequestBodyBytes=-1                                      | Designer:MaxRequestBodyBytes    |
      | Designer:EvalEnabled=maybe                                           | Designer:EvalEnabled            |

  @REL-020 @p0 @PAR-DES-04 @designer-host @local-fs @gate @new
  Scenario: REL-020 - Invalid configuration update
    Given a running designer host whose appsettings.json is reloaded on change
    When appsettings.json is rewritten with "EvalEnabled": "maybe"
    Then POST /api/v1/eval still returns 200 and the log has one warning naming "Designer:EvalEnabled"
    When appsettings.json is rewritten with "EvalEnabled": false
    Then POST /api/v1/eval returns 503 "opanet_eval_disabled" within 10 seconds (polled)

  @REL-021 @p0 @PAR-REL-12 @loopback-http @gate @new
  Scenario Outline: REL-021 - Certificate expiration
    Given LoopbackHttpFixture on HTTPS 127.0.0.1:0 with a server certificate valid from <from> to <to>, signed by a test-time CA
    When http.send to "/ok" is evaluated with "raise_error": false and "tls_ca_cert" set to the CA certificate PEM
    Then the result has status_code <status>

    Examples:
      | from       | to         | status |
      | 2000-01-01 | 2999-12-31 | 200    |
      | 2000-01-01 | 2001-01-01 | 0      |
      | 2990-01-01 | 2999-12-31 | 0      |

  @REL-022 @p0 @PAR-REL-13 @PAR-BI-07 @in-process @gate @new
  Scenario: REL-022 - System clock changes
    Given an IClock returning 02:00, then 01:00, then 03:00 UTC on 2026-03-08, EvalOptions.Timeout = 1 s, and a FakeTimeProvider that is never advanced
    And an HS256 token with "exp" = 2026-03-08T01:30:00Z
    When [time.now_ns(), time.now_ns(), io.jwt.decode_verify(<token>, {"secret": "<key>"})[0]] is evaluated three times
    Then each evaluation's two timestamps are equal and match its clock reading
    And the decode_verify flags are false, true, false
    And no evaluation is cancelled

  @REL-023 @p0 @PAR-REL-07 @PAR-BI-10 @PAR-BI-11 @in-process @gate @new
  Scenario Outline: REL-023 - External built-in service failure
    Given AddNetBuiltins() with an HttpMessageHandler that throws on every call
    When <query> is evaluated with StrictBuiltinErrors = <strict>
    Then the outcome is <outcome>

    Examples:
      | query                                                                                     | strict | outcome                                   |
      | http.send({"method": "get", "url": "http://svc.test/x"}).status_code                      | false  | undefined                                 |
      | http.send({"method": "get", "url": "http://svc.test/x"}).status_code                      | true   | error "eval_http_send_network_error"      |
      | http.send({"method": "get", "url": "http://svc.test/x", "raise_error": false}).status_code | false  | 0                                         |
      | http.send({"method": "get", "url": "http://svc.test/x", "raise_error": false}).status_code | true   | 0                                         |

  @REL-024 @p0 @PAR-REL-14 @E2E-P4-11 @E2E-P6-03 @in-process @gate @new
  Scenario: REL-024 - Evaluation cancellation storm
    Given a test builtin test.block() that waits on BuiltinContext.CancellationToken and counts active calls
    When 200 EvaluateAsync calls are started, reach test.block(), and all their tokens are cancelled at once
    Then all 200 tasks finish within 10 seconds with RegoEvalException code "eval_cancel_error"
    And the active count returns to 0 and opanet.eval.duration records 200 measurements tagged outcome=cancelled
    And weak references to the 200 inputs are collected after GC.Collect()
    And after 50 aborted POST /api/v1/eval requests the designer host's active count returns to 0 and GET /healthz is 200

  @REL-025 @p0 @PAR-PERF-07 @process @off-gate @new
  Scenario: REL-025 - Continuous operation for seven days
    Given the published designer host and the soak driver with duration 7 days
    When the driver sends one eval per second, one LSP session every 10 seconds and one workspace save per minute
    Then every decision is correct and every LSP request succeeds
    And working set, GC heap, gen-2 count, handles, threads and active sessions are recorded each minute in "soak.csv" with a per-day trend
    And no growth budget is enforced; a person reviews the trend
