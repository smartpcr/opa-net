@opanet @ts_21 @nonfunctional @high-availability
Feature: High availability
  OpaNet acceptance scenarios for catalog TS-21. Coverage map: docs/test-scenarios/coverage-map.md
  OpaNet is a library, a CLI and a single-user loopback designer host; replica fleets exist only if the server and
  bundle polling are lifted (D6), so those scenarios are scope-gated. In scope: identical decisions from every engine
  that loads one bundle, and atomic engine swaps for upgrade and rollback.

  @HA-001 @p0 @PAR-SRV-23 @process @ci-only @scope-gated
  Scenario: HA-001 - Deploy multiple OPA replicas
    Given three OpaNet.Server processes on 127.0.0.1:0 with the same config, fed bundle "b" revision "r1" by one loopback bundle service
    When each replica's /health?bundles is polled
    Then all three return 200 within 60 seconds
    And each answers POST /v1/data/x/allow with the expected decision true

  @HA-002 @p0 @PAR-SRV-23 @process @ci-only @scope-gated
  Scenario: HA-002 - Distribute traffic across replicas
    Given the three replicas of HA-001 behind a round-robin proxy in the test that health-checks every 500 ms
    When the load driver sends 50 POST /v1/data/x/allow per second for 10 seconds
    Then each replica serves at least 20% of the requests
    And every response carries the decision true

  @HA-003 @p0 @PAR-SRV-23 @process @ci-only @scope-gated
  Scenario: HA-003 - Terminate one replica
    Given the load of HA-002 running
    When replica 2's process tree is killed
    Then failed requests are connection errors to replica 2 only and stop within 1 second
    And no response carries a wrong decision

  @HA-004 @p0 @PAR-SRV-23 @process @ci-only @scope-gated
  Scenario: HA-004 - Recover terminated replica
    Given replica 2 was killed under load
    When replica 2 is started again with the same config
    Then the proxy routes to it only after its /health?bundles is 200
    And it then answers true

  @HA-005 @p1 @PAR-SRV-23 @process @ci-only @scope-gated
  Scenario: HA-005 - Scale replicas horizontally
    Given the load of HA-002 running on three replicas
    When replicas 4 and 5 are started with the same config
    Then each receives traffic only after /health?bundles is 200 and answers true
    And no request fails during the scale-out

  @HA-006 @p1 @PAR-SRV-23 @process @ci-only @scope-gated
  Scenario: HA-006 - Remove replicas while traffic is active
    Given five replicas under load, each started with "--shutdown-wait-period 2"
    When replicas 4 and 5 are sent the platform interrupt
    Then no request fails while they leave
    And both processes exit within 4 seconds

  @HA-007 @p0 @PAR-BND-13 @E2E-P5-02 @E2E-P5-05 @in-process @local-fs @gate @new
  Scenario: HA-007 - Distribute identical bundles to replicas
    Given "b.tar.gz" built by "opanet build -b bundle/ -o b.tar.gz" from the benchmark policy set with revision "r1"
    When "opanet build" runs again on the same directory
    Then both archives have the same SHA-256
    And three engines built independently from the archive all load revision "r1"

  @HA-008 @p0 @PAR-CP-23 @process @ci-only @scope-gated
  Scenario: HA-008 - Measure policy revision convergence
    Given three servers polling one loopback bundle service with min_delay_seconds 1 and max_delay_seconds 3, all on "r1"
    When the service publishes "r2" and each replica's POST /v1/data/x?provenance is polled every 250 ms
    Then each replica reports provenance.bundles.b.revision "r2" within 4 seconds
    And each replica's convergence time is written to "convergence.json"

  @HA-009 @p0 @PAR-CP-23 @process @ci-only @scope-gated
  Scenario: HA-009 - Detect inconsistent policy revisions
    Given replica 3 polls a second bundle service frozen at "r1" while replicas 1 and 2 converge on "r2"
    When the fleet check compares the provenance revision of every replica
    Then replica 3 is flagged as the only straggler
    And its console status report shows revision "r1"

  @HA-010 @p0 @PAR-BND-13 @E2E-P4-05 @in-process @gate @new
  Scenario: HA-010 - Compare decisions across replicas
    Given three engines built independently from the same "b.tar.gz" and 200 inputs generated from seed 42
    When engine 1 evaluates "data" sequentially, engine 2 from 16 parallel tasks and engine 3 in reverse input order
    Then for every input the canonical JSON result is byte-identical across the three engines

  @HA-011 @p0 @PAR-EMB-12 @in-process @gate @new
  Scenario: HA-011 - Rolling upgrade under load
    Given engine E1 whose data.p.decision is {"rev": "r1", "allow": true} for {"level": 1}, and engine E2 where it is {"rev": "r2", "allow": false}
    And 16 tasks evaluating data.p.decision continuously through a holder swapped with Volatile.Write
    When the holder is swapped from E1 to E2
    Then every result is exactly the r1 or the r2 decision, never a mix and never an error
    And every evaluation started after the swap returned has revision "r2"
    And evaluations in flight on E1 during the swap complete with the r1 decision

  @HA-012 @p0 @PAR-EMB-12 @in-process @gate @new
  Scenario: HA-012 - Rollback under load
    Given the load of HA-011 running on E2 after the upgrade
    When the holder is swapped back from E2 to E1
    Then every evaluation started after the swap returned has revision "r1" and allow true
    And no evaluation fails during the rollback

  @HA-013 @p1 @na
  Scenario: HA-013 - Availability-zone failure
    Given the behavior is not applicable to OpaNet: zones are infrastructure, no lab or cloud environment exists, and replicas share no state, so a zone loss is the loss of several replicas (HA-003, scope-gated)

  @HA-014 @p0 @PAR-CP-23 @PAR-CP-04 @process @ci-only @scope-gated
  Scenario: HA-014 - Management-plane outage
    Given three servers polling loopback bundle services, all active
    When both bundle services are stopped for 60 seconds
    Then every replica keeps answering with its last revision and /health stays 200
    And after the services return all replicas report "r2" within 4 seconds

  @HA-015 @p1 @na
  Scenario: HA-015 - Network partition between agents
    Given the behavior is not applicable to OpaNet: OPA and OpaNet instances never communicate with each other, so a partition between them has no effect; partition from the control plane is HA-014

  @HA-016 @p0 @PAR-SRV-23 @PAR-CP-04 @process @ci-only @scope-gated
  Scenario: HA-016 - Restore service after complete deployment outage
    Given every replica of HA-001 was killed
    When all replicas are restarted with the bundle service up, and again with the bundle service down and "persist: true"
    Then every replica serves "r1" decisions after each restart
    And with persistence they do so while the bundle service is down
