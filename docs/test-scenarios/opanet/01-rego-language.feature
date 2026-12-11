@opanet @ts_01 @rego @language
Feature: Rego language
  OpaNet acceptance scenarios for catalog TS-01. Coverage map: docs/test-scenarios/coverage-map.md
  Corpus-backed scenarios run the vendored OPA 1.23.0 cases through FacadeConformanceTarget on the gate
  (E2E-P4-16: zero unclassified failures); PAR-ENG-01 later requires every case to pass with the full profile.
  Modules without "import rego.v2" are evaluated at the V1 baseline, as upstream.

  @REGO-001 @p0 @E2E-P4-16 @E2E-P1-12 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-001 - Boolean values and expressions
    Given the conformance gate with the default supported profile
    When the runnable corpus directories "eqexpr", "evaltermexpr" and "comparisonexpr" run
    Then every case passes, including cases whose expected result is false and cases whose expected result is undefined ([])
    And RegoValue.CompareTo orders false before true (E2E-P1-12)

  @REGO-002 @p0 @E2E-P4-16 @E2E-P1-13 @E2E-P4-18 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-002 - Integer and floating-point values
    Given corpus case "arithmetic/bignum exact (>64-bit integers through plus, minus, multiply)"
    When the conformance gate evaluates it
    Then sprintf("%v", [1 + 2.5]) yields "3.5" and sprintf("%v", [1.5 + 2.5]) yields "4"
    And the differential policy numbers.rego equals its opa eval golden for 123456789012345678901234567890 + 1 and 1e400

  @REGO-003 @p0 @E2E-P4-16 @E2E-P1-13 @E2E-P4-14 @E2E-P4-18 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-003 - String and Unicode values
    Given corpus directories "strings" and "aggregates" and the differential policy strings.rego
    When they are evaluated through the facade
    Then substring("aåäö", 2, -1) is "äö" and count("日本語") is 3, as the corpus expects
    And the differential output for "héllo 😀 wörld" equals the opa eval golden byte for byte

  @REGO-004 @p0 @E2E-P4-16 @E2E-P1-12 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-004 - Null values
    Given corpus directories "completedoc", "virtualdocs" and "undos"
    When the conformance gate runs them
    Then rules whose value is null return null in the result set
    And "completedoc/undefined" (p := null if false) returns no result, so null and undefined stay distinct

  @REGO-005 @p0 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-005 - Array declaration and manipulation
    Given corpus cases "compositereferences/array" and "indirectreferences/array"
    When the conformance gate runs them
    Then "indirectreferences/array" (p contains x if [1, 2, 3][x]) returns the set {0, 1, 2}
    And every "compositereferences" and "nestedreferences" case passes

  @REGO-006 @p0 @E2E-P4-16 @E2E-P4-14 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-006 - Object declaration and manipulation
    Given corpus directories "compositereferences", "objectget" and "objectunion"
    When the conformance gate runs them
    Then every case passes
    And object.union({"a":1}, {"a":2,"b":3}) evaluates to {"a":2,"b":3} (E2E-P4-14)

  @REGO-007 @p0 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-007 - Set declaration and manipulation
    Given corpus directories "sets", "union", "intersection" and "aggregates"
    When the conformance gate runs them
    Then "sets/set_diff" ({1, 2, 3, 4} - {1, 3}) returns {2, 4}
    And every set literal deduplicates its members, as the aggregates count cases expect

  @REGO-008 @p0 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-008 - Nested data structures
    Given corpus case "nestedreferences/ground ref" with data a = [1, 2, 3, 4] and h[0][0] = 1
    When the conformance gate evaluates data.generated.p
    Then data.a[data.h[0][0]] = 2 holds and p is true
    And every "compositebasedereference" and "dataderef" case passes

  @REGO-009 @p0 @E2E-P4-16 @PAR-ENG-01 @PAR-ENG-03 @in-process @gate @existing
  Scenario: REGO-009 - Variable assignment using :=
    Given corpus directories "assignments" and "logic_operators"
    When the conformance gate runs them
    Then every case passes
    And PAR-ENG-03 later rejects an unsafe := right-hand side as OPA 1.19+ does

  @REGO-010 @p0 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-010 - Unification using =
    Given corpus directories "eqexpr" and "inputvalues"
    When the conformance gate runs them
    Then every case passes, including "inputvalues/loopback" which unifies {"bar": [x], "foo": a} with {"bar": [b], "foo": x}

  @REGO-011 @p0 @E2E-P4-16 @E2E-P1-13 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-011 - Equality using ==
    Given corpus directory "comparisonexpr" including "test-comparisonexpr-decimals" and "test-comparisonexpr-type-order"
    When the conformance gate runs it
    Then every case passes
    And the values 1.0 and 1 are equal with the same hash (E2E-P1-13)

  @REGO-012 @p0 @PAR-LANG-09 @E2E-P4-16 @E2E-P4-18 @PAR-ENG-01 @golden @gate @new
  Scenario: REGO-012 - Arithmetic expressions
    Given the differential policy lang_precedence.rego with a := 2 + 3 * 4, b := (2 + 3) * 4, c := 10 - 4 - 3, d := 7 % 3 * 2 and e := 2 * 3 > 5
    When data.diff.prec is evaluated through the facade and serialised in the opa eval --format json shape
    Then the value is {"a": 14, "b": 20, "c": 3, "d": 2, "e": true}
    And the output equals the committed opa 1.23.0 golden byte for byte

  @REGO-013 @p0 @E2E-P4-16 @E2E-P1-12 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-013 - Comparison operators
    Given corpus cases "comparisonexpr/0608" to "comparisonexpr/0620"
    When the conformance gate runs them
    Then every case passes
    And comparisons across kinds follow null < false < true < 0 < "a" < [] < {} < set() (E2E-P1-12)

  @REGO-014 @p0 @E2E-P4-08 @E2E-P4-09 @E2E-P2-04 @E2E-P4-07 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-014 - Logical AND and OR semantics
    Given corpus directories "disjunction" (OR by several rule definitions) and "logic_operators" (v2 infix and/or)
    When the conformance gate runs them
    Then every case passes
    And "p if true or t.count()" at V2 returns true with t.count invoked 0 times (E2E-P4-08)
    And "s contains 1 if input.a or input.b" returns {1} with exactly one Exit trace event for the body (E2E-P4-09)

  @REGO-015 @p0 @E2E-P4-06 @E2E-P3-07 @E2E-P5-08 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-015 - Negation using not
    Given negation.rego built once with WithRegoVersion(V2) and once with WithRegoVersion(V1)
    When data.neg.deny is evaluated with input {"user":{}}
    Then V2 returns true and V1 returns undefined
    And every case in corpus directory "negation" passes, including "test-not-body-rego-v2"

  @REGO-016 @p0 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-016 - Membership using in
    Given corpus cases "keywordrefs/test-keyword-in", "indexing/membership-var-member" and the aggregates membership cases
    When the conformance gate runs them
    Then every case passes, with "x in xs" lowered to internal.member_2 and "k, v in xs" to internal.member_3

  @REGO-017 @p0 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-017 - Iteration using some
    Given corpus cases that use "some x in" in "comparisonexpr", "logic_operators/iteration", "refheads" and "indexing"
    When the conformance gate runs them
    Then every case passes with the bindings the YAML expects (sort_bindings honoured, E2E-P1-10)

  @REGO-018 @p0 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-018 - Universal quantification using every
    Given corpus directory "every" (35 cases)
    When the conformance gate runs it
    Then "every/example, fail" with an image "bitcoin-miner" returns no result
    And the empty-domain cases (array, set, object) return true and the undefined-domain case returns no result

  @REGO-019 @p0 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-019 - Default rules
    Given corpus case "defaultkeyword/undefined" with p := 1 if false, default p := 0 and p := 2 if false
    When data.generated.p is evaluated
    Then the result is 0
    And every case of "defaultkeyword/test-default-functions" passes

  @REGO-020 @p0 @E2E-P4-16 @E2E-P4-01 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-020 - Complete rules
    Given authz.rego added with RegoEngineBuilder.AddModule and input {"user":{"admin":true}}
    When data.authz.allow is prepared and evaluated
    Then ResultSet.Allowed is true
    And every case of corpus directory "completedoc" passes

  @REGO-021 @p0 @E2E-P4-16 @E2E-P4-09 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-021 - Partial set rules
    Given corpus case "partialsetdoc/array values" with p contains x if data.a[i] = x and data a = ["1", "2", "3", "4"]
    When data.generated.p is evaluated
    Then the result is the set {"1", "2", "3", "4"}
    And every "containskeyword" case passes

  @REGO-022 @p0 @E2E-P4-16 @PAR-ENG-01 @PAR-ENG-06 @in-process @gate @existing
  Scenario: REGO-022 - Partial object rules
    Given corpus case "partialobjectdoc/identity" with p[k] := v if data.b[k] = v
    When data.generated.p is evaluated with b = {"v1": "hello", "v2": "goodbye"}
    Then the result is {"v1": "hello", "v2": "goodbye"}
    And the two excluded ref-head conflict cases (4.6-FU-3, 4.6-FU-4) stay owned by PAR-ENG-06

  @REGO-023 @p0 @E2E-P4-16 @E2E-P3-14 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-023 - Multiple rule definitions
    Given 100 rules "allow if input.method == <M_i>" with distinct methods
    When the rule index is queried with input.method = "GET"
    Then exactly one candidate rule is returned (E2E-P3-14)
    And every incremental-definition case in "disjunction" and "partialsetdoc" returns the union of all definitions

  @REGO-024 @p0 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-024 - Rule evaluation using else
    Given corpus directory "elsekeyword" and "logic_operators/default_and_else"
    When the conformance gate runs them
    Then "elsekeyword/no-op" (no_op if true else := false) returns true
    And every other else-chain case returns only its first matching branch

  @REGO-025 @p0 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-025 - User-defined functions
    Given corpus directory "functions" (25 files, including default functions and nested packages)
    When the conformance gate runs it
    Then every case passes

  @REGO-026 @p0 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-026 - Function arguments and return values
    Given corpus case "functions/basic call" calling data.test.foo("how do you do?", y) in output-argument form
    When the conformance gate runs it with "functionerrors"
    Then the case passes with the return value bound to the output argument y
    And "functionerrors/function output conflict single" fails with eval_conflict_error "function data.test1.p produced conflicting values for the same inputs"

  @REGO-027 @p0 @E2E-P4-16 @PAR-ENG-01 @PAR-ENG-06 @in-process @gate @existing
  Scenario: REGO-027 - Array comprehension
    Given corpus cases "comprehensions/array closure" and "test-comprehensions-0782"
    When the conformance gate runs them
    Then both pass
    And the one excluded comprehension case (4.6-FU-5) stays owned by PAR-ENG-06

  @REGO-028 @p0 @PAR-LANG-09 @E2E-P4-16 @PAR-ENG-01 @golden @gate @new
  Scenario: REGO-028 - Object comprehension
    Given the differential policy lang_objkeys.rego with o := {x: x * 2 | some x in [1, 2]}
    When data.diff.objkeys.o is evaluated and serialised in the opa eval --format json shape
    Then the output value is {"1": 2, "2": 4}, with number keys written as JSON strings
    And it equals the committed opa 1.23.0 golden byte for byte

  @REGO-029 @p0 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-029 - Set comprehension
    Given corpus cases "comprehensions/set closure" and "test-comprehensions-0798" ({z | z = data.a[_]})
    When the conformance gate runs them
    Then both pass, and duplicate members appear once in the resulting set

  @REGO-030 @p1 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-030 - Nested comprehensions
    Given corpus cases "test-comprehensions-0782", "0787", "0790", "0795", "0796" and "0803" that nest array, set and object comprehensions
    When the conformance gate runs them
    Then every case passes

  @REGO-031 @p0 @E2E-P4-01 @E2E-P4-16 @E2E-P2-10 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-031 - Package declaration
    Given authz.rego declaring "package authz"
    When data.authz.allow is prepared through RegoEngineBuilder
    Then the rule resolves at data.authz.allow (E2E-P4-01)
    And the AST JSON of every corpus package declaration equals opa parse --format json (E2E-P2-10)

  @REGO-032 @p0 @E2E-P4-16 @PAR-ENG-01 @PAR-ENG-03 @in-process @gate @existing
  Scenario: REGO-032 - Cross-package imports
    Given the keywordrefs modules "package foo.as" (bar := 42) and "package foo" importing data.foo.as
    When the conformance gate evaluates the importing rule
    Then the imported rule resolves and the result is true
    And PAR-ENG-03 later checks the compilecases/imports error texts

  @REGO-033 @p1 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-033 - Import aliases
    Given corpus case "keywordrefs/as keyword in package, import alias" with "import data.foo.as as my_if"
    When the conformance gate evaluates p if { my_if.bar == 42; data.foo.as.bar == 42 }
    Then the result is true, so the alias and the full path name the same document

  @REGO-034 @p0 @E2E-P4-01 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-034 - Input document references
    Given authz.rego and input {"user":{"locked":true}}
    When data.authz.allow is evaluated
    Then the result is undefined (E2E-P4-01)
    And every "inputvalues" corpus case passes

  @REGO-035 @p0 @E2E-P4-16 @PAR-ENG-01 @PAR-ENG-06 @in-process @gate @existing
  Scenario: REGO-035 - Base and virtual data references
    Given corpus directories "virtualdocs" (76 files) and "baseandvirtualdocs"
    When the conformance gate runs them
    Then every case passes except the two excluded with 4.6-FU-1 and 4.6-FU-2
    And PAR-ENG-06 later requires those two to pass and exclusions.json to be empty

  @REGO-036 @p0 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-036 - Dynamic references
    Given corpus directories "varreferences", "indirectreferences", "nestedreferences" and "topdowndynamicdispatch"
    When the conformance gate runs them
    Then every case passes, including refs whose key is computed from another ref

  @REGO-037 @p0 @E2E-P4-01 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-037 - Undefined values
    Given authz.rego and input {"user":{"admin":false,"suspended":true}}
    When data.authz.allow is evaluated
    Then ResultSet.IsUndefined is true and ResultSet.Allowed is false
    And corpus cases that expect [] (for example "completedoc/undefined") return no result rather than null or false

  @REGO-038 @p0 @PAR-LANG-09 @E2E-P3-08 @E2E-P3-09 @E2E-P4-16 @golden @gate @new
  Scenario: REGO-038 - Variable scoping and shadowing
    Given the differential policy lang_scope.rego with x := 1, ys := [x | some x in [2, 3]] and zs := [y | some y in [1]; y == x]
    When data.diff.scope is evaluated through the facade
    Then the value is {"x": 1, "ys": [2, 3], "zs": [1]}
    And the output equals the committed opa 1.23.0 golden byte for byte

  @REGO-039 @p0 @E2E-P4-16 @PAR-ENG-01 @in-process @gate @existing
  Scenario: REGO-039 - Data and function replacement using with
    Given corpus directory "withkeyword" (45 files)
    When the conformance gate runs it
    Then every runnable case passes, including "withkeyword/builtin: direct call, arity 1" and the function-mock cases
    And the 21 cases (in 4 files) calling a missing builtin are classified unsupported_builtin, not failed

  @REGO-040 @p1 @PAR-LANG-03 @PAR-LANG-04 @E2E-P3-11 @in-process @gate @planned
  Scenario: REGO-040 - Rule metadata and annotations
    Given the full profile and the annotated corpus modules "regometadatarule" and "regometadatachain"
    When both corpus directories run, and a rule "deny" with package labels {team: a} and rule labels {severity: high} is compiled
    Then rego.metadata.rule() and rego.metadata.chain() return upstream's annotation objects and scope chain (PAR-LANG-03)
    And the merged labels for deny are {team: a, severity: high} (PAR-LANG-04)
