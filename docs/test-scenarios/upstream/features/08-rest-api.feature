@opa @ts_08
Feature: REST API
  Verify the documented behavior and configured acceptance contract.

  @API-001 @p0
  Scenario: API-001 - GET /v1/policies
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for GET /v1/policies
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-002 @p0
  Scenario: API-002 - GET /v1/policies/{id}
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for GET /v1/policies/{id}
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-003 @p0
  Scenario: API-003 - PUT /v1/policies/{id}
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for PUT /v1/policies/{id}
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-004 @p0
  Scenario: API-004 - DELETE /v1/policies/{id}
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for DELETE /v1/policies/{id}
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-005 @p0
  Scenario: API-005 - GET /v1/data/{path}
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for GET /v1/data/{path}
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-006 @p0
  Scenario: API-006 - POST /v1/data/{path}
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for POST /v1/data/{path}
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-007 @p0
  Scenario: API-007 - PUT /v1/data/{path}
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for PUT /v1/data/{path}
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-008 @p0
  Scenario: API-008 - PATCH /v1/data/{path}
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for PATCH /v1/data/{path}
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-009 @p0
  Scenario: API-009 - DELETE /v1/data/{path}
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for DELETE /v1/data/{path}
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-010 @p0
  Scenario: API-010 - GET/POST /v1/query
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for GET/POST /v1/query
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-011 @p0
  Scenario: API-011 - POST /v1/compile
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for POST /v1/compile
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-012 @p0
  Scenario: API-012 - GET /health
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for GET /health
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-013 @p0
  Scenario: API-013 - GET /health?bundles
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for GET /health?bundles
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-014 @p0
  Scenario: API-014 - GET /health?plugins
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for GET /health?plugins
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-015 @p1
  Scenario: API-015 - GET /v1/config
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for GET /v1/config
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-016 @p1
  Scenario: API-016 - GET /v1/status
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for GET /v1/status
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-017 @p1
  Scenario: API-017 - GET /metrics
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for GET /metrics
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-018 @p0
  Scenario: API-018 - Default decision endpoint
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for Default decision endpoint
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-019 @p0
  Scenario: API-019 - Unsupported HTTP method
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for Unsupported HTTP method
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-020 @p1
  Scenario: API-020 - Invalid content type
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for Invalid content type
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-021 @p0
  Scenario: API-021 - Malformed request body
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for Malformed request body
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-022 @p0
  Scenario: API-022 - Missing request parameters
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for Missing request parameters
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-023 @p0
  Scenario: API-023 - HTTP status code correctness
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for HTTP status code correctness
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-024 @p0
  Scenario: API-024 - Error response schema
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for Error response schema
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-025 @p1
  Scenario: API-025 - Large request body
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for Large request body
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-026 @p1
  Scenario: API-026 - Compressed request and response handling
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for Compressed request and response handling
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-027 @p1
  Scenario: API-027 - HTTP keep-alive
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for HTTP keep-alive
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-028 @p0
  Scenario: API-028 - Concurrent API requests
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for Concurrent API requests
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-029 @p1
  Scenario: API-029 - Decision ID generation
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for Decision ID generation
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-030 @p1
  Scenario: API-030 - Metrics and explanation parameters
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for Metrics and explanation parameters
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-031 @p1
  Scenario: API-031 - Client disconnect during evaluation
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for Client disconnect during evaluation
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-032 @p0
  Scenario: API-032 - Request size limits
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for Request size limits
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

  @API-033 @p1
  Scenario: API-033 - URL encoding and special characters
    Given an isolated HTTP server with a known policy and data fixture
    When send the HTTP request for URL encoding and special characters
    Then the status, content type and response body match the endpoint contract; rejected writes do not mutate state

