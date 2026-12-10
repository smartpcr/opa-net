---
title: "implement e2e using yaml suite"
storyId: "harness:IMPLEMENT-E2E-USING-"
---

Livedoc for story `harness:IMPLEMENT-E2E-USING-` (21 points). Operator prompt: "follow docs\test-scenarios\implementation.md".
Source plan: `docs/test-scenarios/implementation.md` (outcomes IO-*, decisions ID-*, deliverables HD-*, stages H0-H7,
checks AC-*). Binding refinements: `architecture.md` (AD-1 to AD-13, Test & Environment Contract section 9) and
`tech-spec.md` (S-1 to S-13, HC-1 to HC-26, split remainders section 3.3). Scope is operator-pinned (`story-scope` as
amended by `split-case-ownership`): harness stages H0-H6 plus HD-10 and HD-12, with the 190 harness ledger cases plus
the 16 provisional in-scope split remainders (206 owed: H1 33, H2 58, H3 42, H4 48, H5 15, H6 10, before the HC-23 moves of D-17 (d)) active and passing.
Product stages (PG-*), H7 and the Out cases are not in this plan. Phase N maps to source-plan stage H(N-1); Phase 8
is the story close-out. Every switch-on stage works in two halves. First, the stage's cases are rehearsed while they
stay `pending`, with the command-line filter `TestCategory=stage-hN&TestCategory=gate` (Stage 1.1); binding fixes found
there merge as ordinary PRs that leave every case `pending`. Second, one closing-candidate PR carries, together, every
`pending` to `active` flip for the stage, `tests/bdd/stages.yaml` `status: closed` with `closedIn: pr-<number>` (the
number is settled per D-14), and the AC-08 evidence record; the source-plan 5.1 closing rule runs on that candidate's
`headSha` (the PR head commit, D-12), and its `gateRuns[]` and `gateDurations[]` (HC-25) go into the record after the
PR's CI and before merge (D-13). No PR activates a case of a stage that it does not also close (guarded in
Stage 1.5). Proof labels follow architecture 9.1/9.2: `service:repo-tree` = files read from the `actions/checkout`
working tree; `service:vstest-trx` = the gate's own TRX and journal; `service:local-fs` = `TempDirFixture`.

# Prerequisites and Decisions

This section is not a phase. It lists everything the stages need that this repository does not provide, and every
choice a stage depends on, each with its settled answer. Implementation agents cannot ask the operator questions; if
a stage finds something missing here, it reports a plan gap and the plan is revised before work resumes. No Open Question remains. The
operator answered `generated-run-case-identity` (D-18, G-8) with "A: Add a third build-time rewrite redirecting BddSuiteRun to a binding-owned ObservedSuiteRun", and answered `closedin-pr-number` (D-14, G-7); Stage 1.10 has merged, and Stage 1.7's PR
#103 reopens and recloses H0 (D-15). The Stage 2.3 plan gaps are settled by D-16 to D-18 (G-8). Stage 2.3's second
report (operator steering 1 to 5, 2026-12-09) names no new gap: every item has an owner, and the only change is a step
that merges `main` into its branch (G-9). The Stage 2.4 report (operator steering 1 to 4, 2026-12-09) is settled by
D-19 and amendments to D-14 and D-17, with no operator step (G-10). Its second report (operator steering 1 to 7,
2026-12-09: the `StepReader` runtime keys) is settled by D-20 and a corrected Stage 2.4 step, with no operator step
(G-11). The Stage 4.1 report (operator steering 1 to 6, 2026-12-09: no command reads the environment) is settled by
D-21, a corrected Stage 4.1 scenario and one added Stage 4.2 step, with no operator step (G-12).

**Stage owner.** In every entry below, "stage owner" means the implementation agent of the workstream that carries
the stage (for a switch-on stage, the agent whose branch becomes the closing-candidate PR). The stage owner does every
off-gate step on its own workstation. The forge orchestrator, under operator supervision, creates and merges PRs, and
fills in the evidence fields that exist only once the PR's CI has run or the PR has merged (D-13). The PR creator
also makes every change an open closing PR needs: the `closedIn` correction and any reviewed `budgetOverrun` note
(D-14, operator answer `closedin-pr-number`). The operator is needed only for the escalations named in D-11.

**External prerequisites**

