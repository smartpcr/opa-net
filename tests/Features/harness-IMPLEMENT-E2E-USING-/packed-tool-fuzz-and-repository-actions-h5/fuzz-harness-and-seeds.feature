@story-harness:IMPLEMENT-E2E-USING- @phase-packed-tool-fuzz-and-repository-actions-h5 @stage-fuzz-harness-and-seeds @setup-compose @e2e
Feature: packed_tool_fuzz_and_repository_actions_h5_fuzz_harness_and_seeds
    Fuzz Harness and Seeds, Stage 6.3 of Phase "Packed Tool Fuzz and Repository Actions H5" (story
    harness:IMPLEMENT-E2E-USING-). fuzz.run drives an OpaNet.Fuzz IFuzzTarget through FuzzRunner from a driver-owned
    Random(seed), reached only through the product bridge (IProductHost.RunFuzz), and captures iterations, crashes,
    timeouts, findings and the SHA-256 of the executed input sequence. A seeded run reads the committed
    testdata/fuzz/<target>/seeds.txt (one JSON string literal per line) first.
    Gate provisioning: no docker and no service. The built OpaNet.Acceptance binding and its Bdd.Suite runtime are
    loaded from OpaNet.Acceptance.UnitTest's output folder and the real case.*, fixture.*, host.start and fuzz.run
    handlers run in-process; the product (OpaNet.Fuzz included) loads from that folder's product\ closure. The run's
    repository root is the checkout, read-only (service:repo-tree); a case workspace is a TempDirFixture under the OS
    temp folder, or under OPANET_E2E_FS_ROOT when set. The hostApi target fuzzes DesignerHostFactory on TestServer,
    in memory (service:designer-host). The planted-crash scenario runs FuzzRunner directly over a test-only target.
    Nothing skips.

    @gate @in-process
    Scenario: Same seed, same inputs
        Given an AcceptanceRun with case "fuzz-same-seed" begun through "case.begin"
        When "fuzz.run" runs with target "compiler", seed 11 and budget 500, twice
        Then both captures report 500 iterations and the same 64-hex-digit inputSha256
        And the "compiler" target's generated program sequence for seed 11 and 500 iterations hashes to the same SHA-256 twice, and to another for seed 12
        And "case.end" reports no leaks

    @gate @in-process
    Scenario: A planted crash is reported
        Given a test-only IFuzzTarget whose Execute throws InvalidOperationException for input "boom" and whose generator emits "boom" at iteration 3
        When FuzzRunner runs it with seed 42 and budget 10
        Then the report has 10 iterations and 1 crash
        And the only finding records iteration 3, input "boom" and exception type "System.InvalidOperationException"

    @gate @in-process
    Scenario: Unregistered target fails the step
        Given an AcceptanceRun with case "fuzz-nosuch" begun through "case.begin"
        When "fuzz.run" runs with target "nosuch" and budget 10, expecting a failure
        Then the step fails with ActionException.Failed naming "nosuch"
        And no capture was produced
        And "case.end" reports no leaks

    @gate @service-repo-tree
    Scenario: Seeded run over committed parser seeds
        Given the checked-out "testdata/fuzz/parser/seeds.txt", whose working tree is read and never written
        And an AcceptanceRun with case "fuzz-parser-seeds" begun through "case.begin"
        When "fuzz.run" runs with target "parser", seed 1 and budget 1000
        Then the capture reports iterations 1000 and crashes 0
        And the capture's inputSha256 is the sequence drawn from the committed seeds, not the generator-only sequence
        And the checkout's "testdata/fuzz" files are unchanged
        And "case.end" reports no leaks

    @gate @service-repo-tree
    Scenario: FUZ-001 seed file is where the case copies it from
        Given the checked-out "testdata/fuzz/parser/seeds.txt", whose working tree is read and never written
        And an AcceptanceRun with case "fuz-001-seeds" begun through "case.begin"
        And a TempDirFixture workspace from "fixture.workspace"
        When "fixture.copy" runs with from "testdata/fuzz/parser/seeds.txt" captured as "seeds"
        Then "seeds.path" is non-null and inside the workspace
        And the copied file has at least one line, each a valid JSON string literal
        And the checkout's "testdata/fuzz" files are unchanged
        And "case.end" reports no leaks and deletes the workspace

    @gate @service-designer-host
    Scenario: hostApi target fuzzes through the in-memory host
        Given an AcceptanceRun with case "fuzz-host-api" begun through "case.begin"
        And "host.start" ran with "mode: testServer" on an in-memory host
        When "fuzz.run" runs with target "hostApi", seed 42 and budget 50
        Then the capture reports iterations 50 and no findings
        And "case.end" reports no leaks
