# TS-15 — WebAssembly

**BDD:** [Feature file](../features/15-webassembly.feature)  
**Scenario count:** 22

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| WASM-001 | P0 | Compile Rego policy to Wasm |
| WASM-002 | P0 | Load compiled module |
| WASM-003 | P0 | Initialize Wasm runtime |
| WASM-004 | P0 | Evaluate boolean decision |
| WASM-005 | P0 | Evaluate structured decision |
| WASM-006 | P0 | Evaluate undefined decision |
| WASM-007 | P0 | Load input and data documents |
| WASM-008 | P0 | Update data in running Wasm instance |
| WASM-009 | P0 | Execute supported built-in functions |
| WASM-010 | P0 | Execute host-provided built-in functions |
| WASM-011 | P0 | Handle unsupported built-in functions |
| WASM-012 | P0 | Evaluate multiple entry points |
| WASM-013 | P0 | Compare Wasm and native evaluation results |
| WASM-014 | P0 | Handle invalid Wasm module |
| WASM-015 | P0 | Handle Wasm ABI incompatibility |
| WASM-016 | P1 | Handle runtime memory exhaustion |
| WASM-017 | P0 | Concurrent Wasm instances |
| WASM-018 | P0 | Wasm instance isolation |
| WASM-019 | P1 | Wasm memory lifecycle |
| WASM-020 | P1 | Wasm evaluation performance |
| WASM-021 | P1 | JavaScript host integration |
| WASM-022 | P1 | Go host integration |

### WASM-001 — Compile Rego policy to Wasm
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Compile Rego policy to Wasm on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-002 — Load compiled module
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Load compiled module on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-003 — Initialize Wasm runtime
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Initialize Wasm runtime on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-004 — Evaluate boolean decision
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Evaluate boolean decision on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-005 — Evaluate structured decision
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Evaluate structured decision on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-006 — Evaluate undefined decision
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Evaluate undefined decision on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-007 — Load input and data documents
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Load input and data documents on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-008 — Update data in running Wasm instance
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Update data in running Wasm instance on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-009 — Execute supported built-in functions
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Execute supported built-in functions on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-010 — Execute host-provided built-in functions
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Execute host-provided built-in functions on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-011 — Handle unsupported built-in functions
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Handle unsupported built-in functions on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-012 — Evaluate multiple entry points
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Evaluate multiple entry points on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-013 — Compare Wasm and native evaluation results
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Compare Wasm and native evaluation results on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-014 — Handle invalid Wasm module
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Handle invalid Wasm module on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-015 — Handle Wasm ABI incompatibility
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Handle Wasm ABI incompatibility on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-016 — Handle runtime memory exhaustion
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Handle runtime memory exhaustion on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-017 — Concurrent Wasm instances
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Concurrent Wasm instances on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-018 — Wasm instance isolation
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Wasm instance isolation on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-019 — Wasm memory lifecycle
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Wasm memory lifecycle on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-020 — Wasm evaluation performance
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Wasm evaluation performance on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-021 — JavaScript host integration
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise JavaScript host integration on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error

### WASM-022 — Go host integration
- **Given:** a compiled fixture policy with native evaluation as reference
- **When:** exercise Go host integration on the selected Wasm host
- **Then:** supported evaluations match native decisions; unsupported operations fail with a controlled error
