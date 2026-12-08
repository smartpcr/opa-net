@opa @ts_11
Feature: Decision logging
  Verify the documented behavior and configured acceptance contract.

  @LOG-001 @p0
  Scenario: LOG-001 - Log successful policy decision
    Given a policy returning allow=true or false and a recording log sink
    When exercise Log successful policy decision and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-002 @p0
  Scenario: LOG-002 - Log denied policy decision
    Given a policy returning allow=true or false and a recording log sink
    When exercise Log denied policy decision and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-003 @p0
  Scenario: LOG-003 - Log undefined decision
    Given a policy returning allow=true or false and a recording log sink
    When exercise Log undefined decision and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-004 @p1
  Scenario: LOG-004 - Log evaluation error
    Given a policy returning allow=true or false and a recording log sink
    When exercise Log evaluation error and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-005 @p0
  Scenario: LOG-005 - Generate unique decision ID
    Given a policy returning allow=true or false and a recording log sink
    When exercise Generate unique decision ID and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-006 @p1
  Scenario: LOG-006 - Include input and output data
    Given a policy returning allow=true or false and a recording log sink
    When exercise Include input and output data and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-007 @p0
  Scenario: LOG-007 - Include policy bundle revision
    Given a policy returning allow=true or false and a recording log sink
    When exercise Include policy bundle revision and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-008 @p1
  Scenario: LOG-008 - Include instance labels
    Given a policy returning allow=true or false and a recording log sink
    When exercise Include instance labels and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-009 @p0
  Scenario: LOG-009 - Upload decision logs to remote service
    Given a policy returning allow=true or false and a recording log sink
    When exercise Upload decision logs to remote service and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-010 @p1
  Scenario: LOG-010 - Batch log events
    Given a policy returning allow=true or false and a recording log sink
    When exercise Batch log events and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-011 @p1
  Scenario: LOG-011 - Compress log batches
    Given a policy returning allow=true or false and a recording log sink
    When exercise Compress log batches and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-012 @p0
  Scenario: LOG-012 - Handle failed log delivery
    Given a policy returning allow=true or false and a recording log sink
    When exercise Handle failed log delivery and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-013 @p1
  Scenario: LOG-013 - Retry log delivery
    Given a policy returning allow=true or false and a recording log sink
    When exercise Retry log delivery and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-014 @p0
  Scenario: LOG-014 - Enforce maximum buffer size
    Given a policy returning allow=true or false and a recording log sink
    When exercise Enforce maximum buffer size and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-015 @p1
  Scenario: LOG-015 - Report dropped events
    Given a policy returning allow=true or false and a recording log sink
    When exercise Report dropped events and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-016 @p0
  Scenario: LOG-016 - Mask sensitive input fields
    Given a policy returning allow=true or false and a recording log sink
    When exercise Mask sensitive input fields and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-017 @p0
  Scenario: LOG-017 - Mask sensitive output fields
    Given a policy returning allow=true or false and a recording log sink
    When exercise Mask sensitive output fields and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-018 @p0
  Scenario: LOG-018 - Drop events using filtering policy
    Given a policy returning allow=true or false and a recording log sink
    When exercise Drop events using filtering policy and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-019 @p1
  Scenario: LOG-019 - Console decision logging
    Given a policy returning allow=true or false and a recording log sink
    When exercise Console decision logging and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-020 @p1
  Scenario: LOG-020 - Custom decision-log plugin
    Given a policy returning allow=true or false and a recording log sink
    When exercise Custom decision-log plugin and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-021 @p1
  Scenario: LOG-021 - Oversized decision event
    Given a policy returning allow=true or false and a recording log sink
    When exercise Oversized decision event and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

  @LOG-022 @p1
  Scenario: LOG-022 - High-volume decision logging
    Given a policy returning allow=true or false and a recording log sink
    When exercise High-volume decision logging and collect emitted events
    Then captured events match the configured schema, decision IDs and filtering or delivery contract

