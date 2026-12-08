# TS-27 — Kubernetes integration

**BDD:** [Feature file](../features/27-kubernetes-integration.feature)  
**Scenario count:** 30

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| K8S-001 | P0 | Allow compliant Pod creation |
| K8S-002 | P0 | Deny noncompliant Pod creation |
| K8S-003 | P0 | Reject privileged containers |
| K8S-004 | P0 | Require non-root container user |
| K8S-005 | P0 | Reject unauthorized host networking |
| K8S-006 | P0 | Reject unauthorized hostPath mounts |
| K8S-007 | P0 | Require CPU and memory limits |
| K8S-008 | P0 | Require approved container registries |
| K8S-009 | P0 | Reject latest image tags |
| K8S-010 | P0 | Require image digest |
| K8S-011 | P0 | Require mandatory resource labels |
| K8S-012 | P0 | Require mandatory annotations |
| K8S-013 | P0 | Validate namespace restrictions |
| K8S-014 | P0 | Validate service account restrictions |
| K8S-015 | P0 | Validate RBAC resource definitions |
| K8S-016 | P0 | Validate ingress configuration |
| K8S-017 | P0 | Validate network policy configuration |
| K8S-018 | P0 | Validate persistent volume requirements |
| K8S-019 | P0 | Validate storage class restrictions |
| K8S-020 | P0 | Validate deployment replica requirements |
| K8S-021 | P0 | Validate custom resources |
| K8S-022 | P0 | Validate resource updates |
| K8S-023 | P0 | Validate resource deletion |
| K8S-024 | P0 | Validate dry-run admission |
| K8S-025 | P0 | Admission webhook timeout |
| K8S-026 | P0 | Fail-open configuration |
| K8S-027 | P0 | Fail-closed configuration |
| K8S-028 | P0 | Webhook certificate rotation |
| K8S-029 | P0 | Admission availability during rolling upgrade |
| K8S-030 | P0 | Detect existing noncompliant resources |

### K8S-001 — Allow compliant Pod creation
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Allow compliant Pod creation
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-002 — Deny noncompliant Pod creation
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Deny noncompliant Pod creation
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-003 — Reject privileged containers
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Reject privileged containers
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-004 — Require non-root container user
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Require non-root container user
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-005 — Reject unauthorized host networking
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Reject unauthorized host networking
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-006 — Reject unauthorized hostPath mounts
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Reject unauthorized hostPath mounts
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-007 — Require CPU and memory limits
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Require CPU and memory limits
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-008 — Require approved container registries
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Require approved container registries
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-009 — Reject latest image tags
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Reject latest image tags
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-010 — Require image digest
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Require image digest
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-011 — Require mandatory resource labels
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Require mandatory resource labels
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-012 — Require mandatory annotations
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Require mandatory annotations
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-013 — Validate namespace restrictions
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate namespace restrictions
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-014 — Validate service account restrictions
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate service account restrictions
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-015 — Validate RBAC resource definitions
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate RBAC resource definitions
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-016 — Validate ingress configuration
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate ingress configuration
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-017 — Validate network policy configuration
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate network policy configuration
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-018 — Validate persistent volume requirements
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate persistent volume requirements
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-019 — Validate storage class restrictions
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate storage class restrictions
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-020 — Validate deployment replica requirements
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate deployment replica requirements
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-021 — Validate custom resources
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate custom resources
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-022 — Validate resource updates
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate resource updates
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-023 — Validate resource deletion
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate resource deletion
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-024 — Validate dry-run admission
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Validate dry-run admission
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-025 — Admission webhook timeout
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Admission webhook timeout
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-026 — Fail-open configuration
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Fail-open configuration
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-027 — Fail-closed configuration
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Fail-closed configuration
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-028 — Webhook certificate rotation
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Webhook certificate rotation
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-029 — Admission availability during rolling upgrade
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Admission availability during rolling upgrade
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies

### K8S-030 — Detect existing noncompliant resources
- **Given:** a disposable Kubernetes cluster with an admission integration and a policy fixture for Detect existing noncompliant resources
- **When:** submit a compliant manifest and a counterpart violating the configured constraint
- **Then:** the compliant resource is admitted and the violating resource is denied unless the explicitly configured failure policy applies
