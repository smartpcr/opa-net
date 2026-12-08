# TS-30 — Fuzz and regression testing

**BDD:** [Feature file](../features/30-fuzz-and-regression-testing.feature)  
**Scenario count:** 20

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| FUZ-001 | P1 | Fuzz Rego parser |
| FUZ-002 | P1 | Fuzz policy compiler |
| FUZ-003 | P1 | Fuzz policy evaluator |
| FUZ-004 | P1 | Fuzz JSON input |
| FUZ-005 | P1 | Fuzz YAML input |
| FUZ-006 | P1 | Fuzz REST API request bodies |
| FUZ-007 | P1 | Fuzz bundle archive parsing |
| FUZ-008 | P1 | Fuzz bundle manifest parsing |
| FUZ-009 | P1 | Fuzz regular expression functions |
| FUZ-010 | P1 | Fuzz JWT parsing |
| FUZ-011 | P1 | Fuzz cryptographic functions |
| FUZ-012 | P1 | Fuzz JSON Patch operations |
| FUZ-013 | P1 | Fuzz schema validation |
| FUZ-014 | P1 | Fuzz Wasm module input |
| FUZ-015 | P1 | Fuzz storage paths |
| FUZ-016 | P1 | Fuzz configuration parsing |
| FUZ-017 | P1 | Replay historical crash inputs |
| FUZ-018 | P1 | Regression test previously fixed defects |
| FUZ-019 | P1 | Differential testing across OPA versions |
| FUZ-020 | P1 | Differential testing between native and Wasm execution |

### FUZ-001 — Fuzz Rego parser
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz Rego parser
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-002 — Fuzz policy compiler
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz policy compiler
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-003 — Fuzz policy evaluator
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz policy evaluator
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-004 — Fuzz JSON input
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz JSON input
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-005 — Fuzz YAML input
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz YAML input
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-006 — Fuzz REST API request bodies
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz REST API request bodies
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-007 — Fuzz bundle archive parsing
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz bundle archive parsing
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-008 — Fuzz bundle manifest parsing
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz bundle manifest parsing
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-009 — Fuzz regular expression functions
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz regular expression functions
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-010 — Fuzz JWT parsing
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz JWT parsing
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-011 — Fuzz cryptographic functions
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz cryptographic functions
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-012 — Fuzz JSON Patch operations
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz JSON Patch operations
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-013 — Fuzz schema validation
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz schema validation
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-014 — Fuzz Wasm module input
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz Wasm module input
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-015 — Fuzz storage paths
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz storage paths
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-016 — Fuzz configuration parsing
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz configuration parsing
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-017 — Replay historical crash inputs
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Replay historical crash inputs
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-018 — Regression test previously fixed defects
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Regression test previously fixed defects
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-019 — Differential testing across OPA versions
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Differential testing across OPA versions
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

### FUZ-020 — Differential testing between native and Wasm execution
- **Given:** a deterministic seed corpus with valid, malformed and boundary inputs for Differential testing between native and Wasm execution
- **When:** run the fuzz or regression harness with a recorded seed and bounded execution budget
- **Then:** there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture
