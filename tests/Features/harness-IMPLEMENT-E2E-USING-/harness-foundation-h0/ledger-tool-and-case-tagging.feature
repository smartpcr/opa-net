@story-harness:IMPLEMENT-E2E-USING- @phase-harness-foundation-h0 @stage-ledger-tool-and-case-tagging @setup-compose @e2e
Feature: harness_foundation_h0_ledger_tool_and_case_tagging
    Ledger Tool and Case Tagging, Stage 1.3 of Phase "Harness Foundation H0" (story harness:IMPLEMENT-E2E-USING-).
    The ledger verb of the acceptance CLI (`suiterun ledger apply|check|report`) owns the ledger tags of every case: one
    vote, one switch (`pending` until the case's stage closes) and, for Cover/Merge cases, one stage tag derived from the
    latest provider stage of the actions the case uses. `apply` rewrites only the `tags` spans, `check` keeps the suites
    and `tests/bdd/stages.yaml` consistent, and `report --stage <id> [--assume-closed]` is the HC-26 pre-close check.
    Gate provisioning: no docker and no service. The built OpaNet.Acceptance binding (its Ledger types and
    LedgerCommand.Run, the code behind `suiterun ledger`) and its Smartpcr.BddSuite 0.8.1 runtime are loaded from
    OpaNet.Acceptance.MsTest's own output folder in a separate AssemblyLoadContext (this project keeps their YamlDotNet
    and JsonSchema.Net ranges out of its graph). The in-process scenarios use an in-memory stage ledger with H0, H1 and
    H3 closed and H2, H4, H5 and H6 open; where the CLI verb needs files, the in-memory texts are written to a
    TempDirFixture in the OS temp dir. The repo-tree scenarios read the checked-out tests/bdd and
    docs/test-scenarios/implementation.md, read-only.
    The plan's harness totals are the reconciled ledger of source-plan table 7.1: 29/58/39/40/14/10 before the H0 split
    (ID-10), 33/58/43/47/14/10 after it and 30/54/36/42/13/8 after the Stage 2.4, 3.5, 4.4, 5.6, 6.9 and 7.4 HC-23 moves; the split remainders and
    the moves reconcile them, and the first version of that table (29/60/37/40/15/9) is proved to reconcile to the
    pre-split totals through the moves the source plan lists.

    @in-process @gate @ES-1.08
    Scenario: Rewrite preserves every other byte
        Given an in-memory suite with CRLF line ends:
            """
            # leading comment, kept
            suite: sample   # suite comment
            beforeEach:
              - action: case.begin
            tests:
              - name: sto-001-first # trailing comment
                tags: [STO-001, p0, E2E-P1-01, local-fs, gate, existing,
                  cover]   # wrapped flow sequence
                steps:
                  - given: a workspace
                    action: fixture.workspace
                  - action: engine.build
              - name: sto-002-second
                tags: [STO-002, p1, in-process, gate, existing, out, pending]
                steps:
                  - action: host.start

              # a comment between cases
              - name: sto-003-third
                tags: [STO-003, p1, in-process, gate, existing, cover, pending, stage-h3]
                steps:
                  - action: cli.run
            """
        And the in-memory stage ledger
        When "ledger apply" rewrites the suite
        Then the rewrite reports no errors
        And the output differs from the input only inside the tags span of case "sto-001-first"
        And that tags span now reads "[STO-001, p0, E2E-P1-01, local-fs, gate, existing,\r\n      cover, pending, stage-h1]"
        And the output keeps every CRLF line end and has no bare LF
        And a second "ledger apply" over the output changes nothing
        And "suiterun ledger apply" over a TempDirFixture copy of the suite writes exactly the rewritten bytes

    @in-process @gate
    Scenario Outline: Stage derivation follows the latest provider
        Given the in-memory stage ledger
        And an in-memory "<vote>" case "STO-001" gated "<gating>" whose steps use "<actions>"
        When the stage of the case is derived
        Then the derived stage is "<stage>" with no errors
        And "ledger apply" appends "pending, <stage>" to the case's tags

        Examples:
            | vote  | gating  | actions                               | stage    |
            | cover | gate    | engine.build, golden.compare, cli.run | stage-h3 |
            | cover | ci-only | engine.build, engine.eval             | stage-h5 |
            | cover | gate    | engine.build, engine.eval             | stage-h1 |
            | merge | ci-only | engine.inspect                        | stage-h5 |

    @service:repo-tree @gate @ES-1.09
    Scenario: Committed suites carry well-formed ledger tags
        Given the checked-out suites "tests/bdd/suites/*.yml" and stage ledger "tests/bdd/stages.yaml"
        When every case of every suite is parsed with its ledger tags
        Then the suites hold as many cases as the Total row of table 7.1 in "docs/test-scenarios/implementation.md"
        And each case has exactly one vote tag and exactly one switch tag, which is "active" when its stage tag names a closed stage and "pending" otherwise
        And every "cover" or "merge" case has exactly one stage tag, naming a stage of the stage ledger
        And every "defer" or "out" case has no stage tag
        And every case's stage tag is the stage derived from the actions it uses
        And "suiterun ledger check" over the checked-out repository exits 0 with no errors

    @service:repo-tree @gate @ES-1.09
    Scenario: Owed counts mirror the source-plan ledger
        Given the checked-out suites "tests/bdd/suites/*.yml" and stage ledger "tests/bdd/stages.yaml"
        When the stage tags of every case are counted
        Then each stage's "owes" in the stage ledger equals the number of cases carrying its tag
        And the harness stages H1 to H6 owe "30/54/36/42/13/8" after the split and the HC-23 moves
        And those owes equal the H1 to H6 cells of the Total row of table 7.1 in "docs/test-scenarios/implementation.md"
        And the post-split totals "33/58/43/47/14/10" reconcile to them through the HC-23 moves of table 7.1:
            | cases   | was      | now         |
            | SEC-027 | stage-h1 | stage-pg-17 |
            | CMP-014 | stage-h1 | stage-pg-06 |
            | EVA-007 | stage-h1 | stage-pg-14 |
            | BLT-016 | stage-h2 | stage-pg-04 |
            | REGO-026 | stage-h2 | stage-pg-07 |
            | REGO-023 | stage-h2 | stage-pg-14 |
            | CMP-020 | stage-h2 | stage-pg-21 |
            | BND-010 | stage-h3 | stage-pg-21 |
            | CMP-006 | stage-h3 | stage-pg-20 |
            | REGO-003 | stage-h3 | stage-pg-04 |
            | CMP-024 | stage-h3 | stage-pg-17 |
            | OBS-019 | stage-h3 | stage-pg-18 |
            | EVA-005 | stage-h3 | stage-pg-18 |
            | EVA-010 | stage-h3 | stage-pg-18 |
            | OBS-008 | stage-h4 | stage-pg-17 |
            | EVA-030 | stage-h4 | stage-pg-18 |
            | CPT-018 | stage-h4 | stage-pg-18 |
            | DEP-016 | stage-h4 | stage-pg-18 |
            | PLG-017 | stage-h4 | stage-pg-20 |
            | FUZ-019 | stage-h5 | stage-pg-18 |
            | AUTH-013 | stage-h6 | stage-pg-06 |
            | AUTH-014 | stage-h6 | stage-pg-06 |
        And the pre-split totals "29/58/39/40/14/10" reconcile to the post-split totals through the split remainders of table 7.1:
            | cases                                       | was                                                         | now         |
            | POL-006, POL-007, POL-012                   | stage-pg-25, stage-pg-25, stage-pg-25                       | stage-h1    |
            | SDK-014                                     | stage-pg-28                                                 | stage-h1    |
            | DAT-017                                     | stage-pg-25                                                 | stage-h3    |
            | OBS-019                                     | stage-pg-25                                                 | stage-h3    |
            | CMP-024                                     | stage-pg-32                                                 | stage-h3    |
            | BND-010                                     | stage-pg-29                                                 | stage-h3    |
            | POL-001, POL-002, POL-004, POL-005, POL-010 | stage-pg-25, stage-pg-25, stage-pg-25, stage-pg-25, stage-pg-25 | stage-h4 |
            | POL-011                                     | stage-pg-25                                                 | stage-h4    |
            | DEP-016                                     | stage-pg-29                                                 | stage-h4    |
            | BND-026                                     | stage-pg-29                                                 | stage-pg-21 |
            | SEC-015                                     | stage-pg-29                                                 | stage-pg-21 |
        And the first-version totals "29/60/37/40/15/9" reconcile to the pre-split totals through the moves of table 7.1:
            | cases              | was                | now      |
            | DEP-010, DEP-017   | stage-h3, stage-h6 | stage-h3 |
            | AUTH-013, AUTH-014 | stage-h2, stage-h2 | stage-h6 |
            | FUZ-005            | stage-h5           | stage-h3 |

    @in-process @gate
    Scenario: Pre-close report exempts only the stage under closure
        Given the in-memory stage ledger with "stage-h3" closed and "stage-h2, stage-h4" open
        And an in-memory "stage-h4" case "STO-001" whose steps use "host.start, cli.run, conformance.run"
        And the providers of "host.start, cli.run, conformance.run" are "stage-h4, stage-h3, stage-h2"
        And the implemented actions are OpaNetActions.Implemented plus "host.start, cli.run, conformance.run"
        When "ledger report --stage stage-h4 --assume-closed" runs over the suite and stage ledger in a TempDirFixture
        Then it exits 1 and reports exactly these violations:
            | action          | provider |
            | conformance.run | stage-h2 |
        When "ledger report --stage stage-h4" runs over the suite and stage ledger in a TempDirFixture
        Then it exits 1 and reports exactly these violations:
            | action          | provider |
            | conformance.run | stage-h2 |
            | host.start      | stage-h4 |
