@opa @ts_19
Feature: Concurrency
  Verify the documented behavior and configured acceptance contract.

  @CON-001 @p0
  Scenario: CON-001 - Parallel policy evaluation
    Given an OPA instance with 32 workers and versioned policies and data
    When exercise Parallel policy evaluation while workers continuously evaluate known inputs
    Then every decision belongs to a complete committed state and race detection reports no data races

  @CON-002 @p0
  Scenario: CON-002 - Parallel prepared-query evaluation
    Given an OPA instance with 32 workers and versioned policies and data
    When exercise Parallel prepared-query evaluation while workers continuously evaluate known inputs
    Then every decision belongs to a complete committed state and race detection reports no data races

  @CON-003 @p0
  Scenario: CON-003 - Simultaneous policy updates
    Given an OPA instance with 32 workers and versioned policies and data
    When exercise Simultaneous policy updates while workers continuously evaluate known inputs
    Then every decision belongs to a complete committed state and race detection reports no data races

  @CON-004 @p0
  Scenario: CON-004 - Simultaneous data updates
    Given an OPA instance with 32 workers and versioned policies and data
    When exercise Simultaneous data updates while workers continuously evaluate known inputs
    Then every decision belongs to a complete committed state and race detection reports no data races

  @CON-005 @p0
  Scenario: CON-005 - Policy update during evaluation
    Given an OPA instance with 32 workers and versioned policies and data
    When exercise Policy update during evaluation while workers continuously evaluate known inputs
    Then every decision belongs to a complete committed state and race detection reports no data races

  @CON-006 @p0
  Scenario: CON-006 - Data update during evaluation
    Given an OPA instance with 32 workers and versioned policies and data
    When exercise Data update during evaluation while workers continuously evaluate known inputs
    Then every decision belongs to a complete committed state and race detection reports no data races

  @CON-007 @p0
  Scenario: CON-007 - Bundle activation during evaluation
    Given an OPA instance with 32 workers and versioned policies and data
    When exercise Bundle activation during evaluation while workers continuously evaluate known inputs
    Then every decision belongs to a complete committed state and race detection reports no data races

  @CON-008 @p0
  Scenario: CON-008 - Configuration reload during evaluation
    Given an OPA instance with 32 workers and versioned policies and data
    When exercise Configuration reload during evaluation while workers continuously evaluate known inputs
    Then every decision belongs to a complete committed state and race detection reports no data races

  @CON-009 @p0
  Scenario: CON-009 - Concurrent cache access
    Given an OPA instance with 32 workers and versioned policies and data
    When exercise Concurrent cache access while workers continuously evaluate known inputs
    Then every decision belongs to a complete committed state and race detection reports no data races

  @CON-010 @p1
  Scenario: CON-010 - Concurrent log delivery and evaluation
    Given an OPA instance with 32 workers and versioned policies and data
    When exercise Concurrent log delivery and evaluation while workers continuously evaluate known inputs
    Then every decision belongs to a complete committed state and race detection reports no data races

  @CON-011 @p0
  Scenario: CON-011 - Transaction lock contention
    Given an OPA instance with 32 workers and versioned policies and data
    When exercise Transaction lock contention while workers continuously evaluate known inputs
    Then every decision belongs to a complete committed state and race detection reports no data races

  @CON-012 @p0
  Scenario: CON-012 - Deadlock detection
    Given an OPA instance with 32 workers and versioned policies and data
    When exercise Deadlock detection while workers continuously evaluate known inputs
    Then every decision belongs to a complete committed state and race detection reports no data races

  @CON-013 @p0
  Scenario: CON-013 - Data race detection
    Given an OPA instance with 32 workers and versioned policies and data
    When exercise Data race detection while workers continuously evaluate known inputs
    Then every decision belongs to a complete committed state and race detection reports no data races

  @CON-014 @p1
  Scenario: CON-014 - Goroutine leak detection
    Given an OPA instance with 32 workers and versioned policies and data
    When exercise Goroutine leak detection while workers continuously evaluate known inputs
    Then every decision belongs to a complete committed state and race detection reports no data races

  @CON-015 @p0
  Scenario: CON-015 - Shutdown with in-flight requests
    Given an OPA instance with 32 workers and versioned policies and data
    When exercise Shutdown with in-flight requests while workers continuously evaluate known inputs
    Then every decision belongs to a complete committed state and race detection reports no data races

