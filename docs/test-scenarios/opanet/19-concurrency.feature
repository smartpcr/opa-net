@opanet @ts_19 @nonfunctional @concurrency
Feature: Concurrency
  OpaNet acceptance scenarios for catalog TS-19. Coverage map: docs/test-scenarios/coverage-map.md
  In OpaNet a RegoEngine and its PreparedQuery objects are immutable and shared across threads; an "update" is a
  new engine. Server-side writes, reconfiguration, decision logs and shutdown belong to the excluded server (D6)
  and are scope-gated. Every in-process scenario runs under the MSTest timeout so a hang fails the test.

  @CON-001 @p0 @PAR-CON-03 @E2E-P4-05 @in-process @gate @new
  Scenario: CON-001 - Parallel policy evaluation
    Given one RegoEngine with data.roles for ids 0 to 999 and module "echo := {\"id\": input.id, \"role\": data.roles[input.id]}"
    When 32 tasks each prepare data.x.echo or data.x.allow from the shared engine and evaluate it 1,000 times with their own distinct ids
    Then every echo result carries the call's own id and role
    And every allow result is true exactly for admin ids
    And all 32,000 evaluations complete without an exception

  @CON-002 @p0 @E2E-P4-05 @in-process @gate @existing
  Scenario: CON-002 - Parallel prepared-query evaluation
    Given one PreparedQuery for "data.authz.allow"
    When 64 EvaluateAsync calls run in parallel, alternating {"user":{"admin":true}} and {"user":{"suspended":true}}
    Then every admin call returns Allowed = true and every suspended call returns undefined
    And no call throws

  @CON-003 @p0 @PAR-SRV-22 @process @ci-only @scope-gated
  Scenario: CON-003 - Simultaneous policy updates
    Given OpaNet.Server on 127.0.0.1:0 and 8 writer tasks
    When each writer PUTs its own policy p<i> 50 times with "n := <round>" while 32 readers POST decisions
    Then every request succeeds
    And afterwards data.w<i>.n is 49 for every writer

  @CON-004 @p0 @PAR-SRV-22 @process @ci-only @scope-gated
  Scenario: CON-004 - Simultaneous data updates
    Given OpaNet.Server on 127.0.0.1:0 and 8 writer tasks
    When each writer PUTs /v1/data/d<i> 50 times with {"v": <round>} while 32 readers POST decisions
    Then every request succeeds
    And afterwards GET /v1/data/d<i> returns {"v": 49} for every writer

  @CON-005 @p0 @PAR-CON-04 @in-process @gate @new
  Scenario: CON-005 - Policy update during evaluation
    Given engines E1 and E2p that differ only in the policy and 32 workers evaluating through a shared engine reference
    When the test swaps the reference between E1 and E2p every 200 evaluations for 20,000 evaluations
    Then every result equals the expected value of the engine on which that evaluation started
    And no evaluation throws

  @CON-006 @p0 @PAR-CON-04 @E2E-P1-14 @in-process @gate @new
  Scenario: CON-006 - Data update during evaluation
    Given engines E1 and E2d that differ only in data.meta.rev and 32 workers evaluating through a shared engine reference
    When the test swaps the reference between E1 and E2d every 200 evaluations
    Then every result equals the expected value of the engine on which that evaluation started
    And an evaluation that finishes after a swap still returns its starting engine's value

  @CON-007 @p0 @PAR-CON-04 @in-process @gate @new
  Scenario: CON-007 - Bundle activation during evaluation
    Given bundles r1 and r2 whose policy and data both name their revision, built into engines E1 and E2 with AddBundle
    When 32 workers evaluate data.x.rev while the test swaps between E1 and E2 every 200 evaluations
    Then every result is {"policy": "r1", "data": "r1"} or {"policy": "r2", "data": "r2"}, never a mix

  @CON-008 @p0 @PAR-CP-20 @loopback-http @process @ci-only @scope-gated
  Scenario: CON-008 - Configuration reload during evaluation
    Given OpaNet.Server configured by a loopback discovery service
    When discovery publishes a new configuration with label phase: two while 32 workers POST decisions
    Then every decision returns 200
    And decision-log events after the reload carry labels.phase = "two"

  @CON-009 @p0 @PAR-CON-05 @in-process @gate @new
  Scenario: CON-009 - Concurrent cache access
    Given an inter-query cache of 4096 bytes and a stub handler for 10 cacheable URLs, each fetched once
    When 32 workers evaluate http.send with "cache": true 1,000 times each over the 10 URLs
    Then the handler's total request count stays at 10
    And with 500 distinct URLs every result matches its URL and the cache never exceeds 4096 bytes

  @CON-010 @p1 @PAR-CP-20 @loopback-http @process @ci-only @scope-gated
  Scenario: CON-010 - Concurrent log delivery and evaluation
    Given OpaNet.Server sending decision logs to a loopback log service
    When 32 workers POST decisions for 30 s
    Then every decision id returned to a worker appears exactly once in the log service
    And no error is logged

  @CON-011 @p0 @PAR-CON-06 @in-process @gate @new
  Scenario: CON-011 - Transaction lock contention
    Given an InMemoryStore with a write transaction W held open
    When 32 readers read, another task calls BeginWrite(TimeSpan.Zero) and 16 tasks queue on BeginWriteAsync
    Then all reads complete while W is open and BeginWrite(TimeSpan.Zero) throws TimeoutException
    And after W commits the 16 queued writers each get a transaction, never two open at once

  @CON-012 @p0 @PAR-CON-06 @in-process @gate @new
  Scenario: CON-012 - Deadlock detection
    Given a flow that holds a write transaction W on an InMemoryStore
    When the same flow calls BeginWrite(TimeSpan.FromMilliseconds(100)) again
    Then TimeoutException is thrown naming the store write lock instead of blocking forever
    And after W is disposed a new write transaction starts at once

  @CON-013 @p0 @na
  Scenario: CON-013 - Data race detection
    Given the behavior is not applicable to OpaNet: Go's -race detector has no .NET counterpart; immutable values and the parallel stress scenarios of CON-001, CON-002, CON-005 and TS-13 STO-007/009 stand in for it

  @CON-014 @p1 @PAR-CON-07 @in-process @gate @new
  Scenario: CON-014 - Goroutine leak detection
    Given a prepared query calling the cancellation-aware test builtin test.block() and a baseline thread count
    When 200 evaluations are cancelled through their CancellationToken and 200 others complete
    Then all 400 tasks are completed
    And within a 10 s poll the process thread count returns to at most the baseline plus 4

  @CON-015 @p0 @PAR-NET-13 @PAR-NET-08 @loopback-http @process @ci-only @scope-gated
  Scenario: CON-015 - Shutdown with in-flight requests
    Given OpaNet.Server with --shutdown-grace-period 5 and 8 decision requests held in flight by a loopback http.send endpoint
    When the test sends an interrupt and releases the endpoint after 1 s
    Then all 8 in-flight requests complete with 200 and the correct decision
    And the process exits with code 0 within 5 s of the interrupt
