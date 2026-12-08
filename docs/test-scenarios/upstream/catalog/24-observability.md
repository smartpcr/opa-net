# TS-24 — Observability

**BDD:** [Feature file](../features/24-observability.feature)  
**Scenario count:** 22

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| OBS-001 | P1 | Structured JSON logging |
| OBS-002 | P1 | Log severity filtering |
| OBS-003 | P1 | Prometheus metrics endpoint |
| OBS-004 | P1 | HTTP request counter |
| OBS-005 | P1 | HTTP request latency histogram |
| OBS-006 | P1 | Go runtime metrics |
| OBS-007 | P1 | Process CPU and memory metrics |
| OBS-008 | P1 | Policy evaluation timing |
| OBS-009 | P1 | Policy compilation timing |
| OBS-010 | P1 | Bundle download and activation metrics |
| OBS-011 | P1 | Decision-log delivery metrics |
| OBS-012 | P1 | Decision-log dropped-event metrics |
| OBS-013 | P1 | OpenTelemetry trace export |
| OBS-014 | P1 | Incoming trace-context propagation |
| OBS-015 | P1 | Outgoing HTTP trace propagation |
| OBS-016 | P1 | Correlate traces with decision ID |
| OBS-017 | P1 | OTLP collector unavailable |
| OBS-018 | P1 | Trace sampling configuration |
| OBS-019 | P1 | Query explanation output |
| OBS-020 | P1 | Evaluation profiling |
| OBS-021 | P1 | Metric cardinality under load |
| OBS-022 | P1 | Telemetry resource consumption |

### OBS-001 — Structured JSON logging
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise Structured JSON logging with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-002 — Log severity filtering
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise Log severity filtering with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-003 — Prometheus metrics endpoint
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise Prometheus metrics endpoint with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-004 — HTTP request counter
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise HTTP request counter with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-005 — HTTP request latency histogram
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise HTTP request latency histogram with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-006 — Go runtime metrics
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise Go runtime metrics with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-007 — Process CPU and memory metrics
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise Process CPU and memory metrics with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-008 — Policy evaluation timing
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise Policy evaluation timing with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-009 — Policy compilation timing
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise Policy compilation timing with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-010 — Bundle download and activation metrics
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise Bundle download and activation metrics with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-011 — Decision-log delivery metrics
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise Decision-log delivery metrics with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-012 — Decision-log dropped-event metrics
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise Decision-log dropped-event metrics with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-013 — OpenTelemetry trace export
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise OpenTelemetry trace export with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-014 — Incoming trace-context propagation
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise Incoming trace-context propagation with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-015 — Outgoing HTTP trace propagation
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise Outgoing HTTP trace propagation with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-016 — Correlate traces with decision ID
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise Correlate traces with decision ID with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-017 — OTLP collector unavailable
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise OTLP collector unavailable with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-018 — Trace sampling configuration
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise Trace sampling configuration with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-019 — Query explanation output
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise Query explanation output with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-020 — Evaluation profiling
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise Evaluation profiling with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-021 — Metric cardinality under load
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise Metric cardinality under load with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields

### OBS-022 — Telemetry resource consumption
- **Given:** an OPA instance with a recording telemetry collector and a known decision ID
- **When:** exercise Telemetry resource consumption with a controlled request or management event
- **Then:** captured telemetry matches the event and configured labels without exposing masked fields
