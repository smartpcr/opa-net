# TS-23 — Scalability

**BDD:** [Feature file](../features/23-scalability.feature)  
**Scenario count:** 15

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| SCL-001 | P1 | Policy rules |
| SCL-002 | P1 | Policy modules |
| SCL-003 | P1 | Data document size |
| SCL-004 | P1 | Input size |
| SCL-005 | P1 | Concurrent clients |
| SCL-006 | P1 | Target request rate |
| SCL-007 | P1 | Bundle size |
| SCL-008 | P1 | Bundles per instance |
| SCL-009 | P1 | OPA replicas |
| SCL-010 | P1 | Managed OPA agents |
| SCL-011 | P1 | Policy update frequency |
| SCL-012 | P1 | Decision-log event rate |
| SCL-013 | P1 | Available CPU cores |
| SCL-014 | P1 | Available memory |
| SCL-015 | P1 | Continuous load duration |

### SCL-001 — Policy rules
- **Given:** a fixed baseline workload and resource limits with a configurable dimension
- **When:** increase Policy rules through the documented workload levels
- **Then:** record throughput, p99, errors and peak memory at each level and identify the first breached SLO

### SCL-002 — Policy modules
- **Given:** a fixed baseline workload and resource limits with a configurable dimension
- **When:** increase Policy modules through the documented workload levels
- **Then:** record throughput, p99, errors and peak memory at each level and identify the first breached SLO

### SCL-003 — Data document size
- **Given:** a fixed baseline workload and resource limits with a configurable dimension
- **When:** increase Data document size through the documented workload levels
- **Then:** record throughput, p99, errors and peak memory at each level and identify the first breached SLO

### SCL-004 — Input size
- **Given:** a fixed baseline workload and resource limits with a configurable dimension
- **When:** increase Input size through the documented workload levels
- **Then:** record throughput, p99, errors and peak memory at each level and identify the first breached SLO

### SCL-005 — Concurrent clients
- **Given:** a fixed baseline workload and resource limits with a configurable dimension
- **When:** increase Concurrent clients through the documented workload levels
- **Then:** record throughput, p99, errors and peak memory at each level and identify the first breached SLO

### SCL-006 — Target request rate
- **Given:** a fixed baseline workload and resource limits with a configurable dimension
- **When:** increase Target request rate through the documented workload levels
- **Then:** record throughput, p99, errors and peak memory at each level and identify the first breached SLO

### SCL-007 — Bundle size
- **Given:** a fixed baseline workload and resource limits with a configurable dimension
- **When:** increase Bundle size through the documented workload levels
- **Then:** record throughput, p99, errors and peak memory at each level and identify the first breached SLO

### SCL-008 — Bundles per instance
- **Given:** a fixed baseline workload and resource limits with a configurable dimension
- **When:** increase Bundles per instance through the documented workload levels
- **Then:** record throughput, p99, errors and peak memory at each level and identify the first breached SLO

### SCL-009 — OPA replicas
- **Given:** a fixed baseline workload and resource limits with a configurable dimension
- **When:** increase OPA replicas through the documented workload levels
- **Then:** record throughput, p99, errors and peak memory at each level and identify the first breached SLO

### SCL-010 — Managed OPA agents
- **Given:** a fixed baseline workload and resource limits with a configurable dimension
- **When:** increase Managed OPA agents through the documented workload levels
- **Then:** record throughput, p99, errors and peak memory at each level and identify the first breached SLO

### SCL-011 — Policy update frequency
- **Given:** a fixed baseline workload and resource limits with a configurable dimension
- **When:** increase Policy update frequency through the documented workload levels
- **Then:** record throughput, p99, errors and peak memory at each level and identify the first breached SLO

### SCL-012 — Decision-log event rate
- **Given:** a fixed baseline workload and resource limits with a configurable dimension
- **When:** increase Decision-log event rate through the documented workload levels
- **Then:** record throughput, p99, errors and peak memory at each level and identify the first breached SLO

### SCL-013 — Available CPU cores
- **Given:** a fixed baseline workload and resource limits with a configurable dimension
- **When:** increase Available CPU cores through the documented workload levels
- **Then:** record throughput, p99, errors and peak memory at each level and identify the first breached SLO

### SCL-014 — Available memory
- **Given:** a fixed baseline workload and resource limits with a configurable dimension
- **When:** increase Available memory through the documented workload levels
- **Then:** record throughput, p99, errors and peak memory at each level and identify the first breached SLO

### SCL-015 — Continuous load duration
- **Given:** a fixed baseline workload and resource limits with a configurable dimension
- **When:** increase Continuous load duration through the documented workload levels
- **Then:** record throughput, p99, errors and peak memory at each level and identify the first breached SLO
