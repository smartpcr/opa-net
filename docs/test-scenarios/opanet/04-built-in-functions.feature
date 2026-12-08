@opanet @ts_04 @rego @builtins
Feature: Built-in functions
  OpaNet acceptance scenarios for catalog TS-04. Coverage map: docs/test-scenarios/coverage-map.md
  Builtins run through RegoEngineBuilder -> RegoEngine -> PreparedQuery with the default profile
  (Capabilities.Supported) unless a scenario names a plug-in package. Corpus directories are the vendored
  OPA 1.23.0 conformance corpus run by tests/OpaNet.Conformance.

  @BLT-001 @p0 @E2E-P4-16 @in-process @gate @existing
  Scenario: BLT-001 - Arithmetic
    Given a default RegoEngineBuilder and the conformance corpus directory "arithmetic"
    When the query abs(-2) is evaluated and the "arithmetic" cases run through FacadeConformanceTarget
    Then the single result value is 2
    And every "arithmetic" case passes, including abs(-10) = 10 and abs(-2147483648)

  @BLT-002 @p0 @E2E-P4-16 @in-process @gate @existing
  Scenario: BLT-002 - Aggregation
    Given a default RegoEngineBuilder and the conformance corpus directory "aggregates"
    When the query sum([1,2,3]) is evaluated and the "aggregates" cases run
    Then the single result value is 6
    And every "aggregates" case passes, including sum over a set

  @BLT-003 @p0 @E2E-P4-16 @in-process @gate @existing
  Scenario: BLT-003 - Array operations
    Given a default RegoEngineBuilder and the array.concat cases of corpus directory "array"
    When the query array.concat([1], [2]) is evaluated
    Then the single result value is [1, 2]
    And corpus cases test-array-0041 to test-array-0043 pass

  @BLT-004 @p0 @E2E-P4-16 @in-process @gate @existing
  Scenario: BLT-004 - Set operations
    Given a default RegoEngineBuilder and the corpus directory "intersection"
    When the query intersection({{1, 2}, {2, 3}}) is evaluated
    Then the single result value is the set {2}
    And every "intersection" case passes, including intersection(set()) = set()

  @BLT-005 @p0 @E2E-P4-16 @E2E-P4-14 @in-process @gate @existing
  Scenario: BLT-005 - Object operations
    Given a default RegoEngineBuilder and the corpus directory "objectget"
    When the queries object.get({"a": 1}, "a", 0) and object.get({"a": 1}, "b", 0) are evaluated
    Then the results are 1 and 0
    And every "objectget" case passes

  @BLT-006 @p0 @E2E-P4-16 @in-process @gate @existing
  Scenario: BLT-006 - String concatenation
    Given a default RegoEngineBuilder
    When the query concat("-", ["a", "b"]) is evaluated
    Then the single result value is "a-b"
    And corpus cases strings/test-strings-0882 to 0886 pass

  @BLT-007 @p0 @E2E-P4-16 @in-process @gate @existing
  Scenario: BLT-007 - String matching
    Given a default RegoEngineBuilder
    When the queries startswith("abc", "a") and startswith("abc", "b") are evaluated
    Then the first is true and the second is undefined
    And corpus cases strings/test-strings-0897 and 0898 pass

  @BLT-008 @p0 @E2E-P4-16 @in-process @gate @existing
  Scenario: BLT-008 - String transformation
    Given a default RegoEngineBuilder
    When the query upper("abc") is evaluated
    Then the single result value is "ABC"
    And corpus case strings/test-strings-0902 passes

  @BLT-009 @p0 @E2E-P4-16 @in-process @gate @existing
  Scenario: BLT-009 - String splitting
    Given a default RegoEngineBuilder
    When the query split("a,b", ",") is evaluated
    Then the single result value is ["a", "b"]
    And corpus cases strings/test-strings-0903 to 0905 pass

  @BLT-010 @p0 @PAR-BI-04 @in-process @gate @planned
  Scenario: BLT-010 - Regular expressions
    Given the full profile with the regex builtins of PG-06
    When the query regex.match("^a+$", "aaa") is evaluated and the "regex*" corpus directories run
    Then the result is true and every corpus case passes
    And regex.match("(a+)+$", a string of 50 "a" then "b") returns within 1 second

  @BLT-011 @p0 @PAR-BI-04 @in-process @gate @planned
  Scenario: BLT-011 - Glob matching
    Given the full profile with glob.match from PG-06
    When the query glob.match("a*", [], "abc") is evaluated and the "globmatch" corpus directory runs
    Then the result is true and all 45 "globmatch" cases pass

  @BLT-012 @p0 @E2E-P4-16 @in-process @gate @existing
  Scenario: BLT-012 - Type checking
    Given a default RegoEngineBuilder and the corpus directory "typebuiltin"
    When the queries is_number(2) and is_number("2") are evaluated
    Then the first is true and the second is undefined
    And every "typebuiltin" case passes

  @BLT-013 @p0 @E2E-P4-16 @in-process @gate @existing
  Scenario: BLT-013 - Type conversion
    Given a default RegoEngineBuilder and the corpus directory "casts"
    When the query to_number("42") is evaluated
    Then the single result value is 42
    And every "casts" case passes, including to_number("-42.0") = -42 and to_number(null) = 0

  @BLT-014 @p0 @E2E-P4-14 @E2E-P4-16 @in-process @gate @existing
  Scenario: BLT-014 - JSON encoding and decoding
    Given a default RegoEngineBuilder
    When the queries json.unmarshal("{\"a\":1}") and json.unmarshal("12345678901234567890") + 1 are evaluated
    Then the results are {"a": 1} and 12345678901234567891
    And the json.unmarshal cases of corpus directory "jsonbuiltins" pass

  @BLT-015 @p0 @PAR-BI-02 @in-process @gate @planned
  Scenario: BLT-015 - YAML encoding and decoding
    Given the full profile with the yaml builtins of PG-04
    When the queries yaml.unmarshal("a: 1") and yaml.unmarshal("on: yes") are evaluated
    Then the results are {"a": 1} and {"on": "yes"} (YAML 1.2 core schema)

  @BLT-016 @p0 @E2E-P4-16 @in-process @gate @existing
  Scenario: BLT-016 - Base64 encoding
    Given a default RegoEngineBuilder
    When the query base64.decode("YQ==") is evaluated
    Then the single result value is "a"
    And corpus cases base64builtins/test-base64builtins-0931 to 0935 pass

  @BLT-017 @p0 @PAR-BI-02 @in-process @gate @planned
  Scenario: BLT-017 - URL encoding
    Given the full profile with the urlquery builtins of PG-04
    When the query urlquery.decode("a%20b") is evaluated and the "urlbuiltins" corpus directory runs
    Then the result is "a b" and every "urlbuiltins" case passes

  @BLT-018 @p0 @PAR-BI-08 @in-process @gate @planned
  Scenario: BLT-018 - Hashing
    Given a RegoEngineBuilder with AddCryptoBuiltins() (PG-09)
    When the query crypto.sha256("abc") is evaluated
    Then the result is "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"
    And the "cryptosha256", "cryptosha1" and "cryptomd5" corpus directories pass

  @BLT-019 @p0 @PAR-BI-08 @in-process @gate @planned
  Scenario: BLT-019 - HMAC validation
    Given a RegoEngineBuilder with AddCryptoBuiltins() (PG-09)
    When the "cryptohmacsha256" and "cryptohmacequal" corpus directories run
    Then every case passes, so crypto.hmac.sha256 equals the corpus test vectors and crypto.hmac.equal compares them

  @BLT-020 @p0 @PAR-BI-08 @in-process @gate @planned
  Scenario: BLT-020 - X.509 certificate parsing
    Given a RegoEngineBuilder with AddCryptoBuiltins() (PG-09)
    When the "cryptox509parsecertificates" corpus directory runs
    Then every case passes, including the Subject and NotBefore/NotAfter fields in Go's x509.Certificate JSON shape
    And without AddCryptoBuiltins() the same cases are classified unsupported_builtin

  @BLT-021 @p0 @PAR-BI-09 @in-process @gate @planned
  Scenario: BLT-021 - JWT decoding
    Given a RegoEngineBuilder with AddCryptoBuiltins() (PG-10)
    When the "jwtbuiltins" corpus directory runs
    Then io.jwt.decode returns [header, payload, signature hex] for every case without verifying the signature

  @BLT-022 @p0 @PAR-BI-09 @in-process @gate @planned
  Scenario: BLT-022 - JWT signature verification
    Given a RegoEngineBuilder with AddCryptoBuiltins() (PG-10)
    When the "jwtverifyrsa", "jwtverifyhs256", "jwtverifyhs384", "jwtverifyhs512" and "jwtverifyeddsa" corpus directories run
    Then every case passes: valid signatures return true and tampered signatures return false

  @BLT-023 @p0 @PAR-BI-09 @in-process @gate @planned
  Scenario: BLT-023 - JWT verification constraints
    Given a RegoEngineBuilder with AddCryptoBuiltins() and EvalOptions.Now fixed per corpus case
    When the "jwtdecodeverify" corpus directory runs
    Then every case passes for the exp, nbf, iss, aud and alg constraints
    And io.jwt.decode_verify of a token whose exp is one second before EvalOptions.Now returns [false, {}, {}]

  @BLT-024 @p0 @PAR-BI-07 @in-process @gate @planned
  Scenario: BLT-024 - Timestamp parsing
    Given the full profile with the time builtins of PG-08
    When the query time.parse_rfc3339_ns("1970-01-01T00:00:00Z") is evaluated
    Then the result is 0
    And every case of the "time" corpus directory passes

  @BLT-025 @p0 @PAR-BI-07 @in-process @gate @planned
  Scenario: BLT-025 - Time calculations
    Given the full profile with the time builtins of PG-08
    When the query time.add_date(0, 0, 0, 1) is evaluated
    Then the result is 86400000000000

  @BLT-026 @p0 @PAR-BI-07 @in-process @gate @planned
  Scenario: BLT-026 - Time zones
    Given the full profile with the time builtins of PG-08
    When the query time.clock([0, "UTC"]) is evaluated
    Then the result is [0, 0, 0]
    And time.date across the 2026 America/New_York DST change equals Go's result on Linux and Windows

  @BLT-027 @p0 @PAR-BI-10 @in-process @gate @planned
  Scenario: BLT-027 - Network CIDR containment
    Given a RegoEngineBuilder with AddNetBuiltins() (PG-11)
    When the query net.cidr_contains("10.0.0.0/8", "10.1.2.3") is evaluated and the "netcidrcontains" corpus runs
    Then the result is true and every corpus case passes

  @BLT-028 @p0 @PAR-BI-10 @in-process @gate @planned
  Scenario: BLT-028 - Network CIDR overlap
    Given a RegoEngineBuilder with AddNetBuiltins() (PG-11)
    When the query net.cidr_intersects("10.0.0.0/8", "10.1.0.0/16") is evaluated and the "netcidrintersects" corpus runs
    Then the result is true and every corpus case passes

  @BLT-029 @p0 @PAR-BI-10 @in-process @gate @planned
  Scenario: BLT-029 - DNS resolution
    Given AddNetBuiltins() with a fake IDnsResolver mapping "svc.example.test" to 10.0.0.1 and fd00::1
    When the query net.lookup_ip_addr("svc.example.test") is evaluated
    Then the result is the set {"10.0.0.1", "fd00::1"}
    And a resolver failure makes the call undefined, or eval_builtin_error with StrictBuiltinErrors

  @BLT-030 @p0 @PAR-BI-17 @loopback-http @gate @new
  Scenario: BLT-030 - External HTTP calls
    Given AddNetBuiltins() and a LoopbackHttpFixture on 127.0.0.1:0 serving GET /items as 200 application/json {"items":[1,2]}
    When the query r := http.send({"method": "get", "url": "<fixture>/items"}) is evaluated
    Then r.status_code is 200, r.body is {"items": [1, 2]} and r.raw_body is "{\"items\":[1,2]}"
    And a GET of <fixture>/missing returning 404 yields r.status_code 404 without an evaluation error
    And the fixture recorded exactly 2 requests with a User-Agent of the form "OpaNet/<version>"

  @BLT-031 @p0 @PAR-BI-06 @in-process @gate @planned
  Scenario: BLT-031 - Graph reachability
    Given the full profile with graph.reachable from PG-07
    When the query graph.reachable({"a": ["b"], "b": []}, {"a"}) is evaluated and the "reachable" corpus runs
    Then the result is the set {"a", "b"} and every corpus case passes

  @BLT-032 @p0 @PAR-BI-06 @in-process @gate @planned
  Scenario: BLT-032 - Semantic version comparison
    Given the full profile with the semver builtins of PG-07
    When the query semver.compare("1.2.0", "1.3.0") is evaluated and the "semvercompare" corpus runs
    Then the result is -1 and every corpus case passes

  @BLT-033 @p0 @PAR-BI-06 @in-process @gate @planned
  Scenario: BLT-033 - Units parsing
    Given the full profile with the units builtins of PG-07
    When the query units.parse_bytes("1KiB") is evaluated and the "units" corpus runs
    Then the result is 1024 and all 154 "units" cases pass

  @BLT-034 @p0 @PAR-BI-03 @in-process @gate @planned
  Scenario: BLT-034 - JSON filtering and removal
    Given the full profile with json.remove and json.filter from PG-05
    When the query json.remove({"a": 1, "b": 2}, ["/b"]) is evaluated and the "jsonremove" and "jsonfilter" corpora run
    Then the result is {"a": 1} and every corpus case passes

  @BLT-035 @p0 @PAR-BI-03 @in-process @gate @planned
  Scenario: BLT-035 - JSON patch operations
    Given the full profile with json.patch from PG-05
    When the query json.patch({"a": 1}, [{"op": "replace", "path": "/a", "value": 2}]) is evaluated
    Then the result is {"a": 2}
    And every case of the "jsonpatch" corpus directory passes

  @BLT-036 @p0 @PAR-BI-03 @in-process @gate @planned
  Scenario: BLT-036 - Bitwise operations
    Given the full profile with the bits builtins of PG-05
    When the query bits.and(6, 3) is evaluated
    Then the result is 2
    And bits.lsh(1, 100) returns the exact arbitrary-precision value

  @BLT-037 @p0 @PAR-BI-18 @in-process @gate @new
  Scenario: BLT-037 - Random and nondeterministic functions
    Given the full profile with rand.intn from PG-12 and EvalOptions.Seed = 7
    When rand.intn is evaluated for 1,000 distinct keys with n = 10
    Then every value is an integer in [0, 10) and each of 0 to 9 occurs at least once
    And rand.intn("k", 0) is 0 and rand.intn("k", -10) is in [0, 10)
    And rand.intn("k", 10) == rand.intn("k", 10) within one evaluation

  @BLT-038 @p0 @PAR-BI-13 @in-process @gate @planned
  Scenario: BLT-038 - Runtime information
    Given the full profile with opa.runtime from PG-13
    When the query opa.runtime() is evaluated
    Then the result is an object with upstream's keys env, version and commit, and version is OpaNet's version

  @BLT-039 @p0 @PAR-BI-19 @in-process @gate @new
  Scenario: BLT-039 - Debugging
    Given a default RegoEngineBuilder with module "p if { trace(\"marker\"); true }"
    When data.x.p is evaluated with EvalOptions.Trace = Notes, then Full, then Off
    Then every evaluation returns true
    And the Notes trace holds exactly one Note event with message "marker"
    And the Full trace contains that Note event and the Off result has a null trace

  @BLT-040 @p0 @PAR-BI-13 @in-process @gate @planned
  Scenario: BLT-040 - JSON Schema matching
    Given a RegoEngineBuilder with AddJsonSchemaBuiltins() (PG-13)
    When json.match_schema is evaluated for {"name": "a"} and {"name": 1} against a schema requiring a string "name"
    Then the first returns [true, []] and the second [false, <errors naming "name">]
    And every case of the "jsonschema" corpus directory passes

  @BLT-041 @p0 @PAR-BI-20 @E2E-P4-16 @in-process @gate @new
  Scenario: BLT-041 - Built-in error handling
    Given a default RegoEngineBuilder
    When the query x := to_number("invalid") is evaluated with default EvalOptions
    Then no exception is thrown and ResultSet.IsUndefined is true
    When the same query is evaluated with EvalOptions.StrictBuiltinErrors = true
    Then RegoEvalException with code "eval_builtin_error" is thrown and its message ends with "invalid syntax"

  @BLT-042 @p0 @PAR-BI-11 @PAR-BI-12 @PAR-LANG-05 @in-process @gate @planned
  Scenario: BLT-042 - Built-in caching
    Given AddNetBuiltins() with a stub HttpMessageHandler returning "Cache-Control: max-age=60" and an inter-query cache
    When one prepared query calling http.send with "cache": true is evaluated twice
    Then the stub handler recorded exactly 1 request
    And with "force_cache": true against a loopback server the hit count is 1, and 2 without it

  @BLT-043 @p0 @PAR-LANG-06 @E2E-P4-08 @in-process @gate @planned
  Scenario: BLT-043 - Custom built-in functions
    Given a RegoEngineBuilder that declares "acme.double(number) => number" with an implementation returning 2 * x (PG-17)
    When the query acme.double(2) is evaluated
    Then the single result value is 4
    And acme.double("x") fails to compile with OPA's rego_type_error for the argument
