@opanet @ts_06 @management @policy-management
Feature: Policy management
  OpaNet acceptance scenarios for catalog TS-06. Coverage map: docs/test-scenarios/coverage-map.md
  OpaNet has no REST policies API (scope-gated, PAR-SRV-04). Policies are managed as workspace files in the
  designer host (/api/v1/workspaces/{ws}/files) and, for embedders, by building a new RegoEngine.

  Background:
    Given the source S1 is "package example" followed by "allow := true"

  @POL-001 @p0 @E2E-P7-11 @PAR-SRV-04 @PAR-DES-01 @designer-host @local-fs @gate @new
  Scenario: POL-001 - Create new policy
    Given DesignerHostFactory with default options and an empty HostWorkspace "{ws}"
    When PUT /api/v1/workspaces/{ws}/files/example.rego is sent with S1
    Then the response is 201 with an etag E1
    And GET /api/v1/workspaces/{ws}/files lists "example.rego" with etag E1 exactly once
    And POST /api/v1/eval {"workspaceId": "{ws}", "query": "data.example.allow"} returns 200 with results[0] = true

  @POL-002 @p0 @PAR-SRV-04 @PAR-DES-01 @designer-host @local-fs @gate @new
  Scenario: POL-002 - Retrieve policy by ID
    Given "example.rego" was saved in workspace "{ws}" with S1 and etag E1
    When GET /api/v1/workspaces/{ws}/files/example.rego is sent
    Then the response is 200 with Content-Type "text/plain" and ETag E1
    And the body is byte-equal to S1

  @POL-003 @p0 @E2E-P7-11 @PAR-SRV-04 @designer-host @local-fs @gate @existing
  Scenario: POL-003 - List all policies
    Given "authz.rego" was saved twice in workspace "{ws}", the second time with If-Match E1 giving etag E2
    When GET /api/v1/workspaces/{ws}/files is sent
    Then the listing holds exactly one entry, "authz.rego" with etag E2

  @POL-004 @p0 @E2E-P7-11 @PAR-SRV-04 @PAR-DES-01 @designer-host @local-fs @gate @new
  Scenario: POL-004 - Update existing policy
    Given "example.rego" was saved in workspace "{ws}" with S1 and etag E1
    When PUT /api/v1/workspaces/{ws}/files/example.rego is sent with If-Match E1 and "allow := false"
    Then the response is 200 with a new etag E2
    And POST /api/v1/eval {"workspaceId": "{ws}", "query": "data.example.allow"} returns results[0] = false
    And a further PUT with the stale If-Match E1 returns 412 "opanet_etag_mismatch"

  @POL-005 @p0 @E2E-P7-13 @PAR-SRV-04 @PAR-DES-01 @designer-host @local-fs @gate @new
  Scenario: POL-005 - Delete policy
    Given "example.rego" with S1 and "lib.rego" with "package lib" and "ok := true" are saved in workspace "{ws}"
    When DELETE /api/v1/workspaces/{ws}/files/example.rego is sent with the current If-Match etag
    Then the response is 200 and GET of the same path returns 404
    And POST /api/v1/eval for "data.example.allow" with workspaceId "{ws}" returns 200 with results []
    And "data.lib.ok" still evaluates to true

  @POL-006 @p0 @E2E-P4-02 @PAR-SRV-04 @PAR-EMB-06 @in-process @gate @new
  Scenario: POL-006 - Reject syntactically invalid policy
    Given engine A built from "example.rego" = S1 and its prepared query "data.example.allow"
    When a new builder adds "example.rego" = "package example" followed by "allow if {" and Build() is called
    Then RegoCompileException is thrown with Errors[0].Code "rego_parse_error" located in "example.rego"
    And engine A's prepared query still returns true

  @POL-007 @p0 @E2E-P4-02 @PAR-SRV-04 @PAR-EMB-06 @in-process @gate @new
  Scenario: POL-007 - Reject policy with compilation errors
    Given engine A built from "example.rego" = S1 and its prepared query "data.example.allow"
    When a new builder adds "example.rego" = "package example" followed by "allow if { x > 1 }" and Build() is called
    Then RegoCompileException is thrown with code "rego_unsafe_var_error" and message "var x is unsafe"
    And engine A's prepared query still returns true

  @POL-008 @p0 @E2E-P4-10 @PAR-EMB-06 @in-process @gate @new
  Scenario: POL-008 - Reject conflicting policy
    Given engine A built from "example.rego" = S1
    When a new builder adds "example.rego" = S1 and "conflict.rego" = "package example" followed by "allow contains 1"
    Then Build() throws RegoCompileException with code "rego_type_error" and message "conflicting rules data.example.allow found"
    And adding "example.rego" twice to one builder throws ArgumentException "A module named 'example.rego' was already added."
    And engine A's prepared query still returns true

  @POL-009 @p1 @E2E-P7-13 @PAR-SRV-04 @designer-host @local-fs @gate @existing
  Scenario: POL-009 - Retrieve nonexistent policy
    Given "authz.rego" was saved in workspace "{ws}" and then deleted with If-Match
    When GET /api/v1/workspaces/{ws}/files/authz.rego is sent
    Then the response is 404
    And DiskPath/authz.rego does not exist

  @POL-010 @p1 @PAR-SRV-04 @PAR-DES-01 @designer-host @local-fs @gate @new
  Scenario: POL-010 - Delete nonexistent policy
    Given an empty HostWorkspace "{ws}"
    When DELETE /api/v1/workspaces/{ws}/files/never.rego is sent
    Then the response is 404
    And no file named "never.rego" exists under DiskPath

  @POL-011 @p0 @E2E-P4-05 @PAR-CON-01 @in-process @designer-host @gate @new
  Scenario: POL-011 - Update policy while queries are running
    Given engine A from "package d" with "decision := {\"rev\": \"r1\", \"v\": data.cfg.v}" and data {"cfg": {"v": "r1"}}
    And engine B from the same module and data with "r2" in place of "r1"
    And a volatile reference holding A's prepared query "data.d.decision"
    When 8 tasks evaluate through the reference 1,000 times each and the reference is swapped to B after 2,000 evaluations
    Then every result is exactly {"rev": "r1", "v": "r1"} or {"rev": "r2", "v": "r2"}
    And no task sees "r1" after it has seen "r2"
    And 8 concurrent designer evals with workspaceId "{ws}" during 100 PUTs that replace "d.rego" return only 200 with a complete decision

  @POL-012 @p0 @PAR-SRV-04 @PAR-EMB-06 @in-process @gate @new
  Scenario: POL-012 - Preserve previous policy after failed update
    Given engine A built from "example.rego" = S1
    When rebuilds fail in turn with a parse error, an unsafe variable and a conflicting rule
    Then after each failure engine A's prepared query "data.example.allow" returns true
    And A.Policy lists exactly the original modules with their original text

  @POL-013 @p0 @PAR-EMB-06 @in-process @gate @new
  Scenario: POL-013 - Delete policy with dependent rules
    Given "lib.rego" = "package lib" with "helper(x) := x" and "ok := true"
    And "use.rego" = "package use" with "r := data.lib.helper(1)"
    And "use2.rego" = "package use2" with "r := data.lib.ok"
    When a builder adds "use.rego" without "lib.rego" and Build() is called
    Then RegoCompileException is thrown with code "rego_type_error" and message "undefined function data.lib.helper"
    And a builder with "use2.rego" but without "lib.rego" builds, and "data.use2.r" is undefined

  @POL-014 @p0 @E2E-P4-16 @E2E-P4-07 @PAR-ENG-01 @in-process @gate @existing
  Scenario: POL-014 - Load multiple policy modules
    Given every vendored v1 conformance case, including cases with several modules in different packages
    When the conformance runner evaluates each case through RegoEngineBuilder.AddModule and PreparedQuery
    Then no case fails unclassified
    And every multi-module case whose modules reference each other across packages passes

  @POL-015 @p0 @PAR-SRV-02 @PAR-SRV-15 @process @ci-only @scope-gated
  Scenario: POL-015 - Enforce bundle-managed policy ownership
    Given "opanet run --server --addr 127.0.0.1:0" with bundle "b" (roots ["example"]) serving "example/policy.rego" = S1
    When PUT /v1/policies/example/policy.rego is sent with "allow := false"
    And DELETE /v1/policies/example/policy.rego is sent
    And PUT /v1/policies/extra is sent with "package example.extra" and "p := 1"
    Then each response is 400 with OPA's error naming bundle "b"
    And GET /v1/data/example/allow still returns true
    And PUT /v1/policies/other with "package other" returns 200
