@story-harness:IMPLEMENT-E2E-USING- @phase-engine-and-fixture-actions-h1 @stage-generated-run-case-identity @setup-compose @e2e
Feature: engine_and_fixture_actions_h1_generated_run_case_identity
    Generated Run Case Identity, Stage 2.5 of Phase "Engine and Fixture Actions H1" (story harness:IMPLEMENT-E2E-USING-,
    D-18, operator answer generated-run-case-identity). A third AD-14 build-time rewrite in OpaNet.Acceptance.MsTest.csproj
    turns every global::Bdd.Suite.Testing.BddSuiteRun. of the generated code into global::OpaNet.Acceptance.MsTest.ObservedSuiteRun.,
    the same run built on public API with a CaseIdentityObserver (IStepObserver) attached, so Smartpcr.BddSuite 0.8.1 gives
    every step its ActionRequest.Ref and case.begin takes its CaseKey from it (AD-5). A host that still gives no Ref fails
    case.begin with a message naming D-18.
    Gate provisioning: no docker and no service. The built OpaNet.Acceptance binding, OpaNet.Acceptance.MsTest
    (ObservedSuiteRun) and their Smartpcr.BddSuite runtime are loaded from OpaNet.Acceptance.UnitTest's own output folder in
    a separate AssemblyLoadContext (NU1608 keeps them out of this project's graph) and driven in-process with the calls the
    generated code makes; the fixture suite, trace and journal live in a TempDirFixture under the OS temp directory. The
    rewrite scenario reads the obj output that this project's build-order reference wrote for OpaNet.Acceptance.MsTest in
    this configuration and runs the committed GeneratedSuitesRewriteTests with the TRX logger. The rehearsal scenario runs
    the generated OpaNet.Acceptance.MsTest project with the stage-h1&gate filter on this runner's OS (the e2e workflow runs
    it on ubuntu-latest and windows-latest) with its own TRX and journal; failures in later steps belong to Stage 2.4. The
    stage owner's local Linux (WSL2 Ubuntu 24.04) and Windows rehearsal runs are committed as evidence (gzipped TRX with
    only machine, user and path names redacted, verbatim journal, manifest naming the commit) and checked on every runner,
    including that they ran the same tests and began the same case keys as this runner's rehearsal, so a change to the
    stage-h1 cases fails until the evidence is regenerated.

    @service:local-fs @gate
    Scenario: Each generated case gets its own key
        Given a fixture suite "generated-identity" in a TempDirFixture with one plain case "plain" and one case "outline" with the examples rows "n=1" and "n=2"
        And an ObservedSuiteRun started with the OpaNet extension, a journal and a trace file in that TempDirFixture
        When the suite is driven through the generated call sequence Open, Setup, BeforeEach, Run, AfterEach, Teardown and Stop for the tests "Plain, OutlineN1, OutlineN2"
        Then the run's observer is a "OpaNet.Acceptance.MsTest.CaseIdentityObserver" and every case passed
        And "case.begin" ran 3 times and returned the case keys "generated-identity/plain, generated-identity/outline [n=1]#0, generated-identity/outline [n=2]#1"
        And the 3 keys are distinct and each examples row has its own row number
        And when each "case.begin" returned, the journal already ended with that case's line
        And the journal holds exactly the 3 lines in run order, every case ended, and the trace file was written once at Stop

    @service:local-fs @gate
    Scenario: MsTest 3 copies equal their sources after the three rewrites
        Given the OpaNet.Acceptance.MsTest build output of this configuration, with generated "BddSuite" sources and rewritten "BddSuite.MsTest3" copies under its obj
        When the committed test class "GeneratedSuitesRewriteTests" of "OpaNet.Acceptance.UnitTest" runs with the TRX logger into a fresh results directory
        Then that run exits 0 and its TRX reports the tests "EveryMsTest3Copy_EqualsItsSourceAfterTheThreeRewrites, NoMsTest3Copy_CallsTheUpstreamSuiteRun, TheMsTest3Copies_ContainEscapedQuotes" Passed, with 0 failed and 0 not executed
        And every "BddSuite.MsTest3" copy equals its "BddSuite" source after exactly the three AD-14 rewrites, byte for byte
        And at least one source calls "global::Bdd.Suite.Testing.BddSuiteRun." and no copy does, and the run hook copy calls "global::OpaNet.Acceptance.MsTest.ObservedSuiteRun." for Start and Stop
        And at least one copy still contains a backslash-escaped double quote
        And the built "OpaNet.Acceptance.MsTest.dll" holds no member reference to "Bdd.Suite.Testing.BddSuiteRun"

    @in-process @gate
    Scenario: Missing Ref still fails loudly
        Given an AcceptanceRun whose journal is a fresh file in a TempDirFixture
        And a fake ActionRequest for "case.begin" on that run whose Ref is null
        When the "case.begin" handler runs
        Then the step fails with ActionException.Failed and a message starting "case.begin: the runtime gave this step no ActionRequest.Ref" that names "D-18" and "ObservedSuiteRun"
        And no journal line is written and the run holds no case
        And the same handler given a fake request whose Ref names case "with-ref" returns "fake/with-ref" and writes exactly one journal line

    @service:vstest-trx @gate
    Scenario: H1 rehearsal passes case.begin
        Given the generated OpaNet.Acceptance.MsTest project built in this configuration from this branch
        And the e2e workflow ".github/workflows/e2e-engine-and-fixture-actions-h1.yml" runs these scenarios on "ubuntu-latest, windows-latest"
        When the "TestCategory=stage-h1&TestCategory=gate" filter runs on this OS with the TRX logger and a fresh journal
        Then the TRX of "OpaNet.Acceptance.MsTest.dll" holds at least 1 executed test and every failure names the action it failed in
        And the TRX holds no failure whose message comes from "case.begin"
        And the journal holds one distinct case key per executed test
        And the committed rehearsal evidence under "tests/e2e/engine-and-fixture-actions-h1/evidence/generated-run-case-identity" holds a manifest, a gzipped TRX and a journal for each OS "linux, windows"
        And each OS's evidence ran the same tests and began the same case keys as this rehearsal
        And each OS's evidence TRX matches its manifest's SHA-256 and counters, was written on that OS, and holds no failure whose message comes from "case.begin"
        And each OS's evidence journal holds one distinct case key per executed test of its TRX, and both OSes began the same cases
