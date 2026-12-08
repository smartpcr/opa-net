@opa @ts_30
Feature: Fuzz and regression testing
  Verify the documented behavior and configured acceptance contract.

  @FUZ-001 @p1
  Scenario: FUZ-001 - Fuzz Rego parser
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz Rego parser
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-002 @p1
  Scenario: FUZ-002 - Fuzz policy compiler
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz policy compiler
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-003 @p1
  Scenario: FUZ-003 - Fuzz policy evaluator
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz policy evaluator
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-004 @p1
  Scenario: FUZ-004 - Fuzz JSON input
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz JSON input
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-005 @p1
  Scenario: FUZ-005 - Fuzz YAML input
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz YAML input
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-006 @p1
  Scenario: FUZ-006 - Fuzz REST API request bodies
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz REST API request bodies
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-007 @p1
  Scenario: FUZ-007 - Fuzz bundle archive parsing
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz bundle archive parsing
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-008 @p1
  Scenario: FUZ-008 - Fuzz bundle manifest parsing
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz bundle manifest parsing
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-009 @p1
  Scenario: FUZ-009 - Fuzz regular expression functions
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz regular expression functions
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-010 @p1
  Scenario: FUZ-010 - Fuzz JWT parsing
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz JWT parsing
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-011 @p1
  Scenario: FUZ-011 - Fuzz cryptographic functions
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz cryptographic functions
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-012 @p1
  Scenario: FUZ-012 - Fuzz JSON Patch operations
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz JSON Patch operations
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-013 @p1
  Scenario: FUZ-013 - Fuzz schema validation
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz schema validation
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-014 @p1
  Scenario: FUZ-014 - Fuzz Wasm module input
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz Wasm module input
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-015 @p1
  Scenario: FUZ-015 - Fuzz storage paths
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz storage paths
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-016 @p1
  Scenario: FUZ-016 - Fuzz configuration parsing
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Fuzz configuration parsing
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-017 @p1
  Scenario: FUZ-017 - Replay historical crash inputs
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Replay historical crash inputs
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-018 @p1
  Scenario: FUZ-018 - Regression test previously fixed defects
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Regression test previously fixed defects
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-019 @p1
  Scenario: FUZ-019 - Differential testing across OPA versions
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Differential testing across OPA versions
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

  @FUZ-020 @p1
  Scenario: FUZ-020 - Differential testing between native and Wasm execution
    Given a deterministic seed corpus with valid, malformed and boundary inputs for Differential testing between native and Wasm execution
    When run the fuzz or regression harness with a recorded seed and bounded execution budget
    Then there is no unexpected panic, hang or invariant violation and any discovered failure is saved as a reproducible fixture

