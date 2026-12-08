@opa @ts_05
Feature: Policy evaluation engine
  Verify the documented behavior and configured acceptance contract.

  @EVA-001 @p0
  Scenario: EVA-001 - Evaluate policy returning true
    Given a policy, input and reference decision for Evaluate policy returning true
    When evaluate the query using the selected runtime
    Then the following holds: true

  @EVA-002 @p0
  Scenario: EVA-002 - Evaluate policy returning false
    Given a policy, input and reference decision for Evaluate policy returning false
    When evaluate the query using the selected runtime
    Then the following holds: false

  @EVA-003 @p0
  Scenario: EVA-003 - Evaluate undefined decision
    Given a policy, input and reference decision for Evaluate undefined decision
    When evaluate the query using the selected runtime
    Then the following holds: undefined rather than false or null

  @EVA-004 @p0
  Scenario: EVA-004 - Evaluate scalar result
    Given a policy, input and reference decision for Evaluate scalar result
    When evaluate the query using the selected runtime
    Then the following holds: the expected scalar

  @EVA-005 @p0
  Scenario: EVA-005 - Evaluate structured JSON result
    Given a policy, input and reference decision for Evaluate structured JSON result
    When evaluate the query using the selected runtime
    Then the following holds: the expected object and field types

  @EVA-006 @p0
  Scenario: EVA-006 - Evaluate multiple matching rules
    Given a policy, input and reference decision for Evaluate multiple matching rules
    When evaluate the query using the selected runtime
    Then the following holds: all expected matches

  @EVA-007 @p0
  Scenario: EVA-007 - Evaluate conflicting rule results
    Given a policy, input and reference decision for Evaluate conflicting rule results
    When evaluate the query using the selected runtime
    Then the following holds: a rule conflict error

  @EVA-008 @p0
  Scenario: EVA-008 - Evaluate missing input
    Given a policy, input and reference decision for Evaluate missing input
    When evaluate the query using the selected runtime
    Then the following holds: the documented result for absent input

  @EVA-009 @p0
  Scenario: EVA-009 - Evaluate null input
    Given a policy, input and reference decision for Evaluate null input
    When evaluate the query using the selected runtime
    Then the following holds: the documented null result

  @EVA-010 @p0
  Scenario: EVA-010 - Evaluate malformed input
    Given a policy, input and reference decision for Evaluate malformed input
    When evaluate the query using the selected runtime
    Then the following holds: input decoding error

  @EVA-011 @p1
  Scenario: EVA-011 - Evaluate large input document
    Given a policy, input and reference decision for Evaluate large input document
    When evaluate the query using the selected runtime
    Then the following holds: correct result within configured limits

  @EVA-012 @p1
  Scenario: EVA-012 - Evaluate deeply nested input
    Given a policy, input and reference decision for Evaluate deeply nested input
    When evaluate the query using the selected runtime
    Then the following holds: correct nested lookup

  @EVA-013 @p0
  Scenario: EVA-013 - Evaluate cross-package dependencies
    Given a policy, input and reference decision for Evaluate cross-package dependencies
    When evaluate the query using the selected runtime
    Then the following holds: the imported decision

  @EVA-014 @p0
  Scenario: EVA-014 - Evaluate with overridden data
    Given a policy, input and reference decision for Evaluate with overridden data
    When evaluate the query using the selected runtime
    Then the following holds: only the overridden expression uses replacement data

  @EVA-015 @p0
  Scenario: EVA-015 - Evaluate with mocked functions
    Given a policy, input and reference decision for Evaluate with mocked functions
    When evaluate the query using the selected runtime
    Then the following holds: the mock result with no real external call

  @EVA-016 @p1
  Scenario: EVA-016 - Evaluate indexed rules
    Given a policy, input and reference decision for Evaluate indexed rules
    When evaluate the query using the selected runtime
    Then the following holds: same result as unindexed reference

  @EVA-017 @p1
  Scenario: EVA-017 - Evaluate unindexed rules
    Given a policy, input and reference decision for Evaluate unindexed rules
    When evaluate the query using the selected runtime
    Then the following holds: same result as indexed reference

  @EVA-018 @p1
  Scenario: EVA-018 - Early-exit optimization
    Given a policy, input and reference decision for Early-exit optimization
    When evaluate the query using the selected runtime
    Then the following holds: same decision as full evaluation

  @EVA-019 @p0
  Scenario: EVA-019 - Query cancellation
    Given a policy, input and reference decision for Query cancellation
    When evaluate the query using the selected runtime
    Then the following holds: cancellation error and worker exits

  @EVA-020 @p0
  Scenario: EVA-020 - Query timeout
    Given a policy, input and reference decision for Query timeout
    When evaluate the query using the selected runtime
    Then the following holds: deadline error and worker exits

  @EVA-021 @p0
  Scenario: EVA-021 - Built-in execution failure
    Given a policy, input and reference decision for Built-in execution failure
    When evaluate the query using the selected runtime
    Then the following holds: documented undefined result or strict-mode error

  @EVA-022 @p0
  Scenario: EVA-022 - Reuse prepared query
    Given a policy, input and reference decision for Reuse prepared query
    When evaluate the query using the selected runtime
    Then the following holds: correct result for each distinct input

  @EVA-023 @p1
  Scenario: EVA-023 - Inter-query caching
    Given a policy, input and reference decision for Inter-query caching
    When evaluate the query using the selected runtime
    Then the following holds: cache hit behavior matches configured cache contract

  @EVA-024 @p0
  Scenario: EVA-024 - Cache invalidation
    Given a policy, input and reference decision for Cache invalidation
    When evaluate the query using the selected runtime
    Then the following holds: updated value appears after configured invalidation

  @EVA-025 @p1
  Scenario: EVA-025 - Nondeterministic built-in evaluation
    Given a policy, input and reference decision for Nondeterministic built-in evaluation
    When evaluate the query using the selected runtime
    Then the following holds: result satisfies the nondeterministic function contract

  @EVA-026 @p0
  Scenario: EVA-026 - Partial evaluation equivalence
    Given a policy, input and reference decision for Partial evaluation equivalence
    When evaluate the query using the selected runtime
    Then the following holds: same result as direct evaluation

  @EVA-027 @p1
  Scenario: EVA-027 - Evaluation tracing
    Given a policy, input and reference decision for Evaluation tracing
    When evaluate the query using the selected runtime
    Then the following holds: trace contains expected rule events

  @EVA-028 @p1
  Scenario: EVA-028 - Evaluation profiling
    Given a policy, input and reference decision for Evaluation profiling
    When evaluate the query using the selected runtime
    Then the following holds: profile includes expected expression timings

  @EVA-029 @p0
  Scenario: EVA-029 - Input isolation between concurrent queries
    Given a policy, input and reference decision for Input isolation between concurrent queries
    When evaluate the query using the selected runtime
    Then the following holds: no result contains another request input

  @EVA-030 @p0
  Scenario: EVA-030 - Deterministic results for deterministic policies
    Given a policy, input and reference decision for Deterministic results for deterministic policies
    When evaluate the query using the selected runtime
    Then the following holds: repeated results are identical

