# TS-21 — High availability

**BDD:** [Feature file](../features/21-high-availability.feature)  
**Scenario count:** 16

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| HA-001 | P0 | Deploy multiple OPA replicas |
| HA-002 | P0 | Distribute traffic across replicas |
| HA-003 | P0 | Terminate one replica |
| HA-004 | P0 | Recover terminated replica |
| HA-005 | P1 | Scale replicas horizontally |
| HA-006 | P1 | Remove replicas while traffic is active |
| HA-007 | P0 | Distribute identical bundles to replicas |
| HA-008 | P0 | Measure policy revision convergence |
| HA-009 | P0 | Detect inconsistent policy revisions |
| HA-010 | P0 | Compare decisions across replicas |
| HA-011 | P0 | Rolling upgrade under load |
| HA-012 | P0 | Rollback under load |
| HA-013 | P1 | Availability-zone failure |
| HA-014 | P0 | Management-plane outage |
| HA-015 | P1 | Network partition between agents |
| HA-016 | P0 | Restore service after complete deployment outage |

### HA-001 — Deploy multiple OPA replicas
- **Given:** three independent OPA replicas behind a load balancer using a shared bundle source
- **When:** exercise Deploy multiple OPA replicas during continuous requests
- **Then:** healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

### HA-002 — Distribute traffic across replicas
- **Given:** three independent OPA replicas behind a load balancer using a shared bundle source
- **When:** exercise Distribute traffic across replicas during continuous requests
- **Then:** healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

### HA-003 — Terminate one replica
- **Given:** three independent OPA replicas behind a load balancer using a shared bundle source
- **When:** exercise Terminate one replica during continuous requests
- **Then:** healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

### HA-004 — Recover terminated replica
- **Given:** three independent OPA replicas behind a load balancer using a shared bundle source
- **When:** exercise Recover terminated replica during continuous requests
- **Then:** healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

### HA-005 — Scale replicas horizontally
- **Given:** three independent OPA replicas behind a load balancer using a shared bundle source
- **When:** exercise Scale replicas horizontally during continuous requests
- **Then:** healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

### HA-006 — Remove replicas while traffic is active
- **Given:** three independent OPA replicas behind a load balancer using a shared bundle source
- **When:** exercise Remove replicas while traffic is active during continuous requests
- **Then:** healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

### HA-007 — Distribute identical bundles to replicas
- **Given:** three independent OPA replicas behind a load balancer using a shared bundle source
- **When:** exercise Distribute identical bundles to replicas during continuous requests
- **Then:** healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

### HA-008 — Measure policy revision convergence
- **Given:** three independent OPA replicas behind a load balancer using a shared bundle source
- **When:** exercise Measure policy revision convergence during continuous requests
- **Then:** healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

### HA-009 — Detect inconsistent policy revisions
- **Given:** three independent OPA replicas behind a load balancer using a shared bundle source
- **When:** exercise Detect inconsistent policy revisions during continuous requests
- **Then:** healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

### HA-010 — Compare decisions across replicas
- **Given:** three independent OPA replicas behind a load balancer using a shared bundle source
- **When:** exercise Compare decisions across replicas during continuous requests
- **Then:** healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

### HA-011 — Rolling upgrade under load
- **Given:** three independent OPA replicas behind a load balancer using a shared bundle source
- **When:** exercise Rolling upgrade under load during continuous requests
- **Then:** healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

### HA-012 — Rollback under load
- **Given:** three independent OPA replicas behind a load balancer using a shared bundle source
- **When:** exercise Rollback under load during continuous requests
- **Then:** healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

### HA-013 — Availability-zone failure
- **Given:** three independent OPA replicas behind a load balancer using a shared bundle source
- **When:** exercise Availability-zone failure during continuous requests
- **Then:** healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

### HA-014 — Management-plane outage
- **Given:** three independent OPA replicas behind a load balancer using a shared bundle source
- **When:** exercise Management-plane outage during continuous requests
- **Then:** healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

### HA-015 — Network partition between agents
- **Given:** three independent OPA replicas behind a load balancer using a shared bundle source
- **When:** exercise Network partition between agents during continuous requests
- **Then:** healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

### HA-016 — Restore service after complete deployment outage
- **Given:** three independent OPA replicas behind a load balancer using a shared bundle source
- **When:** exercise Restore service after complete deployment outage during continuous requests
- **Then:** healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective
