# TS-28 — Application and authorization integration

**BDD:** [Feature file](../features/28-application-and-authorization-integration.feature)  
**Scenario count:** 35

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| AUTH-001 | P0 | Role-based access control (RBAC) |
| AUTH-002 | P0 | Attribute-based access control (ABAC) |
| AUTH-003 | P0 | Relationship-based access control (ReBAC) |
| AUTH-004 | P0 | Resource ownership validation |
| AUTH-005 | P0 | User-group membership |
| AUTH-006 | P0 | Role inheritance |
| AUTH-007 | P0 | Multiple assigned roles |
| AUTH-008 | P0 | Explicit deny precedence |
| AUTH-009 | P0 | Default-deny policy |
| AUTH-010 | P0 | Missing user identity |
| AUTH-011 | P0 | Unknown user identity |
| AUTH-012 | P0 | Tenant isolation |
| AUTH-013 | P0 | API route authorization |
| AUTH-014 | P0 | HTTP method authorization |
| AUTH-015 | P0 | Resource-level authorization |
| AUTH-016 | P0 | Field-level authorization |
| AUTH-017 | P0 | Time-based authorization |
| AUTH-018 | P0 | Location-based authorization |
| AUTH-019 | P0 | IP/CIDR-based authorization |
| AUTH-020 | P0 | Device compliance authorization |
| AUTH-021 | P0 | JWT claims authorization |
| AUTH-022 | P0 | Service-to-service authorization |
| AUTH-023 | P0 | Temporary access permissions |
| AUTH-024 | P0 | Access expiration |
| AUTH-025 | P0 | User permission revocation |
| AUTH-026 | P0 | Data filtering for authorized rows |
| AUTH-027 | P0 | Prevent cross-tenant data access |
| AUTH-028 | P0 | External entitlement lookup |
| AUTH-029 | P0 | API gateway integration |
| AUTH-030 | P0 | Envoy external authorization integration |
| AUTH-031 | P0 | Service mesh integration |
| AUTH-032 | P0 | Terraform configuration validation |
| AUTH-033 | P0 | CI/CD deployment policy validation |
| AUTH-034 | P0 | Cloud resource compliance validation |
| AUTH-035 | P0 | Authorization decision audit trail |

### AUTH-001 — Role-based access control (RBAC)
- **Given:** an enforcement integration with policy fixture for Role-based access control (RBAC) and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-002 — Attribute-based access control (ABAC)
- **Given:** an enforcement integration with policy fixture for Attribute-based access control (ABAC) and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-003 — Relationship-based access control (ReBAC)
- **Given:** an enforcement integration with policy fixture for Relationship-based access control (ReBAC) and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-004 — Resource ownership validation
- **Given:** an enforcement integration with policy fixture for Resource ownership validation and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-005 — User-group membership
- **Given:** an enforcement integration with policy fixture for User-group membership and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-006 — Role inheritance
- **Given:** an enforcement integration with policy fixture for Role inheritance and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-007 — Multiple assigned roles
- **Given:** an enforcement integration with policy fixture for Multiple assigned roles and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-008 — Explicit deny precedence
- **Given:** an enforcement integration with policy fixture for Explicit deny precedence and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-009 — Default-deny policy
- **Given:** an enforcement integration with policy fixture for Default-deny policy and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-010 — Missing user identity
- **Given:** an enforcement integration with policy fixture for Missing user identity and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-011 — Unknown user identity
- **Given:** an enforcement integration with policy fixture for Unknown user identity and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-012 — Tenant isolation
- **Given:** an enforcement integration with policy fixture for Tenant isolation and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-013 — API route authorization
- **Given:** an enforcement integration with policy fixture for API route authorization and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-014 — HTTP method authorization
- **Given:** an enforcement integration with policy fixture for HTTP method authorization and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-015 — Resource-level authorization
- **Given:** an enforcement integration with policy fixture for Resource-level authorization and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-016 — Field-level authorization
- **Given:** an enforcement integration with policy fixture for Field-level authorization and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-017 — Time-based authorization
- **Given:** an enforcement integration with policy fixture for Time-based authorization and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-018 — Location-based authorization
- **Given:** an enforcement integration with policy fixture for Location-based authorization and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-019 — IP/CIDR-based authorization
- **Given:** an enforcement integration with policy fixture for IP/CIDR-based authorization and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-020 — Device compliance authorization
- **Given:** an enforcement integration with policy fixture for Device compliance authorization and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-021 — JWT claims authorization
- **Given:** an enforcement integration with policy fixture for JWT claims authorization and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-022 — Service-to-service authorization
- **Given:** an enforcement integration with policy fixture for Service-to-service authorization and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-023 — Temporary access permissions
- **Given:** an enforcement integration with policy fixture for Temporary access permissions and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-024 — Access expiration
- **Given:** an enforcement integration with policy fixture for Access expiration and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-025 — User permission revocation
- **Given:** an enforcement integration with policy fixture for User permission revocation and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-026 — Data filtering for authorized rows
- **Given:** an enforcement integration with policy fixture for Data filtering for authorized rows and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-027 — Prevent cross-tenant data access
- **Given:** an enforcement integration with policy fixture for Prevent cross-tenant data access and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-028 — External entitlement lookup
- **Given:** an enforcement integration with policy fixture for External entitlement lookup and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-029 — API gateway integration
- **Given:** an enforcement integration with policy fixture for API gateway integration and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-030 — Envoy external authorization integration
- **Given:** an enforcement integration with policy fixture for Envoy external authorization integration and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-031 — Service mesh integration
- **Given:** an enforcement integration with policy fixture for Service mesh integration and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-032 — Terraform configuration validation
- **Given:** an enforcement integration with policy fixture for Terraform configuration validation and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-033 — CI/CD deployment policy validation
- **Given:** an enforcement integration with policy fixture for CI/CD deployment policy validation and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-034 — Cloud resource compliance validation
- **Given:** an enforcement integration with policy fixture for Cloud resource compliance validation and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned

### AUTH-035 — Authorization decision audit trail
- **Given:** an enforcement integration with policy fixture for Authorization decision audit trail and authorized and unauthorized requests
- **When:** submit both requests through the enforcement point
- **Then:** the authorized request succeeds, the unauthorized request is denied and no protected resource is returned
