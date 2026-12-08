@opa @ts_29
Feature: Extensibility and plugins
  Verify the documented behavior and configured acceptance contract.

  @PLG-001 @p0
  Scenario: PLG-001 - Register custom plugin
    Given an embedded OPA instance and a recording test extension implementing the relevant interface
    When exercise Register custom plugin and record lifecycle calls or function results
    Then calls and results match the extension contract and errors are surfaced without leaking resources

  @PLG-002 @p0
  Scenario: PLG-002 - Validate plugin configuration
    Given an embedded OPA instance and a recording test extension implementing the relevant interface
    When exercise Validate plugin configuration and record lifecycle calls or function results
    Then calls and results match the extension contract and errors are surfaced without leaking resources

  @PLG-003 @p0
  Scenario: PLG-003 - Initialize plugin
    Given an embedded OPA instance and a recording test extension implementing the relevant interface
    When exercise Initialize plugin and record lifecycle calls or function results
    Then calls and results match the extension contract and errors are surfaced without leaking resources

  @PLG-004 @p0
  Scenario: PLG-004 - Start plugin
    Given an embedded OPA instance and a recording test extension implementing the relevant interface
    When exercise Start plugin and record lifecycle calls or function results
    Then calls and results match the extension contract and errors are surfaced without leaking resources

  @PLG-005 @p0
  Scenario: PLG-005 - Stop plugin
    Given an embedded OPA instance and a recording test extension implementing the relevant interface
    When exercise Stop plugin and record lifecycle calls or function results
    Then calls and results match the extension contract and errors are surfaced without leaking resources

  @PLG-006 @p0
  Scenario: PLG-006 - Reconfigure plugin
    Given an embedded OPA instance and a recording test extension implementing the relevant interface
    When exercise Reconfigure plugin and record lifecycle calls or function results
    Then calls and results match the extension contract and errors are surfaced without leaking resources

  @PLG-007 @p0
  Scenario: PLG-007 - Handle plugin initialization failure
    Given an embedded OPA instance and a recording test extension implementing the relevant interface
    When exercise Handle plugin initialization failure and record lifecycle calls or function results
    Then calls and results match the extension contract and errors are surfaced without leaking resources

  @PLG-008 @p0
  Scenario: PLG-008 - Handle plugin runtime failure
    Given an embedded OPA instance and a recording test extension implementing the relevant interface
    When exercise Handle plugin runtime failure and record lifecycle calls or function results
    Then calls and results match the extension contract and errors are surfaced without leaking resources

  @PLG-009 @p1
  Scenario: PLG-009 - Report plugin state
    Given an embedded OPA instance and a recording test extension implementing the relevant interface
    When exercise Report plugin state and record lifecycle calls or function results
    Then calls and results match the extension contract and errors are surfaced without leaking resources

  @PLG-010 @p1
  Scenario: PLG-010 - Plugin lifecycle dependency ordering
    Given an embedded OPA instance and a recording test extension implementing the relevant interface
    When exercise Plugin lifecycle dependency ordering and record lifecycle calls or function results
    Then calls and results match the extension contract and errors are surfaced without leaking resources

  @PLG-011 @p1
  Scenario: PLG-011 - Custom decision logging
    Given an embedded OPA instance and a recording test extension implementing the relevant interface
    When exercise Custom decision logging and record lifecycle calls or function results
    Then calls and results match the extension contract and errors are surfaced without leaking resources

  @PLG-012 @p1
  Scenario: PLG-012 - Custom status reporting
    Given an embedded OPA instance and a recording test extension implementing the relevant interface
    When exercise Custom status reporting and record lifecycle calls or function results
    Then calls and results match the extension contract and errors are surfaced without leaking resources

  @PLG-013 @p0
  Scenario: PLG-013 - Custom authentication plugin
    Given an embedded OPA instance and a recording test extension implementing the relevant interface
    When exercise Custom authentication plugin and record lifecycle calls or function results
    Then calls and results match the extension contract and errors are surfaced without leaking resources

  @PLG-014 @p1
  Scenario: PLG-014 - Custom storage provider
    Given an embedded OPA instance and a recording test extension implementing the relevant interface
    When exercise Custom storage provider and record lifecycle calls or function results
    Then calls and results match the extension contract and errors are surfaced without leaking resources

  @PLG-015 @p1
  Scenario: PLG-015 - Custom built-in function
    Given an embedded OPA instance and a recording test extension implementing the relevant interface
    When exercise Custom built-in function and record lifecycle calls or function results
    Then calls and results match the extension contract and errors are surfaced without leaking resources

  @PLG-016 @p0
  Scenario: PLG-016 - Custom built-in concurrency
    Given an embedded OPA instance and a recording test extension implementing the relevant interface
    When exercise Custom built-in concurrency and record lifecycle calls or function results
    Then calls and results match the extension contract and errors are surfaced without leaking resources

  @PLG-017 @p0
  Scenario: PLG-017 - Custom built-in cancellation
    Given an embedded OPA instance and a recording test extension implementing the relevant interface
    When exercise Custom built-in cancellation and record lifecycle calls or function results
    Then calls and results match the extension contract and errors are surfaced without leaking resources

  @PLG-018 @p1
  Scenario: PLG-018 - Plugin resource cleanup
    Given an embedded OPA instance and a recording test extension implementing the relevant interface
    When exercise Plugin resource cleanup and record lifecycle calls or function results
    Then calls and results match the extension contract and errors are surfaced without leaking resources

