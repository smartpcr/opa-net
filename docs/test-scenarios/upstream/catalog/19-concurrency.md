# TS-19 — Concurrency

**BDD:** [Feature file](../features/19-concurrency.feature)  
**Scenario count:** 15

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| CON-001 | P0 | Parallel policy evaluation |
| CON-002 | P0 | Parallel prepared-query evaluation |
| CON-003 | P0 | Simultaneous policy updates |
| CON-004 | P0 | Simultaneous data updates |
| CON-005 | P0 | Policy update during evaluation |
| CON-006 | P0 | Data update during evaluation |
| CON-007 | P0 | Bundle activation during evaluation |
| CON-008 | P0 | Configuration reload during evaluation |
| CON-009 | P0 | Concurrent cache access |
| CON-010 | P1 | Concurrent log delivery and evaluation |
| CON-011 | P0 | Transaction lock contention |
| CON-012 | P0 | Deadlock detection |
| CON-013 | P0 | Data race detection |
| CON-014 | P1 | Goroutine leak detection |
| CON-015 | P0 | Shutdown with in-flight requests |

### CON-001 — Parallel policy evaluation
- **Given:** an OPA instance with 32 workers and versioned policies and data
- **When:** exercise Parallel policy evaluation while workers continuously evaluate known inputs
- **Then:** every decision belongs to a complete committed state and race detection reports no data races

### CON-002 — Parallel prepared-query evaluation
- **Given:** an OPA instance with 32 workers and versioned policies and data
- **When:** exercise Parallel prepared-query evaluation while workers continuously evaluate known inputs
- **Then:** every decision belongs to a complete committed state and race detection reports no data races

### CON-003 — Simultaneous policy updates
- **Given:** an OPA instance with 32 workers and versioned policies and data
- **When:** exercise Simultaneous policy updates while workers continuously evaluate known inputs
- **Then:** every decision belongs to a complete committed state and race detection reports no data races

### CON-004 — Simultaneous data updates
- **Given:** an OPA instance with 32 workers and versioned policies and data
- **When:** exercise Simultaneous data updates while workers continuously evaluate known inputs
- **Then:** every decision belongs to a complete committed state and race detection reports no data races

### CON-005 — Policy update during evaluation
- **Given:** an OPA instance with 32 workers and versioned policies and data
- **When:** exercise Policy update during evaluation while workers continuously evaluate known inputs
- **Then:** every decision belongs to a complete committed state and race detection reports no data races

### CON-006 — Data update during evaluation
- **Given:** an OPA instance with 32 workers and versioned policies and data
- **When:** exercise Data update during evaluation while workers continuously evaluate known inputs
- **Then:** every decision belongs to a complete committed state and race detection reports no data races

### CON-007 — Bundle activation during evaluation
- **Given:** an OPA instance with 32 workers and versioned policies and data
- **When:** exercise Bundle activation during evaluation while workers continuously evaluate known inputs
- **Then:** every decision belongs to a complete committed state and race detection reports no data races

### CON-008 — Configuration reload during evaluation
- **Given:** an OPA instance with 32 workers and versioned policies and data
- **When:** exercise Configuration reload during evaluation while workers continuously evaluate known inputs
- **Then:** every decision belongs to a complete committed state and race detection reports no data races

### CON-009 — Concurrent cache access
- **Given:** an OPA instance with 32 workers and versioned policies and data
- **When:** exercise Concurrent cache access while workers continuously evaluate known inputs
- **Then:** every decision belongs to a complete committed state and race detection reports no data races

### CON-010 — Concurrent log delivery and evaluation
- **Given:** an OPA instance with 32 workers and versioned policies and data
- **When:** exercise Concurrent log delivery and evaluation while workers continuously evaluate known inputs
- **Then:** every decision belongs to a complete committed state and race detection reports no data races

### CON-011 — Transaction lock contention
- **Given:** an OPA instance with 32 workers and versioned policies and data
- **When:** exercise Transaction lock contention while workers continuously evaluate known inputs
- **Then:** every decision belongs to a complete committed state and race detection reports no data races

### CON-012 — Deadlock detection
- **Given:** an OPA instance with 32 workers and versioned policies and data
- **When:** exercise Deadlock detection while workers continuously evaluate known inputs
- **Then:** every decision belongs to a complete committed state and race detection reports no data races

### CON-013 — Data race detection
- **Given:** an OPA instance with 32 workers and versioned policies and data
- **When:** exercise Data race detection while workers continuously evaluate known inputs
- **Then:** every decision belongs to a complete committed state and race detection reports no data races

### CON-014 — Goroutine leak detection
- **Given:** an OPA instance with 32 workers and versioned policies and data
- **When:** exercise Goroutine leak detection while workers continuously evaluate known inputs
- **Then:** every decision belongs to a complete committed state and race detection reports no data races

### CON-015 — Shutdown with in-flight requests
- **Given:** an OPA instance with 32 workers and versioned policies and data
- **When:** exercise Shutdown with in-flight requests while workers continuously evaluate known inputs
- **Then:** every decision belongs to a complete committed state and race detection reports no data races
