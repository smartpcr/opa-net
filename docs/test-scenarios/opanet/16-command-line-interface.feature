@opanet @ts_16 @tooling @cli
Feature: Command-line interface
  OpaNet acceptance scenarios for catalog TS-16. Coverage map: docs/test-scenarios/coverage-map.md
  The tool is "opanet" (package OpaNet.Cli). In-process scenarios run CliApp with captured stdout, stderr and exit
  code; goldens come from the real opa 1.23.0 binary. Exit codes: 0 ok, 1 policy/compile/eval error or --fail
  condition, 2 usage or configuration error. "opa run" (server, REPL, config, watch) is scope-gated by D6.

  Background:
    Given "policy/authz.rego" is the brief's v2 policy deciding "data.authz.allow"

  @CLI-001 @p0 @PAR-CLI-25 @process @ci-only @scope-gated
  Scenario: CLI-001 - opa run interactive mode
    Given opanet installed offline from ./packages and a temp directory with "policy.rego" and "input.json" = {"user": "alice"}
    When "opanet run policy.rego repl.input:input.json" starts with piped stdin and receives "data.example.allow", "input.user", "x := 1 + 1", "x", "show" and "exit"
    Then stdout equals the "opa run" 1.23.0 transcript golden apart from the banner version line
    And the process exits 0 and no file in the temp directory changes

  @CLI-002 @p0 @PAR-SRV-01 @PAR-SRV-06 @process @ci-only @planned @scope-gated
  Scenario: CLI-002 - opa run --server
    Given "opanet run --server --addr 127.0.0.1:0 --log-format json" started with a policy file and a data file
    When GET /health is polled and then GET /v1/data/x/allow?input=... and POST /v1/data/x/allow are sent
    Then /health returns 200
    And the status codes and bodies equal upstream's

  @CLI-003 @p0 @E2E-P5-06 @E2E-P5-07 @E2E-P5-08 @PAR-CLI-01 @PAR-CLI-02 @PAR-CLI-03 @PAR-CLI-04 @PAR-CLI-05 @in-process @golden @gate @existing
  Scenario: CLI-003 - opa eval
    Given "input.json" = {"user":{"admin":true}}
    When "opanet eval -d policy/ -i input.json data.authz.allow --format json" runs
    Then stdout equals "goldens/cli/eval-authz.json" and the exit code is 0
    And with "--rego-version 1" the v1 "not" semantics apply

  @CLI-004 @p0 @PAR-CLI-09 @in-process @local-fs @golden @gate @planned
  Scenario: CLI-004 - opa test
    Given a test file with a passing, a failing, a todo_, an erroring and a 2-case parameterized test
    When "opanet test ." runs
    Then the output equals the "opa test" golden with 1 pass, 1 fail, 1 skip, 1 error and 2 sub-cases
    And the exit code is 2

  @CLI-005 @p0 @E2E-P5-10 @E2E-P5-07 @PAR-CLI-08 @in-process @gate @existing
  Scenario: CLI-005 - opa check
    Given "policy/age.rego" = "package age" with "p if input.user.age == \"x\"" and "schema/input.json"
    When "opanet check --strict -s schema/ policy/ --format json" runs
    Then the exit code is 1 and the JSON lists one "rego_type_error" at "policy/age.rego" row 2
    And "opanet check policy/" with an added unsafe-variable file exits 1 with "rego_unsafe_var_error"

  @CLI-006 @p1 @E2E-P5-09 @E2E-P5-11 @PAR-CLI-06 @local-fs @golden @gate @existing
  Scenario: CLI-006 - opa fmt
    Given an unformatted "a.rego" in a TempDirFixture
    When "opanet fmt a.rego" runs, then "opanet fmt -w a.rego" twice
    Then the first stdout equals the "opa fmt" golden and leaves the file untouched
    And after the first -w the file equals the formatter output, and the second -w leaves it byte-identical with an unchanged last-write time

  @CLI-007 @p0 @E2E-P5-12 @PAR-BND-06 @local-fs @gate @existing
  Scenario: CLI-007 - opa build
    Given a TempDirFixture with "policy/authz.rego" and "input.json"
    When "opanet build -b policy/ -o bundle.tar.gz" runs, then "opanet eval -b bundle.tar.gz -i input.json data.authz.allow --format json"
    Then "bundle.tar.gz" exists and its .manifest has rego_version 2
    And the eval output equals that of "opanet eval -d policy/"

  @CLI-008 @p1 @PAR-CLI-11 @in-process @gate @planned
  Scenario: CLI-008 - opa bench
    Given a query, a data file and an input file
    When "opanet bench --count 2 --benchmem --format json" runs
    Then the JSON has upstream's keys "N", "ns_per_op", "allocs_per_op", "bytes_per_op" and metrics
    And an invalid input file exits 1 with OPA's message and "--count -1" is a usage error

  @CLI-009 @p1 @PAR-CLI-16 @local-fs @golden @gate @planned
  Scenario: CLI-009 - opa inspect
    Given a bundle directory and its tarball with a manifest, two namespaces and annotations with labels
    When "opanet inspect" runs on each with "--format pretty", "--format json" and "-a"
    Then each output equals the "opa inspect" golden
    And inspecting two bundles at once is a usage error

  @CLI-010 @p1 @E2E-P5-09 @PAR-CLI-07 @golden @gate @existing
  Scenario: CLI-010 - opa parse
    Given "authz.rego" in an in-memory file view
    When "opanet parse --format json --rego-version 1 policy/authz.rego" runs
    Then stdout equals "goldens/cli/parse-authz.json" and the exit code is 0

  @CLI-011 @p1 @PAR-CLI-15 @in-process @golden @gate @planned
  Scenario: CLI-011 - opa deps
    Given a policy whose rule depends on base data, another rule and an else body
    When "opanet deps data.x.allow -d policy/ --format json" and "--format pretty" run
    Then each output equals the "opa deps" golden, including dependencies found through else

  @CLI-012 @p1 @PAR-CLI-13 @in-process @golden @gate @planned
  Scenario: CLI-012 - opa capabilities
    When "opanet capabilities --current" and "opanet capabilities --version v1.23.0" run
    Then each prints the 1.23.0 capabilities JSON restricted to OpaNet's supported profile, listing omitted builtins on stderr
    And "opanet capabilities" with no arguments is a usage error

  @CLI-013 @p1 @PAR-CLI-14 @in-process @gate @planned
  Scenario: CLI-013 - opa version
    Given a build stamped by Nerdbank.GitVersioning
    When "opanet version" runs
    Then it prints "Version", "Build Commit", "Build Timestamp", "Platform", "Rego Version" and "OPA Capabilities: 1.23.0" lines and a ".NET Runtime" line
    And "opanet version --check" reports that update checks are disabled

  @CLI-014 @p0 @E2E-P5-06 @golden @gate @existing
  Scenario: CLI-014 - Load input from file
    Given "input.json" = {"user":{"admin":true}} in an in-memory file view
    When "opanet eval -d policy/ -i input.json data.authz.allow --format json" runs
    Then stdout equals the "opa eval" golden "goldens/cli/eval-authz.json" with value true

  @CLI-015 @p0 @PAR-CLI-01 @PAR-CLI-17 @in-process @local-fs @golden @gate @planned
  Scenario: CLI-015 - Load input from standard input
    Given "input.json" = {"user":{"admin":true}}
    When "opanet eval -d policy/ -I data.authz.allow" runs with the input on stdin, and "opanet eval --stdin -d policy/" with the query on stdin
    Then each stdout and exit code equals the "opa eval" golden for the same arguments

  @CLI-016 @p0 @PAR-CLI-17 @PAR-CLI-26 @in-process @local-fs @golden @gate @new
  Scenario: CLI-016 - Recursively load policy directories
    Given "root/a/p.rego" with "package a" and "allow if data.a.cfg.on", "root/a/b/q.rego" with "package a.b" and "n := count(data.a.b.items)", and "root/a/cfg.json" = {"cfg": {"on": true}}
    When "opanet eval -d root/ '[data.a.allow, data.a.b.n]' --format json" runs with "root/a/b/items.yaml" = "items: [1, 2, 3]"
    Then the value is [true, 3] and equals the "opa eval" golden
    And "root/README.txt" is ignored and the exit code is 0

  @CLI-017 @p0 @PAR-CLI-26 @in-process @local-fs @golden @gate @new
  Scenario: CLI-017 - Load JSON and YAML data
    Given "root/a/cfg.json" = {"cfg": {"on": true}}, "root/a/b/items.yaml" = "items: [1, 2, 3]", "root/a/c/d/extra.yml" = "k: v" and "root/top.json" = {"t": 1}
    When "opanet eval -d root/ '[data.a.cfg.on, data.a.b.items, data.a.c.d.k, data.t]'" and "opanet eval -d root/a/b/items.yaml data.items" run
    Then the first prints [true, [1, 2, 3], "v", 1] and the second [1, 2, 3], each equal to its "opa eval" golden
    And a YAML file with a syntax error exits 1 with OPA's YAML error and no result

  @CLI-018 @p0 @E2E-P5-06 @golden @gate @existing
  Scenario: CLI-018 - Output JSON format
    When "opanet eval -d policy/ -i input.json data.authz.allow --format json" runs
    Then stdout equals "goldens/cli/eval-authz.json" byte for byte, the "opa eval --format json" result shape

  @CLI-019 @p1 @PAR-CLI-02 @in-process @golden @gate @planned
  Scenario: CLI-019 - Output human-readable format
    Given queries returning a set, an object, bindings and an undefined result
    When "opanet eval --format pretty" and "--format pretty --pretty-limit 10" run
    Then each output equals the "opa eval" golden byte for byte

  @CLI-020 @p1 @PAR-CLI-02 @in-process @golden @gate @planned
  Scenario: CLI-020 - Output raw values
    Given queries returning a string, a number and an object
    When "opanet eval --format raw" runs, and "--format values", "--format bindings" and "--format discard"
    Then each output equals the "opa eval" golden byte for byte

  @CLI-021 @p0 @E2E-P5-07 @in-process @gate @existing
  Scenario Outline: CLI-021 - Exit code correctness
    When "opanet <args>" runs against an in-memory file view with "policy/authz.rego"
    Then the exit code is <exit> and <stream> contains "<text>"

    Examples:
      | args                                                                     | exit | stream | text                         |
      | eval -d policy/ -i suspended.json data.authz.allow --fail                | 1    | stdout | {}                           |
      | eval -d policy/ -i admin.json data.authz.allow --fail-defined            | 1    | stdout | "value": true                |
      | eval -d policy/ data.authz.allow --rego-version 0                        | 2    | stderr | opanet_invalid_rego_version  |
      | check policy/ (with bad.rego holding an unsafe variable)                 | 1    | stderr | rego_unsafe_var_error        |
      | eval -d policy/ data.authz.allow --capabilities caps/opa-1.23.0.json     | 2    | stderr | opanet_missing_builtins      |

  @CLI-022 @p1 @E2E-P5-07 @PAR-CLI-11 @PAR-CLI-10 @in-process @gate @existing
  Scenario: CLI-022 - Invalid command-line arguments
    When "opanet eval -d policy/ --no-such-flag data.authz.allow" runs
    Then the exit code is 2 and stderr contains "no-such-flag"
    And "opanet eval -d policy/ data.authz.allow --rego-version 0" exits 2 with "opanet_invalid_rego_version"

  @CLI-023 @p0 @PAR-CP-09 @process @ci-only @planned @scope-gated
  Scenario: CLI-023 - Configuration overrides
    Given a config file for "opanet run --server" and "--set" and "--set-file" overrides of keys it also sets
    When the server starts
    Then the overrides win over the file
    And /v1/config reflects the merged, redacted configuration

  @CLI-024 @p0 @PAR-CP-09 @PAR-CLI-19 @process @ci-only @planned @scope-gated
  Scenario: CLI-024 - Environment variable substitution
    Given a config file containing "${TOKEN}" and TOKEN set in the server's environment
    When "opanet run --server -c config.yaml" starts
    Then the token is substituted and /v1/config omits its value
    And separately, OPANET_EVAL_FORMAT=pretty set through an injected environment makes "opanet eval '1+1'" print pretty output while an explicit "--format json" wins

  @CLI-025 @p1 @PAR-SRV-14 @PAR-CLI-12 @process @ci-only @planned @scope-gated
  Scenario: CLI-025 - Watch mode and policy reload
    Given "opanet run --server -w" with a policy file
    When the file is changed to a new decision, then to a syntax error, then fixed
    Then decisions follow the change, the syntax error is logged while the previous policy keeps serving, and the fix is picked up
    And "opanet test --watch" (in scope) re-runs after each file change

  @CLI-026 @p0 @PAR-NET-08 @process @ci-only @planned @scope-gated
  Scenario: CLI-026 - Graceful shutdown
    Given "opanet run --server" with "--shutdown-wait-period 2 --shutdown-grace-period 1"
    When the test sends an interrupt and polls /health every 100 ms
    Then /health still answers 1.5 s after the signal
    And the process exits within 4 s
