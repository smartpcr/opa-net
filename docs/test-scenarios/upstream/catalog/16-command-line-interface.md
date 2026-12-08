# TS-16 — Command-line interface

**BDD:** [Feature file](../features/16-command-line-interface.feature)  
**Scenario count:** 26

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| CLI-001 | P0 | opa run interactive mode |
| CLI-002 | P0 | opa run --server |
| CLI-003 | P0 | opa eval |
| CLI-004 | P0 | opa test |
| CLI-005 | P0 | opa check |
| CLI-006 | P1 | opa fmt |
| CLI-007 | P0 | opa build |
| CLI-008 | P1 | opa bench |
| CLI-009 | P1 | opa inspect |
| CLI-010 | P1 | opa parse |
| CLI-011 | P1 | opa deps |
| CLI-012 | P1 | opa capabilities |
| CLI-013 | P1 | opa version |
| CLI-014 | P0 | Load input from file |
| CLI-015 | P0 | Load input from standard input |
| CLI-016 | P0 | Recursively load policy directories |
| CLI-017 | P0 | Load JSON and YAML data |
| CLI-018 | P0 | Output JSON format |
| CLI-019 | P1 | Output human-readable format |
| CLI-020 | P1 | Output raw values |
| CLI-021 | P0 | Exit code correctness |
| CLI-022 | P1 | Invalid command-line arguments |
| CLI-023 | P0 | Configuration overrides |
| CLI-024 | P0 | Environment variable substitution |
| CLI-025 | P1 | Watch mode and policy reload |
| CLI-026 | P0 | Graceful shutdown |

### CLI-001 — opa run interactive mode
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute opa run interactive mode with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-002 — opa run --server
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute opa run --server with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-003 — opa eval
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute opa eval with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-004 — opa test
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute opa test with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-005 — opa check
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute opa check with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-006 — opa fmt
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute opa fmt with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-007 — opa build
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute opa build with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-008 — opa bench
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute opa bench with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-009 — opa inspect
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute opa inspect with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-010 — opa parse
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute opa parse with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-011 — opa deps
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute opa deps with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-012 — opa capabilities
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute opa capabilities with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-013 — opa version
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute opa version with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-014 — Load input from file
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute Load input from file with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-015 — Load input from standard input
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute Load input from standard input with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-016 — Recursively load policy directories
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute Recursively load policy directories with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-017 — Load JSON and YAML data
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute Load JSON and YAML data with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-018 — Output JSON format
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute Output JSON format with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-019 — Output human-readable format
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute Output human-readable format with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-020 — Output raw values
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute Output raw values with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-021 — Exit code correctness
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute Exit code correctness with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-022 — Invalid command-line arguments
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute Invalid command-line arguments with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-023 — Configuration overrides
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute Configuration overrides with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-024 — Environment variable substitution
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute Environment variable substitution with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-025 — Watch mode and policy reload
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute Watch mode and policy reload with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested

### CLI-026 — Graceful shutdown
- **Given:** a temporary directory containing policy.rego and input.json with a known decision
- **When:** execute Graceful shutdown with the fixture and capture stdout, stderr and exit code
- **Then:** output and exit status match the command contract and source files change only when requested
