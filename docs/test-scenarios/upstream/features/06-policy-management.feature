@opa @ts_06
Feature: Policy management
  Verify the documented behavior and configured acceptance contract.

  @POL-001 @p0
  Scenario: POL-001 - Create new policy
    Given an OPA server with policy p containing package example and allow := true
    When perform the policy operation for Create new policy
    Then the following holds: new ID is listed and its rule evaluates true

  @POL-002 @p0
  Scenario: POL-002 - Retrieve policy by ID
    Given an OPA server with policy p containing package example and allow := true
    When perform the policy operation for Retrieve policy by ID
    Then the following holds: returned module equals the stored source

  @POL-003 @p0
  Scenario: POL-003 - List all policies
    Given an OPA server with policy p containing package example and allow := true
    When perform the policy operation for List all policies
    Then the following holds: listing contains all seeded IDs exactly once

  @POL-004 @p0
  Scenario: POL-004 - Update existing policy
    Given an OPA server with policy p containing package example and allow := true
    When perform the policy operation for Update existing policy
    Then the following holds: updated rule evaluates false

  @POL-005 @p0
  Scenario: POL-005 - Delete policy
    Given an OPA server with policy p containing package example and allow := true
    When perform the policy operation for Delete policy
    Then the following holds: deleted ID is absent and its decision is undefined

  @POL-006 @p0
  Scenario: POL-006 - Reject syntactically invalid policy
    Given an OPA server with policy p containing package example and allow := true
    When perform the policy operation for Reject syntactically invalid policy
    Then the following holds: request fails and old module remains active

  @POL-007 @p0
  Scenario: POL-007 - Reject policy with compilation errors
    Given an OPA server with policy p containing package example and allow := true
    When perform the policy operation for Reject policy with compilation errors
    Then the following holds: compilation fails and old module remains active

  @POL-008 @p0
  Scenario: POL-008 - Reject conflicting policy
    Given an OPA server with policy p containing package example and allow := true
    When perform the policy operation for Reject conflicting policy
    Then the following holds: conflicting rule is rejected without mutation

  @POL-009 @p1
  Scenario: POL-009 - Retrieve nonexistent policy
    Given an OPA server with policy p containing package example and allow := true
    When perform the policy operation for Retrieve nonexistent policy
    Then the following holds: missing ID returns not found

  @POL-010 @p1
  Scenario: POL-010 - Delete nonexistent policy
    Given an OPA server with policy p containing package example and allow := true
    When perform the policy operation for Delete nonexistent policy
    Then the following holds: missing ID returns the documented not-found response

  @POL-011 @p0
  Scenario: POL-011 - Update policy while queries are running
    Given an OPA server with policy p containing package example and allow := true
    When perform the policy operation for Update policy while queries are running
    Then the following holds: each query sees either old or new complete policy

  @POL-012 @p0
  Scenario: POL-012 - Preserve previous policy after failed update
    Given an OPA server with policy p containing package example and allow := true
    When perform the policy operation for Preserve previous policy after failed update
    Then the following holds: old source and decision remain unchanged

  @POL-013 @p0
  Scenario: POL-013 - Delete policy with dependent rules
    Given an OPA server with policy p containing package example and allow := true
    When perform the policy operation for Delete policy with dependent rules
    Then the following holds: deletion causing invalid dependencies is rejected where compilation requires it

  @POL-014 @p0
  Scenario: POL-014 - Load multiple policy modules
    Given an OPA server with policy p containing package example and allow := true
    When perform the policy operation for Load multiple policy modules
    Then the following holds: all modules resolve their cross-package references

  @POL-015 @p0
  Scenario: POL-015 - Enforce bundle-managed policy ownership
    Given an OPA server with policy p containing package example and allow := true
    When perform the policy operation for Enforce bundle-managed policy ownership
    Then the following holds: bundle-owned policy cannot be changed through the API

