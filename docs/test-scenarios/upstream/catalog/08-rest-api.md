# TS-08 — REST API

**BDD:** [Feature file](../features/08-rest-api.feature)  
**Scenario count:** 33

These are proposed acceptance tests, not a claim of existing upstream coverage. Pin the OPA version before implementation.

| ID | Priority | Scenario |
|---|---|---|
| API-001 | P0 | GET /v1/policies |
| API-002 | P0 | GET /v1/policies/{id} |
| API-003 | P0 | PUT /v1/policies/{id} |
| API-004 | P0 | DELETE /v1/policies/{id} |
| API-005 | P0 | GET /v1/data/{path} |
| API-006 | P0 | POST /v1/data/{path} |
| API-007 | P0 | PUT /v1/data/{path} |
| API-008 | P0 | PATCH /v1/data/{path} |
| API-009 | P0 | DELETE /v1/data/{path} |
| API-010 | P0 | GET/POST /v1/query |
| API-011 | P0 | POST /v1/compile |
| API-012 | P0 | GET /health |
| API-013 | P0 | GET /health?bundles |
| API-014 | P0 | GET /health?plugins |
| API-015 | P1 | GET /v1/config |
| API-016 | P1 | GET /v1/status |
| API-017 | P1 | GET /metrics |
| API-018 | P0 | Default decision endpoint |
| API-019 | P0 | Unsupported HTTP method |
| API-020 | P1 | Invalid content type |
| API-021 | P0 | Malformed request body |
| API-022 | P0 | Missing request parameters |
| API-023 | P0 | HTTP status code correctness |
| API-024 | P0 | Error response schema |
| API-025 | P1 | Large request body |
| API-026 | P1 | Compressed request and response handling |
| API-027 | P1 | HTTP keep-alive |
| API-028 | P0 | Concurrent API requests |
| API-029 | P1 | Decision ID generation |
| API-030 | P1 | Metrics and explanation parameters |
| API-031 | P1 | Client disconnect during evaluation |
| API-032 | P0 | Request size limits |
| API-033 | P1 | URL encoding and special characters |

### API-001 — GET /v1/policies
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for GET /v1/policies
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-002 — GET /v1/policies/{id}
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for GET /v1/policies/{id}
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-003 — PUT /v1/policies/{id}
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for PUT /v1/policies/{id}
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-004 — DELETE /v1/policies/{id}
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for DELETE /v1/policies/{id}
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-005 — GET /v1/data/{path}
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for GET /v1/data/{path}
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-006 — POST /v1/data/{path}
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for POST /v1/data/{path}
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-007 — PUT /v1/data/{path}
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for PUT /v1/data/{path}
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-008 — PATCH /v1/data/{path}
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for PATCH /v1/data/{path}
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-009 — DELETE /v1/data/{path}
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for DELETE /v1/data/{path}
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-010 — GET/POST /v1/query
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for GET/POST /v1/query
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-011 — POST /v1/compile
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for POST /v1/compile
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-012 — GET /health
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for GET /health
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-013 — GET /health?bundles
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for GET /health?bundles
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-014 — GET /health?plugins
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for GET /health?plugins
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-015 — GET /v1/config
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for GET /v1/config
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-016 — GET /v1/status
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for GET /v1/status
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-017 — GET /metrics
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for GET /metrics
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-018 — Default decision endpoint
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for Default decision endpoint
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-019 — Unsupported HTTP method
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for Unsupported HTTP method
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-020 — Invalid content type
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for Invalid content type
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-021 — Malformed request body
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for Malformed request body
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-022 — Missing request parameters
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for Missing request parameters
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-023 — HTTP status code correctness
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for HTTP status code correctness
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-024 — Error response schema
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for Error response schema
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-025 — Large request body
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for Large request body
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-026 — Compressed request and response handling
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for Compressed request and response handling
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-027 — HTTP keep-alive
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for HTTP keep-alive
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-028 — Concurrent API requests
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for Concurrent API requests
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-029 — Decision ID generation
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for Decision ID generation
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-030 — Metrics and explanation parameters
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for Metrics and explanation parameters
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-031 — Client disconnect during evaluation
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for Client disconnect during evaluation
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-032 — Request size limits
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for Request size limits
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state

### API-033 — URL encoding and special characters
- **Given:** an isolated HTTP server with a known policy and data fixture
- **When:** send the HTTP request for URL encoding and special characters
- **Then:** the status, content type and response body match the endpoint contract; rejected writes do not mutate state
