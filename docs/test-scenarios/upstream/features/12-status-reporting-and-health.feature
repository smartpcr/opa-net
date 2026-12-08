@opa @ts_12
Feature: Status reporting and health
  Verify the documented behavior and configured acceptance contract.

  @STS-001 @p0
  Scenario: STS-001 - Report instance status
    Given an OPA instance with a controlled bundle and plugin state
    When exercise Report instance status and query health and status
    Then reported revision, plugin state and health response match the actual state

  @STS-002 @p0
  Scenario: STS-002 - Report successful bundle activation
    Given an OPA instance with a controlled bundle and plugin state
    When exercise Report successful bundle activation and query health and status
    Then reported revision, plugin state and health response match the actual state

  @STS-003 @p0
  Scenario: STS-003 - Report failed bundle activation
    Given an OPA instance with a controlled bundle and plugin state
    When exercise Report failed bundle activation and query health and status
    Then reported revision, plugin state and health response match the actual state

  @STS-004 @p0
  Scenario: STS-004 - Report active policy revision
    Given an OPA instance with a controlled bundle and plugin state
    When exercise Report active policy revision and query health and status
    Then reported revision, plugin state and health response match the actual state

  @STS-005 @p1
  Scenario: STS-005 - Report plugin state
    Given an OPA instance with a controlled bundle and plugin state
    When exercise Report plugin state and query health and status
    Then reported revision, plugin state and health response match the actual state

  @STS-006 @p1
  Scenario: STS-006 - Report discovery failure
    Given an OPA instance with a controlled bundle and plugin state
    When exercise Report discovery failure and query health and status
    Then reported revision, plugin state and health response match the actual state

  @STS-007 @p1
  Scenario: STS-007 - Report decision-log delivery failure
    Given an OPA instance with a controlled bundle and plugin state
    When exercise Report decision-log delivery failure and query health and status
    Then reported revision, plugin state and health response match the actual state

  @STS-008 @p1
  Scenario: STS-008 - Status server unavailable
    Given an OPA instance with a controlled bundle and plugin state
    When exercise Status server unavailable and query health and status
    Then reported revision, plugin state and health response match the actual state

  @STS-009 @p0
  Scenario: STS-009 - Startup readiness before bundle activation
    Given an OPA instance with a controlled bundle and plugin state
    When exercise Startup readiness before bundle activation and query health and status
    Then reported revision, plugin state and health response match the actual state

  @STS-010 @p0
  Scenario: STS-010 - Readiness after bundle activation
    Given an OPA instance with a controlled bundle and plugin state
    When exercise Readiness after bundle activation and query health and status
    Then reported revision, plugin state and health response match the actual state

  @STS-011 @p0
  Scenario: STS-011 - Liveness during normal operation
    Given an OPA instance with a controlled bundle and plugin state
    When exercise Liveness during normal operation and query health and status
    Then reported revision, plugin state and health response match the actual state

  @STS-012 @p1
  Scenario: STS-012 - Health check using custom Rego policy
    Given an OPA instance with a controlled bundle and plugin state
    When exercise Health check using custom Rego policy and query health and status
    Then reported revision, plugin state and health response match the actual state

  @STS-013 @p1
  Scenario: STS-013 - Exclude selected plugins from health check
    Given an OPA instance with a controlled bundle and plugin state
    When exercise Exclude selected plugins from health check and query health and status
    Then reported revision, plugin state and health response match the actual state

  @STS-014 @p1
  Scenario: STS-014 - Recover from unhealthy plugin state
    Given an OPA instance with a controlled bundle and plugin state
    When exercise Recover from unhealthy plugin state and query health and status
    Then reported revision, plugin state and health response match the actual state

