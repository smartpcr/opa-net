# TS-13 — Storage and transactions

**BDD:** [Feature file](../features/13-storage-and-transactions.feature)  
**Scenario count:** 20

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| STO-001 | P0 | In-memory storage initialization |
| STO-002 | P0 | Disk-backed storage initialization |
| STO-003 | P0 | Read transaction |
| STO-004 | P0 | Write transaction |
| STO-005 | P0 | Commit transaction |
| STO-006 | P0 | Abort transaction |
| STO-007 | P0 | Atomic multi-document update |
| STO-008 | P0 | Concurrent readers |
| STO-009 | P0 | Concurrent writers |
| STO-010 | P0 | Reader/writer isolation |
| STO-011 | P0 | Transaction cancellation |
| STO-012 | P1 | Storage change triggers |
| STO-013 | P0 | Policy and data consistency |
| STO-014 | P1 | Large data storage |
| STO-015 | P0 | Disk space exhaustion |
| STO-016 | P0 | Storage permission denied |
| STO-017 | P0 | Recover disk-backed data after restart |
| STO-018 | P0 | Detect corrupted persistent storage |
| STO-019 | P1 | Storage schema compatibility |
| STO-020 | P1 | Disk-backed storage performance |

### STO-001 — In-memory storage initialization
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise In-memory storage initialization with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-002 — Disk-backed storage initialization
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Disk-backed storage initialization with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-003 — Read transaction
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Read transaction with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-004 — Write transaction
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Write transaction with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-005 — Commit transaction
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Commit transaction with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-006 — Abort transaction
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Abort transaction with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-007 — Atomic multi-document update
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Atomic multi-document update with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-008 — Concurrent readers
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Concurrent readers with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-009 — Concurrent writers
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Concurrent writers with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-010 — Reader/writer isolation
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Reader/writer isolation with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-011 — Transaction cancellation
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Transaction cancellation with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-012 — Storage change triggers
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Storage change triggers with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-013 — Policy and data consistency
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Policy and data consistency with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-014 — Large data storage
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Large data storage with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-015 — Disk space exhaustion
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Disk space exhaustion with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-016 — Storage permission denied
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Storage permission denied with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-017 — Recover disk-backed data after restart
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Recover disk-backed data after restart with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-018 — Detect corrupted persistent storage
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Detect corrupted persistent storage with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-019 — Storage schema compatibility
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Storage schema compatibility with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction

### STO-020 — Disk-backed storage performance
- **Given:** an isolated store initialized with /a=1 and /b=1
- **When:** exercise Disk-backed storage performance with reads and writes of value 2
- **Then:** committed values are visible, aborted writes are absent and readers never see a partial transaction
