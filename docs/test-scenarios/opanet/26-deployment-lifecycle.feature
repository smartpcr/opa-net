@opanet @ts_26 @lifecycle @deployment
Feature: Deployment lifecycle
  OpaNet acceptance scenarios for catalog TS-26. Coverage map: docs/test-scenarios/coverage-map.md
  OpaNet deploys as NuGet packages, the opanet .NET tool and the published designer host. Server and container
  deployment depend on OpaNet.Server, which is excluded by D6, so those scenarios are scope-gated.

  @DEP-001 @p0 @PAR-DEP-01 @E2E-P9-09 @E2E-P9-10 @E2E-P8-21 @PAR-CLI-14 @PAR-CLI-17 @process @ci-only @new
  Scenario: DEP-001 - Install standalone binary
    Given OpaNet.Cli packed as 0.0.1-lifecycle.1 into a local feed whose nuget.config lists no other source
    When "dotnet tool install OpaNet.Cli --tool-path tools --configfile feed-1.config" runs
    Then the command exits 0 and "dotnet tool list --tool-path tools" shows opanet.cli 0.0.1-lifecycle.1
    And "tools/opanet version" prints "Version: 0.0.1-lifecycle.1"
    And "tools/opanet eval '1 + 1' --format json" prints result[0].expressions[0].value 2

  @DEP-002 @p0 @PAR-DEP-02 @container @ci-only @scope-gated
  Scenario: DEP-002 - Deploy container image
    Given the image opanet-server:test-a and a bundle mounted read-only at /bundles
    When the container runs "run --server --addr 0.0.0.0:8181 -b /bundles/b.tar.gz" with the port mapped to 127.0.0.1:0
    Then GET /health returns 200 within 60 s
    And POST /v1/data/x/allow returns true for {"user":"ann"} and false for {"user":"eve"}

  @DEP-003 @p0 @PAR-DEP-02 @container @ci-only @scope-gated
  Scenario: DEP-003 - Deploy non-root container
    Given the container from DEP-002 started with "--user 65532:65532"
    When "docker exec <id> id -u" runs
    Then it prints 65532 and the server still answers /health with 200

  @DEP-004 @p1 @PAR-DEP-02 @container @ci-only @scope-gated
  Scenario: DEP-004 - Deploy with read-only filesystem
    Given the container from DEP-002 started with "--read-only"
    When "docker exec <id> touch /x" runs and a decision is requested
    Then touch fails with a read-only-filesystem error
    And the decision is still returned with status 200

  @DEP-005 @p0 @PAR-DEP-03 @PAR-SRV-01 @container @ci-only @scope-gated
  Scenario: DEP-005 - Deploy as sidecar
    Given a kind cluster and a Pod with an app container and the OpaNet.Server sidecar serving the bundle from a ConfigMap
    When the app container posts {"input":{"user":"ann"}} to localhost:8181/v1/data/x/allow
    Then the response is {"result":true}
    And with {"user":"eve"} the response is {"result":false}

  @DEP-006 @p0 @PAR-SRV-01 @PAR-SRV-06 @process @ci-only @planned @scope-gated
  Scenario: DEP-006 - Deploy as independent service
    Given the published OpaNet.Server started as its own process with "--addr 127.0.0.1:0" and a policy and data file
    When the test polls GET /health and then calls GET /v1/data/x/allow?input=... and ?provenance
    Then /health is 200, the result values equal upstream's, and provenance reports the server version

  @DEP-007 @p0 @PAR-DEP-03 @PAR-SRV-01 @container @ci-only @scope-gated
  Scenario: DEP-007 - Deploy on Kubernetes
    Given a kind cluster with a 2-replica OpaNet.Server Deployment and a ClusterIP Service with readiness probes on /health
    When a Job posts {"input":{"user":"ann"}} to the Service's /v1/data/x/allow, then one replica is deleted
    Then both replicas become Ready within 120 s and the response is {"result":true}
    And 10 further requests during the replica replacement all return 200

  @DEP-008 @p1 @PAR-DEP-04 @process @ci-only @scope-gated
  Scenario: DEP-008 - Deploy as Windows service using service wrapper
    Given OpaNet.Server published on windows-latest and registered with "sc.exe create opanet-parity"
    When "sc.exe start opanet-parity" runs and the test reads the bound address from server.log
    Then the service is RUNNING within 60 s, /health is 200 and the decision equals "opanet eval" for the same input
    And "sc.exe stop opanet-parity" leaves it STOPPED within 10 s

  @DEP-009 @p1 @E2E-P9-10 @E2E-P9-02 @local-fs @ci-only @existing
  Scenario: DEP-009 - Deploy without internet access
    Given a nuget.config whose only source is ./packages
    When "dotnet tool install OpaNet.Cli --tool-path <runner temp>/tools --configfile <that nuget.config>" runs, then "opanet eval '1 + 1' --format json"
    Then install succeeds without a remote source and result[0].expressions[0].value is 2
    And no gate test touches a non-loopback address

  @DEP-010 @p0 @E2E-P5-05 @E2E-P5-12 @E2E-P4-01 @local-fs @gate @existing
  Scenario: DEP-010 - Bootstrap using local policy
    Given a policy directory and the tarball "opanet build" wrote from it in TempDirFixture
    When "opanet eval -b <dir>" and "opanet eval -b <tarball>" evaluate the same query, and an embedder calls AddModule then Build
    Then the directory and the archive give the same decision
    And the embedder's ResultSet.Allowed matches the brief's sample table

  @DEP-011 @p0 @PAR-CP-01 @loopback-http @ci-only @planned @scope-gated
  Scenario: DEP-011 - Bootstrap using remote bundle
    Given a bundle built by "opanet build" served by a loopback bundle service, and OpaNet.Server configured with services.s.url and bundles.b.resource
    When the test polls /health?bundles and then requests decisions
    Then health becomes 200, decisions match the bundle, and the log has exactly one "Bundle loaded and activated successfully" entry

  @DEP-012 @p0 @PAR-CP-04 @loopback-http @ci-only @planned @scope-gated
  Scenario: DEP-012 - Configure persistent bundle storage
    Given OpaNet.Server with "persist: true" and a persistence_directory, after the bundle has activated
    When the server stops, the bundle service stops, and the server starts again
    Then decisions are served from the persisted bundle immediately after restart

  @DEP-013 @p0 @PAR-DEP-01 @process @ci-only @new
  Scenario: DEP-013 - Upgrade OPA binary
    Given opanet 0.0.1-lifecycle.1 installed in a tool path, and 0.0.1-lifecycle.2 in a second local feed
    When "dotnet tool update OpaNet.Cli --tool-path tools --configfile feed-2.config" runs
    Then the command exits 0, "opanet version" prints "Version: 0.0.1-lifecycle.2" and "opanet eval '1 + 1'" still returns 2

  @DEP-014 @p0 @PAR-DEP-02 @container @ci-only @scope-gated
  Scenario: DEP-014 - Upgrade container image
    Given the DEP-002 container running opanet-server:test-a
    When it is replaced by opanet-server:test-b with the same mounts
    Then the same two decisions are returned and ?provenance reports test-b's version

  @DEP-015 @p0 @PAR-DEP-01 @process @ci-only @new
  Scenario: DEP-015 - Roll back OPA version
    Given opanet 0.0.1-lifecycle.2 installed in a tool path
    When "dotnet tool update OpaNet.Cli --tool-path tools --configfile feed-1.config --version 0.0.1-lifecycle.1 --allow-downgrade" runs
    Then the command exits 0 and "dotnet tool list" and "opanet version" both report 0.0.1-lifecycle.1
    And "opanet eval '1 + 1'" returns 2

  @DEP-016 @p0 @PAR-EMB-14 @PAR-CP-02 @local-fs @gate @new
  Scenario: DEP-016 - Upgrade policy independently of OPA
    Given engine A built from bundle r1 (allow if input.user == "ann") and bundle r2 (allow if input.user == "bob") in TempDirFixture
    When engine B is built from r2 while 32 evaluations of A's prepared query are running
    Then all 32 A evaluations return Allowed true for "ann"
    And B returns true for "bob", undefined for "ann", and its bundle's Manifest.Revision is "r2"
    And "opanet eval -b r2.tar.gz" prints true for "bob" without reinstalling the tool

  @DEP-017 @p0 @PAR-EMB-14 @local-fs @gate @new
  Scenario: DEP-017 - Roll back policy independently of OPA
    Given engines A (r1) and B (r2) from DEP-016
    When engine C is built again from r1.tar.gz
    Then C returns true for "ann" and undefined for "bob", the same as A
    And C's bundle Manifest.Revision is "r1"

  @DEP-018 @p0 @PAR-CP-07 @PAR-NET-01 @process @ci-only @planned @scope-gated
  Scenario: DEP-018 - Rotate configuration and secrets
    Given OpaNet.Server downloading a bundle with a bearer token read from token_path, and serving HTTPS with --tls-cert-refresh-period 100ms
    When the token file and then the certificate files are replaced
    Then the next download presents the new token, and new connections see the new certificate serial within 10 s

  @DEP-019 @p1 @PAR-DEP-02 @container @ci-only @scope-gated
  Scenario: DEP-019 - Configure CPU and memory limits
    Given the DEP-002 container started with "--memory 256m --cpus 0.5"
    When docker inspect reads the container and a decision is requested
    Then Memory is 268435456, NanoCpus is 500000000, and the decision is returned with status 200

  @DEP-020 @p1 @PAR-DEP-01 @process @ci-only @new
  Scenario: DEP-020 - Uninstall and clean up resources
    Given opanet installed in a tool path from a local feed
    When "dotnet tool uninstall OpaNet.Cli --tool-path tools" runs
    Then the command exits 0, the opanet shim and tools/.store/opanet.cli no longer exist, and running tools/opanet fails to start
