@opanet @ts_30 @quality @fuzz-regression
Feature: Fuzz and regression testing
  OpaNet acceptance scenarios for catalog TS-30. Coverage map: docs/test-scenarios/coverage-map.md
  Fuzz targets live in tests/OpaNet.Fuzz. Every target is seeded from a committed seeds.txt, uses System.Random(seed)
  only, never touches the clock, DNS or network (C-40, C-43), and runs a fixed gate budget. A failing input is written
  to TestResults/fuzz/<target>/ with its seed and iteration. The ci-only job fuzz-extended runs 100 times the budget
  and never blocks the gate.

  @FUZ-001 @p1 @PAR-FUZZ-01 @E2E-P2-02 @E2E-P2-08 @in-process @gate @new
  Scenario: FUZ-001 - Fuzz Rego parser
    Given every embedded corpus module mutated by the seeds in testdata/fuzz/parser/seeds.txt, 2,000 mutants per gate run, including U+FEFF, U+0000 and lone-surrogate escapes
    When each mutant is parsed by OpaNet.Syntax at V1 and at V2 with a 5-second watchdog
    Then no exception escapes and every parse finishes within the watchdog
    And printing each tree reproduces the mutant byte for byte
    And every diagnostic has code rego_parse_error and a location inside the text
    And a failing mutant is saved under TestResults/fuzz/parser/ with its seed and iteration

  @FUZ-002 @p1 @PAR-FUZZ-02 @in-process @gate @new
  Scenario: FUZ-002 - Fuzz policy compiler
    Given 1,000 valid v1 and v2 modules from the seeded grammar generator, including undefined references, recursion and unsafe variables
    When each is compiled with RegoEngineBuilder.Build() and with CompilerPipeline.StopAfter("CheckTypes") under a 10-second watchdog
    Then each builds or throws RegoCompileException whose codes are all in rego_parse_error, rego_compile_error, rego_type_error, rego_unsafe_var_error and rego_recursion_error
    And compiling the same module twice gives the same error list in the same order
    And every StopAfter("CheckTypes") error is also reported by the full compilation

  @FUZ-003 @p1 @PAR-FUZZ-03 @E2E-P4-11 @E2E-P4-12 @in-process @gate @new
  Scenario: FUZ-003 - Fuzz policy evaluator
    Given 500 compiled generated modules with seeded JSON inputs, EvalOptions.Seed = 42, EvalOptions.Now = 2026-01-01T00:00:00Z and EvalOptions.Timeout = 2 s
    When each query is evaluated twice, with Trace = Off and with Trace = Full
    Then each evaluation returns a ResultSet or throws RegoEvalException with eval_conflict_error, eval_type_error, eval_builtin_error or eval_cancel_error
    And both evaluations agree, and the full trace holds at most 50,000 events
    And every result value round-trips through RegoJson unchanged

  @FUZ-004 @p1 @PAR-FUZZ-04 @E2E-P1-13 @in-process @gate @new
  Scenario Outline: FUZ-004 - Fuzz JSON input
    Given the seeded JSON input <input>
    When it is read by the JSON path of PreparedQuery.EvaluateAsync(JsonDocument) and RegoEngineBuilder.AddData
    Then <outcome>
    And no StackOverflowException, NullReferenceException or IndexOutOfRangeException escapes

    Examples:
      | input                                   | outcome                                                  |
      | {"n": 1e400}                            | reads; writing it back keeps the text 1e400              |
      | a 400-digit integer                     | reads; the integer is exact                              |
      | "\ud800" (lone surrogate escape)        | reads or fails with JsonException, never another type    |
      | 10,000 levels of nested arrays          | fails with a depth error                                 |
      | 2,000 seeded mutants of corpus inputs   | each reads or fails with JsonException                   |

  @FUZ-005 @p1 @PAR-FUZZ-04 @E2E-P5-04 @in-process @gate @new
  Scenario Outline: FUZ-005 - Fuzz YAML input
    Given the seeded YAML document <input> as a bundle data.yaml
    When it is read by YamlData through BundleReader
    Then <outcome>

    Examples:
      | input                                   | outcome                                                                     |
      | on: yes                                 | reads as {"on": "yes"} (YAML 1.2 core schema)                              |
      | a 10-level alias expansion bomb         | fails with opanet_invalid_bundle within 5 s and under 64 MB allocated      |
      | a !!binary tag and a multi-document stream | reads or fails with opanet_invalid_bundle, never another exception type |
      | a generated value also written as JSON  | reads to a RegoValue equal to the JSON reading                              |

  @FUZ-006 @p1 @PAR-SEC-10 @E2E-P7-05 @E2E-P7-09 @E2E-P7-12 @designer-host @gate @new
  Scenario: FUZ-006 - Fuzz REST API request bodies
    Given the designer host from DesignerHostFactory on loopback with a workspace in TempDirFixture
    And 500 seeded mutations of POST /api/v1/eval bodies (wrong types, missing query, timeoutMs -1 and 999999999, regoVersion 0, invalid UTF-8, 2 MiB bodies) and of PUT workspace file paths (../x.rego, %2e%2e/x.rego, NUL)
    When the requests are sent through the host's HttpClient
    Then every status is 200, 400, 408, 412, 413 or 422 and never 500
    And bodies over 1 MiB get 413, and no file appears outside the workspace directory
    And afterwards GET /healthz returns 200 and evaluating authz.rego with {"user":{"admin":true}} returns true

  @FUZ-007 @p1 @PAR-FUZZ-05 @E2E-P5-02 @E2E-P5-03 @in-process @gate @new
  Scenario Outline: FUZ-007 - Fuzz bundle archive parsing
    Given a bundle archive in a MemoryStream mutated to <mutation> and a reader size limit of 1 MiB
    When it is read with TarGzBundleSource and BundleReader
    Then <outcome>

    Examples:
      | mutation                                   | outcome                                                                |
      | a truncated gzip stream                     | fails with opanet_invalid_bundle                                       |
      | an entry named ../evil.rego                 | fails with opanet_invalid_bundle; nothing resolves outside the root    |
      | an entry named /abs.rego or C:\x.rego       | fails with opanet_invalid_bundle or is read under the root, as upstream cleans the path |
      | a symlink or hard-link entry                | the link is never followed                                             |
      | a gzip bomb or an entry declaring 2 GiB     | fails before more than 1 MiB is buffered, naming the entry             |
      | 1,000 seeded mutants of built bundles       | each reads or fails with opanet_invalid_bundle, never another exception type |

  @FUZ-008 @p1 @PAR-FUZZ-05 @E2E-P5-01 @in-process @gate @new
  Scenario Outline: FUZ-008 - Fuzz bundle manifest parsing
    Given an in-memory bundle whose .manifest is <manifest>
    When the bundle is read
    Then <outcome>

    Examples:
      | manifest                                   | outcome                                                     |
      | {"roots": "a"}                             | fails with opanet_invalid_bundle naming roots               |
      | {"rego_version": 3}                        | fails with opanet_invalid_rego_version                      |
      | {"rego_version": 0}                        | fails with opanet_invalid_rego_version (C-2)                |
      | {"roots": ["a", "a/b"]}                    | fails with the upstream overlapping-roots error             |
      | {"revision": "r1", "x_unknown": true}      | reads; the unknown field is ignored as upstream ignores it  |
      | 1,000 seeded mutants of valid manifests    | each reads or fails with a typed bundle error               |

  @FUZ-009 @p1 @PAR-FUZZ-06 @PAR-BI-04 @in-process @gate @new
  Scenario: FUZ-009 - Fuzz regular expression functions
    Given the regex builtins of PG-06 and 1,000 seeded RE2 patterns and subjects of up to 10,000 code points, plus look-behind and back-reference patterns
    When regex.match, regex.find_n, regex.split and regex.replace are evaluated
    Then each call returns a value or fails with eval_builtin_error, and no RegexMatchTimeoutException escapes
    And every pattern RE2 rejects fails, and every call completes within 1 second
    And 200 committed pattern and subject pairs equal their opa eval goldens

  @FUZ-010 @p1 @PAR-FUZZ-07 @PAR-BI-09 @in-process @gate @new
  Scenario: FUZ-010 - Fuzz JWT parsing
    Given AddCryptoBuiltins(), test-time keys, a fixed EvalOptions.Now and 1,000 seeded mutations of corpus tokens (base64url corruption, "alg": 1, "alg": "none", 1 to 5 segments, a 1 MB kid)
    When io.jwt.decode, io.jwt.decode_verify and io.jwt.verify_rs256 are evaluated
    Then each call returns a value or fails with eval_builtin_error, and no exception escapes
    And io.jwt.decode_verify never returns true as its first element for a mutated token, and "alg": "none" never verifies

  @FUZ-011 @p1 @PAR-FUZZ-07 @PAR-BI-08 @in-process @gate @new
  Scenario: FUZ-011 - Fuzz cryptographic functions
    Given AddCryptoBuiltins() and 1,000 seeded mutations of corpus PEM keys and certificates (wrong PEM labels, DER length overflow, truncation, 0-byte keys)
    When crypto.x509.parse_certificates, crypto.x509.parse_rsa_private_key and crypto.parse_private_keys are evaluated
    Then each call returns a value or fails with eval_builtin_error, and no exception escapes
    And each call completes within 1 second with less than 16 MB allocated on the evaluating thread

  @FUZ-012 @p1 @PAR-FUZZ-08 @PAR-BI-03 @in-process @gate @new
  Scenario: FUZ-012 - Fuzz JSON Patch operations
    Given json.patch from PG-05, 1,000 seeded documents and patch lists (add, remove, replace, move, copy, test, unknown ops; paths /a/~1b, /-, out-of-range indexes, ~2) and 300 committed cases with opa eval goldens
    When json.patch(doc, patch) is evaluated
    Then each committed case gives the golden's value, undefined result or eval_builtin_error, and no other exception escapes
    And json.patch(d, []) equals d, a test op on the current value succeeds, and add then remove of a new key returns d

  @FUZ-013 @p1 @PAR-FUZZ-09 @E2E-P3-12 @PAR-BI-13 @in-process @gate @new
  Scenario: FUZ-013 - Fuzz schema validation
    Given 500 seeded schemas with $ref cycles, 50-member allOf and anyOf, invalid type values and remote $refs, a recording stub HttpMessageHandler and capabilities with an empty allow_net
    When each schema is added with AddSchema("input", ...) and WithTypeCheckAnnotations(true) and a module reading input.a.b.c is built
    Then each build succeeds or fails with rego_type_error within 5 seconds, cycles included, and no other exception escapes
    And the stub handler records zero requests

  @FUZ-014 @p1 @PAR-CMP-13 @in-process @gate @scope-gated
  Scenario: FUZ-014 - Fuzz Wasm module input
    Given PD-3 has lifted Wasm and 200 mutated policy.wasm files (truncated, wrong magic, wrong ABI globals, oversized memory imports, missing exports) in in-memory bundles
    When each bundle is loaded and evaluated
    Then each load fails with a typed bundle or Wasm error naming policy.wasm, or evaluates, and the host process never crashes
    And memory use stays under the configured Wasm memory limit

  @FUZ-015 @p1 @PAR-FUZZ-10 @E2E-P1-14 @E2E-P5-03 @in-process @gate @new
  Scenario: FUZ-015 - Fuzz storage paths
    Given 500 seeded data trees whose keys include "", ".", "/", "%2F", "~1", "if", emoji, U+0000, 1,000-character keys and "01", added with RegoEngineBuilder.AddData(doc, path) and as in-memory bundle directories
    When every leaf is read with string-key refs such as data["a/b"]["%2F"] and through walk(data)
    Then every leaf reads back equal to what was written, and no key containing "/" is split into two segments
    And a path that cannot be mounted fails with ArgumentException (AddData) or opanet_invalid_bundle (bundles) naming it

  @FUZ-016 @p1 @PAR-FUZZ-11 @E2E-P1-05 @PAR-CP-09 @in-process @gate @new
  Scenario: FUZ-016 - Fuzz configuration parsing
    Given 500 seeded mutations of the vendored capabilities.json (missing builtins, wrong decl types, duplicate names, "allow_net": "x", truncated JSON) and 200 generated Designer:* settings sets (negative MaxEvalTimeoutMs, MaxRequestBodyBytes 0, non-boolean AllowNetworkBuiltins)
    When each file goes through Capabilities.Load and WithCapabilities(...).Build(), and each settings set configures DesignerHostFactory
    Then invalid capabilities fail with RegoConfigurationException or JsonException naming the field or builtin, and no other exception escapes
    And invalid settings stop host startup with an options validation error naming the key, so the host never runs with a body limit of 0 or a negative timeout

  @FUZ-017 @p1 @PAR-FUZZ-12 @E2E-P6-27 @in-process @gate @new
  Scenario: FUZ-017 - Replay historical crash inputs
    Given testdata/fuzz/<target>/regressions/ for every fuzz target, each input with a .meta.json recording the fixing change and the expected outcome
    When FuzzRegressionTests replays every saved input through its target with the target's watchdog
    Then each input gives its recorded outcome and no exception escapes
    And an input without a .meta.json, or with a different outcome, fails the test naming the file

  @FUZ-018 @p1 @E2E-P4-16 @E2E-P9-03 @E2E-P1-06 @E2E-P4-18 @PAR-ENG-06 @in-process @gate @existing
  Scenario: FUZ-018 - Regression test previously fixed defects
    Given the upstream fixed-defect corpus cases fix1863, partialsetdoc test-issue-3369, test-issue-3376 and test-issue-3819, withkeyword test-with-function-mocks-issue-5299 and objectremoveidempotent
    When the conformance gate runs them through FacadeConformanceTarget
    Then every one passes and the gate has zero unclassified failures (E2E-P4-16)
    And every entry in exclusions.json has a non-empty reason and owner and names an existing case (E2E-P9-03), and PAR-ENG-06 later empties the file
    And a golden whose input changed without regeneration fails StaleGoldenTests with the input path (E2E-P1-06)

  @FUZ-019 @p1 @PAR-FUZZ-13 @E2E-P4-18 @E2E-P1-07 @E2E-P1-06 @PAR-TRC-01 @PAR-LANG-07 @golden @off-gate @new
  Scenario: FUZ-019 - Differential testing across OPA versions
    Given the seeded program generator of FUZ-002, opa exactly 1.23.0 on PATH (the regen-goldens version guard) and the built opanet tool
    When pwsh scripts/fuzz-differential.ps1 -Count 5000 runs opa eval --format json and opanet eval --format json on each generated program
    Then stdout and exit code are equal for every program, except programs where opanet exits 2 with opanet_missing_builtins, which are counted separately
    And each mismatch is saved as a candidate differential fixture for review and the script exits non-zero
    And during a PD-1 re-sync, -OldOpa and -NewOpa on the same seeds list every program whose opa output changed between versions, attached to the re-sync change

  @FUZ-020 @p1 @PAR-CMP-05 @process @ci-only @planned @scope-gated
  Scenario: FUZ-020 - Differential testing between native and Wasm execution
    Given PD-3 has lifted Wasm (PD-4 recommends never lifting) and a Wasm build of the corpus policies
    When the corpus cases are evaluated through the Wasm target
    Then every result equals the corpus expectation that the native engine meets on the gate
