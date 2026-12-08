# TS-14 — Go SDK

**BDD:** [Feature file](../features/14-go-sdk.feature)  
**Scenario count:** 20

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| SDK-001 | P0 | Initialize embedded OPA instance |
| SDK-002 | P0 | Load policy programmatically |
| SDK-003 | P0 | Load data programmatically |
| SDK-004 | P0 | Evaluate policy through rego package |
| SDK-005 | P0 | Evaluate decision through SDK |
| SDK-006 | P0 | Prepare query |
| SDK-007 | P0 | Reuse prepared query with different inputs |
| SDK-008 | P0 | Execute prepared query concurrently |
| SDK-009 | P0 | Cancel evaluation using Go context |
| SDK-010 | P0 | Configure evaluation timeout |
| SDK-011 | P1 | Register custom built-in function |
| SDK-012 | P1 | Supply custom storage implementation |
| SDK-013 | P1 | Supply custom plugin |
| SDK-014 | P0 | Reconfigure embedded instance |
| SDK-015 | P0 | Initialize multiple isolated instances |
| SDK-016 | P0 | Shut down embedded instance |
| SDK-017 | P1 | Verify goroutine cleanup |
| SDK-018 | P1 | Verify resource cleanup after initialization failure |
| SDK-019 | P1 | Propagate metrics and tracing |
| SDK-020 | P0 | Handle evaluation errors programmatically |

### SDK-001 — Initialize embedded OPA instance
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Initialize embedded OPA instance with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-002 — Load policy programmatically
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Load policy programmatically with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-003 — Load data programmatically
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Load data programmatically with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-004 — Evaluate policy through rego package
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Evaluate policy through rego package with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-005 — Evaluate decision through SDK
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Evaluate decision through SDK with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-006 — Prepare query
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Prepare query with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-007 — Reuse prepared query with different inputs
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Reuse prepared query with different inputs with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-008 — Execute prepared query concurrently
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Execute prepared query concurrently with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-009 — Cancel evaluation using Go context
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Cancel evaluation using Go context with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-010 — Configure evaluation timeout
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Configure evaluation timeout with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-011 — Register custom built-in function
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Register custom built-in function with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-012 — Supply custom storage implementation
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Supply custom storage implementation with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-013 — Supply custom plugin
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Supply custom plugin with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-014 — Reconfigure embedded instance
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Reconfigure embedded instance with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-015 — Initialize multiple isolated instances
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Initialize multiple isolated instances with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-016 — Shut down embedded instance
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Shut down embedded instance with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-017 — Verify goroutine cleanup
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Verify goroutine cleanup with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-018 — Verify resource cleanup after initialization failure
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Verify resource cleanup after initialization failure with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-019 — Propagate metrics and tracing
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Propagate metrics and tracing with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown

### SDK-020 — Handle evaluation errors programmatically
- **Given:** an embedded Go instance with a policy returning input.allowed
- **When:** exercise Handle evaluation errors programmatically with true and false input fixtures
- **Then:** SDK results or errors match the reference and allocated resources are released at shutdown
