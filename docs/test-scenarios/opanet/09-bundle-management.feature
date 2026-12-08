@opanet @ts_09 @management @bundles
Feature: Bundle management
  OpaNet acceptance scenarios for catalog TS-09. Coverage map: docs/test-scenarios/coverage-map.md
  Local bundle reading, writing, roots, signing and delta are in scope (OpaNet.Bundles, opanet build/eval -b).
  Bundle download, polling, persistence, OCI and live activation are agent features, scope-gated by D6 (PG-29).
  An embedder "activates" a revision by building a new RegoEngine from it.

  @BND-001 @p0 @E2E-P5-05 @E2E-P5-12 @local-fs @gate @existing
  Scenario: BND-001 - Load local bundle
    Given a TempDirFixture with bundle directory "policy/" and the same bundle written as "bundle.tar.gz"
    When each is loaded with DirectoryBundleSource and TarGzBundleSource and "data.authz.allow" is evaluated with {"user":{"admin":true}}
    Then both return true
    And "opanet eval -b bundle.tar.gz -i input.json data.authz.allow --format json" prints the same output as "opanet eval -d policy/"

  @BND-002 @p0 @PAR-CP-01 @loopback-http @process @ci-only @planned @scope-gated
  Scenario: BND-002 - Download remote bundle
    Given a bundle built by "opanet build" served by a loopback bundle service on 127.0.0.1:0
    And "opanet run --server" configured with services.s.url and bundles.b.resource
    When the test polls /health?bundles and then requests decisions
    Then /health?bundles becomes 200 and decisions match the bundle
    And the JSON log has exactly one "Bundle loaded and activated successfully" entry

  @BND-003 @p0 @E2E-P5-12 @local-fs @gate @existing
  Scenario: BND-003 - Load policy-only bundle
    Given a TempDirFixture with "policy/authz.rego" and no data file
    When "opanet build -b policy/ -o bundle.tar.gz" runs and then "opanet eval -b bundle.tar.gz -i input.json data.authz.allow --format json"
    Then the archive's .manifest has rego_version 2
    And the eval output equals that of "opanet eval -d policy/ -i input.json data.authz.allow --format json"

  @BND-004 @p0 @E2E-P5-04 @in-process @gate @existing
  Scenario: BND-004 - Load data-only bundle
    Given an in-memory bundle with only "authz/data.yaml" containing "admins: [alice]"
    When the bundle is added with AddBundle and "data.authz.admins" is evaluated
    Then the result is ["alice"]

  @BND-005 @p0 @E2E-P5-02 @E2E-P5-05 @in-process @gate @existing
  Scenario: BND-005 - Load combined policy and data bundle
    Given a bundle with "authz.rego", data.json {"admins":["alice"]} at "/authz" and manifest {"revision":"r1","roots":["authz"],"rego_version":2}
    When it is written with BundleWriter to a MemoryStream and read back through TarGzBundleSource
    Then modules, data and manifest equal the originals
    And writing the same bundle twice produces byte-identical archives

  @BND-006 @p0 @PAR-BND-06 @PAR-BND-08 @in-process @local-fs @gate @new
  Scenario: BND-006 - Load multiple independent bundles
    Given bundle "a/" with roots ["a"], "package a", "allow if data.a.x == 1" and data {"x": 1}
    And bundle "b/" with roots ["b"], "package b", "allow if data.b.y == 2" and data {"y": 2}
    When "opanet eval -b a/ -b b/ '[data.a.allow, data.b.allow]' --format json" runs
    And a builder evaluates the same query after AddBundle(a) and AddBundle(b)
    Then both results are [true, true] and the CLI exits 0

  @BND-007 @p0 @E2E-P5-01 @PAR-BND-09 @in-process @gate @new
  Scenario: BND-007 - Validate bundle manifest
    Given a manifest {"revision":"r1","roots":["x"],"rego_version":1,"metadata":{"k":"v"}}
    When it is read with BundleReader.Read
    Then Revision is "r1", Roots is ["x"], RegoVersion is V1 and Metadata is {"k":"v"}
    And the manifests [1], {"rego_version": 3} and {"revision":"a","revision":"b"} fail with "opanet_invalid_bundle"
    And their messages contain ".manifest must be a JSON object", "rego_version 3 is not supported; use 1 or 2" and ".manifest is invalid"

  @BND-008 @p0 @E2E-P5-03 @in-process @gate @existing
  Scenario: BND-008 - Validate bundle roots
    Given a manifest with roots ["authz"] and a data.json placed at "/other"
    When the bundle is read
    Then reading fails with an error naming "/other" and the declared roots

  @BND-009 @p0 @PAR-BND-08 @in-process @local-fs @gate @new
  Scenario: BND-009 - Reject overlapping bundle roots
    Given bundle "a/" with roots ["a"] and bundle "c/" with roots ["a/sub"]
    When "opanet eval -b a/ -b c/ 'data.a'", "opanet build -b a/ -b c/ -o out.tar.gz" and AddBundle(a).AddBundle(c).Build() run
    Then each fails with "opanet_invalid_bundle" whose message contains "overlapped roots", "'a'" and "'a/sub'"
    And the CLI runs exit 1, print no result and write no "out.tar.gz"
    And a single manifest {"roots": ["a", "a/b"]} is rejected with "manifest has overlapped roots: 'a' and 'a/b'"

  @BND-010 @p0 @E2E-P5-02 @PAR-CP-02 @PAR-OBS-10 @PAR-BND-06 @loopback-http @process @ci-only @planned @scope-gated
  Scenario: BND-010 - Validate bundle revision
    Given "opanet run --server" polling a loopback bundle service with status.console=true, active revision "r1"
    When the service publishes revision "r2"
    Then "r2" activates and the next status report names revision "r2" with its activation time
    And locally "opanet build --revision r2" writes a manifest whose revision is "r2" and BundleReader reads it back

  @BND-011 @p0 @PAR-CON-02 @in-process @gate @new
  Scenario: BND-011 - Activate updated bundle atomically
    Given bundle r1 with revision "r1", "decision := {\"rev\": \"r1\", \"v\": data.app.v}" and data {"app": {"v": "r1"}}
    And bundle r2 identical except "r2" in all three places
    And a volatile reference to the prepared "data.app.decision" of an engine built with AddBundle(r1)
    When 8 tasks evaluate through the reference while another task builds the r2 engine and swaps the reference
    Then every result is exactly {"rev":"r1","v":"r1"} or {"rev":"r2","v":"r2"}
    And no task sees "r1" after "r2"

  @BND-012 @p0 @PAR-BND-09 @in-process @local-fs @gate @new
  Scenario: BND-012 - Reject corrupt archive
    Given an engine R1 built from a valid bundle whose "data.x.allow" is true
    And a zero-byte archive, a file containing the ASCII text "not a gzip", and the first half of a valid archive
    When each is opened with TarGzBundleSource and passed to "opanet eval -b <file> data.x.allow"
    Then each fails with "opanet_invalid_bundle" and a message containing "is not a valid .tar.gz"
    And each CLI run exits 1 and prints no result
    And R1 still evaluates "data.x.allow" to true

  @BND-013 @p0 @PAR-BND-06 @PAR-BND-09 @in-process @local-fs @gate @new
  Scenario: BND-013 - Reject invalid Rego in bundle
    Given a bundle whose "x/policy.rego" is "package x" followed by "allow if {"
    And a bundle whose policy is "allow if { y > 1 }"
    When each is read with BundleReader.Read and passed to "opanet eval -b"
    Then the first fails with RegoCompileException "rego_parse_error" located in "x/policy.rego"
    And the second fails with "rego_unsafe_var_error" "var y is unsafe"
    And each CLI run exits 1 and an engine built earlier from a valid revision still decides true

  @BND-014 @p0 @PAR-CP-05 @loopback-http @process @ci-only @planned @scope-gated
  Scenario: BND-014 - Preserve last valid bundle after failure
    Given "opanet run --server" with signing.keyid and a public key, polling a loopback bundle service
    When the service serves a correctly signed bundle and then a tampered one
    Then the first activates
    And the second is rejected with the digest error and the first stays active

  @BND-015 @p1 @PAR-CP-10 @loopback-http @process @ci-only @scope-gated
  Scenario: BND-015 - Download timeout
    Given "opanet run --server" with services.s.response_header_timeout_seconds=1 and revision r1 active
    When the loopback bundle service holds its next response for 5 s
    Then the request is abandoned after 1 s (within 0.5 s) and logged as a download error
    And GET /v1/data/app/allow keeps returning true

  @BND-016 @p1 @PAR-CP-10 @loopback-http @process @ci-only @scope-gated
  Scenario: BND-016 - Retry failed download
    Given "opanet run --server" polling with min_delay_seconds=1 and max_delay_seconds=2, revision r1 active
    When the bundle service answers 500 twice and then serves r2 with "allow := false"
    Then each 500 is logged and retried with upstream's backoff, never later than max_delay_seconds
    And GET /v1/data/app/allow returns false within 3 s of r2 being served

  @BND-017 @p0 @PAR-CP-10 @loopback-http @process @ci-only @scope-gated
  Scenario: BND-017 - Bundle server unavailable
    Given "opanet run --server" with revision r1 active from a loopback bundle service
    When the service stops listening for 5 s
    Then connection errors are logged and retried
    And GET /v1/data/app/allow returns true throughout and /health?bundles stays 200

  @BND-018 @p1 @PAR-CP-02 @loopback-http @process @ci-only @planned @scope-gated
  Scenario: BND-018 - Handle HTTP 304 and ETag
    Given "opanet run --server" polling a loopback bundle service with min_delay_seconds=1 and max_delay_seconds=2
    When the service answers the second request with 304
    Then that request carried If-None-Match with the first response's ETag
    And the bundle is kept and "not modified" is logged

  @BND-019 @p1 @PAR-CP-02 @PAR-CP-10 @loopback-http @process @ci-only @scope-gated
  Scenario: BND-019 - Polling interval correctness
    Given "opanet run --server" polling with min_delay_seconds=1 and max_delay_seconds=2
    When the loopback bundle service records the time of every request for 10 polls
    Then every interval between consecutive requests lies within 1 s and 2.5 s

  @BND-020 @p1 @PAR-CP-02 @loopback-http @process @ci-only @planned @scope-gated
  Scenario: BND-020 - Long-polling behavior
    Given "opanet run --server" with long_polling_timeout_seconds=10
    When the bundle service holds a request and then publishes a new revision
    Then the request carries "Prefer: wait=10"
    And the new revision activates as soon as the service responds

  @BND-021 @p0 @PAR-CP-01 @PAR-CP-11 @loopback-http @process @ci-only @scope-gated
  Scenario: BND-021 - Snapshot bundle activation
    Given "opanet run --server" with r1 active (roots ["app"], data {"app": {"a": 1, "b": 2}}) and {"z": 9} written to /v1/data/other
    When the bundle service publishes r2 with data {"app": {"a": 3}}
    Then GET /v1/data/app returns {"a": 3}
    And GET /v1/data/other still returns {"z": 9}

  @BND-022 @p0 @PAR-BND-04 @in-process @gate @planned
  Scenario: BND-022 - Delta bundle activation
    Given a base bundle and a delta bundle whose patch.json adds, replaces and removes values under the roots
    When the delta is applied to the base through the bundle API
    Then the data reflects the three operations and nothing outside them changes

  @BND-023 @p0 @PAR-BND-04 @PAR-BND-10 @in-process @gate @new
  Scenario: BND-023 - Reject invalid delta bundle
    Given base bundle r1 with roots ["app"] and data {"app": {"a": 1, "list": [1, 2]}}
    When deltas with an unknown "move" operation, an upsert followed by a remove of "/app/missing", a policy file, and a non-JSON patch.json are applied
    Then each is rejected with OPA's error text for that case
    And after each rejection the data is {"app": {"a": 1, "list": [1, 2]}} with revision r1 and "data.app.n" undefined
    And a valid replace of "/app/a" with 2 applied afterwards gives {"app": {"a": 2, "list": [1, 2]}}

  @BND-024 @p0 @PAR-BND-01 @local-fs @golden @gate @planned
  Scenario: BND-024 - Bundle signature verification
    Given a bundle directory and an RSA key pair generated at test time
    When "opanet sign bundle/ --signing-key priv.pem --signing-alg RS256 --bundle" runs, then "opanet eval -b bundle/ --verification-key pub.pem data.x.allow"
    Then .signatures.json has upstream's JWS structure with SHA-256 file hashes
    And verification succeeds and the decision is printed

  @BND-025 @p0 @PAR-BND-03 @in-process @gate @planned
  Scenario: BND-025 - Reject unsigned bundle when signing required
    Given a verification configuration with only a "signing" block
    When an unsigned copy of a signed bundle is read with that configuration
    Then reading fails because a signing block alone requires signatures

  @BND-026 @p0 @PAR-BND-01 @PAR-CP-05 @local-fs @golden @gate @planned
  Scenario: BND-026 - Reject tampered signed bundle
    Given a bundle signed with "opanet sign" and its public key
    When one byte of a .rego file is changed and "opanet eval -b bundle/ --verification-key pub.pem data.x.allow" runs
    Then verification fails with OPA's digest-mismatch error
    And no decision is printed

  @BND-027 @p1 @PAR-BND-01 @PAR-BND-11 @local-fs @gate @new
  Scenario: BND-027 - Bundle signing key rotation
    Given RSA key pairs k1 and k2 generated at test time, bundle r1 signed with k1 and claims {"keyid":"k1"}, and r2 signed with k2 and {"keyid":"k2"}
    When "opanet eval -b r2/ --verification-key k2.pub --verification-key-id k2 data.x.allow" runs
    Then the decision is printed and the exit code is 0
    And the same command on r1 exits 1 with "verification key corresponding to ID k1 not found"
    And r2 verified with key id k2 mapped to k1.pub exits 1 with OPA's signature-verification error

  @BND-028 @p0 @PAR-CP-04 @loopback-http @process @ci-only @planned @scope-gated
  Scenario: BND-028 - Persist downloaded bundle to disk
    Given "opanet run --server" with bundles.b.persist=true and a persistence_directory
    When the downloaded bundle activates
    Then the persistence directory holds the activated bundle

  @BND-029 @p0 @PAR-CP-04 @loopback-http @process @ci-only @planned @scope-gated
  Scenario: BND-029 - Restore persisted bundle after restart
    Given the server from BND-028 with the bundle persisted
    When the server stops, the bundle service is stopped, and the server starts again
    Then decisions are served from the persisted bundle immediately after restart

  @BND-030 @p0 @PAR-CP-11 @loopback-http @process @ci-only @scope-gated
  Scenario: BND-030 - Activate previous revision for rollback
    Given "opanet run --server" that activated r1 and then r2 from a loopback bundle service
    When the service republishes r1
    Then GET /v1/data/app returns r1's data {"a": 1, "b": 2}
    And the bundle revision reported with ?provenance is "r1"

  @BND-031 @p1 @PAR-CP-01 @PAR-PERF-02 @in-process @local-fs @ci-only @new
  Scenario: BND-031 - Large bundle download and activation
    Given a deterministic bundle with 2,000 modules and a 50 MB data.json written to TempDirFixture as "large.tar.gz"
    When LargeBundleBenchmarks.ReadAndBuild runs in the benchmarks CI job and once in BenchmarkSmokeTests on the gate
    Then the smoke engine evaluates "data.p1999.allow" with input {"n": 1999} to true
    And the CI artifact records mean time, allocated bytes and peak working set without a threshold

  @BND-032 @p0 @PAR-CON-02 @in-process @gate @new
  Scenario: BND-032 - Bundle activation during continuous queries
    Given 8 tasks evaluating "data.app.decision" continuously through a shared reference to the r1 engine
    When the r2 engine is built on another task and swapped in after 2,000 evaluations
    Then every result is a complete r1 or r2 decision, never mixed, undefined or an exception
    And both revisions are observed

  @BND-033 @p0 @PAR-SEC-01 @local-fs @gate @new
  Scenario: BND-033 - Malicious archive paths
    Given archives built at test time with entries "../evil.rego", "a/../../evil.rego", "C:/evil.rego", "..\evil.rego" and "policy.rego:stream"
    And an archive with a symlink entry "link -> ../../" and a hard link entry beside a valid "x/p.rego"
    When each is read with TarGzBundleSource and BundleReader and passed to "opanet eval -b"
    Then each traversal entry fails with "bundle file path '<entry>' is not a relative path inside the bundle" and exit 1
    And the link entries are skipped, BundleWriter.WriteDirectory refuses to write through a pre-existing link, and nothing outside the fixture changes

  @BND-034 @p0 @PAR-CMP-05 @process @ci-only @planned @scope-gated
  Scenario: BND-034 - WebAssembly bundle activation
    Given a Wasm build of the corpus policies
    When they are evaluated through the Wasm target
    Then results equal the corpus expectations, as for the native evaluator

  @BND-035 @p1 @E2E-P5-01 @PAR-CLI-21 @in-process @local-fs @gate @planned
  Scenario: BND-035 - Mixed Rego version bundle compatibility
    Given a bundle with manifest {"rego_version":1,"file_rego_versions":{"v2/*.rego":2}} and the same "not" policy in "v2/a.rego" and "b.rego"
    When the bundle is read and evaluated with "opanet eval -b", with no flag and with "--rego-version 2"
    Then "v2/a.rego" has EffectiveVersion V2 and "b.rego" V1
    And each module evaluates with its own version's "not" semantics whatever the flag
