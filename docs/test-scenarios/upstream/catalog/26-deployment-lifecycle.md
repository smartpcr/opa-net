# TS-26 — Deployment lifecycle

**BDD:** [Feature file](../features/26-deployment-lifecycle.feature)  
**Scenario count:** 20

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| DEP-001 | P0 | Install standalone binary |
| DEP-002 | P0 | Deploy container image |
| DEP-003 | P0 | Deploy non-root container |
| DEP-004 | P1 | Deploy with read-only filesystem |
| DEP-005 | P0 | Deploy as sidecar |
| DEP-006 | P0 | Deploy as independent service |
| DEP-007 | P0 | Deploy on Kubernetes |
| DEP-008 | P1 | Deploy as Windows service using service wrapper |
| DEP-009 | P1 | Deploy without internet access |
| DEP-010 | P0 | Bootstrap using local policy |
| DEP-011 | P0 | Bootstrap using remote bundle |
| DEP-012 | P0 | Configure persistent bundle storage |
| DEP-013 | P0 | Upgrade OPA binary |
| DEP-014 | P0 | Upgrade container image |
| DEP-015 | P0 | Roll back OPA version |
| DEP-016 | P0 | Upgrade policy independently of OPA |
| DEP-017 | P0 | Roll back policy independently of OPA |
| DEP-018 | P0 | Rotate configuration and secrets |
| DEP-019 | P1 | Configure CPU and memory limits |
| DEP-020 | P1 | Uninstall and clean up resources |

### DEP-001 — Install standalone binary
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Install standalone binary using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-002 — Deploy container image
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Deploy container image using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-003 — Deploy non-root container
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Deploy non-root container using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-004 — Deploy with read-only filesystem
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Deploy with read-only filesystem using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-005 — Deploy as sidecar
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Deploy as sidecar using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-006 — Deploy as independent service
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Deploy as independent service using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-007 — Deploy on Kubernetes
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Deploy on Kubernetes using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-008 — Deploy as Windows service using service wrapper
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Deploy as Windows service using service wrapper using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-009 — Deploy without internet access
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Deploy without internet access using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-010 — Bootstrap using local policy
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Bootstrap using local policy using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-011 — Bootstrap using remote bundle
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Bootstrap using remote bundle using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-012 — Configure persistent bundle storage
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Configure persistent bundle storage using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-013 — Upgrade OPA binary
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Upgrade OPA binary using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-014 — Upgrade container image
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Upgrade container image using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-015 — Roll back OPA version
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Roll back OPA version using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-016 — Upgrade policy independently of OPA
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Upgrade policy independently of OPA using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-017 — Roll back policy independently of OPA
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Roll back policy independently of OPA using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-018 — Rotate configuration and secrets
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Rotate configuration and secrets using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-019 — Configure CPU and memory limits
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Configure CPU and memory limits using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state

### DEP-020 — Uninstall and clean up resources
- **Given:** a clean target environment and pinned binary or image with a known bundle
- **When:** exercise Uninstall and clean up resources using the deployment configuration
- **Then:** health and reference decisions match the intended version and cleanup or rollback preserves the declared state
