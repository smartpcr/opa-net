@opa @ts_01
Feature: Rego language
  Verify the documented behavior and configured acceptance contract.

  @REGO-001 @p0
  Scenario: REGO-001 - Boolean values and expressions
    Given a Rego fixture containing true; false
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is true and false remain distinct

  @REGO-002 @p0
  Scenario: REGO-002 - Integer and floating-point values
    Given a Rego fixture containing 1 + 2.5
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is 3.5

  @REGO-003 @p0
  Scenario: REGO-003 - String and Unicode values
    Given a Rego fixture containing "雪"
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is the original Unicode string

  @REGO-004 @p0
  Scenario: REGO-004 - Null values
    Given a Rego fixture containing null
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is JSON null, not undefined

  @REGO-005 @p0
  Scenario: REGO-005 - Array declaration and manipulation
    Given a Rego fixture containing [1,2][1]
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is 2

  @REGO-006 @p0
  Scenario: REGO-006 - Object declaration and manipulation
    Given a Rego fixture containing {"a":1}.a
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is 1

  @REGO-007 @p0
  Scenario: REGO-007 - Set declaration and manipulation
    Given a Rego fixture containing count({1,1,2})
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is 2

  @REGO-008 @p0
  Scenario: REGO-008 - Nested data structures
    Given a Rego fixture containing {"a":[{"b":2}]}.a[0].b
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is 2

  @REGO-009 @p0
  Scenario: REGO-009 - Variable assignment using :=
    Given a Rego fixture containing x := 3; x
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is 3

  @REGO-010 @p0
  Scenario: REGO-010 - Unification using =
    Given a Rego fixture containing x = 3; x
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is 3

  @REGO-011 @p0
  Scenario: REGO-011 - Equality using ==
    Given a Rego fixture containing 3 == 3
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is true

  @REGO-012 @p0
  Scenario: REGO-012 - Arithmetic expressions
    Given a Rego fixture containing 2 + 3 * 4
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is 14

  @REGO-013 @p0
  Scenario: REGO-013 - Comparison operators
    Given a Rego fixture containing 2 < 3
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is true

  @REGO-014 @p0
  Scenario: REGO-014 - Logical AND and OR semantics
    Given a Rego fixture containing true AND false; separate rule bodies for OR
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is AND is false and OR is true

  @REGO-015 @p0
  Scenario: REGO-015 - Negation using not
    Given a Rego fixture containing not false
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is true

  @REGO-016 @p0
  Scenario: REGO-016 - Membership using in
    Given a Rego fixture containing 2 in [1,2]
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is true

  @REGO-017 @p0
  Scenario: REGO-017 - Iteration using some
    Given a Rego fixture containing some x in [1,2]; x == 2
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is x is 2

  @REGO-018 @p0
  Scenario: REGO-018 - Universal quantification using every
    Given a Rego fixture containing every x in [2,4] { x % 2 == 0 }
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is true

  @REGO-019 @p0
  Scenario: REGO-019 - Default rules
    Given a Rego fixture containing default allow := false
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is false when no rule matches

  @REGO-020 @p0
  Scenario: REGO-020 - Complete rules
    Given a Rego fixture containing allow := true
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is true

  @REGO-021 @p0
  Scenario: REGO-021 - Partial set rules
    Given a Rego fixture containing p contains 1
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is set containing 1

  @REGO-022 @p0
  Scenario: REGO-022 - Partial object rules
    Given a Rego fixture containing p["a"] := 1
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is object {"a":1}

  @REGO-023 @p0
  Scenario: REGO-023 - Multiple rule definitions
    Given a Rego fixture containing two p contains rules for 1 and 2
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is set containing 1 and 2

  @REGO-024 @p0
  Scenario: REGO-024 - Rule evaluation using else
    Given a Rego fixture containing first matching else branch
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is only the first matching branch result

  @REGO-025 @p0
  Scenario: REGO-025 - User-defined functions
    Given a Rego fixture containing f(x) := x + 1
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is f(2) returns 3

  @REGO-026 @p0
  Scenario: REGO-026 - Function arguments and return values
    Given a Rego fixture containing f(2)
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is 3

  @REGO-027 @p0
  Scenario: REGO-027 - Array comprehension
    Given a Rego fixture containing [x | some x in [1,2]]
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is [1,2]

  @REGO-028 @p0
  Scenario: REGO-028 - Object comprehension
    Given a Rego fixture containing {x: x*2 | some x in [1,2]}
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is {"1":2,"2":4} using string keys in JSON serialization

  @REGO-029 @p0
  Scenario: REGO-029 - Set comprehension
    Given a Rego fixture containing {x | some x in [1,1,2]}
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is set containing 1 and 2

  @REGO-030 @p1
  Scenario: REGO-030 - Nested comprehensions
    Given a Rego fixture containing nested comprehension over [[1],[2]]
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is the expected nested collection

  @REGO-031 @p0
  Scenario: REGO-031 - Package declaration
    Given a Rego fixture containing package example
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is the rule is accessible at data.example

  @REGO-032 @p0
  Scenario: REGO-032 - Cross-package imports
    Given a Rego fixture containing import data.other
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is the imported rule resolves

  @REGO-033 @p1
  Scenario: REGO-033 - Import aliases
    Given a Rego fixture containing import data.other as o
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is the alias resolves to the imported document

  @REGO-034 @p0
  Scenario: REGO-034 - Input document references
    Given a Rego fixture containing input.user
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is the supplied user value

  @REGO-035 @p0
  Scenario: REGO-035 - Base and virtual data references
    Given a Rego fixture containing data.users and data.example.allow
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is both base and virtual documents resolve

  @REGO-036 @p0
  Scenario: REGO-036 - Dynamic references
    Given a Rego fixture containing data.users[input.id]
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is the selected user

  @REGO-037 @p0
  Scenario: REGO-037 - Undefined values
    Given a Rego fixture containing input.missing
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is undefined, not null or false

  @REGO-038 @p0
  Scenario: REGO-038 - Variable scoping and shadowing
    Given a Rego fixture containing local x in nested comprehension
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is the outer binding is unchanged

  @REGO-039 @p0
  Scenario: REGO-039 - Data and function replacement using with
    Given a Rego fixture containing input.user with input.user as "alice"
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is alice only within the overridden expression

  @REGO-040 @p1
  Scenario: REGO-040 - Rule metadata and annotations
    Given a Rego fixture containing METADATA annotation with title
    When evaluate the fixture using the selected Rego runtime
    Then the observed result is the annotation is available through metadata inspection

