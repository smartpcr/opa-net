@opa @ts_28
Feature: Application and authorization integration
  Verify the documented behavior and configured acceptance contract.

  @AUTH-001 @p0
  Scenario: AUTH-001 - Role-based access control (RBAC)
    Given an enforcement integration with policy fixture for Role-based access control (RBAC) and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-002 @p0
  Scenario: AUTH-002 - Attribute-based access control (ABAC)
    Given an enforcement integration with policy fixture for Attribute-based access control (ABAC) and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-003 @p0
  Scenario: AUTH-003 - Relationship-based access control (ReBAC)
    Given an enforcement integration with policy fixture for Relationship-based access control (ReBAC) and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-004 @p0
  Scenario: AUTH-004 - Resource ownership validation
    Given an enforcement integration with policy fixture for Resource ownership validation and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-005 @p0
  Scenario: AUTH-005 - User-group membership
    Given an enforcement integration with policy fixture for User-group membership and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-006 @p0
  Scenario: AUTH-006 - Role inheritance
    Given an enforcement integration with policy fixture for Role inheritance and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-007 @p0
  Scenario: AUTH-007 - Multiple assigned roles
    Given an enforcement integration with policy fixture for Multiple assigned roles and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-008 @p0
  Scenario: AUTH-008 - Explicit deny precedence
    Given an enforcement integration with policy fixture for Explicit deny precedence and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-009 @p0
  Scenario: AUTH-009 - Default-deny policy
    Given an enforcement integration with policy fixture for Default-deny policy and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-010 @p0
  Scenario: AUTH-010 - Missing user identity
    Given an enforcement integration with policy fixture for Missing user identity and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-011 @p0
  Scenario: AUTH-011 - Unknown user identity
    Given an enforcement integration with policy fixture for Unknown user identity and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-012 @p0
  Scenario: AUTH-012 - Tenant isolation
    Given an enforcement integration with policy fixture for Tenant isolation and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-013 @p0
  Scenario: AUTH-013 - API route authorization
    Given an enforcement integration with policy fixture for API route authorization and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-014 @p0
  Scenario: AUTH-014 - HTTP method authorization
    Given an enforcement integration with policy fixture for HTTP method authorization and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-015 @p0
  Scenario: AUTH-015 - Resource-level authorization
    Given an enforcement integration with policy fixture for Resource-level authorization and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-016 @p0
  Scenario: AUTH-016 - Field-level authorization
    Given an enforcement integration with policy fixture for Field-level authorization and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-017 @p0
  Scenario: AUTH-017 - Time-based authorization
    Given an enforcement integration with policy fixture for Time-based authorization and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-018 @p0
  Scenario: AUTH-018 - Location-based authorization
    Given an enforcement integration with policy fixture for Location-based authorization and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-019 @p0
  Scenario: AUTH-019 - IP/CIDR-based authorization
    Given an enforcement integration with policy fixture for IP/CIDR-based authorization and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-020 @p0
  Scenario: AUTH-020 - Device compliance authorization
    Given an enforcement integration with policy fixture for Device compliance authorization and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-021 @p0
  Scenario: AUTH-021 - JWT claims authorization
    Given an enforcement integration with policy fixture for JWT claims authorization and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-022 @p0
  Scenario: AUTH-022 - Service-to-service authorization
    Given an enforcement integration with policy fixture for Service-to-service authorization and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-023 @p0
  Scenario: AUTH-023 - Temporary access permissions
    Given an enforcement integration with policy fixture for Temporary access permissions and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-024 @p0
  Scenario: AUTH-024 - Access expiration
    Given an enforcement integration with policy fixture for Access expiration and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-025 @p0
  Scenario: AUTH-025 - User permission revocation
    Given an enforcement integration with policy fixture for User permission revocation and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-026 @p0
  Scenario: AUTH-026 - Data filtering for authorized rows
    Given an enforcement integration with policy fixture for Data filtering for authorized rows and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-027 @p0
  Scenario: AUTH-027 - Prevent cross-tenant data access
    Given an enforcement integration with policy fixture for Prevent cross-tenant data access and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-028 @p0
  Scenario: AUTH-028 - External entitlement lookup
    Given an enforcement integration with policy fixture for External entitlement lookup and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-029 @p0
  Scenario: AUTH-029 - API gateway integration
    Given an enforcement integration with policy fixture for API gateway integration and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-030 @p0
  Scenario: AUTH-030 - Envoy external authorization integration
    Given an enforcement integration with policy fixture for Envoy external authorization integration and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-031 @p0
  Scenario: AUTH-031 - Service mesh integration
    Given an enforcement integration with policy fixture for Service mesh integration and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-032 @p0
  Scenario: AUTH-032 - Terraform configuration validation
    Given an enforcement integration with policy fixture for Terraform configuration validation and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-033 @p0
  Scenario: AUTH-033 - CI/CD deployment policy validation
    Given an enforcement integration with policy fixture for CI/CD deployment policy validation and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-034 @p0
  Scenario: AUTH-034 - Cloud resource compliance validation
    Given an enforcement integration with policy fixture for Cloud resource compliance validation and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

  @AUTH-035 @p0
  Scenario: AUTH-035 - Authorization decision audit trail
    Given an enforcement integration with policy fixture for Authorization decision audit trail and authorized and unauthorized requests
    When submit both requests through the enforcement point
    Then the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

