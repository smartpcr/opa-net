# TS-09 — Bundle management

**BDD:** [Feature file](../features/09-bundle-management.feature)  
**Scenario count:** 35

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| BND-001 | P0 | Load local bundle |
| BND-002 | P0 | Download remote bundle |
| BND-003 | P0 | Load policy-only bundle |
| BND-004 | P0 | Load data-only bundle |
| BND-005 | P0 | Load combined policy and data bundle |
| BND-006 | P0 | Load multiple independent bundles |
| BND-007 | P0 | Validate bundle manifest |
| BND-008 | P0 | Validate bundle roots |
| BND-009 | P0 | Reject overlapping bundle roots |
| BND-010 | P0 | Validate bundle revision |
| BND-011 | P0 | Activate updated bundle atomically |
| BND-012 | P0 | Reject corrupt archive |
| BND-013 | P0 | Reject invalid Rego in bundle |
| BND-014 | P0 | Preserve last valid bundle after failure |
| BND-015 | P1 | Download timeout |
| BND-016 | P1 | Retry failed download |
| BND-017 | P0 | Bundle server unavailable |
| BND-018 | P1 | Handle HTTP 304 and ETag |
| BND-019 | P1 | Polling interval correctness |
| BND-020 | P1 | Long-polling behavior |
| BND-021 | P0 | Snapshot bundle activation |
| BND-022 | P0 | Delta bundle activation |
| BND-023 | P0 | Reject invalid delta bundle |
| BND-024 | P0 | Bundle signature verification |
| BND-025 | P0 | Reject unsigned bundle when signing required |
| BND-026 | P0 | Reject tampered signed bundle |
| BND-027 | P1 | Bundle signing key rotation |
| BND-028 | P0 | Persist downloaded bundle to disk |
| BND-029 | P0 | Restore persisted bundle after restart |
| BND-030 | P0 | Activate previous revision for rollback |
| BND-031 | P1 | Large bundle download and activation |
| BND-032 | P0 | Bundle activation during continuous queries |
| BND-033 | P0 | Malicious archive paths |
| BND-034 | P0 | WebAssembly bundle activation |
| BND-035 | P1 | Mixed Rego version bundle compatibility |

### BND-001 — Load local bundle
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Load local bundle with a candidate revision r2 returning allow=false
- **Then:** the following holds: r1 loads from local archive

### BND-002 — Download remote bundle
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Download remote bundle with a candidate revision r2 returning allow=false
- **Then:** the following holds: remote r2 is fetched and activated

### BND-003 — Load policy-only bundle
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Load policy-only bundle with a candidate revision r2 returning allow=false
- **Then:** the following holds: policy-only bundle evaluates its rule

### BND-004 — Load data-only bundle
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Load data-only bundle with a candidate revision r2 returning allow=false
- **Then:** the following holds: data-only bundle exposes expected data

### BND-005 — Load combined policy and data bundle
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Load combined policy and data bundle with a candidate revision r2 returning allow=false
- **Then:** the following holds: policy and data activate together

### BND-006 — Load multiple independent bundles
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Load multiple independent bundles with a candidate revision r2 returning allow=false
- **Then:** the following holds: independent roots coexist

### BND-007 — Validate bundle manifest
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Validate bundle manifest with a candidate revision r2 returning allow=false
- **Then:** the following holds: valid manifest accepted and malformed manifest rejected

### BND-008 — Validate bundle roots
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Validate bundle roots with a candidate revision r2 returning allow=false
- **Then:** the following holds: only declared roots are owned

### BND-009 — Reject overlapping bundle roots
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Reject overlapping bundle roots with a candidate revision r2 returning allow=false
- **Then:** the following holds: overlapping roots are rejected

### BND-010 — Validate bundle revision
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Validate bundle revision with a candidate revision r2 returning allow=false
- **Then:** the following holds: active revision is r2 after successful activation

### BND-011 — Activate updated bundle atomically
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Activate updated bundle atomically with a candidate revision r2 returning allow=false
- **Then:** the following holds: readers see only r1 or r2

### BND-012 — Reject corrupt archive
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Reject corrupt archive with a candidate revision r2 returning allow=false
- **Then:** the following holds: corrupt archive rejected and r1 remains

