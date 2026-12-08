@opa @ts_13
Feature: Storage and transactions
  Verify the documented behavior and configured acceptance contract.

  @STO-001 @p0
  Scenario: STO-001 - In-memory storage initialization
    Given an isolated store initialized with /a=1 and /b=1
    When exercise In-memory storage initialization with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-002 @p0
  Scenario: STO-002 - Disk-backed storage initialization
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Disk-backed storage initialization with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-003 @p0
  Scenario: STO-003 - Read transaction
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Read transaction with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-004 @p0
  Scenario: STO-004 - Write transaction
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Write transaction with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-005 @p0
  Scenario: STO-005 - Commit transaction
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Commit transaction with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-006 @p0
  Scenario: STO-006 - Abort transaction
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Abort transaction with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-007 @p0
  Scenario: STO-007 - Atomic multi-document update
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Atomic multi-document update with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-008 @p0
  Scenario: STO-008 - Concurrent readers
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Concurrent readers with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-009 @p0
  Scenario: STO-009 - Concurrent writers
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Concurrent writers with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-010 @p0
  Scenario: STO-010 - Reader/writer isolation
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Reader/writer isolation with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-011 @p0
  Scenario: STO-011 - Transaction cancellation
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Transaction cancellation with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-012 @p1
  Scenario: STO-012 - Storage change triggers
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Storage change triggers with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-013 @p0
  Scenario: STO-013 - Policy and data consistency
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Policy and data consistency with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-014 @p1
  Scenario: STO-014 - Large data storage
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Large data storage with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-015 @p0
  Scenario: STO-015 - Disk space exhaustion
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Disk space exhaustion with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-016 @p0
  Scenario: STO-016 - Storage permission denied
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Storage permission denied with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-017 @p0
  Scenario: STO-017 - Recover disk-backed data after restart
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Recover disk-backed data after restart with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-018 @p0
  Scenario: STO-018 - Detect corrupted persistent storage
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Detect corrupted persistent storage with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-019 @p1
  Scenario: STO-019 - Storage schema compatibility
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Storage schema compatibility with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

  @STO-020 @p1
  Scenario: STO-020 - Disk-backed storage performance
    Given an isolated store initialized with /a=1 and /b=1
    When exercise Disk-backed storage performance with reads and writes of value 2
    Then committed values are visible, aborted writes are absent and readers never see a partial transaction

