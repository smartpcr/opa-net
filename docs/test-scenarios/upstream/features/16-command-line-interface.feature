@opa @ts_16
Feature: Command-line interface
  Verify the documented behavior and configured acceptance contract.

  @CLI-001 @p0
  Scenario: CLI-001 - opa run interactive mode
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute opa run interactive mode with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-002 @p0
  Scenario: CLI-002 - opa run --server
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute opa run --server with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-003 @p0
  Scenario: CLI-003 - opa eval
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute opa eval with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-004 @p0
  Scenario: CLI-004 - opa test
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute opa test with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-005 @p0
  Scenario: CLI-005 - opa check
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute opa check with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-006 @p1
  Scenario: CLI-006 - opa fmt
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute opa fmt with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-007 @p0
  Scenario: CLI-007 - opa build
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute opa build with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-008 @p1
  Scenario: CLI-008 - opa bench
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute opa bench with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-009 @p1
  Scenario: CLI-009 - opa inspect
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute opa inspect with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-010 @p1
  Scenario: CLI-010 - opa parse
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute opa parse with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-011 @p1
  Scenario: CLI-011 - opa deps
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute opa deps with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-012 @p1
  Scenario: CLI-012 - opa capabilities
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute opa capabilities with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-013 @p1
  Scenario: CLI-013 - opa version
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute opa version with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-014 @p0
  Scenario: CLI-014 - Load input from file
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute Load input from file with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-015 @p0
  Scenario: CLI-015 - Load input from standard input
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute Load input from standard input with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-016 @p0
  Scenario: CLI-016 - Recursively load policy directories
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute Recursively load policy directories with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-017 @p0
  Scenario: CLI-017 - Load JSON and YAML data
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute Load JSON and YAML data with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-018 @p0
  Scenario: CLI-018 - Output JSON format
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute Output JSON format with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-019 @p1
  Scenario: CLI-019 - Output human-readable format
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute Output human-readable format with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-020 @p1
  Scenario: CLI-020 - Output raw values
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute Output raw values with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-021 @p0
  Scenario: CLI-021 - Exit code correctness
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute Exit code correctness with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-022 @p1
  Scenario: CLI-022 - Invalid command-line arguments
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute Invalid command-line arguments with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-023 @p0
  Scenario: CLI-023 - Configuration overrides
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute Configuration overrides with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-024 @p0
  Scenario: CLI-024 - Environment variable substitution
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute Environment variable substitution with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-025 @p1
  Scenario: CLI-025 - Watch mode and policy reload
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute Watch mode and policy reload with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

  @CLI-026 @p0
  Scenario: CLI-026 - Graceful shutdown
    Given a temporary directory containing policy.rego and input.json with a known decision
    When execute Graceful shutdown with the fixture and capture stdout, stderr and exit code
    Then output and exit status match the command contract and source files change only when requested

