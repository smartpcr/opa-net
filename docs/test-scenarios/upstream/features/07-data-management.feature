@opa @ts_07
Feature: Data management
  Verify the documented behavior and configured acceptance contract.

  @DAT-001 @p0
  Scenario: DAT-001 - Create data document
    Given an OPA server with data /example containing {"a":1,"items":[1,2]}
    When perform the data operation for Create data document
    Then the following holds: created path returns supplied JSON

  @DAT-002 @p0
  Scenario: DAT-002 - Retrieve data document
    Given an OPA server with data /example containing {"a":1,"items":[1,2]}
    When perform the data operation for Retrieve data document
    Then the following holds: GET returns the seeded JSON

  @DAT-003 @p0
  Scenario: DAT-003 - Replace data document
    Given an OPA server with data /example containing {"a":1,"items":[1,2]}
    When perform the data operation for Replace data document
    Then the following holds: replacement removes obsolete fields

  @DAT-004 @p0
  Scenario: DAT-004 - Delete data document
    Given an OPA server with data /example containing {"a":1,"items":[1,2]}
    When perform the data operation for Delete data document
    Then the following holds: deleted path is undefined

  @DAT-005 @p0
  Scenario: DAT-005 - Patch data using JSON Patch
    Given an OPA server with data /example containing {"a":1,"items":[1,2]}
    When perform the data operation for Patch data using JSON Patch
    Then the following holds: patch produces the expected JSON

  @DAT-006 @p0
  Scenario: DAT-006 - Add nested object
    Given an OPA server with data /example containing {"a":1,"items":[1,2]}
    When perform the data operation for Add nested object
    Then the following holds: nested key is present

  @DAT-007 @p0
  Scenario: DAT-007 - Update nested array
    Given an OPA server with data /example containing {"a":1,"items":[1,2]}
    When perform the data operation for Update nested array
    Then the following holds: array element changes at the selected index

  @DAT-008 @p0
  Scenario: DAT-008 - Remove nested value
    Given an OPA server with data /example containing {"a":1,"items":[1,2]}
    When perform the data operation for Remove nested value
    Then the following holds: selected key is absent and siblings remain

  @DAT-009 @p0
  Scenario: DAT-009 - Handle nonexistent data path
    Given an OPA server with data /example containing {"a":1,"items":[1,2]}
    When perform the data operation for Handle nonexistent data path
    Then the following holds: missing document has no result

  @DAT-010 @p0
  Scenario: DAT-010 - Reject invalid JSON
    Given an OPA server with data /example containing {"a":1,"items":[1,2]}
    When perform the data operation for Reject invalid JSON
    Then the following holds: malformed JSON is rejected without mutation

  @DAT-011 @p0
  Scenario: DAT-011 - Reject invalid patch operation
    Given an OPA server with data /example containing {"a":1,"items":[1,2]}
    When perform the data operation for Reject invalid patch operation
    Then the following holds: invalid operation is rejected without mutation

  @DAT-012 @p0
  Scenario: DAT-012 - Atomic multi-operation patch
    Given an OPA server with data /example containing {"a":1,"items":[1,2]}
    When perform the data operation for Atomic multi-operation patch
    Then the following holds: all patch operations commit together or none commit

  @DAT-013 @p0
  Scenario: DAT-013 - Roll back failed update
    Given an OPA server with data /example containing {"a":1,"items":[1,2]}
    When perform the data operation for Roll back failed update
    Then the following holds: original JSON remains unchanged

  @DAT-014 @p0
  Scenario: DAT-014 - Prevent conflicts with virtual documents
    Given an OPA server with data /example containing {"a":1,"items":[1,2]}
    When perform the data operation for Prevent conflicts with virtual documents
    Then the following holds: write conflicting with virtual rule is rejected

  @DAT-015 @p0
  Scenario: DAT-015 - Prevent modification of bundle-owned data
    Given an OPA server with data /example containing {"a":1,"items":[1,2]}
    When perform the data operation for Prevent modification of bundle-owned data
    Then the following holds: bundle-owned path remains unchanged

  @DAT-016 @p1
  Scenario: DAT-016 - Load large data document
    Given an OPA server with data /example containing {"a":1,"items":[1,2]}
    When perform the data operation for Load large data document
    Then the following holds: loaded document matches input and is queryable

  @DAT-017 @p0
  Scenario: DAT-017 - Evaluate updated data immediately
    Given an OPA server with data /example containing {"a":1,"items":[1,2]}
    When perform the data operation for Evaluate updated data immediately
    Then the following holds: subsequent decision uses updated data

  @DAT-018 @p0
  Scenario: DAT-018 - Read consistency during data update
    Given an OPA server with data /example containing {"a":1,"items":[1,2]}
    When perform the data operation for Read consistency during data update
    Then the following holds: each read sees a complete old or new document

