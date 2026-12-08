@opanet @ts_13 @management @storage
Feature: Storage and transactions
  OpaNet acceptance scenarios for catalog TS-13. Coverage map: docs/test-scenarios/coverage-map.md
  OpaNet's store is InMemoryStore (OpaNet.Runtime): an immutable value tree, lock-free snapshot reads, one writer
  at a time, atomic commit of a new root. The facade loads data once per engine build and never writes.
  Triggers, policy storage and the disk store belong to the excluded server (D6) and are scope-gated.

  @STO-001 @p0 @E2E-P1-14 @in-process @gate @existing
  Scenario: STO-001 - In-memory storage initialization
    Given a new InMemoryStore initialized with {"a": 1, "b": 1}
    When a read transaction reads /a and /b
    Then it reads 1 and 1
    And after a write transaction commits /a = 2, a new read transaction reads 2

  @STO-002 @p0 @PAR-STO-01 @process @ci-only @planned @scope-gated
  Scenario: STO-002 - Disk-backed storage initialization
    Given OpaNet.Server started with storage.disk.directory=<temp>/store, auto_create=true and partitions /users/*
    When data is written under /users and read back
    Then the store directory exists and the reads return the written values

  @STO-003 @p0 @E2E-P1-14 @in-process @gate @existing
  Scenario: STO-003 - Read transaction
    Given an open read transaction on InMemoryStore that has read /a = 1
    When a write transaction commits /a = 2
    Then the open read transaction still reads 1

  @STO-004 @p0 @E2E-P1-14 @in-process @gate @existing
  Scenario: STO-004 - Write transaction
    Given an InMemoryStore with /a = 1
    When a write transaction writes /a = 2 and commits
    Then a new read transaction reads 2

  @STO-005 @p0 @E2E-P1-14 @in-process @gate @existing
  Scenario: STO-005 - Commit transaction
    Given a write transaction that has written /a = 2 on a store holding /a = 1
    When Commit is called
    Then the write is published atomically and a new read transaction reads 2

  @STO-006 @p0 @PAR-STO-03 @in-process @gate @new
  Scenario: STO-006 - Abort transaction
    Given an InMemoryStore initialized with {"a": 1, "b": 1}
    When a write transaction writes /a = 2 and /b = 2 and is disposed without Commit
    Then a new read transaction reads a = 1 and b = 1
    And BeginWrite(TimeSpan.Zero) succeeds at once because the aborted writer released the lock

  @STO-007 @p0 @PAR-STO-03 @in-process @gate @new
  Scenario: STO-007 - Atomic multi-document update
    Given an InMemoryStore initialized with {"a": 1, "b": 1} and 8 reader threads reading /a and /b in one transaction, 10,000 times each
    When a write transaction writes /a = 2 and /b = 2 and commits during the reads
    Then every reader observation is (1, 1) or (2, 2), never mixed
    And a read after the commit sees (2, 2)

  @STO-008 @p0 @PAR-STO-04 @in-process @gate @new
  Scenario: STO-008 - Concurrent readers
    Given an InMemoryStore with {"counter": 0} and one write transaction held open by the test
    When 32 reader tasks each open a read transaction and read /counter
    Then all 32 reads complete before the test commits the write transaction
    And every value a reader sees is never lower than its previous one

  @STO-009 @p0 @PAR-STO-04 @in-process @gate @new
  Scenario: STO-009 - Concurrent writers
    Given an InMemoryStore with {"counter": 0}
    When 32 writer tasks each increment /counter 100 times through BeginWriteAsync, read, Write and Commit
    Then the final /counter is 3200 and no task throws

  @STO-010 @p0 @E2E-P1-14 @in-process @gate @existing
  Scenario: STO-010 - Reader/writer isolation
    Given an open read transaction on InMemoryStore that has read /a = 1
    When a write transaction commits /a = 2
    Then the open read transaction still reads 1
    And a new read transaction reads 2

  @STO-011 @p0 @PAR-STO-05 @in-process @gate @new
  Scenario: STO-011 - Transaction cancellation
    Given an InMemoryStore whose write lock is held by an open write transaction W
    When another caller calls BeginWrite(TimeSpan.Zero) and then BeginWriteAsync with a token that is cancelled
    Then the first throws TimeoutException naming the store write lock
    And the second faults with OperationCanceledException without starting a transaction
    And after W commits exactly one new write transaction can begin

  @STO-012 @p1 @PAR-STO-06 @in-process @gate @scope-gated
  Scenario: STO-012 - Storage change triggers
    Given the writable OpaNet.Server store (PG-25) with {"a": 1, "b": 1} and a registered trigger callback
    When one transaction writes /a = 2 and /b = 2 and commits, and another writes /a = 3 and aborts
    Then the callback ran once, after the commit, with an event listing /a and /b
    And no event was raised for the aborted transaction

  @STO-013 @p0 @PAR-STO-07 @loopback-http @process @ci-only @scope-gated
  Scenario: STO-013 - Policy and data consistency
    Given OpaNet.Server serving bundle revision r1 whose policy and data both name "r1"
    When revision r2 (policy and data both "r2") activates while 8 workers request data.x.rev
    Then every decision is {"policy": "r1", "data": "r1"} or {"policy": "r2", "data": "r2"}, never a mix

  @STO-014 @p1 @PAR-STO-08 @in-process @gate @new
  Scenario: STO-014 - Large data storage
    Given an InMemoryStore with 200,000 users under /users and an open read transaction R1
    When a write transaction sets /users/u42/role = "admin" and commits, and read transaction R2 opens
    Then R1 sees no role for u42 and R2 sees "admin"
    And /users/u1 is the same object instance in R1 and R2 (unchanged data is shared, not copied)

  @STO-015 @p0 @PAR-STO-09 @container @ci-only @scope-gated
  Scenario: STO-015 - Disk space exhaustion
    Given OpaNet.Server in a container with its disk store on a 1 MiB tmpfs
    When the test PUTs 64 KiB documents until a write fails
    Then the failing PUT returns 500 with upstream's storage error
    And every earlier committed document still reads back unchanged and no partial document is visible

  @STO-016 @p0 @PAR-STO-09 @container @ci-only @scope-gated
  Scenario: STO-016 - Storage permission denied
    Given a disk store directory owned by root with mode 0500 and OpaNet.Server running as a non-root user
    When the server starts
    Then it exits with a non-zero code before listening
    And its log names the directory and "permission denied"

  @STO-017 @p0 @PAR-STO-01 @process @ci-only @planned @scope-gated
  Scenario: STO-017 - Recover disk-backed data after restart
    Given OpaNet.Server with a disk store holding data written under /users
    When the server is stopped and restarted on the same directory
    Then every document reads back unchanged

  @STO-018 @p0 @PAR-STO-10 @process @ci-only @scope-gated
  Scenario: STO-018 - Detect corrupted persistent storage
    Given a copy of a disk store directory with one value file truncated
    When OpaNet.Server starts on it
    Then startup fails with a corruption error naming the directory, and the server never serves an empty store

  @STO-019 @p1 @PAR-STO-10 @process @ci-only @scope-gated
  Scenario: STO-019 - Storage schema compatibility
    Given a disk store directory whose format-version marker names an unsupported version, and another whose partition list changed
    When OpaNet.Server starts on each
    Then the first fails with upstream's unsupported-version error
    And the second migrates the partitions and all 100 documents read back unchanged

  @STO-020 @p1 @PAR-PERF-04 @process @off-gate @scope-gated
  Scenario: STO-020 - Disk-backed storage performance
    Given BenchmarkDotNet benchmarks for the disk store and InMemoryStore over the same 10,000 documents
    When they are run manually in Release
    Then read, write and commit times are reported as an artifact without any threshold
    And each benchmark's smoke test on the gate checks the read-back value
