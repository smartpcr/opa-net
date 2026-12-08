@opa @ts_10
Feature: Discovery
  Verify the documented behavior and configured acceptance contract.

  @DSC-001 @p0
  Scenario: DSC-001 - Download discovery configuration
    Given a bootstrap configuration and controlled discovery service with known revision
    When exercise Download discovery configuration using the discovery fixture
    Then effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

  @DSC-002 @p0
  Scenario: DSC-002 - Discover static configuration
    Given a bootstrap configuration and controlled discovery service with known revision
    When exercise Discover static configuration using the discovery fixture
    Then effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

  @DSC-003 @p0
  Scenario: DSC-003 - Generate dynamic configuration using Rego
    Given a bootstrap configuration and controlled discovery service with known revision
    When exercise Generate dynamic configuration using Rego using the discovery fixture
    Then effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

  @DSC-004 @p0
  Scenario: DSC-004 - Discover bundle services
    Given a bootstrap configuration and controlled discovery service with known revision
    When exercise Discover bundle services using the discovery fixture
    Then effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

  @DSC-005 @p1
  Scenario: DSC-005 - Discover decision-log services
    Given a bootstrap configuration and controlled discovery service with known revision
    When exercise Discover decision-log services using the discovery fixture
    Then effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

  @DSC-006 @p1
  Scenario: DSC-006 - Discover status services
    Given a bootstrap configuration and controlled discovery service with known revision
    When exercise Discover status services using the discovery fixture
    Then effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

  @DSC-007 @p0
  Scenario: DSC-007 - Update discovery configuration dynamically
    Given a bootstrap configuration and controlled discovery service with known revision
    When exercise Update discovery configuration dynamically using the discovery fixture
    Then effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

  @DSC-008 @p0
  Scenario: DSC-008 - Reject invalid configuration
    Given a bootstrap configuration and controlled discovery service with known revision
    When exercise Reject invalid configuration using the discovery fixture
    Then effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

  @DSC-009 @p0
  Scenario: DSC-009 - Discovery service unavailable
    Given a bootstrap configuration and controlled discovery service with known revision
    When exercise Discovery service unavailable using the discovery fixture
    Then effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

  @DSC-010 @p1
  Scenario: DSC-010 - Recover from discovery failure
    Given a bootstrap configuration and controlled discovery service with known revision
    When exercise Recover from discovery failure using the discovery fixture
    Then effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

  @DSC-011 @p0
  Scenario: DSC-011 - Validate discovery bundle signature
    Given a bootstrap configuration and controlled discovery service with known revision
    When exercise Validate discovery bundle signature using the discovery fixture
    Then effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

  @DSC-012 @p0
  Scenario: DSC-012 - Preserve bootstrap configuration constraints
    Given a bootstrap configuration and controlled discovery service with known revision
    When exercise Preserve bootstrap configuration constraints using the discovery fixture
    Then effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

  @DSC-013 @p1
  Scenario: DSC-013 - Environment-specific configuration
    Given a bootstrap configuration and controlled discovery service with known revision
    When exercise Environment-specific configuration using the discovery fixture
    Then effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

  @DSC-014 @p1
  Scenario: DSC-014 - Region-specific policy selection
    Given a bootstrap configuration and controlled discovery service with known revision
    When exercise Region-specific policy selection using the discovery fixture
    Then effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

  @DSC-015 @p1
  Scenario: DSC-015 - Restore persisted discovery bundle
    Given a bootstrap configuration and controlled discovery service with known revision
    When exercise Restore persisted discovery bundle using the discovery fixture
    Then effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

