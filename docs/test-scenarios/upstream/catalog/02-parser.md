# TS-02 — Parser

**BDD:** [Feature file](../features/02-parser.feature)  
**Scenario count:** 15

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| PAR-001 | P0 | Parse valid Rego modules |
| PAR-002 | P0 | Reject invalid syntax |
| PAR-003 | P1 | Parse empty policy |
| PAR-004 | P1 | Parse comments and whitespace |
| PAR-005 | P0 | Parse multiline expressions |
| PAR-006 | P1 | Parse escaped characters |
| PAR-007 | P1 | Parse Unicode strings |
| PAR-008 | P1 | Parse raw strings |
| PAR-009 | P0 | Parse reserved keywords |
| PAR-010 | P1 | Parse deeply nested expressions |
| PAR-011 | P1 | Report accurate error location |
| PAR-012 | P1 | Reject malformed metadata annotations |
| PAR-013 | P1 | Parse Rego v0 syntax |
| PAR-014 | P0 | Parse Rego v1 syntax |
| PAR-015 | P2 | Parse extremely large policy files |

### PAR-001 — Parse valid Rego modules
- **Given:** a source fixture for Parse valid Rego modules and its expected AST or diagnostic
- **When:** parse the source in the selected Rego version
- **Then:** the AST matches the fixture or the expected diagnostic identifies the offending token

### PAR-002 — Reject invalid syntax
- **Given:** a source fixture for Reject invalid syntax and its expected AST or diagnostic
- **When:** parse the source in the selected Rego version
- **Then:** the AST matches the fixture or the expected diagnostic identifies the offending token

### PAR-003 — Parse empty policy
- **Given:** a source fixture for Parse empty policy and its expected AST or diagnostic
- **When:** parse the source in the selected Rego version
- **Then:** the AST matches the fixture or the expected diagnostic identifies the offending token

### PAR-004 — Parse comments and whitespace
- **Given:** a source fixture for Parse comments and whitespace and its expected AST or diagnostic
- **When:** parse the source in the selected Rego version
- **Then:** the AST matches the fixture or the expected diagnostic identifies the offending token

### PAR-005 — Parse multiline expressions
- **Given:** a source fixture for Parse multiline expressions and its expected AST or diagnostic
- **When:** parse the source in the selected Rego version
- **Then:** the AST matches the fixture or the expected diagnostic identifies the offending token

### PAR-006 — Parse escaped characters
- **Given:** a source fixture for Parse escaped characters and its expected AST or diagnostic
- **When:** parse the source in the selected Rego version
- **Then:** the AST matches the fixture or the expected diagnostic identifies the offending token

### PAR-007 — Parse Unicode strings
- **Given:** a source fixture for Parse Unicode strings and its expected AST or diagnostic
- **When:** parse the source in the selected Rego version
- **Then:** the AST matches the fixture or the expected diagnostic identifies the offending token

### PAR-008 — Parse raw strings
- **Given:** a source fixture for Parse raw strings and its expected AST or diagnostic
- **When:** parse the source in the selected Rego version
- **Then:** the AST matches the fixture or the expected diagnostic identifies the offending token

### PAR-009 — Parse reserved keywords
- **Given:** a source fixture for Parse reserved keywords and its expected AST or diagnostic
- **When:** parse the source in the selected Rego version
- **Then:** the AST matches the fixture or the expected diagnostic identifies the offending token

### PAR-010 — Parse deeply nested expressions
- **Given:** a source fixture for Parse deeply nested expressions and its expected AST or diagnostic
- **When:** parse the source in the selected Rego version
- **Then:** the AST matches the fixture or the expected diagnostic identifies the offending token

### PAR-011 — Report accurate error location
- **Given:** a source fixture for Report accurate error location and its expected AST or diagnostic
- **When:** parse the source in the selected Rego version
- **Then:** the AST matches the fixture or the expected diagnostic identifies the offending token

### PAR-012 — Reject malformed metadata annotations
- **Given:** a source fixture for Reject malformed metadata annotations and its expected AST or diagnostic
- **When:** parse the source in the selected Rego version
- **Then:** the AST matches the fixture or the expected diagnostic identifies the offending token

### PAR-013 — Parse Rego v0 syntax
- **Given:** a source fixture for Parse Rego v0 syntax and its expected AST or diagnostic
- **When:** parse the source in the selected Rego version
- **Then:** the AST matches the fixture or the expected diagnostic identifies the offending token

### PAR-014 — Parse Rego v1 syntax
- **Given:** a source fixture for Parse Rego v1 syntax and its expected AST or diagnostic
- **When:** parse the source in the selected Rego version
- **Then:** the AST matches the fixture or the expected diagnostic identifies the offending token

### PAR-015 — Parse extremely large policy files
- **Given:** a source fixture for Parse extremely large policy files and its expected AST or diagnostic
- **When:** parse the source in the selected Rego version
- **Then:** the AST matches the fixture or the expected diagnostic identifies the offending token
