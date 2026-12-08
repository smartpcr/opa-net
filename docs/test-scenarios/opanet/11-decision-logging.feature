@opanet @ts_11 @management @decision-logging
Feature: Decision logging
  OpaNet acceptance scenarios for catalog TS-11. Coverage map: docs/test-scenarios/coverage-map.md
  Decision logs are excluded by D6. Unless a scenario says otherwise, it runs against the scope-gated OpaNet.Server
  (PG-25, PG-28) started as "opanet run --server --addr 127.0.0.1:0 --log-format json" with policy "x.rego":
  package x / allow if input.user == "alice". Remote log services are loopback fakes on 127.0.0.1:0.

  @LOG-001 @p0 @PAR-OBS-06 @PAR-OBS-08 @process @ci-only @planned
  Scenario: LOG-001 - Log successful policy decision
    Given OpaNet.Server with decision_logs.console = true, labels.env = "test" and --log-level error
    When the client POSTs {"input": {"user": "alice"}} to /v1/data/x/allow
    Then the log has one entry of type "openpolicyagent.org/decision_logs" with path "x/allow", result true and the response's decision_id
    And the entry is written even at log level "error"

  @LOG-002 @p0 @PAR-OBS-08 @process @ci-only @planned
  Scenario: LOG-002 - Log denied policy decision
    Given OpaNet.Server with the file_logger plugin writing "decisions.log"
    When the client makes one decision that returns true and one that returns false
    Then "decisions.log" has exactly 2 lines, one per decision, and the second has result false

  @LOG-003 @p0 @PAR-OBS-13 @process @ci-only @scope-gated
  Scenario: LOG-003 - Log undefined decision
    Given OpaNet.Server with decision_logs.console = true
    When the client POSTs {"input": {"user": "bob"}} to /v1/data/x/allow
    Then the response is 200 with no "result"
    And the log entry has path "x/allow", the input, the response's decision_id and no "result" key

  @LOG-004 @p1 @PAR-OBS-13 @process @ci-only @scope-gated
  Scenario: LOG-004 - Log evaluation error
    Given OpaNet.Server with decision_logs.console = true and rules p := 1 if input.c and p := 2 if input.c
    When the client POSTs {"input": {"c": true}} to /v1/data/x/p
    Then the response is 500 with upstream's error body naming eval_conflict_error
    And the log entry has an "error" object with code "eval_conflict_error" and no "result" key

  @LOG-005 @p0 @PAR-OBS-06 @PAR-OBS-14 @process @ci-only @scope-gated
  Scenario: LOG-005 - Generate unique decision ID
    Given OpaNet.Server with decision_logs.console = true
    When 4 tasks send 250 decisions each
    Then the log holds exactly 1,000 events with distinct RFC 4122 version-4 decision ids
    And the logged ids equal the decision_id values of the 1,000 responses

  @LOG-006 @p1 @PAR-OBS-06 @process @ci-only @planned
  Scenario: LOG-006 - Include input and output data
    Given OpaNet.Server with decision_logs.console = true
    When the client POSTs {"input": {"user": "alice"}} to /v1/data/x/allow
    Then the log entry's "input" is {"user": "alice"} and its "result" is true

  @LOG-007 @p0 @PAR-OBS-15 @process @ci-only @scope-gated
  Scenario: LOG-007 - Include policy bundle revision
    Given OpaNet.Server with bundle "main" revision r1 (allow := true) from a loopback bundle service and console decision logs
    When one decision is made, the service publishes r2 (allow := false), and one decision is made after r2 activates
    Then the first event has bundles {"main": {"revision": "r1"}} and the last has bundles {"main": {"revision": "r2"}}

  @LOG-008 @p1 @PAR-OBS-06 @process @ci-only @planned
  Scenario: LOG-008 - Include instance labels
    Given OpaNet.Server with decision_logs.console = true and --set labels.env=test
    When one decision is made
    Then the log entry's "labels" contains env "test" and the instance "id" and "version"

  @LOG-009 @p0 @PAR-OBS-07 @process @ci-only @planned
  Scenario: LOG-009 - Upload decision logs to remote service
    Given a loopback log service and OpaNet.Server with decision_logs.service pointing at it
    When the client makes 10 decisions, 2 of them on a dropped path, and one compile request
    Then the service receives 8 decision events plus the compile event

  @LOG-010 @p1 @PAR-OBS-07 @process @ci-only @planned
  Scenario: LOG-010 - Batch log events
    Given a loopback log service and OpaNet.Server with a short periodic reporting delay
    When the client makes 10 decisions
    Then the service receives the events as JSON arrays holding more than one event per upload

  @LOG-011 @p1 @PAR-OBS-07 @process @ci-only @planned
  Scenario: LOG-011 - Compress log batches
    Given a loopback log service and OpaNet.Server with decision_logs.service pointing at it
    When uploads arrive
    Then every upload has "Content-Encoding: gzip" and decompresses to a JSON array of events

  @LOG-012 @p0 @PAR-REL-01 @process @ci-only @scope-gated
  Scenario: LOG-012 - Handle failed log delivery
    Given a loopback log service that answers 500 to the first 2 uploads and 204 afterwards
    When the client makes 5 decisions
    Then all 5 decisions return 200 while uploads fail
    And the server log has upstream's upload-failure line with status 500

  @LOG-013 @p1 @PAR-REL-01 @process @ci-only @scope-gated
  Scenario: LOG-013 - Retry log delivery
    Given the same failing-then-recovering log service
    When the server retries
    Then the accepted uploads contain exactly the 5 decision ids, each once, and the rejected uploads held the same events

  @LOG-014 @p0 @PAR-OBS-16 @process @ci-only @scope-gated
  Scenario: LOG-014 - Enforce maximum buffer size
    Given OpaNet.Server with reporting.buffer_type "event" and buffer_size_limit_events 3, and a log service answering 500
    When the client makes 10 decisions and the service is then switched to 204
    Then the service receives exactly the events of decisions 8, 9 and 10

  @LOG-015 @p1 @PAR-OBS-16 @process @ci-only @scope-gated
  Scenario: LOG-015 - Report dropped events
    Given the LOG-014 setup with status.service pointing at a loopback status service
    When the 7 oldest events have been dropped
    Then the next status report's metrics give decision_logs_dropped_buffer_size_limit_exceeded the value 7

  @LOG-016 @p0 @PAR-OBS-07 @process @ci-only @planned
  Scenario: LOG-016 - Mask sensitive input fields
    Given a system.log.mask policy that removes /input/password and upserts /input/ssn
    When decisions with both fields in the input are uploaded
    Then the uploaded events have no input.password, a replaced input.ssn, and list them under "erased" and "masked"

  @LOG-017 @p0 @PAR-OBS-07 @PAR-OBS-17 @process @ci-only @scope-gated
  Scenario: LOG-017 - Mask sensitive output fields
    Given data.x.r = {"secret": "s", "user": {"ssn": "123", "name": "a"}} and a system.log.mask policy removing /result/secret and upserting /result/user/ssn to "***"
    When the client POSTs /v1/data/x/r
    Then the response's result is unmasked
    And the log entry's result is {"user": {"ssn": "***", "name": "a"}} with erased ["/result/secret"] and masked ["/result/user/ssn"]

  @LOG-018 @p0 @PAR-OBS-07 @process @ci-only @planned
  Scenario: LOG-018 - Drop events using filtering policy
    Given a system.log.drop policy that drops decisions on one path
    When the client makes 10 decisions, 2 on the dropped path
    Then the log service receives exactly 8 decision events and none for the dropped path

  @LOG-019 @p1 @PAR-OBS-06 @process @ci-only @planned
  Scenario: LOG-019 - Console decision logging
    Given OpaNet.Server with --set decision_logs.console=true
    When one decision is made
    Then stdout has one JSON entry with labels, decision_id, path, input, result and timestamp

  @LOG-020 @p1 @PAR-EXT-01 @in-process @gate @scope-gated
  Scenario: LOG-020 - Custom decision-log plugin
    Given OpaNet.Server hosted through WebApplicationFactory with a DI-registered IDecisionLogSink "test_sink" and decision_logs.plugin = "test_sink"
    And a system.log.drop policy dropping input.user == "drop"
    When 3 decisions are made, one with input.user "drop"
    Then the sink receives exactly 2 events with decision_id, path, input, result and timestamp, and nothing is written to console or remote
    And a host configured with decision_logs.plugin = "unknown" fails to start with upstream's configuration error naming "unknown"

  @LOG-021 @p1 @PAR-OBS-18 @process @ci-only @scope-gated
  Scenario: LOG-021 - Oversized decision event
    Given OpaNet.Server with decision_logs.reporting.upload_size_limit_bytes 4096 and a loopback log service
    When one decision has a 64 KiB input and 3 decisions have small inputs
    Then no upload body exceeds 4,096 bytes and the 3 small events are delivered
    And the oversized event is not delivered whole: an error naming its size and the limit is logged and upstream's drop counter increases by 1

  @LOG-022 @p1 @PAR-PERF-03 @process @ci-only @scope-gated
  Scenario: LOG-022 - High-volume decision logging
    Given a loopback log service accepting every upload and default buffer settings
    When 8 tasks send 50,000 decisions in total
    Then every decision returns 200 and the service receives exactly 50,000 distinct decision ids
    And throughput and peak working set are recorded as a CI artifact without a threshold
