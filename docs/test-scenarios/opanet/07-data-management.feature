@opanet @ts_07 @management @data-management
Feature: Data management
  OpaNet acceptance scenarios for catalog TS-07. Coverage map: docs/test-scenarios/coverage-map.md
  OPA's data API (/v1/data writes) belongs to the excluded server (D6, PG-25): those scenarios run against the
  published OpaNet.Server started by the common setup of upstream-e2e-scenarios.md section 2.8 and are scope-gated.
  In OpaNet today, data is loaded once per engine build (AddData, -d, bundle data) and changed by rebuilding.

  @DAT-001 @p0 @PAR-SRV-02 @process @ci-only @planned @scope-gated
  Scenario: DAT-001 - Create data document
    Given OpaNet.Server running on 127.0.0.1:0 with no document at /example
    When the test sends PUT /v1/data/example with {"a":1,"items":[1,2]}
    Then the response is 204
    And GET /v1/data/example returns {"result": {"a":1,"items":[1,2]}}

  @DAT-002 @p0 @PAR-SRV-01 @process @ci-only @planned @scope-gated
  Scenario: DAT-002 - Retrieve data document
    Given OpaNet.Server started with a data file holding /example = {"a":1,"items":[1,2]}
    When the test sends GET /v1/data/example
    Then the response is 200 with {"result": {"a":1,"items":[1,2]}}, equal to upstream's body

  @DAT-003 @p0 @PAR-SRV-16 @process @ci-only @scope-gated
  Scenario: DAT-003 - Replace data document
    Given OpaNet.Server with /example = {"a":1,"items":[1,2]}
    When the test sends PUT /v1/data/example with {"b":2}
    Then GET /v1/data/example returns exactly {"b":2}
    And GET /v1/data/example/a returns {} with no result key

  @DAT-004 @p0 @PAR-SRV-02 @process @ci-only @planned @scope-gated
  Scenario: DAT-004 - Delete data document
    Given OpaNet.Server with /example = {"a":1,"items":[1,2]}
    When the test sends DELETE /v1/data/example
    Then the response is 204
    And GET /v1/data/example returns {} with no result key

  @DAT-005 @p0 @PAR-SRV-02 @process @ci-only @planned @scope-gated
  Scenario: DAT-005 - Patch data using JSON Patch
    Given OpaNet.Server with /example = {"a":1,"items":[1,2]}
    When the test sends PATCH /v1/data/example with [{"op":"replace","path":"/a","value":5}]
    Then the response is 204
    And GET /v1/data/example returns {"a":5,"items":[1,2]}

  @DAT-006 @p0 @PAR-SRV-16 @process @ci-only @scope-gated
  Scenario: DAT-006 - Add nested object
    Given OpaNet.Server with /example = {"a":1,"items":[1,2]}
    When the test sends PATCH /v1/data/example with [{"op":"add","path":"/nested","value":{"k":"v"}}]
    Then GET /v1/data/example returns {"a":1,"items":[1,2],"nested":{"k":"v"}}

  @DAT-007 @p0 @PAR-SRV-16 @process @ci-only @scope-gated
  Scenario: DAT-007 - Update nested array
    Given OpaNet.Server with /example = {"a":1,"items":[1,2]}
    When the test sends PATCH /v1/data/example with [{"op":"replace","path":"/items/1","value":9}]
    Then GET /v1/data/example/items returns [1,9]

  @DAT-008 @p0 @PAR-SRV-16 @process @ci-only @scope-gated
  Scenario: DAT-008 - Remove nested value
    Given OpaNet.Server with /example = {"a":1,"items":[1,2],"nested":{"k":"v","j":"w"}}
    When the test sends PATCH /v1/data/example with [{"op":"remove","path":"/nested/k"}]
    Then GET /v1/data/example returns {"a":1,"items":[1,2],"nested":{"j":"w"}}

  @DAT-009 @p0 @PAR-SRV-01 @process @ci-only @planned @scope-gated
  Scenario: DAT-009 - Handle nonexistent data path
    Given OpaNet.Server with /example = {"a":1,"items":[1,2]}
    When the test sends GET /v1/data/missing
    Then the response is 200 with the body {} and no result key, as upstream

  @DAT-010 @p0 @PAR-SRV-17 @process @ci-only @scope-gated
  Scenario: DAT-010 - Reject invalid JSON
    Given OpaNet.Server with /example = {"a":1,"items":[1,2]}
    When the test sends PUT /v1/data/example with the body {"a":
    Then the response is 400 with error code "invalid_parameter"
    And GET /v1/data/example still returns {"a":1,"items":[1,2]}

  @DAT-011 @p0 @PAR-SRV-17 @process @ci-only @scope-gated
  Scenario: DAT-011 - Reject invalid patch operation
    Given OpaNet.Server with /example = {"a":1,"items":[1,2]}
    When the test sends PATCH /v1/data/example with [{"op":"frobnicate","path":"/a"}]
    Then the response is 400 with error code "invalid_parameter"
    And GET /v1/data/example still returns {"a":1,"items":[1,2]}

  @DAT-012 @p0 @PAR-SRV-17 @process @ci-only @scope-gated
  Scenario: DAT-012 - Atomic multi-operation patch
    Given OpaNet.Server with /example = {"a":1,"items":[1,2]}
    When the test sends PATCH /v1/data/example with [{"op":"replace","path":"/a","value":2},{"op":"remove","path":"/missing"}]
    Then the response is 404 with error code "resource_not_found"
    And GET /v1/data/example/a still returns 1, so the first operation was not committed

  @DAT-013 @p0 @PAR-SRV-17 @process @ci-only @scope-gated
  Scenario: DAT-013 - Roll back failed update
    Given OpaNet.Server with /example = {"a":1,"items":[1,2]} and policy "a := data.example.a" in package x
    When each of the three rejected writes of DAT-010 to DAT-012 has been sent
    Then GET /v1/data/example returns {"a":1,"items":[1,2]}
    And POST /v1/data/x/a returns {"result": 1}

  @DAT-014 @p0 @PAR-SRV-18 @process @ci-only @scope-gated
  Scenario: DAT-014 - Prevent conflicts with virtual documents
    Given OpaNet.Server with policy "package example.rules" and "allow := true"
    When the test sends PUT /v1/data/example/rules with {"allow": false}
    Then the response is 400 with upstream's error naming the conflicting path
    And POST /v1/data/example/rules/allow still returns {"result": true}

  @DAT-015 @p0 @PAR-SRV-02 @E2E-P5-03 @process @ci-only @planned @scope-gated
  Scenario: DAT-015 - Prevent modification of bundle-owned data
    Given OpaNet.Server serving a bundle with roots ["app"]
    When the test sends PUT /v1/data/app/x with 1
    Then the response is 400 with upstream's bundle-root error
    And offline, a bundle whose data lies outside its roots is rejected at load with "opanet_invalid_bundle" (E2E-P5-03)

  @DAT-016 @p1 @PAR-STO-02 @local-fs @gate @new
  Scenario: DAT-016 - Load large data document
    Given a data.json with 100,000 users {"id": "u<i>", "roles": ["r<i mod 10>"]} in TempDirFixture and the same data as a bundle
    When it is loaded with AddData, with "opanet eval -d data.json" and with "opanet eval -b bundle/"
    Then each returns [100000, "u99999", 10000] for the user count, the last id and the "r3" count
    And the LoadLargeData benchmark records load times without a threshold

  @DAT-017 @p0 @PAR-EMB-07 @PAR-SRV-02 @local-fs @gate @new
  Scenario: DAT-017 - Evaluate updated data immediately
    Given engine E1 built with data {"example": {"a": 1}} and module "allow if data.example.a == 2", and its prepared query Q1
    When engine E2 is built from the same module with data {"example": {"a": 2}} and prepared as Q2
    Then Q2 returns true on its first evaluation
    And Q1 still returns undefined, because an engine is an immutable snapshot
    And two "opanet eval -d" runs around a rewrite of data.json print undefined and then true

  @DAT-018 @p0 @PAR-SRV-19 @E2E-P1-14 @process @ci-only @scope-gated
  Scenario: DAT-018 - Read consistency during data update
    Given OpaNet.Server with /example = {"v":0,"items":[0,0]} and policy "consistent if data.example.items == [data.example.v, data.example.v]"
    When one writer PUTs {"v":n,"items":[n,n]} for n = 1 to 500 while 8 readers GET /v1/data/example and POST /v1/data/x/consistent
    Then every GET satisfies items == [v, v] and every decision is true
    And the v values seen by each reader never decrease
