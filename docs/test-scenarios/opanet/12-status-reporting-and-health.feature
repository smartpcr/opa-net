@opanet @ts_12 @management @status-health
Feature: Status reporting and health
  OpaNet acceptance scenarios for catalog TS-12. Coverage map: docs/test-scenarios/coverage-map.md
  Status reports and OPA's /health are excluded by D6 and run against the scope-gated OpaNet.Server (PG-25, PG-28),
  started as "opanet run --server --addr 127.0.0.1:0 --log-format json". The designer host's GET /healthz is in scope.

  @STS-001 @p0 @PAR-OBS-10 @process @ci-only @planned
  Scenario: STS-001 - Report instance status
    Given a loopback status service and OpaNet.Server with status.service, status.console = true and bundle "main"
    When the bundle activates and a decision is made
    Then the service and the console receive a status report in upstream's shape with labels, plugin states and metrics

  @STS-002 @p0 @PAR-OBS-10 @process @ci-only @planned
  Scenario: STS-002 - Report successful bundle activation
    Given the STS-001 setup
    When bundle "main" activates
    Then the report has bundles.main with its name, active revision and last successful activation time

  @STS-003 @p0 @PAR-CP-05 @PAR-OBS-19 @process @ci-only @scope-gated
  Scenario: STS-003 - Report failed bundle activation
    Given the STS-001 setup with "main" revision r1 active
    When the bundle service publishes r2 containing a parse error
    Then a later report has bundles.main.code "bundle_error", a message, an errors list naming the parse error and active_revision "r1"
    And decisions still come from r1 and GET /health?bundles stays 200

  @STS-004 @p0 @PAR-OBS-10 @process @ci-only @planned
  Scenario: STS-004 - Report active policy revision
    Given the STS-001 setup with bundle revision "r1"
    When GET /v1/status is called after activation
    Then it returns the last report, whose bundles.main.active_revision is "r1"

  @STS-005 @p1 @PAR-OBS-10 @process @ci-only @planned
  Scenario: STS-005 - Report plugin state
    Given the STS-001 setup
    When the bundle activates
    Then the report's "plugins" lists bundle and status with state "OK"

  @STS-006 @p1 @PAR-OBS-20 @process @ci-only @scope-gated
  Scenario: STS-006 - Report discovery failure
    Given OpaNet.Server with discovery, a loopback status service and an applied discovery revision
    When the discovery service publishes a revision naming an unknown service
    Then a later report has discovery.code and discovery.message describing the rejected revision
    And after a valid revision is published a later report has no discovery error

  @STS-007 @p1 @PAR-OBS-20 @process @ci-only @scope-gated
  Scenario: STS-007 - Report decision-log delivery failure
    Given OpaNet.Server with a loopback log service answering 500 and a loopback status service
    When a decision is made and its upload fails
    Then a later report has decision_logs.code "decision_log_error" with http_code 500
    And after the log service answers 204 a later report has no decision_logs error

  @STS-008 @p1 @PAR-REL-02 @process @ci-only @scope-gated
  Scenario: STS-008 - Status server unavailable
    Given OpaNet.Server whose status.service points at a 127.0.0.1 port with nothing listening
    When the client makes 10 decisions and then a status service starts on that port
    Then all 10 decisions return 200, GET /health returns 200 and the failed status upload is logged
    And the new service receives a report whose labels.id is the server's instance id within 60 s

  @STS-009 @p0 @PAR-SRV-06 @PAR-CP-01 @process @ci-only @planned
  Scenario: STS-009 - Startup readiness before bundle activation
    Given OpaNet.Server configured with bundle "main" from a loopback service that delays its first response
    When the client polls GET /health?bundles before the download completes
    Then the status is 500 and the body names bundle "main"

  @STS-010 @p0 @PAR-SRV-06 @PAR-CP-01 @process @ci-only @planned
  Scenario: STS-010 - Readiness after bundle activation
    Given the STS-009 setup
    When the bundle service responds and "main" activates
    Then GET /health?bundles returns 200 and the JSON log has exactly one "Bundle loaded and activated successfully" entry

  @STS-011 @p0 @E2E-P7-01 @PAR-SRV-06 @PAR-DES-03 @designer-host @gate @new
  Scenario Outline: STS-011 - Liveness during normal operation
    Given a DesignerHostFactory host with a FakeTimeProvider and the test builtin test.block() registered through ConfigureBuiltins
    And the host is <state>
    When the client sends GET /healthz
    Then the status is 200 with {"status": "ok", "version": <host informational version>, "opaCapabilities": "1.23.0"}

    Examples:
      | state                                                                   |
      | idle                                                                    |
      | blocked inside test.block() for one POST /api/v1/eval                   |
      | just closed one faulted /lsp session with 1011                          |
      | holding 16 open /lsp sessions                                           |
      | configured with Designer:EvalEnabled=false and Designer:CanvasEnabled=false |

  @STS-012 @p1 @PAR-SRV-06 @process @ci-only @planned
  Scenario: STS-012 - Health check using custom Rego policy
    Given OpaNet.Server with a system.health.live policy that reads a data flag
    When the flag is false and then true
    Then GET /health/live follows the policy's decision

  @STS-013 @p1 @PAR-SRV-06 @process @ci-only @planned
  Scenario: STS-013 - Exclude selected plugins from health check
    Given OpaNet.Server whose decision_logs plugin is not OK
    When the client sends GET /health?plugins&exclude-plugin=decision_logs
    Then the status is 200

  @STS-014 @p1 @PAR-REL-03 @in-process @gate @scope-gated
  Scenario: STS-014 - Recover from unhealthy plugin state
    Given OpaNet.Server hosted through WebApplicationFactory with a DI-registered test plugin "probe"
    When "probe" is set to ERROR and then back to OK
    Then with ERROR GET /health?plugins returns 500 while GET /health?plugins&exclude-plugin=probe and GET /health return 200
    And with OK GET /health?plugins returns 200 and the status sink saw plugins.probe.state go ERROR then OK
