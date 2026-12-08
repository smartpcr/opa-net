@story-harness:IMPLEMENT-E2E-USING- @phase-harness-foundation-h0 @stage-acceptance-guards-and-hygiene-scanner @setup-compose @e2e
Feature: harness_foundation_h0_acceptance_guards_and_hygiene_scanner
    Acceptance Guards and Hygiene Scanner, Stage 1.5 of Phase "Harness Foundation H0" (story harness:IMPLEMENT-E2E-USING-).
    GuardRules (pure functions over in-memory documents) keeps the catalog, the handler registrations, the schema, the
    suites and stages.yaml consistent: no active case reaches a stub, belongs to an open stage or uses an action whose
    provider stage is open (HC-26), copies a missing testdata/ fixture, or is left pending in a closed stage; no suite has
    a suite-level teardown (AD-2); every *IntegrationTests class stays ci-only. AcceptanceExpected projects the expected
    test sets of one selection with ONE predicate (active plus the selection tag), and HeadSha.Resolve (D-12) stamps its
    headSha with the PR head commit, never GitHub's merge commit. HygieneScanner (OpaNet.TestFixtures,
    AD-9) keeps the real clock, unseeded randomness, DNS and fixed ports out of every test project.
    Gate provisioning: no docker and no service. The in-memory scenarios build their documents as strings. The built
    OpaNet.Acceptance.UnitTest (GuardRules, AcceptanceGuardTests) and suiterun (AcceptanceExpected) are loaded from
    OpaNet.Acceptance.UnitTest's output folder, and TestHygieneTests from OpaNet.Syntax.Tests' output folder, each in its
    own AssemblyLoadContext that shares MSTest with this process, so their real test methods run in-process with a
    recording TestContext. The repo-tree scenarios read the checked-out tests/ tree read-only (service:repo-tree); the
    scanned-set probe writes copies of three project files into a TempDirFixture in the OS temp directory.

    Background:
        Given the harness unit tests "OpaNet.Acceptance.UnitTest" built in the configuration of this test run

    @in-process @gate @ES-1.12
    Scenario: Guard rejects an active case that reaches a stub
        Given an in-memory stage ledger:
            | stage    | status | closedIn | needs    | provides                           |
            | stage-h0 | closed | pr-1     |          | core.*, wait, case.begin, case.end |
            | stage-h4 | closed | pr-4     | stage-h0 | host.start, server.start           |
        And an in-memory suite "guards" with the hooks "case.begin" and "case.end" and the cases:
            | id      | gating | switch | stage    | steps                 |
            | GRD-001 | gate   | active | stage-h4 | host.start, core.noop |
        And the implemented actions are "case.begin, case.end, host.start"
        And "server.start" is neither among them nor in the built OpaNetActions.Implemented
        And GuardRules finds no violation in the documents as written
        And case "GRD-001" also runs "server.start"
        When GuardRules evaluates the documents
        Then it reports exactly 1 violation
        And a violation names "GRD-001", "server.start" and "OpaNetActions.Implemented"

    @in-process @gate @ES-1.11 @ES-1.14
    Scenario: Guard rejects an active case of an open stage and a suite-level teardown
        Given an in-memory stage ledger:
            | stage    | status | closedIn | needs    | provides                           |
            | stage-h0 | closed | pr-1     |          | core.*, wait, case.begin, case.end |
            | stage-h1 | open   |          | stage-h0 | engine.build                       |
        And an in-memory suite "guards" with the hooks "case.begin" and "case.end" and the cases:
            | id      | gating | switch  | stage    | steps        |
            | GRD-002 | gate   | pending | stage-h1 | engine.build |
        And the implemented actions are "case.begin, case.end, engine.build"
        And GuardRules finds no violation in the documents as written
        And case "GRD-002" is switched to "active"
        And suite "guards" declares a suite-level teardown
        When GuardRules evaluates the documents
        Then a violation names "GRD-002", "stage-h1" and "not closed"
        And a violation names "guards", "teardown" and "AD-2"

    @in-process @gate @ES-1.13
    Scenario: Guard rejects an active case whose action provider is open
        Given an in-memory stage ledger:
            | stage    | status | closedIn | needs    | provides                           |
            | stage-h0 | closed | pr-1     |          | core.*, wait, case.begin, case.end |
            | stage-h1 | closed | pr-2     | stage-h0 | engine.build                       |
            | stage-h3 | open   |          | stage-h1 | cli.run                            |
            | stage-h4 | closed | pr-4     | stage-h1 | host.start                         |
        And an in-memory suite "guards" with the hooks "case.begin" and "case.end" and the cases:
            | id      | gating | switch | stage    | steps      |
            | GRD-003 | gate   | active | stage-h4 | host.start |
        And the implemented actions are "case.begin, case.end, engine.build, cli.run, host.start"
        And GuardRules finds no violation in the documents as written
        And case "GRD-003" also runs "cli.run"
        When GuardRules evaluates the documents
        Then it reports exactly 1 violation
        And a violation names "GRD-003", "cli.run", "stage-h3" and "HC-26"

    @in-process @gate @ES-1.12
    Scenario: Guard rejects an active case copying a missing fixture
        Given an in-memory stage ledger:
            | stage    | status | closedIn | needs    | provides                           |
            | stage-h0 | closed | pr-1     |          | core.*, wait, case.begin, case.end |
            | stage-h1 | closed | pr-2     | stage-h0 | fixture.copy, engine.build         |
        And an in-memory suite "guards" with the hooks "case.begin" and "case.end" and the cases:
            | id      | gating | switch | stage    | steps                                                    |
            | GRD-004 | gate   | active | stage-h1 | fixture.copy testdata/fuzz/parser/seed.txt, engine.build |
        And the implemented actions are "case.begin, case.end, fixture.copy, engine.build"
        And an in-memory file set holding only "testdata/fuzz/parser/seed.txt"
        And GuardRules finds no violation in the documents as written
        And case "GRD-004" copies "testdata/fuzz/parser/nosuch.txt" instead
        When GuardRules evaluates the documents
        Then it reports exactly 1 violation
        And a violation names "GRD-004" and "testdata/fuzz/parser/nosuch.txt"

    @in-process @gate @ES-1.13
    Scenario: Guard rejects split activation and closure
        Given an in-memory stage ledger:
            | stage    | status | closedIn | needs    | provides                           |
            | stage-h0 | closed | pr-1     |          | core.*, wait, case.begin, case.end |
            | stage-h1 | open   |          | stage-h0 | engine.build                       |
        And an in-memory suite "guards" with the hooks "case.begin" and "case.end" and the cases:
            | id      | gating | switch  | stage    | steps        |
            | GRD-005 | gate   | pending | stage-h1 | engine.build |
            | GRD-006 | gate   | pending | stage-h1 | engine.build |
        And the implemented actions are "case.begin, case.end, engine.build"
        And GuardRules finds no violation in the documents as written
        And stage "stage-h1" is closed in "pr-40"
        And case "GRD-005" is switched to "active"
        When GuardRules evaluates the documents
        Then it reports exactly 1 violation
        And a violation names "stage-h1", "pr-40", "GRD-006" and "pending"
        And GuardRules finds no violation once case "GRD-006" is switched to "active" in the same change

    @in-process @gate @ES-1.03
    Scenario: Integration test classes stay ci-only
        Given the loaded "OpaNet.Acceptance.UnitTest" assembly
        And an in-memory test class list:
            | class                   | categories |
            | FooIntegrationTests     |            |
            | BarIntegrationTests     | ci-only    |
            | CiOnlyFilterCanaryTests | ci-only    |
            | FooTests                |            |
        When the ci-only reflection rule runs over the assembly's test classes and over the in-memory list
        Then the committed assembly yields 0 findings over its test classes, among them "CiOnlyFilterCanaryTests" tagged "ci-only"
        And the in-memory list yields 1 finding, naming "FooIntegrationTests" and "ci-only"

    @in-process @gate
    Scenario: Selection projects every expected field
        Given an in-memory suite "expected" with the cases and examples rows:
            | id      | gating  | switch  | stage    | examples |
            | EXP-001 | gate    | active  | stage-h1 | 2        |
            | EXP-002 | ci-only | active  | stage-h5 | 3        |
            | EXP-003 | ci-only | pending | stage-h5 | 0        |
        And an in-memory generated-method list with one method per examples row of the active cases, carrying their tags
        When AcceptanceExpected is built for the selections "ci-only" and "gate"
        Then the selections project:
            | selection | ledgerCases | expectedCaseRows | expectedTrxTests | case    |
            | ci-only   | 1           | 3                | 3                | EXP-002 |
            | gate      | 1           | 2                | 2                | EXP-001 |
        And no selection reports a mismatch or names "EXP-003"
        And each selection serializes as "opanet-acceptance-expected/v1" with "selection", "headSha", "ledgerCases", "expectedCaseRows" and "expectedTrxTests"

    @in-process @gate
    Scenario: Expected set expands examples rows
        Given an in-memory suite "expected" with the cases and examples rows:
            | id      | gating | switch | stage    | examples |
            | EXP-010 | gate   | active | stage-h1 | 5        |
            | EXP-011 | gate   | active | stage-h1 | 0        |
        And an in-memory generated-method list with one method per examples row of the active cases, carrying their tags
        When AcceptanceExpected is built for the selections "gate"
        Then the "gate" selection has 6 expectedCaseRows and 2 ledgerCases
        And "EXP-010" has the rows 0, 1, 2, 3, 4 and "EXP-011" one row without an examples index
        And the "gate" selection has 6 expectedTrxTests and no mismatch

    @in-process @gate @D-12
    Scenario: headSha is the PR head on a pull_request run
        Given the injected environment variables:
            | name              | value        |
            | GITHUB_EVENT_NAME | pull_request |
            | GITHUB_SHA        | mmm000       |
            | GITHUB_EVENT_PATH | /e.json      |
        And an injected file reader returning for "/e.json":
            """
            {"pull_request":{"head":{"sha":"hhh111"}}}
            """
        And an injected gitHead returning "mmm000"
        When HeadSha.Resolve runs
        Then it returns "hhh111"
        And the file reader was called only for "/e.json" and gitHead was never called
        When the injected file reader returns "{}" for "/e.json" and HeadSha.Resolve runs again
        Then it throws an InvalidOperationException naming "/e.json" instead of returning "mmm000"
        And gitHead was never called

    @in-process @gate @D-12
    Scenario: headSha falls back on push and on a workstation
        Given the injected runs:
            | run         | GITHUB_EVENT_NAME | GITHUB_SHA | GITHUB_EVENT_PATH | gitHead |
            | push        | push              | ppp222     | /e.json           | ggg999  |
            | workstation |                   |            |                   | www333  |
            | neither     |                   |            |                   |         |
        When HeadSha.Resolve runs for each of them with a recording file reader and gitHead
        Then they resolve:
            | run         | headSha |
            | push        | ppp222  |
            | workstation | www333  |
            | neither     | <null>  |
        And the event file reader is never called
        And gitHead is called on "workstation" and "neither" only

    @service:repo-tree @gate @ES-1.12 @ES-1.14
    Scenario: Guards pass over the committed tree
        Given the checked-out catalog "tests/bdd/schema/actions.catalog.yaml", schema "tests/bdd/schema/suite.schema.json", suites "tests/bdd/suites/*.yml" and stage ledger "tests/bdd/stages.yaml"
        When AcceptanceGuardTests runs every test method in-process with a recording TestContext
        Then every AcceptanceGuardTests test method passes
        And the catalog, the OpaNetExtension registrations and the schema each list the same 56 actions
        And GuardRules finds no violation in the committed documents
        And the AcceptanceGuardTests log reports lint with the C# binding check clean over every suite file
        And the AcceptanceGuardTests log has a line for every stage of the stage ledger with its pending count
        And AcceptanceGuardTests attaches "acceptance-expected.json" for the "gate" selection with one expected TRX test per expected case row
        And the attached manifest's headSha is HeadSha.FromProcess() of this run, never GITHUB_SHA on a pull_request run

    @in-process @gate @ES-1.15
    Scenario: Hygiene scanner flags the real clock
        Given an in-memory test source "tests/OpaNet.Hygiene.Tests/ClockTests.cs" whose line 15 reads "DateTime.UtcNow" in a test method
        When HygieneScanner.ScanSources scans it
        Then it returns exactly 1 finding, for "tests/OpaNet.Hygiene.Tests/ClockTests.cs" line 15
        And the same source reading an injected clock instead yields no finding

    @service:repo-tree @gate @ES-1.15
    Scenario: Every test project is hygienic
        Given the checked-out "tests" sources
        And the test project "OpaNet.Syntax.Tests" built in the configuration of this test run
        When TestHygieneTests runs every test method in-process with a recording TestContext
        Then every TestHygieneTests test method passes, so HygieneScanner.Scan finds 0 findings outside the allow-list
        And HygieneScanner.Scan over a TempDirFixture copy of the project files of "OpaNet.Acceptance, OpaNet.Acceptance.MsTest, OpaNet.Acceptance.UnitTest", each with a probe source reading "DateTime.UtcNow", reports every probe
