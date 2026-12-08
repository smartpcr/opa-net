# TS-03 — Compiler

**BDD:** [Feature file](../features/03-compiler.feature)  
**Scenario count:** 24

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| CMP-001 | P0 | Compile valid policy |
| CMP-002 | P0 | Detect unsafe variables |
| CMP-003 | P0 | Detect recursive rules |
| CMP-004 | P0 | Detect circular dependencies |
| CMP-005 | P0 | Detect conflicting rules |
| CMP-006 | P0 | Detect invalid function arguments |
| CMP-007 | P0 | Detect type mismatches |
| CMP-008 | P0 | Resolve cross-module dependencies |
| CMP-009 | P0 | Resolve imported packages |
| CMP-010 | P0 | Compile multiple modules |
| CMP-011 | P0 | Reject conflicting package paths |
| CMP-012 | P1 | Validate input against JSON Schema |
| CMP-013 | P1 | Strict compilation mode |
| CMP-014 | P1 | Rule indexing |
| CMP-015 | P1 | Comprehension indexing |
| CMP-016 | P0 | Partial evaluation |
| CMP-017 | P0 | Unknown input handling |
| CMP-018 | P0 | Residual policy generation |
| CMP-019 | P1 | Dead-code elimination and optimization |
| CMP-020 | P1 | Capability-constrained compilation |
| CMP-021 | P0 | Compile policy to WebAssembly |
| CMP-022 | P1 | Compile policy to intermediate representation |
| CMP-023 | P1 | Data filtering compilation |
| CMP-024 | P0 | Evaluation equivalence before and after optimization |

### CMP-001 — Compile valid policy
- **Given:** policy modules and dependency fixtures for Compile valid policy
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-002 — Detect unsafe variables
- **Given:** policy modules and dependency fixtures for Detect unsafe variables
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-003 — Detect recursive rules
- **Given:** policy modules and dependency fixtures for Detect recursive rules
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-004 — Detect circular dependencies
- **Given:** policy modules and dependency fixtures for Detect circular dependencies
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-005 — Detect conflicting rules
- **Given:** policy modules and dependency fixtures for Detect conflicting rules
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-006 — Detect invalid function arguments
- **Given:** policy modules and dependency fixtures for Detect invalid function arguments
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-007 — Detect type mismatches
- **Given:** policy modules and dependency fixtures for Detect type mismatches
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-008 — Resolve cross-module dependencies
- **Given:** policy modules and dependency fixtures for Resolve cross-module dependencies
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-009 — Resolve imported packages
- **Given:** policy modules and dependency fixtures for Resolve imported packages
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-010 — Compile multiple modules
- **Given:** policy modules and dependency fixtures for Compile multiple modules
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-011 — Reject conflicting package paths
- **Given:** policy modules and dependency fixtures for Reject conflicting package paths
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-012 — Validate input against JSON Schema
- **Given:** policy modules and dependency fixtures for Validate input against JSON Schema
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-013 — Strict compilation mode
- **Given:** policy modules and dependency fixtures for Strict compilation mode
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-014 — Rule indexing
- **Given:** policy modules and dependency fixtures for Rule indexing
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-015 — Comprehension indexing
- **Given:** policy modules and dependency fixtures for Comprehension indexing
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-016 — Partial evaluation
- **Given:** policy modules and dependency fixtures for Partial evaluation
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-017 — Unknown input handling
- **Given:** policy modules and dependency fixtures for Unknown input handling
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-018 — Residual policy generation
- **Given:** policy modules and dependency fixtures for Residual policy generation
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-019 — Dead-code elimination and optimization
- **Given:** policy modules and dependency fixtures for Dead-code elimination and optimization
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-020 — Capability-constrained compilation
- **Given:** policy modules and dependency fixtures for Capability-constrained compilation
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-021 — Compile policy to WebAssembly
- **Given:** policy modules and dependency fixtures for Compile policy to WebAssembly
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-022 — Compile policy to intermediate representation
- **Given:** policy modules and dependency fixtures for Compile policy to intermediate representation
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-023 — Data filtering compilation
- **Given:** policy modules and dependency fixtures for Data filtering compilation
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

### CMP-024 — Evaluation equivalence before and after optimization
- **Given:** policy modules and dependency fixtures for Evaluation equivalence before and after optimization
- **When:** compile the modules with the configured capabilities and schema
- **Then:** valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference
