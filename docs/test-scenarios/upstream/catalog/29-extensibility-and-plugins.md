# TS-29 — Extensibility and plugins

**BDD:** [Feature file](../features/29-extensibility-and-plugins.feature)  
**Scenario count:** 18

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| PLG-001 | P0 | Register custom plugin |
| PLG-002 | P0 | Validate plugin configuration |
| PLG-003 | P0 | Initialize plugin |
| PLG-004 | P0 | Start plugin |
| PLG-005 | P0 | Stop plugin |
| PLG-006 | P0 | Reconfigure plugin |
| PLG-007 | P0 | Handle plugin initialization failure |
| PLG-008 | P0 | Handle plugin runtime failure |
| PLG-009 | P1 | Report plugin state |
| PLG-010 | P1 | Plugin lifecycle dependency ordering |
| PLG-011 | P1 | Custom decision logging |
| PLG-012 | P1 | Custom status reporting |
| PLG-013 | P0 | Custom authentication plugin |
| PLG-014 | P1 | Custom storage provider |
| PLG-015 | P1 | Custom built-in function |
| PLG-016 | P0 | Custom built-in concurrency |
| PLG-017 | P0 | Custom built-in cancellation |
| PLG-018 | P1 | Plugin resource cleanup |

### PLG-001 — Register custom plugin
- **Given:** an embedded OPA instance and a recording test extension implementing the relevant interface
- **When:** exercise Register custom plugin and record lifecycle calls or function results
- **Then:** calls and results match the extension contract and errors are surfaced without leaking resources

### PLG-002 — Validate plugin configuration
- **Given:** an embedded OPA instance and a recording test extension implementing the relevant interface
- **When:** exercise Validate plugin configuration and record lifecycle calls or function results
- **Then:** calls and results match the extension contract and errors are surfaced without leaking resources

### PLG-003 — Initialize plugin
- **Given:** an embedded OPA instance and a recording test extension implementing the relevant interface
- **When:** exercise Initialize plugin and record lifecycle calls or function results
- **Then:** calls and results match the extension contract and errors are surfaced without leaking resources

### PLG-004 — Start plugin
- **Given:** an embedded OPA instance and a recording test extension implementing the relevant interface
- **When:** exercise Start plugin and record lifecycle calls or function results
- **Then:** calls and results match the extension contract and errors are surfaced without leaking resources

### PLG-005 — Stop plugin
- **Given:** an embedded OPA instance and a recording test extension implementing the relevant interface
- **When:** exercise Stop plugin and record lifecycle calls or function results
- **Then:** calls and results match the extension contract and errors are surfaced without leaking resources

### PLG-006 — Reconfigure plugin
- **Given:** an embedded OPA instance and a recording test extension implementing the relevant interface
- **When:** exercise Reconfigure plugin and record lifecycle calls or function results
- **Then:** calls and results match the extension contract and errors are surfaced without leaking resources

### PLG-007 — Handle plugin initialization failure
- **Given:** an embedded OPA instance and a recording test extension implementing the relevant interface
- **When:** exercise Handle plugin initialization failure and record lifecycle calls or function results
- **Then:** calls and results match the extension contract and errors are surfaced without leaking resources

### PLG-008 — Handle plugin runtime failure
- **Given:** an embedded OPA instance and a recording test extension implementing the relevant interface
- **When:** exercise Handle plugin runtime failure and record lifecycle calls or function results
- **Then:** calls and results match the extension contract and errors are surfaced without leaking resources

### PLG-009 — Report plugin state
- **Given:** an embedded OPA instance and a recording test extension implementing the relevant interface
- **When:** exercise Report plugin state and record lifecycle calls or function results
- **Then:** calls and results match the extension contract and errors are surfaced without leaking resources

### PLG-010 — Plugin lifecycle dependency ordering
- **Given:** an embedded OPA instance and a recording test extension implementing the relevant interface
- **When:** exercise Plugin lifecycle dependency ordering and record lifecycle calls or function results
- **Then:** calls and results match the extension contract and errors are surfaced without leaking resources

### PLG-011 — Custom decision logging
- **Given:** an embedded OPA instance and a recording test extension implementing the relevant interface
- **When:** exercise Custom decision logging and record lifecycle calls or function results
- **Then:** calls and results match the extension contract and errors are surfaced without leaking resources

### PLG-012 — Custom status reporting
- **Given:** an embedded OPA instance and a recording test extension implementing the relevant interface
- **When:** exercise Custom status reporting and record lifecycle calls or function results
- **Then:** calls and results match the extension contract and errors are surfaced without leaking resources

### PLG-013 — Custom authentication plugin
- **Given:** an embedded OPA instance and a recording test extension implementing the relevant interface
- **When:** exercise Custom authentication plugin and record lifecycle calls or function results
- **Then:** calls and results match the extension contract and errors are surfaced without leaking resources

### PLG-014 — Custom storage provider
- **Given:** an embedded OPA instance and a recording test extension implementing the relevant interface
- **When:** exercise Custom storage provider and record lifecycle calls or function results
- **Then:** calls and results match the extension contract and errors are surfaced without leaking resources

### PLG-015 — Custom built-in function
- **Given:** an embedded OPA instance and a recording test extension implementing the relevant interface
- **When:** exercise Custom built-in function and record lifecycle calls or function results
- **Then:** calls and results match the extension contract and errors are surfaced without leaking resources

### PLG-016 — Custom built-in concurrency
- **Given:** an embedded OPA instance and a recording test extension implementing the relevant interface
- **When:** exercise Custom built-in concurrency and record lifecycle calls or function results
- **Then:** calls and results match the extension contract and errors are surfaced without leaking resources

### PLG-017 — Custom built-in cancellation
- **Given:** an embedded OPA instance and a recording test extension implementing the relevant interface
- **When:** exercise Custom built-in cancellation and record lifecycle calls or function results
- **Then:** calls and results match the extension contract and errors are surfaced without leaking resources

### PLG-018 — Plugin resource cleanup
- **Given:** an embedded OPA instance and a recording test extension implementing the relevant interface
- **When:** exercise Plugin resource cleanup and record lifecycle calls or function results
- **Then:** calls and results match the extension contract and errors are surfaced without leaking resources
