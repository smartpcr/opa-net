# TS-17 — Policy testing framework

**BDD:** [Feature file](../features/17-policy-testing-framework.feature)  
**Scenario count:** 22

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| TST-001 | P0 | Discover test rules with test_ prefix |
| TST-002 | P0 | Passing test |
| TST-003 | P0 | Failing test |
| TST-004 | P0 | Test returning undefined |
| TST-005 | P0 | Test producing runtime error |
| TST-006 | P1 | Skip test using todo_ |
| TST-007 | P1 | Filter tests using name patterns |
| TST-008 | P0 | Run parameterized tests |
| TST-009 | P0 | Run data-driven tests |
| TST-010 | P0 | Mock input |
| TST-011 | P0 | Mock data |
| TST-012 | P0 | Mock built-in functions |
| TST-013 | P0 | Mock user-defined functions |
| TST-014 | P1 | Generate coverage report |
| TST-015 | P1 | Enforce coverage threshold |
| TST-016 | P1 | Generate JSON test report |
| TST-017 | P1 | Generate failure diagnostics |
| TST-018 | P0 | Test timeout |
| TST-019 | P0 | Test execution with bundles |
| TST-020 | P1 | Test execution in watch mode |
| TST-021 | P1 | Benchmark individual policies |
| TST-022 | P0 | Test isolation |

### TST-001 — Discover test rules with test_ prefix
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Discover test rules with test_ prefix using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-002 — Passing test
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Passing test using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-003 — Failing test
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Failing test using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-004 — Test returning undefined
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Test returning undefined using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-005 — Test producing runtime error
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Test producing runtime error using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-006 — Skip test using todo_
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Skip test using todo_ using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-007 — Filter tests using name patterns
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Filter tests using name patterns using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-008 — Run parameterized tests
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Run parameterized tests using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-009 — Run data-driven tests
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Run data-driven tests using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-010 — Mock input
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Mock input using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-011 — Mock data
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Mock data using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-012 — Mock built-in functions
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Mock built-in functions using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-013 — Mock user-defined functions
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Mock user-defined functions using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-014 — Generate coverage report
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Generate coverage report using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-015 — Enforce coverage threshold
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Enforce coverage threshold using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-016 — Generate JSON test report
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Generate JSON test report using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-017 — Generate failure diagnostics
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Generate failure diagnostics using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-018 — Test timeout
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Test timeout using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-019 — Test execution with bundles
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Test execution with bundles using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-020 — Test execution in watch mode
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Test execution in watch mode using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-021 — Benchmark individual policies
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Benchmark individual policies using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture

### TST-022 — Test isolation
- **Given:** a fixture suite with a passing rule, a failing rule and a controlled error
- **When:** exercise Test isolation using opa test or its benchmark mode
- **Then:** reported test names, statuses, counts and exit code match the selected fixture
