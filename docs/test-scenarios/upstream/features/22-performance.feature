@opa @ts_22
Feature: Performance
  Verify the documented behavior and configured acceptance contract.

  @PERF-001 @p1
  Scenario: PERF-001 - Single simple policy evaluation
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure Single simple policy evaluation after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-002 @p1
  Scenario: PERF-002 - Complex policy evaluation
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure Complex policy evaluation after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-003 @p1
  Scenario: PERF-003 - Prepared versus unprepared query
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure Prepared versus unprepared query after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-004 @p1
  Scenario: PERF-004 - Indexed versus unindexed rules
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure Indexed versus unindexed rules after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-005 @p1
  Scenario: PERF-005 - Native versus Wasm evaluation
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure Native versus Wasm evaluation after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-006 @p1
  Scenario: PERF-006 - REST versus embedded Go SDK
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure REST versus embedded Go SDK after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-007 @p1
  Scenario: PERF-007 - Cold startup
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure Cold startup after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-008 @p1
  Scenario: PERF-008 - First query after startup
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure First query after startup after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-009 @p1
  Scenario: PERF-009 - Warm query execution
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure Warm query execution after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-010 @p1
  Scenario: PERF-010 - Policy compilation
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure Policy compilation after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-011 @p1
  Scenario: PERF-011 - Partial evaluation
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure Partial evaluation after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-012 @p1
  Scenario: PERF-012 - Bundle download
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure Bundle download after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-013 @p1
  Scenario: PERF-013 - Bundle activation
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure Bundle activation after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-014 @p1
  Scenario: PERF-014 - Large data loading
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure Large data loading after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-015 @p1
  Scenario: PERF-015 - High-frequency policy updates
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure High-frequency policy updates after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-016 @p1
  Scenario: PERF-016 - High-frequency data updates
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure High-frequency data updates after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-017 @p1
  Scenario: PERF-017 - Concurrent query load
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure Concurrent query load after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-018 @p1
  Scenario: PERF-018 - Decision logging overhead
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure Decision logging overhead after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-019 @p1
  Scenario: PERF-019 - OpenTelemetry overhead
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure OpenTelemetry overhead after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-020 @p1
  Scenario: PERF-020 - Prometheus metrics overhead
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure Prometheus metrics overhead after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-021 @p1
  Scenario: PERF-021 - External HTTP built-in calls
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure External HTTP built-in calls after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-022 @p1
  Scenario: PERF-022 - Cache hit versus cache miss
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure Cache hit versus cache miss after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-023 @p1
  Scenario: PERF-023 - Garbage collection pressure
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure Garbage collection pressure after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-024 @p1
  Scenario: PERF-024 - CPU and memory constrained runtime
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure CPU and memory constrained runtime after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

  @PERF-025 @p1
  Scenario: PERF-025 - Long-running memory stability
    Given a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
    When measure Long-running memory stability after warm-up where applicable with repeated samples
    Then report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

