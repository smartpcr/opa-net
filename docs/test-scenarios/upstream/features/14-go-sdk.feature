@opa @ts_14
Feature: Go SDK
  Verify the documented behavior and configured acceptance contract.

  @SDK-001 @p0
  Scenario: SDK-001 - Initialize embedded OPA instance
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Initialize embedded OPA instance with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-002 @p0
  Scenario: SDK-002 - Load policy programmatically
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Load policy programmatically with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-003 @p0
  Scenario: SDK-003 - Load data programmatically
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Load data programmatically with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-004 @p0
  Scenario: SDK-004 - Evaluate policy through rego package
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Evaluate policy through rego package with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-005 @p0
  Scenario: SDK-005 - Evaluate decision through SDK
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Evaluate decision through SDK with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-006 @p0
  Scenario: SDK-006 - Prepare query
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Prepare query with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-007 @p0
  Scenario: SDK-007 - Reuse prepared query with different inputs
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Reuse prepared query with different inputs with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-008 @p0
  Scenario: SDK-008 - Execute prepared query concurrently
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Execute prepared query concurrently with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-009 @p0
  Scenario: SDK-009 - Cancel evaluation using Go context
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Cancel evaluation using Go context with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-010 @p0
  Scenario: SDK-010 - Configure evaluation timeout
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Configure evaluation timeout with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-011 @p1
  Scenario: SDK-011 - Register custom built-in function
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Register custom built-in function with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-012 @p1
  Scenario: SDK-012 - Supply custom storage implementation
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Supply custom storage implementation with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-013 @p1
  Scenario: SDK-013 - Supply custom plugin
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Supply custom plugin with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-014 @p0
  Scenario: SDK-014 - Reconfigure embedded instance
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Reconfigure embedded instance with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-015 @p0
  Scenario: SDK-015 - Initialize multiple isolated instances
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Initialize multiple isolated instances with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-016 @p0
  Scenario: SDK-016 - Shut down embedded instance
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Shut down embedded instance with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-017 @p1
  Scenario: SDK-017 - Verify goroutine cleanup
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Verify goroutine cleanup with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-018 @p1
  Scenario: SDK-018 - Verify resource cleanup after initialization failure
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Verify resource cleanup after initialization failure with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-019 @p1
  Scenario: SDK-019 - Propagate metrics and tracing
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Propagate metrics and tracing with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

  @SDK-020 @p0
  Scenario: SDK-020 - Handle evaluation errors programmatically
    Given an embedded Go instance with a policy returning input.allowed
    When exercise Handle evaluation errors programmatically with true and false input fixtures
    Then SDK results or errors match the reference and allocated resources are released at shutdown

