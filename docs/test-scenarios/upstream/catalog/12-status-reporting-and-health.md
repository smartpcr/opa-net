# TS-12 — Status reporting and health

**BDD:** [Feature file](../features/12-status-reporting-and-health.feature)  
**Scenario count:** 14

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| STS-001 | P0 | Report instance status |
| STS-002 | P0 | Report successful bundle activation |
| STS-003 | P0 | Report failed bundle activation |
| STS-004 | P0 | Report active policy revision |
| STS-005 | P1 | Report plugin state |
| STS-006 | P1 | Report discovery failure |
| STS-007 | P1 | Report decision-log delivery failure |
| STS-008 | P1 | Status server unavailable |
| STS-009 | P0 | Startup readiness before bundle activation |
| STS-010 | P0 | Readiness after bundle activation |
| STS-011 | P0 | Liveness during normal operation |
| STS-012 | P1 | Health check using custom Rego policy |
| STS-013 | P1 | Exclude selected plugins from health check |
| STS-014 | P1 | Recover from unhealthy plugin state |

### STS-001 — Report instance status
- **Given:** an OPA instance with a controlled bundle and plugin state
- **When:** exercise Report instance status and query health and status
- **Then:** reported revision, plugin state and health response match the actual state

### STS-002 — Report successful bundle activation
- **Given:** an OPA instance with a controlled bundle and plugin state
- **When:** exercise Report successful bundle activation and query health and status
- **Then:** reported revision, plugin state and health response match the actual state

### STS-003 — Report failed bundle activation
- **Given:** an OPA instance with a controlled bundle and plugin state
- **When:** exercise Report failed bundle activation and query health and status
- **Then:** reported revision, plugin state and health response match the actual state

### STS-004 — Report active policy revision
- **Given:** an OPA instance with a controlled bundle and plugin state
- **When:** exercise Report active policy revision and query health and status
- **Then:** reported revision, plugin state and health response match the actual state

### STS-005 — Report plugin state
- **Given:** an OPA instance with a controlled bundle and plugin state
- **When:** exercise Report plugin state and query health and status
- **Then:** reported revision, plugin state and health response match the actual state

### STS-006 — Report discovery failure
- **Given:** an OPA instance with a controlled bundle and plugin state
- **When:** exercise Report discovery failure and query health and status
- **Then:** reported revision, plugin state and health response match the actual state

### STS-007 — Report decision-log delivery failure
- **Given:** an OPA instance with a controlled bundle and plugin state
- **When:** exercise Report decision-log delivery failure and query health and status
- **Then:** reported revision, plugin state and health response match the actual state

### STS-008 — Status server unavailable
- **Given:** an OPA instance with a controlled bundle and plugin state
- **When:** exercise Status server unavailable and query health and status
- **Then:** reported revision, plugin state and health response match the actual state

### STS-009 — Startup readiness before bundle activation
- **Given:** an OPA instance with a controlled bundle and plugin state
- **When:** exercise Startup readiness before bundle activation and query health and status
- **Then:** reported revision, plugin state and health response match the actual state

### STS-010 — Readiness after bundle activation
- **Given:** an OPA instance with a controlled bundle and plugin state
- **When:** exercise Readiness after bundle activation and query health and status
- **Then:** reported revision, plugin state and health response match the actual state

### STS-011 — Liveness during normal operation
- **Given:** an OPA instance with a controlled bundle and plugin state
- **When:** exercise Liveness during normal operation and query health and status
- **Then:** reported revision, plugin state and health response match the actual state

### STS-012 — Health check using custom Rego policy
- **Given:** an OPA instance with a controlled bundle and plugin state
- **When:** exercise Health check using custom Rego policy and query health and status
- **Then:** reported revision, plugin state and health response match the actual state

### STS-013 — Exclude selected plugins from health check
- **Given:** an OPA instance with a controlled bundle and plugin state
- **When:** exercise Exclude selected plugins from health check and query health and status
- **Then:** reported revision, plugin state and health response match the actual state

### STS-014 — Recover from unhealthy plugin state
- **Given:** an OPA instance with a controlled bundle and plugin state
- **When:** exercise Recover from unhealthy plugin state and query health and status
- **Then:** reported revision, plugin state and health response match the actual state
