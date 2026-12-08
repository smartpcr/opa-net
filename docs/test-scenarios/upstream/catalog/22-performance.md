# TS-22 — Performance

**BDD:** [Feature file](../features/22-performance.feature)  
**Scenario count:** 25

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| PERF-001 | P1 | Single simple policy evaluation |
| PERF-002 | P1 | Complex policy evaluation |
| PERF-003 | P1 | Prepared versus unprepared query |
| PERF-004 | P1 | Indexed versus unindexed rules |
| PERF-005 | P1 | Native versus Wasm evaluation |
| PERF-006 | P1 | REST versus embedded Go SDK |
| PERF-007 | P1 | Cold startup |
| PERF-008 | P1 | First query after startup |
| PERF-009 | P1 | Warm query execution |
| PERF-010 | P1 | Policy compilation |
| PERF-011 | P1 | Partial evaluation |
| PERF-012 | P1 | Bundle download |
| PERF-013 | P1 | Bundle activation |
| PERF-014 | P1 | Large data loading |
| PERF-015 | P1 | High-frequency policy updates |
| PERF-016 | P1 | High-frequency data updates |
| PERF-017 | P1 | Concurrent query load |
| PERF-018 | P1 | Decision logging overhead |
| PERF-019 | P1 | OpenTelemetry overhead |
| PERF-020 | P1 | Prometheus metrics overhead |
| PERF-021 | P1 | External HTTP built-in calls |
| PERF-022 | P1 | Cache hit versus cache miss |
| PERF-023 | P1 | Garbage collection pressure |
| PERF-024 | P1 | CPU and memory constrained runtime |
| PERF-025 | P1 | Long-running memory stability |

### PERF-001 — Single simple policy evaluation
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure Single simple policy evaluation after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-002 — Complex policy evaluation
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure Complex policy evaluation after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-003 — Prepared versus unprepared query
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure Prepared versus unprepared query after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-004 — Indexed versus unindexed rules
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure Indexed versus unindexed rules after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-005 — Native versus Wasm evaluation
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure Native versus Wasm evaluation after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-006 — REST versus embedded Go SDK
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure REST versus embedded Go SDK after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-007 — Cold startup
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure Cold startup after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-008 — First query after startup
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure First query after startup after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-009 — Warm query execution
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure Warm query execution after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-010 — Policy compilation
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure Policy compilation after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-011 — Partial evaluation
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure Partial evaluation after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-012 — Bundle download
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure Bundle download after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-013 — Bundle activation
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure Bundle activation after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-014 — Large data loading
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure Large data loading after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-015 — High-frequency policy updates
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure High-frequency policy updates after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-016 — High-frequency data updates
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure High-frequency data updates after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-017 — Concurrent query load
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure Concurrent query load after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-018 — Decision logging overhead
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure Decision logging overhead after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-019 — OpenTelemetry overhead
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure OpenTelemetry overhead after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-020 — Prometheus metrics overhead
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure Prometheus metrics overhead after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-021 — External HTTP built-in calls
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure External HTTP built-in calls after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-022 — Cache hit versus cache miss
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure Cache hit versus cache miss after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-023 — Garbage collection pressure
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure Garbage collection pressure after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-024 — CPU and memory constrained runtime
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure CPU and memory constrained runtime after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget

### PERF-025 — Long-running memory stability
- **Given:** a fixed policy corpus, deterministic input seed, recorded hardware and a versioned baseline
- **When:** measure Long-running memory stability after warm-up where applicable with repeated samples
- **Then:** report p50, p95, p99, throughput, CPU and memory as applicable and compare with the declared regression budget
