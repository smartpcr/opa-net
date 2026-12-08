# TS-01 — Rego language

**BDD:** [Feature file](../features/01-rego-language.feature)  
**Scenario count:** 40

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| REGO-001 | P0 | Boolean values and expressions |
| REGO-002 | P0 | Integer and floating-point values |
| REGO-003 | P0 | String and Unicode values |
| REGO-004 | P0 | Null values |
| REGO-005 | P0 | Array declaration and manipulation |
| REGO-006 | P0 | Object declaration and manipulation |
| REGO-007 | P0 | Set declaration and manipulation |
| REGO-008 | P0 | Nested data structures |
| REGO-009 | P0 | Variable assignment using := |
| REGO-010 | P0 | Unification using = |
| REGO-011 | P0 | Equality using == |
| REGO-012 | P0 | Arithmetic expressions |
| REGO-013 | P0 | Comparison operators |
| REGO-014 | P0 | Logical AND and OR semantics |
| REGO-015 | P0 | Negation using not |
| REGO-016 | P0 | Membership using in |
| REGO-017 | P0 | Iteration using some |
| REGO-018 | P0 | Universal quantification using every |
| REGO-019 | P0 | Default rules |
| REGO-020 | P0 | Complete rules |
| REGO-021 | P0 | Partial set rules |
| REGO-022 | P0 | Partial object rules |
| REGO-023 | P0 | Multiple rule definitions |
| REGO-024 | P0 | Rule evaluation using else |
| REGO-025 | P0 | User-defined functions |
| REGO-026 | P0 | Function arguments and return values |
| REGO-027 | P0 | Array comprehension |
| REGO-028 | P0 | Object comprehension |
| REGO-029 | P0 | Set comprehension |
| REGO-030 | P1 | Nested comprehensions |
| REGO-031 | P0 | Package declaration |
| REGO-032 | P0 | Cross-package imports |
| REGO-033 | P1 | Import aliases |
| REGO-034 | P0 | Input document references |
| REGO-035 | P0 | Base and virtual data references |
| REGO-036 | P0 | Dynamic references |
| REGO-037 | P0 | Undefined values |
| REGO-038 | P0 | Variable scoping and shadowing |
| REGO-039 | P0 | Data and function replacement using with |
| REGO-040 | P1 | Rule metadata and annotations |

### REGO-001 — Boolean values and expressions
- **Given:** a Rego fixture containing true; false
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is true and false remain distinct

### REGO-002 — Integer and floating-point values
- **Given:** a Rego fixture containing 1 + 2.5
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is 3.5

### REGO-003 — String and Unicode values
- **Given:** a Rego fixture containing "雪"
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is the original Unicode string

### REGO-004 — Null values
- **Given:** a Rego fixture containing null
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is JSON null, not undefined

### REGO-005 — Array declaration and manipulation
- **Given:** a Rego fixture containing [1,2][1]
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is 2

### REGO-006 — Object declaration and manipulation
- **Given:** a Rego fixture containing {"a":1}.a
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is 1

### REGO-007 — Set declaration and manipulation
- **Given:** a Rego fixture containing count({1,1,2})
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is 2

### REGO-008 — Nested data structures
- **Given:** a Rego fixture containing {"a":[{"b":2}]}.a[0].b
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is 2

### REGO-009 — Variable assignment using :=
- **Given:** a Rego fixture containing x := 3; x
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is 3

### REGO-010 — Unification using =
- **Given:** a Rego fixture containing x = 3; x
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is 3

### REGO-011 — Equality using ==
- **Given:** a Rego fixture containing 3 == 3
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is true

### REGO-012 — Arithmetic expressions
- **Given:** a Rego fixture containing 2 + 3 * 4
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is 14

### REGO-013 — Comparison operators
- **Given:** a Rego fixture containing 2 < 3
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is true

### REGO-014 — Logical AND and OR semantics
- **Given:** a Rego fixture containing true AND false; separate rule bodies for OR
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is AND is false and OR is true

### REGO-015 — Negation using not
- **Given:** a Rego fixture containing not false
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is true

### REGO-016 — Membership using in
- **Given:** a Rego fixture containing 2 in [1,2]
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is true

### REGO-017 — Iteration using some
- **Given:** a Rego fixture containing some x in [1,2]; x == 2
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is x is 2

### REGO-018 — Universal quantification using every
- **Given:** a Rego fixture containing every x in [2,4] { x % 2 == 0 }
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is true

### REGO-019 — Default rules
- **Given:** a Rego fixture containing default allow := false
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is false when no rule matches

### REGO-020 — Complete rules
- **Given:** a Rego fixture containing allow := true
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is true

### REGO-021 — Partial set rules
- **Given:** a Rego fixture containing p contains 1
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is set containing 1

### REGO-022 — Partial object rules
- **Given:** a Rego fixture containing p["a"] := 1
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is object {"a":1}

### REGO-023 — Multiple rule definitions
- **Given:** a Rego fixture containing two p contains rules for 1 and 2
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is set containing 1 and 2

### REGO-024 — Rule evaluation using else
- **Given:** a Rego fixture containing first matching else branch
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is only the first matching branch result

### REGO-025 — User-defined functions
- **Given:** a Rego fixture containing f(x) := x + 1
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is f(2) returns 3

### REGO-026 — Function arguments and return values
- **Given:** a Rego fixture containing f(2)
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is 3

### REGO-027 — Array comprehension
- **Given:** a Rego fixture containing [x | some x in [1,2]]
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is [1,2]

### REGO-028 — Object comprehension
- **Given:** a Rego fixture containing {x: x*2 | some x in [1,2]}
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is {"1":2,"2":4} using string keys in JSON serialization

### REGO-029 — Set comprehension
- **Given:** a Rego fixture containing {x | some x in [1,1,2]}
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is set containing 1 and 2

### REGO-030 — Nested comprehensions
- **Given:** a Rego fixture containing nested comprehension over [[1],[2]]
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is the expected nested collection

### REGO-031 — Package declaration
- **Given:** a Rego fixture containing package example
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is the rule is accessible at data.example

### REGO-032 — Cross-package imports
- **Given:** a Rego fixture containing import data.other
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is the imported rule resolves

### REGO-033 — Import aliases
- **Given:** a Rego fixture containing import data.other as o
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is the alias resolves to the imported document

### REGO-034 — Input document references
- **Given:** a Rego fixture containing input.user
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is the supplied user value

### REGO-035 — Base and virtual data references
- **Given:** a Rego fixture containing data.users and data.example.allow
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is both base and virtual documents resolve

### REGO-036 — Dynamic references
- **Given:** a Rego fixture containing data.users[input.id]
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is the selected user

### REGO-037 — Undefined values
- **Given:** a Rego fixture containing input.missing
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is undefined, not null or false

### REGO-038 — Variable scoping and shadowing
- **Given:** a Rego fixture containing local x in nested comprehension
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is the outer binding is unchanged

### REGO-039 — Data and function replacement using with
- **Given:** a Rego fixture containing input.user with input.user as "alice"
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is alice only within the overridden expression

### REGO-040 — Rule metadata and annotations
- **Given:** a Rego fixture containing METADATA annotation with title
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is the annotation is available through metadata inspection
