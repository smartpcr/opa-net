# TS-10 — Discovery

**BDD:** [Feature file](../features/10-discovery.feature)  
**Scenario count:** 15

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| DSC-001 | P0 | Download discovery configuration |
| DSC-002 | P0 | Discover static configuration |
| DSC-003 | P0 | Generate dynamic configuration using Rego |
| DSC-004 | P0 | Discover bundle services |
| DSC-005 | P1 | Discover decision-log services |
| DSC-006 | P1 | Discover status services |
| DSC-007 | P0 | Update discovery configuration dynamically |
| DSC-008 | P0 | Reject invalid configuration |
| DSC-009 | P0 | Discovery service unavailable |
| DSC-010 | P1 | Recover from discovery failure |
| DSC-011 | P0 | Validate discovery bundle signature |
| DSC-012 | P0 | Preserve bootstrap configuration constraints |
| DSC-013 | P1 | Environment-specific configuration |
| DSC-014 | P1 | Region-specific policy selection |
| DSC-015 | P1 | Restore persisted discovery bundle |

### DSC-001 — Download discovery configuration
- **Given:** a bootstrap configuration and controlled discovery service with known revision
- **When:** exercise Download discovery configuration using the discovery fixture
- **Then:** effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

### DSC-002 — Discover static configuration
- **Given:** a bootstrap configuration and controlled discovery service with known revision
- **When:** exercise Discover static configuration using the discovery fixture
- **Then:** effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

### DSC-003 — Generate dynamic configuration using Rego
- **Given:** a bootstrap configuration and controlled discovery service with known revision
- **When:** exercise Generate dynamic configuration using Rego using the discovery fixture
- **Then:** effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

### DSC-004 — Discover bundle services
- **Given:** a bootstrap configuration and controlled discovery service with known revision
- **When:** exercise Discover bundle services using the discovery fixture
- **Then:** effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

### DSC-005 — Discover decision-log services
- **Given:** a bootstrap configuration and controlled discovery service with known revision
- **When:** exercise Discover decision-log services using the discovery fixture
- **Then:** effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

### DSC-006 — Discover status services
- **Given:** a bootstrap configuration and controlled discovery service with known revision
- **When:** exercise Discover status services using the discovery fixture
- **Then:** effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

### DSC-007 — Update discovery configuration dynamically
- **Given:** a bootstrap configuration and controlled discovery service with known revision
- **When:** exercise Update discovery configuration dynamically using the discovery fixture
- **Then:** effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

### DSC-008 — Reject invalid configuration
- **Given:** a bootstrap configuration and controlled discovery service with known revision
- **When:** exercise Reject invalid configuration using the discovery fixture
- **Then:** effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

### DSC-009 — Discovery service unavailable
- **Given:** a bootstrap configuration and controlled discovery service with known revision
- **When:** exercise Discovery service unavailable using the discovery fixture
- **Then:** effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

### DSC-010 — Recover from discovery failure
- **Given:** a bootstrap configuration and controlled discovery service with known revision
- **When:** exercise Recover from discovery failure using the discovery fixture
- **Then:** effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

### DSC-011 — Validate discovery bundle signature
- **Given:** a bootstrap configuration and controlled discovery service with known revision
- **When:** exercise Validate discovery bundle signature using the discovery fixture
- **Then:** effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

### DSC-012 — Preserve bootstrap configuration constraints
- **Given:** a bootstrap configuration and controlled discovery service with known revision
- **When:** exercise Preserve bootstrap configuration constraints using the discovery fixture
- **Then:** effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

### DSC-013 — Environment-specific configuration
- **Given:** a bootstrap configuration and controlled discovery service with known revision
- **When:** exercise Environment-specific configuration using the discovery fixture
- **Then:** effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

### DSC-014 — Region-specific policy selection
- **Given:** a bootstrap configuration and controlled discovery service with known revision
- **When:** exercise Region-specific policy selection using the discovery fixture
- **Then:** effective configuration matches accepted discovery settings and bootstrap restrictions remain intact

### DSC-015 — Restore persisted discovery bundle
- **Given:** a bootstrap configuration and controlled discovery service with known revision
- **When:** exercise Restore persisted discovery bundle using the discovery fixture
- **Then:** effective configuration matches accepted discovery settings and bootstrap restrictions remain intact
