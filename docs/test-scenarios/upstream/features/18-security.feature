@opa @ts_18
Feature: Security
  Verify the documented behavior and configured acceptance contract.

  @SEC-001 @p0
  Scenario: SEC-001 - Bearer token authentication
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Bearer token authentication using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-002 @p0
  Scenario: SEC-002 - Reject invalid bearer token
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Reject invalid bearer token using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-003 @p0
  Scenario: SEC-003 - Reject missing credentials
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Reject missing credentials using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-004 @p0
  Scenario: SEC-004 - TLS server authentication
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise TLS server authentication using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-005 @p0
  Scenario: SEC-005 - Mutual TLS authentication
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Mutual TLS authentication using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-006 @p0
  Scenario: SEC-006 - Reject expired certificate
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Reject expired certificate using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-007 @p0
  Scenario: SEC-007 - Reject untrusted certificate
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Reject untrusted certificate using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-008 @p0
  Scenario: SEC-008 - Certificate rotation
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Certificate rotation using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-009 @p0
  Scenario: SEC-009 - REST API authorization
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise REST API authorization using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-010 @p0
  Scenario: SEC-010 - Prevent unauthorized policy modification
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Prevent unauthorized policy modification using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-011 @p0
  Scenario: SEC-011 - Prevent unauthorized data modification
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Prevent unauthorized data modification using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-012 @p0
  Scenario: SEC-012 - Prevent unauthorized policy inspection
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Prevent unauthorized policy inspection using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-013 @p0
  Scenario: SEC-013 - Management service authentication
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Management service authentication using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-014 @p0
  Scenario: SEC-014 - Outbound service TLS validation
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Outbound service TLS validation using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-015 @p0
  Scenario: SEC-015 - Bundle integrity verification
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Bundle integrity verification using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-016 @p0
  Scenario: SEC-016 - JWT expiration validation
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise JWT expiration validation using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-017 @p0
  Scenario: SEC-017 - JWT issuer and audience validation
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise JWT issuer and audience validation using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-018 @p0
  Scenario: SEC-018 - JWT invalid signature rejection
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise JWT invalid signature rejection using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-019 @p0
  Scenario: SEC-019 - Sensitive data masking
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Sensitive data masking using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-020 @p0
  Scenario: SEC-020 - Restrict outbound HTTP destinations
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Restrict outbound HTTP destinations using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-021 @p0
  Scenario: SEC-021 - Restrict unavailable built-ins
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Restrict unavailable built-ins using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-022 @p0
  Scenario: SEC-022 - Archive path traversal prevention
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Archive path traversal prevention using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-023 @p0
  Scenario: SEC-023 - Untrusted input cannot change policy semantics
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Untrusted input cannot change policy semantics using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-024 @p0
  Scenario: SEC-024 - Request resource exhaustion protection
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Request resource exhaustion protection using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-025 @p0
  Scenario: SEC-025 - Configuration secret redaction
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Configuration secret redaction using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-026 @p0
  Scenario: SEC-026 - Management credential rotation
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Management credential rotation using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-027 @p0
  Scenario: SEC-027 - Default-deny enforcement integration
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Default-deny enforcement integration using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-028 @p0
  Scenario: SEC-028 - Tenant data isolation in hosting architecture
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Tenant data isolation in hosting architecture using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-029 @p1
  Scenario: SEC-029 - Dependency vulnerability scanning
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Dependency vulnerability scanning using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

  @SEC-030 @p1
  Scenario: SEC-030 - Container image security scanning
    Given an isolated OPA deployment with known trusted and untrusted identities and signed fixtures
    When exercise Container image security scanning using an authorized control and an invalid or unauthorized counterpart
    Then authorized operations succeed and forbidden operations do not expose protected data or mutate state

