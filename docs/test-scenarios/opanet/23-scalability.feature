@opanet @ts_23 @nonfunctional @scalability
Feature: Scalability
  OpaNet acceptance scenarios for catalog TS-23. Coverage map: docs/test-scenarios/coverage-map.md
  Scalability is measured, never gated (NG-8). OpaNet has no SLO, so each sweep reports a "knee" (the first level whose
  P99 exceeds 10 times the smallest level's P99, or whose achieved rate falls below 95% of the target) as information.
  A wrong decision at any level still fails the run. Replica, agent and decision-log sweeps are scope-gated (D6).

  @SCL-001 @p1 @PAR-PERF-19 @E2E-P3-14 @in-process @off-gate @new
  Scenario Outline: SCL-001 - Policy rules
    Given one generated module with <rules> rules, where rule i is "allow if input.id == \"i\"" for 90% of the rules and "allow if lower(input.id) == \"i\"" for the rest
    When the module is compiled and data.p.allow is evaluated with input {"id": "7"}
    Then compile time, P50, P99, throughput, errors and peak working set are recorded for <rules> rules
    And the result is true and the error count is 0

    Examples:
      | rules  |
      | 10     |
      | 100    |
      | 1000   |
      | 10000  |

  @SCL-002 @p1 @PAR-PERF-19 @in-process @off-gate @new
  Scenario Outline: SCL-002 - Policy modules
    Given <modules> generated modules of 10 rules each, one package per module
    When the engine is built and a query over the last package is evaluated
    Then compile time, P50, P99 and peak working set are recorded for <modules> modules
    And the result equals the generated expectation

    Examples:
      | modules |
      | 1       |
      | 10      |
      | 100     |
      | 1000    |

  @SCL-003 @p1 @PAR-PERF-20 @in-process @off-gate @new
  Scenario Outline: SCL-003 - Data document size
    Given a data document of <size> generated from seed 42
    When data.users[input.id].roles is evaluated for a known user
    Then load time, P50, P99, throughput and peak working set are recorded for <size>
    And the result equals the generated roles

    Examples:
      | size    |
      | 1 KiB   |
      | 1 MiB   |
      | 10 MiB  |
      | 100 MiB |

  @SCL-004 @p1 @PAR-PERF-20 @E2E-P7-09 @in-process @designer-host @off-gate @new
  Scenario: SCL-004 - Input size
    Given inputs of 1 KiB, 64 KiB, about 1 MiB and 10 MiB generated from seed 42
    When count([i | some i in input.items; i.price > 100]) is evaluated in-process at each size, and through POST /api/v1/eval up to the designer limit
    Then P50, P99 and peak working set are recorded per size and the knee is named
    And every count equals the generated expectation
    And the largest body under 1 MiB returns 200 and a body of 1 MiB + 1 byte returns 413 "opanet_body_too_large"

  @SCL-005 @p1 @PAR-PERF-21 @E2E-P4-05 @E2E-P7-07 @in-process @designer-host @off-gate @new
  Scenario: SCL-005 - Concurrent clients
    Given one shared PreparedQuery for data.authz.allow and a designer host on loopback
    When evaluations run from 1, 8 and 64 in-process tasks, /api/v1/eval from 1, 8 and 32 loopback clients, and 1 to 17 /lsp sessions send hover every second
    Then achieved rate, P50, P99, errors and peak memory are recorded per level and the knee is named
    And every decision is correct
    And the 17th session gets 503 "opanet_session_limit" while sessions 1 to 16 keep answering hover

  @SCL-006 @p1 @PAR-PERF-21 @in-process @off-gate @new
  Scenario Outline: SCL-006 - Target request rate
    Given an open-loop driver targeting <rate> evaluations per second on one shared PreparedQuery
    When it runs for 60 seconds
    Then achieved rate, P50, P99 and errors are recorded for <rate>
    And every decision is correct

    Examples:
      | rate   |
      | 1000   |
      | 10000  |
      | 100000 |

  @SCL-007 @p1 @PAR-PERF-22 @local-fs @off-gate @new
  Scenario Outline: SCL-007 - Bundle size
    Given a bundle of <size> with root "b1" and data.b1.x = 1, generated into a TempDirFixture
    When it is activated with RegoEngineBuilder.AddBundle and data.b1.x is evaluated
    Then activation time, P50, P99 and peak working set are recorded for <size>
    And the result is 1

    Examples:
      | size    |
      | 1 MiB   |
      | 10 MiB  |
      | 100 MiB |

  @SCL-008 @p1 @PAR-PERF-22 @E2E-P5-12 @local-fs @off-gate @new
  Scenario Outline: SCL-008 - Bundles per instance
    Given <count> bundles of 100 KiB with disjoint roots "b1" to "b<count>", bundle K defining data.bK.x = K
    When all are added to one engine and data.b1.x and data.b<count>.x are evaluated
    Then activation time, P50, P99 and peak working set are recorded for <count> bundles
    And the results are 1 and <count>

    Examples:
      | count |
      | 1     |
      | 10    |
      | 50    |
      | 200   |

  @SCL-009 @p1 @PAR-PERF-23 @PAR-SRV-10 @process @off-gate @scope-gated
  Scenario Outline: SCL-009 - OPA replicas
    Given <replicas> OpaNet.Server replicas behind the test's round-robin proxy, fed by one loopback bundle service
    When the load driver ramps until the knee
    Then aggregate throughput, P99, errors and peak memory per process are recorded for <replicas> replicas
    And every decision is correct

    Examples:
      | replicas |
      | 1        |
      | 2        |
      | 4        |
      | 8        |

  @SCL-010 @p1 @PAR-PERF-23 @process @off-gate @scope-gated
  Scenario Outline: SCL-010 - Managed OPA agents
    Given <agents> OpaNet.Server processes polling one loopback bundle service and reporting status, with min_delay_seconds 1
    When a new bundle revision is published
    Then bundle-service requests per second, time until every agent reports the revision, and per-process memory are recorded for <agents> agents

    Examples:
      | agents |
      | 1      |
      | 10     |
      | 50     |

  @SCL-011 @p1 @PAR-PERF-19 @E2E-P6-03 @in-process @off-gate @new
  Scenario Outline: SCL-011 - Policy update frequency
    Given an 8-task evaluation load on one engine holder
    When the engine is rebuilt and swapped <rate> times per second for 60 seconds
    Then evaluation P50, P99, throughput and peak working set are recorded for <rate> updates per second
    And every result matches the revision that was current when its evaluation started

    Examples:
      | rate |
      | 1    |
      | 10   |
      | 100  |

  @SCL-012 @p1 @PAR-PERF-23 @process @off-gate @scope-gated
  Scenario Outline: SCL-012 - Decision-log event rate
    Given OpaNet.Server with remote decision logs to a loopback service
    When decisions are made at <rate> per second for 60 seconds
    Then events received per second, dropped events and server P99 are recorded for <rate>
    And every received event matches upstream's event shape

    Examples:
      | rate  |
      | 100   |
      | 1000  |
      | 10000 |

  @SCL-013 @p1 @PAR-PERF-24 @process @off-gate @new
  Scenario Outline: SCL-013 - Available CPU cores
    Given the concurrent driver run as a child process with DOTNET_PROCESSOR_COUNT=<cores>
    When it evaluates data.authz.allow from 4 × <cores> tasks for 60 seconds
    Then throughput, P50, P99 and GC counts are recorded, with throughput per core relative to 1 core
    And every decision is correct

    Examples:
      | cores |
      | 1     |
      | 2     |
      | 4     |
      | 8     |

  @SCL-014 @p1 @PAR-PERF-24 @process @off-gate @new
  Scenario Outline: SCL-014 - Available memory
    Given the concurrent driver run as a child process with DOTNET_GCHeapHardLimit of <limit> and the 10 MiB data document loaded
    When it evaluates for 60 seconds
    Then throughput, P99, GC counts and errors are recorded for <limit>
    And every completed decision is correct, and an OutOfMemoryException is recorded as this limit's result

    Examples:
      | limit    |
      | 64 MiB   |
      | 128 MiB  |
      | 256 MiB  |
      | 1024 MiB |

  @SCL-015 @p1 @PAR-PERF-25 @process @off-gate @new
  Scenario Outline: SCL-015 - Continuous load duration
    Given the engine soak mode and the designer-host soak driver at 50% of the throughput measured by SCL-005
    When each runs for <duration>
    Then throughput, P99, errors and post-collection heap are recorded per hour
    And the report names the first hour where P99 or heap is more than twice the first hour's value
    And every decision is correct

    Examples:
      | duration |
      | 1 hour   |
      | 8 hours  |
      | 24 hours |
