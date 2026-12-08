@opa @ts_03
Feature: Compiler
  Verify the documented behavior and configured acceptance contract.

  @CMP-001 @p0
  Scenario: CMP-001 - Compile valid policy
    Given policy modules and dependency fixtures for Compile valid policy
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-002 @p0
  Scenario: CMP-002 - Detect unsafe variables
    Given policy modules and dependency fixtures for Detect unsafe variables
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-003 @p0
  Scenario: CMP-003 - Detect recursive rules
    Given policy modules and dependency fixtures for Detect recursive rules
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-004 @p0
  Scenario: CMP-004 - Detect circular dependencies
    Given policy modules and dependency fixtures for Detect circular dependencies
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-005 @p0
  Scenario: CMP-005 - Detect conflicting rules
    Given policy modules and dependency fixtures for Detect conflicting rules
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-006 @p0
  Scenario: CMP-006 - Detect invalid function arguments
    Given policy modules and dependency fixtures for Detect invalid function arguments
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-007 @p0
  Scenario: CMP-007 - Detect type mismatches
    Given policy modules and dependency fixtures for Detect type mismatches
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-008 @p0
  Scenario: CMP-008 - Resolve cross-module dependencies
    Given policy modules and dependency fixtures for Resolve cross-module dependencies
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-009 @p0
  Scenario: CMP-009 - Resolve imported packages
    Given policy modules and dependency fixtures for Resolve imported packages
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-010 @p0
  Scenario: CMP-010 - Compile multiple modules
    Given policy modules and dependency fixtures for Compile multiple modules
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-011 @p0
  Scenario: CMP-011 - Reject conflicting package paths
    Given policy modules and dependency fixtures for Reject conflicting package paths
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-012 @p1
  Scenario: CMP-012 - Validate input against JSON Schema
    Given policy modules and dependency fixtures for Validate input against JSON Schema
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-013 @p1
  Scenario: CMP-013 - Strict compilation mode
    Given policy modules and dependency fixtures for Strict compilation mode
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-014 @p1
  Scenario: CMP-014 - Rule indexing
    Given policy modules and dependency fixtures for Rule indexing
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-015 @p1
  Scenario: CMP-015 - Comprehension indexing
    Given policy modules and dependency fixtures for Comprehension indexing
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-016 @p0
  Scenario: CMP-016 - Partial evaluation
    Given policy modules and dependency fixtures for Partial evaluation
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-017 @p0
  Scenario: CMP-017 - Unknown input handling
    Given policy modules and dependency fixtures for Unknown input handling
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-018 @p0
  Scenario: CMP-018 - Residual policy generation
    Given policy modules and dependency fixtures for Residual policy generation
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-019 @p1
  Scenario: CMP-019 - Dead-code elimination and optimization
    Given policy modules and dependency fixtures for Dead-code elimination and optimization
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-020 @p1
  Scenario: CMP-020 - Capability-constrained compilation
    Given policy modules and dependency fixtures for Capability-constrained compilation
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-021 @p0
  Scenario: CMP-021 - Compile policy to WebAssembly
    Given policy modules and dependency fixtures for Compile policy to WebAssembly
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-022 @p1
  Scenario: CMP-022 - Compile policy to intermediate representation
    Given policy modules and dependency fixtures for Compile policy to intermediate representation
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-023 @p1
  Scenario: CMP-023 - Data filtering compilation
    Given policy modules and dependency fixtures for Data filtering compilation
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

  @CMP-024 @p0
  Scenario: CMP-024 - Evaluation equivalence before and after optimization
    Given policy modules and dependency fixtures for Evaluation equivalence before and after optimization
    When compile the modules with the configured capabilities and schema
    Then valid modules compile and invalid modules produce the expected diagnostic; optimized decisions match the reference

