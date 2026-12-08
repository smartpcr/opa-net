@opa @ts_15
Feature: WebAssembly
  Verify the documented behavior and configured acceptance contract.

  @WASM-001 @p0
  Scenario: WASM-001 - Compile Rego policy to Wasm
    Given a compiled fixture policy with native evaluation as reference
    When exercise Compile Rego policy to Wasm on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-002 @p0
  Scenario: WASM-002 - Load compiled module
    Given a compiled fixture policy with native evaluation as reference
    When exercise Load compiled module on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-003 @p0
  Scenario: WASM-003 - Initialize Wasm runtime
    Given a compiled fixture policy with native evaluation as reference
    When exercise Initialize Wasm runtime on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-004 @p0
  Scenario: WASM-004 - Evaluate boolean decision
    Given a compiled fixture policy with native evaluation as reference
    When exercise Evaluate boolean decision on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-005 @p0
  Scenario: WASM-005 - Evaluate structured decision
    Given a compiled fixture policy with native evaluation as reference
    When exercise Evaluate structured decision on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-006 @p0
  Scenario: WASM-006 - Evaluate undefined decision
    Given a compiled fixture policy with native evaluation as reference
    When exercise Evaluate undefined decision on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-007 @p0
  Scenario: WASM-007 - Load input and data documents
    Given a compiled fixture policy with native evaluation as reference
    When exercise Load input and data documents on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-008 @p0
  Scenario: WASM-008 - Update data in running Wasm instance
    Given a compiled fixture policy with native evaluation as reference
    When exercise Update data in running Wasm instance on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-009 @p0
  Scenario: WASM-009 - Execute supported built-in functions
    Given a compiled fixture policy with native evaluation as reference
    When exercise Execute supported built-in functions on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-010 @p0
  Scenario: WASM-010 - Execute host-provided built-in functions
    Given a compiled fixture policy with native evaluation as reference
    When exercise Execute host-provided built-in functions on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-011 @p0
  Scenario: WASM-011 - Handle unsupported built-in functions
    Given a compiled fixture policy with native evaluation as reference
    When exercise Handle unsupported built-in functions on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-012 @p0
  Scenario: WASM-012 - Evaluate multiple entry points
    Given a compiled fixture policy with native evaluation as reference
    When exercise Evaluate multiple entry points on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-013 @p0
  Scenario: WASM-013 - Compare Wasm and native evaluation results
    Given a compiled fixture policy with native evaluation as reference
    When exercise Compare Wasm and native evaluation results on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-014 @p0
  Scenario: WASM-014 - Handle invalid Wasm module
    Given a compiled fixture policy with native evaluation as reference
    When exercise Handle invalid Wasm module on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-015 @p0
  Scenario: WASM-015 - Handle Wasm ABI incompatibility
    Given a compiled fixture policy with native evaluation as reference
    When exercise Handle Wasm ABI incompatibility on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-016 @p1
  Scenario: WASM-016 - Handle runtime memory exhaustion
    Given a compiled fixture policy with native evaluation as reference
    When exercise Handle runtime memory exhaustion on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-017 @p0
  Scenario: WASM-017 - Concurrent Wasm instances
    Given a compiled fixture policy with native evaluation as reference
    When exercise Concurrent Wasm instances on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-018 @p0
  Scenario: WASM-018 - Wasm instance isolation
    Given a compiled fixture policy with native evaluation as reference
    When exercise Wasm instance isolation on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-019 @p1
  Scenario: WASM-019 - Wasm memory lifecycle
    Given a compiled fixture policy with native evaluation as reference
    When exercise Wasm memory lifecycle on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-020 @p1
  Scenario: WASM-020 - Wasm evaluation performance
    Given a compiled fixture policy with native evaluation as reference
    When exercise Wasm evaluation performance on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-021 @p1
  Scenario: WASM-021 - JavaScript host integration
    Given a compiled fixture policy with native evaluation as reference
    When exercise JavaScript host integration on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

  @WASM-022 @p1
  Scenario: WASM-022 - Go host integration
    Given a compiled fixture policy with native evaluation as reference
    When exercise Go host integration on the selected Wasm host
    Then supported evaluations match native decisions; unsupported operations fail with a controlled error

