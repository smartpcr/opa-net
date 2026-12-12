@opanet @ts_18 @nonfunctional @security
Feature: Security
  OpaNet acceptance scenarios for catalog TS-18. Coverage map: docs/test-scenarios/coverage-map.md
  In scope: engine limits, CLI file handling, bundle archives and signatures, the loopback designer host.
  Server authentication, TLS and authorization are scope-gated (D6, PG-25/PG-26).

  @SEC-001 @p0 @PAR-NET-04 @process @ci-only @planned
  Scenario: SEC-001 - Bearer token authentication
    Given the published OpaNet.Server started with "--authentication=token --authorization=basic" on 127.0.0.1:0
    And a system.authz policy that allows exactly one bearer token "t-allowed"
    When a client calls GET /v1/data with "Authorization: Bearer t-allowed"
    Then the response status is 200 and the authz input matches v1/schemas/authorizationPolicy.json

  @SEC-002 @p0 @PAR-NET-04 @process @ci-only @planned
  Scenario: SEC-002 - Reject invalid bearer token
    Given the server of SEC-001
    When a client calls GET /v1/data with "Authorization: Bearer t-other"
    Then the response status is 401 and the body has no "result" field

  @SEC-003 @p0 @PAR-NET-04 @PAR-NET-03 @process @ci-only @planned
  Scenario: SEC-003 - Reject missing credentials
    Given the server of SEC-001, and a second server started with "--authentication=tls" and a test-time CA
    When a client calls GET /v1/data with no Authorization header, and another connects to the TLS server without a client certificate
    Then the token server answers 401
    And the TLS connection fails the handshake with no HTTP status

  @SEC-004 @p0 @PAR-NET-11 @process @ci-only @scope-gated
  Scenario: SEC-004 - TLS server authentication
    Given the server started over HTTPS with a certificate for IP SAN 127.0.0.1 signed by test-time CA "A" (valid 2000-01-01 to 2999-12-31)
    When a client trusting "A" and a client trusting no extra CA call GET /v1/data/x/allow, and a plain http:// client calls the same port
    Then the trusting client gets 200 and sees issuer "A" and SAN 127.0.0.1
    And the other client fails with RemoteCertificateChainErrors
    And the plain HTTP call receives no 200

  @SEC-005 @p0 @PAR-NET-03 @process @ci-only @planned
  Scenario: SEC-005 - Mutual TLS authentication
    Given the server started with "--authentication=tls --authorization=basic --tls-ca-cert-file ca.pem"
    And a system.authz policy allowing "CN=my-client"
    When clients call /v1/data with the "my-client" certificate, the "other" certificate, and no certificate
    Then the responses are 200, 401, and a transport error respectively

  @SEC-006 @p0 @PAR-NET-11 @process @ci-only @scope-gated
  Scenario: SEC-006 - Reject expired certificate
    Given the mTLS server of SEC-005
    And a client certificate "my-client-expired" signed by the trusted CA and valid only from 2000-01-01 to 2001-01-01
    When the client calls GET /v1/data/x/allow with that certificate
    Then the TLS handshake fails with no HTTP status
    And the server logs one handshake error and writes no access-log line for /v1/data

  @SEC-007 @p0 @PAR-NET-11 @process @ci-only @scope-gated
  Scenario: SEC-007 - Reject untrusted certificate
    Given the mTLS server of SEC-005
    And a client certificate "my-client-foreign" signed by a second test-time CA "B" that the server does not trust
    When the client calls GET /v1/data/x/allow with that certificate
    Then the TLS handshake fails with no HTTP status
    And no decision is evaluated for the request

  @SEC-008 @p0 @PAR-NET-01 @process @ci-only @planned
  Scenario: SEC-008 - Certificate rotation
    Given the server started with "--tls-cert-refresh-period 100ms" and certificate files with serial 1
    When the files are replaced with serial 2, then with an empty file, then with serial 1 again
    Then new connections see serial 2 within 10 seconds (polled)
    And the empty file keeps serial 2 in use
    And the original serial 1 returns

  @SEC-009 @p0 @PAR-SEC-02 @designer-host @gate @new
  Scenario: SEC-009 - REST API authorization
    Given the designer host with default configuration and workspace "{ws}" holding "authz.rego" = "package authz\n" with etag "E1"
    When GET /healthz is sent with "Host: evil.example"
    And PUT, DELETE of "authz.rego", POST /api/v1/eval and a /lsp upgrade are sent with "Origin: http://evil.example"
    Then the foreign Host gets 400
    And each foreign-Origin request gets 403 with code "opanet_foreign_origin" and no LSP session opens
    And "authz.rego" on disk still holds "package authz\n" with etag "E1"
    And the same PUT with the host's own Origin, and with no Origin, returns 200

  @SEC-010 @p0 @PAR-NET-12 @process @ci-only @scope-gated
  Scenario: SEC-010 - Prevent unauthorized policy modification
    Given the token-authenticated server with a system.authz policy where "reader-t" may only GET /v1/data/**
    And policy "x" = "package x\nallow := true"
    When "reader-t" sends PUT /v1/policies/x with "package x\nallow := false" and DELETE /v1/policies/x
    Then both return 401 with code "unauthorized" and message "request rejected by administrative policy"
    And "admin-t" still reads policy "x" with its original text and data.x.allow = true

  @SEC-011 @p0 @PAR-NET-12 @process @ci-only @scope-gated
  Scenario: SEC-011 - Prevent unauthorized data modification
    Given the server of SEC-010 with data.cfg = {"mode": "strict"}
    When "reader-t" sends PUT /v1/data/cfg {"mode": "open"} and a PATCH of /v1/data/cfg
    Then both return 401 with code "unauthorized"
    And "admin-t" reads data.cfg = {"mode": "strict"}

  @SEC-012 @p0 @PAR-NET-12 @process @ci-only @scope-gated
  Scenario: SEC-012 - Prevent unauthorized policy inspection
    Given the server of SEC-010
    When "reader-t" sends GET /v1/policies and GET /v1/policies/x
    Then both return 401 and the bodies contain no policy source text
    And "reader-t" GET /v1/data/x/allow returns 200 with {"result": true}

  @SEC-013 @p0 @PAR-CP-07 @process @ci-only @planned
  Scenario: SEC-013 - Management service authentication
    Given a loopback bundle service that checks credentials, a loopback OAuth2 token endpoint and loopback fakes of the AWS, GCP and Azure metadata endpoints
    When the server downloads the bundle with bearer token, OAuth2 client credentials, OAuth2 JWT bearer, client TLS, s3_signing, gcp_metadata and azure_managed_identity in turn
    Then each download succeeds with the credential presented as upstream does
    And the client log masks the Authorization header

  @SEC-014 @p0 @PAR-SEC-03 @loopback-http @gate @new
  Scenario: SEC-014 - Outbound service TLS validation
    Given LoopbackHttpFixture serving HTTPS on 127.0.0.1:0 with a certificate signed by a test-time CA, and AddNetBuiltins() with the real SocketsHttpHandler
    When http.send({"method": "get", "url": "https://127.0.0.1:<port>/ok", "raise_error": false}) is evaluated without TLS options
    Then the result has status_code 0 and error.code "eval_http_send_network_error", and the fixture records no request
    When the same call adds "tls_ca_cert": <CA PEM>
    Then the result has status_code 200 and body {"ok": true}
    And "tls_insecure_skip_verify": true also gives status_code 200
    And GET /mtls succeeds only when tls_client_cert and tls_client_key are given

  @SEC-015 @p0 @PAR-BND-01 @PAR-BND-03 @PAR-CP-05 @local-fs @gate @planned
  Scenario: SEC-015 - Bundle integrity verification
    Given a bundle directory signed with "opanet sign bundle/ --signing-key priv.pem --signing-alg RS256 --bundle"
    When "opanet build -b bundle/ --verification-key pub.pem -o b.tar.gz" runs, then one byte of a .rego file is changed and the build runs again
    Then the first build verifies and "opanet eval -b b.tar.gz --verification-key pub.pem 'data.x.allow'" decides
    And the second fails with OPA's digest-mismatch error and prints no decision

  @SEC-016 @p0 @PAR-BI-09 @in-process @gate @planned
  Scenario: SEC-016 - JWT expiration validation
    Given an engine built with AddCryptoBuiltins() and EvalOptions.Now = 2026-01-01T00:00:00Z
    And an HS256 token signed at test time with "exp" = 2025-12-31T23:59:59Z
    When io.jwt.decode_verify(<token>, {"secret": "<key>"}) is evaluated
    Then the result is [false, {}, {}]

  @SEC-017 @p0 @PAR-BI-09 @in-process @gate @planned
  Scenario: SEC-017 - JWT issuer and audience validation
    Given AddCryptoBuiltins() and the vendored "jwtdecodeverify" corpus directory
    When its cases with "iss" and "aud" constraints run through the conformance runner
    Then every case passes: a mismatched "iss" or a missing "aud" gives [false, {}, {}]

  @SEC-018 @p0 @PAR-BI-09 @in-process @gate @planned
  Scenario: SEC-018 - JWT invalid signature rejection
    Given AddCryptoBuiltins() and the vendored "jwt*" corpus directories
    When the io.jwt.verify_* and io.jwt.decode_verify cases that use a wrong key run
    Then each verify call returns false and each decode_verify call returns [false, {}, {}]
    And an io.jwt.encode_sign token verifies with io.jwt.verify_<alg> for HS, RS, PS, ES and EdDSA

  @SEC-019 @p0 @PAR-OBS-07 @process @ci-only @planned
  Scenario: SEC-019 - Sensitive data masking
    Given the server with a remote decision-log service and a system.log.mask policy removing "/input/password" and upserting "/input/ssn"
    When 10 decisions are made
    Then the uploaded events have no "input.password", a replaced "input.ssn", and list them under "erased" and "masked"

  @SEC-020 @p0 @PAR-SEC-04 @in-process @golden @gate @new
  Scenario: SEC-020 - Restrict outbound HTTP destinations
    Given AddNetBuiltins() with a recording stub handler and capabilities with allow_net ["allowed.test"]
    And EvalOptions.StrictBuiltinErrors = true
    When http.send to "http://allowed.test/x" and to "http://blocked.test/x" are evaluated
    Then the first returns status_code 200
    And the second fails with eval_builtin_error "http.send: unallowed host: blocked.test"
    And the stub handler recorded only the request to "allowed.test"
    And with allow_net [] both calls fail, and without allow_net both reach the handler

  @SEC-021 @p0 @E2E-P3-02 @E2E-P7-09 @in-process @gate @existing
  Scenario: SEC-021 - Restrict unavailable built-ins
    Given the default supported capabilities, which do not include "crypto.sha256" in this release
    When the rule h := crypto.sha256("x") is compiled through RegoEngineBuilder
    Then a rego_type_error with upstream's undefined-function message is raised, not a RegoConfigurationException
    And POST /api/v1/eval with a module calling crypto.sha256 returns 422 with errors[0].code "rego_type_error"

  @SEC-022 @p0 @PAR-BND-12 @local-fs @gate @new
  Scenario Outline: SEC-022 - Archive path traversal prevention
    Given a hand-written "evil.tar.gz" holding "/.manifest", "/policy.rego" and the entry "<entry>"
    When "opanet eval -b evil.tar.gz 'data.p.allow'" runs
    Then the exit code is 1 and stderr is "error: opanet_invalid_bundle: bundle file path '<entry>' is not a relative path inside the bundle"
    And no file named "escape.rego" exists under the fixture's parent directory

    Examples:
      | entry               |
      | ../escape.rego      |
      | a/../../escape.rego |
      | ..\\escape.rego     |
      | C:/escape.rego      |
      | policy.rego:ads     |

  @SEC-023 @p0 @PAR-SEC-05 @in-process @gate @new
  Scenario Outline: SEC-023 - Untrusted input cannot change policy semantics
    Given the policy "allow if input.user.role == \"admin\"" with "default allow := false" and data {"admins": ["alice"]}
    When data.authz.allow is evaluated with input <input>
    Then the result is false and the compile meter recorded no measurement
    And data.authz.admins is ["alice"]

    Examples:
      | input                                                             |
      | {"user": {"role": "user\" }\\nallow if { true"}}                  |
      | {"user": {"role": "user"}, "data": {"admins": ["mallory"]}}       |
      | {"user": {"role": ["admin"]}}                                     |
      | {"user": {"role": "ADMIN"}}                                       |
      | {"user": {"role": "admin\\u0000"}}                                |

  @SEC-024 @p0 @PAR-SEC-06 @E2E-P4-11 @E2E-P2-08 @E2E-P4-12 @E2E-P7-07 @E2E-P7-09 @E2E-P7-10 @designer-host @gate @new
  Scenario: SEC-024 - Request resource exhaustion protection
    Given the designer host with a FakeTimeProvider
    When POST /api/v1/eval is sent with a body nested 256 levels deep, then 257 levels deep
    Then the first returns 200 and the second returns 400 "opanet_invalid_request"
    When the CPU-bound query count([1 | some i in numbers.range(1, 10000); some j in numbers.range(1, 10000)]) is posted with timeoutMs 100 and fake time advances 100 ms
    Then the response is 408 "eval_cancel_error" within 10 seconds of wall time
    And GET /healthz returns 200 while the evaluation runs
    And "opanet eval -i" on an input nested 513 levels deep exits 1 with stderr starting "error: "

  @SEC-025 @p0 @PAR-SRV-11 @PAR-CP-09 @process @ci-only @planned
  Scenario: SEC-025 - Configuration secret redaction
    Given the server started with a config file holding a bearer token for service "s" via "${TOKEN}" substitution
    When GET /v1/config is requested
    Then the response omits the token value and reflects the merged configuration

  @SEC-026 @p0 @PAR-CP-07 @process @ci-only @planned
  Scenario: SEC-026 - Management credential rotation
    Given the server downloading from a loopback bundle service with "token_path" pointing at a token file
    When the token file is rewritten with a new token and the next download runs
    Then the service receives the new token and the download succeeds

  @SEC-027 @p0 @PAR-SEC-07 @E2E-P4-01 @E2E-P4-05 @in-process @gate @new
  Scenario: SEC-027 - Default-deny enforcement integration
    Given prepared queries for data.app.allow over modules where allow is: true; "default allow := false"; a never-matching rule; "true" (a string); 1; a set; and two complete definitions "allow = true if input.a" and "allow = false if input.b"
    And a sample guard that returns ResultSet.Allowed and returns false on any RegoEvalException
    When each is evaluated with input {"a": true, "b": true}
    Then ResultSet.Allowed is true only for "allow := true"
    And it is false for false, undefined (IsUndefined = true), "true", 1 and the set
    And the two-definition module throws RegoEvalException with code "eval_conflict_error" and the guard returns false
    And a blocking test builtin with EvalOptions.Timeout = 100 ms on a fake TimeProvider throws "eval_cancel_error" and the guard returns false
    And the query data.app.r[x] over r := {"a": true, "b": true} has two results and ResultSet.Allowed is false

  @SEC-028 @p0 @PAR-SEC-08 @E2E-P7-12 @designer-host @gate @new
  Scenario: SEC-028 - Tenant data isolation in hosting architecture
    Given engines A and B built from "package t\nsecret := data.tenant.secret" with secrets "sa" and "sb"
    And designer workspaces "{wsA}" holding t.rego and "{wsB}" holding u.rego with "secret := \"sb\""
    When 128 parallel evaluations alternate A and B, half of A's using "with data.tenant.secret as \"x\""
    Then plain A calls return "sa", with-calls return "x" and B calls return "sb"
    And POST /api/v1/eval with workspaceId "{wsA}" and query data.u.secret returns 200 with results []
    And workspaceId "../{wsB}" returns 400 "opanet_invalid_path"

  @SEC-029 @p1 @PAR-SEC-09 @local-fs @ci-only @new
  Scenario: SEC-029 - Dependency vulnerability scanning
    Given the CI job "dependency-audit" after "dotnet restore OpaNet.sln" and "npm ci" in web/designer
    When "dotnet list OpaNet.sln package --vulnerable --include-transitive --format json" and "npm audit --omit=dev --audit-level=high" run
    Then the job fails on any High or Critical advisory and names the package, version and advisory URL
    And the reports are uploaded as artifact "vulnerability-report"
    And WorkflowGuardTests on the gate asserts the audit step exists and is not continue-on-error

  @SEC-030 @p1 @na
  Scenario: SEC-030 - Container image security scanning
    Given the behavior is not applicable to OpaNet: it ships NuGet packages and a dotnet tool, no container image; the Dockerfiles under tests/e2e are unpublished test fixtures (package scanning is SEC-029)
