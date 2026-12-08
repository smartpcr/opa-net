@opanet @ts_28 @integration @authorization
Feature: Application and authorization integration
  OpaNet acceptance scenarios for catalog TS-28. Coverage map: docs/test-scenarios/coverage-map.md
  Applications integrate through the embedding facade (RegoEngineBuilder -> RegoEngine -> PreparedQuery -> ResultSet).
  The scenarios evaluate app-shaped input against testdata/integration/authz; no ASP.NET Core handler is part of the
  product. Gateway, decision-log and data-filter integrations need excluded areas (D6) and are scope-gated.
  Envoy ext_authz and service-mesh integrations belong to opa-envoy-plugin, a separate product.

  Background:
    Given an engine built from testdata/integration/authz/app.rego and data.json with default options
    And users alice (tenant t1, department eng, clearance 3, role editor), bob (t1, eng, 1, reader), carol (t1, reader and billing), dave (t2, group finance), erin (t1, editor, blocked)

  @AUTH-001 @p0 @PAR-INT-09 @in-process @gate @new
  Scenario: AUTH-001 - Role-based access control (RBAC)
    When data.app.authz.allow is evaluated for "alice write docs", "bob write docs" and "bob read docs"
    Then the results are true, false and true
    And the false result is defined (ResultSet.Allowed false, IsUndefined false)

  @AUTH-002 @p0 @PAR-INT-09 @E2E-P4-01 @in-process @gate @new
  Scenario: AUTH-002 - Attribute-based access control (ABAC)
    When data.app.authz.allow is evaluated for "read" of a confidential doc in department eng by alice and by bob, and of a confidential doc in department sales by alice
    Then the results are true (clearance 3), false (clearance 1) and false (other department)

  @AUTH-003 @p0 @PAR-INT-10 @in-process @gate @new
  Scenario: AUTH-003 - Relationship-based access control (ReBAC)
    Given relations {"doc:d1": {"parent": ["folder:f1"]}} and viewers {"folder:f1": ["hank"]}
    When data.app.authz.allow is evaluated for "hank view doc:d1", "hank view doc:d2" and "ivan view doc:d1"
    Then the results are true, false and false
    And until PG-07 registers graph.reachable the engine build fails with OPA's undefined-function rego_type_error

  @AUTH-004 @p0 @PAR-INT-09 @in-process @gate @new
  Scenario: AUTH-004 - Resource ownership validation
    When data.app.authz.allow is evaluated for "bob update" a doc with owner "bob" and a doc with owner "alice"
    Then the results are true and false

  @AUTH-005 @p0 @PAR-INT-09 @in-process @gate @new
  Scenario: AUTH-005 - User-group membership
    When data.app.authz.allow is evaluated for "dave read invoices" and "dave read docs"
    Then the results are true (finance group grants billing) and false

  @AUTH-006 @p0 @PAR-INT-10 @in-process @gate @new
  Scenario: AUTH-006 - Role inheritance
    Given role_parents {"admin": ["editor"], "editor": ["reader"], "reader": []}, frank with role admin, and gina with role "a" in the cycle {"a": ["b"], "b": ["a"]}
    When data.app.authz.allow is evaluated for "frank read docs", "frank write docs" and "gina read docs"
    Then the results are true, true and false, and the cyclic evaluation terminates

  @AUTH-007 @p0 @PAR-INT-09 @in-process @gate @new
  Scenario: AUTH-007 - Multiple assigned roles
    When data.app.authz.allow is evaluated for "carol read invoices", "carol read docs" and "carol write docs"
    Then the results are true, true and false

  @AUTH-008 @p0 @PAR-INT-11 @in-process @gate @new
  Scenario: AUTH-008 - Explicit deny precedence
    When data.app.authz.decision is evaluated for "erin write docs"
    Then the result is {"allow": false, "reasons": ["user \"erin\" is blocked"]} although erin's editor role grants docs:write

  @AUTH-009 @p0 @PAR-INT-11 @in-process @gate @new
  Scenario: AUTH-009 - Default-deny policy
    When data.app.authz.decision is evaluated for "alice delete docs", which no rule grants
    Then the result is {"allow": false, "reasons": []}
    And the result set has exactly one result

  @AUTH-010 @p0 @PAR-INT-11 @in-process @gate @new
  Scenario: AUTH-010 - Missing user identity
    When data.app.authz.decision is evaluated with an input that has no "user" key
    Then the result is {"allow": false, "reasons": ["missing identity"]} and no exception is thrown

  @AUTH-011 @p0 @PAR-INT-11 @PAR-ENG-05 @in-process @gate @new
  Scenario: AUTH-011 - Unknown user identity
    When data.app.authz.decision is evaluated for "mallory read docs"
    Then the result is {"allow": false, "reasons": ["unknown user \"mallory\""]}

  @AUTH-012 @p0 @PAR-INT-12 @in-process @gate @new
  Scenario: AUTH-012 - Tenant isolation
    When data.app.authz.decision is evaluated for "alice read docs" with resource.tenant "t1" and with resource.tenant "t2"
    Then the first is allowed
    And the second is {"allow": false, "reasons": ["cross-tenant access"]}

  @AUTH-013 @p0 @PAR-ENG-05 @in-process @gate @planned
  Scenario: AUTH-013 - API route authorization
    Given the C# port of upstream's v1/test/authz workload with 1,000 tokens and 10, 100 and 1,000 paths
    When the "forbid path" and "allow" profiles are evaluated through a shared PreparedQuery
    Then "forbid path" returns false and every "allow" profile returns true

  @AUTH-014 @p0 @PAR-ENG-05 @in-process @gate @planned
  Scenario: AUTH-014 - HTTP method authorization
    Given the C# port of upstream's v1/test/authz workload
    When the "forbid method" profile is evaluated through a shared PreparedQuery
    Then it returns false while the same path with the allowed method returns true

  @AUTH-015 @p0 @PAR-INT-13 @in-process @gate @new
  Scenario: AUTH-015 - Resource-level authorization
    Given acl {"d1": ["alice", "bob"], "d2": ["alice"]}
    When data.app.authz.allow is evaluated for "bob read doc d1" and "bob read doc d2"
    Then the results are true and false

  @AUTH-016 @p0 @PAR-INT-13 @in-process @gate @new
  Scenario: AUTH-016 - Field-level authorization
    Given records.e1 {"name": "Eve", "title": "Engineer", "salary": 100000} and hana with role hr
    When data.app.authz.visible_record is evaluated for bob and for hana on record e1
    Then bob gets {"name": "Eve", "title": "Engineer"}
    And hana gets the full record including "salary": 100000

  @AUTH-017 @p0 @PAR-INT-14 @PAR-BI-07 @in-process @gate @new
  Scenario: AUTH-017 - Time-based authorization
    Given a rule allowing docs:write Monday to Friday 09:00-17:00 UTC
    When "alice write docs" is evaluated with EvalOptions.Now 2026-03-09T10:00:00Z, 2026-03-08T10:00:00Z and 2026-03-09T17:00:00Z
    Then the results are true, false (Sunday) and false (end of window)
    And until PG-08 registers the time builtins the engine build fails with OPA's undefined-function rego_type_error

  @AUTH-018 @p0 @PAR-INT-15 @in-process @gate @new
  Scenario: AUTH-018 - Location-based authorization
    Given allowed_countries ["NL", "DE"]
    When data.app.authz.decision is evaluated for "alice export docs" with context.country "NL", "US" and missing
    Then the first is allowed, the second is denied with reason "country \"US\" not allowed", and the third is denied with reason "missing country"

  @AUTH-019 @p0 @PAR-INT-16 @PAR-BI-10 @in-process @gate @new
  Scenario: AUTH-019 - IP/CIDR-based authorization
    Given AddNetBuiltins() and trusted_cidrs ["10.0.0.0/8", "2001:db8::/32"]
    When "alice admin docs" is evaluated with context.source_ip "10.1.2.3", "192.0.2.10", "2001:db8::1" and "not-an-ip"
    Then the results are true, false, true and false
    And with EvalOptions.StrictBuiltinErrors true the "not-an-ip" evaluation throws eval_builtin_error naming net.cidr_contains

  @AUTH-020 @p0 @PAR-INT-15 @in-process @gate @new
  Scenario: AUTH-020 - Device compliance authorization
    Given min_patch_level "2026-01"
    When "alice read docs" is evaluated with device {"managed": true, "disk_encrypted": true, "os_patch_level": "2026-02"}, then with disk_encrypted false, then with os_patch_level "2025-11"
    Then the first is allowed and the other two are denied with reason "device not compliant"

  @AUTH-021 @p0 @PAR-INT-17 @PAR-BI-09 @in-process @gate @new
  Scenario: AUTH-021 - JWT claims authorization
    Given AddCryptoBuiltins(), EvalOptions.Now 2026-03-09T10:00:00Z and HS256 tokens built at test time with a generated key stored in data.jwt.secret
    When "write docs" is evaluated with a valid editor token for alice, an expired token, a token with one changed signature byte, a token from issuer "https://evil.example.test" and a token signed with another key
    Then the valid token gives true and the four others give false without an exception
    And the expired token's decision reasons are ["invalid token"]

  @AUTH-022 @p0 @PAR-INT-15 @in-process @gate @new
  Scenario: AUTH-022 - Service-to-service authorization
    Given services.payments.callers {"spiffe://example.test/ns/prod/sa/orders": ["POST /charge"]}
    When data.app.authz.service_allow is evaluated for that SPIFFE id calling "POST /charge", the dev-namespace id calling "POST /charge", and the prod id calling "DELETE /charge"
    Then the results are true, false and false

  @AUTH-023 @p0 @PAR-INT-14 @in-process @gate @new
  Scenario: AUTH-023 - Temporary access permissions
    Given grants [{"user": "gina", "resource": "d9", "not_before": "2026-03-09T09:00:00Z", "expires": "2026-03-09T12:00:00Z"}]
    When "gina read doc d9" is evaluated with EvalOptions.Now 2026-03-09T08:59:59Z and 2026-03-09T10:00:00Z
    Then the results are false (not yet valid) and true

  @AUTH-024 @p0 @PAR-INT-14 @in-process @gate @new
  Scenario: AUTH-024 - Access expiration
    Given the AUTH-023 grant
    When "gina read doc d9" is evaluated with EvalOptions.Now 2026-03-09T12:00:00Z
    Then the result is false because "expires" is exclusive
    And evaluating twice with the same Now returns the same result

  @AUTH-025 @p0 @PAR-INT-18 @in-process @gate @new
  Scenario: AUTH-025 - User permission revocation
    Given engine A and its prepared query for data.app.authz.allow
    When engine B is built with user_roles.alice set to [] and both evaluate "alice write docs"
    Then B returns false and A's prepared query still returns true
    And 100 evaluations of a query prepared on B never return true for alice

  @AUTH-026 @p0 @PAR-CMP-01 @PAR-CMP-02 @container @ci-only @planned @scope-gated
  Scenario: AUTH-026 - Data filtering for authorized rows
    Given OpaNet.Server and PostgreSQL, MySQL and SQL Server containers seeded with upstream's fixture tables
    When POST /v1/compile/filters/include is sent with Accept for each SQL dialect and for UCAST
    Then each generated filter returns exactly the expected rows on its database, and identifiers are quoted

  @AUTH-027 @p0 @PAR-INT-12 @in-process @gate @new
  Scenario: AUTH-027 - Prevent cross-tenant data access
    Given rows r1 and r2 in tenant t1 and r3 and r4 in tenant t2
    When data.app.authz.visible_rows is evaluated for alice, dave, mallory, and alice with a spoofed input.tenant "t2"
    Then the results are ["r1", "r2"], ["r3", "r4"], [] and ["r1", "r2"]

  @AUTH-028 @p0 @PAR-INT-19 @PAR-BI-11 @in-process @gate @new
  Scenario: AUTH-028 - External entitlement lookup
    Given AddNetBuiltins with a stub HttpMessageHandler answering alice with 200 {"entitlements": ["reports:export"]}, bob with 404, and throwing for carol
    When "export reports" is evaluated for alice, bob and carol
    Then the results are true, false and false without an exception
    And the stub recorded exactly 3 GET requests, one per user URL

  @AUTH-029 @p0 @PAR-INT-20 @PAR-SRV-01 @process @ci-only @scope-gated
  Scenario: AUTH-029 - API gateway integration
    Given OpaNet.Server, a loopback backend that counts hits, and a loopback YARP gateway that asks POST /v1/data/httpapi/authz/allow before forwarding
    When alice requests /finance/salary/alice, bob requests /finance/salary/alice, and alice requests again after the server stops
    Then the responses are 200 with the backend body, 403, and 503
    And the backend hit count is 1

  @AUTH-030 @p0 @na
  Scenario: AUTH-030 - Envoy external authorization integration
    Given the behavior is not applicable to OpaNet: Envoy ext_authz is served by opa-envoy-plugin, a separate Go product; an embedder can host the facade behind its own ext_authz service

  @AUTH-031 @p0 @na
  Scenario: AUTH-031 - Service mesh integration
    Given the behavior is not applicable to OpaNet: service-mesh integration depends on opa-envoy-plugin, a separate Go product; the policy contract is AUTH-022

  @AUTH-032 @p0 @PAR-INT-21 @local-fs @gate @new
  Scenario: AUTH-032 - Terraform configuration validation
    Given a terraform show -json plan creating aws_s3_bucket.logs with acl "public-read" and aws_s3_bucket.data with acl "private"
    When data.terraform.deny is evaluated with the plan as input
    Then the result is exactly {"aws_s3_bucket.logs must not be public"}

  @AUTH-033 @p0 @PAR-INT-21 @E2E-P5-07 @local-fs @gate @new
  Scenario: AUTH-033 - CI/CD deployment policy validation
    Given deploy.json {"environment": "prod", "approvals": []} and a copy with approvals ["lead"] in TempDirFixture
    When "opanet eval --fail-defined -d cicd/ -i <deploy file> 'data.cicd.deny[_]'" runs for each
    Then the unapproved deploy exits 1 and stdout contains "deployment to prod requires 1 approval"
    And the approved deploy exits 0 with output {}

  @AUTH-034 @p0 @PAR-INT-21 @local-fs @gate @new
  Scenario: AUTH-034 - Cloud resource compliance validation
    Given resources.json with storage account st1 (supportsHttpsTrafficOnly false, minimumTlsVersion "TLS1_0") and a compliant st2
    When data.cloud.deny is evaluated with the resources as input
    Then the result is exactly {"storage account \"st1\" must require HTTPS", "storage account \"st1\" must use TLS1_2"}

  @AUTH-035 @p0 @PAR-OBS-06 @PAR-OBS-07 @process @ci-only @planned @scope-gated
  Scenario: AUTH-035 - Authorization decision audit trail
    Given OpaNet.Server with console decision logs, labels.env "test", and a remote log service with mask and drop policies
    When decisions are requested
    Then each decision is logged once with decision_id (also in the response), path, input, result and timestamp, with masked fields removed and dropped paths absent
