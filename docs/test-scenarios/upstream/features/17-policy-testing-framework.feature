@opa @ts_17
Feature: Policy testing framework
  Verify the documented behavior and configured acceptance contract.

  @TST-001 @p0
  Scenario: TST-001 - Discover test rules with test_ prefix
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Discover test rules with test_ prefix using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-002 @p0
  Scenario: TST-002 - Passing test
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Passing test using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-003 @p0
  Scenario: TST-003 - Failing test
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Failing test using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-004 @p0
  Scenario: TST-004 - Test returning undefined
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Test returning undefined using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-005 @p0
  Scenario: TST-005 - Test producing runtime error
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Test producing runtime error using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-006 @p1
  Scenario: TST-006 - Skip test using todo_
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Skip test using todo_ using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-007 @p1
  Scenario: TST-007 - Filter tests using name patterns
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Filter tests using name patterns using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-008 @p0
  Scenario: TST-008 - Run parameterized tests
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Run parameterized tests using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-009 @p0
  Scenario: TST-009 - Run data-driven tests
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Run data-driven tests using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-010 @p0
  Scenario: TST-010 - Mock input
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Mock input using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-011 @p0
  Scenario: TST-011 - Mock data
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Mock data using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-012 @p0
  Scenario: TST-012 - Mock built-in functions
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Mock built-in functions using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-013 @p0
  Scenario: TST-013 - Mock user-defined functions
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Mock user-defined functions using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-014 @p1
  Scenario: TST-014 - Generate coverage report
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Generate coverage report using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-015 @p1
  Scenario: TST-015 - Enforce coverage threshold
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Enforce coverage threshold using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-016 @p1
  Scenario: TST-016 - Generate JSON test report
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Generate JSON test report using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-017 @p1
  Scenario: TST-017 - Generate failure diagnostics
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Generate failure diagnostics using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-018 @p0
  Scenario: TST-018 - Test timeout
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Test timeout using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-019 @p0
  Scenario: TST-019 - Test execution with bundles
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Test execution with bundles using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-020 @p1
  Scenario: TST-020 - Test execution in watch mode
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Test execution in watch mode using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-021 @p1
  Scenario: TST-021 - Benchmark individual policies
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Benchmark individual policies using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

  @TST-022 @p0
  Scenario: TST-022 - Test isolation
    Given a fixture suite with a passing rule, a failing rule and a controlled error
    When exercise Test isolation using opa test or its benchmark mode
    Then reported test names, statuses, counts and exit code match the selected fixture

