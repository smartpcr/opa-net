# TS-04 — Built-in functions

**BDD:** [Feature file](../features/04-built-in-functions.feature)  
**Scenario count:** 43

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| BLT-001 | P0 | Arithmetic |
| BLT-002 | P0 | Aggregation |
| BLT-003 | P0 | Array operations |
| BLT-004 | P0 | Set operations |
| BLT-005 | P0 | Object operations |
| BLT-006 | P0 | String concatenation |
| BLT-007 | P0 | String matching |
| BLT-008 | P0 | String transformation |
| BLT-009 | P0 | String splitting |
| BLT-010 | P0 | Regular expressions |
| BLT-011 | P0 | Glob matching |
| BLT-012 | P0 | Type checking |
| BLT-013 | P0 | Type conversion |
| BLT-014 | P0 | JSON encoding and decoding |
| BLT-015 | P0 | YAML encoding and decoding |
| BLT-016 | P0 | Base64 encoding |
| BLT-017 | P0 | URL encoding |
| BLT-018 | P0 | Hashing |
| BLT-019 | P0 | HMAC validation |
| BLT-020 | P0 | X.509 certificate parsing |
| BLT-021 | P0 | JWT decoding |
| BLT-022 | P0 | JWT signature verification |
| BLT-023 | P0 | JWT verification constraints |
| BLT-024 | P0 | Timestamp parsing |
| BLT-025 | P0 | Time calculations |
| BLT-026 | P0 | Time zones |
| BLT-027 | P0 | Network CIDR containment |
| BLT-028 | P0 | Network CIDR overlap |
| BLT-029 | P0 | DNS resolution |
| BLT-030 | P0 | External HTTP calls |
| BLT-031 | P0 | Graph reachability |
| BLT-032 | P0 | Semantic version comparison |
| BLT-033 | P0 | Units parsing |
| BLT-034 | P0 | JSON filtering and removal |
| BLT-035 | P0 | JSON patch operations |
| BLT-036 | P0 | Bitwise operations |
| BLT-037 | P0 | Random and nondeterministic functions |
| BLT-038 | P0 | Runtime information |
| BLT-039 | P0 | Debugging |
| BLT-040 | P0 | JSON Schema matching |
| BLT-041 | P0 | Built-in error handling |
| BLT-042 | P0 | Built-in caching |
| BLT-043 | P0 | Custom built-in functions |

### BLT-001 — Arithmetic
- **Given:** a Rego fixture containing abs(-2)
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is 2

### BLT-002 — Aggregation
- **Given:** a Rego fixture containing sum([1,2,3])
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is 6

### BLT-003 — Array operations
- **Given:** a Rego fixture containing array.concat([1],[2])
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is [1,2]

### BLT-004 — Set operations
- **Given:** a Rego fixture containing intersection({{1,2},{2,3}})
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is set containing 2

### BLT-005 — Object operations
- **Given:** a Rego fixture containing object.get({"a":1},"a",0)
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is 1

### BLT-006 — String concatenation
- **Given:** a Rego fixture containing concat("-",["a","b"])
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is a-b

### BLT-007 — String matching
- **Given:** a Rego fixture containing startswith("abc","a")
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is true

### BLT-008 — String transformation
- **Given:** a Rego fixture containing upper("abc")
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is ABC

### BLT-009 — String splitting
- **Given:** a Rego fixture containing split("a,b",",")
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is ["a","b"]

### BLT-010 — Regular expressions
- **Given:** a Rego fixture containing regex.match("^a+$","aaa")
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is true

### BLT-011 — Glob matching
- **Given:** a Rego fixture containing glob.match("a*",[],"abc")
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is true

### BLT-012 — Type checking
- **Given:** a Rego fixture containing is_number(2)
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is true

### BLT-013 — Type conversion
- **Given:** a Rego fixture containing to_number("42")
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is 42

### BLT-014 — JSON encoding and decoding
- **Given:** a Rego fixture containing json.unmarshal("{\"a\":1}")
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is {"a":1}

### BLT-015 — YAML encoding and decoding
- **Given:** a Rego fixture containing yaml.unmarshal("a: 1")
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is {"a":1}