### BND-013 — Reject invalid Rego in bundle
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Reject invalid Rego in bundle with a candidate revision r2 returning allow=false
- **Then:** the following holds: invalid policy rejected and r1 remains

### BND-014 — Preserve last valid bundle after failure
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Preserve last valid bundle after failure with a candidate revision r2 returning allow=false
- **Then:** the following holds: r1 remains active after invalid r2

### BND-015 — Download timeout
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Download timeout with a candidate revision r2 returning allow=false
- **Then:** the following holds: download terminates at configured deadline

### BND-016 — Retry failed download
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Retry failed download with a candidate revision r2 returning allow=false
- **Then:** the following holds: later successful retry activates r2

### BND-017 — Bundle server unavailable
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Bundle server unavailable with a candidate revision r2 returning allow=false
- **Then:** the following holds: r1 continues serving while server is down

### BND-018 — Handle HTTP 304 and ETag
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Handle HTTP 304 and ETag with a candidate revision r2 returning allow=false
- **Then:** the following holds: 304 retains current revision without reactivation

### BND-019 — Polling interval correctness
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Polling interval correctness with a candidate revision r2 returning allow=false
- **Then:** the following holds: requests follow configured polling bounds

### BND-020 — Long-polling behavior
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Long-polling behavior with a candidate revision r2 returning allow=false
- **Then:** the following holds: long poll reconnects and activates changed bundle

### BND-021 — Snapshot bundle activation
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Snapshot bundle activation with a candidate revision r2 returning allow=false
- **Then:** the following holds: snapshot replaces data within its owned roots

### BND-022 — Delta bundle activation
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Delta bundle activation with a candidate revision r2 returning allow=false
- **Then:** the following holds: delta changes only specified paths

### BND-023 — Reject invalid delta bundle
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Reject invalid delta bundle with a candidate revision r2 returning allow=false
- **Then:** the following holds: invalid delta leaves original data unchanged

### BND-024 — Bundle signature verification
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Bundle signature verification with a candidate revision r2 returning allow=false
- **Then:** the following holds: valid signature accepted

### BND-025 — Reject unsigned bundle when signing required
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Reject unsigned bundle when signing required with a candidate revision r2 returning allow=false
- **Then:** the following holds: unsigned bundle rejected when verification required

### BND-026 — Reject tampered signed bundle
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Reject tampered signed bundle with a candidate revision r2 returning allow=false
- **Then:** the following holds: tampered archive rejected

### BND-027 — Bundle signing key rotation
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Bundle signing key rotation with a candidate revision r2 returning allow=false
- **Then:** the following holds: new trusted key accepted and retired key rejected after rotation

### BND-028 — Persist downloaded bundle to disk
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Persist downloaded bundle to disk with a candidate revision r2 returning allow=false
- **Then:** the following holds: configured persistence file contains accepted bundle

### BND-029 — Restore persisted bundle after restart
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Restore persisted bundle after restart with a candidate revision r2 returning allow=false
- **Then:** the following holds: restart restores last persisted valid revision

### BND-030 — Activate previous revision for rollback
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Activate previous revision for rollback with a candidate revision r2 returning allow=false
- **Then:** the following holds: previous bundle becomes active when republished

### BND-031 — Large bundle download and activation
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Large bundle download and activation with a candidate revision r2 returning allow=false
- **Then:** the following holds: activation succeeds within declared resource budget

### BND-032 — Bundle activation during continuous queries
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Bundle activation during continuous queries with a candidate revision r2 returning allow=false
- **Then:** the following holds: queries observe complete revisions only

### BND-033 — Malicious archive paths
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Malicious archive paths with a candidate revision r2 returning allow=false
- **Then:** the following holds: archive cannot write outside permitted directory

### BND-034 — WebAssembly bundle activation
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise WebAssembly bundle activation with a candidate revision r2 returning allow=false
- **Then:** the following holds: Wasm entrypoint matches native reference

### BND-035 — Mixed Rego version bundle compatibility
- **Given:** a mock bundle server and an active bundle revision r1 returning allow=true
- **When:** exercise Mixed Rego version bundle compatibility with a candidate revision r2 returning allow=false
- **Then:** the following holds: supported mixed versions compile according to manifest
