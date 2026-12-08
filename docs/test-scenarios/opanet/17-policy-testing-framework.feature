@opanet @ts_17 @tooling @policy-testing
Feature: Policy testing framework
  OpaNet acceptance scenarios for catalog TS-17. Coverage map: docs/test-scenarios/coverage-map.md
  The test runner is "opanet test" backed by RegoTestRunner (PG-19, deferred work in tech-spec section 4.1).
  Commands run in-process through CliApp on a TempDirFixture; outputs are compared with "opa test" 1.23.0 goldens.
  Exit codes follow upstream: 0 when every test passes, 2 when any test fails or errors.

  Background:
    Given "x_test.rego" in package "x_test" holds "test_pass if true", "test_fail if false", "todo_test_later if true", "test_error if 1 / 0 == 0" and "test_p[name] if { some name in [\"a\", \"b\"] }"

  @TST-001 @p0 @PAR-CLI-09 @in-process @local-fs @golden @gate @planned
  Scenario: TST-001 - Discover test rules with test_ prefix
    Given "x_test.rego" also defines a helper rule "check if true" without the test_ prefix
    When "opanet test -v ." runs
    Then the verbose output lists exactly the test_ rules and the todo_ rule, as the "opa test -v" golden does
    And "check" is not run or reported

  @TST-002 @p0 @PAR-CLI-09 @in-process @local-fs @golden @gate @planned
  Scenario: TST-002 - Passing test
    When "opanet test -v ." runs
    Then "data.x_test.test_pass" is reported as PASS in the golden's format

  @TST-003 @p0 @PAR-CLI-09 @in-process @local-fs @golden @gate @planned
  Scenario: TST-003 - Failing test
    When "opanet test ." runs
    Then "data.x_test.test_fail" is reported as FAIL with its location
    And the exit code is 2

  @TST-004 @p0 @PAR-CLI-09 @PAR-TST-01 @in-process @local-fs @golden @gate @new
  Scenario: TST-004 - Test returning undefined
    Given "u_test.rego" with "test_ok if true", "test_false if false" and "test_undefined if input.missing == 1"
    When "opanet test --format json ." runs
    Then "test_undefined" and "test_false" are both reported with "fail": true and no "error" field, as the "opa test" golden
    And the summary is PASS 1/3, FAIL 2/3 and the exit code is 2

  @TST-005 @p0 @PAR-CLI-09 @in-process @local-fs @golden @gate @planned
  Scenario: TST-005 - Test producing runtime error
    When "opanet test ." runs
    Then "data.x_test.test_error" is reported as ERROR with OPA's divide-by-zero builtin error
    And the other tests still run and the exit code is 2

  @TST-006 @p1 @PAR-CLI-09 @in-process @local-fs @golden @gate @planned
  Scenario: TST-006 - Skip test using todo_
    When "opanet test -v ." runs
    Then "todo_test_later" is reported as SKIPPED and counted as a skip
    And "opanet test -z ." on a directory holding only that rule exits 0

  @TST-007 @p1 @PAR-CLI-09 @in-process @local-fs @golden @gate @planned
  Scenario: TST-007 - Filter tests using name patterns
    When "opanet test -r 'test_p' ." runs
    Then only "test_p" and its sub-cases run, as the "opa test -r" golden shows
    And "opanet test --fail-on-empty -r 'nomatch' ." exits non-zero

  @TST-008 @p0 @PAR-CLI-09 @in-process @local-fs @golden @gate @planned
  Scenario: TST-008 - Run parameterized tests
    When "opanet test -v ." runs
    Then "test_p" is reported with 2 sub-cases named "a" and "b", as the golden shows

  @TST-009 @p0 @PAR-TST-02 @in-process @local-fs @golden @gate @new
  Scenario: TST-009 - Run data-driven tests
    Given "policy/authz.rego" allowing users in data.admins, "fixtures/data.json" = {"admins": ["alice"]}, and "fixtures/cases/data.yaml" with cases alice (want true), bob and eve (want false)
    And "tests/authz_test.rego" with "test_case[name]" over data.cases and "test_all" using every
    When "opanet test policy/ tests/ fixtures/ --format json" runs
    Then 3 sub-cases named alice, bob and eve pass and "test_all" passes, equal to the "opa test" golden, exit 0
    And after eve's want is edited to true exactly the eve sub-case and "test_all" fail, exit 2

  @TST-010 @p0 @PAR-ENG-01 @PAR-TST-03 @in-process @local-fs @golden @gate @new
  Scenario: TST-010 - Mock input
    Given "authz.rego" with "allow if is_admin(input.user)" and data.admins = ["alice"]
    And "test_input if authz.allow with input as {\"user\": \"alice\"}"
    When "opanet test -v ." runs, then a copy without the with clause
    Then the first reports PASS and the copy reports FAIL with exit 2

  @TST-011 @p0 @PAR-ENG-01 @PAR-TST-03 @in-process @local-fs @golden @gate @new
  Scenario: TST-011 - Mock data
    Given "test_data if authz.allow with input as {\"user\": \"bob\"} with data.admins as [\"bob\"]"
    When "opanet test -v ." runs, then a copy without the data mock
    Then the first reports PASS and the copy reports FAIL

  @TST-012 @p0 @PAR-ENG-01 @PAR-TST-03 @in-process @local-fs @golden @gate @new
  Scenario: TST-012 - Mock built-in functions
    Given "too_many if count(input.items) > 3"
    And "test_builtin if authz.too_many with input.items as [1] with count as 100" and "test_builtin_fn" mocking count with "mock_count(_) := 10"
    When "opanet test -v ." runs
    Then both tests PASS, and without the count mocks both FAIL
    And mocking count with a function of the wrong arity is a compile error with OPA's "rego_type_error", exit 1

  @TST-013 @p0 @PAR-ENG-01 @PAR-TST-03 @in-process @local-fs @golden @gate @new
  Scenario: TST-013 - Mock user-defined functions
    Given "test_user_fn if authz.allow with input as {\"user\": \"eve\"} with data.authz.is_admin as mock_true" and "mock_true(_) := true"
    When "opanet test -v ." runs
    Then "test_user_fn" passes, equal to the "opa test" golden
    And without the function mock it fails

  @TST-014 @p1 @PAR-CLI-10 @in-process @golden @gate @planned
  Scenario: TST-014 - Generate coverage report
    Given a policy with an indexed-out rule and an early-exit rule, and tests covering 60% of lines
    When "opanet test --coverage --format json ." runs
    Then covered and not-covered ranges and the "index_excluded" and "early_exit" reasons equal the golden

  @TST-015 @p1 @PAR-CLI-10 @in-process @golden @gate @planned
  Scenario: TST-015 - Enforce coverage threshold
    Given the same policy and tests covering 60% of lines
    When "opanet test --coverage --threshold 80 ." runs
    Then it exits non-zero with OPA's threshold message
    And "--threshold 101" is a usage error

  @TST-016 @p1 @PAR-CLI-09 @in-process @local-fs @golden @gate @planned
  Scenario: TST-016 - Generate JSON test report
    When "opanet test --format json ." runs
    Then the JSON report equals the "opa test --format json" golden after removing duration fields

  @TST-017 @p1 @PAR-CLI-09 @in-process @local-fs @golden @gate @planned
  Scenario: TST-017 - Generate failure diagnostics
    When "opanet test --explain fails ." and "opanet test --explain fails --var-values ." run
    Then each output equals the golden, showing the failing expression of "test_fail" with its location and variable values

  @TST-018 @p0 @PAR-CLI-09 @PAR-TST-04 @in-process @gate @new
  Scenario: TST-018 - Test timeout
    Given CliApp with an injected FakeTimeProvider and the test-only blocking builtin "test.block()"
    And "t_test.rego" with "test_fast if true", "test_slow if test.block()" and "test_after if true"
    When "opanet test --timeout 100ms --format json ." runs and the fake time advances 100 ms once test_slow is blocked
    Then "test_slow" is reported with an error whose code is "eval_cancel_error"
    And "test_fast" and "test_after" pass and the exit code is 2

  @TST-019 @p0 @PAR-TST-02 @in-process @local-fs @golden @gate @new
  Scenario: TST-019 - Test execution with bundles
    Given "bundle/" with .manifest roots ["authz", "admins"], the authz policy, data.json and a test in "package authz.test"
    When "opanet test -b bundle/" runs
    Then the bundle's test passes as the "opa test -b" golden shows and the exit code is 0
    And a bundle whose data lies outside its roots fails to load with "opanet_invalid_bundle", exit 1, and runs no test

  @TST-020 @p1 @PAR-CLI-12 @local-fs @gate @planned
  Scenario: TST-020 - Test execution in watch mode
    Given "opanet test --watch" running in-process on a TempDirFixture with one passing test
    When the test file is edited to fail, a data file is removed, and a syntax error is introduced and then fixed
    Then a new run is printed after each change within 10 s: fail, a re-run, a parse error, then pass
    And cancelling the watch stops it within 5 s

  @TST-021 @p1 @PAR-CLI-11 @in-process @gate @planned
  Scenario: TST-021 - Benchmark individual policies
    When "opanet test --bench --format json ." runs on a directory with a passing and a failing test
    Then each benchmarked test reports upstream's keys "N", "ns_per_op", "allocs_per_op" and "bytes_per_op"
    And the failing test is reported as a failure

  @TST-022 @p0 @PAR-TST-05 @in-process @local-fs @gate @new
  Scenario: TST-022 - Test isolation
    Given data.json = {"cfg": {"enabled": true}}, package "a_test" with tests that mock data.cfg.enabled and input, and package "b_test" with "test_data_intact", "test_no_input" and its own "test_mock_data"
    When "opanet test --format json ." runs 5 times, then with "--parallel 1", "--parallel 4" and "-r 'b_test'"
    Then every run passes all selected tests and the reports are identical apart from durations
    And the two "test_mock_data" rules are reported separately under "data.a_test" and "data.b_test"
