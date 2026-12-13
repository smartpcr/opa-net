@story-harness:IMPLEMENT-E2E-USING- @phase-harness-foundation-h0 @stage-scope-gated-case-split @setup-compose @e2e
Feature: harness_foundation_h0_scope_gated_case_split
    Scope Gated Case Split, Stage 1.4 of Phase "Harness Foundation H0" (story harness:IMPLEMENT-E2E-USING-).
    Under ID-10 the 18 Cover/Merge cases that also exercised a scope-gated product (PG-25, PG-28, PG-29, PG-32) were
    split: 17 keep their id and in-scope steps as a remainder owed by the stage their remaining actions derive (BND-026
    and SEC-015 by stage-pg-21), and each gated part became a new out case "<case>-scope-gated" whose first step is
    core.skip. WASM-013 had nothing in scope left, so it is not split and went back to the vote as one out case (the plan:
    "a remainder with nothing in scope goes back to the vote and counts drop accordingly"). The plan's provisional
    totals (709 cases, 206 owed by the harness, H1..H6 33/58/42/48/15/10) therefore land as 708 and 205
    (33/58/43/47/14/10): WASM-013 leaves H5, and BND-010 derives H3 rather than the provisional H4 once its server steps
    are gone. Stage 2.4 then moved SEC-027, CMP-014 and EVA-007 from H1 to product stages under HC-23 (table 7.1), so the
    ledger held 198 harness cases (30/54/43/47/14/10) and 133 product cases. Stage 4.4 then moved BND-010's remainder (D-23 (a))
    and CMP-006 (D-29 (b5)) from H3 to stage-pg-21 and stage-pg-20, and REGO-003, CMP-024, OBS-019, EVA-005 and EVA-010
    to stage-pg-04, stage-pg-17 and stage-pg-18, so it held 191 (30/54/36/47/14/10) and 140. Stage 5.6 then moved OBS-008 to
    stage-pg-17, PLG-017 to stage-pg-20, and EVA-030, CPT-018 and the DEP-016 remainder to stage-pg-18 out of H4, so it
    holds 186 (30/54/36/42/14/10) and 145. Stage 6.9 then moved FUZ-019 from H5 to stage-pg-18 (the 20th HC-23 move), so
    it holds 183 (30/54/36/42/13/8) and 148.
    Gate provisioning: no docker and no service. Every scenario reads the checked-out tests/bdd and
    docs/test-scenarios/implementation.md, read-only (service:repo-tree). The built OpaNet.Acceptance binding (its Ledger
    types and LedgerCommand.Run, the code behind `suiterun ledger`) is loaded from OpaNet.Acceptance.MsTest's output
    folder, and the real LedgerTests from OpaNet.Acceptance.UnitTest's output folder, each in a separate
    AssemblyLoadContext. `suiterun lint` runs as a child process from OpaNet.Acceptance.Cli's output folder, built by this
    project's build-order reference in the same configuration; its negative control lints a copy in a TempDirFixture.

    Background:
        Given the checked-out suites "tests/bdd/suites/*.yml" and stage ledger "tests/bdd/stages.yaml"
        And the 18 split case ids of ID-10, with the stage the plan provisionally gave each remainder and the stage it owes:
            | case     | suite                   | provisional | remainder   |
            | POL-006  | 06-policy-management    | stage-h1    | stage-h1    |
            | POL-007  | 06-policy-management    | stage-h1    | stage-h1    |
            | POL-012  | 06-policy-management    | stage-h1    | stage-h1    |
            | SDK-014  | 14-go-sdk               | stage-h1    | stage-h1    |
            | DAT-017  | 07-data-management      | stage-h3    | stage-h3    |
            | OBS-019  | 24-observability        | stage-h3    | stage-h3    |
            | CMP-024  | 03-compiler             | stage-h3    | stage-h3    |
            | BND-010  | 09-bundle-management    | stage-h4    | stage-h3    |
            | POL-001  | 06-policy-management    | stage-h4    | stage-h4    |
            | POL-002  | 06-policy-management    | stage-h4    | stage-h4    |
            | POL-004  | 06-policy-management    | stage-h4    | stage-h4    |
            | POL-005  | 06-policy-management    | stage-h4    | stage-h4    |
            | POL-010  | 06-policy-management    | stage-h4    | stage-h4    |
            | POL-011  | 06-policy-management    | stage-h4    | stage-h4    |
            | DEP-016  | 26-deployment-lifecycle | stage-h4    | stage-h4    |
            | WASM-013 | 15-webassembly          | stage-h5    | none        |
            | BND-026  | 09-bundle-management    | stage-pg-21 | stage-pg-21 |
            | SEC-015  | 18-security             | stage-pg-21 | stage-pg-21 |

    @service:repo-tree @gate @ES-1.10
    Scenario: No split remainder reaches an out-of-scope action
        When each split case id's remainder is found in its suite
        Then every split case id with a remainder stage has exactly one remainder: its case in its suite without the "-scope-gated" name suffix
        And no remainder's own steps or suite hooks use a "server.*", "container.*" or "load.run" action, which only cases owing no stage still use
        And no remainder carries the "scope-gated" coverage tag
        And each remainder keeps a "cover" or "merge" vote, the switch "active" once its stage closes and "pending" before, and exactly one stage tag, the remainder stage of its id
        And each remainder's stage tag is the stage LedgerRules derives from its remaining actions, with no errors
        And "WASM-013" has no remainder: its only case is "out", tagged "scope-gated", with no stage tag and a first step "core.skip"
        And LedgerTests "SplitRemainders_UseNoOutOfScopeActionAndOweTheirStage" passes over the checked-out tree

    @service:repo-tree @gate @ES-1.10
    Scenario: Every gated part is a separate out case
        When the cases created by the split are found by their "-scope-gated" name suffix
        Then there is exactly one per split case id with a remainder stage, in the suite of that id, directly after its remainder
        And each has vote "out", no stage tag, the switch "pending" and the "scope-gated" coverage tag
        And each one's first step is "core.skip" with a message citing "ID-10", and every other step is a "core.*" action
        And LedgerRules derives no stage for any of them, so no stage owes them
        And LedgerTests "SplitOutCases_AreOutUnstagedPendingAndSkipFirst" passes over the checked-out tree

    @service:repo-tree @gate @ES-1.10
    Scenario: Ledger totals after the split match stages.yaml
        When "suiterun ledger check" runs over the checked-out repository and the stage tags are counted
        Then the ledger check exits 0 with no errors
        And each stage's "owes" in the stage ledger equals the number of cases carrying its tag
        And the harness stages' "owes" sum to 183, which equals the number of cases carrying a harness stage tag
        And the harness owes "30/54/36/42/13/8" are the pre-split owes "29/58/39/40/14/10" plus the remainder stages of the split ids, less the HC-23 moves "SEC-027, CMP-014, EVA-007" out of "stage-h1", "BLT-016, REGO-026, REGO-023, CMP-020" out of "stage-h2", "BND-010, CMP-006, REGO-003, CMP-024, OBS-019, EVA-005, EVA-010" out of "stage-h3", "OBS-008, EVA-030, CPT-018, DEP-016, PLG-017" out of "stage-h4", "FUZ-019" out of "stage-h5" and "AUTH-013, AUTH-014" out of "stage-h6"
        And the plan's provisional owes "33/58/42/48/15/10" are the pre-split owes plus the provisional stages of the split ids, 206 in all
        And the 183 owed are the provisional 206 less the split ids without a remainder, "WASM-013", which no stage owes, and less the HC-23 moves
        And the suites hold 708 cases, with 148 owed by product stages, 72 "defer" and 305 "out", the Total row of table 7.1 in "docs/test-scenarios/implementation.md"
        And "stage-pg-25, stage-pg-28, stage-pg-29, stage-pg-32" stay in the stage ledger with "owes" 0 and no cases
        And "stage-pg-21" lists "BND-026, SEC-015" among its cases
        And LedgerTests "SplitLedgerTotals_MatchStagesYaml" passes over the checked-out tree

    @service:repo-tree @gate @ES-1.24
    Scenario: Lint stays clean after the split
        Given "suiterun" built from "OpaNet.Acceptance.Cli" in the configuration of this test run
        When "suiterun lint --path suites/*.yml --schema-root schema --binding-check --binding csharp --strict" runs in "tests/bdd"
        Then it exits 0 and reports 0 errors and 0 warnings
        And it reports "Lint clean: 30 suite file(s), 0 finding(s)."
        And the same lint over a TempDirFixture copy whose "-scope-gated" case of "SEC-015" calls "no.such.action" instead of "core.skip" exits 2 with one "E104" error naming it
