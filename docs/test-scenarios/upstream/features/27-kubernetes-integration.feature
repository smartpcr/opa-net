@opa @ts_27
Feature: Kubernetes integration
  Verify the documented behavior and configured acceptance contract.

  @K8S-001 @p0
  Scenario: K8S-001 - Allow compliant Pod creation
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Allow compliant Pod creation
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-002 @p0
  Scenario: K8S-002 - Deny noncompliant Pod creation
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Deny noncompliant Pod creation
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-003 @p0
  Scenario: K8S-003 - Reject privileged containers
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Reject privileged containers
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-004 @p0
  Scenario: K8S-004 - Require non-root container user
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Require non-root container user
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-005 @p0
  Scenario: K8S-005 - Reject unauthorized host networking
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Reject unauthorized host networking
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-006 @p0
  Scenario: K8S-006 - Reject unauthorized hostPath mounts
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Reject unauthorized hostPath mounts
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-007 @p0
  Scenario: K8S-007 - Require CPU and memory limits
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Require CPU and memory limits
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-008 @p0
  Scenario: K8S-008 - Require approved container registries
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Require approved container registries
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-009 @p0
  Scenario: K8S-009 - Reject latest image tags
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Reject latest image tags
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-010 @p0
  Scenario: K8S-010 - Require image digest
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Require image digest
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-011 @p0
  Scenario: K8S-011 - Require mandatory resource labels
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Require mandatory resource labels
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-012 @p0
  Scenario: K8S-012 - Require mandatory annotations
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Require mandatory annotations
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-013 @p0
  Scenario: K8S-013 - Validate namespace restrictions
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate namespace restrictions
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-014 @p0
  Scenario: K8S-014 - Validate service account restrictions
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate service account restrictions
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-015 @p0
  Scenario: K8S-015 - Validate RBAC resource definitions
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate RBAC resource definitions
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-016 @p0
  Scenario: K8S-016 - Validate ingress configuration
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate ingress configuration
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-017 @p0
  Scenario: K8S-017 - Validate network policy configuration
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate network policy configuration
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-018 @p0
  Scenario: K8S-018 - Validate persistent volume requirements
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate persistent volume requirements
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-019 @p0
  Scenario: K8S-019 - Validate storage class restrictions
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate storage class restrictions
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-020 @p0
  Scenario: K8S-020 - Validate deployment replica requirements
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate deployment replica requirements
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-021 @p0
  Scenario: K8S-021 - Validate custom resources
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate custom resources
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-022 @p0
  Scenario: K8S-022 - Validate resource updates
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate resource updates
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-023 @p0
  Scenario: K8S-023 - Validate resource deletion
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate resource deletion
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-024 @p0
  Scenario: K8S-024 - Validate dry-run admission
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate dry-run admission
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-025 @p0
  Scenario: K8S-025 - Admission webhook timeout
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Admission webhook timeout
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-026 @p0
  Scenario: K8S-026 - Fail-open configuration
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Fail-open configuration
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-027 @p0
  Scenario: K8S-027 - Fail-closed configuration
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Fail-closed configuration
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-028 @p0
  Scenario: K8S-028 - Webhook certificate rotation
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Webhook certificate rotation
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-029 @p0
  Scenario: K8S-029 - Admission availability during rolling upgrade
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Admission availability during rolling upgrade
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

  @K8S-030 @p0
  Scenario: K8S-030 - Detect existing noncompliant resources
    Given a disposable Kubernetes cluster with an admission integration and a policy fixture for Detect existing noncompliant resources
    When submit a compliant manifest and a counterpart violating the configured constraint
    Then the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

