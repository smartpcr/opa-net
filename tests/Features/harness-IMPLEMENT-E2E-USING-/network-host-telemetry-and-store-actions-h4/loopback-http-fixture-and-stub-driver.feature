@story-harness:IMPLEMENT-E2E-USING- @phase-network-host-telemetry-and-store-actions-h4 @stage-loopback-http-fixture-and-stub-driver @setup-compose @e2e
Feature: network_host_telemetry_and_store_actions_h4_loopback_http_fixture_and_stub_driver
    Loopback HTTP Fixture and Stub Driver, Stage 5.1 of Phase "Network Host Telemetry and Store Actions H4" (story
    harness:IMPLEMENT-E2E-USING-). httpstub.start starts a LoopbackHttpFixture, an in-process Kestrel bound to
    127.0.0.1:0 whose OS-assigned port is read back into the captured url; httpstub.requests returns the journal in
    arrival order; the stub is registered on the case's ResourceStack, so case.end stops it and releases its port
    (HC-8, HC-11). LoopbackHttpFixture.cs is the only test source the hygiene scanner lets bind a socket (socket-bind).
    Gate provisioning: no docker and no service. The built OpaNet.Acceptance binding and its Smartpcr.BddSuite runtime
    are loaded from OpaNet.Acceptance.UnitTest's output folder and the real case.* and httpstub.* handlers run
    in-process; the stub is the fixture itself, on 127.0.0.1:0 inside the test process. TestHygieneTests is loaded from
    OpaNet.Syntax.Tests' output folder and scans the checkout read-only. Nothing skips.

    @service-loopback-http @gate @ES-5.03
    Scenario: Stub binds only loopback on an OS-assigned port
        Given an AcceptanceRun with case "stub-loopback" begun through "case.begin"
        And an "httpstub.start" step with the one route "GET /v1/x" and no port anywhere in its parameters
        When "httpstub.start" runs
        Then the captured url is "http" on host "127.0.0.1" with a non-zero port
        And that port is the one the OS assigned to the stub's LoopbackHttpFixture
        And the only TCP listener on that port is bound to "127.0.0.1"
        And an "httpstub.start" step that configures "port" fails naming the unknown parameter "port"
        And "case.end" reports no leaks

    @service-loopback-http @gate @ES-5.03
    Scenario: Requests are journaled
        Given an AcceptanceRun with case "stub-journal" begun through "case.begin"
        And a stub started by "httpstub.start" with the route "GET /v1/x" answering json '{"a":1}'
        When an HttpClient sends two "GET" requests to "/v1/x" with header "X-Call" set to "1" and then "2"
        And "httpstub.requests" runs
        Then each request was answered 200 with body '{"a":1}'
        And the capture has count 2 and returns both requests in order with method "GET", path "/v1/x" and header "X-Call" "1" then "2"
        And each journaled request carries the stub's authority as its "Host" header and is marked matched
        And "httpstub.requests" with path "/v1/x" returns the same 2 requests and with path "/v1/y" returns none
        And "case.end" reports no leaks

    @service-loopback-http @gate @ES-5.03
    Scenario: Port is released at case end
        Given an AcceptanceRun with case "stub-release" begun through "case.begin"
        And a stub started by "httpstub.start" with the route "GET /v1/x" answering json '{"a":1}'
        And a new TCP connection to its port is accepted
        When "case.end" runs
        Then the "case.end" capture reports disposed 1 and leaks empty
        And the stub's LoopbackHttpFixture is disposed
        And a new TCP connection to its port is refused
        And no TCP listener remains on that port
        And the run holds no live case

    @service-repo-tree @gate @ES-5.04
    Scenario: Socket binding is allowed only in the fixture
        Given the checked-out test sources that HygieneScanner reads, including "tests/OpaNet.TestFixtures/LoopbackHttpFixture.cs" and "tests/bdd/bindings/dotnet/OpaNet.Acceptance/Drivers/HttpStubDriver.cs"
        When TestHygieneTests runs every test method in-process from the built "OpaNet.Syntax.Tests"
        Then every TestHygieneTests test method passes, including "SocketBinding_IsAllowListedOnlyInTheLoopbackHttpFixture"
        And the committed allow-list's only "socket-bind" entry is "tests/OpaNet.TestFixtures/LoopbackHttpFixture.cs"
        And a strict HygieneScanner.Scan of the checkout finds "socket-bind" only in "tests/OpaNet.TestFixtures/LoopbackHttpFixture.cs"
        And the probe source below is a "socket-bind" finding the allow-list excuses only at "tests/OpaNet.TestFixtures/LoopbackHttpFixture.cs"
            """
            var listener = new TcpListener(IPAddress.Loopback, 0);
            """