### BLT-016 — Base64 encoding
- **Given:** a Rego fixture containing base64.decode("YQ==")
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is a

### BLT-017 — URL encoding
- **Given:** a Rego fixture containing urlquery.decode("a%20b")
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is a b

### BLT-018 — Hashing
- **Given:** a Rego fixture containing crypto.sha256("abc")
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is the standard SHA-256 digest of abc

### BLT-019 — HMAC validation
- **Given:** a Rego fixture containing known HMAC-SHA256 test vector
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is the independently computed digest

### BLT-020 — X.509 certificate parsing
- **Given:** a Rego fixture containing valid fixture PEM certificate
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is the fixture subject and validity fields

### BLT-021 — JWT decoding
- **Given:** a Rego fixture containing signed fixture JWT
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is the fixture header and claims without treating decoding as verification

### BLT-022 — JWT signature verification
- **Given:** a Rego fixture containing valid and tampered fixture signatures
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is valid signature accepted and tampered signature rejected

### BLT-023 — JWT verification constraints
- **Given:** a Rego fixture containing fixture JWT with fixed clock and issuer
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is valid constraints pass and expired or wrong issuer fails

### BLT-024 — Timestamp parsing
- **Given:** a Rego fixture containing time.parse_rfc3339_ns("1970-01-01T00:00:00Z")
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is 0

### BLT-025 — Time calculations
- **Given:** a Rego fixture containing time.add_date(0,0,0,1)
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is 86400000000000

### BLT-026 — Time zones
- **Given:** a Rego fixture containing time.clock([0,"UTC"])
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is [0,0,0]

### BLT-027 — Network CIDR containment
- **Given:** a Rego fixture containing net.cidr_contains("10.0.0.0/8","10.1.2.3")
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is true

### BLT-028 — Network CIDR overlap
- **Given:** a Rego fixture containing net.cidr_intersects("10.0.0.0/8","10.1.0.0/16")
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is true

### BLT-029 — DNS resolution
- **Given:** a Rego fixture containing controlled DNS record
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is the configured IP set

### BLT-030 — External HTTP calls
- **Given:** a Rego fixture containing mock HTTP endpoint returning JSON
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is the mock status and response body

### BLT-031 — Graph reachability
- **Given:** a Rego fixture containing graph.reachable({"a":["b"],"b":[]},{"a"})
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is set containing a and b

### BLT-032 — Semantic version comparison
- **Given:** a Rego fixture containing semver.compare("1.2.0","1.3.0")
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is -1

### BLT-033 — Units parsing
- **Given:** a Rego fixture containing units.parse_bytes("1KiB")
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is 1024

### BLT-034 — JSON filtering and removal
- **Given:** a Rego fixture containing json.remove({"a":1,"b":2},["/b"])
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is {"a":1}

### BLT-035 — JSON patch operations
- **Given:** a Rego fixture containing replace /a with 2 in {"a":1}
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is {"a":2}

### BLT-036 — Bitwise operations
- **Given:** a Rego fixture containing bits.and(6,3)
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is 2

### BLT-037 — Random and nondeterministic functions
- **Given:** a Rego fixture containing rand.intn("seed",10)
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is an integer in [0,10)

### BLT-038 — Runtime information
- **Given:** a Rego fixture containing opa.runtime()
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is the documented runtime fields

### BLT-039 — Debugging
- **Given:** a Rego fixture containing trace("marker")
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is a trace note containing marker when tracing is enabled

### BLT-040 — JSON Schema matching
- **Given:** a Rego fixture containing schema requiring string field name
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is valid object matches and invalid object does not

### BLT-041 — Built-in error handling
- **Given:** a Rego fixture containing to_number("invalid")
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is undefined by default or error in strict mode

### BLT-042 — Built-in caching
- **Given:** a Rego fixture containing repeat identical cacheable mock HTTP call
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is the configured cache behavior and expected upstream request count

### BLT-043 — Custom built-in functions
- **Given:** a Rego fixture containing registered function double(2)
- **When:** evaluate the fixture using the selected Rego runtime
- **Then:** the observed result is 4
