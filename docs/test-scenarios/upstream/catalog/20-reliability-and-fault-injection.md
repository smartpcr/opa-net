# TS-20 — Reliability and fault injection

**BDD:** [Feature file](../features/20-reliability-and-fault-injection.feature)  
**Scenario count:** 25

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| REL-001 | P0 | Unexpected process termination |
| REL-002 | P0 | Graceful service restart |
| REL-003 | P0 | Host reboot |
| REL-004 | P0 | Bundle server unavailable |
| REL-005 | P0 | Discovery server unavailable |
| REL-006 | P0 | Decision-log server unavailable |
| REL-007 | P0 | Status server unavailable |
| REL-008 | P0 | DNS failure |
| REL-009 | P0 | Network partition |
| REL-010 | P0 | High network latency |
| REL-011 | P0 | Intermittent network failure |
| REL-012 | P0 | HTTP 429 response |
| REL-013 | P0 | HTTP 500/503 response |
| REL-014 | P0 | Management endpoint returns invalid content |
| REL-015 | P0 | Disk full |
| REL-016 | P0 | Disk permission failure |
| REL-017 | P0 | Memory pressure |
| REL-018 | P0 | CPU saturation |
| REL-019 | P0 | Invalid configuration at startup |
| REL-020 | P0 | Invalid configuration update |
| REL-021 | P0 | Certificate expiration |
| REL-022 | P0 | System clock changes |
| REL-023 | P0 | External built-in service failure |
| REL-024 | P0 | Evaluation cancellation storm |
| REL-025 | P0 | Continuous operation for seven days |

### REL-001 — Unexpected process termination
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for Unexpected process termination
- **Then:** the following holds: restart restores configured persisted state

### REL-002 — Graceful service restart
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for Graceful service restart
- **Then:** the following holds: in-flight work follows shutdown contract and restart is healthy

### REL-003 — Host reboot
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for Host reboot
- **Then:** the following holds: configured persisted bundle restores after reboot

### REL-004 — Bundle server unavailable
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for Bundle server unavailable
- **Then:** the following holds: last valid active bundle continues serving

### REL-005 — Discovery server unavailable
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for Discovery server unavailable
- **Then:** the following holds: last valid active configuration remains

### REL-006 — Decision-log server unavailable
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for Decision-log server unavailable
- **Then:** the following holds: buffer, retry or drop follows configured limits

### REL-007 — Status server unavailable
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for Status server unavailable
- **Then:** the following holds: evaluation remains available

### REL-008 — DNS failure
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for DNS failure
- **Then:** the following holds: failure is reported and DNS recovery restores connectivity

### REL-009 — Network partition
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for Network partition
- **Then:** the following holds: local decisions remain correct where no external dependency is needed

### REL-010 — High network latency
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for High network latency
- **Then:** the following holds: configured deadlines bound requests

### REL-011 — Intermittent network failure
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for Intermittent network failure
- **Then:** the following holds: successful requests resume after network recovery

### REL-012 — HTTP 429 response
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for HTTP 429 response
- **Then:** the following holds: retry behavior follows configured backoff contract

### REL-013 — HTTP 500/503 response
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for HTTP 500/503 response
- **Then:** the following holds: retry behavior follows configured backoff contract

### REL-014 — Management endpoint returns invalid content
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for Management endpoint returns invalid content
- **Then:** the following holds: invalid response does not replace valid state

### REL-015 — Disk full
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for Disk full
- **Then:** the following holds: write fails explicitly without silent corruption

### REL-016 — Disk permission failure
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for Disk permission failure
- **Then:** the following holds: permission error is reported

### REL-017 — Memory pressure
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for Memory pressure
- **Then:** the following holds: no incorrect allow decision is returned under pressure

### REL-018 — CPU saturation
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for CPU saturation
- **Then:** the following holds: latency and error rate are measured against SLO

### REL-019 — Invalid configuration at startup
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for Invalid configuration at startup
- **Then:** the following holds: startup fails with actionable diagnostic

### REL-020 — Invalid configuration update
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for Invalid configuration update
- **Then:** the following holds: invalid update does not silently replace valid configuration

### REL-021 — Certificate expiration
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for Certificate expiration
- **Then:** the following holds: expired certificate is rejected

### REL-022 — System clock changes
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for System clock changes
- **Then:** the following holds: fixed-clock policy results match time semantics

### REL-023 — External built-in service failure
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for External built-in service failure
- **Then:** the following holds: undefined or error matches strictness configuration

### REL-024 — Evaluation cancellation storm
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for Evaluation cancellation storm
- **Then:** the following holds: cancelled workers exit and resource usage returns to baseline

### REL-025 — Continuous operation for seven days
- **Given:** a healthy instance serving known decisions at a steady rate with recorded active revision
- **When:** inject the fault or lifecycle event for Continuous operation for seven days
- **Then:** the following holds: seven-day resource trend stays within declared growth budget
