# TS-11 — Decision logging

**BDD:** [Feature file](../features/11-decision-logging.feature)  
**Scenario count:** 22

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| LOG-001 | P0 | Log successful policy decision |
| LOG-002 | P0 | Log denied policy decision |
| LOG-003 | P0 | Log undefined decision |
| LOG-004 | P1 | Log evaluation error |
| LOG-005 | P0 | Generate unique decision ID |
| LOG-006 | P1 | Include input and output data |
| LOG-007 | P0 | Include policy bundle revision |
| LOG-008 | P1 | Include instance labels |
| LOG-009 | P0 | Upload decision logs to remote service |
| LOG-010 | P1 | Batch log events |
| LOG-011 | P1 | Compress log batches |
| LOG-012 | P0 | Handle failed log delivery |
| LOG-013 | P1 | Retry log delivery |
| LOG-014 | P0 | Enforce maximum buffer size |
| LOG-015 | P1 | Report dropped events |
| LOG-016 | P0 | Mask sensitive input fields |
| LOG-017 | P0 | Mask sensitive output fields |
| LOG-018 | P0 | Drop events using filtering policy |
| LOG-019 | P1 | Console decision logging |
| LOG-020 | P1 | Custom decision-log plugin |
| LOG-021 | P1 | Oversized decision event |
| LOG-022 | P1 | High-volume decision logging |

### LOG-001 — Log successful policy decision
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Log successful policy decision and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-002 — Log denied policy decision
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Log denied policy decision and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-003 — Log undefined decision
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Log undefined decision and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-004 — Log evaluation error
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Log evaluation error and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-005 — Generate unique decision ID
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Generate unique decision ID and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-006 — Include input and output data
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Include input and output data and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-007 — Include policy bundle revision
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Include policy bundle revision and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-008 — Include instance labels
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Include instance labels and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-009 — Upload decision logs to remote service
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Upload decision logs to remote service and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-010 — Batch log events
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Batch log events and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-011 — Compress log batches
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Compress log batches and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-012 — Handle failed log delivery
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Handle failed log delivery and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-013 — Retry log delivery
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Retry log delivery and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-014 — Enforce maximum buffer size
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Enforce maximum buffer size and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-015 — Report dropped events
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Report dropped events and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-016 — Mask sensitive input fields
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Mask sensitive input fields and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-017 — Mask sensitive output fields
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Mask sensitive output fields and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-018 — Drop events using filtering policy
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Drop events using filtering policy and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-019 — Console decision logging
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Console decision logging and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-020 — Custom decision-log plugin
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Custom decision-log plugin and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-021 — Oversized decision event
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise Oversized decision event and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract

### LOG-022 — High-volume decision logging
- **Given:** a policy returning allow=true or false and a recording log sink
- **When:** exercise High-volume decision logging and collect emitted events
- **Then:** captured events match the configured schema, decision IDs and filtering or delivery contract
