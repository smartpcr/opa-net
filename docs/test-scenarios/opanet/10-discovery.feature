@opanet @ts_10 @management @discovery
Feature: Discovery
  OpaNet acceptance scenarios for catalog TS-10. Coverage map: docs/test-scenarios/coverage-map.md
  Discovery is excluded by D6. Every scenario runs against the scope-gated OpaNet.Server (PG-25, PG-29), started as
  "opanet run --server --addr 127.0.0.1:0 --log-format json" with a bootstrap config that holds only "services.s"
  and a "discovery" block, and a loopback discovery service on 127.0.0.1:0 (LoopbackHttpFixture).

  @DSC-001 @p0 @PAR-CP-06 @process @ci-only @planned
  Scenario: DSC-001 - Download discovery configuration
    Given a loopback service serving a discovery bundle whose decision enables bundle "main" and console decision logs
    When OpaNet.Server starts with only the discovery configuration
    Then the service records a GET of the discovery bundle
    And bundle "main" activates and decisions from it are decision-logged

  @DSC-002 @p0 @PAR-CP-12 @process @ci-only @scope-gated
  Scenario: DSC-002 - Discover static configuration
    Given a discovery bundle with no Rego and data.json {"config": {"bundles": {"main": {"service": "s", "resource": "/main.tar.gz"}}}}
    And the bootstrap discovery block sets decision "config"
    When OpaNet.Server starts
    Then GET /health?bundles becomes 200 within 60 s and POST /v1/data/x/allow returns {"result": true}
    And GET /v1/config shows bundles.main merged with the bootstrap services and discovery blocks

  @DSC-003 @p0 @PAR-CP-06 @process @ci-only @planned
  Scenario: DSC-003 - Generate dynamic configuration using Rego
    Given a discovery bundle whose Rego decision computes a config enabling bundle "main" and console decision logs
    When OpaNet.Server starts with only the discovery configuration
    Then the computed config is in effect: "main" activates and decisions are logged

  @DSC-004 @p0 @PAR-CP-06 @process @ci-only @planned
  Scenario: DSC-004 - Discover bundle services
    Given a discovery decision that names bundle "main" on service "s"
    When OpaNet.Server starts
    Then the bundle service receives the download of "main" and decisions match the bundle

  @DSC-005 @p1 @PAR-CP-06 @PAR-CP-13 @process @ci-only @scope-gated
  Scenario: DSC-005 - Discover decision-log services
    Given a discovery decision returning decision_logs.service "s" with min/max delay 1/2 s
    When OpaNet.Server starts and makes 3 decisions
    Then the loopback service receives decision-log uploads containing exactly those 3 decision ids within 60 s

  @DSC-006 @p1 @PAR-CP-13 @process @ci-only @scope-gated
  Scenario: DSC-006 - Discover status services
    Given a discovery decision returning status.service "s"
    When OpaNet.Server starts
    Then the loopback service receives a status report whose discovery.name is the discovery bundle's name
    And whose plugins list "decision_logs" and "status" in state "OK"

  @DSC-007 @p0 @PAR-CP-06 @process @ci-only @planned
  Scenario: DSC-007 - Update discovery configuration dynamically
    Given OpaNet.Server running with discovery revision r1 applied
    When the discovery service publishes r2 with a changed configuration
    Then r2's configuration applies without a restart

  @DSC-008 @p0 @PAR-CP-14 @process @ci-only @scope-gated
  Scenario: DSC-008 - Reject invalid configuration
    Given OpaNet.Server running with discovery revision r1 applied
    When the discovery service publishes r2 whose bundle names the unknown service "missing"
    Then the server logs upstream's error naming "missing"
    And GET /v1/config is unchanged and POST /v1/data/x/allow still returns {"result": true}

  @DSC-009 @p0 @PAR-CP-15 @process @ci-only @scope-gated
  Scenario: DSC-009 - Discovery service unavailable
    Given a discovery service that answers 503
    When OpaNet.Server starts and the service has seen 3 discovery requests
    Then the process is still running, GET /health?plugins returns 500 and each failed attempt is logged with status 503
    And POST /v1/data/x/allow returns a body with no "result"

  @DSC-010 @p1 @PAR-CP-15 @process @ci-only @scope-gated
  Scenario: DSC-010 - Recover from discovery failure
    Given OpaNet.Server whose discovery service has been answering 503
    When the service starts serving the discovery bundle
    Then without a restart "main" activates, GET /health?plugins returns 200 and the decision is {"result": true}

  @DSC-011 @p0 @PAR-CP-05 @PAR-CP-16 @process @ci-only @scope-gated
  Scenario Outline: DSC-011 - Validate discovery bundle signature
    Given discovery.signing.keyid "k1" with an RSA public key generated at test time, and revision r1 signed with it and applied
    When the discovery service serves <revision>
    Then the revision is <outcome>
    And GET /v1/config equals <config>

    Examples:
      | revision                               | outcome                                         | config    |
      | r2 with data.json changed after signing | rejected with the digest-mismatch error         | r1's      |
      | r3 signed with another key             | rejected with the signature-verification error  | r1's      |

  @DSC-012 @p0 @PAR-CP-17 @process @ci-only @scope-gated
  Scenario Outline: DSC-012 - Preserve bootstrap configuration constraints
    Given OpaNet.Server with bootstrap labels {region: us}
    When the discovery service serves <revision>
    Then the revision is <outcome>
    And labels.region in GET /v1/config is "us"

    Examples:
      | revision                               | outcome                        |
      | r1 with labels {region: eu}            | rejected with upstream's error |
      | r2 containing a "discovery" key        | rejected with upstream's error |
      | r3 with labels {team: a}               | applied; labels gain team: a   |

  @DSC-013 @p1 @PAR-CP-18 @process @ci-only @scope-gated
  Scenario: DSC-013 - Environment-specific configuration
    Given a discovery bundle whose config enables decision_logs.console only when opa.runtime().config.labels.env is "prod"
    When two servers start with labels env "prod" and env "dev"
    Then only the "prod" server writes decision-log entries and has decision_logs in GET /v1/config

  @DSC-014 @p1 @PAR-CP-18 @process @ci-only @scope-gated
  Scenario: DSC-014 - Region-specific policy selection
    Given the same discovery bundle returning bundle resource "/bundles/<region>.tar.gz", with bundles "us" (allow := true) and "eu" (allow := false)
    When servers with labels region "us" and region "eu" each serve POST /v1/data/x/allow
    Then the service log shows /bundles/us.tar.gz and /bundles/eu.tar.gz fetched by the matching server
    And the decisions are true and false respectively

  @DSC-015 @p1 @PAR-CP-04 @PAR-CP-19 @process @ci-only @scope-gated
  Scenario: DSC-015 - Restore persisted discovery bundle
    Given OpaNet.Server with discovery.persist true and a persistence_directory in the temp directory, and "main" activated by discovery
    When the server stops, the discovery service stops and the server starts again
    Then GET /v1/config shows bundles.main before any discovery download succeeds
    And a persisted discovery bundle exists under persistence_directory and the failed download is logged