| Id | Prerequisite | Settled answer: who provides it, and when | Needed by |
| --- | --- | --- | --- |
| P-1 | `Smartpcr.BddSuite` and `Smartpcr.BddSuite.Testing` 0.8.1 on nuget.org (A-1) | Public nuget.org packages, restored through the existing `NuGet.config`. Already restored and merged in Stage 1.1 (PR #80). If nuget.org drops them, the operator mirrors them to the GitHub Packages feed in `NuGet.config` (A-1). | Stage 1.1 and every later build |
| P-2 | Suite Authoring extension `Build-Schema.ps1` at release 0.8.1, used to regenerate `suite.schema.json`/`.md` | Upstream `smartpcr/bdd-code-extension` tag `v0.8.1`, public. Already used and merged in Stage 1.2 (PR #82). No later stage regenerates the schema. | Stage 1.2 |
| P-3 | MSTest 3.6.4, plus the `BddSuiteMsTest3Compatibility` rewrite | MSTest 3.6.4 is already pinned in `Directory.Packages.props`. The rewrite target is in the repository (AD-14, merged with Stage 1.1). | All stages |
| P-4 | GitHub-hosted `ubuntu-latest` and `windows-latest` runners with the .NET 10 SDK (`global.json`), PowerShell 7.4+, Pester and Node/npm | Provided by GitHub Actions through the existing `build.yml` (`build-and-test` matrix, `npm ci && npm test` in `web/designer`, `Invoke-Pester`). Nothing to reserve. | Every closing rule |
| P-5 | `opa` 1.23.0 binary for off-gate work | **Stage owner downloads it** from the official release: `https://github.com/open-policy-agent/opa/releases/download/v1.23.0/opa_windows_amd64.exe` or `.../opa_linux_amd64_static`. Both URLs and the `.sha256` asset were confirmed reachable on 2026-12-08 (windows asset 65,259,008 bytes; linux static asset 64,806,307 bytes). The stage owner checks the binary against the published `.sha256` and passes it through `-Opa <path>` or `PATH`. It is never committed and never a gate dependency; `regen-goldens.ps1` and `fuzz-differential.ps1` refuse any other version. | Stage 3.4 (golden regeneration), Stage 6.9 (FUZ-019 off-gate run) |
| P-6 | OPA source at tag `v1.23.0`, used for `compilecases`/`scheduler` vendoring | `scripts/vendor-opa.ps1` shallow-clones `https://github.com/open-policy-agent/opa.git` at `-Tag v1.23.0` and checks `-Commit 7c0ba9d` itself. The stage owner needs only network access to github.com. | Stage 3.4 |
| P-7 | `./packages` (packed tool) and `artifacts/designer-host` (published host) for `ci-only` and `off-gate` cases | Built from the same commit inside the `acceptance-process` job, which Stage 6.8 adds. For the manual off-gate run, the stage owner builds them locally with `dotnet pack`/`dotnet publish` from the candidate `headSha` (Stage 6.9). They are never committed and never needed by the plain gate (HC-9; enforced by the Stage 1.1 filters). | Stages 5.4, 6.2, 6.8, 6.9 |
| P-8 | `acceptance-process` CI job | Stage 6.8 adds it to `build.yml` in this repository. **No branch-protection change.** Merge gating comes from the evidence record: `acceptanceProcessRun` must name a green run on the candidate `headSha`, and the reviewer checks it. | Stages 6.8, 6.9, 8.1 |
| P-9 | Credentials, secrets, labs, external services | **None.** Every case runs in-process, on loopback, or in `TempDirFixture` (architecture 9). The story does not touch `OPANET_PUBLISH_ENABLED` or any `dotnet nuget push`, needs no lab lease, and uses no cluster or container. The Phase 7 integration fixtures are files compiled in-process. | -- |
| P-10 | GitHub CLI access for evidence | The existing `gh` login for `smartpcr/opa-net` of the party that creates and merges PRs (the forge orchestrator, under operator supervision), used by `scripts/finalize-closing-pr.ps1` to read PR and run metadata, download the gate artifacts, edit the PR body and post the `mergeCommit`/`mainGateRun` comment (D-13). The stage owner's `gh` login is used only for read-only lookups. | Stage 1.9; every switch-on stage |

**Settled decisions**

| Id | Decision | Settled answer and source | Applied in |
| --- | --- | --- | --- |
| D-1 | Story boundary | Operator-pinned `story-scope` (architecture 7): harness stages H0 to H6 plus HD-10 and HD-12. PG-*, H7 and Out cases are excluded. | Whole plan |
| D-2 | Ownership of the 18 scope-gated split cases | Operator answer `split-case-ownership` (tech-spec 11): the split happens in H0 and the story owes the in-scope remainders. 190 + 16 = 206; BND-026 and SEC-015 go to `stage-pg-21`. | Stage 1.4; switch-on stages |
| D-3 | MSTest version | Operator-pinned `mstest-version`: 3.6.4. No `VersionOverride`, no suite-level `teardown` (AD-2, HC-3). | Stage 1.1, Stage 1.5 guard |
| D-4 | Generator output incompatible with MSTest 3.6.4 | Operator answer `mstest3-generator-blocker` (2026-12-08 UTC, AD-14): a build-time rewrite of exactly two constructs. The removal trigger is an upstream 0.8.x release that emits MSTest 3-compatible code. | Stage 1.1 (applied) |
| D-5 | Who runs `off-gate` cases | Operator-pinned `off-gate-runner` (AD-8): the stage owner runs them manually and attaches the TRX. There is no scheduled job. | Stage 6.9 |
| D-6 | Acceptance run-time ceiling | Operator answer `gate-time-budget` (HC-25): a soft budget of 10 minutes per leg. Every evidence record records the actual time; an overrun needs a reviewed note and remedy before close. It is not a gate failure. | Every switch-on stage |
| D-7 | Where the evidence record lives | Its final home is the PR description, with the post-merge fields added as a PR comment (architecture 3.6). It is never a committed repository file. The forge flow creates the PR only after the evaluator passes the branch, so the evidence goes through two steps (G-4). (1) **Before the PR exists:** the stage owner writes everything this plan says goes "into the PR description" to `.forge/pr-description.md` in the stage worktree. This covers the pre-merge evidence-record fields and Stage 1.8's one-time dry-run output. The evaluator checks the evidence there. (2) **After the PR is created:** that file becomes the PR body, either by pasting `.forge/pr-description.md` into it or with `gh pr edit <n> --body-file .forge/pr-description.md`. This step belongs to whoever creates the PR, which is the forge orchestrator under operator supervision (the same party that merges, see "Stage owner"); it is not a stage step and not a new operator commitment. Reviewers and Stage 8.1 read the PR body. Status: operator steering 2 (2026-12-08) records this handoff as `DONE`. | Every switch-on stage; Stage 1.8 |
| D-8 | When split-remainder counts become final | The tech-spec 3.3 table is provisional until the H0 closing candidate (Stage 1.7) merges. After that, the owed set is frozen (S-4) and changes only through HC-23 moves recorded in `movedCases[]`. | Stages 1.4, 1.7, 8.1 |
| D-9 | Product stages emptied by the split | `stage-pg-25`, `stage-pg-28`, `stage-pg-29` and `stage-pg-32` stay in `tests/bdd/stages.yaml` with `owes: 0`, `cases: []` and a comment citing ID-10. They are not deleted, for two reasons: source plan 7.2 still names these product deliverables, and a later product PR may add cases to them. `owes: 0` matching a tag count of 0 is valid for `LedgerTests` and `GuardRules`. | Stage 1.4 |
| D-10 | Fallbacks for a probe result | Each probe-dependent choice has a settled fallback in its own step. The project filter on either OS falls back to `.runsettings` (Stage 1.1, R-3). `ActionRequest.State` falls back to `AcceptanceRun.Current` (Stage 1.2, A-2). BND-010 moves to H5 if it keeps `ci-only` (Stage 1.4). Each result goes into the H0 evidence record. | Stages 1.1, 1.2, 1.4 |
| D-11 | Operator escalations that remain possible | Two pre-agreed triggers, neither of which is an open question now: (a) cumulative HC-23 moves above 10% of the owed total (Stage 8.1); (b) a generator change not covered by AD-14 (R-2). Anything else a stage finds goes back as a plan gap. | Stages 1.1, 8.1 |
| D-12 | What `headSha` names, and where it is read | `headSha`, in every `acceptance-expected.json` manifest and in the evidence record, is the **PR head commit**, as architecture 3.6 defines it ("the PR head commit the gate ran on"). It is never the synthetic merge commit. On a `pull_request` run, `GITHUB_SHA` and the `actions/checkout@v4` working tree (`git rev-parse HEAD`) are both GitHub's merge of the head into the base, so neither may be used there. One resolver, `HeadSha.Resolve`, in `tests/bdd/bindings/dotnet/OpaNet.Acceptance.Cli/Ledger/HeadSha.cs`, applies this order: (1) when `GITHUB_EVENT_NAME` is `pull_request`, use `pull_request.head.sha` from the JSON file at `GITHUB_EVENT_PATH`; if that file or field is missing, throw an error naming the path and never fall back; (2) otherwise use `GITHUB_SHA` (a `push` run: the pushed commit, which on `main` is the `mergeCommit`); (3) otherwise use `git rev-parse HEAD` (the stage owner's checkout of the candidate head on a workstation); (4) otherwise `null`. Every reader uses it: `AcceptanceGuardTests` (Stage 1.5), the `expected` verb, and the `-HeadSha` default of `verify-acceptance-run.ps1`, which mirrors the same order in PowerShell (Stage 6.7). "The gate ran on `headSha`" means a `pull_request` run whose run `head_sha` equals `headSha`. GitHub attaches that run to the head commit, and it tested the merge of that commit into the base. Base drift after the run is covered by the post-merge `mainGateRun` on `mergeCommit` (architecture 3.6). Rejected alternative: checking out `github.event.pull_request.head.sha` in `build.yml`, because that changes what every existing `build-and-test` leg proves and leaves the merged result untested before merge. Decided in plan review (G-3); it needs no operator action and has no open value. Status: the Stage 1.5 implementation (commit `fcfdd80`) still reads `GITHUB_SHA`, and Stage 1.5 corrects it before merge. | Stages 1.5, 6.7, 6.8, every switch-on stage |
| D-13 | Who fills in the CI-dependent and post-merge evidence fields, and when | `build.yml` runs only on `pull_request` and on `push` to `main`, and the forge flow creates the PR only after the evaluator passes the branch. So `headSha`, `gateRuns[]`, `gateDurations[]`, `budgetOverrun` (whether one is needed), `acceptanceProcessRun` and the four-leg green gate cannot exist while the evaluator reviews the branch, and `mergeCommit`/`mainGateRun` cannot exist before merge. **Before the PR exists**, the stage owner writes the rest of the record to `.forge/pr-description.md` (D-7). In place of the CI fields it leaves the block `<!-- gate-evidence:begin -->pending-ci<!-- gate-evidence:end -->`. It also runs the local part of the closing rule on its own OS (`dotnet test OpaNet.sln`, `npm ci && npm test` in `web/designer`, lint) and records that output, and the evaluator checks it there. **After the PR is created, once the `pull_request` run of `build.yml` on the current head has completed, and immediately before merge**, the party that creates and merges the PR (the forge orchestrator, under operator supervision) runs `pwsh scripts/finalize-closing-pr.ps1 -PullRequest <n> -Phase PreMerge -Wait` (Stage 1.9). The script checks `closedIn` (D-14) and requires every `build-and-test` leg (and `acceptance-process`, once Stage 6.8 adds it) to have succeeded on `headRefOid`. It checks each leg's `acceptance-expected.json` `headSha` against `headRefOid` (D-12), reads `gateDurations[]` from each leg's `OpaNet.Acceptance.MsTest` TRX `TestRun/Times`, and replaces the `gate-evidence` block in the PR body. If any leg is over 10 minutes, the block names the legs: `budgetOverrun: required` when the body has no reviewed note, and `budgetOverrun: see reviewed note` when it has one. A reviewed note is the text between `<!-- budget-overrun-note:begin -->` and `<!-- budget-overrun-note:end -->`, outside the generated block; the script never edits it and never reads its own block back as a note. An overrun is not a failure (HC-25), but the merger merges only once the reviewed note is in the body. The PR creator (the forge orchestrator) writes that note into the open PR body (legs, cause, remedy, owner, approving reviewer, per S-11), with the stage owner's agent as `owner` and Forge's review crew as `approving reviewer`. Forge's review crew approves it in its review of that PR, and `PreMerge` is run again so the block reads `budgetOverrun: see reviewed note` (operator answer `closedin-pr-number`, D-14). The PR merges only after a `PreMerge` run that exits 0 on the current head; any later push means running it again. **After merge, once the `push` run of `build.yml` on the merge commit has completed**, the same party runs `finalize-closing-pr.ps1 -PullRequest <n> -Phase PostMerge -Wait`, which posts the `mergeCommit`/`mainGateRun` PR comment once (architecture 3.6). Status: operator steering 2 (2026-12-08, "Gate runs before merge") asked the plan to name the owner and the timing, and marks it `DONE`. The script does not exist yet; Stage 1.9 adds it, and Stage 1.7, the first closing candidate, waits for Stage 1.9. | Stages 1.7, 1.9; every switch-on stage; Stage 8.1 |
| D-14 | Which number goes into `closedIn` before the PR exists | **Mechanics (settled):** before the PR exists, the stage owner writes the predicted number `pr-<p>`, where `p` = 1 + the highest issue or PR number in `smartpcr/opa-net` (`gh pr list --state all` / `gh issue list --state all`, highest `number`). Every `closedIn` must then match the real PR number before merge. A prediction can be wrong: stage PRs, their `-e2e` PRs and plan PRs all draw numbers from the same sequence and open in parallel. `ledger apply` refuses a different `--closed-in` on a closed stage (G-2), so the correction is not a rerun of `ledger apply`. Instead, `finalize-closing-pr.ps1 -PullRequest <n> -Phase PreMerge -FixClosedIn` (Stage 1.9) rewrites only the `closedIn:` line of each stage this PR closes in `stages.yaml`, and the `closedIn` field in the PR body. It then runs `suiterun ledger check`, commits, pushes and exits 3, and the gate reruns on the new head before D-13 continues. Without `-FixClosedIn`, `PreMerge` exits 1 on any mismatch and edits nothing, so a wrong number cannot merge unnoticed. **Who corrects it (settled, operator answer `closedin-pr-number`, 2026-12-08: "The PR creator fixes it after the PR is created"):** Forge keeps opening the PR only after the evaluator passes; there is no draft-first PR. Once the PR exists and its number `<n>` is known, the party that creates the PR (the forge orchestrator, under operator supervision; the same party as in D-7 and D-13) runs `finalize-closing-pr.ps1 -PullRequest <n> -Phase PreMerge -FixClosedIn` when `closedIn` does not read `pr-<n>`, waits for the gate on the new head, and then runs `PreMerge` again without `-FixClosedIn` (D-13). The same party makes any other change an open closing PR needs, including the reviewed `budgetOverrun` note of D-13. The stage owner's predicted number therefore only has to be well-formed; it is not a stage failure when it turns out wrong, and the evaluator does not check it against a real PR. Status (2026-12-08): the prediction failed twice. The Stage 1.7 branch first predicted `pr-96`; #96 then went to that stage's own `-e2e` PR, which merged the closure (D-15), and plan PR #97 took the next number. The branch's iteration 2 (`897dd40`) predicted `pr-98`, and #98 became the Stage 1.9 PR. Iteration 3 (`102828b`) reopened H0 (D-15), and iteration 4 (`df69d9f`) reclosed it with `closedIn: pr-103`. The Stage 1.7 PR was then created as #103, so the prediction now matches the real number and `-FixClosedIn` has nothing to correct. `main` still reads `closedIn: pr-96` until #103 merges. Stage 1.10 (#101, #102) is merged, so `PreMerge` checks this re-closure against the merge base; #103 merges only after a `PreMerge` run that exits 0 on its current head (D-13). Status (2026-12-09, Stage 2.4): the branch ran `ledger apply --activate stage-h1 --closed-in pr-115`, but #115 is already the merged Stage 2.6 `-e2e` PR, so the prediction is wrong. The stage owner does not re-predict (`ledger apply` refuses a different `--closed-in` on a closed stage); the PR creator corrects it with `-FixClosedIn` once the H1 PR exists (G-10). | Stages 1.7, 1.9, 1.10; every switch-on stage |
| D-15 | `stage-h0` was closed on `main` without a green gate or an evidence record | **Facts (2026-12-08):** #96, Stage 1.7's `-e2e` PR, was branched from the Stage 1.7 implementation branch, so it carried and merged that stage's changes, including `stage-h0: status: closed, closedIn: pr-96`. `build.yml` was red on its head `dc9673a` (run 48135631803) and on its merge commit `7ea4161` (push run 48137095022). In both runs `build-and-test (ubuntu-latest, Release)` failed and the other three legs were cancelled. The PR body is the generic `-e2e` text, with no HD-10 checklist and no evidence record, as a reviewer noted on #96. Cause of the red legs: since #80 (Stage 1.1), every `ubuntu-latest` leg fails to compile the copies that `BddSuiteMsTest3Compatibility` writes under `obj/<cfg>/net10.0/BddSuite.MsTest3/` (CS1026/CS1003, for example `OpaNet.Acceptance.Suites.Compatibility.g.cs(28,131)`). The target writes the rewritten text with `WriteLinesToFile`, which passes the text through an MSBuild item list, and MSBuild on Unix turns `\` into `/` there. The first escaped quote `\"` of that line is at column 129, so the error at column 131 lands just after a `/"` that ended the string early. Windows builds the same files cleanly, which is why local runs pass. No `build.yml` push run on `main` has passed since before this story (#61 and earlier). **Decision:** tech-spec section 9, row "A failed post-merge `main` run", applies: a follow-up PR reopens the failing stage and its dependent closure. Every other stage in `stages.yaml` is `open`, so the closure is `stage-h0` alone. (1) Stage 1.10 (the stage owner of that workstream) repairs the Linux build and lets `finalize-closing-pr.ps1` see a re-closure. (2) Stage 1.7's PR is both the follow-up and the H0 closing candidate. Its first commit sets `stage-h0` back to `status: open`, `closedIn: null`. No `ledger` verb reopens a stage, and H0 owes 0 cases, so no switch tag changes; `suiterun ledger check` must pass on that commit. A later commit closes H0 again with `suiterun ledger apply --activate stage-h0 --closed-in pr-<p>` (D-14 number). Its evidence record notes the reversal with #96, run 48137095022 and merge commit `7ea4161`, as tech-spec section 9 requires. #96's own body is not backfilled, because the closure it records is reversed. Status (2026-12-08): Stage 1.10 is merged (#101, `bebc3ea`; `-e2e` #102, `157dccd`). On the Stage 1.7 branch, commit `102828b` reopens `stage-h0` (`status: open`, `closedIn: null`, no other change), and commit `df69d9f` closes it again with `closedIn: pr-103`; #103 is that branch's PR and is open. `main` still reads `closed`/`pr-96` until #103 merges. The re-closure is not complete until #103's four-leg gate, `PreMerge` run and post-merge `mainGateRun` are recorded (D-13). | Stages 1.7, 1.10 |
| D-16 | What `engine.eval` shows for the clock, random numbers and `print` while the product lacks them | **Facts (2026-12-08):** the product implements neither `time.now_ns` nor `rand.*` (PG-08; `stage-pg-08` cases AUTH-017, BLT-024 to BLT-026). It erases every `print` call at compile time (`PrintCallsStage`), because the facade has no `printStatements` switch (PG-17, embedding options). No harness-stage case (`stage-h0` to `stage-h6`) calls `time.now_ns`, `rand.*` or `print`, or asserts `printOutput` (suite scan of `tests/bdd/suites/*.yml`). **Decision:** the harness proves only that its seams reach the product, never a builtin value the product cannot produce. (1) The seeded clock: after two evaluations, the `ScriptedClock` built from `services.clock` and adapted into `BuiltinServices` reports exactly 2 reads, and the real clock is never read. (2) `printOutput` is always `[]`. `services.printSink: true` still builds a `CapturingPrintSink`, which receives nothing, and `printStatements: true` fails the step (HC-17). A unit test pins `printOutput: []` for a module that calls `print`. (3) The value assertions (`time.now_ns()` = `1704067200000000000`, a seeded `rand.intn`, captured print lines) belong to the PG-08 and PG-17 cases. Those switch on outside this story (D-1), and under HD-10 their closing PR implements whatever stub they reach, including real `printOutput` capture. No harness case changes owner. Status: the Stage 2.3 branch (commit `14f2e2f`) already behaves this way; this revision corrects Stage 2.3's step and scenario to match (G-8). | Stage 2.3 |
| D-17 | Who owns the rest of the engine-driver work, and how Stage 2.4 handles what the Stage 2.3 rehearsal found | Each item is settled; none waits on the operator. (a) **`engine.evalMany`** stays a stub until Stage 5.5 (`EngineDriver.EvalMany`, already planned). All 23 cases that use it are `stage-h4`. (b) **`customBuiltins` on `engine.build` and `cancelWhenBuiltinEntered` on `engine.eval`** go to the new Stage 2.6, Engine Test Builtins. The first harness consumers are REGO-014 (`stage-h2`, `throw`) and EVA-019, EVA-020, SDK-009, SDK-010, SDK-015, PLG-017, REL-024, OBS-008, CON-006, CON-014, HA-011 and HA-012 (`stage-h4`). Phases 3 to 8 depend on all of Phase 2, so Stages 3.5 and 5.6 wait for it with no new edge. The vocabulary is closed: `decl` comes in the short form (`args: [number]`, `result: number`) or the long form (`type: function`, `args: [{ type }]`, `result: { type }`). `behavior: return` returns `returns` as a JSON literal or, when `returns` is absent, the zero value of the declared result type (`false`, `0`, `""`, `null` for `any`). `throw` raises a builtin error with `message` (default `test builtin <name> failed`). `block` signals that it was entered and then waits only on `BuiltinContext.CancellationToken`. `sleepMs` waits `sleepMs` milliseconds on that token's wait handle, never `Thread.Sleep`; the duration is reported, never asserted (HC-8). Any other form (`returns: 2 * x`, `returns: argument`, `recordContext`, used only by `stage-pg-17` or unstaged cases) fails the step naming the key (HC-17); the product stage that switches those cases on implements it (HD-10). The bridge also declares each test builtin in the engine's capabilities with the spec's signature. It does this with or without `capabilities`, and it replaces any declaration of that name in the profile or in a capabilities file. The harness consumers above need this because the product reads a signature only from capabilities. **Known divergence from the suites, owned by `stage-pg-17`:** PLG-015 states "customBuiltins registers implementations only; capabilities declare them". Its step "with the default profile acme.lookup is an undefined-function rego_type_error" builds with `customBuiltins` and no capabilities and expects `ok: false`. Under this binding that build returns `ok: true`, and no step reports the difference. A capabilities file whose declaration differs from the spec is also overridden without an error. PG-17 must close this before it switches on PLG-015: either the declaration API (PAR-LANG-06) gives the binding a separate declare path, or `customBuiltins` stops auto-declaring for that case. Its closing evidence lists the gap in `productDefects[]` (PLG-015, "customBuiltins auto-declares", PG-17). Until then, a passing harness case proves registration and behavior only, not the PLG-015 declare/register split. (c) **`engine.inspect` `what: annotations` or `what: ruleIndex`** fails the step with "not supported by OpaNet yet". No harness-stage case uses them; H1 uses only `what: options` (POL-012, SDK-001). The product stage whose cases reach them implements them (HD-10). (d) **`services.timeProvider`, `autoAdvance` or `autoAdvanceMs` on `engine.build`** fails the step with "not supported by OpaNet yet (PG-17)" (HC-17). The catalog's `engine.build` `services` lists only `clock, seed, dns, http, printSink`, and `EvalOptions.Timeout` runs on a real `CancelAfter`, with no `TimeProvider` seam on the facade (PG-17). Two harness cases use these keys, and each moves to `stage-pg-17` through an HC-23 reviewed ledger move in its own switch-on stage. A stage tag must equal the stage `LedgerRules.Derive` derives, and `ProductStageOf` derives a product stage from the `cases:` list of `tests/bdd/stages.yaml`, which `LedgerReport.Check` enforces. So the move (1) appends the catalog id to `stage-pg-17` `cases:`, (2) runs `suiterun ledger apply tests/bdd/suites/<suite>.yml`. That rewrite replaces the case's `stage-hN` tag with the derived `stage-pg-17`, keeps its `pending` switch, and refills every `owes` from the suites. No tag or `owes` is edited by hand. (3) It then runs `suiterun ledger check` green. The evidence record's `movedCases[]` and `productDefects[]` name the missing seam. Forge's review crew checks that record in its review of the closing PR, because it lives in the PR body and is never committed (D-7). SEC-027 moves in Stage 2.4, and so do CMP-014 (`stage-pg-06`, no `glob.match`) and EVA-007 (`stage-pg-14`, conflict error lacks the value listing), found by the Stage 2.4 rehearsal (G-10): H1 owes 33 -> 30. OBS-008 moves in Stage 5.6 (H4 owes 47 -> 46). Four moves stay well below D-11's threshold of 20. (e) **CMP-003 `errorCount`**: on 2026-12-08, `opa` 1.23.0 (P-5 binary, `.sha256` checked) ran `opa check` on CMP-003's module and reported 2 errors with exit 1: `x.rego:3: rego_recursion_error: rule data.x.p is recursive: data.x.p -> data.x.q -> data.x.p` and `x.rego:5: rego_recursion_error: rule data.x.q is recursive: data.x.q -> data.x.p -> data.x.q`. The product's 2 matches upstream, so the suite is wrong. Stage 2.4 changes the assert in `03-compiler.yml` to `equals: 2` and the step text to "one rego_recursion_error per rule in the cycle", and keeps the message pattern. This is not a product defect and not a move. The same rule covers any other suite assertion a switch-on rehearsal finds to differ from `opa` 1.23.0 (in Stage 2.4: CMP-007, SDK-020 and EVA-007's text): the stage owner runs the P-5 binary on the case's module, corrects the assertion to that output without loosening it, and quotes the output in the evidence record, which Forge's review crew checks. (f) **CON-014 `timeoutSec` on `engine.dispose`**: `timeoutSec` is a BddSuite framework key. Stage 2.3's `StepReader` already accepts it on every action (commit `14f2e2f`), so nothing is left; CON-014's other findings belong to the Stage 5.6 rehearsal. (g) **Folder `modulePaths` and directory or YAML `dataPaths`**: no `stage-h1` case uses them (CMP-014 and POL-008 pass file paths only). They fail the step until the switch-on stage whose rehearsal first reaches them adds them to `EngineDriver` (HC-17). This item never kept CMP-014 in H1: the Stage 2.4 rehearsal found that its generated module calls `glob.match`, which the product does not implement and `stage-pg-06` owns (with BLT-010 and BLT-011), so CMP-014 moves to `stage-pg-06` by the (d) procedure. EVA-007 moves to `stage-pg-14` the same way (G-10). (h) **`ndCacheEntries`** is always 0, because the product has no ND builtin cache. That is true, and no harness-stage case asserts it. `threadDelta` reports the engine's evaluations still running; the Stage 5.6 rehearsal checks it against CON-014. (i) **Case identity in generated runs**: see D-18. | Stages 2.3, 2.4, 2.6, 5.5, 5.6 |
| D-18 | How a generated MSTest run gives `case.begin` its case | **Facts (2026-12-08):** Smartpcr.BddSuite 0.8.1 sets `ActionRequest.Ref` only when `RunOptions.Observer` implements `IStepObserver`. The generated code calls `BddSuiteRun.Start(...)` and `BddSuiteRun.Open(...)`, which create no observer, and `RunOptions.Observer` is init-only. The run `BddSuiteRun` holds is private, and a case's variable scope has no case name. So `case.begin` fails in every generated test: the Stage 2.3 rehearsal of the 37 `stage-h1` tests failed there. `tests/bdd/README.md` (operator decision `generated-runs-step-ref-null`) requires the stage that activates the first case to give generated runs a case identity first, and AD-5 takes `CaseKey` from `Ref`. A binding-owned run could set the observer using only public API (`RunContext.Create(new RunOptions { Observer = ... }, ...)`, `SuiteSession.OpenFile`, `new SuiteTests(session, methods)`), but the generated code calls `BddSuiteRun` directly. AD-14 states that any change to generated code beyond its two rewrites "needs a new operator decision" (D-11 (b)). **No binding-only route exists (checked 2026-12-08, `ilspycmd` on the 0.8.1 package):** `Executor` builds a `StepRef` only when `CaseContext.Steps` is set. `SuiteSession` sets it from `Context.Options.Observer as IStepObserver` (null on dry runs). `RunContext.FromValues`, which `BddSuiteRun.Start` calls, builds its `RunOptions` with no `Observer` from any run setting or environment variable, and `bddsuite.tests.yaml` accepts only `suites`, `exclude`, `schemaRoot`, `provider`, `extensions`, `offlineActions`, `contextKeys` and `output`. A route that writes the init-only `Observer` through reflection is not public API and is rejected. An upstream release that sets `Ref` is outside this repository, with no known version or date. **Decision:** the new Stage 2.5, Generated Run Case Identity, does this work by the single mechanism this repository can deliver. It adds a third literal rewrite in `BddSuiteMsTest3Compatibility`, redirecting `global::Bdd.Suite.Testing.BddSuiteRun.` to a binding-owned `ObservedSuiteRun` built only on the public API above, and updates the rewrite contract tests to match. Stage 2.4 depends on Stage 2.5. AD-14 reserves this exception to the operator, and the operator approved it. **Operator answer `generated-run-case-identity` (2026-12-09):** "A: Add a third build-time rewrite redirecting BddSuiteRun to a binding-owned ObservedSuiteRun". Status: settled; this third rewrite is the approved AD-14 exception, and Stage 2.5 implements it with no further operator step. Stage 2.5 merged as #109 (`637dfe0`, 2026-12-09). | Stages 2.4, 2.5 |
| D-19 | What the H0 E2E scenarios assert once a later stage switches cases on | **Facts (2026-12-09):** the H0 scenarios were written when no case was `active`, and their E2E features under `tests/Features/harness-IMPLEMENT-E2E-USING-/harness-foundation-h0/` run on every gate. Activating H1 makes them false: "Plain gate run executes no acceptance test", "Gate run verifies with an empty active set", "H0 closes with the gate green" (0 executed), the harness owes 33/58/43/47/14/10, and "closedIn must match closure", whose in-memory reopening of `stage-h0` now also breaks HC-26 for every active `stage-h1` case. **Decision:** these scenarios assert two sets, never an empty one, and the plan's Stage 1.1, 1.6 and 1.7 scenarios now say so (titles as renamed in Stage 2.4, `ES-*` ids unchanged). (1) The **active set** is every case of the stages `closed` in `tests/bdd/stages.yaml`, because `ledger apply --activate` switches on all of a stage's cases, including `ci-only` and `off-gate` ones. (2) The **gate set** is the part of the active set that also carries `gate`, which is what the plain gate runs (project default filter `TestCategory=active&TestCategory=gate`, Stage 1.1) and what `AcceptanceExpected.Build("gate")` counts as `ledgerCases` (Stage 1.6; architecture 9.2 C1). Every TRX total, executed count, journal count and `ledgerCases` in these scenarios counts the gate set and its expanded test methods; the active set is used only to check the tags. The two sets are equal while every active case carries `gate` (H1: 30 cases, 34 tests) and differ from Stage 6.9 on, when DEP-009 (`ci-only`) and FUZ-019 (`off-gate`) are activated but not run by the gate (Stage 6.7 verifies them under their own selections). The features keep exact counts, because an exact count is the stronger check. So every switch-on closing candidate updates, in the same PR, the counts in `acceptance-test-host-project.feature`, `gate-execution-identity-check.feature`, `process-rules-and-h0-closure.feature`, `ledger-tool-and-case-tagging.feature` and `scope-gated-case-split.feature` (active cases, gate-set cases and their generated tests, owes after its HC-23 moves). When the stage that the `closedIn` scenario uses (`stage-h2` from Stage 2.4 on) closes, that PR points the scenario at a stage that is still `open` and that no closed stage needs. No operator step. Status: the Stage 2.4 branch (`4b783b4`) already does this for H1 (30 cases, 34 tests). | Stages 1.1, 1.6, 1.7 (scenarios); Stage 2.4 and every later switch-on stage |
| D-20 | Which `__`-prefixed keys `StepReader.RuntimeKeys` accepts on a step | **Facts (2026-12-09, Smartpcr.BddSuite 0.8.1, `Bdd.Suite.Execution.SuiteExpansion` decompiled):** BddSuite writes nine `__` markers on the steps it expands, all as step keys: `__provenance` (fixture and table expansion); `__stepId`, `__stepFile` and `__stepPointer` (`Address.Mark`, also re-set by `Executor` for `forStep`); `__keyword` and `__sentence` (`ResolveKeyword`); `__row`, `__rowIndex` and `__rowCount` (each `table` row). It writes two more, `__testIndex` (`SuiteExpansion.Cases`) and `__examplesRow` (`ExpandOutline`), but only on the **case** map: `ExpandedCase` and `SuiteSession` read them from the case to build step addresses and the case context, and no BddSuite code sets them on a step, so they never reach a step's `ActionRequest`. The Stage 2.4 branch (`fe3f4b9`, `Support/StepReader.cs` line 33) already accepts exactly the nine step markers, and `StepReaderTests` keeps the test that `__origin` fails the step naming it. **Decision:** `RuntimeKeys` holds the schema's step keys plus exactly these nine markers, each listed by name, with no `__` prefix wildcard (HC-17). `__testIndex` and `__examplesRow` are **not** added: no step can carry them, so adding them would only widen what a malformed step may contain; a step that does carry one fails naming it like any other undeclared key. If a later BddSuite version writes a new marker on steps, the step fails naming it, and the stage that hits it reports a plan gap that amends this list (not a stage-local edit). Unit tests: a step with all nine markers reads cleanly; a step with `__origin`, `__testIndex` or `__examplesRow` fails naming that key. No operator step. Status: the nine-key list and the `__origin` test are on the Stage 2.4 branch; the `__testIndex`/`__examplesRow` rejection tests are Stage 2.4's to add. | Stage 2.4 |
| D-21 | How Stage 4.1 proves "the environment comes only from the context" (ES-4.02) while no `opanet` command reads an environment variable | **Facts (2026-12-09, Stage 4.1 branch head `7d051b1`):** no `OpaNet.Cli` command reads an environment variable. OPA's two readers are not ported: `opa.runtime().env` is PG-13 (`docs/parity/feature-parity.md` line 552; `stage-pg-13` case BLT-038, which evaluates `opa.runtime()` through `engine.eval`), and the `OPA_<CMD>_<FLAG>` flag mapping is PG-20 (row CLI-env-flags, line 353, PAR-CLI-19; case CLI-024, `defer`). The branch delivers the seam: `CliApp.Run(args, CliRunContext)` hands commands only `context.Environment` (empty when omitted), `CliApp.ProcessEnvironment()` is called only by the three-argument overload, and `CliRunContextTests.CliSources_ReadTheProcessEnvironmentOnlyInTheThreeArgumentOverload_AndNeverTheRealClock` scans `src/OpaNet.Cli` for every other process-environment or real-clock read. **Decision:** options (a) and (c) of the report together; (b) is rejected. (a) For Stage 4.1, that structural proof is the proof of ES-4.02: `CliRunContextTests.Environment_ComesOnlyFromTheContext` (the run's environment is `ctx` when injected, has no `OPANET_PROBE` when omitted, while the process snapshot still reads `process`) plus the source scan. (c) The observable check (a command reading the variable observes `ctx`, and nothing when `env` is omitted) moves to PG-13: Stage 4.2, which implements `cli.run` `env`, adds it as `cli.run` steps to BLT-038, which stays `pending` under `stage-pg-13`, so the PG-13 closing PR must pass it under HD-10 when it activates every `stage-pg-13` case. (b) is rejected because porting either reader is product parity work owned by PG-13 or PG-20, outside this harness story, and a reader in the three-argument overload would change its observable behaviour (HC-19). **Status:** settled; no operator step. The ES-4.02 text in e2e-scenarios.md still says "a command that reads that variable"; its next revision aligns with this decision. |

**Plan-gap log**

- **G-1, Stage 1.4 "Scope Gated Case Split" (operator steering 1, 2026-12-08). Settled: no gap.** The report the
  implementer filed reads "None.", so it names no missing prerequisite or decision. Implementation iteration 1
  (branch `ws/harness-IMPLEMENT-E2E-USING/phase-harness-foundation-h0-stage-scope-gated-case-split`, commit
  `fbe9a61`) produced exactly the tech-spec 3.3 provisional assignment:
  - H1 +4 (POL-006, POL-007, POL-012, SDK-014): `owes` 33.
  - H3 +3 (DAT-017, OBS-019, CMP-024): `owes` 42.
  - H4 +8 (POL-001, POL-002, POL-004, POL-005, POL-010, POL-011, DEP-016, BND-010): `owes` 48. BND-010's remainder is gate tier with no `ci-only`, so it stays in H4 under D-10.
  - H5 +1 (WASM-013): `owes` 15.
  - BND-026 and SEC-015 go to `stage-pg-21`: `owes` 13 to 15.
  - Totals: 709 = 206 harness, 126 product, 72 Defer, 305 Out.

  The only implicit choice was keeping the four emptied product stages. D-9 records it, and Stage 1.4 now states it
  in its `owes` step. The stage resumes with its steps and scenarios otherwise unchanged; no stage is added or
  re-ordered.
- **G-2, activation command (plan review, 2026-12-08). Settled: new Stage 1.8 "Ledger Case Activation".** Every
  closing candidate (Stages 2.4, 3.5, 4.4, 5.6, 6.9, 7.4) and the HD-10 product-stage rule flip `pending` to `active`
  with `suiterun ledger`. The merged Stage 1.3 command has no such mode: `LedgerCommand.Options.Parse` rejects any
  unknown `--` option, and `LedgerRules.Rewrite` keeps existing switch tags without activating any case. Stage 1.8
  adds `apply --activate <stage> --closed-in pr-<number>`, with preflight, check-before-write and its own tests. It
  sits in Phase 1, so every later phase waits for it through the phase dependency on `phase-harness-foundation-h0`,
  and Stage 1.7 (whose PR template text names the command) depends on it directly. Stage 1.3 is merged and is not
  edited. Rerun contract (plan review, iteration 7): `Activate` is idempotent, and `WithClosed` returns the text
  unchanged for a repeat of the same `closedIn` and refuses a different one. So a rerun of the same command exits 0
  and writes only what changed, and a conflicting `--closed-in` exits 1 with nothing written. Stage 1.8's permanent
  tests use a `TempDirFixture` and an injected implemented-action set. They never assert which handlers the live
  checkout has implemented, so they stay green as H1 to H6 land. The real-checkout dry run is one-time PR evidence.
- **G-3, Stage 1.5 "Acceptance Guards and Hygiene Scanner" (operator steering 1, 2026-12-08). Settled: decision D-12
  and a corrected Stage 1.5; Stages 6.7 and 6.8 are aligned.** Implementation iteration 1 (branch
  `ws/harness-IMPLEMENT-E2E-USING/phase-harness-foundation-h0-stage-acceptance-guards-and-hygiene-scanner`, commit
  `fcfdd80`) stamps the gate manifest with `Environment.GetEnvironmentVariable("GITHUB_SHA")` in
  `AcceptanceGuardTests`. Its `tests/bdd/README.md` text says that on a pull request this is the merge commit.
  `build.yml` runs on `pull_request` with `actions/checkout@v4` and no `ref`, so both `GITHUB_SHA` and
  `git rev-parse HEAD` are the merge commit there. Architecture 3.6 requires the PR head. Stage 6.7 had the same flaw
  in two places: the `expected` verb stamped `git rev-parse HEAD`, and the verifier's `-HeadSha` defaulted to it. Once
  the gate manifest named the head, the gate's own verifier step would have compared head against merge and failed
  every PR. The fix adds one step and two scenarios to Stage 1.5, which adds the `HeadSha` resolver and uses it. It
  points the Stage 6.7 verb and verifier default at D-12, and corrects the Stage 6.8 scenario's expected value. No
  stage is added, no dependency changes and no operator action is needed. Stage 1.5 resumes on this revision.
- **G-4, Stage 1.8 "Ledger Case Activation" (operator steering 2, 2026-12-08). Settled: D-7 amended; Stage 1.8
  step 5 corrected.** Step 5 told the stage owner to paste the one-time `--dry-run` evidence into the PR description.
  In the forge flow, however, the PR is created only after the evaluator passes the branch, so the evaluator could
  never check the evidence there. The same applied to every pre-merge evidence record under D-7. Following the
  operator's text, the evidence is now written to `.forge/pr-description.md` before the PR exists, and the evaluator
  checks it there. After the PR is created, whoever creates it puts that file in the PR body: paste it, or run
  `gh pr edit <n> --body-file .forge/pr-description.md`. The operator marked this handoff `DONE` in steering 2. No
  stage is added, no dependency changes, and no scenario changes, because none of the scenarios reads the PR body.
  Stage 1.8 resumes on this revision.
- **G-5, Stage 1.7 "Process Rules and H0 Closure" (operator steering 1 and 2, 2026-12-08). Settled in part:
  D-13 and D-14, a new Stage 1.9 "Closing PR Finalization Tooling", and Stage 1.7 corrected. One question is left
  for the operator.** Gap 1 is the PR number. `closedIn` must name the closing PR, but Forge opens that PR only after
  the evaluator passes. The implementer used `pr-96`, predicted from #95, and `ledger apply` refuses a different
  `--closed-in` on a closed stage. Gap 2 is the gate timing. `build.yml` runs only on `pull_request` and on `push`
  to `main`, so `headSha`, `gateRuns[]`, `gateDurations[]` and the four-leg green gate exist only after the PR is
  open, and `mergeCommit`/`mainGateRun` only after merge. The plan used to give these fields to the stage owner
  "before merge", and that owner's work is evaluated before the PR exists. D-13 now names the PR creator and merger
  and the exact points in time; steering 2 marks this `DONE`. D-14 settles how a predicted number is checked and
  corrected. Stage 1.9 adds `scripts/finalize-closing-pr.ps1`, which does both mechanically, and Stage 1.7 now
  depends on it. The closing-rule steps of Stages 2.4, 3.5, 4.4, 5.6, 6.9 and 7.4 now point at D-13 instead of
  giving these fields to the stage owner. The one question left, who corrects `closedIn` on an open PR or whether
  Forge opens a draft PR first, was answered by the operator (G-7).
- **G-6, `main` state after #96, #97 and #98 (plan review, 2026-12-08). Settled: D-15, a new Stage 1.10 "H0 Gate
  Recovery", and Stage 1.7 corrected.** The plan assumed the H0 closure would land through Stage 1.7's own PR with a
  green gate. Instead, its `-e2e` PR #96 merged the closure with `build.yml` red and no evidence record. The red legs
  come from a Linux-only defect in the Stage 1.1 MSTest 3 compatibility target, which every closing candidate would
  hit, because D-13 requires four green legs. Stage 1.9's PreMerge `closedIn` check also looks only at stages that
  are closed at head and open at base. So the re-closure that D-15 requires (`pr-96` on base, `pr-<n>` at head) would
  pass unchecked, as would the Stage 1.7 branch's current `pr-98`. Stage 1.10 fixes both. Stages 1.1 and 1.9 are
  merged and are not edited. Stage 1.7 now depends on Stage 1.10, and its `stages.yaml` step reopens H0 before
  closing it again. Every later phase already waits on all of Phase 1. No operator action is needed.
- **G-7, Open Question `closedin-pr-number` (operator answer, 2026-12-08). Settled: D-14 and D-13 completed; Stage
  1.7 step 5, Stage 1.9's documentation step and Stage 5.6's closing-rule step corrected.** Answer: "The PR creator
  fixes it after the PR is created." Forge keeps creating the PR after the evaluator passes; the forge orchestrator,
  under operator supervision, corrects `closedIn` with `finalize-closing-pr.ps1 -FixClosedIn` and adds any reviewed
  `budgetOverrun` note to the open PR. No stage, dependency or scenario is added; the existing Stage 1.9 and 1.10
  scenarios already cover the mechanics. Stage 1.7 resumes once Stage 1.10 merges.
- **G-8, Stage 2.3 "Engine Compile and Syntax Drivers" (operator steering 1 to 3, 2026-12-08). Settled: D-16 to D-18;
  Stages 2.3 and 2.4 corrected, Stages 2.5 and 2.6 added; Open Question `generated-run-case-identity` answered.** (1) Seeded clock: the product
  has no `time.now_ns` (PG-08), so Stage 2.3's scenario now proves the clock seam by read count (D-16). (2) Print:
  `print` is erased at compile time (PG-17), so `printOutput` is pinned to `[]` (D-16). (3) Remaining work and
  Stage 2.4 findings: `engine.evalMany` stays in Stage 5.5. Test builtins and `cancelWhenBuiltinEntered` go to Stage
  2.6. `engine.inspect` `annotations`/`ruleIndex`, the `engine.build` `timeProvider` keys, folder `modulePaths` and
  YAML `dataPaths` fail the step. SEC-027 and OBS-008 move to `stage-pg-17`. CMP-003's suite assert is corrected
  after an `opa` 1.23.0 run; CON-014's `timeoutSec` is already handled (D-17). Generated runs get a case identity in
  Stage 2.5 by a third AD-14 rewrite to `ObservedSuiteRun`, which the operator approved in answer `generated-run-case-identity` (D-18). Stage 2.3 resumes on this
  revision and does not depend on Stage 2.5 or 2.6. Stage 2.4 waits for Stages 2.3 and 2.5, and Stage 2.5
  waits for no operator step.
- **G-9, Stage 2.3 "Engine Compile and Syntax Drivers" (operator steering 1 to 5, 2026-12-09). Settled: no new gap;
  one merge step added to Stage 2.3.** The implementer's report reads "None for this stage. Remaining work belongs to
  other stages (D-17, D-18):", followed by four items, and each line was filed as its own gap. Each item already has
  an owner in this plan, and none needs the operator:
  - "Stage 2.4: moving SEC-027 and correcting CMP-003's error count" is in Stage 2.4 step 5 (SEC-027, D-17 (d)) and
    step 3 (CMP-003, D-17 (e)), with the scenarios "SEC-027 is derived into PG-17 by the ledger" and "SEC-027 move
    is re-derived, not hand-edited". Stage 2.4 waits for Stages 2.2, 2.3 and 2.5.
  - "Stage 2.5: case identity for generated test runs" is D-18. Stage 2.5 merged as #109 (`637dfe0`, 2026-12-09);
    its `-e2e` workstream runs on its own and is not a Stage 2.3 dependency.
  - "Stage 2.6: `customBuiltins` and `cancelWhenBuiltinEntered`" is D-17 (b). Stage 2.6 depends on Stage 2.3 and
    removes the two step failures that Stage 2.3 adds.
  - "Stage 5.5: `engine.evalMany`" is D-17 (a), Stage 5.5 step 3. The stub stays until then; only `stage-h4` cases
    use it.
  - "None for this stage" confirms that Stage 2.3 itself has no gap.

  Checked against the Stage 2.3 branch head `6d74041`: `EngineDriver` fails the step for `customBuiltins` and
  `cancelWhenBuiltinEntered` and names Stage 2.6, and `OpaNetActions.EngineEvalMany` still throws
  `NotImplementedException`, as D-17 requires. The check found one thing the report did not name. Since the branch's
  base `79b95d5`, Stage 2.2 (#106) added `fixture.copy`, `fixture.generate`, `fixture.workspace`,
  `fixture.writeFiles`, `fs.list`, `fs.mutate` and `fs.read` to `OpaNetActions.Implemented` on `main`. The branch
  adds its seven actions on the same lines of `OpaNetActions.cs`, so `git merge-tree` reports a content conflict
  there and nowhere else. No test pins the set's exact contents. Stage 2.3 now has its own last step to merge
  `origin/main` and keep the union of both sets. No stage, dependency or scenario is added. Stage 2.3 resumes on this
  revision and waits for no other stage and no operator step.
- **G-10, Stage 2.4 "H1 Case Switch On" (operator steering 1 to 4, 2026-12-09). Settled: D-19 added; D-14, D-17 (d),
  (e) and (g) amended; Stage 2.4 and the Stage 1.1, 1.6 and 1.7 scenarios corrected.** Checked against the Stage 2.4
  branch head `4b783b4`. (1) Plan wording: the Stage 1.1, 1.6 and 1.7 scenarios "Plain gate run executes no
  acceptance test and skips none", "Gate run verifies with an empty active set", "closedIn must match closure" and "H0
  closes with the gate green" assumed no case is `active`. The branch renamed and rewrote their E2E features; the plan
  now uses the same titles and asserts the gate set of D-19 (the `gate`-tagged part of the closed stages' cases), and D-19 makes every later switch-on stage
  keep them true. (2) CMP-014: its generated module calls `glob.match`, which the product lacks (`stage-pg-06`).
  D-17 (g) only said that no H1 case uses folder `modulePaths`; it now records the move. The branch also moved EVA-007
  to `stage-pg-14` (conflict error lacks the value listing) and corrected CMP-007, SDK-020 and EVA-007 to `opa` 1.23.0
  output. Stage 2.4's HC-23 rule already allowed these; D-17 (d) and (e) now name them, and H1 owes 30, not 32.
  Stage 2.4 gets two scenarios for these changes. (3) PR number: the branch predicted `pr-115`, but #115 is already
  the merged Stage 2.6 `-e2e` PR. Under D-14 the prediction only has to be well-formed; the PR creator runs
  `finalize-closing-pr.ps1 -FixClosedIn` once the H1 PR exists. (4) CI evidence: the four-leg runs, `PreMerge` and
  `PostMerge` are the PR creator's and merger's under D-13. Stage 2.4's last step now ends with the local closing
  rule and the `gate-evidence` placeholder, so the stage waits for neither. None of the four items needs the
  operator; Stage 2.4 resumes on this revision with no new dependency.
- **G-11, Stage 2.4 "H1 Case Switch On" (operator steering 1 to 7, 2026-12-09). Settled: D-20 added; Stage 2.4's
  `StepReader` step and one scenario corrected.** The step said "Add exactly these four keys to `RuntimeKeys`", but
  BddSuite 0.8.1 writes nine `__` markers on expanded steps, and the branch (`fe3f4b9`) already accepts all nine.
  (1) and (5) to (6): the nine-key list replaces the four-key list, still named key by key, with no `__` wildcard
  (HC-17). (3) and (7): `__testIndex` and `__examplesRow` are case-map keys that no step carries, so they stay
  rejected; D-20 records the source evidence and the rule for a future marker. (4): the `__origin` rejection test
  stays, and the step adds the same test for the two case-map keys. (2) carries no further text and is covered by
  (1). Nothing waits on the operator; Stage 2.4 resumes on this revision with no new dependency.
- **G-12, Stage 4.1 "CLI Run Context Product Seam" (operator steering 1 to 6, 2026-12-09). Settled: D-21 added; Stage
  4.1's environment scenario corrected; one step and one scenario added to Stage 4.2.** The six items are one report
  split by line. (6) ES-4.02 asks for "a command that reads that variable", and none exists. (3) `opa.runtime().env`
  is PG-13. (1) The report says the `OPA_<CMD>_<FLAG>` mapping belongs to no stage; the parity map gives it to PG-20
  (CLI-env-flags, PAR-CLI-19), and either way porting it would change the three-argument overload (HC-19). (4), (5)
  and (2) are the report's options (a), (b) and (c); the trailing "DONE" in (2) ends the implementer's message and is
  not a choice. D-21 takes (a) for Stage 4.1, whose branch (`7d051b1`) already meets the corrected scenario, and (c)
  for the observable check, which Stage 4.2 writes into the `stage-pg-13` case BLT-038; (b) is rejected. No stage
  dependency changes; Stage 4.1 resumes on this revision and nothing waits on the operator.

# Phase 1: Harness Foundation H0

## Dependencies
- _none -- start phase_

## Stage 1.1: Acceptance Test Host Project

### Implementation Steps
- [ ] Pin `Smartpcr.BddSuite` and add `Smartpcr.BddSuite.Testing`, both at `0.8.1`, in `Directory.Packages.props` (AD-1, HC-2); confirm `dotnet restore OpaNet.sln` resolves 0.8.1 from nuget.org on a clean package cache and that `MSTest.TestFramework`/`MSTest.TestAdapter` stay at 3.6.4 with no `VersionOverride` anywhere (AD-2, HC-3).
- [ ] Create `tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest/OpaNet.Acceptance.MsTest.csproj` with an explicit `<TargetFrameworks>net10.0</TargetFrameworks>` (C-20, HC-1), `IsTestProject=true`, `IsPackable=false`, `PackageReference Smartpcr.BddSuite.Testing` (no version, CPM) and `ProjectReference ..\OpaNet.Acceptance\OpaNet.Acceptance.csproj`.
- [ ] Add `tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest/bddsuite.tests.yaml` exactly as architecture 3.3: `suites: ["../../../suites/*.yml"]`, `schemaRoot: ../../../schema`, `extensions: [OpaNet.Acceptance.OpaNetExtension]`, every action family (including `case.*`, `server.*`, `container.*`, `load.*`) in `offlineActions` so no suite is guarded (ID-3), `output.namespace: OpaNet.Acceptance.Suites`.
- [ ] Build the project and confirm the generator emits one `[TestClass] Suite_<id>` per suite (30) and one `[TestMethod]` per case or examples row, each with one `[TestCategory]` per effective tag; confirm the generated code compiles and reports on MSTest 3.6.4. If it does not, fix only through generator configuration, suite content or an upstream 0.8.x fix pinned under HC-2; otherwise stop H0 and return the blocker to the operator (AD-2, R-2). **Applied**: 0.8.1 failed with CS0617/CS1061 (F-15) and the operator decided `mstest3-generator-blocker` (2026-12-08 UTC, AD-14): the MSBuild target `BddSuiteMsTest3Compatibility` in `OpaNet.Acceptance.MsTest.csproj` compiles copies of the generated `*.g.cs` under `obj/<cfg>/net10.0/BddSuite.MsTest3/` with exactly two literal rewrites (`TestMethod(DisplayName = ` to `TestMethod(`; `Properties.TryGetValue` to `Properties.Contains` plus the indexer). Exit condition: the project builds with no CS0617/CS1061, the target's guard fails the build if either construct survives, and `GeneratedSuitesTests` passes. Removal: delete the target when a pinned upstream 0.8.x emits MSTest 3-compatible code (R-2).
- [ ] Set `<VSTestTestCaseFilter>TestCategory=active&amp;TestCategory=gate</VSTestTestCaseFilter>` in the MsTest project (ID-2).
- [ ] Create `tests/bdd/bindings/dotnet/OpaNet.Acceptance.UnitTest/OpaNet.Acceptance.UnitTest.csproj` (`net10.0` explicit, `IsTestProject=true`, `IsPackable=false`, references `OpaNet.Acceptance` and the MsTest project's generated assembly for reflection) with a `GeneratedSuitesTests` class that reflects over `OpaNet.Acceptance.Suites`.
- [ ] Set `<VSTestTestCaseFilter>TestCategory!=ci-only</VSTestTestCaseFilter>` in `OpaNet.Acceptance.UnitTest.csproj`, so a plain solution run never executes driver integration tests that need `./packages`, a published host or a child process (HC-9); such tests (`ToolDriverIntegrationTests` in Stage 6.2, `HostDriverProcessIntegrationTests` in Stage 5.4) carry `[TestCategory("ci-only")]` on the class. Add `CiOnlyFilterCanaryTests` (one `ci-only` method that fails unless `OPANET_ACCEPTANCE_PROCESS=1`, which only the `acceptance-process` job sets), so a filter that stops working fails the gate instead of silently running integration tests.
- [ ] Add both projects to `OpaNet.sln` with `dotnet sln add` and restore the solution file's original line endings in the same commit (precedent commit `b9fe77b`).
- [ ] Keep the gate's in-process designer hosts hermetic, because "the rest of the gate reports 0 failed" below needs it. The gate runner exports a scheme-less `OTEL_EXPORTER_OTLP_*` value (`localhost:4317`) for its own collector. Every `WebApplicationFactory` host in `OpaNet.Designer.Host.Tests` and `OpaNet.E2E.Tests` reads that value through configuration, so it fails with `Endpoint URI scheme (localhost) is not supported`. The fix is in two parts:
  - **Shared implementation.** `AmbientOtlpEnvironment.Clear` in `tests/OpaNet.TestFixtures` removes every `OTEL_EXPORTER_OTLP_*` variable (case-insensitive) and leaves other `OTEL_*` variables. Both test projects already reference this assembly.
  - **Per-assembly hook.** Each of the two projects has a one-line `[ModuleInitializer]` in `AmbientTelemetryIsolation.cs` that calls it. The hook is per assembly because a module initializer runs only for the assembly that defines it.

  Tests that exercise export set `Telemetry:OtlpEndpoint` explicitly. Child processes started by these assemblies inherit the cleared environment. A future scenario that checks environment-driven OTLP export from a spawned host must therefore set the variable on `ProcessStartInfo.Environment` and point it at its own collector; it must not rely on the runner's value. Proved by `AmbientTelemetryIsolationTests` (shared implementation and the `OpaNet.Designer.Host.Tests` hook; plan scenarios "Clearing the ambient environment removes only OTLP variables" and "Runner OTLP variables do not reach the designer host") and by the `acceptance-test-host-project.feature` scenario "Runner OTLP variables do not reach the in-process host" (the `OpaNet.E2E.Tests` hook; plan scenario "The OpaNet.E2E.Tests module initializer isolates its host", proof `service:designer-host`).
- [ ] Verify on `windows-latest` and `ubuntu-latest` that a plain `dotnet test OpaNet.sln` honours both project-level filters at solution level (0 acceptance tests executed, 0 skipped; 0 `ci-only` UnitTest methods executed); if either OS ignores a property, commit `acceptance.runsettings` beside that project with the same filter, wired through `RunSettingsFilePath` (R-3), and record which path was taken for each project in the H0 evidence record.
- [ ] Confirm a command-line `--filter` overrides the project filter (global property) for both projects: `--filter "TestCategory=active&TestCategory=ci-only"` on `OpaNet.Acceptance.MsTest` and `--filter "TestCategory=ci-only"` on `OpaNet.Acceptance.UnitTest` (both used by `acceptance-process`, Stage 6.8), and `--filter "TestCategory=active&TestCategory=off-gate"` for the manual `off-gate` run (AD-8), and the stage rehearsal filter `--filter "TestCategory=stage-hN&TestCategory=gate"` used by every switch-on stage; document the commands in `tests/bdd/README.md`.

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: Generated suites compile on MSTest 3.6.4 -- Given the MsTest project built in Release, When `GeneratedSuitesTests` reflects over the loaded `OpaNet.Acceptance.Suites` namespace and the loaded `Microsoft.VisualStudio.TestTools.UnitTesting` assembly, Then it finds exactly 30 `Suite_*` classes and the MSTest framework assembly version is 3.6.4 [proof: in-process; deps: none -- reflection over loaded assemblies; package restore is a build step]
- [ ] Scenario: Every generated method carries its effective tags as categories -- Given the generated `Suite_01` class (suite tags `opanet, ts_01, rego, language`), When `GeneratedSuitesTests` reads the `TestCategory` attributes of `REGO-001`, Then the set contains `opanet`, `ts_01`, `rego`, `language`, `REGO-001`, `in-process`, `gate` and `cover` [proof: in-process; deps: none -- reflection over the loaded generated assembly]
- [ ] Scenario: Plain gate run executes exactly the switched-on acceptance tests and skips none -- Given the generated test methods carrying the `active` category are exactly those of the cases of the stages `closed` in `tests/bdd/stages.yaml` (none at H0 closure; D-19), When `dotnet test OpaNet.sln -c Release --logger trx --results-directory TestResults` runs, Then the TRX for `OpaNet.Acceptance.MsTest.dll` reports total equal to the number of those methods that also carry `gate` (the gate set; `ci-only` and `off-gate` methods are not selected), notExecuted 0, and the rest of the gate reports 0 failed, on both `ubuntu-latest` and `windows-latest` [proof: service:vstest-trx; deps: TRX written by the `build-and-test` `dotnet test` step on both OS legs]
- [ ] Scenario: Plain gate run excludes ci-only unit tests -- Given `CiOnlyFilterCanaryTests` committed with `[TestCategory("ci-only")]` and `OPANET_ACCEPTANCE_PROCESS` unset on the gate, When `dotnet test OpaNet.sln -c Release --logger trx` runs on both OS legs, Then the TRX for `OpaNet.Acceptance.UnitTest.dll` contains no result for `CiOnlyFilterCanaryTests` and 0 failed [proof: service:vstest-trx; deps: TRX written by the `build-and-test` `dotnet test` step on both OS legs]
- [ ] Scenario: Clearing the ambient environment removes only OTLP variables -- Given `OTEL_EXPORTER_OTLP_ENDPOINT=localhost:4317`, a lower-case `otel_exporter_otlp_traces_endpoint` and `OTEL_SERVICE_NAME` set in the test process environment, When `AmbientTelemetryIsolationTests` calls `AmbientOtlpEnvironment.Clear` without starting any host, Then both OTLP variables are absent from `Environment.GetEnvironmentVariables()` and `OTEL_SERVICE_NAME` keeps its value [proof: in-process; deps: none -- reads and writes only the test process's own environment block; no host is started]
- [ ] Scenario: Runner OTLP variables do not reach the designer host -- Given the same three variables set and then removed by `AmbientOtlpEnvironment.Clear`, When `AmbientTelemetryIsolationTests` in `OpaNet.Designer.Host.Tests` starts a `DesignerHostFactory` on `TestServer`, Then `/healthz` returns 200, the host's configuration has no `OTEL_EXPORTER_OTLP_ENDPOINT`, and `HostTelemetry.ExportedSignals` is `(false, false)`. A control test that skips `Clear` sees the ambient value in the host's configuration [proof: service:designer-host; deps: `DesignerHostFactory` on `TestServer` (in memory, no socket, architecture 9.2 C9), started by the test itself on both gate legs]
- [ ] Scenario: The OpaNet.E2E.Tests module initializer isolates its host -- Given `tests/Features/harness-IMPLEMENT-E2E-USING-/harness-foundation-h0/acceptance-test-host-project.feature` with the three variables set, When the scenario finds that assembly's `[ModuleInitializer]` calling `AmbientOtlpEnvironment.Clear`, runs the initializer itself instead of calling `Clear` directly, and starts the host on `TestServer`, Then the OTLP variables are gone, `/healthz` returns 200, the host's configuration has no `OTEL_EXPORTER_OTLP_ENDPOINT`, and `HostTelemetry.ExportedSignals` is `(false, false)` [proof: service:designer-host; deps: `DesignerHostFactory` on `TestServer` (in memory, no socket, architecture 9.2 C9), started by the scenario itself on both gate legs]

## Stage 1.2: Per Case Lifecycle Actions

### Implementation Steps
- [ ] Declare `case.begin` (capture `case`) and `case.end` (captures `disposed`, `leaks`) in `tests/bdd/schema/actions.catalog.yaml` through the Suite Authoring extension's *Declare action*, and regenerate `suite.schema.json` and `suite.schema.md` with its `Build-Schema.ps1` at release 0.8.1 (HC-15, R-10); the catalog becomes 56 actions.
- [ ] Register `["case.begin"]` and `["case.end"]` in `OpaNetExtension.Handlers` (one `["name"] = OpaNetActions.Handler,` line each, HC-15) and add `tests/bdd/bindings/dotnet/OpaNet.Acceptance/OpaNetActions.Case.cs`.
- [ ] Add `CaseKey(Suite, Case, ExamplesRow)` (from `ActionRequest.Ref`, AD-5) and `AcceptanceRun` in namespace `OpaNet.Acceptance.Hosting`, returned from `OpaNetExtension.Start(...)` as `RunState.State` with `RepoRoot`, `PackagesDir`, `FsRoot` and the `Cases` dictionary (architecture 3.4); verify the runtime hands it back as `ActionRequest.State`, else fall back to a process-static `AcceptanceRun.Current` set in `Start` (AD-4, A-2).
- [ ] Add `AcceptanceCase` (never `CaseContext`, which collides with `Bdd.Suite.Execution.CaseContext`, AD-3) and `ResourceStack` (LIFO async disposal; names of resources still running at disposal are reported as `leaks`).
- [ ] Implement the `case.begin` and `case.end` handlers: `case.begin` creates the `AcceptanceCase` for the `CaseKey` and fails if one already exists; `case.end` disposes in reverse order, removes the case, and throws `ActionException.Failed` listing every leak (HC-11); workspace deletes retry a bounded number of times on Windows file locks (R-8).
- [ ] Add `ExecutionJournal`: when `OPANET_ACCEPTANCE_JOURNAL` is set, `case.begin` appends `{ "suite", "case", "row" }` as one JSON line and flushes under a lock before returning (architecture 3.7).
- [ ] Add `OpaNetActions.Implemented` (a static set read by the guard) containing only `case.begin` and `case.end`.
- [ ] Add `beforeEach: [{ action: case.begin }]` and `afterEach: [{ action: case.end }]` to suites `01-rego-language.yml` through `15-webassembly.yml` (no suite-level `teardown`, AD-2).
- [ ] Add the same hooks to suites `16-command-line-interface.yml` through `30-fuzz-and-regression-testing.yml`.
- [ ] Add `CaseLifecycleTests` to `OpaNet.Acceptance.UnitTest`, including a deliberately failing in-memory suite run through the runtime's `SuiteSession` to prove `afterEach` runs after a failed step (A-3).

### Dependencies
- phase-harness-foundation-h0/stage-acceptance-test-host-project

### Test Scenarios
- [ ] Scenario: case.end disposes resources in reverse order -- Given an `AcceptanceCase` with three registered fake resources A, B, C, When `case.end` runs, Then the disposal log is C, B, A and the capture is `{ disposed: 3, leaks: [] }` [proof: in-process; deps: none]
- [ ] Scenario: case.end fails the case when a resource is still running -- Given a fake background resource that reports itself running after disposal, When `case.end` runs, Then it throws `ActionException.Failed` whose message names the resource and the capture lists it in `leaks` [proof: in-process; deps: none]
- [ ] Scenario: Cleanup still runs after a failing step -- Given an in-memory suite whose only case has a failing `core.assert` step between the hooks, When it runs through `SuiteSession`, Then the case is reported failed, `case.end` executed, and `AcceptanceRun.Cases` is empty afterwards [proof: in-process; deps: none -- in-memory suite text, no file read]
- [ ] Scenario: Examples rows get separate case contexts -- Given a case with three examples rows, When each row calls `case.begin`, Then three distinct `CaseKey`s with `ExamplesRow` 0, 1, 2 exist and a second `case.begin` for row 1 fails [proof: in-process; deps: none]
- [ ] Scenario: Journal records one line per case.begin -- Given `OPANET_ACCEPTANCE_JOURNAL` pointing into a `TempDirFixture`, When two cases begin, Then the file holds exactly two JSON lines with their suite, case and row [proof: service:local-fs; deps: TempDirFixture under the OS temp dir, available on every gate runner]

## Stage 1.3: Ledger Tool and Case Tagging

### Implementation Steps
- [ ] Add the `ledger` verb (`apply`, `check`, `report`) to `tests/bdd/bindings/dotnet/OpaNet.Acceptance.Cli/Program.cs` in front of `Runner.Run`, invoked as `suiterun ledger ...` (AD-6). `suiterun` is the CLI's assembly name (`OpaNet.Acceptance.Cli.csproj`), as in `tests/bdd/README.md`; there is no separate `opanet-acceptance` executable.
- [ ] Add `ledger report --stage <id> --assume-closed`, the pre-candidate HC-26 preflight: it evaluates the provider rule for the cases of `<id>` as if `<id>` alone were `closed`, reporting (a) every used action missing from `OpaNetActions.Implemented` (the static set introduced by Stage 1.2, a declared dependency of this stage) and (b) every provider stage other than `<id>` that is not `closed`; without `--assume-closed` the report applies HC-26 to the committed `stages.yaml` unchanged, which is the full check the closing candidate must pass.
- [ ] Implement `TagSet` parsing by vocabulary (architecture 3.1: catalog id, priority, scenario ids, tier, gating, coverage, exactly one vote, stage, switch), replacing the "vote is the last tag" assumption.
- [ ] Implement node-span rewriting: locate each case's `tags` node with `SuiteDocument.At(pointer)` and rewrite that span only, leaving every other byte of the suite unchanged, including the five wrapped flow sequences (API-023, BND-010, CLI-003, SEC-024, CPT-014; F-8).
- [ ] Create `tests/bdd/stages.yaml` (architecture 3.2) with `stage-h0` to `stage-h7` and every `stage-pg-NN` of source plan 7.2; fields `id`, `kind`, `status: open`, `closedIn: null`, `needs` (H1 needs H0; H2, H3, H4, H6 need H1; H5 needs H3; each PG stage needs the harness stages of source plan 7.2), `owes`, and `provides` (the actions whose handler the stage makes real, HC-26).
- [ ] Implement harness-stage derivation in `ledger apply`: a Cover/Merge case gets the latest provider stage of the actions it uses (H1 < ... < H6, `core.*`/`wait`/`case.*` = H0), a `ci-only` case no earlier than H5 (HC-21), and a product stage when its id is listed for a PG stage in source plan 7.2; Defer and Out cases get no stage tag.
- [ ] Run `ledger apply` on suites 01 to 15: every case gets `pending`, every Cover/Merge case its stage tag, appended after the vote tag.
- [ ] Run `ledger apply` on suites 16 to 30 with the same rules.
- [ ] Run `ledger report` and reconcile it with source plan 7.1 (per suite and per stage: H1 29, H2 58, H3 39, H4 40, H5 14, H6 10, product 142, Defer 72, Out 287; 691 total); fill `owes` in `stages.yaml`; list any difference with its cause in the PR description and correct source plan 7.1 to match in the same PR (A-6; the H0 differences are DEP-010/DEP-017 H6 to H3, AUTH-013/AUTH-014 H2 to H6, FUZ-005 H5 to H3).
- [ ] Add `LedgerTests` to `OpaNet.Acceptance.UnitTest` covering tag parsing, byte-preserving rewrite, stage derivation and `owes` reconciliation.
- [ ] Update `tests/bdd/README.md`: add the `stage` and `switch` tag rows and replace "the vote is the last tag" with "exactly one vote tag" (AD-6).

### Dependencies
- phase-harness-foundation-h0/stage-acceptance-test-host-project
- phase-harness-foundation-h0/stage-per-case-lifecycle-actions

### Test Scenarios
- [ ] Scenario: Rewrite preserves every other byte -- Given an in-memory suite string with comments, CRLF line ends and a wrapped `tags:` flow sequence, When `ledger apply` adds `pending` and `stage-h1` to one case, Then the output differs from the input only inside that case's `tags` span [proof: in-process; deps: none -- in-memory strings]
- [ ] Scenario: Stage derivation follows the latest provider -- Given an in-memory Cover case using `engine.build`, `golden.compare` and `cli.run`, When the stage is derived, Then it is `stage-h3`; and a Cover case tagged `ci-only` using only `engine.*` derives `stage-h5` [proof: in-process; deps: none]
- [ ] Scenario: Committed suites carry well-formed ledger tags -- Given the checked-out `tests/bdd/suites/*.yml`, When `LedgerTests` parses every case, Then each has exactly one vote tag and exactly one `pending` switch tag, every Cover/Merge case has exactly one stage tag, and Defer/Out cases have none [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: Owed counts mirror the source-plan ledger -- Given the checked-out suites and `tests/bdd/stages.yaml`, When `LedgerTests` counts stage tags, Then each stage's count equals its `owes` and the harness totals are 29/58/39/40/14/10 before the split, matching the reconciled source plan 7.1 [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: Pre-close report exempts only the stage under closure -- Given in-memory `stages.yaml` with `stage-h3` closed and `stage-h2` and `stage-h4` open, and a `stage-h4` case using `host.start` (provided by H4), `cli.run` (H3) and `conformance.run` (H2), all in `OpaNetActions.Implemented`, When `ledger report --stage stage-h4 --assume-closed` runs, Then it reports exactly one violation, `conformance.run` with open provider `stage-h2`; and without `--assume-closed` it also reports `host.start` with open provider `stage-h4` [proof: in-process; deps: none]

## Stage 1.4: Scope Gated Case Split

### Implementation Steps
- [ ] Split the nine policy-management cases in `tests/bdd/suites/06-policy-management.yml` (POL-001, POL-002, POL-004, POL-005, POL-006, POL-007, POL-010, POL-011, POL-012): move every OPA-server policy API step (PAR-SRV-04) and the POL-011 `load.run` steps into new cases tagged `out` with no stage tag, whose first step is `core.skip` citing the ruling decision; keep each in-scope remainder under its original id (ID-10, IS-H0-5).
- [ ] Split DAT-017 (`07-data-management.yml`), SDK-014 (`14-go-sdk.yml`), OBS-019 (`24-observability.yml`) and CMP-024 (`03-compiler.yml`) the same way (server data API, Go-SDK plugin reconfiguration, server explain output, Wasm compile target).
- [ ] Split BND-010 and BND-026 (`09-bundle-management.yml`), WASM-013 (`15-webassembly.yml`), SEC-015 (`18-security.yml`) and DEP-016 (`26-deployment-lifecycle.yml`) the same way (status/discovery plugins, Wasm target run, control-plane plugin part).
- [ ] Re-derive each remainder's tier and gating tags from its remaining steps (BND-010 moves to H5 if it still needs `ci-only` once `server.start` is gone, tech-spec 3.3).
- [ ] Re-run `ledger apply` on the nine touched suites so the remainders take the tech-spec 3.3 stages (provisional: H1 +4 POL-006/007/012, SDK-014; H3 +3 DAT-017, OBS-019, CMP-024; H4 +8 POL-001/002/004/005/010/011, DEP-016, BND-010; H5 +1 WASM-013; BND-026 and SEC-015 to `stage-pg-21`); a remainder with nothing in scope goes back to the vote and counts drop accordingly.
- [ ] Update `owes` in `tests/bdd/stages.yaml` and the totals (provisional 709 cases: 206 harness, 126 product, 72 Defer, 305 Out); show any difference from tech-spec 3.3 in the PR description. Keep `stage-pg-25`, `stage-pg-28`, `stage-pg-29` and `stage-pg-32` in `stages.yaml` with `owes: 0`, `cases: []` and a comment citing ID-10 (D-9); do not delete them.
- [ ] Update `docs/test-scenarios/coverage-map.md` and the section 7 tables of `docs/test-scenarios/implementation.md` for the split ids in the same PR (R-11).
- [ ] Extend `LedgerTests` with the PF-4.0 split rules and run `suiterun lint --binding-check --binding csharp --strict` until clean.

### Dependencies
- phase-harness-foundation-h0/stage-ledger-tool-and-case-tagging
- phase-harness-foundation-h0/stage-per-case-lifecycle-actions

### Test Scenarios
- [ ] Scenario: No split remainder reaches an out-of-scope action -- Given the 18 split case ids and the checked-out suites, When `LedgerTests` scans each remainder's steps, Then none uses `server.*`, `container.*` or `load.run` and each remainder carries exactly one stage tag [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: Every gated part is a separate out case -- Given the checked-out suites, When `LedgerTests` finds the cases created by the split, Then each has vote `out`, no stage tag, switch `pending` and a first step `core.skip` [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: Ledger totals after the split match stages.yaml -- Given the checked-out suites and `tests/bdd/stages.yaml`, When `ledger check` runs inside `LedgerTests`, Then the harness `owes` sum equals the tag-derived count (206 provisional) and every stage's `owes` equals its tag count [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: Lint stays clean after the split -- Given the checked-out suites and schema, When `suiterun lint --binding-check --binding csharp --strict` runs, Then it reports 0 errors and 0 warnings [proof: service:repo-tree; deps: `actions/checkout` working tree; `suiterun` built from `OpaNet.Acceptance.Cli` in the same gate run]

## Stage 1.5: Acceptance Guards and Hygiene Scanner

### Implementation Steps
- [ ] Add `GuardRules` (pure functions over in-memory documents) to `OpaNet.Acceptance.UnitTest`: catalog actions = registered actions = schema actions; every action used by an `active` case is in `OpaNetActions.Implemented`; every `active` case's stage is `closed`; a closed stage has no open `needs` stage; every action used by an `active` case has a closed provider stage (HC-26); tag grammar (3.1); every suite has the `case.begin`/`case.end` hooks; no suite-level `teardown` (AD-2); `closedIn` matches `^pr-[0-9]+$` iff closed; a `closed` harness stage has no case of that stage still `pending` (activation and closure land together in one closing candidate, never in separate merges); every `testdata/` path named by a `fixture.copy` `from` of an `active` case exists in the checkout.
- [ ] Add a reflection rule over the `OpaNet.Acceptance.UnitTest` assembly: every `[TestClass]` whose name ends in `IntegrationTests`, and `CiOnlyFilterCanaryTests`, carries `[TestCategory("ci-only")]`, so the project filter of Stage 1.1 keeps them off the gate.
- [ ] Add a rule that the `OpaNet.Acceptance.MsTest` assembly carries no `ParallelizeAttribute` (AD-12, HC-10).
- [ ] Add `AcceptanceGuardTests` applying `GuardRules` to the committed catalog, `suite.schema.json`, `suites/*.yml` and `stages.yaml`, located through a `RepoPath` helper that walks up to `OpaNet.sln`.
- [ ] Have `AcceptanceGuardTests` run `suiterun lint --binding-check --binding csharp --strict` and fail on any finding (closing rule step 3).
- [ ] Have `AcceptanceGuardTests` write the pending count per stage to the test log (`TestContext.WriteLine`) on every run.
- [ ] Build `AcceptanceExpected.Build(selection)` in `tests/bdd/bindings/dotnet/OpaNet.Acceptance.Cli/Ledger/AcceptanceExpected.cs` (referenced by `OpaNet.Acceptance.UnitTest`; schema `opanet-acceptance-expected/v1` with `selection`, `headSha`, `ledgerCases`, `expectedCaseRows`, `expectedTrxTests`): `selection` is `gate`, `ci-only` or `off-gate`, and ONE predicate (`active` plus the selection tag) projects all three sets -- `ledgerCases` counts the selected ledger cases, `expectedCaseRows` has `max(1, examples.Count)` rows per selected case, `expectedTrxTests` is reflection over generated methods carrying `active` and the selection tag; assert a 1:1 count per `(suite, case)`. `AcceptanceGuardTests` builds the `gate` selection with `headSha` from `HeadSha.FromProcess()` (next step; never `GITHUB_SHA` directly) and attaches it as `acceptance-expected.json` with `TestContext.AddResultFile` (architecture 3.7); non-gate selections are produced by the `expected` verb of Stage 6.7.
- [ ] Add `HeadSha` in `tests/bdd/bindings/dotnet/OpaNet.Acceptance.Cli/Ledger/HeadSha.cs` implementing D-12: `Resolve(Func<string, string?> getEnv, Func<string, string?> readFile, Func<string?> gitHead)` returns `pull_request.head.sha` from the `GITHUB_EVENT_PATH` JSON when `GITHUB_EVENT_NAME` is `pull_request` (throwing `InvalidOperationException` naming the path when the file or field is missing), else `GITHUB_SHA`, else `gitHead()`, else `null`; `FromProcess()` binds the real environment, `File.ReadAllText` and `git rev-parse HEAD` (a failed or missing `git` yields `null`). Add `HeadShaTests` to `OpaNet.Acceptance.UnitTest`, and change the `tests/bdd/README.md` sentence "`headSha` is taken from `GITHUB_SHA` (on a pull request that is the merge commit)" to state the D-12 order and that `headSha` is the PR head commit.
- [ ] Add the handler shape-test helper `CatalogShape.AssertMatches(action, OrderedMap)` reading the embedded copy of `actions.catalog.yaml` (ID-7), and apply it to `case.begin` and `case.end`.
- [ ] Add `HygieneScanner` to `tests/OpaNet.TestFixtures` (AD-9): flags `DateTime.Now`/`UtcNow`, `DateTimeOffset.Now`, `Environment.TickCount`, unseeded `new Random()`, `Dns.*`, non-loopback binds and fixed ports in test sources, with an explicit allow-list file.
- [ ] Add `TestHygieneTests` to `tests/OpaNet.Syntax.Tests` beside `WorkflowGuardTests`, scanning every test project including `OpaNet.Acceptance`, `OpaNet.Acceptance.MsTest` and `OpaNet.Acceptance.UnitTest`; fix or allow-list (with reason) every existing finding (F-6).

### Dependencies
- phase-harness-foundation-h0/stage-per-case-lifecycle-actions
- phase-harness-foundation-h0/stage-scope-gated-case-split

### Test Scenarios
- [ ] Scenario: Guard rejects an active case that reaches a stub -- Given in-memory documents where an `active` case uses `server.start`, which is not in `OpaNetActions.Implemented`, When `GuardRules` evaluates them, Then it reports the case id and the action [proof: in-process; deps: none]
- [ ] Scenario: Guard rejects an active case of an open stage and a suite-level teardown -- Given in-memory documents with an `active` case tagged `stage-h1` while `stage-h1` is `open`, and a suite declaring `teardown`, When `GuardRules` evaluates them, Then both violations are reported [proof: in-process; deps: none]
- [ ] Scenario: Guard rejects an active case whose action provider is open -- Given in-memory `stages.yaml` with `stage-h4` closed and `stage-h3` open, and an `active` `stage-h4` case using `cli.run`, When `GuardRules` evaluates them, Then the HC-26 violation names `cli.run` and `stage-h3` [proof: in-process; deps: none]
- [ ] Scenario: Guard rejects an active case copying a missing fixture -- Given in-memory documents with an `active` case whose `fixture.copy` `from` is `testdata/fuzz/parser/nosuch.txt` and an in-memory file set without it, When `GuardRules` evaluates them, Then it reports the case id and the path [proof: in-process; deps: none -- in-memory file set]
- [ ] Scenario: Guard rejects split activation and closure -- Given in-memory documents where `stage-h1` is `closed` with `closedIn: pr-40` but one `stage-h1` case is still `pending`, When `GuardRules` evaluates them, Then it reports the stage and the pending case id [proof: in-process; deps: none]
- [ ] Scenario: Integration test classes stay ci-only -- Given the loaded `OpaNet.Acceptance.UnitTest` assembly plus an in-memory type list containing a `FooIntegrationTests` class without the category, When the reflection rule runs, Then the committed assembly yields 0 findings and the in-memory list yields 1 finding naming `FooIntegrationTests` [proof: in-process; deps: none -- reflection over a loaded assembly]
- [ ] Scenario: Selection projects every expected field -- Given in-memory suites with an `active`+`gate` case with 2 examples rows, an `active`+`ci-only` case with 3 rows and a `pending`+`ci-only` case, plus an in-memory generated-method list for the two active cases, When `AcceptanceExpected.Build("ci-only")` and `Build("gate")` run, Then `ci-only` yields `ledgerCases` 1, 3 `expectedCaseRows` and 3 `expectedTrxTests`, all of the ci-only case, and `gate` yields 1, 2 and 2, all of the gate case [proof: in-process; deps: none]
- [ ] Scenario: Expected set expands examples rows -- Given an in-memory `active`+`gate` case with five examples rows and one without examples, When `AcceptanceExpected` is built, Then `expectedCaseRows` has 6 entries and `ledgerCases` is 2 [proof: in-process; deps: none]
- [ ] Scenario: headSha is the PR head on a pull_request run -- Given injected variables `GITHUB_EVENT_NAME=pull_request`, `GITHUB_SHA=mmm000` (the merge commit), `GITHUB_EVENT_PATH=/e.json`, an injected file reader returning `{"pull_request":{"head":{"sha":"hhh111"}}}` for `/e.json`, and a `gitHead` returning `mmm000`, When `HeadSha.Resolve` runs, Then it returns `hhh111`; with the reader returning `{}` it throws naming `/e.json` instead of returning `mmm000` [proof: in-process; deps: none -- injected environment, reader and git delegate]
- [ ] Scenario: headSha falls back on push and on a workstation -- Given injected `GITHUB_EVENT_NAME=push` and `GITHUB_SHA=ppp222`, and separately no GitHub variables and a `gitHead` returning `www333`, and separately neither, When `HeadSha.Resolve` runs, Then it returns `ppp222`, `www333` and `null` respectively, and the event file reader is never called [proof: in-process; deps: none -- injected environment, reader and git delegate]
- [ ] Scenario: Guards pass over the committed tree -- Given the checked-out catalog, schema, suites and `stages.yaml`, When `AcceptanceGuardTests` runs, Then catalog, registrations and schema each list the same 56 actions, lint is clean and the pending count per stage is logged [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: Hygiene scanner flags the real clock -- Given an in-memory source string calling `DateTime.UtcNow` in a test method, When `HygieneScanner.ScanSources` runs, Then it returns one finding with the file and line [proof: in-process; deps: none]
- [ ] Scenario: Every test project is hygienic -- Given the checked-out `tests/**` sources, When `TestHygieneTests` runs `HygieneScanner.Scan(repoRoot, ...)`, Then there are 0 findings outside the allow-list and the three acceptance projects are in the scanned set [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]

## Stage 1.6: Gate Execution Identity Check

### Implementation Steps
- [ ] Add `scripts/verify-acceptance-run.ps1 -ResultsDirectory <dir>` implementing architecture 2.13 rules 1-4: journal set = `expectedCaseRows`; TRX `(className, testName)` set of the `OpaNet.Acceptance.MsTest.dll` results = `expectedTrxTests`; no missing, unexpected or duplicate entry in either; all `Passed`, `notExecuted = 0`, `failed = 0`; TRX count = journal count; distinct journal `(suite, case)` = `ledgerCases`; print a `RunVerification` JSON and exit non-zero on any violation.
- [ ] Add `scripts/tests/verify-acceptance-run.Tests.ps1` (Pester) with sample TRX, journal and `acceptance-expected.json` files under `TestDrive:` covering pass, equal-count-wrong-subset, duplicate, missing, unexpected, failed and not-executed inputs, and add it to the existing `Invoke-Pester` step of `build.yml` beside `verify-packages.Tests.ps1`.
- [ ] Change the `build-and-test` job in `.github/workflows/build.yml`: the `dotnet test` step gains `--logger trx --results-directory TestResults` and `OPANET_ACCEPTANCE_JOURNAL: TestResults/acceptance-executed.jsonl`; add the step `pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults` after it; no `continue-on-error` (HC-6).
- [ ] Extend `tests/OpaNet.Syntax.Tests/WorkflowGuardTests.cs`: the gate test step carries the TRX logger and journal variable, the verification step follows it, and no workflow sets `OPANET_CAPTURE_BASELINES`.

### Dependencies
- phase-harness-foundation-h0/stage-per-case-lifecycle-actions
- phase-harness-foundation-h0/stage-acceptance-guards-and-hygiene-scanner

### Test Scenarios
- [ ] Scenario: Verifier rejects an equal-count wrong subset -- Given a sample expected set {A, B} and a TRX plus journal containing {A, C}, When the Pester test runs `verify-acceptance-run.ps1`, Then it exits non-zero and reports `missing: [B]`, `unexpected: [C]` [proof: service:local-fs; deps: Pester `TestDrive:` temp directory on the runner]
- [ ] Scenario: Verifier rejects duplicates and not-executed results -- Given a journal listing case A twice and a TRX with `notExecuted = 1`, When the verifier runs, Then it exits non-zero naming the duplicate and the not-executed count [proof: service:local-fs; deps: Pester `TestDrive:` temp directory on the runner]
- [ ] Scenario: Workflow rules for the verification step -- Given an in-memory `build.yml` string whose `dotnet test` step lacks `--logger trx`, When the `WorkflowGuardTests` rule function evaluates it, Then it fails naming the missing logger [proof: in-process; deps: none]
- [ ] Scenario: Gate run verifies the active set of the closed stages -- Given the committed workflow and the `active` cases being exactly the cases of the stages `closed` in `tests/bdd/stages.yaml` (none at H0 closure; D-19), When `build-and-test` runs on both OS legs, Then `verify-acceptance-run.ps1` prints `ledgerCases` equal to the number of those cases that also carry `gate` (the gate set of D-19, as `AcceptanceExpected.Build("gate")` counts it), and journal and TRX counts equal to their expanded test methods, with empty `missing`, `unexpected`, `duplicates`, `failed` and exits 0 [proof: service:vstest-trx; deps: TRX and journal written by the `build-and-test` `dotnet test` step in the same job]

## Stage 1.7: Process Rules and H0 Closure

### Implementation Steps
- [ ] Add the product-stage switch-on checklist to `.github/PULL_REQUEST_TEMPLATE.md` (HD-10): a PR completing `PG-NN` is a single closing candidate that flips every `stage-pg-NN` case to `active` with `suiterun ledger apply --activate stage-pg-NN --closed-in pr-<number>` (Stage 1.8), implements any stub those cases reach, closes `stage-pg-NN` in `stages.yaml` in the same PR (the same command writes it), and merges only with the gate (and `acceptance-process` when a `ci-only` case is activated) green on that PR's head commit, as recorded in the PR body by `scripts/finalize-closing-pr.ps1 -Phase PreMerge` (D-13), with `closedIn` checked against the PR number (D-14); the same rule applies to the harness switch-on stages.
- [ ] Add the same rule to `CLAUDE.md`, plus the new projects (`OpaNet.Acceptance.MsTest`, `OpaNet.Acceptance.UnitTest`) under Project Structure and the acceptance commands (`ledger report`, filtered `dotnet test`) under Build Commands.
- [ ] Add a `ProcessTextGuardTests` rule to `AcceptanceGuardTests` asserting the PR template and `CLAUDE.md` contain the `stage-pg-NN` switch-on rule, so the text cannot silently disappear.
- [ ] Update the `tests/bdd/README.md` status section from "specified, not implemented" to the running harness description (test host, tags, guard, how a case switches on).
- [ ] In the same H0 closing-candidate PR, first reopen `stage-h0` (D-15): one commit sets it back to `status: open`, `closedIn: null` in `tests/bdd/stages.yaml`, changes nothing else, and passes `suiterun ledger check`. Then close it with `suiterun ledger apply --activate stage-h0 --closed-in pr-<number>` (Stage 1.8). Before the PR exists, `<number>` is the D-14 predicted number; after the PR is created, the PR creator corrects it with `finalize-closing-pr.ps1 -PullRequest <n> -Phase PreMerge -FixClosedIn` (D-14), which is not part of this step. Write the H0 evidence record (architecture 3.6) to `.forge/pr-description.md` (D-7), including the filter path taken for each project (project property or `.runsettings`), the final split-remainder assignment (H0 activates no case), the reversal of the #96 closure (D-15: #96, push run 48137095022, merge commit `7ea4161`), and the `gate-evidence` placeholder block for the CI fields (D-13).
- [ ] Before the PR exists, run the local part of the closing rule on the stage owner's OS and record its output in `.forge/pr-description.md`: `dotnet test OpaNet.sln` (0 failed, 0 unclassified skipped), `npm ci && npm test` in `web/designer`, lint clean, `AcceptanceGuardTests` passing. The four-leg run on `headSha` (Debug and Release on `ubuntu-latest` and `windows-latest`, `verify-acceptance-run.ps1` passing), `gateRuns[]` and `gateDurations[]` (HC-25) are recorded after the PR's CI by `finalize-closing-pr.ps1 -Phase PreMerge` before merge, and `mergeCommit`/`mainGateRun` by `-Phase PostMerge` after merge, both run by the PR creator and merger (D-13).

### Dependencies
- phase-harness-foundation-h0/stage-acceptance-guards-and-hygiene-scanner
- phase-harness-foundation-h0/stage-gate-execution-identity-check
- phase-harness-foundation-h0/stage-scope-gated-case-split
- phase-harness-foundation-h0/stage-ledger-case-activation
- phase-harness-foundation-h0/stage-closing-pr-finalization-tooling
- phase-harness-foundation-h0/stage-h0-gate-recovery

### Test Scenarios
- [ ] Scenario: Process text is guarded -- Given the checked-out `.github/PULL_REQUEST_TEMPLATE.md` and `CLAUDE.md`, When `ProcessTextGuardTests` runs, Then both contain the `stage-pg-NN` switch-on rule [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: closedIn must match closure -- Given an in-memory `stages.yaml` where a stage that is `open` and that no closed stage needs (`stage-h0` before H1 closes, `stage-h2` from Stage 2.4 on; D-19) has `closedIn: pr-12`, When `GuardRules` evaluates it, Then it reports exactly that one inconsistency [proof: in-process; deps: none]
- [ ] Scenario: H0 closes with the gate green -- Given the checked-out `stages.yaml` with `stage-h0` closed and the `active` cases being exactly the cases of the closed stages (D-19), When `build-and-test` runs on all four legs, Then 0 tests fail, the acceptance TRX reports as many executed tests as the `gate`-tagged part of those cases expands to (the gate set of D-19; 0 at H0 closure) and 0 not-executed, and `verify-acceptance-run.ps1` exits 0 [proof: service:vstest-trx; deps: TRX and journal from the `build-and-test` job on `ubuntu-latest` and `windows-latest`, Debug and Release]

## Stage 1.8: Ledger Case Activation

### Implementation Steps
- [ ] Add `LedgerRules.Activate(LedgerSuite suite, string stageId, List<string> errors)` in `tests/bdd/bindings/dotnet/OpaNet.Acceptance/Ledger/LedgerRules.cs`. It replaces the `pending` switch tag with `active` for every case whose stage tag equals `stageId`, using the existing node-span rewrite (Stage 1.3), so only that tag changes and every other byte is kept. A case already `active` is left alone, so `Activate` itself is idempotent (the command-level rerun contract is in the `LedgerCommand` step below). Cases without that stage tag are never touched: Defer, Out, other stages, and cases moved away by a reviewed HC-23 ledger change. `Rewrite` keeps its current behaviour (an existing `active` is kept, `pending` is never removed).
- [ ] Add `StageLedger.WithClosed(string stageId, string closedIn)` in `Ledger/StageLedger.cs`. It rewrites only that stage's `status: open` to `status: closed` and `closedIn: null` to `closedIn: <value>`, keeping every other byte. It rejects (throws `InvalidOperationException`) a `closedIn` that does not match `^pr-[0-9]+$` and a stage that is already `closed` with a **different** `closedIn`. A stage already `closed` with the **same** `closedIn` is a repeat of the same closure: the text is returned unchanged.
- [ ] Extend `LedgerCommand` (`Ledger/LedgerCommand.cs`): parse `--activate <stage-id>` and `--closed-in pr-<number>` in `Options.Parse`, and update `UsageText`. `apply --activate` needs `--closed-in`, because `ledger check` rejects an `active` case under an open stage. It must not be combined with suite file arguments or with `--stage`/`--assume-closed`, and it exits 2 (usage) for a stage id missing from `stages.yaml`. The order is: (1) run `LedgerReport.Preflight(suites, ledger, stageId, assumeClosed: true, OpaNetActions.Implemented)`; on any violation, print the violations and exit 1 with nothing written; (2) apply `Activate` to every suite and `WithClosed` to the ledger in memory; (3) run `LedgerReport.Check` on the result and exit 1 with nothing written if it reports anything; (4) write the changed suites and `stages.yaml`, or with `--dry-run` only print them. The output lists each activated case id and ends with `ledger apply --activate <id>: <n> case(s) activated, stage closed in pr-<number>`. **Rerun contract:** a rerun with the same `--closed-in` on a stage that is already closed with that value is allowed (for example after rebasing the candidate). It still runs the preflight and the check, activates any case of the stage that is still `pending`, writes only files whose text changed, and exits 0; when nothing changed it prints `ledger apply --activate <id>: 0 case(s) activated, stage already closed in pr-<number>`. A run whose `--closed-in` differs from the stage's recorded `closedIn` exits 1 with nothing written. Tests call the existing `LedgerCommand.Run(args, output, error, implemented)` overload with an injected implemented-action set, so no test depends on which handlers the checkout has implemented at the time. It works for harness and product stages alike, so the HD-10 `stage-pg-NN` rule (Stage 1.7) uses the same command.
- [ ] Add `LedgerActivationTests` to `OpaNet.Acceptance.UnitTest` covering the scenarios below: byte preservation, `Activate` idempotence, untouched non-stage cases, the `WithClosed` repeat and conflict rules, preflight refusal with nothing written, the command-level rerun contract, the `--closed-in` requirement and format, the unknown-stage usage error, and the dry run. Every command-level test runs in a `TempDirFixture` copy of a minimal synthetic repository with an injected implemented-action set; none reads or asserts the live checkout's implemented set, so the tests stay true as H1 to H6 handlers land.
- [ ] One-time stage evidence, not a test: on this stage's PR head, run `suiterun ledger apply --activate stage-h1 --closed-in pr-1 --dry-run` against the checkout and paste its output (exit code, would-activate case count, preflight violations) and an empty `git status --porcelain tests/bdd` into `.forge/pr-description.md` in the stage worktree, where the evaluator checks it before the PR exists (D-7, G-4). After the PR is created, whoever creates it copies that file into the PR body, by pasting it or with `gh pr edit <n> --body-file .forge/pr-description.md`; that is not part of this step. This shows the command works on the real suites at that commit. It is never re-run by the gate.
- [ ] Document `suiterun ledger apply --activate <stage-id> --closed-in pr-<number>` in `tests/bdd/README.md` (switch-on section) as the only way a closing candidate flips `pending` to `active`, and add it to the acceptance commands that Stage 1.7 puts in `CLAUDE.md`.

### Dependencies
- phase-harness-foundation-h0/stage-ledger-tool-and-case-tagging
- phase-harness-foundation-h0/stage-scope-gated-case-split

### Test Scenarios
- [ ] Scenario: Activation flips only the stage's switch tags -- Given an in-memory suite string with CRLF line ends, comments, a wrapped `tags:` flow sequence and four cases (two `stage-h1` `pending`, one `stage-h2` `pending`, one Out case `pending` with no stage tag), When `LedgerRules.Activate(suite, "stage-h1", errors)` runs, Then the two `stage-h1` cases carry `active` instead of `pending`, `errors` is empty, and the output differs from the input only inside those two cases' `tags` spans [proof: in-process; deps: none -- in-memory strings]
- [ ] Scenario: Activation is idempotent -- Given the output of the previous scenario, When `Activate` runs again for `stage-h1`, Then the text is byte-equal to its input [proof: in-process; deps: none]
- [ ] Scenario: Closing writes only the stage entry -- Given an in-memory `stages.yaml` with `stage-h1` `open`/`closedIn: null`, When `WithClosed("stage-h1", "pr-123")` runs, Then only those two values change to `closed` and `pr-123`. On that result, `WithClosed("stage-h1", "pr-123")` returns the text byte-equal, while `WithClosed("stage-h1", "pr-124")` and `WithClosed("stage-h1", "123")` both throw `InvalidOperationException` [proof: in-process; deps: none]
- [ ] Scenario: Preflight violation refuses activation and writes nothing -- Given a `TempDirFixture` copy of a minimal repository with a `stage-h4` case using `host.start`, an implemented set that lacks `host.start`, and `stage-h1` open, When `LedgerCommand.Run(["apply", "--activate", "stage-h4", "--closed-in", "pr-7", "--repo", <dir>], ...)` runs, Then it exits 1, prints violations naming `host.start`, and the suite file and `stages.yaml` keep their original SHA-256 [proof: service:local-fs; deps: TempDirFixture under the OS temp dir, available on every gate runner]
- [ ] Scenario: Successful activation passes ledger check -- Given a `TempDirFixture` copy of a minimal repository where every action used by the `stage-h1` cases is in the implemented set and `stage-h0` is closed, When `apply --activate stage-h1 --closed-in pr-9` runs and then `ledger check` runs on the same directory, Then the first exits 0 listing every `stage-h1` case id, `stages.yaml` shows `stage-h1` `closed` with `closedIn: pr-9`, and `ledger check` exits 0 [proof: service:local-fs; deps: TempDirFixture under the OS temp dir, available on every gate runner]
- [ ] Scenario: Usage errors are rejected -- Given the CLI, When `apply --activate stage-h1` runs without `--closed-in`, or with `--activate stage-h99`, or together with a suite file argument, Then each exits 2 with a message naming the problem and nothing is written [proof: service:local-fs; deps: TempDirFixture copy of a minimal repository]
- [ ] Scenario: Rerun with the same closure is a no-op; a different closure is refused -- Given a `TempDirFixture` copy of a minimal repository after a successful `apply --activate stage-h1 --closed-in pr-9` (injected implemented set covering every `stage-h1` action), When the same command runs again, Then it exits 0, prints `0 case(s) activated, stage already closed in pr-9`, and every suite file and `stages.yaml` keep their SHA-256; and when `apply --activate stage-h1 --closed-in pr-10` runs, Then it exits 1 naming the recorded `pr-9`, and nothing is written [proof: service:local-fs; deps: TempDirFixture under the OS temp dir, available on every gate runner]
- [ ] Scenario: Dry run reports but writes nothing -- Given a `TempDirFixture` copy of a minimal repository with two `stage-h1` `pending` cases using `engine.eval`, `stage-h0` closed, and an injected implemented set containing `engine.eval`, When `apply --activate stage-h1 --closed-in pr-3 --dry-run` runs, Then it exits 0, lists both case ids as would-activate, and every file keeps its SHA-256; with an injected set lacking `engine.eval` it exits 1 naming `engine.eval`, and still writes nothing [proof: service:local-fs; deps: TempDirFixture under the OS temp dir, available on every gate runner]

## Stage 1.9: Closing PR Finalization Tooling

### Implementation Steps
- [ ] Add `scripts/finalize-closing-pr.ps1 -PullRequest <n> -Phase PreMerge|PostMerge [-Wait] [-FixClosedIn] [-Repo smartpcr/opa-net]` with exit codes 0 (done), 1 (violation; nothing edited), 2 (the required run has not completed and `-Wait` is absent) and 3 (`closedIn` corrected and pushed; run again after the new gate run). It is the only tool for the D-13 and D-14 steps and calls only `gh` and `git`.
- [ ] `PreMerge`, `closedIn` check (D-14): read `gh pr view <n> --json number,state,headRefOid,headRefName,baseRefName,body` and require `OPEN`. Find the stages this PR closes: `status: closed` in `git show <headRefOid>:tests/bdd/stages.yaml` but not in `git show origin/<baseRefName>:tests/bdd/stages.yaml`, after `git fetch`. Each must carry `closedIn: pr-<n>`. On a mismatch without `-FixClosedIn`, exit 1 naming the stage, the found value and `pr-<n>`. With `-FixClosedIn`, require a clean checkout of `headRefName` at `headRefOid`, then rewrite only the `closedIn:` line inside each such stage's block and the `closedIn: pr-<old>` text of the PR body. Run `suiterun ledger check`, commit `fix(stages): closedIn pr-<n>`, push and exit 3. No other line of `stages.yaml` changes.
- [ ] `PreMerge`, gate evidence (D-13): take the latest `gh run list --workflow build.yml --event pull_request --commit <headRefOid>` run. If it is not completed, run `gh run watch <id> --exit-status` with `-Wait`, or exit 2 without it. Require the four `build-and-test` jobs (two OSes, Debug and Release), and every `acceptance-process` job when the run has one, to have concluded `success`. Download `test-results-<os>-<configuration>` with `gh run download`. In each leg, require `acceptance-expected.json` `headSha` = `headRefOid` (D-12), and compute the leg duration from the `OpaNet.Acceptance.MsTest` TRX `TestRun/Times` `start` and `finish`. Any failure exits 1 without editing the PR.
- [ ] `PreMerge`, write: replace the text between `<!-- gate-evidence:begin -->` and `<!-- gate-evidence:end -->` in the PR body with `headSha`, `gateRuns[]` (one job URL per leg), `gateDurations[]` (leg and seconds) and, when present, `acceptanceProcessRun`. The generated block and the reviewed note are kept apart. (a) The script builds the block only from the run data and from whether a reviewed note exists. It never parses text between the `gate-evidence` markers as input, so its own earlier output cannot count as a note. (b) A reviewed note is the text the PR creator writes between `<!-- budget-overrun-note:begin -->` and `<!-- budget-overrun-note:end -->`, outside the generated block, holding the `budgetOverrun` fields of S-11 (legs, cause, remedy, owner, approving reviewer), where the approving reviewer is Forge's review crew (D-13). No human authorship or sign-off is required. The script never writes, moves or edits that text. (c) When any leg exceeds 600 seconds, the block ends with one line naming those legs in a fixed order (OS, then configuration). Without a reviewed note the line is `budgetOverrun: required (<legs>)`; with one it is `budgetOverrun: see reviewed note (<legs>)` (HC-25: a reminder, not a failure). When no leg exceeds 600 seconds there is no such line. Save it with `gh pr edit <n> --body-file <temp>`. Exit 1 when the `gate-evidence` markers are missing, or when the note markers are unpaired or sit inside the generated block. The body is a function of the run data and the note text alone, so a rerun on the same head with the same note state produces a byte-identical body.
- [ ] `PostMerge`: read `gh pr view <n> --json state,mergeCommit` and require `MERGED`. Take the `gh run list --workflow build.yml --event push --branch main --commit <mergeCommit>` run, waiting with `-Wait` or exiting 2 without it. Post one `gh pr comment` beginning `<!-- post-merge-evidence -->` with `mergeCommit`, `mainGateRun` (URL) and its conclusion. Skip posting only when the latest such comment already records the same `mergeCommit`, `mainGateRun` and conclusion; otherwise post a new one, because `gh run rerun` keeps the run URL and can turn red into green, and the PR's latest record must match the exit code. Exit 1 when the run did not succeed; the comment is still posted, so the record shows the red `main`.
- [ ] Add `scripts/tests/finalize-closing-pr.Tests.ps1` (Pester). Put `gh` and `git` shims under `TestDrive:` at the front of `PATH`; they log argv and replay canned JSON, TRX and YAML. Add the file to the `Invoke-Pester` step of `build.yml`.
- [ ] Document the script in `tests/bdd/README.md`: who runs it, and when, per D-13; the `closedIn` correction per D-14, made by the PR creator after the PR is created, and the reviewed `budgetOverrun` note the PR creator adds to an open PR. Also list it under Scripts in `CLAUDE.md`.

### Dependencies
- phase-harness-foundation-h0/stage-gate-execution-identity-check
- phase-harness-foundation-h0/stage-ledger-case-activation

### Test Scenarios
- [ ] Scenario: Mismatched closedIn is refused -- Given shimmed `gh pr view 97` (OPEN) and `git show` where `stage-h0` is `open` at base and `closed` with `closedIn: pr-96` at head, When `finalize-closing-pr.ps1 -PullRequest 97 -Phase PreMerge` runs, Then it exits 1 naming `stage-h0`, `pr-96` and `pr-97`, and the `gh` log has no `pr edit` call [proof: service:local-fs; deps: Pester `TestDrive:` temp directory and `gh`/`git` shims on the runner]
- [ ] Scenario: FixClosedIn rewrites only the closing stage -- Given a `TestDrive:` git repository whose head closes `stage-h0` with `closedIn: pr-96` while `stage-h1` is open with `closedIn: null`, a PR body containing `closedIn: pr-96`, and shimmed `gh` (PR 97) and `suiterun`, When `-Phase PreMerge -FixClosedIn` runs, Then it exits 3, `stages.yaml` differs from before only in the `stage-h0` `closedIn:` line (now `pr-97`), the body passed to `gh pr edit` reads `closedIn: pr-97`, and the `git` log shows a commit and a push [proof: service:local-fs; deps: Pester `TestDrive:` temp directory, `git` on the runner, `gh`/`suiterun` shims]
- [ ] Scenario: Four green legs fill the gate-evidence block -- Given shimmed run metadata with four successful `build-and-test` jobs on head `hhh111`, artifacts whose manifests carry `headSha: hhh111`, and TRX `Times` 240 to 420 seconds apart, When `-Phase PreMerge` runs, Then it exits 0 and the body passed to `gh pr edit` has `headSha: hhh111`, four `gateRuns[]` URLs, four `gateDurations[]` entries and no `budgetOverrun`; a second run on the same head passes an identical body [proof: service:local-fs; deps: Pester `TestDrive:` temp directory and `gh` shim on the runner]
- [ ] Scenario: A red leg, a foreign manifest or an unfinished run edits nothing -- Given, separately, one `windows-latest` Release job concluded `failure`, a manifest `headSha: mmm000` on head `hhh111`, and a run still `in_progress`, When `-Phase PreMerge` runs without `-Wait`, Then it exits 1 naming the job, exits 1 naming `mmm000` and `hhh111`, and exits 2, and no case calls `gh pr edit` [proof: service:local-fs; deps: Pester `TestDrive:` temp directory and `gh` shim on the runner]
- [ ] Scenario: An overrun reminder survives reruns -- Given four green legs, one of which (`ubuntu-latest` Release) has TRX `Times` 660 seconds apart, and a body without `budget-overrun-note` markers, When `-Phase PreMerge` runs twice, feeding the body written by the first run to the second through the `gh` shim, Then both runs exit 0, the gate-evidence block contains `budgetOverrun: required (ubuntu-latest Release)`, and the second body is byte-identical to the first [proof: service:local-fs; deps: Pester `TestDrive:` temp directory and `gh` shim on the runner]
- [ ] Scenario: A reviewed note is recognised but never edited -- Given the same overrun data and a body that adds a `<!-- budget-overrun-note:begin -->` ... `<!-- budget-overrun-note:end -->` block outside the gate-evidence markers, When `-Phase PreMerge` runs twice, Then both runs exit 0, the block reads `budgetOverrun: see reviewed note (ubuntu-latest Release)` with no `budgetOverrun: required`, the note text is byte-identical to the input, and the two bodies are identical; with the note markers placed inside the gate-evidence block instead, it exits 1 and calls no `gh pr edit` [proof: service:local-fs; deps: Pester `TestDrive:` temp directory and `gh` shim on the runner]
- [ ] Scenario: PostMerge comments once -- Given shimmed `gh pr view 97` with `state: MERGED`, `mergeCommit: ccc333` and a successful `push` run on `ccc333`, When `-Phase PostMerge` runs twice, Then the first run posts one comment containing `<!-- post-merge-evidence -->`, `mergeCommit: ccc333` and the run URL, and the second posts none; with `state: OPEN` it exits 1. When the run first concludes `failure` and a rerun of the same run (same URL) then concludes `success`, the red run exits 1 with a `conclusion: failure` comment, the green run exits 0 and posts a second comment with `conclusion: success`, and a further run posts none [proof: service:local-fs; deps: Pester `TestDrive:` temp directory and `gh` shim on the runner]

## Stage 1.10: H0 Gate Recovery

### Implementation Steps
- [ ] Repair the Linux build of the MSTest 3 copies (D-15). In `tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest/OpaNet.Acceptance.MsTest.csproj`, `_BddSuiteMsTest3RewriteFile` currently loads the generated file into a property and writes it with `WriteLinesToFile`. Replace that with an inline `RoslynCodeTaskFactory` task `BddSuiteMsTest3Rewrite`, declared in the same project, with string parameters `Source` and `Target`. The task reads `Source`, applies exactly the two literal rewrites of AD-14 (`TestMethod(DisplayName = ` to `TestMethod(`; `Properties.TryGetValue` to `Properties.Contains` plus the indexer), and logs an error naming `Source` if `DisplayName =` or `Properties.TryGetValue` survives. It writes `Target` with `File.WriteAllText` (UTF-8, no BOM) only when the text differs. The text never passes through an MSBuild item, so Unix path normalisation cannot touch a `\`. `BddSuiteMsTest3Compatibility`, its output directory, the stale-file delete and the `Compile`/`FileWrites` items stay as they are, as do the AD-14 header comment's exit and removal conditions.
- [ ] Add `GeneratedSuitesRewriteTests` to `OpaNet.Acceptance.UnitTest`. Starting from `AcceptanceRun.FindRepositoryRoot(AppContext.BaseDirectory)`, it reads every `*.g.cs` under `tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest/obj/<configuration>/net10.0/BddSuite/`, where `<configuration>` is the one the test assembly was built in. For each file it requires the `BddSuite.MsTest3/` file of the same name to equal the source after the two literal rewrites, byte for byte. It also requires the copies to contain at least one `\"` escape, so the comparison covers the failing case. It fails, naming the directory, when either directory is missing or empty, and never reports `Inconclusive`.
- [ ] Extend the PreMerge `closedIn` check of `scripts/finalize-closing-pr.ps1` (D-14, D-15). The stages a PR closes become those with `status: closed` at `headRefOid` and, at the merge base (`git merge-base origin/<baseRefName> <headRefOid>`), either not `closed` or `closed` with a different `closedIn`. The merge base, not the base tip, is the reference: when `main` re-closes a stage after a PR branched, the base tip differs from that PR's head although the PR never touched the stage. Every other rule stays the same: each such stage must carry `closedIn: pr-<n>`; `-FixClosedIn` rewrites only those `closedIn:` lines and the PR body field. A stage closed with the same `closedIn` at the merge base and at head is not closed by this PR. Add the matching cases to `scripts/tests/finalize-closing-pr.Tests.ps1` (including base tip `closed/pr-98`, merge base and head `closed/pr-96` -> closes nothing, exit 0, no `stages.yaml` edit under `-FixClosedIn`), and update the D-14 paragraph and the script's comment-based help in `tests/bdd/README.md`.
- [ ] Before the PR exists, record in `.forge/pr-description.md` (D-7): the local `dotnet build` and `dotnet test` results of both acceptance projects in Debug and Release on the stage owner's OS, and the Pester run of `finalize-closing-pr.Tests.ps1`. The four-leg run on the PR head is recorded after the PR's CI by the PR creator and merger, as for any PR (D-13); this stage closes no ledger stage.

### Dependencies
- phase-harness-foundation-h0/stage-acceptance-test-host-project
- phase-harness-foundation-h0/stage-closing-pr-finalization-tooling

### Test Scenarios
- [ ] Scenario: MSTest 3 copies equal the rewritten source on every OS -- Given the MsTest project built by the `build-and-test` step, When `GeneratedSuitesRewriteTests` compares each `BddSuite.MsTest3/*.g.cs` with its `BddSuite/*.g.cs` source after the two literal rewrites, Then every pair is byte-equal and the copies contain `\"` escapes, on `ubuntu-latest` and `windows-latest` alike [proof: service:repo-tree; deps: `actions/checkout` working tree with the `obj/` output written by the `build-and-test` build step on both OS legs, read-only]
- [ ] Scenario: The Linux legs compile and the gate is green -- Given this stage's PR head, When `build.yml` runs `build-and-test` on `ubuntu-latest` and `windows-latest`, Debug and Release, Then no leg reports CS1026, CS1003, CS1002 or CS1513 for a `BddSuite.MsTest3` file, all four legs conclude `success`, and none is cancelled [proof: service:vstest-trx; deps: TRX and job conclusions from the `build-and-test` job on all four legs]
- [ ] Scenario: A re-closure on an already closed stage is checked -- Given shimmed `gh pr view 99` (OPEN) and `git show` where `stage-h0` is `closed` with `closedIn: pr-96` at base and `closed` with `closedIn: pr-98` at head, When `finalize-closing-pr.ps1 -PullRequest 99 -Phase PreMerge` runs, Then it exits 1 naming `stage-h0`, `pr-98` and `pr-99`, and calls no `gh pr edit`; with `-FixClosedIn` on a `TestDrive:` repository it exits 3, and `stages.yaml` differs only in the `stage-h0` `closedIn:` line, now `pr-99` [proof: service:local-fs; deps: Pester `TestDrive:` temp directory, `git` on the runner, `gh`/`suiterun` shims]
- [ ] Scenario: An unchanged closed stage is not treated as closed by the PR -- Given `stage-h0` `closed` with `closedIn: pr-96` at both base and head, and no other stage closed at head, When `-Phase PreMerge` runs for PR 99, Then the `closedIn` check names no stage and does not fail [proof: service:local-fs; deps: Pester `TestDrive:` temp directory and `gh`/`git` shims on the runner]

# Phase 2: Engine and Fixture Actions H1

## Dependencies
- phase-harness-foundation-h0

## Stage 2.1: Handler Support Types and Service Seams

### Implementation Steps
- [ ] Add `StepReader` to `OpaNet.Acceptance` (typed access to step parameters with the catalog's defaults; a parameter the driver does not support fails the step with `ActionException.Failed`, never silently ignored, HC-17) and `CaptureBuilder` (builds the `OrderedMap` with exactly the catalog's capture keys, ID-7).
- [ ] Add the handler error model (architecture 4.7): product errors become capture data where the catalog declares an `error` key; harness errors throw `ActionException.Failed`; timeouts throw `ActionException.TimedOut`.
- [ ] Add `ServiceSeams`: translate `ServicesSpec` (`clock`, `seed`, `dns`, `http`, `printSink`, `timeProvider`, `advanceTimeMs`) into harness-owned seams with the member shape of `IClock`, `IRandom`, `IDnsResolver`, `HttpMessageHandler`, `IPrintSink`, plus a `FakeTimeProvider` (ID-6, HC-8). With no `services` given, use fixed deterministic defaults, never the real clock, DNS or random source. `OpaNet.Acceptance` references no product assembly. BddSuite 0.8.1 pins JsonSchema.Net 7, while the product's closure needs JsonSchema.Net 9 and cannot share BddSuite's load context; Stage 2.3 adapts the seams to `BuiltinServices`.
- [ ] Add `HarnessDependencyClosureTests`: load every assembly the harness references, transitively, from the test output, at the referenced version or later, and assert that no product assembly is among them. Treat MSB3277 as an error in `OpaNet.Acceptance.MsTest` and `OpaNet.Acceptance.UnitTest`.
- [ ] Add a `TempDirFixture(string root)` constructor in `tests/OpaNet.TestFixtures/TempDirFixture.cs` (additive, F-11); `AcceptanceRun.FsRoot` passes `OPANET_E2E_FS_ROOT` when set.
- [ ] Add the driver pattern (AD-13): namespace `OpaNet.Acceptance.Drivers`, each driver constructed with the `AcceptanceCase` and seams, unit-testable with fake `ActionRequest`s; add the `FakeActionRequest` test helper in `OpaNet.Acceptance.UnitTest`.
- [ ] Add `StepReaderTests`, `CaptureBuilderTests` and `ServiceSeamsTests`.

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: Unsupported parameter fails the step -- Given a fake `engine.build` step with an unknown option `interQueryCache: true` that the driver cannot honour, When `StepReader` validates it, Then `ActionException.Failed` names the parameter [proof: in-process; deps: none]
- [ ] Scenario: Clock service never reads the real clock -- Given `services: { clock: "2024-01-02T03:04:05Z" }`, When `ServiceSeams` builds the seams, Then `IClock.UtcNow` returns exactly that instant on two reads one second apart in wall time [proof: in-process; deps: none]
- [ ] Scenario: Capture shape is enforced -- Given a `CaptureBuilder` for `engine.eval` missing the `traceCounts` key, When `CatalogShape.AssertMatches` runs against the embedded catalog copy, Then it fails naming `traceCounts` [proof: in-process; deps: none]
- [ ] Scenario: Workspace root honours OPANET_E2E_FS_ROOT -- Given `OPANET_E2E_FS_ROOT` set to a fresh temp directory, When an `AcceptanceRun` creates a workspace, Then the workspace path is under that root and is deleted on dispose [proof: service:local-fs; deps: OS temp directory on every gate runner]
- [ ] Scenario: Harness closure loads and excludes the product -- Given the built `OpaNet.Acceptance.UnitTest` output, When `HarnessDependencyClosureTests` walks the references of `OpaNet.Acceptance`, the generated suites and `suiterun`, Then every reference loads at its referenced version or later, none is an `OpaNet` product assembly, and an assembly-only product reference makes the gate build fail with MSB3277 [proof: in-process; deps: none]

## Stage 2.2: Fixture and File System Drivers

### Implementation Steps
- [ ] Add `FileSystemDriver` with `fixture.workspace` over `TempDirFixture(root)`, registered on the `AcceptanceCase` `ResourceStack` so `case.end` deletes it.
- [ ] Implement `fixture.writeFiles` (UTF-8 without BOM, `\n` preserved as authored) and `fixture.copy` from `corpus:<dir>` (`EmbeddedCorpus.ReadArchive`, embedded) and from `testdata/...` (`RepoPath`, read-only checkout).
- [ ] Implement `fixture.generate` with a driver-owned `System.Random(seed)`; the same seed produces the same bytes on both OSes.
- [ ] Implement `fs.read`, `fs.list` (ordinal-sorted, `/` separators on both OSes) and `fs.mutate` (write, append, delete, rename, chmod where supported; unsupported mutation on the OS fails the step).
- [ ] Replace the `OpaNetActions.Fixture.cs` and `OpaNetActions.FileSystem.cs` stubs for these actions with thin handlers calling the driver; add them to `OpaNetActions.Implemented`.
- [ ] Add `FileSystemDriverTests` (parameters, error results, capture shape per action, cleanup through `case.end`).

### Dependencies
- phase-engine-and-fixture-actions-h1/stage-handler-support-types-and-service-seams

### Test Scenarios
- [ ] Scenario: Workspace is removed by case.end -- Given `fixture.workspace` followed by `fixture.writeFiles` of two files, When `case.end` runs, Then the workspace directory no longer exists and `leaks` is empty [proof: service:local-fs; deps: TempDirFixture under the OS temp dir]
- [ ] Scenario: Seeded generation is deterministic -- Given `fixture.generate` with `seed: 42` run twice into two workspaces, When both outputs are hashed, Then the SHA-256 values are equal [proof: service:local-fs; deps: TempDirFixture under the OS temp dir]
- [ ] Scenario: fs.list is ordinal and separator-stable -- Given files `b/x.rego`, `a/y.rego`, `A/z.rego` written into a workspace, When `fs.list` runs, Then it returns `A/z.rego`, `a/y.rego`, `b/x.rego` on both OS legs [proof: service:local-fs; deps: TempDirFixture under the OS temp dir]
- [ ] Scenario: Corpus copy reads the embedded corpus -- Given `fixture.copy` from `corpus:` with a known corpus directory, When the driver resolves it, Then the bytes equal `EmbeddedCorpus.ReadArchive` for that entry and no repository file is opened [proof: in-process; deps: none -- embedded resources of a loaded assembly]

## Stage 2.3: Engine Compile and Syntax Drivers

### Implementation Steps
- [ ] Add the product load context before any driver calls product code. Load the product closure (`OpaNet*`, JsonSchema.Net 9, YamlDotNet 18 and their dependencies) into its own `AssemblyLoadContext`. Share only the BCL, NodaTime, `Microsoft.Extensions.*`, `Bdd.Suite` and `OpaNet.Acceptance` with the default context. Inside that context, adapt `ServiceSeams` one to one to `BuiltinServices`. Extend `HarnessDependencyClosureTests` so the product closure must load there and JsonSchema.Net 7 must stay in BddSuite's context.
- [ ] Add `EngineDriver.Build` for `engine.build` over `RegoEngineBuilder` (`WithRegoVersion`, `WithCapabilities`, `WithBuiltinServices`, `AddModule`, `AddBundle`, `AddData`, `AddSchema`, `ConfigureBuiltins`, plug-in packages); options the facade cannot honour (`printStatements`, `strict`, `interQueryCache`, `unsafeBuiltins`, `typeCheckAnnotations` where unsupported, F-13; `services.timeProvider`, `autoAdvance` and `autoAdvanceMs`, PG-17, D-17 (d)) fail the step, and so do `customBuiltins` until Stage 2.6 replaces that branch (D-17 (b)); capture `ok, name, errors, errorCount, profile, missingBuiltins`.
- [ ] Add `EngineDriver.Eval` for `engine.eval` over `RegoEngine.Prepare` and `PreparedQuery.EvaluateAsync(input, EvalOptions, ct)`: results, errors, trace, metrics, cancellation, `traceCounts`, `builtinCalls`, `ndCacheEntries` (always 0, D-17 (h)); `durationMs` reported only. `printOutput` is always `[]`, because the product erases `print` at compile time and the facade has no `printStatements` switch (PG-17, D-16). `cancelWhenBuiltinEntered` fails the step until Stage 2.6 (D-17 (b)).
- [ ] Add `engine.inspect` and `engine.dispose` (rebuild under the same name increments `EngineEntry.Version`; dispose removes the entry from the `ResourceStack`). `engine.inspect` `what: annotations` and `what: ruleIndex` fail the step with "not supported by OpaNet yet" (D-17 (c)).
- [ ] Add `CompileDriver` for `compile.check` over `CompilerPipeline`.
- [ ] Add `SyntaxDriver` for `syntax.parse` (`Parser`, `AstLowerer`) and `syntax.format` (`Formatter`).
- [ ] Replace the stubs in `OpaNetActions.Engine.cs`, `OpaNetActions.Compile.cs` and `OpaNetActions.Syntax.cs` for these seven actions with thin handlers; add them to `OpaNetActions.Implemented`.
- [ ] Add `EngineDriverTests`, `CompileDriverTests` and `SyntaxDriverTests` (parameters, error results, capture shape, cleanup), including a test that pins `printOutput: []` for a module calling `print` (D-16).
- [ ] Merge `origin/main` into the branch before the PR (G-9). It brings Stage 2.2 (#106: fixture and file-system drivers) and Stage 2.5 (#109: `ObservedSuiteRun`, the third AD-14 rewrite, `case.begin` from `Ref`). Resolve the one conflict, in `OpaNetActions.cs`, by keeping both sides: `OpaNetActions.Implemented` holds exactly 16 entries in ordinal order, namely `case.begin`, `case.end`, `compile.check`, `engine.build`, `engine.dispose`, `engine.eval`, `engine.inspect`, `fixture.copy`, `fixture.generate`, `fixture.workspace`, `fixture.writeFiles`, `fs.list`, `fs.mutate`, `fs.read`, `syntax.format` and `syntax.parse`. Then run `dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.UnitTest` green on the merged head. Leave every case `pending`; activation belongs to Stage 2.4.

### Dependencies
- phase-engine-and-fixture-actions-h1/stage-handler-support-types-and-service-seams

### Test Scenarios
- [ ] Scenario: Build and evaluate a module in memory -- Given `engine.build` with module `package p\nallow if input.x == 1` and `engine.eval` of `data.p.allow` with input `{ "x": 1 }`, When both run, Then the capture has `ok: true`, `defined: true`, `value: true` and exactly the catalog keys [proof: in-process; deps: none]
- [ ] Scenario: Compile errors are captured as data -- Given `compile.check` of a module referencing an undefined function, When it runs, Then the capture has `ok: false` and one error with code `rego_type_error`, and no exception is thrown [proof: in-process; deps: none]
- [ ] Scenario: Seeded clock seam reaches the product -- Given `engine.build` with `services: { seed: 7, clock: "2024-01-01T00:00:00Z" }`, When one query is evaluated twice, Then the `ScriptedClock` adapted into `BuiltinServices` reports exactly 2 reads and the real clock is read 0 times (D-16; the `time.now_ns()` value belongs to PG-08) [proof: in-process; deps: none]
- [ ] Scenario: Print output stays empty -- Given `engine.build` with `services: { printSink: true }` and a module whose rule calls `print("x")`, When the rule is evaluated, Then the capture has `printOutput: []`, the rule's value is unchanged, and the same build with `printStatements: true` fails the step naming `printStatements` (D-16) [proof: in-process; deps: none]
- [ ] Scenario: Format round-trips -- Given `syntax.format` of an unformatted module, When formatted twice, Then the second output equals the first [proof: in-process; deps: none]
- [ ] Scenario: Disposed engine is released -- Given an engine built in a case, When `engine.dispose` then `case.end` run, Then `case.end` reports `disposed` without that engine and `leaks: []` [proof: in-process; deps: none]

## Stage 2.4: H1 Case Switch On

### Implementation Steps
- [ ] Before opening the closing candidate, run `suiterun ledger report --stage stage-h1 --assume-closed` on the branch: every action used by `stage-h1` cases is in `OpaNetActions.Implemented`, and every provider stage other than `stage-h1` is already `closed` (the only external provider is H0); actions that `stage-h1` itself provides only need to be implemented at this point. Full HC-26 closure, with `stage-h1` closed, is checked afterwards by `AcceptanceGuardTests` on the candidate `headSha` as part of the closing rule.
- [ ] Make `StepReader` accept the step keys that BddSuite adds to expanded steps (D-20). **Finding of the Stage 2.5 rehearsal** (Windows and WSL Ubuntu 24.04, Release, 2026-12-09): in Smartpcr.BddSuite 0.8.1, `SuiteSession` marks every step it expands with `__`-prefixed keys (`_origins` is set unconditionally, so this happens with or without an observer). The rehearsal hit it first in CMP-014 (`fixture.workspace: compiler/cmp-014-rule-indexing: unknown parameter(s) '__provenance', '__stepId', '__stepFile', '__stepPointer'`); a closer read of the package found nine such step markers in all. Add exactly these nine keys to `RuntimeKeys`, each by name: `__provenance`, `__stepId`, `__stepFile`, `__stepPointer`, `__keyword`, `__sentence`, `__row`, `__rowIndex`, `__rowCount` (no `__` prefix wildcard, so any other undeclared key still fails, HC-17). Do not add `__testIndex` or `__examplesRow`: BddSuite sets them only on the case map, never on a step (D-20). Add `StepReader` unit tests: a step carrying the nine keys reads cleanly; a step carrying `__origin` still fails naming it (keep the existing test); a step carrying `__testIndex` or `__examplesRow` fails naming that key. Do this before the first rehearsal below.
- [ ] Rehearse the `stage-h1` cases of suites 01, 02, 03 and 04 (1 + 2 + 4 + 2) while they stay `pending`, with `dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest -c Release --filter "TestCategory=stage-h1&TestCategory=gate"` on both OSes; fix every failure in the binding in a PR that leaves all cases `pending`, or prove it a product defect and apply HC-23 (fix in one product type with its own unit test, or a reviewed move to the owning `PG-*` stage). In the same PR, correct CMP-003 in `03-compiler.yml` to upstream's count: `errorCount` `equals: 2`, step text "one rego_recursion_error per rule in the cycle", message pattern unchanged; the evidence record cites the `opa` 1.23.0 output in D-17 (e). Any other suite assertion the rehearsal finds to differ from `opa` 1.23.0 output is corrected to that output by the same D-17 (e) rule. CMP-014 (`03-compiler.yml`) builds a generated module that calls `glob.match`, which the product does not implement (`stage-pg-06`, with BLT-010 and BLT-011). Move it to `stage-pg-06` by the D-17 (d) procedure (`suiterun ledger apply tests/bdd/suites/03-compiler.yml`; `stage-pg-06` 3 -> 4), with `productDefects[]` entry "no `glob.match` builtin" (D-17 (g)).
- [ ] Rehearse the `stage-h1` cases of suites 05, 06 and 13 (6 + 2 + 5), with the split remainders POL-006, POL-007 and POL-012; same filter and failure handling. EVA-007 (`05-policy-evaluation-engine.yml`) expects upstream's conflict error, whose message lists each conflicting value and its location (`v1/topdown/conflicts.go`); the product emits only the first line. Correct EVA-007's expected text to the `opa` 1.23.0 output (D-17 (e)) and move it to `stage-pg-14` by the D-17 (d) procedure (`stage-pg-14` 5 -> 6), with `productDefects[]` entry "conflict error lacks the value listing" (D-17 (g)).
- [ ] Rehearse the `stage-h1` cases of suites 14 and 18 (6 + 1), with the split remainder SDK-014; same filter and failure handling. SEC-027 (`18-security.yml`) uses `services.timeProvider`/`autoAdvanceMs` on `engine.build`, which fails the step (PG-17, D-17 (d)). Move it to `stage-pg-17` under HC-23 in one ledger commit, by the D-17 (d) procedure. Append `SEC-027` to `stage-pg-17` `cases:` in `tests/bdd/stages.yaml`, then run `suiterun ledger apply tests/bdd/suites/18-security.yml`. The rewrite retags it `stage-pg-17`, keeps `pending`, and refills `owes` (`stage-pg-17` 12 -> 13; with CMP-014 and EVA-007, `stage-h1` 33 -> 30). Then run `suiterun ledger check` green. List it in the evidence record's `movedCases[]` and `productDefects[]` (missing facade `TimeProvider` seam), which Forge's review crew checks on the closing PR.
- [ ] Update the H0 E2E features whose scenarios assumed that no case is `active` (D-19): `acceptance-test-host-project.feature`, `gate-execution-identity-check.feature`, `process-rules-and-h0-closure.feature`, `ledger-tool-and-case-tagging.feature` and `scope-gated-case-split.feature` under `tests/Features/harness-IMPLEMENT-E2E-USING-/harness-foundation-h0/`, with their step classes. The active set is the cases of the closed stages (30 cases, 34 generated tests; all 30 carry `gate`, so the gate set of D-19 is the same 30 cases and 34 tests), the harness owes are 30/58/43/47/14/10 reconciled through the three moves, and the `closedIn` scenario uses `stage-h2`. Keep every `ES-*` id, and run `tests/OpaNet.E2E.Tests` green.
- [ ] Open the single H1 closing-candidate PR containing, together: `suiterun ledger apply --activate stage-h1 --closed-in pr-<number>` (number per D-14; Stage 1.8; one run writes the activation and the closure below) for every owed case not moved under HC-23; `stage-h1` `status: closed` with `closedIn: pr-<number>` in `tests/bdd/stages.yaml`; and the evidence record (`casesActivated[]`, `pendingByStage{}`, `movedCases[]`, `productDefects[]`).
- [ ] Run the local part of the closing rule (source plan 5.1) on the candidate head on the stage owner's OS, Debug and Release; `verify-acceptance-run.ps1` must report the 30 H1 ledger cases (33 provisional minus the three D-17 (d) moves) with empty `missing`/`unexpected`/`duplicates`/`failed`. Record that output in `.forge/pr-description.md` and leave the `gate-evidence` placeholder block (D-13). This is the stage owner's last step. The four-leg CI run on `headSha`, `finalize-closing-pr.ps1 -Phase PreMerge` (with `-FixClosedIn` when `closedIn` is not the real PR number, D-14), any reviewed `budgetOverrun` note, and `-Phase PostMerge` after merge belong to the PR creator and merger in Forge's PR lifecycle (D-13, G-10); the stage does not wait for them.

### Dependencies
- phase-engine-and-fixture-actions-h1/stage-fixture-and-file-system-drivers
- phase-engine-and-fixture-actions-h1/stage-engine-compile-and-syntax-drivers
- phase-engine-and-fixture-actions-h1/stage-generated-run-case-identity

### Test Scenarios
- [ ] Scenario: H1 engine cases pass on the gate -- Given the `stage-h1` cases tagged `active` that use only `engine.*`, `compile.check` and `syntax.*` (for example STO-001), When the gate runs on all four legs, Then each of their expanded tests is `Passed` in the acceptance TRX [proof: in-process; deps: none -- generated tests run in the gate's test process]
- [ ] Scenario: H1 file cases pass on the gate -- Given the `stage-h1` cases tagged `active` that use `fixture.*` and `fs.*`, When the gate runs, Then each expanded test passes and no workspace remains under the temp root afterwards [proof: service:local-fs; deps: TempDirFixture under the OS temp dir on every gate runner]
- [ ] Scenario: Gate executed exactly the H1 set -- Given the H1 closing candidate with `stage-h1` closed and its cases active in the same head commit, When `verify-acceptance-run.ps1` reads the gate TRX and journal of that commit, Then `ledgerCases` equals the `gate`-tagged part of the `stage-h1` `owes` (D-19) and every list is empty [proof: service:vstest-trx; deps: TRX and journal from the `build-and-test` job]
- [ ] Scenario: No active H1 case reaches a stub -- Given the checked-out suites with H1 cases active, When `AcceptanceGuardTests` runs, Then every action they use is in `OpaNetActions.Implemented` and `stage-h1` is closed with `stage-h0` closed [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: SEC-027 is derived into PG-17 by the ledger -- Given the H1 closing candidate's checked-out `tests/bdd/stages.yaml` and suites, When `suiterun ledger check` runs, Then it exits 0, `stage-pg-17` `cases:` contains `SEC-027`, SEC-027 in `18-security.yml` carries `stage-pg-17` and `pending` and no `stage-h1`, and `stage-h1` `owes` is 30 [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: CMP-014 and EVA-007 are derived into their product stages -- Given the H1 closing candidate's checkout, When `suiterun ledger check` runs and `suiterun ledger apply` runs with `--dry-run` on `03-compiler.yml` and on `05-policy-evaluation-engine.yml`, Then `ledger check` exits 0, `stage-pg-06` `cases:` contains `CMP-014` with `owes: 4`, `stage-pg-14` `cases:` contains `EVA-007` with `owes: 6`, both cases carry `pending` and no `stage-h1`, each dry run prints `ledger apply: 0 suite(s) changed of 1`, and neither dry run prints a `would rewrite` or `would update owes` line [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: H0 scenarios follow the closed stages -- Given the H1 closing candidate's checkout, When `tests/OpaNet.E2E.Tests` runs the five H0 features named in D-19, Then each passes, the `active` cases equal the cases of `stage-h0` and `stage-h1` (30 cases), the gate set (those also tagged `gate`) is the same 30 cases expanding to 34 generated tests, which the acceptance TRX and `ledgerCases` count, and the harness owes read 30/58/43/47/14/10 [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only, and the gate's own `dotnet test` of `tests/OpaNet.E2E.Tests`]
- [ ] Scenario: SEC-027 move is re-derived, not hand-edited -- Given the H1 closing candidate's checkout, When `suiterun ledger apply tests/bdd/suites/18-security.yml --dry-run` runs (a dry run writes nothing), Then it exits 0, prints `ledger apply: 0 suite(s) changed of 1`, and prints no `would rewrite` or `would update owes` line [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: Generated H1 tests start their cases -- Given the H1 closing candidate's generated MsTest project, When the gate runs the active `stage-h1` tests, Then no test fails at `case.begin`, and the journal has one distinct `CaseKey` per expanded test [proof: service:vstest-trx; deps: TRX and journal from the `build-and-test` job]
- [ ] Scenario: StepReader accepts exactly the nine BddSuite step markers -- Given a `fixture.workspace` step with a valid `name`, When `StepReader.For` reads it once with all nine D-20 markers added and once each with `__origin`, `__testIndex` and `__examplesRow` added, Then the first read succeeds and each of the other three throws `ActionException` whose message names that one key as an unknown parameter [proof: in-process; deps: none]

## Stage 2.5: Generated Run Case Identity

### Implementation Steps
- [ ] Add `ObservedSuiteRun` to `OpaNet.Acceptance.MsTest`, with the same `Start`, `Open`, `Stop` and `Context` members as `Bdd.Suite.Testing.BddSuiteRun`. It builds the run with `RunContext.Create` and a `RunOptions` whose `Observer` is a binding `CaseIdentityObserver` (`IStepObserver`), opens each suite with `SuiteSession.OpenFile`, returns `new SuiteTests(session, methods)`, and keeps `BddSuiteRun`'s run-settings precedence and its single trace write at `Stop`. Extend `BddSuiteMsTest3Compatibility` with one more literal rewrite, `global::Bdd.Suite.Testing.BddSuiteRun.` to `global::OpaNet.Acceptance.MsTest.ObservedSuiteRun.`, and fail the build when a copy still contains `Bdd.Suite.Testing.BddSuiteRun.` (D-18, approved by operator answer `generated-run-case-identity`). Update the comments in `OpaNet.Acceptance.MsTest.csproj` that say "two" rewrites, and give the third its own removal trigger: an upstream release that sets `Ref` in generated runs.
- [ ] Update `GeneratedSuitesRewriteTests` in `OpaNet.Acceptance.UnitTest` to the three-rewrite contract. Rename `EveryMsTest3Copy_EqualsItsSourceAfterTheTwoRewrites` to `EveryMsTest3Copy_EqualsItsSourceAfterTheThreeRewrites`. Add the `BddSuiteRun.` -> `ObservedSuiteRun.` replacement to its `Rewrite` helper, so every copy is still compared byte for byte against its source after exactly the AD-14 rewrites. Add a test that no copy contains `global::Bdd.Suite.Testing.BddSuiteRun.`. Keep `TheMsTest3Copies_ContainEscapedQuotes` unchanged, so the D-15 `\"` regression check still covers the copies. Update the class summary and `tests/bdd/README.md` (the paragraph that says "the two rewrites") to say three.
- [ ] Make `case.begin` take `CaseKey(Suite, Case, ExamplesRow)` from `ActionRequest.Ref` in generated runs exactly as in `suiterun --events` runs (AD-5), and keep its failure, with a message naming D-18, for any host that still supplies no `Ref`.
- [ ] Add `GeneratedRunCaseIdentityTests` to `OpaNet.Acceptance.UnitTest`. They drive a fixture suite through the call sequence the generated code uses (`Start`, `Open`, `Setup`, `BeforeEach`, `Run`, `AfterEach`, `Teardown`, `Stop`) and assert the `CaseKey` and the journal line of each case.
- [ ] Rewrite the `generated-runs-step-ref-null` paragraph in `tests/bdd/README.md` to describe `ObservedSuiteRun`, the third rewrite and its removal trigger (an upstream release that sets `Ref` in generated runs), citing the operator's approval in `generated-run-case-identity`. Record the third rewrite in the AD-14 row of `docs/stories/harness-IMPLEMENT-E2E-USING/architecture.md`.
- [ ] Rehearse every `stage-h1` test with `dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest -c Release --filter "TestCategory=stage-h1&TestCategory=gate"` on both OSes, leaving every case `pending`. Record in the PR body that no test fails at `case.begin`; failures in later steps belong to Stage 2.4.

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: Each generated case gets its own key -- Given a fixture suite with one plain case and one case with two examples rows, driven through the generated call sequence, When `case.begin` runs in each of the three tests, Then three distinct `CaseKey`s are returned, each examples row has its own key, and each journal line is written before `case.begin` returns [proof: service:local-fs; deps: TempDirFixture under the OS temp dir holds the fixture suite file]
- [ ] Scenario: MsTest 3 copies equal their sources after the three rewrites -- Given the `OpaNet.Acceptance.MsTest` build output of this stage's branch, When `GeneratedSuitesRewriteTests` runs, Then every copy under `BddSuite.MsTest3/` equals its `BddSuite/*.g.cs` source after exactly the three AD-14 rewrites byte for byte, no copy contains `global::Bdd.Suite.Testing.BddSuiteRun.`, and at least one copy still contains a `\"` escape [proof: service:local-fs; deps: the `obj/<cfg>/net10.0` build output of `OpaNet.Acceptance.MsTest` on the runner, written by the same `dotnet test` build]
- [ ] Scenario: Missing Ref still fails loudly -- Given a fake `ActionRequest` for `case.begin` whose `Ref` is null, When the handler runs, Then the step fails with `ActionException.Failed` naming D-18 and no journal line is written [proof: in-process; deps: none]
- [ ] Scenario: H1 rehearsal passes case.begin -- Given the generated MsTest project built from this stage's branch, When the `stage-h1&gate` filter runs on Windows and Linux, Then the TRX holds no failure whose message comes from `case.begin` [proof: service:vstest-trx; deps: TRX and journal of the stage owner's local `dotnet test` run on each OS]

## Stage 2.6: Engine Test Builtins

### Implementation Steps
- [ ] Add `TestBuiltinSpec` reading to `StepReader` for `engine.build` `customBuiltins`: `name`, `decl` in the short or long form, `behavior` (`return`, `throw`, `block`, `sleepMs`), `returns`, `message`, `sleepMs`. Any other behavior or key (`returns: 2 * x`, `returns: argument`, `recordContext`) fails the step naming it (D-17 (b), HC-17).
- [ ] In the product load context, register each spec through `RegoEngineBuilder.ConfigureBuiltins` with its declared signature. Declare it in the engine's capabilities too, replacing any declaration of that name. This differs from PLG-015's "capabilities declare them", and `stage-pg-17` owns that gap (D-17 (b)). `return` returns the `returns` literal or the result type's zero value; `throw` raises a builtin error carrying `message`; `block` signals entry and waits only on `BuiltinContext.CancellationToken`; `sleepMs` waits on that token's wait handle for `sleepMs` milliseconds, never `Thread.Sleep` (HC-8).
- [ ] Add a per-engine `TestBuiltinProbe` that counts entries per test builtin and exposes an awaitable first-entry signal. `engine.eval` `cancelWhenBuiltinEntered: <name>` cancels the evaluation's own `CancellationTokenSource` once that builtin is entered. A name not registered on the engine fails the step, and the step's `timeoutSec` bounds the wait.
- [ ] Remove the Stage 2.3 branches that fail the step for `customBuiltins` and `cancelWhenBuiltinEntered`, and count test-builtin calls in `builtinCalls`.
- [ ] Add `TestBuiltinTests` to `OpaNet.Acceptance.UnitTest` (each behavior, both `decl` forms, unsupported keys, cancellation, cleanup on `engine.dispose`).

### Dependencies
- phase-engine-and-fixture-actions-h1/stage-engine-compile-and-syntax-drivers

### Test Scenarios
- [ ] Scenario: Cancel after a blocking builtin is entered -- Given `engine.build` with `customBuiltins: [{ name: test.block, decl: { args: [], result: boolean }, behavior: block }]` and a rule `allow if test.block()`, When `engine.eval` runs with `cancelWhenBuiltinEntered: test.block`, Then the capture has `error.code: eval_cancel_error` and `defined: false` [proof: in-process; deps: none]
- [ ] Scenario: Evaluation timeout cancels a blocking builtin -- Given the same blocking engine, When `engine.eval` runs with `timeoutMs: 100`, Then the capture has `error.code: eval_cancel_error`, and `durationMs` is reported but not asserted [proof: in-process; deps: none]
- [ ] Scenario: Short-circuited builtin is never called -- Given a builtin `t.count` with `behavior: throw` and REGO-014's rule `p if true or t.count()`, built as that case builds it, When `data.x.p` is evaluated, Then the value is `true` and `builtinCalls` for `t.count` is 0 [proof: in-process; deps: none]
- [ ] Scenario: Return uses the literal or the zero value -- Given `acme.lookup` declared in the long form with `behavior: return` and `returns: value-for-k`, and `t.count` with result `number` and no `returns`, When each is called, Then the values are `"value-for-k"` and `0` [proof: in-process; deps: none]
- [ ] Scenario: Unsupported builtin form fails the step -- Given a builtin with `behavior: return` and `returns: 2 * x`, When `engine.build` runs, Then `ActionException.Failed` names `returns` [proof: in-process; deps: none]
- [ ] Scenario: sleepMs never sleeps the thread -- Given the binding sources after this stage, When `TestHygieneTests` runs, Then it reports no `Thread.Sleep` in `tests/bdd/bindings/dotnet` [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]

# Phase 3: Corpus and Golden Actions H2

## Dependencies
- phase-engine-and-fixture-actions-h1

## Stage 3.1: Conformance Capture Tooling

### Implementation Steps
- [ ] Add `BaselineInfrastructureAttribute` (class-level), `ApiSurface.Describe(...)`, `GoldenComparer.Compare(expected, actual, normalize)` (raw bytes unless `normalize` lists a normalizer; returns `{ match, diff }`) and `TestInventory.Describe(assembly)` (every `[TestMethod]` and `DataRow` display name, excluding `[BaselineInfrastructure]` classes) to `tests/OpaNet.TestFixtures` (architecture 9.5).
- [ ] Add `HarnessBaselineCapture.CaptureConformanceBaselines` (marked `[BaselineInfrastructure]`) to `tests/OpaNet.Conformance`: writes `conformance-outcomes.v1.txt`, `conformance-api.v1.txt` and `moved-test-inventory.v1.txt` (UTF-8, no BOM, `\n`, ordinal-sorted) into a `TempDirFixture` on the gate, or into `OPANET_CAPTURE_BASELINES` when set; asserts every file exists, is non-empty and is byte-equal across two consecutive runs. No file moves in this PR.
- [ ] Add `scripts/replay-baseline-capture.ps1 -Directory <dir>` (architecture 9.5 replay steps 1-7: ancestor-of-main, tooling present at `C`, `movedPaths` unchanged, recorded command in a fresh worktree, TRX `captureTest` executed and passed, files produced and byte-equal with matching SHA-256, JSON verdict).
- [ ] Add `scripts/tests/replay-baseline-capture.Tests.ps1` (Pester) with sample TRX files, directories and a fixture git repository under `TestDrive:` covering zero tests executed, a missing or failed `captureTest`, a missing file, a byte mismatch and a non-ancestor commit.
- [ ] Add `TestInventoryTests`, `ApiSurfaceTests` and `GoldenComparerTests` to `OpaNet.Acceptance.UnitTest`.
- [ ] Merge this capture-tooling PR to `main` on its own; its merge commit on `main` is the capture commit `C` recorded by Stage 3.2 (HC-20).

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: Capture tooling is deterministic -- Given the unmoved conformance runner, When `CaptureConformanceBaselines` runs on the gate, Then the three baseline files exist, are non-empty and are byte-equal across its two internal runs [proof: service:local-fs; deps: TempDirFixture under the OS temp dir; corpus is embedded]
- [ ] Scenario: Inventory excludes infrastructure and catches a renamed test -- Given in-memory sample types where one class carries `[BaselineInfrastructure]` and one test method is renamed between two descriptions, When `TestInventory.Describe` and the containment rule run, Then the marked class is absent from both and the renamed test is reported missing [proof: in-process; deps: none]
- [ ] Scenario: GoldenComparer reports a diff without throwing -- Given expected `a\nb\n` and actual `a\r\nb\n` with no normalizer, When `GoldenComparer.Compare` runs, Then it returns `match: false` with a diff naming line 1; with `normalize: [eol]` it returns `match: true` [proof: in-process; deps: none]
- [ ] Scenario: Replay rejects a run that executed nothing -- Given a sample `capture.trx` with 0 executed tests under `TestDrive:`, When the Pester test runs the replay's TRX check, Then the verdict is `fail` with `testsExecuted: 0` [proof: service:local-fs; deps: Pester `TestDrive:` temp directory on the runner]

## Stage 3.2: Conformance Runner Move

### Implementation Steps
- [ ] First commit of the move PR: check out `C` in a worktree, run the recorded capture command with `OPANET_CAPTURE_BASELINES`, commit the files into `testdata/harness-baselines/conformance/`, write `conformance-api.additions.txt` (only `ConformanceCorpus.Load(ConformanceSource)` and the `ConformanceSource` enum) and an append-only `baselines.meta.json` with `capturedAtCommit = C`.
- [ ] In the same first commit add `HarnessBaselineTests` (`[BaselineInfrastructure]`: `CompareOutcomes`, `CompareApi`, `InventoryContainsBaseline`, `InfrastructureMarkerIsClosed`, `MetaMatchesFiles`) and embed the baselines; confirm the gate passes on the still-unmoved code.
- [ ] Create `tests/OpaNet.Conformance.Core/OpaNet.Conformance.Core.csproj` (library, explicit `net10.0`, `IsPackable=false`, not a test project) that imports `testdata/opa-1.23.0/Embedded.props` and reads the corpus from `typeof(ConformanceCorpus).Assembly` (AD-11, F-10).
- [ ] Move `ConformanceCase.cs`, `ConformanceCaseLoader.cs`, `ConformanceCorpus.cs`, `ConformanceRunner.cs`, `ConformanceSummary.cs`, `ExclusionsFile.cs`, `IConformanceTarget.cs`, `FacadeConformanceTarget.cs`, `EvaluatorConformanceTarget.cs`, `NotReadyTarget.cs`, `ResultComparer.cs` and `CaseBuiltins.cs` from `tests/OpaNet.Conformance` into the Core library; add `ConformanceSource` (`corpus`, `compilecases`, `scheduler`, `authz`) and `ConformanceCorpus.Load(ConformanceSource)`.
- [ ] Reference `OpaNet.Conformance.Core` from `tests/OpaNet.Conformance` and from `OpaNet.Acceptance`; add Core to `OpaNet.sln`; leave every existing test and assertion unchanged (NG-S2).
- [ ] Have a reviewer other than the author run `scripts/replay-baseline-capture.ps1 -Directory testdata/harness-baselines/conformance` and record the passing JSON verdict as `baselineCapture[].reproducedBy` in the evidence record.

### Dependencies
- phase-corpus-and-golden-actions-h2/stage-conformance-capture-tooling

### Test Scenarios
- [ ] Scenario: Conformance outcomes are byte-identical after the move -- Given the embedded `conformance-outcomes.v1.txt` captured at `C`, When `HarnessBaselineTests.CompareOutcomes` reruns the moved runner over the embedded corpus, Then `GoldenComparer` reports `match: true` with no normalizer [proof: golden; deps: baselines embedded from `testdata/harness-baselines/conformance/`, captured off-gate at `C`]
- [ ] Scenario: Public surface changes only by the declared additions -- Given the embedded `conformance-api.v1.txt` and `conformance-api.additions.txt`, When `CompareApi` describes the moved types, Then the new surface equals the baseline plus exactly the declared lines [proof: golden; deps: embedded baselines captured off-gate at `C`]
- [ ] Scenario: No original conformance test disappears -- Given the embedded `moved-test-inventory.v1.txt`, When `InventoryContainsBaseline` describes the moved test assembly, Then every baseline line is present and added tests are only logged [proof: golden; deps: embedded baselines captured off-gate at `C`]
- [ ] Scenario: Existing conformance tests still pass -- Given the moved runner, When `tests/OpaNet.Conformance` runs on the gate, Then 0 tests fail and skipped tests are only the rows classified by `exclusions.json` or `unsupported_builtin` [proof: in-process; deps: none -- embedded corpus]
- [ ] Scenario: The infrastructure marker cannot hide tests -- Given the moved test assembly, When `InfrastructureMarkerIsClosed` reflects over it, Then exactly `HarnessBaselineCapture` and `HarnessBaselineTests` carry `[BaselineInfrastructure]` [proof: in-process; deps: none -- reflection over a loaded assembly]

## Stage 3.3: Conformance and Golden Drivers

### Implementation Steps
- [ ] Add `ConformanceDriver` for `conformance.run`: categories and case ids over `ConformanceCorpus`, `FacadeConformanceTarget`, `ConformanceRunner`, `ExclusionsFile` and `ConformanceSummary`; captures per the catalog (counts, failures, outcomes).
- [ ] Support `source: compilecases`, `source: scheduler` and `source: authz` through `ConformanceCorpus.Load(ConformanceSource)`; a source whose testdata is not yet vendored fails the step naming the missing source.
- [ ] Add `GoldenSet.Load(assembly, kind)` resolving a `name` inside embedded `opa-1.23.0/goldens/<kind>/**` with the existing `GoldenSidecar` staleness check.
- [ ] Add `GoldenDriver` for `golden.compare` over `GoldenComparer`: returns `{ match, diff }`, never throws on a mismatch, compares raw bytes unless the step lists `normalize` (architecture 8 item 11).
- [ ] Replace the `OpaNetActions.Conformance.cs` and `OpaNetActions.Golden.cs` stubs with thin handlers; add both actions to `OpaNetActions.Implemented`.
- [ ] Add `ConformanceDriverTests` and `GoldenDriverTests` (parameters, error results, capture shape, cleanup).

### Dependencies
- phase-corpus-and-golden-actions-h2/stage-conformance-runner-move

### Test Scenarios
- [ ] Scenario: conformance.run agrees with the runner -- Given `conformance.run` for one corpus category, When the driver runs it, Then its pass/fail counts equal `ConformanceRunner` run directly with the same exclusions [proof: in-process; deps: none -- embedded corpus in `OpaNet.Conformance.Core`]
- [ ] Scenario: golden.compare mismatch is data, not an exception -- Given `golden.compare` of an existing golden name against deliberately different bytes, When it runs, Then the capture is `match: false` with a non-empty `diff` and the step itself succeeds [proof: in-process; deps: none]
- [ ] Scenario: golden.compare matches OPA output -- Given an existing `opa-1.23.0/goldens/fmt` golden and OpaNet's `syntax.format` output for its input, When `golden.compare` runs, Then `match: true` [proof: golden; deps: embedded goldens generated off-gate by `opa` 1.23.0 via `scripts/regen-goldens.ps1`]
- [ ] Scenario: Missing source fails loudly -- Given `conformance.run` with `source: scheduler` before the scheduler testdata is vendored, When it runs, Then `ActionException.Failed` names `scheduler` [proof: in-process; deps: none]

## Stage 3.4: Missing Goldens and Vendored Testdata

### Implementation Steps
- [ ] Vendor the OPA 1.23.0 `compilecases` and `scheduler` testdata with `scripts/vendor-opa.ps1` into `testdata/opa-1.23.0/`, keep the Apache-2.0 attribution, and include them in `Embedded.props` (the PG-01 part the harness cases name; HC-13 `-text`).
- [ ] Extend `scripts/regen-goldens.ps1` with the kinds the owed cases name (`cli/parse-errors`, `cli/compile-errors` and the new eval kinds), keeping the exact-1.23.0 version check.
- [ ] Add the `testdata/opa-1.23.0/cli/commands.json` entries for the new CLI goldens.
- [ ] Extend the existing Pester tests under `scripts/tests/` for the new kinds (argument parsing, version refusal with a fake `opa` script).
- [ ] Generate the goldens off-gate with `pwsh scripts/regen-goldens.ps1 -Kind <new kinds>` against `opa` 1.23.0; commit goldens and SHA-256 sidecars after a code-style review of the diff (ID-8, HC-12); attach the regeneration log to the H2 evidence record (`goldenRegenLog`).
- [ ] Confirm `StaleGoldenTests` covers the new kinds and that every golden name referenced by a `stage-h2` case resolves through `GoldenSet.Load`.

### Dependencies
- phase-corpus-and-golden-actions-h2/stage-conformance-runner-move

### Test Scenarios
- [ ] Scenario: New goldens are fresh -- Given the committed new goldens and sidecars, When `StaleGoldenTests` runs on the gate, Then every sidecar hash matches its input and 0 goldens are stale [proof: golden; deps: embedded goldens generated off-gate by `opa` 1.23.0]
- [ ] Scenario: Regeneration refuses the wrong opa -- Given a fake `opa` script under `TestDrive:` that prints version 1.22.0, When the Pester test runs `regen-goldens.ps1 -Opa <fake> -Kind cli`, Then it exits non-zero without writing any file [proof: service:local-fs; deps: Pester `TestDrive:` temp directory on the runner]
- [ ] Scenario: Every golden named by an H2 case exists -- Given the checked-out suites, When a `LedgerTests` rule collects `golden.compare` names from `stage-h2` cases, Then each resolves in the embedded golden set [proof: service:repo-tree; deps: `actions/checkout` working tree for the suites; goldens are embedded]
- [ ] Scenario: Vendored sources load -- Given `ConformanceCorpus.Load(ConformanceSource.Scheduler)` and `Load(ConformanceSource.CompileCases)`, When enumerated, Then each returns at least one case [proof: in-process; deps: none -- embedded resources]

## Stage 3.5: H2 Case Switch On

### Implementation Steps
- [ ] Before opening the closing candidate, run `suiterun ledger report --stage stage-h2 --assume-closed` on the branch: every action used by `stage-h2` cases is in `OpaNetActions.Implemented`, and every provider stage other than `stage-h2` is already `closed` (external providers are H0 and H1); actions that `stage-h2` itself provides only need to be implemented at this point. Full HC-26 closure, with `stage-h2` closed, is checked afterwards by `AcceptanceGuardTests` on the candidate `headSha` as part of the closing rule.
- [ ] Rehearse the 32 `stage-h2` cases of suite 01 (`01-rego-language.yml`) while they stay `pending`, with `--filter "TestCategory=stage-h2&TestCategory=gate"` on the MsTest project on both OSes; fix failures in binding PRs that leave every case `pending`, or apply HC-23.
- [ ] Rehearse the `stage-h2` cases of suites 02, 03 and 04 (4 + 3 + 13); same filter and failure handling.
- [ ] Rehearse the `stage-h2` cases of suites 05, 06 and 28 (5 + 1 + 2); same filter and failure handling.
- [ ] Open the single H2 closing-candidate PR containing, together: `suiterun ledger apply --activate stage-h2 --closed-in pr-<number>` (number per D-14; Stage 1.8; one run writes the activation and the closure below) for every owed case not moved under HC-23, `stage-h2` `status: closed` with `closedIn: pr-<number>`, and the evidence record including `goldenRegenLog` and `baselineCapture[]` for the conformance move with the reviewer's replay verdict. The same PR updates the H0 E2E active-set counts and re-points the `closedIn` scenario off `stage-h2` (D-19).
- [ ] Run the closing rule on the candidate's `headSha` on both OSes, Debug and Release; `verify-acceptance-run.ps1` reports the cumulative active set with empty lists; `gateRuns[]` and `gateDurations[]` from that run are recorded by `finalize-closing-pr.ps1 -Phase PreMerge` before merge, and `mergeCommit`/`mainGateRun` by `-Phase PostMerge` after merge (D-13).

### Dependencies
- phase-corpus-and-golden-actions-h2/stage-conformance-and-golden-drivers
- phase-corpus-and-golden-actions-h2/stage-missing-goldens-and-vendored-testdata
- phase-engine-and-fixture-actions-h1/stage-h1-case-switch-on

### Test Scenarios
- [ ] Scenario: H2 corpus cases pass -- Given the `stage-h2` cases tagged `active` that call `conformance.run`, When the gate runs on all four legs, Then each expanded test is `Passed` [proof: in-process; deps: none -- embedded corpus]
- [ ] Scenario: H2 golden cases match OPA -- Given the `stage-h2` cases tagged `active` that call `golden.compare`, When the gate runs, Then every compare returns `match: true` and each test passes [proof: golden; deps: embedded `opa-1.23.0/goldens/**` generated off-gate by `opa` 1.23.0]
- [ ] Scenario: Gate executed exactly the active set after H2 -- Given H1 and H2 closed, When `verify-acceptance-run.ps1` reads the gate TRX and journal, Then `ledgerCases` equals the `gate`-tagged part of the H1 plus H2 `owes` (D-19) and every list is empty [proof: service:vstest-trx; deps: TRX and journal from the `build-and-test` job]

# Phase 4: CLI Bundle and Key Actions H3

## Dependencies
- phase-engine-and-fixture-actions-h1

## Stage 4.1: CLI Run Context Product Seam

### Implementation Steps
- [ ] Add `CliRunContext` in namespace `OpaNet.Rego.Cli` beside `src/OpaNet.Cli/CliApp.cs` (AD-10): `Console`, `Files`, `Stdin`, `Environment` (read-only map), `BuiltinServices`, builtin configuration, `TimeProvider`, `Cancellation` (token property name per architecture 8 item 12).
- [ ] Add the additive overload `CliApp.Run(string[] args, CliRunContext context)`; make the existing `CliApp.Run(string[] args, IConsole console, IFileSystemView files)` delegate to it with unchanged behaviour (HC-19).
- [ ] Route every environment read in `OpaNet.Cli` through `context.Environment` and every clock read through `context.TimeProvider`, so `cli.run` never reads the process environment or real clock.
- [ ] Add `CliRunContextTests` to `tests/OpaNet.Cli.Tests` with `StringConsole` and `InMemoryFileSystemView`.
- [ ] Pack `src/OpaNet.Cli` locally and run `pwsh scripts/verify-packages.ps1` to confirm the package set and public API are unchanged apart from the addition (NG-S8).

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: Old overload delegates with identical output -- Given `opanet eval -d policy.rego data.p` on an in-memory file view, When run through the three-argument overload and through `CliRunContext`, Then exit code, stdout and stderr are identical [proof: in-process; deps: none]
- [ ] Scenario: Environment comes only from the context -- Given a process environment variable `OPANET_PROBE=process` and `CliRunContext.Environment` `{ OPANET_PROBE: ctx }`, When `CliApp.Run(args, CliRunContext)` runs a command, once with that environment and once with `Environment` omitted, Then the environment the command receives holds `OPANET_PROBE: ctx` in the first run and no `OPANET_PROBE` in the second, while `CliApp.ProcessEnvironment()` still reads `process` (D-21 (a); the observable read is BLT-038's at PG-13) [proof: in-process; deps: none]
- [ ] Scenario: Only the three-argument overload reads the process environment -- Given the `src/OpaNet.Cli` sources, When `CliRunContextTests` scans them, Then the only process-environment read (`Environment.GetEnvironmentVariables`, `GetEnvironmentVariable` or `ExpandEnvironmentVariables`) is the single call in `CliApp.cs`, `ProcessEnvironment(` appears only in `CliApp.cs` (its declaration and the three-argument overload), no real-clock read exists and `TimeProvider.System` appears only in `CliRunContext.cs` (D-21 (a)) [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: Packages keep their binaries -- Given `dotnet pack src/OpaNet.Cli -c Release -o <temp>`, When `verify-packages.ps1 -PackagesDirectory <temp>` runs, Then it passes for `OpaNet.Cli` [proof: service:local-fs; deps: temp output directory on the runner; pack is a build step]

## Stage 4.2: CLI and Bundle Drivers

### Implementation Steps
- [ ] Add `CliDriver` for `cli.run` over `CliApp.Run(args, CliRunContext)` with `StringConsole` and `PhysicalFileSystemView(workspace)` or `InMemoryFileSystemView`; captures `exitCode, stdout, stderr, json` (stdout parsed when it is JSON).
- [ ] Support `cli.run` `env`, `stdin`, `services` (through `ServiceSeams`) and `customBuiltins` (registered through `IBuiltinRegistryBuilder`).
- [ ] Add `BundleDriver.Write` for `bundle.write` over `BundleWriter`, including `rawEntries` for malformed-bundle cases.
- [ ] Add `BundleDriver.Read` for `bundle.read` over `BundleReader`; errors raised by `OpaNet.Bundles` are captured as product evidence.
- [ ] Make `bundle.sign`, `bundle.applyDelta` and `bundle.read` with `verificationKey` (and `skipVerify: false`) fail with `ActionException.Failed("<action>: not supported by OpaNet yet (PG-21)")`; never fabricate `{ ok: false }` (R-12).
- [ ] Replace the `OpaNetActions.Cli.cs` (`cli.run` only) and `OpaNetActions.Bundle.cs` stubs with thin handlers; add `cli.run`, `bundle.write`, `bundle.read`, `bundle.sign`, `bundle.applyDelta` to `OpaNetActions.Implemented`.
- [ ] Add `CliDriverTests` and `BundleDriverTests` (parameters, error results, capture shape, cleanup).
- [ ] Move ES-4.02's observable check to PG-13 (D-21 (c)): add two `cli.run` steps to BLT-038 in `tests/bdd/suites/04-built-in-functions.yml`, leaving its tags (`pending`, `stage-pg-13`) unchanged: `eval --format json opa.runtime().env.OPANET_PROBE` with `env: { OPANET_PROBE: ctx }` asserting `json.result.0.expressions.0.value` equals `ctx`, and the same command without `env` asserting `stdout` `matches: ^\s*\{\}\s*$` (undefined). Then run `suiterun ledger apply` and `ledger check`, and rebuild `OpaNet.Acceptance.MsTest` so the generated test exists.

### Dependencies
- phase-cli-bundle-and-key-actions-h3/stage-cli-run-context-product-seam

### Test Scenarios
- [ ] Scenario: cli.run evaluates in memory -- Given `cli.run` of `eval --format json data.p.allow` over an in-memory file view holding a module, When it runs, Then the capture has `exitCode: 0` and `json.result[0].expressions[0].value == true` [proof: in-process; deps: none]
- [ ] Scenario: cli.run with files reads the workspace -- Given a workspace with `policy.rego` and `cli.run` of `check policy.rego`, When it runs, Then `exitCode` is 0 and stderr is empty [proof: service:local-fs; deps: TempDirFixture under the OS temp dir]
- [ ] Scenario: Bundle round trip on disk -- Given `bundle.write` of two modules and data into a workspace and `bundle.read` of the result, When both run, Then the read capture lists the same module paths and data [proof: service:local-fs; deps: TempDirFixture under the OS temp dir]
- [ ] Scenario: Signing fails loudly until PG-21 -- Given a `bundle.sign` step, When it runs, Then `ActionException.Failed` carries `bundle.sign: not supported by OpaNet yet (PG-21)` and no capture is produced [proof: in-process; deps: none]
- [ ] Scenario: The environment read check waits in PG-13 -- Given the checked-out suites and `stages.yaml`, When `suiterun ledger check` runs, Then it passes, BLT-038 carries a `cli.run` step with `env: { OPANET_PROBE: ctx }` and one without `env`, BLT-038 is still `pending` under `stage-pg-13`, and `stage-pg-13` `owes` is unchanged at 3 (D-21 (c)) [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]

## Stage 4.3: Key Material Drivers

### Implementation Steps
- [ ] Add `KeyMaterialDriver` for `fixture.keys` (RSA, ECDsa, HMAC secrets; PEM and JWK output into the workspace), generated per case and never committed (HC-11).
- [ ] Implement `fixture.certificates` with `CertificateRequest` (CA, intermediate and leaf chains) whose validity window comes from the injected clock (HC-8).
- [ ] Implement `fixture.jwt` (header, claims, algorithm, key reference) signed with keys from `fixture.keys`, timestamps from the injected clock.
- [ ] Implement `fixture.patchJson` applying RFC 6902 operations with `System.Text.Json` in the driver.
- [ ] Replace the four stubs in `OpaNetActions.Fixture.cs` with thin handlers; add them to `OpaNetActions.Implemented`.
- [ ] Add `KeyMaterialDriverTests` (parameters, error results, capture shape, deletion through `case.end`).

### Dependencies
- phase-cli-bundle-and-key-actions-h3/stage-cli-run-context-product-seam

### Test Scenarios
- [ ] Scenario: Keys live only in the case workspace -- Given `fixture.keys` of an RSA 2048 pair, When `case.end` runs, Then the PEM files existed in the workspace before and the workspace is deleted after [proof: service:local-fs; deps: TempDirFixture under the OS temp dir]
- [ ] Scenario: JWT verifies with the generated key -- Given `fixture.keys` ES256 and `fixture.jwt` with claim `sub: alice` at clock `2024-01-01T00:00:00Z`, When the token is verified with the public key read back from the workspace PEM file, Then the signature is valid and `iat` equals 1704067200 [proof: service:local-fs; deps: TempDirFixture under the OS temp dir holds the `fixture.keys` PEM/JWK files the catalog says the action writes]
- [ ] Scenario: Certificate validity follows the injected clock -- Given `services.clock` `2030-06-01T00:00:00Z` and `fixture.certificates` with a 1-day leaf written into the workspace, When the leaf PEM file is loaded from the workspace, Then `NotBefore` is 2030-06-01 and `NotAfter` is 2030-06-02 [proof: service:local-fs; deps: TempDirFixture under the OS temp dir holds the certificate files `fixture.certificates` writes]
- [ ] Scenario: JSON patch applies in order -- Given `{ "a": 1 }` and operations add `/b` 2, replace `/a` 3, remove `/b`, When `fixture.patchJson` runs, Then the result is `{ "a": 3 }` and an invalid `test` operation fails the step [proof: in-process; deps: none]

## Stage 4.4: H3 Case Switch On

### Implementation Steps
- [ ] Before opening the closing candidate, run `suiterun ledger report --stage stage-h3 --assume-closed` on the branch: every action used by `stage-h3` cases is in `OpaNetActions.Implemented`, and every provider stage other than `stage-h3` is already `closed` (external providers are H0 to H2; OBS-019 and CMP-024 also use H2 actions); actions that `stage-h3` itself provides only need to be implemented at this point. Full HC-26 closure, with `stage-h3` closed, is checked afterwards by `AcceptanceGuardTests` on the candidate `headSha` as part of the closing rule.
- [ ] Rehearse the `stage-h3` cases of suites 01, 02, 03 and 05 (3 + 3 + 5 + 4) plus the CMP-024 remainder while they stay `pending`, with `--filter "TestCategory=stage-h3&TestCategory=gate"`; fix failures in binding PRs that leave every case `pending`, or apply HC-23.
- [ ] Rehearse the `stage-h3` cases of suites 09 and 16 (8 + 9); cases needing signing, verification or delta stay at `stage-pg-21` and are not part of this stage.
- [ ] Rehearse the `stage-h3` cases of suites 18, 21, 25 and 26 (1 + 1 + 2 + 1) plus the DAT-017 and OBS-019 remainders; same filter and failure handling.
- [ ] Open the single H3 closing-candidate PR containing, together: `suiterun ledger apply --activate stage-h3 --closed-in pr-<number>` (number per D-14; Stage 1.8; one run writes the activation and the closure below) for every owed case not moved under HC-23, `stage-h3` `status: closed` with `closedIn: pr-<number>`, and the evidence record (`casesActivated[]` with the 42 owed `stage-h3` cases (39 + 3 split remainders, tech-spec 3.3) minus any HC-23 move listed in `movedCases[]`, `movedCases[]`, `productDefects[]`). The same PR updates the H0 E2E active-set counts (D-19).
- [ ] Run the closing rule on the candidate's `headSha` on both OSes, Debug and Release; `verify-acceptance-run.ps1` reports the cumulative active set with empty lists; `gateRuns[]` and `gateDurations[]` from that run are recorded by `finalize-closing-pr.ps1 -Phase PreMerge` before merge, and `mergeCommit`/`mainGateRun` by `-Phase PostMerge` after merge (D-13).

### Dependencies
- phase-cli-bundle-and-key-actions-h3/stage-cli-and-bundle-drivers
- phase-cli-bundle-and-key-actions-h3/stage-key-material-drivers
- phase-corpus-and-golden-actions-h2/stage-h2-case-switch-on

### Test Scenarios
- [ ] Scenario: H3 CLI cases without files pass -- Given the active `stage-h3` cases whose `cli.run` steps use an in-memory file view, When the gate runs on all four legs, Then each expanded test passes [proof: in-process; deps: none]
- [ ] Scenario: H3 CLI, bundle and key cases with files pass -- Given the active `stage-h3` cases using workspaces, bundles on disk and generated keys, When the gate runs, Then each expanded test passes and no workspace remains [proof: service:local-fs; deps: TempDirFixture under the OS temp dir]
- [ ] Scenario: H3 CLI output equals OPA -- Given the active `stage-h3` cases comparing CLI output with CLI goldens, When the gate runs, Then each `golden.compare` returns `match: true` [proof: golden; deps: embedded `testdata/opa-1.23.0/cli/**` goldens generated off-gate by `opa` 1.23.0]
- [ ] Scenario: No H3 case reaches a PG-21 step -- Given the checked-out suites, When `AcceptanceGuardTests` runs, Then no `active` case uses `bundle.sign`, `bundle.applyDelta` or `bundle.read` with `verificationKey` [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]

# Phase 5: Network Host Telemetry and Store Actions H4

## Dependencies
- phase-engine-and-fixture-actions-h1

## Stage 5.1: Loopback HTTP Fixture and Stub Driver

### Implementation Steps
- [ ] Add `LoopbackHttpFixture` to `tests/OpaNet.TestFixtures`: Kestrel in the test process bound to `127.0.0.1:0`, port read back, route table, request journal, delays through `FakeTimeProvider`, faults (status, reset, truncated body) and optional TLS with a generated certificate.
- [ ] Allow-list `LoopbackHttpFixture.cs` (and only it) for socket binding in the `HygieneScanner` allow-list.
- [ ] Add `HttpStubDriver` for `httpstub.start`, `httpstub.requests` and `httpstub.update`; stubs register on the case `ResourceStack`.
- [ ] Replace the `OpaNetActions.HttpStub.cs` stubs with thin handlers; add the three actions to `OpaNetActions.Implemented`.
- [ ] Add `LoopbackHttpFixtureTests` and `HttpStubDriverTests` (parameters, error results, capture shape, port release through `case.end`).

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: Stub binds only loopback on an OS-assigned port -- Given `httpstub.start` with one route, When it starts, Then `baseUrl` host is `127.0.0.1` and the port is non-zero and was not configured [proof: service:loopback-http; deps: LoopbackHttpFixture, in-process Kestrel on 127.0.0.1:0, shipped with the SDK]
- [ ] Scenario: Requests are journaled -- Given a stub route `GET /v1/x` and two requests from an `HttpClient`, When `httpstub.requests` runs, Then it returns both requests in order with method, path and headers [proof: service:loopback-http; deps: LoopbackHttpFixture on 127.0.0.1:0]
- [ ] Scenario: Port is released at case end -- Given a started stub, When `case.end` runs, Then a new connection to its port is refused and `leaks` is empty [proof: service:loopback-http; deps: LoopbackHttpFixture on 127.0.0.1:0]
- [ ] Scenario: Socket binding is allowed only in the fixture -- Given the checked-out test sources, When `TestHygieneTests` runs, Then the only allow-listed bind is in `LoopbackHttpFixture.cs` [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]

## Stage 5.2: Designer Host Capture Tooling

### Implementation Steps
- [ ] Add `DesignerHostBehaviorProbe` to `tests/OpaNet.Designer.Host.Tests` producing the architecture 9.5 keys (`webRoot`, `staticWebAssets`, `settings.Harness:Sentinel`, `settings.Workspace:Root`, `services.sentinel`, `static.probe`, `lsp.connect`, `default.webRootIsProjectWwwroot`, `default.settings.Harness:Sentinel`) with paths relative to a `TempDirFixture` root.
- [ ] Add `HarnessBaselineCapture.CaptureDesignerHostFactoryBaselines` (`[BaselineInfrastructure]`) writing `designer-host-factory-behavior.v1.txt`, `designer-host-factory.premove.cs.txt`, `designer-host-factory-api.v1.txt` and `moved-test-inventory.v1.txt`, deterministic across two runs; no file moves in this PR.
- [ ] Merge this capture-tooling PR to `main` on its own; its merge commit is the capture commit `C` for the designer move (HC-20).

### Dependencies
- phase-corpus-and-golden-actions-h2/stage-conformance-capture-tooling

### Test Scenarios
- [ ] Scenario: Probe exercises every factory branch -- Given a factory built with sentinel settings, web root and test services, When `DesignerHostBehaviorProbe` runs, Then it emits all nine keys with `webRoot <root>/web`, `services.sentinel same-instance` and `lsp.connect Open Closed /lsp` [proof: service:designer-host; deps: DesignerHostFactory on TestServer, in memory, no socket]
- [ ] Scenario: Capture is deterministic -- Given the unmoved factory, When `CaptureDesignerHostFactoryBaselines` runs on the gate, Then the four files are non-empty and byte-equal across two runs [proof: service:local-fs; deps: TempDirFixture as probe root and output directory]

## Stage 5.3: Designer Host Factory Move

### Implementation Steps
- [ ] First commit of the move PR: capture at `C` into `testdata/harness-baselines/designer-host/` with its own append-only `baselines.meta.json`, add `HarnessBaselineTests` for the designer (behaviour, API, source with namespace-line replacement, inventory containment, closed marker, meta) and embed the baselines; the gate passes on the unmoved code.
- [ ] Move `tests/OpaNet.Designer.Host.Tests/DesignerHostFactory.cs` to `tests/OpaNet.TestFixtures/DesignerHostFactory.cs`, changing only the `namespace` line; add the `Microsoft.AspNetCore.Mvc.Testing` and designer-host references the fixture project needs (CPM, no versions in the csproj).
- [ ] Update every `using` in `tests/OpaNet.Designer.Host.Tests` and in `tests/Steps` that referenced the old namespace; keep all test assertions unchanged.
- [ ] Have a reviewer other than the author run `scripts/replay-baseline-capture.ps1 -Directory testdata/harness-baselines/designer-host` and record the verdict as `baselineCapture[].reproducedBy`.

### Dependencies
- phase-network-host-telemetry-and-store-actions-h4/stage-designer-host-capture-tooling

### Test Scenarios
- [ ] Scenario: Factory behaviour is byte-identical after the move -- Given the embedded `designer-host-factory-behavior.v1.txt`, When `HarnessBaselineTests` reruns the probe against the moved factory, Then `GoldenComparer` reports `match: true` with no normalizer [proof: golden; deps: baselines captured off-gate at `C`; the probe runs on DesignerHostFactory over TestServer with a TempDirFixture root]
- [ ] Scenario: Moved source differs only by namespace -- Given the embedded `designer-host-factory.premove.cs.txt`, When the test reads the moved `tests/OpaNet.TestFixtures/DesignerHostFactory.cs` from the checkout and replaces only the namespace line, Then the bytes are equal after line-ending normalisation [proof: golden; deps: embedded baseline captured at `C`; moved file read from the `actions/checkout` working tree]
- [ ] Scenario: Existing designer tests still pass -- Given the moved factory, When `tests/OpaNet.Designer.Host.Tests` runs on the gate, Then 0 tests fail and `InventoryContainsBaseline` finds every original test [proof: service:designer-host; deps: DesignerHostFactory on TestServer, in memory]

## Stage 5.4: Designer Host Driver

### Implementation Steps
- [ ] Add `HostDriver.Start` for `host.start` `mode: testServer` over `DesignerHostFactory` (workspace from the case, settings, test services) and `host.stop`; hosts register on the case `ResourceStack`.
- [ ] Add `host.request` over `CreateClient()` with method, path, headers, body; capture status, headers, body and parsed JSON.
- [ ] Add `host.lsp` over `ConnectLspAsync()` (initialize, didOpen, request/response pairs, close).
- [ ] Add `host.start` `mode: process`: launch `dotnet <published OpaNet.Designer.Host.dll> --urls http://127.0.0.1:0`, poll for `Now listening on:` (never sleep), fail fast with a clear message when the published host is absent (ID-3, HC-9).
- [ ] Replace the `OpaNetActions.Host.cs` stubs with thin handlers; add the four actions to `OpaNetActions.Implemented`.
- [ ] Add `HostDriverTests` (parameters, error results, capture shape, disposal through `case.end`) and `HostDriverProcessIntegrationTests` with class-level `[TestCategory("ci-only")]`, excluded from the gate by the UnitTest project filter (Stage 1.1) and run by `acceptance-process`.

### Dependencies
- phase-network-host-telemetry-and-store-actions-h4/stage-designer-host-factory-move

### Test Scenarios
- [ ] Scenario: Request through the in-memory host -- Given `host.start` `mode: testServer` with a workspace holding `policy.rego`, When `host.request` `GET /healthz` runs (the route `src/OpaNet.Designer.Host/Program.cs` maps to `HealthResponse`), Then the capture has status 200 and `json.status` equals `ok` with a non-empty `json.version` and `json.opaCapabilities` [proof: service:designer-host; deps: DesignerHostFactory on TestServer, in memory]
- [ ] Scenario: LSP session opens and closes -- Given a started test-server host, When `host.lsp` runs `initialize` and closes, Then the capture shows the server capabilities and `case.end` reports no leak [proof: service:designer-host; deps: DesignerHostFactory on TestServer]
- [ ] Scenario: Process mode fails fast without a published host -- Given `host.start` `mode: process` and no published host path, When it runs, Then `ActionException.Failed` names the missing host path, no child process was started and `case.end` reports `leaks: []` [proof: in-process; deps: none]
- [ ] Scenario: Process mode serves on loopback in CI -- Given the published host in `acceptance-process`, When `HostDriverProcessIntegrationTests` (class tagged `ci-only`) starts `mode: process` and requests `GET /healthz`, Then the base address is `127.0.0.1` with an OS-assigned port, the status is 200 and `json.status` equals `ok` [proof: service:designer-host-process; deps: CI job `acceptance-process` publishes the host in the same job (Stage 6.8)]

### Cross-Stage Dependencies
- phase-packed-tool-fuzz-and-repository-actions-h5/stage-acceptance-process-ci-job

## Stage 5.5: Telemetry Concurrency and Store Drivers

### Implementation Steps
- [ ] Add `TelemetryDriver` for `telemetry.listen` and `telemetry.collect`: per-case `ActivityListener` and `MeterListener` on the `RegoTelemetry` sources, keeping only spans whose `TraceId` the current `AcceptanceCase` started (AD-12, R-13).
- [ ] Add the OTLP receiver as a `LoopbackHttpFixture` route `POST /v1/traces` for cases that export telemetry.
- [ ] Add `EngineDriver.EvalMany` for `engine.evalMany` with `Parallel.ForEachAsync` over `PreparedQuery`, engine swap between iterations, seeded cancellation and per-result expectations.
- [ ] Add `StoreDriver` for `store.create`, `store.transact` and `store.contend` over `InMemoryStore` through `IStore` (`BeginRead`, `BeginWrite`, `Read`, `Write`, `Commit`) and `IStoreTransaction`; `StoreException` codes captured as data.
- [ ] Replace the `OpaNetActions.Telemetry.cs`, `OpaNetActions.Store.cs` and `engine.evalMany` stubs with thin handlers; add the six actions to `OpaNetActions.Implemented`.
- [ ] Add `TelemetryDriverTests`, `EvalManyTests` and `StoreDriverTests`.

### Dependencies
- phase-network-host-telemetry-and-store-actions-h4/stage-loopback-http-fixture-and-stub-driver

### Test Scenarios
- [ ] Scenario: Telemetry ignores other cases' spans -- Given two `AcceptanceCase`s each evaluating a query with a listener, When `telemetry.collect` runs in case A, Then every returned span has a `TraceId` started by case A [proof: in-process; deps: none]
- [ ] Scenario: OTLP export reaches the receiver -- Given an engine configured to export to the receiver route, When a query is evaluated and `telemetry.collect` runs, Then the receiver journal holds one `POST /v1/traces` with a non-empty body [proof: service:loopback-http; deps: LoopbackHttpFixture on 127.0.0.1:0]
- [ ] Scenario: Write conflict is captured as data -- Given `store.contend` with two writers on the same path, When both commit, Then exactly one commit succeeds and the other capture carries the `StoreException` code [proof: in-process; deps: none]
- [ ] Scenario: evalMany is deterministic under a seed -- Given `engine.evalMany` of 200 evaluations with `seed: 3` and a swap at iteration 100, When run twice, Then both runs return the same result multiset and the same cancellation points [proof: in-process; deps: none]

## Stage 5.6: H4 Case Switch On

### Implementation Steps
- [ ] Before opening the closing candidate, run `suiterun ledger report --stage stage-h4 --assume-closed` on the branch: every action used by `stage-h4` cases is in `OpaNetActions.Implemented`, and every provider stage other than `stage-h4` is already `closed` (DEP-016 and BND-010 use H3's `cli.run` and `bundle.*`); actions that `stage-h4` itself provides only need to be implemented at this point. Full HC-26 closure, with `stage-h4` closed, is checked afterwards by `AcceptanceGuardTests` on the candidate `headSha` as part of the closing rule.
- [ ] Rehearse the `stage-h4` cases of suites 02, 05, 09 and 13 (1 + 6 + 2 + 3) plus the BND-010 remainder (unless the split moved it to H5) while they stay `pending`, with `--filter "TestCategory=stage-h4&TestCategory=gate"`; fix failures in binding PRs that leave every case `pending`, or apply HC-23.
- [ ] Rehearse the `stage-h4` cases of suites 14, 18 and 19 (8 + 5 + 8); same filter and failure handling.
- [ ] Rehearse the `stage-h4` cases of suites 20, 21, 24, 25 and 29 (1 + 3 + 1 + 1 + 1); same filter and failure handling. OBS-008 (`24-observability.yml`) uses `services.timeProvider` on `engine.build`, which fails the step (PG-17). Move it to `stage-pg-17` under HC-23 in one ledger commit, by the D-17 (d) procedure. Append `OBS-008` to `stage-pg-17` `cases:` in `tests/bdd/stages.yaml`, then run `suiterun ledger apply tests/bdd/suites/24-observability.yml`. The rewrite retags it `stage-pg-17`, keeps `pending`, and refills `owes` (`stage-h4` 47 -> 46, `stage-pg-17` up by 1). Then run `suiterun ledger check` green. List it in the evidence record's `movedCases[]` and `productDefects[]`, which Forge's review crew checks on the closing PR.
- [ ] Rehearse the split remainders POL-001, POL-002, POL-004, POL-005, POL-010, POL-011 (`06-policy-management.yml`) and DEP-016 (`26-deployment-lifecycle.yml`); same filter and failure handling.
- [ ] Open the single H4 closing-candidate PR containing, together: `suiterun ledger apply --activate stage-h4 --closed-in pr-<number>` (number per D-14; Stage 1.8; one run writes the activation and the closure below) for every owed case not moved under HC-23, `stage-h4` `status: closed` with `closedIn: pr-<number>`, and the evidence record including `baselineCapture[]` for the designer move with the reviewer's replay verdict. The same PR updates the H0 E2E active-set counts (D-19).
- [ ] Run the closing rule on the candidate's `headSha` on both OSes, Debug and Release; each leg's acceptance duration goes into `gateDurations[]` through `finalize-closing-pr.ps1 -Phase PreMerge` (D-13), and if any leg exceeds 10 minutes a reviewed `budgetOverrun` note with a remedy must be in the PR body before merge (HC-25, R-7; the PR creator adds it to the open PR, D-13, D-14).

### Dependencies
- phase-network-host-telemetry-and-store-actions-h4/stage-designer-host-driver
- phase-network-host-telemetry-and-store-actions-h4/stage-telemetry-concurrency-and-store-drivers
- phase-network-host-telemetry-and-store-actions-h4/stage-loopback-http-fixture-and-stub-driver
- phase-cli-bundle-and-key-actions-h3/stage-h3-case-switch-on

### Test Scenarios
- [ ] Scenario: H4 stub cases pass -- Given the active `stage-h4` cases that start `httpstub` routes, When the gate runs on all four legs, Then each expanded test passes and no port remains bound [proof: service:loopback-http; deps: LoopbackHttpFixture on 127.0.0.1:0 in the test process]
- [ ] Scenario: H4 designer cases pass -- Given the active `stage-h4` cases using `host.*` `mode: testServer` (including the POL remainders), When the gate runs, Then each expanded test passes [proof: service:designer-host; deps: DesignerHostFactory on TestServer]
- [ ] Scenario: H4 telemetry, concurrency and store cases pass -- Given the active `stage-h4` cases using `telemetry.*`, `engine.evalMany` and `store.*`, When the gate runs, Then each expanded test passes [proof: in-process; deps: none]
- [ ] Scenario: Provider closure holds on the H4 candidate -- Given the H4 closing candidate's `headSha` with `stage-h4` closed in `stages.yaml`, When `AcceptanceGuardTests` runs in its gate, Then the HC-26 rule reports 0 violations for every active case, including H4 cases using H4-provided `host.*` and `httpstub.*` [proof: service:repo-tree; deps: `actions/checkout` working tree of the candidate commit, read-only]
- [ ] Scenario: Gate executed exactly the active set after H4 -- Given H1 to H4 closed, When `verify-acceptance-run.ps1` reads the gate TRX and journal, Then `ledgerCases` equals the `gate`-tagged part of the H1 to H4 `owes` sum (D-19) and every list is empty [proof: service:vstest-trx; deps: TRX and journal from the `build-and-test` job]

# Phase 6: Packed Tool Fuzz and Repository Actions H5

## Dependencies
- phase-cli-bundle-and-key-actions-h3

## Stage 6.1: Background CLI Runs

### Implementation Steps
- [ ] Complete `CliRunContext.Cancellation` in `src/OpaNet.Cli`: long-running commands observe the token and exit with a defined exit code on cancellation; unit tests in `tests/OpaNet.Cli.Tests` (HC-19, additive only).
- [ ] Add `SynchronizedConsole` (thread-safe `IConsole` whose output can be read while the command runs).
- [ ] Add `BackgroundCliDriver` for `cli.start` (runs `CliApp.Run(args, CliRunContext)` on a `Task` with a `CancellationTokenSource` and a `FakeTimeProvider`), `cli.output` (output so far, optional wait-for-text polled on a condition, never a sleep) and `cli.stop` (cancel, await, capture `stopped, exitCode, elapsedMs`).
- [ ] Register background runs on the case `ResourceStack`, so `case.end` cancels a run still alive and reports it in `leaks`.
- [ ] Replace the `cli.start`, `cli.output`, `cli.stop` stubs in `OpaNetActions.Cli.cs`; add them to `OpaNetActions.Implemented`.
- [ ] Add `BackgroundCliDriverTests` (parameters, error results, capture shape, cleanup).

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: cli.stop cancels a running command -- Given `cli.start` of a long-running command with a fake time provider, When `cli.stop` runs, Then the capture has `stopped: true` and the documented cancellation exit code [proof: in-process; deps: none]
- [ ] Scenario: Output is readable while running -- Given a started background run that prints a readiness line, When `cli.output` waits for that line, Then it returns output containing it without the run having ended [proof: in-process; deps: none]
- [ ] Scenario: A forgotten run is a leak -- Given a `cli.start` without `cli.stop`, When `case.end` runs, Then the run is cancelled and `case.end` fails listing it in `leaks` [proof: in-process; deps: none]
- [ ] Scenario: Background run reads workspace files -- Given a workspace with a policy and `cli.start` of a command reading it, When `cli.output` is read, Then it reflects the file's content [proof: service:local-fs; deps: TempDirFixture under the OS temp dir]

## Stage 6.2: Packed Tool Driver

### Implementation Steps
- [ ] Add `ToolDriver` for `tool.install`: generate an offline `nuget.config` in the workspace (only `./packages` as source, E2E-P9-10 procedure) and run `dotnet tool install OpaNet.Cli --tool-path <ws> --add-source <packages> --configfile <generated>`.
- [ ] Add `tool.run` (process with redirected streams, environment passed explicitly, loopback-only arguments) and `tool.uninstall`; installs register on the case `ResourceStack`.
- [ ] Fail fast with a clear message naming `PackagesDir` when `./packages` or the `OpaNet.Cli` package is absent, instead of relying on a generator guard (ID-3, HC-9).
- [ ] Replace the `OpaNetActions.Tool.cs` stubs with thin handlers; add the three actions to `OpaNetActions.Implemented`.
- [ ] Add `ToolDriverTests` (gate: parameters, fail-fast, capture shape) and `ToolDriverIntegrationTests` with class-level `[TestCategory("ci-only")]`; the `OpaNet.Acceptance.UnitTest` project filter `TestCategory!=ci-only` (Stage 1.1) excludes them from a plain solution run, and `acceptance-process` selects them with `--filter "TestCategory=ci-only"` (Stage 6.8).

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: Missing packages fail fast -- Given `AcceptanceRun.PackagesDir` pointing at an empty temp directory, When `tool.install` runs, Then `ActionException.Failed` names the directory and the missing `OpaNet.Cli` package and no `dotnet` process was started [proof: service:local-fs; deps: TempDirFixture as the empty packages directory]
- [ ] Scenario: Offline config contains only the local source -- Given a packages directory, When the driver generates `nuget.config`, Then it lists exactly one package source equal to that directory and clears all others [proof: service:local-fs; deps: TempDirFixture workspace]
- [ ] Scenario: Packed tool installs and runs offline -- Given `./packages` packed in the same job, When `ToolDriverIntegrationTests` runs `tool.install` then `tool.run version`, Then the exit code is 0 and stdout carries the nbgv version, on `ubuntu-latest` and `windows-latest` [proof: service:opanet-tool; deps: CI job `acceptance-process` packs `./packages` in the job and runs the child process on loopback]

### Cross-Stage Dependencies
- phase-packed-tool-fuzz-and-repository-actions-h5/stage-acceptance-process-ci-job

## Stage 6.3: Fuzz Harness and Seeds

### Implementation Steps
- [ ] Create `tests/OpaNet.Fuzz/OpaNet.Fuzz.csproj` (library, explicit `net10.0`, `IsPackable=false`) and add it to `OpaNet.sln` (HC-1, NG-S8).
- [ ] Add the runner contract in `OpaNet.Fuzz`: `IFuzzTarget` (`Name`, `Generate(Random, int iteration)`, `Execute(input, CancellationToken)` returning `ok`, `expectedError:<code>`, `crash` or `timeout`) and `FuzzRunner` (driver-owned `System.Random(seed)`, fixed `budget` of iterations, a per-input watchdog through the token whose expiry is counted in `timeouts`, never asserted as a duration, HC-8); each finding records the target, iteration, input bytes and exception type.
- [ ] Add the `parser` target (`Lexer`, `Parser`, `AstLowerer` over generated and mutated source, FUZ-001) and the `compiler` target with a seeded Rego program generator (`CompilerPipeline`, FUZ-002); the generator is public so the `differential` target of Stage 6.5 reuses it.
- [ ] Add the `evaluator` target (prepared queries over generated programs and inputs through `RegoEngineBuilder`, FUZ-003) and the `json` target (generated and mutated JSON input documents through the runtime value conversion, FUZ-004).
- [ ] Add the `hostApi` target (FUZ-006): seeded HTTP requests sent through the `HttpClient` of the host the case started with `host.start mode: testServer` (Stage 5.4); a 5xx status or an unhandled host exception is a finding.
- [ ] Commit one `testdata/fuzz/<target>/seeds.txt` for each of these five targets -- `testdata/fuzz/parser/seeds.txt` is the exact path FUZ-001 copies with `fixture.copy` -- holding one JSON string literal per line so U+FEFF, U+0000 and lone-surrogate escapes stay ASCII text (HC-13 `-text`), plus `testdata/fuzz/README.md` describing the layout (`<target>/seeds.txt`, `<target>/regressions/` with `.meta.json`) and provenance (6 files; the PG-35 part the harness cases name).
- [ ] Add `FuzzDriver` for `fuzz.run` (`target`, `seed` default 42, `budget`, `replay`), reading `testdata/fuzz/<target>/seeds.txt` through `RepoPath` when it exists (otherwise the target's generator alone); capture `iterations`, `crashes`, `timeouts`, `findings`; a target name with no registered `IFuzzTarget` fails the step with `ActionException.Failed` naming it, never an empty pass.
- [ ] Replace the `OpaNetActions.Fuzz.cs` stub; add `fuzz.run` to `OpaNetActions.Implemented`; add `FuzzRunnerTests` and `FuzzDriverTests` (parameters, error results, capture shape).

### Dependencies
- phase-network-host-telemetry-and-store-actions-h4/stage-designer-host-driver

### Test Scenarios
- [ ] Scenario: Same seed, same inputs -- Given the `compiler` target with `seed: 11` and budget 500, When run twice, Then the SHA-256 of the generated program sequence is equal [proof: in-process; deps: none]
- [ ] Scenario: A planted crash is reported -- Given a test-only `IFuzzTarget` whose `Execute` throws `InvalidOperationException` for input `boom` and a generator that emits `boom` at iteration 3, When `FuzzRunner` runs budget 10, Then `crashes` is 1 and the finding records iteration 3, input `boom` and the exception type [proof: in-process; deps: none]
- [ ] Scenario: Unregistered target fails the step -- Given a fake `fuzz.run` request with `target: nosuch`, When `FuzzDriver` runs, Then `ActionException.Failed` names `nosuch` and no capture is produced [proof: in-process; deps: none]
- [ ] Scenario: Seeded run over committed parser seeds -- Given the committed `testdata/fuzz/parser/seeds.txt`, When `fuzz.run` runs budget 1000 with `seed: 1`, Then it reports `iterations: 1000` and `crashes: 0` [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: FUZ-001 seed file is where the case copies it from -- Given the checked-out tree, When `fixture.copy from: testdata/fuzz/parser/seeds.txt` runs into a case workspace, Then `seeds.path` is non-null and the copied file has at least one line, each a valid JSON string literal [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only; copy target is TempDirFixture]
- [ ] Scenario: hostApi target fuzzes through the in-memory host -- Given `host.start mode: testServer`, When `fuzz.run target: hostApi budget: 50 seed: 42` runs, Then `iterations` is 50 and `findings` is empty [proof: service:designer-host; deps: DesignerHostFactory on TestServer, in memory]

## Stage 6.4: Fuzz Replay Targets and Regression Corpus

### Implementation Steps
- [ ] Add the `yaml` target (bundle `data.yaml` through `BundleReader`'s YAML data path) and the `bundle` target (generated and mutated bundle archives through `BundleReader`).
- [ ] Add the `regex`, `jsonPatch` and `dataPath` targets (regex builtins, `json.patch`, and data-path reads and writes through `InMemoryStore`), each through the public engine or store API.
- [ ] Add the `jwt` and `crypto` targets (`io.jwt.*` and `crypto.*` builtins from `OpaNet.Builtins.Crypto` over generated tokens and inputs).
- [ ] Add the `schema`, `capabilities` and `designerOptions` targets (`OpaNet.Builtins.JsonSchema` schema builtins, capabilities JSON loading in `OpaNet.Compiler`, and the designer host's options binding).
- [ ] Commit regression batch 1 (10 files): exactly one input plus its `<input>.meta.json` (`fixedIn`, `expectedOutcome` `ok` or `error:<code>`) under `testdata/fuzz/<target>/regressions/` for `parser`, `compiler`, `evaluator`, `json` and `hostApi`; an input comes from an existing defect unit test where one exists, otherwise from a seeded run whose observed outcome is reviewed in the PR.
- [ ] Commit regression batch 2 (10 files): one input plus meta, same rules, for `yaml`, `bundle`, `regex`, `jsonPatch` and `dataPath`.
- [ ] Commit regression batch 3 (10 files): one input plus meta, same rules, for `jwt`, `crypto`, `schema`, `capabilities` and `designerOptions`; later regression inputs land in PRs of at most 10 input/meta pairs.
- [ ] Add `FuzzFixtureReferenceTests` to `OpaNet.Acceptance.UnitTest` (gate): parse `30-fuzz-and-regression-testing.yml` with `SuiteDocument` and, for every case tagged `stage-h5`, resolve each repository path its steps name under `testdata/` (`fixture.copy` `from`, `fs.*` `path`, `bundle.read` sources) and the `repo.check` `requireMeta` glob against the checkout; a file or directory must exist and the glob must match at least one input in each of the 15 target directories; each failure names the case id, step index and path.
- [ ] Add `FuzzRegressionTests` to `OpaNet.Acceptance.UnitTest` (gate): for every target directory it replays each input through its target with the watchdog, requires a sibling `.meta.json` and compares the outcome; a failure names the file (the negative half of FUZ-017).
- [ ] Extend `FuzzDriver` `replay: true` to every registered target and add unit tests that the registry holds exactly the 15 non-differential names of the embedded catalog's `fuzz.run` `target` enum.

### Dependencies
- phase-packed-tool-fuzz-and-repository-actions-h5/stage-fuzz-harness-and-seeds

### Test Scenarios
- [ ] Scenario: Registry matches the catalog -- Given the embedded copy of `actions.catalog.yaml`, When the test compares the `fuzz.run` `target` enum with the `FuzzDriver` registry, Then they are equal apart from `differential` (registered by Stage 6.5) [proof: in-process; deps: none -- embedded resource]
- [ ] Scenario: Input without meta fails naming the file -- Given a temp tree with `parser/regressions/a.rego` and no `a.rego.meta.json`, When `FuzzRegressionTests`' replay check runs with that root, Then it fails naming `parser/regressions/a.rego` [proof: service:local-fs; deps: TempDirFixture as a fake `testdata/fuzz` root]
- [ ] Scenario: Different outcome fails naming the file -- Given a temp tree with an input the parser rejects and a `.meta.json` with `expectedOutcome: ok`, When the replay check runs, Then it fails naming the file and both outcomes [proof: service:local-fs; deps: TempDirFixture as a fake `testdata/fuzz` root]
- [ ] Scenario: Owed fuzz fixture references resolve -- Given the checked-out suite 30 and `testdata/fuzz/**`, When `FuzzFixtureReferenceTests` runs, Then FUZ-001's `testdata/fuzz/parser/seeds.txt`, FUZ-017's `testdata/fuzz` and every other `stage-h5` `testdata/` path resolve, and `testdata/fuzz/*/regressions/*` matches inputs in all 15 target directories [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: A missing fixture reference is named -- Given in-memory suite text with a `stage-h5` case whose `fixture.copy` `from` is `testdata/fuzz/parser/nosuch.txt` and a TempDirFixture repository root without it, When the reference check runs, Then it fails naming the case id, the step index and the path [proof: service:local-fs; deps: TempDirFixture as a fake repository root]
- [ ] Scenario: Every committed regression replays clean -- Given the checked-out `testdata/fuzz/*/regressions/` for the 15 targets FUZ-017 lists, When `fuzz.run` with `replay: true` runs per target, Then 15 captures report `crashes: 0` and empty `findings` [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]

## Stage 6.5: Differential Fuzz Script

### Implementation Steps
- [ ] Add `scripts/fuzz-differential.ps1 -ProgramsDir <dir> -Opanet <path> [-Opa opa] -OutDir <dir>` (named by FUZ-019): refuse unless `opa version` is exactly 1.23.0 (the guard of `regen-goldens.ps1`); for each program run `opa eval --format json` and `opanet eval --format json`; compare JSON-normalised stdout and exit code; count programs where `opanet` exits 2 with `opanet_missing_builtins` separately; save each mismatch (program and both outputs) as a candidate fixture under `-OutDir`; print a JSON summary (`iterations`, `crashes`, `findings`, `missingBuiltins`) and exit non-zero on any mismatch. The PD-1 re-sync mode (`-OldOpa`, `-NewOpa`) is not part of FUZ-019 and is not added.
- [ ] Add `scripts/tests/fuzz-differential.Tests.ps1` (Pester) with fake `opa` and `opanet` shim scripts under `TestDrive:` (equal outputs, one mismatch, a missing-builtin exit, a wrong `opa` version) and add it to the `Invoke-Pester` step of `build.yml`.
- [ ] Add the `differential` target to `FuzzDriver`: write `budget` programs from the Stage 6.3 generator with `seed` into `<workspace>/programs`, run `pwsh scripts/fuzz-differential.ps1` with the tool path from the case's `tool.install` and `-OutDir TestResults/fuzz/differential`, and map the JSON summary into the `fuzz.run` capture; fail fast naming `pwsh`, `opa` or the tool when one is absent (HC-9).
- [ ] Document the script under Scripts in `CLAUDE.md` and in the off-gate section of `tests/bdd/README.md`.

### Dependencies
- phase-packed-tool-fuzz-and-repository-actions-h5/stage-fuzz-harness-and-seeds
- phase-packed-tool-fuzz-and-repository-actions-h5/stage-packed-tool-driver

### Test Scenarios
- [ ] Scenario: A mismatch is saved and fails the run -- Given shims where `opa` prints `{"result":true}` and `opanet` prints `{"result":false}` for one of three programs, When the Pester test runs `fuzz-differential.ps1`, Then it exits non-zero, the summary has `findings` of length 1 and `-OutDir` holds one candidate fixture [proof: service:local-fs; deps: Pester `TestDrive:` temp directory on the runner]
- [ ] Scenario: Missing builtins are counted separately -- Given an `opanet` shim exiting 2 with `opanet_missing_builtins` for one program and equal outputs otherwise, When the script runs, Then it exits 0 with `missingBuiltins: 1` and empty `findings` [proof: service:local-fs; deps: Pester `TestDrive:` temp directory on the runner]
- [ ] Scenario: Wrong opa version is refused -- Given an `opa` shim reporting version 1.22.0, When the script runs, Then it exits non-zero before running any program and names the required 1.23.0 [proof: service:local-fs; deps: Pester `TestDrive:` temp directory on the runner]
- [ ] Scenario: differential target fails fast without opa -- Given a fake `fuzz.run target: differential` whose executable search path is an empty TempDirFixture directory, When `FuzzDriver` runs, Then `ActionException.Failed` names `opa` and no process was started [proof: service:local-fs; deps: TempDirFixture as the only search-path directory]

## Stage 6.6: Repository Check and Bench Drivers

### Implementation Steps
- [ ] Add `RepositoryCheckDriver` for `repo.check` with checks `testHygiene` (`HygieneScanner`), `workflowGuard` (the `WorkflowGuardTests` rule functions), `parityMap`, `exclusions` (`exclusions.json` reasons and owners) and `packages` (the `verify-packages.ps1` expectations), reading the checkout through `RepoPath` read-only.
- [ ] Add `testHygiene` args `test` and `requireMeta` (FUZ-017): every file matching the `requireMeta` glob (`testdata/fuzz/*/regressions/*`, excluding `*.meta.json`) has a sibling `.meta.json`, and the named test class (`FuzzRegressionTests`) exists in a scanned test project; each miss is one finding naming the file or class.
- [ ] Add `apiBaseline` reflection mode for SDK-016 (`args.types`, `args.mustNotImplement`): resolve each type and interface name against the assemblies loaded in the test process (`OpaNet`, `OpaNet.Runtime`, `OpaNet.Compiler`, `OpaNet.Syntax`, `OpaNet.Bundles`, the BCL); one finding per `(type, interface)` pair where the type is assignable to the interface, and one per name that does not resolve; `ok` is `findingCount == 0`. The snapshot mode CPT-012 uses (`snapshots`, `simulate`, `raiseMajor`, `sample`) belongs to PG-40 and fails the step with `ActionException.Failed("repo.check apiBaseline: snapshot mode not supported by the harness yet (PG-40)")`.
- [ ] Extract the `WorkflowGuardTests` rule functions into a reusable `WorkflowGuard` class in `tests/OpaNet.TestFixtures` so the test and the driver share one implementation.
- [ ] Add `BenchDriver` for `bench.run` over an in-process dry job of `tests/OpaNet.Benchmarks`; it reports numbers only and never fails on timing (NG-8).
- [ ] Replace the `OpaNetActions.Repository.cs` and `OpaNetActions.Bench.cs` stubs; add `repo.check` and `bench.run` to `OpaNetActions.Implemented`.
- [ ] Add `RepositoryCheckDriverTests` and `BenchDriverTests`.

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: Hygiene check finds an injected violation -- Given a temp tree containing a test file that calls `DateTime.Now`, When `repo.check check: testHygiene` runs with that root, Then it returns one finding with file and line [proof: service:local-fs; deps: TempDirFixture as a fake repository root]
- [ ] Scenario: Checkout passes every repository check -- Given the checked-out repository, When `repo.check` runs `testHygiene`, `workflowGuard`, `exclusions` and `parityMap`, Then each returns 0 findings [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: bench.run reports and never fails on time -- Given `bench.run` of one benchmark in dry mode, When it runs, Then the capture has a numeric `meanNs` and the step succeeds regardless of the value [proof: in-process; deps: none]
- [ ] Scenario: apiBaseline reports a forbidden interface -- Given `repo.check check: apiBaseline` with `types: [System.IO.MemoryStream]` and `mustNotImplement: [System.IDisposable]`, When it runs, Then the capture has `ok: false`, `findingCount: 1` and the finding names `System.IO.MemoryStream` and `System.IDisposable` [proof: in-process; deps: none -- reflection over loaded assemblies]
- [ ] Scenario: apiBaseline passes for the facade and rejects unknown names -- Given `types: [OpaNet.Rego.RegoEngine, OpaNet.Rego.PreparedQuery]` with `mustNotImplement: [System.IDisposable, System.IAsyncDisposable]`, and separately `types: [OpaNet.Rego.NoSuchType]`, When both run, Then the first has `ok: true`, `findingCount: 0` and the second `findingCount: 1` naming the unresolved type [proof: in-process; deps: none -- reflection over loaded assemblies]
- [ ] Scenario: apiBaseline snapshot mode fails loudly -- Given `repo.check check: apiBaseline` with `args.snapshots`, When it runs, Then `ActionException.Failed` names PG-40 and no `ok: false` capture is fabricated [proof: in-process; deps: none]
- [ ] Scenario: requireMeta finds an input without meta -- Given a temp tree with `testdata/fuzz/json/regressions/x.json` and no `x.json.meta.json`, When `repo.check check: testHygiene` runs with `requireMeta: testdata/fuzz/*/regressions/*` on that root, Then `findingCount` is 1 naming `x.json` [proof: service:local-fs; deps: TempDirFixture as a fake repository root]

## Stage 6.7: Selection Scoped Run Verification

### Implementation Steps
- [ ] Add the `expected` verb to `tests/bdd/bindings/dotnet/OpaNet.Acceptance.Cli/Program.cs`: `suiterun expected --selection gate|ci-only|off-gate --assembly <OpaNet.Acceptance.MsTest.dll> --out <file>` calls `AcceptanceExpected.Build(selection)` (Stage 1.5) over the committed suites and the given assembly, stamps `headSha` from `HeadSha.FromProcess()` (Stage 1.5, D-12: the PR head on a `pull_request` run, never the merge commit), and writes the manifest. It is the producer for non-gate selections, because neither the `ci-only` UnitTest filter nor the MsTest-only off-gate run executes `AcceptanceGuardTests`.
- [ ] Extend `scripts/verify-acceptance-run.ps1` with `-Selection gate|ci-only|off-gate` (default `gate`, keeping Stage 1.6 unchanged) and `-HeadSha` (default: the D-12 order mirrored in PowerShell -- `pull_request.head.sha` from `$env:GITHUB_EVENT_PATH` when `$env:GITHUB_EVENT_NAME` is `pull_request`, failing when it is missing, else `$env:GITHUB_SHA`, else `git rev-parse HEAD`; never `git rev-parse HEAD` on a `pull_request` run, where it is the merge commit): read `acceptance-expected.json` and `acceptance-executed.jsonl` from `-ResultsDirectory`; reject a manifest whose `selection` differs from `-Selection` or whose `headSha` differs from `-HeadSha`; require the journal file when `expectedCaseRows` is non-empty; apply rules 1-4 of Stage 1.6 to the manifest's `ledgerCases`, `expectedCaseRows` and `expectedTrxTests`; fail a TRX with 0 results when the selection's expected set is non-empty.
- [ ] Add `scripts/run-acceptance-selection.ps1 -Selection ci-only|off-gate [-Configuration Release]`, the single entry for every non-gate verification: (1) delete and recreate `TestResults/<selection>` so the journal starts empty; (2) `dotnet build tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest -c <cfg>`; (3) `dotnet run --project tests/bdd/bindings/dotnet/OpaNet.Acceptance.Cli -c <cfg> -- expected --selection <selection> --assembly <built MsTest dll> --out TestResults/<selection>/acceptance-expected.json`; (4) with `OPANET_ACCEPTANCE_JOURNAL=TestResults/<selection>/acceptance-executed.jsonl` set for that child process only, `dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest -c <cfg> --no-build --filter "TestCategory=active&TestCategory=<selection>" --logger trx --results-directory TestResults/<selection>`; (5) `verify-acceptance-run.ps1 -Selection <selection> -ResultsDirectory TestResults/<selection>`; exit non-zero when any step fails (a filter matching no test passes only when the manifest's `expectedTrxTests` is empty).
- [ ] Add `scripts/tests/run-acceptance-selection.Tests.ps1` (Pester, a `dotnet` shim under `TestDrive:` that logs argv and `OPANET_ACCEPTANCE_JOURNAL`) and extend `scripts/tests/verify-acceptance-run.Tests.ps1` with the non-empty selection success, selection mismatch, `headSha` mismatch, missing journal, zero-result and `-HeadSha` default (D-12) cases; add the new file to the `Invoke-Pester` step of `build.yml`.
- [ ] Document `run-acceptance-selection.ps1` as the only supported `ci-only` and off-gate verification command in `tests/bdd/README.md` and the Scripts section of `CLAUDE.md`.

### Dependencies
- phase-harness-foundation-h0/stage-ledger-tool-and-case-tagging
- phase-harness-foundation-h0/stage-acceptance-guards-and-hygiene-scanner
- phase-harness-foundation-h0/stage-gate-execution-identity-check

### Test Scenarios
- [ ] Scenario: Non-empty ci-only selection verifies -- Given a `TestDrive:` manifest with `selection: ci-only`, `headSha: abc123`, `ledgerCases: 1` and one row and one TRX test for `Suite_26.DEP-009`, plus a journal and TRX containing exactly that test `Passed`, When `verify-acceptance-run.ps1 -Selection ci-only -HeadSha abc123` runs, Then it exits 0 with `ledgerCases: 1` and empty `missing`, `unexpected`, `duplicates` and `failed` [proof: service:local-fs; deps: Pester `TestDrive:` temp directory on the runner]
- [ ] Scenario: Zero-result TRX is rejected for a non-empty selection -- Given a manifest whose `off-gate` sets list `Suite_30.FUZ-019` and a TRX with 0 results, When `verify-acceptance-run.ps1 -Selection off-gate` runs, Then it exits non-zero with `missing: [Suite_30.FUZ-019]` [proof: service:local-fs; deps: Pester `TestDrive:` temp directory on the runner]
- [ ] Scenario: Manifest of another selection or commit is rejected -- Given a manifest with `selection: gate`, and separately one with `headSha: aaa111`, When the verifier runs with `-Selection off-gate`, and with `-Selection gate -HeadSha bbb222`, Then each exits non-zero naming the two selections or the two commits [proof: service:local-fs; deps: Pester `TestDrive:` temp directory on the runner]
- [ ] Scenario: Missing journal is rejected -- Given a manifest with one `expectedCaseRows` entry and a matching TRX but no `acceptance-executed.jsonl`, When the verifier runs, Then it exits non-zero naming the missing journal [proof: service:local-fs; deps: Pester `TestDrive:` temp directory on the runner]
- [ ] Scenario: Wrapper wires manifest, fresh journal and filter in order -- Given the `dotnet` shim and a stale `TestDrive:/TestResults/off-gate/acceptance-executed.jsonl` line, When `run-acceptance-selection.ps1 -Selection off-gate` runs, Then the shim log shows `build`, then `run ... expected --selection off-gate`, then `test` with `OPANET_ACCEPTANCE_JOURNAL` equal to `TestResults/off-gate/acceptance-executed.jsonl` and filter `TestCategory=active&TestCategory=off-gate`, and the stale line is gone before the `test` call [proof: service:local-fs; deps: Pester `TestDrive:` temp directory and `dotnet` shim on the runner]
- [ ] Scenario: Verifier defaults headSha to the PR head -- Given a `TestDrive:` event file `{"pull_request":{"head":{"sha":"hhh111"}}}`, `GITHUB_EVENT_NAME=pull_request`, `GITHUB_EVENT_PATH` pointing at it, `GITHUB_SHA=mmm000`, and an otherwise passing manifest, When `verify-acceptance-run.ps1` runs without `-HeadSha` against a manifest with `headSha: hhh111` and then one with `headSha: mmm000`, Then the first exits 0 and the second exits non-zero naming `hhh111` and `mmm000` [proof: service:local-fs; deps: Pester `TestDrive:` temp directory on the runner; variables set and restored inside the test]
- [ ] Scenario: expected verb writes a selection manifest from the built assembly -- Given the built `OpaNet.Acceptance.MsTest.dll` and the checked-out suites, When `suiterun expected --selection off-gate --out <TempDirFixture>/m.json` runs as a child process with `GITHUB_EVENT_NAME`, `GITHUB_EVENT_PATH` and `GITHUB_SHA` removed from its environment, Then `m.json` has `selection: off-gate`, `headSha` equal to `git rev-parse HEAD` of the checkout (D-12 workstation branch), and `expectedTrxTests` equal to the generated methods carrying `active` and `off-gate` [proof: service:local-fs; deps: TempDirFixture output; checkout read-only]

## Stage 6.8: Acceptance Process CI Job

### Implementation Steps
- [ ] Add job `acceptance-process` to `.github/workflows/build.yml` (Release, matrix `ubuntu-latest` and `windows-latest`, job-level `OPANET_ACCEPTANCE_PROCESS: '1'`): checkout, restore, build, `dotnet pack` the packable set into `./packages` exactly as the Release/ubuntu leg does, `scripts/verify-packages.ps1`, and the offline tool install smoke check.
- [ ] In the same job publish the designer host (`dotnet publish src/OpaNet.Designer.Host -c Release -o artifacts/designer-host`) and pass the published path and `./packages` to the acceptance run through environment variables read by `AcceptanceRun`.
- [ ] Run `pwsh scripts/run-acceptance-selection.ps1 -Selection ci-only -Configuration Release` (Stage 6.7: fresh `TestResults/ci-only`, manifest from the `expected` verb on this checkout, journal, MsTest run with `TestCategory=active&TestCategory=ci-only`, then `verify-acceptance-run.ps1 -Selection ci-only`; AD-8, HC-21; not `&process`), then `dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.UnitTest -c Release --filter "TestCategory=ci-only" --logger trx --results-directory TestResults/ci-only-unit`; the command-line filters replace the project filters of Stage 1.1.
- [ ] Upload `TestResults/ci-only/` (TRX, journal, manifest), `TestResults/ci-only-unit/`, the runtime's `results.xml` (`BDD_SUITE_RECORD_PATH`) and tool and host logs as artifacts; no `continue-on-error`.
- [ ] Extend `WorkflowGuardTests`: the job exists on both OSes, it runs `run-acceptance-selection.ps1 -Selection ci-only` and no direct `dotnet test` of `OpaNet.Acceptance.MsTest`, its UnitTest filter is exactly `TestCategory=ci-only`, it sets `OPANET_ACCEPTANCE_PROCESS`, no other job sets it, its pack list equals the Release/ubuntu pack list, and no workflow sets `OPANET_CAPTURE_BASELINES`.
- [ ] Mark `acceptance-process` as required for PRs that activate a `ci-only` case (PR template checklist line and `CLAUDE.md` GitHub Actions section).

### Dependencies
- phase-packed-tool-fuzz-and-repository-actions-h5/stage-selection-scoped-run-verification

### Test Scenarios
- [ ] Scenario: Workflow rule rejects a direct MsTest run -- Given an in-memory `build.yml` whose `acceptance-process` job runs `dotnet test ... OpaNet.Acceptance.MsTest --filter "TestCategory=active&TestCategory=ci-only&TestCategory=process"` instead of the wrapper, When the `WorkflowGuard` rule evaluates it, Then it fails naming `run-acceptance-selection.ps1 -Selection ci-only` [proof: in-process; deps: none]
- [ ] Scenario: Committed workflow keeps the job in sync -- Given the checked-out `.github/workflows/build.yml`, When `WorkflowGuardTests` runs, Then `acceptance-process` exists for both OSes, runs `run-acceptance-selection.ps1 -Selection ci-only` and has the same pack list as the Release/ubuntu leg [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: Job packs and installs the tool offline -- Given a PR run of `acceptance-process`, When the pack, verify and offline install steps run on both OSes, Then `verify-packages.ps1` passes and the installed `opanet --version` exits 0 [proof: service:opanet-tool; deps: CI job `acceptance-process` packs `./packages` in the same job]
- [ ] Scenario: Committed workflow sets the UnitTest filter and override -- Given the checked-out `.github/workflows/build.yml`, When `WorkflowGuardTests` runs, Then the `acceptance-process` UnitTest step filter is exactly `TestCategory=ci-only`, the job sets `OPANET_ACCEPTANCE_PROCESS` and no other job does [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: CI job verifies the ci-only selection on its PR head -- Given a PR run of `acceptance-process` on both OSes, When `run-acceptance-selection.ps1 -Selection ci-only` completes, Then the uploaded `TestResults/ci-only/acceptance-expected.json` has `selection: ci-only` and `headSha` equal to the run's `github.event.pull_request.head.sha` (not the checked-out merge commit `GITHUB_SHA`, D-12), the journal exists, and the verifier exits 0 [proof: service:vstest-trx; deps: TRX, journal and manifest written by the `acceptance-process` job in the same run]

## Stage 6.9: H5 Case Switch On

### Implementation Steps
- [ ] Before opening the closing candidate, run `suiterun ledger report --stage stage-h5 --assume-closed` on the branch: every action used by `stage-h5` cases is in `OpaNetActions.Implemented`, and every provider stage other than `stage-h5` is already `closed` (FUZ cases also use H4's `host.*` and `httpstub.*`, WASM-013 uses H2's `conformance.run`); actions that `stage-h5` itself provides only need to be implemented at this point. Full HC-26 closure, with `stage-h5` closed, is checked afterwards by `AcceptanceGuardTests` on the candidate `headSha` as part of the closing rule.
- [ ] Rehearse the gate `stage-h5` cases of suites 01, 07, 14 and 25 (1 + 1 + 1 + 2) while they stay `pending`, with `--filter "TestCategory=stage-h5&TestCategory=gate"`; merge binding fixes or HC-23 deferrals with the cases still `pending`.
- [ ] Rehearse the 8 gate `stage-h5` cases of suite 30 (FUZ-001 to FUZ-006, FUZ-017, FUZ-018) the same way; a failing target is fixed in Stage 6.3 or 6.4 code, not by editing the corpus outcome to match.
- [ ] Rehearse the `ci-only` `stage-h5` cases (DEP-009 in suite 26, the WASM-013 remainder, and BND-010 if the split moved it here) locally with `OPANET_ACCEPTANCE_PROCESS=1`, packages packed from the same commit and `--filter "TestCategory=stage-h5&TestCategory=ci-only"`.
- [ ] Open the single H5 closing-candidate PR containing, together: `suiterun ledger apply --activate stage-h5 --closed-in pr-<number>` (number per D-14; Stage 1.8; one run writes the activation and the closure below) for every `stage-h5` case including FUZ-019, `stage-h5` `closed` with `closedIn` in `stages.yaml`, and the evidence record; no earlier PR activates an H5 case. The same PR updates the H0 E2E active-set counts (D-19).
- [ ] Run the closing rule on the candidate's `headSha`: the gate on both OSes and both configurations, and `acceptance-process` on both OSes (its `run-acceptance-selection.ps1 -Selection ci-only` step builds the manifest, journal and TRX on that commit).
- [ ] On the same candidate `headSha`, where FUZ-019 is already `active`, the stage owner runs `pwsh scripts/run-acceptance-selection.ps1 -Selection off-gate -Configuration Release` with `opa` 1.23.0 on `PATH` and `./packages` packed from that commit; it recreates `TestResults/off-gate/`, writes the manifest with the `expected` verb stamped with that `headSha`, runs MsTest with a fresh journal and `TestCategory=active&TestCategory=off-gate`, then runs `verify-acceptance-run.ps1 -Selection off-gate`; the result must list `Suite_30.FUZ-019` executed and `Passed`, total at least 1 and notExecuted 0, so a zero-test TRX cannot pass (AD-8, HC-22).
- [ ] Attach the `TestResults/off-gate/` TRX, journal and manifest to the evidence record as `offGateTrx` with the `headSha` it ran on, while `acceptanceProcessRun` and `gateDurations[]` are recorded by `finalize-closing-pr.ps1 -Phase PreMerge` before merge (D-13); if FUZ-019 fails, fix it or move it out with HC-23 in the same candidate and rerun, never merge with FUZ-019 active and unproven.

### Dependencies
- phase-packed-tool-fuzz-and-repository-actions-h5/stage-background-cli-runs
- phase-packed-tool-fuzz-and-repository-actions-h5/stage-packed-tool-driver
- phase-packed-tool-fuzz-and-repository-actions-h5/stage-fuzz-harness-and-seeds
- phase-packed-tool-fuzz-and-repository-actions-h5/stage-fuzz-replay-targets-and-regression-corpus
- phase-packed-tool-fuzz-and-repository-actions-h5/stage-differential-fuzz-script
- phase-packed-tool-fuzz-and-repository-actions-h5/stage-repository-check-and-bench-drivers
- phase-packed-tool-fuzz-and-repository-actions-h5/stage-selection-scoped-run-verification
- phase-packed-tool-fuzz-and-repository-actions-h5/stage-acceptance-process-ci-job
- phase-network-host-telemetry-and-store-actions-h4/stage-h4-case-switch-on

### Test Scenarios
- [ ] Scenario: H5 gate cases pass -- Given the closing candidate with the gate `stage-h5` cases using `cli.start/output/stop` and `bench.run` active, When the gate runs on all four legs, Then each expanded test passes [proof: in-process; deps: none]
- [ ] Scenario: H5 fuzz and repository cases pass -- Given the closing candidate with the `stage-h5` cases using `fuzz.run` and `repo.check` active, When the gate runs, Then each expanded test passes and SDK-016 reports `findingCount: 0` [proof: service:repo-tree; deps: `actions/checkout` working tree with `testdata/fuzz/**`, read-only]
- [ ] Scenario: Non-process ci-only case runs in the CI job -- Given DEP-009 (`local-fs, ci-only`) active in the candidate, When `acceptance-process` runs on both OSes, Then DEP-009 is present in its TRX as `Passed` and absent from the gate TRX [proof: service:local-fs; deps: TempDirFixture on the `acceptance-process` job runner]
- [ ] Scenario: Packed-tool cases pass in the CI job -- Given the active `stage-h5` cases using `tool.*`, When `acceptance-process` runs on both OSes, Then each is `Passed` with notExecuted 0 [proof: service:opanet-tool; deps: CI job `acceptance-process` packs `./packages` in the job]
- [ ] Scenario: Override selects the ci-only unit tests -- Given the candidate's `acceptance-process` run, When the `OpaNet.Acceptance.UnitTest` step runs with `--filter "TestCategory=ci-only"`, Then its TRX contains `CiOnlyFilterCanaryTests`, `ToolDriverIntegrationTests` and `HostDriverProcessIntegrationTests`, all `Passed`, with notExecuted 0 [proof: service:opanet-tool; deps: CI job `acceptance-process` packs `./packages`, publishes the host and sets `OPANET_ACCEPTANCE_PROCESS=1`]
- [ ] Scenario: Provider closure holds on the H5 candidate -- Given the H5 closing candidate's `headSha` with `stage-h5` closed in `stages.yaml`, When `AcceptanceGuardTests` runs in its gate, Then the HC-26 rule reports 0 violations, including cases using H5-provided `fuzz.run`, `repo.check` and `tool.*` [proof: service:repo-tree; deps: `actions/checkout` working tree of the candidate commit, read-only]
- [ ] Scenario: Off-gate evidence names an executed FUZ-019 -- Given the candidate `headSha` with FUZ-019 active, When `verify-acceptance-run.ps1 -Selection off-gate` checks the attached `offGateTrx` TRX, journal and manifest, Then it reports FUZ-019 `Passed` in both TRX and journal, total at least 1, notExecuted 0, and the manifest `headSha` equals the candidate's [proof: golden; deps: manual off-gate run by the stage owner with `opa` 1.23.0 (AD-8); not a gate dependency]

# Phase 7: Integration Fixtures H6

## Dependencies
- phase-engine-and-fixture-actions-h1

## Stage 7.1: Kubernetes Admission Fixtures

### Implementation Steps
- [ ] Add `testdata/integration/k8s/` with the AdmissionReview inputs, policies and data named by the `stage-h6` cases of `27-kubernetes-integration.yml` (2 cases), authored here or copied from Apache-2.0 sources with attribution kept beside them (HC-14, HC-13 `-text`).
- [ ] Add `IntegrationFixtureTests` to `OpaNet.Acceptance.UnitTest`: every `.rego` under `testdata/integration/**` compiles through `RegoEngineBuilder` with OpaNet's registered builtins only, and every path a `stage-h6` case names in `fixture.copy` exists.
- [ ] Add an attribution check to `IntegrationFixtureTests`: a fixture directory containing copied content carries a `NOTICE` or `LICENSE` file.

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: Kubernetes fixtures use registered builtins only -- Given the checked-out `testdata/integration/k8s/**`, When `IntegrationFixtureTests` compiles every policy, Then each compiles with 0 errors and 0 missing builtins [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: Every Kubernetes path named by a case exists -- Given the checked-out suite 27, When `IntegrationFixtureTests` collects `fixture.copy` sources of its `stage-h6` cases, Then each path exists under `testdata/integration/k8s/` [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]

## Stage 7.2: Application Authorization Fixtures

### Implementation Steps
- [ ] Add `testdata/integration/authz/` with the policies, data and inputs named by the `stage-h6` cases of `28-application-and-authorization-integration.yml` (6 cases), using only registered builtins (HC-14).
- [ ] Extend `IntegrationFixtureTests` to cover `testdata/integration/authz/**` and suite 28's `fixture.copy` paths.

### Dependencies
- phase-integration-fixtures-h6/stage-kubernetes-admission-fixtures

### Test Scenarios
- [ ] Scenario: Authorization fixtures compile -- Given the checked-out `testdata/integration/authz/**`, When `IntegrationFixtureTests` compiles every policy, Then each compiles with 0 errors [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: Authorization fixtures evaluate as the cases expect -- Given the authz policy and one allow and one deny input copied into a workspace, When `engine.build` and `engine.eval` run, Then the results are `true` and `false` [proof: service:local-fs; deps: `fixture.copy` into a TempDirFixture workspace]

## Stage 7.3: Infrastructure and Pipeline Fixtures

### Implementation Steps
- [ ] Add `testdata/integration/terraform/`, `testdata/integration/cicd/` and `testdata/integration/cloud/` with the plans, pipeline definitions, policies and inputs named by the `stage-h6` case of `26-deployment-lifecycle.yml` and any other `stage-h6` case that names them (HC-14).
- [ ] Extend `IntegrationFixtureTests` to cover the three directories.

### Dependencies
- phase-integration-fixtures-h6/stage-kubernetes-admission-fixtures

### Test Scenarios
- [ ] Scenario: Infrastructure fixtures compile -- Given the checked-out `testdata/integration/{terraform,cicd,cloud}/**`, When `IntegrationFixtureTests` compiles every policy, Then each compiles with 0 errors and 0 missing builtins [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: Fixtures keep raw line endings -- Given the checked-out `.gitattributes`, When `IntegrationFixtureTests` asks `git check-attr text` for a file under `testdata/integration/`, Then the attribute is `unset` [proof: service:repo-tree; deps: `actions/checkout` working tree with git metadata, read-only]

## Stage 7.4: H6 Case Switch On

### Implementation Steps
- [ ] Before opening the closing candidate, run `suiterun ledger report --stage stage-h6 --assume-closed` on the branch: every action used by `stage-h6` cases is in `OpaNetActions.Implemented`, and every provider stage other than `stage-h6` is already `closed` (suite 28 cases also use `cli.run`, `conformance.run`, `fixture.keys` and `httpstub.*`); actions that `stage-h6` itself provides only need to be implemented at this point. Full HC-26 closure, with `stage-h6` closed, is checked afterwards by `AcceptanceGuardTests` on the candidate `headSha` as part of the closing rule.
- [ ] Rehearse the `stage-h6` cases of suites 26 and 27 (1 + 2) while they stay `pending`, with `--filter "TestCategory=stage-h6&TestCategory=gate"`; fix failures in fixture or binding PRs that leave every case `pending`, or apply HC-23.
- [ ] Rehearse the `stage-h6` cases of suite 28 (6); same filter and failure handling.
- [ ] Open the single H6 closing-candidate PR containing, together: `suiterun ledger apply --activate stage-h6 --closed-in pr-<number>` (number per D-14; Stage 1.8; one run writes the activation and the closure below) for every owed case not moved under HC-23, `stage-h6` `status: closed` with `closedIn: pr-<number>`, and the evidence record. The same PR updates the H0 E2E active-set counts (D-19).
- [ ] Run the closing rule on the candidate's `headSha` on both OSes, Debug and Release; `gateRuns[]` and `gateDurations[]` from that run are recorded by `finalize-closing-pr.ps1 -Phase PreMerge` before merge, and `mergeCommit`/`mainGateRun` by `-Phase PostMerge` after merge (D-13).

### Dependencies
- phase-integration-fixtures-h6/stage-kubernetes-admission-fixtures
- phase-integration-fixtures-h6/stage-application-authorization-fixtures
- phase-integration-fixtures-h6/stage-infrastructure-and-pipeline-fixtures
- phase-packed-tool-fuzz-and-repository-actions-h5/stage-h5-case-switch-on

### Test Scenarios
- [ ] Scenario: H6 integration cases pass -- Given the 10 active `stage-h6` cases, When the gate runs on all four legs, Then each expanded test passes [proof: service:local-fs; deps: `fixture.copy` of committed fixtures into a TempDirFixture workspace]
- [ ] Scenario: H6 fixtures come from the tree -- Given the active `stage-h6` cases, When `AcceptanceGuardTests` checks their `fixture.copy` sources, Then every source is under `testdata/integration/` and exists [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: Gate executed exactly the active set after H6 -- Given H0 to H6 closed, When `verify-acceptance-run.ps1` reads the gate TRX and journal, Then `ledgerCases` equals the gate part of the H1 to H6 `owes` and every list is empty [proof: service:vstest-trx; deps: TRX and journal from the `build-and-test` job]

# Phase 8: Story Close Out

## Dependencies
- phase-corpus-and-golden-actions-h2
- phase-cli-bundle-and-key-actions-h3
- phase-network-host-telemetry-and-store-actions-h4
- phase-packed-tool-fuzz-and-repository-actions-h5
- phase-integration-fixtures-h6

## Stage 8.1: Story Completion Verification

### Implementation Steps
- [ ] Run `suiterun ledger report` on `main` and confirm: `stage-h0` to `stage-h6` closed with `closedIn`; every harness-stage case `active`; pending cases only in `stage-pg-*`, Defer and Out; owed total 206 minus the recorded `movedCases[]`.
- [ ] Confirm cumulative HC-23 moves out of H1 to H6 stay at or below 10% of the owed total (20 of the provisional 206); otherwise stop and return to the operator.
- [ ] Confirm every stage's evidence record has its post-merge `mergeCommit` and `mainGateRun` confirmation, and every move PR has its `reproducedBy` replay verdict.
- [ ] Summarise `gateDurations[]` across the seven evidence records in the final PR, with any approved `budgetOverrun` notes (HC-25).
- [ ] Update the `Document status` row of `docs/test-scenarios/implementation.md` and the status section of `tests/bdd/README.md` to state that H0 to H6 are closed and list pending counts per product stage.

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: Every harness stage is closed and fully active -- Given the checked-out suites and `stages.yaml` on `main`, When `AcceptanceGuardTests` runs, Then `stage-h0` to `stage-h6` are closed, no case tagged `stage-h1` to `stage-h6` is `pending`, and every `active` case's stage is closed [proof: service:repo-tree; deps: `actions/checkout` working tree, read-only]
- [ ] Scenario: Main gate executes exactly the owed gate set -- Given the post-merge `main` commit, When `build-and-test` runs on all four legs, Then `verify-acceptance-run.ps1` reports `ledgerCases` equal to the gate-tagged harness cases with empty `missing`, `unexpected`, `duplicates` and `failed` and `notExecuted` 0 [proof: service:vstest-trx; deps: TRX and journal from the `build-and-test` push run on `main`]
- [ ] Scenario: CI-only harness cases pass on main -- Given the post-merge `main` commit, When `acceptance-process` runs on both OSes, Then every active `ci-only` case is `Passed` with notExecuted 0 [proof: service:opanet-tool; deps: CI job `acceptance-process` packs `./packages` in the job]
- [ ] Scenario: Out-of-scope actions stay stubs and unused -- Given the loaded `OpaNet.Acceptance` assembly, When the test invokes the `server.start`, `server.request`, `server.signal`, `server.logs`, `container.start`, `container.exec` and `load.run` handlers with a fake request, Then each throws `NotImplementedException` and none is in `OpaNetActions.Implemented` [proof: in-process; deps: none -- reflection and direct calls on a loaded assembly]
