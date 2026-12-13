@story-harness:IMPLEMENT-E2E-USING- @phase-harness-foundation-h0 @stage-process-rules-and-h0-closure @setup-compose @e2e
Feature: harness_foundation_h0_process_rules_and_h0_closure
    Process Rules and H0 Closure, Stage 1.7 of Phase "Harness Foundation H0" (story harness:IMPLEMENT-E2E-USING-).
    The stage switch-on rule (HD-10) is written into .github/PULL_REQUEST_TEMPLATE.md and CLAUDE.md, and
    ProcessTextGuardTests (in AcceptanceGuardTests) fails when either file stops stating any of its clauses
    (GuardRules.ProcessTextFiles, GuardRules.SwitchOnRuleClauses, GuardRules.SwitchOnRuleStated). The H0 closing
    candidate sets stage-h0 to status closed with closedIn pr-<number> in tests/bdd/stages.yaml, the guard keeps closedIn
    consistent with the status (GuardRules.ClosedInMatchesStatus), and the gate stays green with no case activated.
    Since the H1 closing candidate (Stage 2.4) the gate also runs the 30 active stage-h1 cases (34 generated tests), and since the
    H2 closing candidate (Stage 3.5) the 54 active stage-h2 cases too (84 cases, 88 generated tests), and since the
    Gate provisioning: no docker and no service. The process-text scenarios read the checked-out files read-only
    (service:repo-tree) and run the built ProcessTextGuardTests and GuardRules, loaded from OpaNet.Acceptance.UnitTest's
    own output folder in a separate AssemblyLoadContext; the deleted-paragraph copies stay in memory. The closedIn
    scenarios evaluate the committed guard documents of AcceptanceGuardTests with an in-memory stages.yaml variant. The
    closure scenario runs the built suiterun ledger check over the checkout, then the real `dotnet test --no-build` of
    both acceptance projects (no command-line filter, as the gate runs them) with the TRX logger and
    OPANET_ACCEPTANCE_JOURNAL in a TempDirFixture, then scripts/verify-acceptance-run.ps1 over that folder
    (service:vstest-trx). The e2e workflow runs it on all four legs (ubuntu-latest and windows-latest, Debug and Release);
    each leg runs the configuration it built.

    @service:repo-tree @gate @ES-1.22
    Scenario: Process text is guarded
        Given the checked-out process-text files ".github/PULL_REQUEST_TEMPLATE.md, CLAUDE.md"
        And they are exactly "GuardRules.ProcessTextFiles" of the built "OpaNet.Acceptance.UnitTest"
        And "GuardRules.SwitchOnRuleClauses" holds the clauses of the stage-pg-NN switch-on rule:
            | clause                                                                                                            |
            | PR completing PG-NN is a single closing candidate                                                                 |
            | flips every stage-pg-NN case to active                                                                            |
            | suiterun ledger apply --activate stage-pg-NN --closed-in pr-<number>                                              |
            | implements any stub those cases reach                                                                             |
            | closes stage-pg-NN in tests/bdd/stages.yaml in the same PR                                                        |
            | merges only with the gate (and acceptance-process when a ci-only case is activated) green on the PR's head commit |
            | The same rule applies to the harness switch-on stages                                                             |
        When "AcceptanceGuardTests.ProcessTextGuardTests_ThePrTemplateAndClaudeMd_StateTheStagePgSwitchOnRule" runs in-process
        Then the guard test passes
        And "GuardRules.SwitchOnRuleStated" finds every clause in each checked-out process-text file

    @in-process @gate @ES-1.22
    Scenario Outline: The switch-on rule cannot silently disappear from <file>
        Given an in-memory copy of the checked-out "<file>" with the paragraph stating "single closing candidate" deleted
        When "GuardRules.SwitchOnRuleStated" checks the in-memory copy as "<file>"
        Then it reports a missing clause, every message starting with "<file>: the stage-pg-NN switch-on rule (HD-10) is missing"
        And the messages name the clauses "PR completing PG-NN is a single closing candidate, flips every stage-pg-NN case to active, closes stage-pg-NN in tests/bdd/stages.yaml in the same PR"
        When "GuardRules.SwitchOnRuleStated" checks the unedited checked-out "<file>"
        Then it reports no missing clause

        Examples:
            | file                             |
            | .github/PULL_REQUEST_TEMPLATE.md |
            | CLAUDE.md                        |

    # stage-h7 is used since the H6 closing candidate (Stage 7.4; stage-h6 from Stage 6.9, stage-h5 from Stage 5.6, stage-h4 from Stage 4.4, stage-h3 from Stage 3.5, stage-h2 from Stage 2.4): reopening a closed
    # stage in memory also breaks HC-26 for its active cases and the needs on it, so the closedIn rule is exercised on an
    # open stage that no closed stage needs.
    @in-process @gate @ES-1.23
    Scenario: closedIn must match closure
        Given the committed guard documents that AcceptanceGuardTests evaluates, in which GuardRules finds no violation
        And an in-memory copy of the committed stages.yaml where "stage-h7" is "open" but closedIn is "pr-12"
        When GuardRules evaluates the committed guard documents with the in-memory stages.yaml
        Then it reports exactly 1 violation
        And the violation reads "stages.yaml: stage-h7 is open but closedIn is 'pr-12'; only a closed stage has one"
        When the in-memory stages.yaml sets "stage-h7" to "open" with closedIn "null"
        And GuardRules evaluates the committed guard documents with the in-memory stages.yaml
        Then it reports no violation

    @in-process @gate @ES-1.23
    Scenario Outline: A closed stage-h0 needs a well-formed closedIn
        Given the committed guard documents that AcceptanceGuardTests evaluates, in which GuardRules finds no violation
        And an in-memory copy of the committed stages.yaml where "stage-h0" is "closed" but closedIn is "<closedIn>"
        When GuardRules evaluates the committed guard documents with the in-memory stages.yaml
        Then it reports exactly 1 violation
        And the violation reads "<violation>"

        Examples:
            | closedIn | violation                                                              |
            | null     | stages.yaml: stage-h0 is closed but closedIn 'null' is not pr-<number> |
            | pr12     | stages.yaml: stage-h0 is closed but closedIn 'pr12' is not pr-<number> |
            | pr-      | stages.yaml: stage-h0 is closed but closedIn 'pr-' is not pr-<number>  |

    @service:vstest-trx @gate @ES-1.23
    Scenario: H0 closes with the gate green
        Given the checked-out "tests/bdd/stages.yaml" has "stage-h0" at status "closed" with a closedIn matching "^pr-[0-9]+$" and owes 0
        And the cases under "tests/bdd/suites" carrying the "active" tag are exactly the 183 cases of the closed stages in "tests/bdd/stages.yaml"
        And the built "suiterun ledger check" over the checkout exits 0
        When the gate's dotnet test runs "OpaNet.Acceptance.MsTest, OpaNet.Acceptance.UnitTest" with the TRX logger into a fresh results directory, with OPANET_ACCEPTANCE_JOURNAL set to "acceptance-executed.jsonl" there
        And "scripts/verify-acceptance-run.ps1" verifies the results directory
        Then every gate dotnet test run exited 0 and its TRX reports 0 failed
        And the "OpaNet.Acceptance.MsTest.dll" TRX reports 221 executed and 0 not-executed
        And the "OpaNet.Acceptance.UnitTest.dll" TRX reports these "OpaNet.Acceptance.UnitTest.AcceptanceGuardTests" tests Passed:
            | test                                                                       |
            | ProcessTextGuardTests_ThePrTemplateAndClaudeMd_StateTheStagePgSwitchOnRule |
            | EveryGuardRule_HoldsOverTheCommittedTree                                   |
        And the verifier exits 0 with no violation
        And the verifier prints "ledgerCases": 181 with empty "missing", "unexpected", "duplicates" and "failed"
        And the verifier reports 221 journal lines and 221 TRX results
