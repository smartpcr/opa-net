@opanet @ts_03 @rego @compiler
Feature: Compiler
  OpaNet acceptance scenarios for catalog TS-03. Coverage map: docs/test-scenarios/coverage-map.md
  The compiler is OpaNet.Compiler (CompilerPipeline, stages in compile.go order at commit 7c0ba9d), reached by embedders
  through RegoEngineBuilder.Build() and by the CLI through opanet check. Compile errors are RegoCompileException with
  OPA error codes (C-9). Partial evaluation, Wasm, IR and data filters are excluded by D6 and stay scope-gated.

  @CMP-001 @p0 @E2E-P4-01 @E2E-P3-09 @E2E-P3-03 @E2E-P4-16 @in-process @gate @existing
  Scenario: CMP-001 - Compile valid policy
    Given a RegoEngineBuilder with default options and authz.rego added with AddModule
    When Build() and Prepare("data.authz.allow") run
    Then no exception is thrown and EvaluateAsync({"user":{"admin":true}}) returns Allowed = true
    And the pipeline's stage names equal the list transcribed from compile.go at 7c0ba9d, with RewriteNegationV2 at its documented position (E2E-P3-03)

  @CMP-002 @p0 @E2E-P3-04 @E2E-P4-02 @E2E-P3-08 @E2E-P5-07 @PAR-ENG-03 @in-process @gate @existing
  Scenario: CMP-002 - Detect unsafe variables
    Given a builder with the module "package x" and "p if { x > 1 }"
    When Build() is called
    Then RegoCompileException is thrown with exactly one error: code rego_unsafe_var_error, message "var x is unsafe", row 2
    And "p if { { x := 1 } or true; x > 0 }" at V2 raises rego_unsafe_var_error for x (E2E-P3-08)
    And opanet check on the same file exits 1 with rego_unsafe_var_error on stdout (E2E-P5-07)

  @CMP-003 @p0 @E2E-P3-04 @in-process @gate @existing
  Scenario: CMP-003 - Detect recursive rules
    Given the module body "p if q" and "q if p"
    When it is compiled through CompilerPipeline
    Then exactly one error with code rego_recursion_error is raised
    And its message is upstream's recursion message naming p and q

  @CMP-004 @p0 @PAR-LANG-12 @E2E-P3-04 @golden @gate @new
  Scenario Outline: CMP-004 - Detect circular dependencies
    Given the module set <modules> and its opa check --format json golden
    When it is compiled with RegoEngineBuilder.Build() and checked with opanet check --format json
    Then <outcome>

    Examples:
      | modules                                                                     | outcome                                                                           |
      | f(x) := g(x) and g(x) := f(x)                                                | rego_recursion_error list equals the golden; opanet check exits 1                 |
      | package a: p if data.b.q / package b: q if data.a.p (two files)              | rego_recursion_error list equals the golden; opanet check exits 1                 |
      | package a: import data.b as other; p if other.q / package b: q if data.a.p  | rego_recursion_error list equals the golden; opanet check exits 1                 |
      | p := [x \| some x in p]                                                      | rego_recursion_error list equals the golden; opanet check exits 1                 |
      | a.b[x] := 1 if data.p.a.c[x] and a.c[x] := 1 if data.p.a.b[x]                | rego_recursion_error list equals the golden; opanet check exits 1                 |
      | package a: p if data.b.q / package b: q := true                             | builds, and data.a.p evaluates to true                                            |

  @CMP-005 @p0 @PAR-LANG-13 @E2E-P4-10 @PAR-ENG-06 @golden @gate @new
  Scenario Outline: CMP-005 - Detect conflicting rules
    Given "package x" with <rules> and its opa check --format json golden
    When it is compiled through the facade and checked with opanet check --format json
    Then <outcome>

    Examples:
      | rules                                                   | outcome                                                                          |
      | p := 1 and p contains 1                                  | RegoCompileException whose codes, messages, rows and columns equal the golden   |
      | default p := 1 and default p := 2                        | RegoCompileException whose codes, messages, rows and columns equal the golden   |
      | f(a) := a and f(a, b) := a                               | RegoCompileException whose codes, messages, rows and columns equal the golden   |
      | p := 1 in one.rego and p[k] := 1 if k := "a" in two.rego | RegoCompileException whose codes, messages, rows and columns equal the golden   |
      | f(a) := a and f := 1                                     | RegoCompileException whose codes, messages, rows and columns equal the golden   |
      | p := 1 if input.a and p := 2 if input.b                  | compiles; data.x.p with {"a": true, "b": true} throws eval_conflict_error       |

  @CMP-006 @p0 @PAR-LANG-14 @E2E-P3-04 @E2E-P3-02 @E2E-P4-10 @golden @gate @new
  Scenario Outline: CMP-006 - Detect invalid function arguments
    Given "package x" with <rule> and its opa check --format json golden
    When it is compiled with RegoEngineBuilder.Build() and with CompilerPipeline.StopAfter("CheckTypes")
    Then <outcome>

    Examples:
      | rule                              | outcome                                                                                   |
      | p := count(1)                     | rego_type_error; message with have/want lines, row and column equal the golden; same error from StopAfter |
      | p := upper()                      | rego_type_error; message, row and column equal the golden; same error from StopAfter      |
      | p := concat(",", [1, 2])          | rego_type_error; message with have/want lines, row and column equal the golden            |
      | f(a) := a; p := f(1, 2, 3)        | rego_type_error; message, row and column equal the golden                                 |
      | p := count([1], [2], [3])         | rego_type_error; message, row and column equal the golden                                 |
      | p := count([1, 2])                | compiles and data.x.p evaluates to 2                                                       |

  @CMP-007 @p0 @E2E-P3-11 @E2E-P3-12 @E2E-P5-10 @E2E-P4-10 @in-process @gate @existing
  Scenario: CMP-007 - Detect type mismatches
    Given user.schema.json bound to input by a "# METADATA" schemas annotation and the rule "p if input.user.age == \"x\""
    When the module is compiled
    Then a rego_type_error reports the number/string mismatch at the rule's location
    And without the annotation the module compiles
    And "p := count(input.n)" with input {"n":1} throws RegoEvalException with eval_type_error at evaluation time (E2E-P4-10)

  @CMP-008 @p0 @E2E-P3-07 @E2E-P4-16 @E2E-P5-05 @in-process @gate @existing
  Scenario: CMP-008 - Resolve cross-module dependencies
    Given corpus case "functions/basic call", whose four modules in packages test, test.l1.l3, test.l1.l2 and test.omit_result call each other's functions
    When the conformance gate compiles and evaluates it
    Then the case passes
    And negation.rego loaded as a v2 module A and a v1 module B in one compilation gives A the RewriteNegationV2 wrapper and B none (E2E-P3-07)

  @CMP-009 @p0 @E2E-P4-16 @E2E-P2-06 @PAR-ENG-03 @in-process @gate @existing
  Scenario: CMP-009 - Resolve imported packages
    Given the keywordrefs modules that "import data.foo.as as my_if" from "package foo"
    When the conformance gate evaluates "my_if.bar == 42; data.foo.as.bar == 42"
    Then the result is true
    And "import future.keywords.and" at V1 makes "p if input.a and input.b" parse with and as the logical keyword (E2E-P2-06)
    And PAR-ENG-03 later checks the compilecases/imports error texts

  @CMP-010 @p0 @E2E-P3-07 @E2E-P5-12 @E2E-P4-16 @local-fs @gate @existing
  Scenario: CMP-010 - Compile multiple modules
    Given a TempDirFixture with policy/authz.rego and input.json
    When opanet build -b policy/ -o bundle.tar.gz runs, then opanet eval -b bundle.tar.gz -i input.json data.authz.allow --format json
    Then the bundle's .manifest has rego_version 2
    And the eval output equals the output of opanet eval -d policy/ -i input.json data.authz.allow --format json

  @CMP-011 @p0 @PAR-LANG-15 @PAR-ENG-06 @PAR-CLI-08 @golden @gate @new
  Scenario Outline: CMP-011 - Reject conflicting package paths
    Given the modules <modules> and their opa check --format json golden
    When they are compiled through the facade and with opanet check --format json
    Then <outcome>

    Examples:
      | modules                                                   | outcome                                                                     |
      | package a with b := 1, and package a.b with c := 2        | code, message, file, row and column equal the golden; opanet check exits 1  |
      | package a with b.c := 1, and package a.b.c with d := 1    | code, message, file, row and column equal the golden; opanet check exits 1  |
      | package a with b := 1, and package a.x with c := 2        | compiles; data.a evaluates to {"b": 1, "x": {"c": 2}}                       |

  @CMP-012 @p1 @E2E-P3-11 @E2E-P3-12 @E2E-P5-10 @PAR-CLI-01 @PAR-BI-13 @in-process @gate @existing
  Scenario: CMP-012 - Validate input against JSON Schema
    Given policy/age.rego = "package age" + "p if input.user.age == \"x\"" and schema/input.json = user.schema.json
    When opanet check --strict -s schema/ policy/ --format json runs
    Then the exit code is 1 and the JSON lists one rego_type_error at policy/age.rego row 2
    And a schema whose user property is {"$ref": "#/definitions/user"} types input.user.role as string (E2E-P3-12)

  @CMP-013 @p1 @PAR-LANG-02 @PAR-CLI-05 @golden @gate @planned
  Scenario: CMP-013 - Strict compilation mode
    Given a module with an unused import, an unused local assignment, an unused function argument, a shadowed input and a deprecated builtin
    When it is compiled with RegoEngineBuilder.WithStrict(true) and checked with opanet check --strict --format json
    Then both report all five errors with the codes, messages and locations of the opa check --strict golden
    And without strict mode only the errors that v1 always enforces are reported

  @CMP-014 @p1 @E2E-P3-13 @E2E-P3-14 @PAR-BI-05 @in-process @gate @existing
  Scenario: CMP-014 - Rule indexing
    Given "allow if input.method == \"GET\" or input.method == \"HEAD\"" and "allow if input.method == \"POST\"" at V2
    When the rule index is queried with input.method = "HEAD"
    Then only the first rule is a candidate (E2E-P3-13)
    And with 100 rules guarded by distinct methods, input.method = "GET" yields exactly one candidate (E2E-P3-14)
    And PAR-BI-05 later requires startswith and glob.match guards to narrow to 1 candidate of 100

  @CMP-015 @p1 @PAR-LANG-16 @E2E-P4-16 @PAR-ENG-06 @in-process @gate @new
  Scenario: CMP-015 - Comprehension indexing
    Given "p contains [k, ys] if { some k in input.keys; ys := [x | some x in data.items; x.k == k] }" in package ci, plus a variant without the x.k == k closure and a variant generating x with walk
    When the module is compiled and CompilerPipeline.ComprehensionIndices is read
    Then exactly one ComprehensionIndex exists, for the first comprehension, keyed on the rewritten local of k
    And the closure-free and walk variants have no index
    And data.ci.p with input {"keys": ["a", "b", "a"]} and 1,000 items equals the result of the same logic written through a function items_for(k)

  @CMP-016 @p0 @PAR-LANG-08 @golden @gate @planned @scope-gated
  Scenario: CMP-016 - Partial evaluation
    Given the partial-eval goldens of opa eval -p -u input --format json for a fixed policy set
    When OpaNet partially evaluates the same queries with the same unknowns (after PD-3 lifts partial evaluation)
    Then the residual queries and support modules equal the goldens after normalising generated variable names

  @CMP-017 @p0 @PAR-LANG-08 @PAR-CLI-22 @golden @gate @planned @scope-gated
  Scenario: CMP-017 - Unknown input handling
    Given the partial-eval policy set of PAR-LANG-08
    When opanet eval -p -u input runs with valid unknowns and with illegal -u arguments
    Then the residuals equal the goldens, and illegal unknowns are usage errors with OPA's text

  @CMP-018 @p0 @PAR-LANG-08 @PAR-CLI-22 @golden @gate @planned @scope-gated
  Scenario: CMP-018 - Residual policy generation
    Given the partial-eval policy set of PAR-LANG-08
    When opanet eval -p -u input --format pretty and --format source run
    Then the residual queries and support modules equal the opa goldens

  @CMP-019 @p1 @PAR-CMP-06 @PAR-CLI-23 @local-fs @gate @scope-gated
  Scenario: CMP-019 - Dead-code elimination and optimization
    Given a policy with entrypoint x/allow, an unreferenced rule unused with a helper, and a constant limit := 10 used by allow
    When opanet build -O 1 -e x/allow, -O 2 -e x/allow and --prune-unused run in a TempDirFixture
    Then the optimised module files and manifest equal the opa build goldens: unused and its helper are removed and limit is folded into allow
    And each optimised bundle gives the same decision as the unoptimised one for the four fixture inputs

  @CMP-020 @p1 @E2E-P3-02 @E2E-P3-01 @E2E-P4-03 @E2E-P5-07 @PAR-BND-07 @PAR-CLI-05 @in-process @gate @existing
  Scenario: CMP-020 - Capability-constrained compilation
    Given the default supported capabilities and the rule h := crypto.sha256("x")
    When it is compiled
    Then a rego_type_error with upstream's undefined-function message for crypto.sha256 is raised and no RegoConfigurationException is thrown
    And WithCapabilities(Capabilities.Opa_1_23_0) makes Build() throw opanet_missing_builtins listing crypto.sha256 but not count (E2E-P4-03)
    And PAR-BND-07 later rejects template strings and future keywords missing from a capabilities file with OPA's error text

  @CMP-021 @p0 @PAR-CMP-05 @PAR-CLI-23 @process @ci-only @planned @scope-gated
  Scenario: CMP-021 - Compile policy to WebAssembly
    Given a Wasm build of the corpus policies (only if PD-3 lifts Wasm; PD-4 recommends never lifting)
    When they are evaluated through the Wasm target
    Then results equal the corpus expectations

  @CMP-022 @p1 @PAR-CMP-04 @PAR-CLI-23 @golden @gate @planned @scope-gated
  Scenario: CMP-022 - Compile policy to intermediate representation
    Given the corpus and the plan goldens of opa build -t plan
    When OpaNet plans each case (only if PD-3 lifts IR)
    Then the plan JSON equals the golden and round-trips through the protobuf form

  @CMP-023 @p1 @PAR-CMP-02 @PAR-CMP-03 @container @ci-only @planned @scope-gated
  Scenario: CMP-023 - Data filtering compilation
    Given PostgreSQL, MySQL, SQL Server and Solr containers seeded with the upstream fixtures
    When POST /v1/compile/filters/include is sent for each SQL dialect, UCAST and Lucene
    Then each generated filter returns exactly the expected rows or documents, with quoted identifiers and MySQL rejecting affix functions

  @CMP-024 @p0 @PAR-LANG-17 @PAR-CLI-23 @PAR-BI-05 @in-process @gate @new
  Scenario: CMP-024 - Evaluation equivalence before and after optimization
    Given the runnable corpus directories indexing, disjunction, comprehensions, logic_operators, virtualdocs, elsekeyword and completedoc, and the differential set
    When every case is evaluated with default EvalOptions and again with rule indexing, comprehension indexing and early exit disabled
    Then both runs give equal result sets or the same error code for every case
    And the default run's Index trace events report fewer candidates than rules for the indexing directory
    And opanet eval --disable-indexing --disable-early-exit prints the same JSON as opanet eval for authz.rego
