# OpaNet acceptance suites (YAML)

OpaNet's acceptance scenarios, written as behaviour-driven YAML suites for the **Suite Authoring** VS Code
extension and its `suiterun` runtime ([bdd-code-extension](https://github.com/smartpcr/bdd-code-extension)). This
is the same layout and tooling the Update Service uses for its BVTs. Every step names an **action**; OpaNet's
actions are declared in one catalog and implemented in C#.

**Status: harness stages H0 to H6 closed; every harness-stage case is `active`.** The 708 cases are authored and lint
clean, and they run as tests. The 183 harness cases (H1 30, H2 54, H3 36, H4 42, H5 13, H6 8) run on the gate or in
the `acceptance-process` job. 148 cases are `pending` until their product stage closes: PG-04 4, PG-05 4, PG-06 6,
PG-07 4, PG-08 4, PG-09 3, PG-10 10, PG-11 4, PG-12 11, PG-13 3, PG-14 7, PG-17 15, PG-18 14, PG-19 21, PG-20 14,
PG-21 17, PG-22 1, PG-37 3, PG-40 3. The 72 Defer cases wait for H7 (open), and the 305 Out cases are never switched
on. `AcceptanceGuardTests` checks the closed harness stages and the out-of-scope stubs (`server.*`, `container.*`,
`load.run`). `docs/test-scenarios/closing-evidence.md` indexes the seven harness closures and the #221 recovery; the
records themselves are in Stage 8.1's PR description and #221's post-merge comment.

- **Test host.** `OpaNet.Acceptance.MsTest` generates one MSTest test per case or examples row at every build. A plain
  `dotnet test OpaNet.sln` runs only the cases tagged `active` and `gate`; everything else is filtered out before
  execution, not skipped (see "Running the suites as tests").
- **Tags.** Every case carries its ledger tags: one vote, the stage that owes it (Cover/Merge only) and one switch,
  `pending` or `active` (see "Case tags"). `stages.yaml` records each stage's status, prerequisites and owed cases.
- **Guard.** `AcceptanceGuardTests` runs on the gate and keeps the catalog, handlers, schema, suites, ledger and the
  stage switch-on rule in the PR template and `CLAUDE.md` consistent; `scripts/verify-acceptance-run.ps1` then checks
  that the gate ran exactly the expected cases (see "The acceptance guard").
- **Switching a case on.** A case runs on the gate only once its stage closes. The stage's closing-candidate PR
  implements every handler its cases reach, runs `suiterun ledger apply --activate <stage-id> --closed-in
  pr-<number>` (which flips the cases to `active` and closes the stage in `stages.yaml` together, see "Switching a
  stage's cases on"), and merges only with the gate green on its head commit, as recorded in the PR body by
  `scripts/finalize-closing-pr.ps1 -Phase PreMerge` (D-13), with `closedIn` checked against the PR number (D-14).
  Product stages (`stage-pg-NN`) follow the same rule inside the product PR.

H0 delivered the host, the tags, the ledger tool, the guard and the run verification, and activated no case; H1 to H6
then implemented their actions and fixtures and switched their cases on. Every C# action handler except the
out-of-scope `server.*`, `container.*` and `load.run` is now listed in `OpaNetActions.Implemented`; those seven stay
stubs that throw `NotImplementedException`. The plan is
[docs/test-scenarios/implementation.md](../../docs/test-scenarios/implementation.md), staged in
[docs/stories/harness-IMPLEMENT-E2E-USING/implementation-plan.md](../../docs/stories/harness-IMPLEMENT-E2E-USING/implementation-plan.md).

| Path | What it is |
| --- | --- |
| `schema/actions.catalog.yaml` | OpaNet's 56 actions: parameters, capture shapes, bindings (`csharp`). Imports the core actions (`core.*`, `wait`) by name (`bdd-suite:core`). |
| `schema/suite.schema.json`, `suite.schema.md` | Generated from the catalog by the extension's `Build-Schema.ps1`; `suite.schema.md` lists every action with its parameters and captures. Do not edit. |
| `suites/NN-<category>.yml` | One suite per category of the [OPA test catalog](../../docs/test-scenarios/README.md), one case per catalog id |
| `stages.yaml` | The stage ledger: every harness and product stage, its status, prerequisites, owed case count and provided actions (see "The ledger") |
| `bindings/dotnet/OpaNet.Acceptance` | The C# extension: `OpaNetExtension` (one registration line per action), `OpaNetActions.<Family>.cs` (one handler per action, a stub until implemented) and `Hosting/` (the run and per-case state) |
| `bindings/dotnet/OpaNet.Acceptance.Cli` | `suiterun` = the runtime (`Smartpcr.BddSuite`, namespace `Bdd.Suite`) + OpaNet's extension, plus the `ledger` verb (`OpaNet.Acceptance/Ledger/`) |
| `bindings/dotnet/OpaNet.Acceptance.MsTest` | The suites as MSTest tests: `Smartpcr.BddSuite.Testing` generates them from `bddsuite.tests.yaml` at every build, and the project rewrites two MSTest 4-only constructs so they compile on MSTest 3.6.4 and redirects the generated run to `ObservedSuiteRun` so every case gets its identity (see below) |
| `bindings/dotnet/OpaNet.Acceptance.UnitTest` | Unit tests of the harness (guard, drivers, handlers); `ci-only` classes run only in the `acceptance-process` job |
| `bindings/dotnet/AcceptanceTestCaseFilter.targets` | Composes a command-line `--filter` with each acceptance project's default filter (see "Running the suites as tests") |

## Where the suites came from

Each suite was generated from the matching OpaNet feature file in
[docs/test-scenarios/opanet/](../../docs/test-scenarios/opanet/), which maps every catalog scenario to OpaNet. The
feature files stay as the specification; **the YAML suites are what you edit from now on.**

- Every Gherkin sentence of the feature is kept as a step's `given` / `when` / `then` / `and` text, and each
  step calls an action with concrete parameters and assertions.
- Cases whose coverage-vote recommendation is **Out** keep their sentences, but their first step is
  `core.skip` with the decision that rules them out (D6/PD-3, PD-4 or NG-8). They become real cases only if that
  decision changes.
- The 12 catalog scenarios marked not applicable are not cases. Each suite's description lists them with the
  reason.

## Suite tags

Every suite carries `[opanet, ts_NN, <group>, <area>]`, derived from the catalog category it implements: `ts_NN` is
the catalog category (as upstream tags its features), the group is one of `rego`, `management`, `api`, `embedding`,
`tooling`, `nonfunctional`, `lifecycle`, `integration`, `quality`, and the area names the category (`language`,
`security`, `kubernetes`, ...). Cases inherit their suite's tags, so `--tags nonfunctional` (or
`TestCategory=nonfunctional` once the suites run as MSTest tests) selects a whole group.

## Case tags

```yaml
tags: [BLT-030, p0, PAR-BI-17, loopback-http, gate, new, cover, pending, stage-pg-12]
```

Tags are read by vocabulary, not by position: each field below is recognised by its values, and the counts are
checked by `ledger check`. Authored tags come first; `ledger apply` appends the switch and stage tags after the vote.

| Field | Values | Count |
| --- | --- | --- |
| Catalog id | `BLT-030`: the prefix of the case name | exactly 1 |
| Priority | `p0` / `p1` / `p2` | exactly 1 |
| OpaNet scenario(s) | `PAR-*` ([upstream-e2e-scenarios.md](../../docs/parity/upstream-e2e-scenarios.md), [catalog-scenarios.md](../../docs/test-scenarios/catalog-scenarios.md)) and `E2E-P*` (story scenarios) | 0 or more |
| Tier | `in-process`, `golden`, `local-fs`, `loopback-http`, `designer-host`, `process`, `container` | 1 or more |
| Gating | `gate`, `ci-only`, `off-gate` | exactly 1 |
| Coverage | `existing`, `planned`, `new`, `scope-gated` | 1 or 2 |
| **Vote** | `cover`, `defer`, `merge`, `out`: the recommendation of the [coverage vote](../../docs/parity/upstream-e2e-scenarios.md#3-coverage-vote) for the case's scenarios (the best one when there are several). Update it when the vote closes. | exactly one vote tag |
| **Stage** | `stage-h1` ... `stage-h6`, `stage-pg-NN`: the stage that owes the case ([implementation.md section 7](../../docs/test-scenarios/implementation.md#7-case-ledger)), derived by `ledger apply` | exactly 1 for `cover`/`merge`; none for `defer`/`out` |
| **Switch** | `pending` until the case is switched on, then `active` (only once its stage is `closed` in `stages.yaml`, and only through `ledger apply --activate`; `defer`/`out` cases stay `pending`) | exactly 1 |

Select what to run with tags, for example `--tags cover,gate`.

### The ledger (`stages.yaml` and `suiterun ledger`)

`stages.yaml` mirrors section 7 of the implementation plan: one entry per harness stage (`stage-h0` to `stage-h7`)
and per product stage (`stage-pg-NN`), with `status`, `closedIn`, `needs`, `owes` (the Cover/Merge cases carrying
the stage tag), `provides` (the actions whose handler the stage makes real), and, for product stages, the catalog ids
they switch on. The `ledger` verb of `suiterun` keeps the suites and the file in step; it edits only the `tags` span of
each case and the `owes` scalars, so every other byte (comments, line ends, wrapped flow sequences) is kept.

```powershell
$suiterun = 'tests/bdd/bindings/dotnet/OpaNet.Acceptance.Cli/bin/Debug/net10.0/suiterun.exe'   # from the repository root
& $suiterun ledger apply                                  # add pending + derived stage tags (idempotent), refill owes
& $suiterun ledger check                                  # tag counts, stage == derived stage, active => closed, owes,
                                                          # one provider stage per action, one product stage per id,
                                                          # a product stage needs every harness stage whose fixtures it uses
& $suiterun ledger report                                 # per-suite / per-stage table in the layout of table 7.1
& $suiterun ledger report --stage stage-h4 --assume-closed  # HC-26 preflight before the closing candidate
& $suiterun ledger report --stage stage-h4                  # the full HC-26 check against the committed stages.yaml
& $suiterun ledger apply --activate stage-h4 --closed-in pr-123 --dry-run  # switch-on preview: nothing written
& $suiterun ledger apply --activate stage-h4 --closed-in pr-123            # switch on the stage's cases, close it
& $suiterun ledger apply --reopen stage-h4                                 # the inverse: cases back to pending, stage open
```

A Cover/Merge case's stage is the product stage that lists its catalog id; otherwise the latest provider stage of the
actions it uses, counting the suite's `setup`, `beforeEach`, `afterEach` and `teardown` steps and the steps of the meta
steps it uses (`core.*`, `wait` and `case.*` are H0), no earlier than H5 for a `ci-only` case and no earlier than
H6 when it reads `testdata/integration/`. `report --stage` lists every action a case of that stage uses that neither
`OpaNetActions.Implemented` nor the runtime (`core.*`, `wait`) implements, and every provider stage that is not
`closed`; `--assume-closed` exempts the stage under closure alone. Exit codes: 0 clean, 1 violations, 2 usage.

#### Switching a stage's cases on

`suiterun ledger apply --activate <stage-id> --closed-in pr-<number>` is the only way a closing candidate flips its
stage's cases from `pending` to `active`; never edit the switch tag by hand. It works for harness (`stage-hN`) and
product (`stage-pg-NN`) stages alike and runs in this order:

1. The HC-26 preflight of `report --stage <stage-id> --assume-closed`. Any violation: exit 1, nothing written.
2. In memory, every case tagged `<stage-id>` has `pending` replaced by `active` in its `tags` span (a case already
   `active`, and every case of another stage, Defer or Out, is left alone), and the stage's `status: open` and
   `closedIn: null` in `stages.yaml` become `closed` and `pr-<number>`. Every other byte is kept.
3. `ledger check` of that result. Any error: exit 1, nothing written.
4. The changed suites and `stages.yaml` are written (`--dry-run` only prints what would change). The output lists each
   activated case and ends with `ledger apply --activate <stage-id>: <n> case(s) activated, stage closed in pr-<number>`.

`--closed-in` is required, because `ledger check` rejects an `active` case under an open stage, and must be
`pr-<number>`. `--activate` takes no suite files and no `--stage`/`--assume-closed`; a stage missing from
`stages.yaml` is a usage error (exit 2). Rerunning with the same `--closed-in` (for example after rebasing the
candidate) is allowed: it switches on any case of the stage that is still `pending`, writes only files whose text
changed, and prints `0 case(s) activated, stage already closed in pr-<number>` when nothing changed. A
`--closed-in` that differs from the stage's recorded `closedIn` exits 1 with nothing written.

**Reopening a stage.** `suiterun ledger apply --reopen <stage-id>` is the inverse of `--activate`, for the recoveries of
tech-spec section 9 that return a closed stage's cases to `pending` "via `suiterun ledger`" (for example a failed
post-merge `main` run, D-35 (b)). It first refuses, with exit 1 and nothing written, while the stage's dependent closure
is larger than the stage itself: another `closed` stage lists `<stage-id>` in `needs` (a `needs` edge), or has an
`active` case using an action that `<stage-id>` `provides` (a handler-provider edge). The refusal names the stage and
the edge (and, for a provider edge, the case and the action); reopen that dependent stage first. Otherwise, in memory,
every case tagged `<stage-id>` has `active` replaced by `pending` in its `tags` span (every other case and byte is
kept), and the stage's `status: closed` and `closedIn: pr-<n>` become `open` and `null`. `ledger check` runs on the
result (any error: exit 1, nothing written), then the changed files are written (`--dry-run` only prints them). The
output lists each case returned and ends with `ledger apply --reopen <stage-id>: <n> case(s) returned to pending, stage
reopened`. A stage already `open` prints `0 case(s) returned to pending, stage already open` and exits 0. `--reopen`
takes no `--closed-in`, no suite files, no `--activate` and no `--stage`/`--assume-closed`, and a stage missing from
`stages.yaml` is a usage error (exit 2). A recovery PR reopens and closes the stage again with `--activate` under its
own `closedIn`, so its net ledger diff is that `closedIn` line.

| Suite | Cases | Steps | cover | defer | merge | out | n/a (not cases) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| [01-rego-language.yml](suites/01-rego-language.yml) | 40 | 183 | 40 | 0 | 0 | 0 | 0 |
| [02-parser.yml](suites/02-parser.yml) | 14 | 103 | 13 | 1 | 0 | 0 | 1 |
| [03-compiler.yml](suites/03-compiler.yml) | 25 | 169 | 17 | 0 | 0 | 8 | 0 |
| [04-built-in-functions.yml](suites/04-built-in-functions.yml) | 43 | 202 | 43 | 0 | 0 | 0 | 0 |
| [05-policy-evaluation-engine.yml](suites/05-policy-evaluation-engine.yml) | 30 | 187 | 27 | 0 | 2 | 1 | 0 |
| [06-policy-management.yml](suites/06-policy-management.yml) | 24 | 123 | 11 | 0 | 1 | 12 | 0 |
| [07-data-management.yml](suites/07-data-management.yml) | 19 | 80 | 2 | 0 | 0 | 17 | 0 |
| [08-rest-api.yml](suites/08-rest-api.yml) | 33 | 119 | 1 | 0 | 0 | 32 | 0 |
| [09-bundle-management.yml](suites/09-bundle-management.yml) | 37 | 229 | 21 | 0 | 0 | 16 | 0 |
| [10-discovery.yml](suites/10-discovery.yml) | 15 | 55 | 0 | 0 | 0 | 15 | 0 |
| [11-decision-logging.yml](suites/11-decision-logging.yml) | 22 | 76 | 0 | 0 | 0 | 22 | 0 |
| [12-status-reporting-and-health.yml](suites/12-status-reporting-and-health.yml) | 14 | 69 | 1 | 0 | 0 | 13 | 0 |
| [13-storage-and-transactions.yml](suites/13-storage-and-transactions.yml) | 20 | 90 | 8 | 3 | 0 | 9 | 0 |
| [14-go-sdk.yml](suites/14-go-sdk.yml) | 21 | 113 | 15 | 0 | 2 | 4 | 0 |
| [15-webassembly.yml](suites/15-webassembly.yml) | 20 | 69 | 0 | 0 | 0 | 20 | 2 |
| [16-command-line-interface.yml](suites/16-command-line-interface.yml) | 26 | 181 | 19 | 3 | 0 | 4 | 0 |
| [17-policy-testing-framework.yml](suites/17-policy-testing-framework.yml) | 22 | 159 | 20 | 2 | 0 | 0 | 0 |
| [18-security.yml](suites/18-security.yml) | 30 | 202 | 13 | 0 | 1 | 16 | 1 |
| [19-concurrency.yml](suites/19-concurrency.yml) | 14 | 75 | 3 | 0 | 6 | 5 | 1 |
| [20-reliability-and-fault-injection.yml](suites/20-reliability-and-fault-injection.yml) | 25 | 184 | 10 | 7 | 0 | 8 | 0 |
| [21-high-availability.yml](suites/21-high-availability.yml) | 14 | 70 | 4 | 0 | 0 | 10 | 2 |
| [22-performance.yml](suites/22-performance.yml) | 25 | 99 | 0 | 0 | 0 | 25 | 0 |
| [23-scalability.yml](suites/23-scalability.yml) | 15 | 62 | 0 | 0 | 0 | 15 | 0 |
| [24-observability.yml](suites/24-observability.yml) | 22 | 121 | 4 | 6 | 0 | 12 | 1 |
| [25-compatibility.yml](suites/25-compatibility.yml) | 16 | 123 | 10 | 3 | 0 | 3 | 2 |
| [26-deployment-lifecycle.yml](suites/26-deployment-lifecycle.yml) | 21 | 104 | 3 | 3 | 2 | 13 | 0 |
| [27-kubernetes-integration.yml](suites/27-kubernetes-integration.yml) | 30 | 228 | 2 | 23 | 0 | 5 | 0 |
| [28-application-and-authorization-integration.yml](suites/28-application-and-authorization-integration.yml) | 33 | 252 | 12 | 18 | 0 | 3 | 2 |
| [29-extensibility-and-plugins.yml](suites/29-extensibility-and-plugins.yml) | 18 | 83 | 2 | 1 | 0 | 15 | 0 |
| [30-fuzz-and-regression-testing.yml](suites/30-fuzz-and-regression-testing.yml) | 20 | 124 | 16 | 2 | 0 | 2 | 0 |
| **Total** | **708** | **3934** | **317** | **72** | **14** | **305** | **12** |

#### Finalizing a closing PR (`scripts/finalize-closing-pr.ps1`)

A closing candidate's CI evidence and `closedIn` are filled in by `scripts/finalize-closing-pr.ps1`, the only tool for
these steps (D-13, D-14 of the story's implementation plan). It calls only `gh` (with the `gh` login of the party that
creates and merges the PR, P-10) and `git`, plus `suiterun ledger check` after a `closedIn` correction.

```powershell
pwsh scripts/finalize-closing-pr.ps1 -PullRequest 123 -Phase PreMerge -Wait         # after the PR's CI, before merge
pwsh scripts/finalize-closing-pr.ps1 -PullRequest 123 -Phase PreMerge -FixClosedIn  # on a clean checkout of the head
pwsh scripts/finalize-closing-pr.ps1 -PullRequest 123 -Phase PostMerge -Wait        # after the main run on the merge
```

**Who and when (D-13).** Before the PR exists, the stage owner writes the record to `.forge/pr-description.md` with
`<!-- gate-evidence:begin -->pending-ci<!-- gate-evidence:end -->` in place of the CI fields, and the local part of
the closing rule. The party that creates and merges the PR (the forge orchestrator, under operator supervision) runs
`-Phase PreMerge` once the `pull_request` run of `build.yml` on the current head has completed, immediately before
merge; the PR merges only after a `PreMerge` run that exited 0 on its current head, so any later push means running
it again. After merge, once the `push` run of `build.yml` on the merge commit has completed, the same party runs
`-Phase PostMerge`.

- `PreMerge` requires the PR to be `OPEN`. It checks `closedIn` (below), then takes the latest `pull_request` run of
  `build.yml` on `headRefOid`. The four `build-and-test` jobs (`ubuntu-latest`/`windows-latest`, Debug/Release) and
  every `acceptance-process` job must have concluded `success`; each leg's `test-results-<os>-<configuration>`
  artifact must hold `acceptance-expected.json` with `headSha` = `headRefOid` (D-12) and one `OpaNet.Acceptance.MsTest`
  TRX, whose `TestRun/Times` `start` to `finish` is the leg's duration. The same run must also hold exactly one
  `e2e (<os>, <configuration>)` job per leg, concluded `success`, and each `e2e-results-<os>-<configuration>` artifact
  must hold exactly one TRX whose `UnitTest@storage` names `OpaNet.E2E.Tests.dll`, with `ResultSummary/Counters`
  `failed` 0 and `executed` above 0 (Stage 5.7, D-28 (4)); a missing, cancelled, skipped or failed `e2e` leg, or a leg
  whose opt-in did not take effect (no such TRX), exits 1. It then replaces the text between the
  `gate-evidence` markers with `headSha`, `gateRuns[]` (one job URL per leg), `gateDurations[]` (seconds per leg),
  when the run has one, `acceptanceProcessRun`, and `e2eRuns[]` (one entry per `e2e` leg in the same OS-then-configuration
  order: `os`, `configuration`, the job `url` and the TRX `total`, `passed` and `failed`), and saves the body with
  `gh pr edit --body-file`. Just before saving it
  reads the PR again: if `headRefOid` moved while the gate was checked (for example during `-Wait`) it exits 2 and
  edits nothing; otherwise it applies the block (and any `closedIn` correction) to that fresh body, so a reviewed note
  or checklist ticks added meanwhile are kept.
- **Budget overrun (HC-25).** When a `build-and-test` leg ran longer than 600 seconds (compared on the exact TRX
  duration; the shown `seconds` are rounded up to a tenth; the `e2e` legs never count, D-28 (7)), the block ends with
  `budgetOverrun: required (<legs>)`, or `budgetOverrun: see reviewed note (<legs>)` once the body holds a reviewed
  note: the human-written `budgetOverrun` fields of S-11 (legs, cause, remedy, owner, approving reviewer) between
  `<!-- budget-overrun-note:begin -->` and `<!-- budget-overrun-note:end -->`, outside the generated block. An overrun is
  a reminder, not a failure, but the PR merges only once the reviewed note is in the body. The script never writes or
  edits the note and never reads its own block as input, so a rerun on the same head and note state writes a
  byte-identical body. Missing `gate-evidence` markers, unpaired note markers, note markers inside the generated block
  and a note span that encloses the generated block exit 1.
- `PostMerge` requires `MERGED` and the `push` run of `build.yml` on `main` for `mergeCommit`. It posts one PR comment
  beginning `<!-- post-merge-evidence -->` with `mergeCommit`, `mainGateRun` and its conclusion, and posts none only
  when the latest such comment records the same three values. A rerun of a red `main` run keeps its URL, so a green
  rerun posts a new comment and the latest one always matches the exit code. A red `main` run is still recorded, then
  exits 1: a follow-up PR sets the stage back to `open`.

**`closedIn` correction (D-14).** Before the PR exists its number is predicted, so a closing stage may carry the wrong
`pr-<p>`, and `ledger apply` refuses a different `--closed-in` on a closed stage. `PreMerge` finds the stages the PR
closes (`status: closed` at `headRefOid` and, at the merge base `git merge-base origin/<baseRefName> <headRefOid>`,
either not `closed` or `closed` with a different `closedIn`, so a re-closure such as D-15's is checked too; a stage
closed with the same `closedIn` at the merge base and at head is not closed by this PR, even when `main` re-closed that
stage after the PR branched, because the base tip would then differ from a head that never touched it) and exits 1
naming each one whose
`closedIn` is not `pr-<n>`, and each stale `closedIn: pr-<old>` field of those stages' records in the PR body (outside
the generated block and the reviewed note), editing nothing. A body `closedIn:` field belongs to the nearest `stage:`
field before it in the same paragraph; a field of another stage's record and a prose citation such as
`needs stage-h0 (closedIn: pr-96)` are history and are never flagged or rewritten. With `-FixClosedIn`, on a clean
checkout of `headRefName` at `headRefOid`, it rewrites only the `closedIn:` line of each such stage and those PR body
fields, runs
`suiterun ledger check` (restoring `stages.yaml` if it fails), commits `fix(stages): closedIn pr-<n>`, pushes and exits
3; run `PreMerge` again once the gate has run on the new head. If the PR body edit fails after the push (exit 1), rerun
with `-FixClosedIn`: `stages.yaml` already reads `pr-<n>`, so it commits nothing and corrects the body in memory, saving
it together with the gate evidence of the current head only once every check passes (exit 2 or 1 edits nothing).

Exit codes: 0 done, 1 violation (nothing edited), 2 the required run has not completed and `-Wait` is absent, or the
PR head moved while the gate was checked (nothing edited), 3
`closedIn` corrected and pushed. No run at all on the commit is a violation (1). The Pester tests in
`scripts/tests/finalize-closing-pr.Tests.ps1` shim `gh` and `git` on `PATH`.

### The acceptance guard

`AcceptanceGuardTests` in `OpaNet.Acceptance.UnitTest` runs on the gate and applies `GuardRules` to the committed
catalog, `schema/suite.schema.json`, `suites/*.yml` and `stages.yaml`, all found through `RepoPath` (which walks up to
`OpaNet.sln`). It fails when:

- the catalog, the registered handlers and the schema's action enum do not list the same actions;
- an `active` case uses an action that is not in `OpaNetActions.Implemented`, belongs to a stage that is not `closed`, or
  uses an action whose provider stage is not `closed` (HC-26);
- a `closed` harness stage still has a `pending` case (activation and closure land in one closing candidate);
- `closedIn` is set without `closed` (or the reverse), or does not match `pr-<number>`;
- a suite lacks the `case.begin`/`case.end` hooks or declares a suite-level `teardown` (AD-2);
- an `active` case copies a `testdata/` fixture that is not in the checkout;
- a `*IntegrationTests` class or `CiOnlyFilterCanaryTests` lacks `[TestCategory("ci-only")]`, or the generated
  `OpaNet.Acceptance.MsTest` assembly carries `[Parallelize]` (AD-12);
- `suiterun lint --binding-check --binding csharp --strict` reports any finding;
- `.github/PULL_REQUEST_TEMPLATE.md` or `CLAUDE.md` no longer states every clause of the stage switch-on rule (HD-10;
  `ProcessTextGuardTests`, clauses in `GuardRules.SwitchOnRuleClauses`).

Each run logs the pending and active case count per stage and attaches `acceptance-expected.json`
(`opanet-acceptance-expected/v1`, built by `AcceptanceExpected.Build("gate")`): the selected ledger cases, one expected
row per examples row, and the generated MSTest methods carrying `active` and `gate`, matched 1:1 per case. `headSha` is
the PR head commit, never GitHub's merge commit (D-12). `HeadSha.FromProcess()` resolves it in this order: on a
`pull_request` run, `pull_request.head.sha` from the event file at `GITHUB_EVENT_PATH` (a missing file or field is an
error, with no fallback, because `GITHUB_SHA` and `git rev-parse HEAD` both name the merge commit there); otherwise
`GITHUB_SHA` (a `push` run); otherwise `git rev-parse HEAD` (a workstation); otherwise `null`. Handler unit tests check a
handler's capture against its catalog entry with `CatalogShape.AssertMatches(action, capture)`.

When `OPANET_ACCEPTANCE_JOURNAL` is set, the guard writes `acceptance-expected.json` into the journal's folder (MSTest
deletes its own results folder before the TRX logger copies attachments). The gate sets the journal to
`TestResults/acceptance-executed.jsonl`, and `pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults`
then checks the run's identity (architecture 2.13): the journal equals `expectedCaseRows` and the
`OpaNet.Acceptance.MsTest.dll` TRX `(className, testName)` pairs equal `expectedTrxTests` as sets (no missing,
unexpected or duplicate entry), every result passed with `notExecuted = 0` and `failed = 0` (and no non-zero `error`,
`timeout` or `aborted` count and no `Aborted`, `Error` or `Timeout` run outcome), the TRX result count equals
the journal line count, and the distinct journal `(suite, case)` count equals `ledgerCases`. A manifest field that is
missing, `null` or of the wrong type, and a TRX `Counters` element without a valid `notExecuted` or `failed` count, are
violations rather than zero or empty. It prints a `RunVerification` JSON and exits non-zero on any violation.

The script verifies exactly one run, so locally start from an empty results folder. The journal is appended to and
never truncated, and each `dotnet test --logger trx` adds another timestamped TRX. A second run into the same folder
therefore fails with `journal duplicates` and `expected exactly one TRX ..., found 2`, even when both runs passed. CI
starts from a fresh runner. Before the `dotnet test` run you want to verify, delete the folder (journal, manifest and
`*.trx`):

```powershell
Remove-Item -Recurse -Force TestResults -ErrorAction SilentlyContinue
```

The verifier takes `-Selection gate|ci-only|off-gate` (default `gate`) and `-HeadSha` (default: the D-12 order above,
mirrored in PowerShell, so on a `pull_request` run it is the PR head and never the merge commit). It rejects a manifest
of another selection or another commit, a missing `acceptance-executed.jsonl` when `expectedCaseRows` is non-empty, and
a TRX with 0 results when the selection expects tests.

### Verifying `ci-only` and off-gate runs

`scripts/run-acceptance-selection.ps1` is the only supported `ci-only` and off-gate verification command. Neither the
`ci-only` UnitTest filter nor the MsTest-only off-gate run executes `AcceptanceGuardTests`, so nothing else writes their
manifest:

```powershell
pwsh scripts/run-acceptance-selection.ps1 -Selection off-gate
pwsh scripts/run-acceptance-selection.ps1 -Selection ci-only                          # the acceptance-process cases; needs ./packages
pwsh scripts/run-acceptance-selection.ps1 -Selection off-gate -Configuration Debug    # a local debug loop
```

`-Configuration` is `Debug` or `Release` and defaults to `Release` (D-40), the value every CI caller passes and the
configuration `./packages` and `artifacts/designer-host` are built in; the one value reaches the `build`, `run` and
`test` calls and the `--assembly` path below. From the repository root it recreates `TestResults/<selection>` (so the
journal starts empty), builds
`OpaNet.Acceptance.MsTest`, writes the manifest with
`suiterun expected --selection <selection> --assembly <built OpaNet.Acceptance.MsTest.dll> --out TestResults/<selection>/acceptance-expected.json`
(`headSha` from `HeadSha.FromProcess()`), runs
`dotnet test ... --no-build --filter "TestCategory=active&TestCategory=<selection>" --logger trx` with
`OPANET_ACCEPTANCE_JOURNAL=TestResults/<selection>/acceptance-executed.jsonl` for that child only, and then
`verify-acceptance-run.ps1 -Selection <selection> -ResultsDirectory TestResults/<selection>`. It exits non-zero when any
step fails; a non-zero `dotnet test` exit is excused only when the manifest's `expectedTrxTests` is empty and the TRX
shows a clean run whose filter matched no test (VSTest's "No test matches the given testcase filter", nothing counted,
errored or aborted), so a crashed or aborted test process always fails.

FUZ-019 is `pending` in `stage-pg-18`: Stage 6.9 moved it out of `stage-h5` under HC-23 after its off-gate run found
`opanet eval` exiting 1 where `opa` exits 2 on compile errors, so no case is `active` and `off-gate` and the off-gate
selection is empty (its manifest's sets are empty) until PG-18 activates it.

The off-gate FUZ-019 case (differential testing, `fuzz.run target: differential`) needs `pwsh`, `opa` exactly 1.23.0
on `PATH` and `./packages` (it runs `tool.install`); `FuzzDriver` fails the step before starting anything, naming each
one that is absent (HC-9). It writes `budget` programs of the seeded Rego program generator to `<workspace>/programs`
and runs `scripts/fuzz-differential.ps1`, which evaluates each with `opa eval --format json` and the installed
`opanet eval --format json` and compares the exit codes and JSON-normalised stdout. Every mismatch is saved as a
candidate fixture (the program, its input, `opa.json` and `opanet.json`) under
`<workspace>/TestResults/fuzz/differential/`; programs where `opanet` exits 2 with `opanet_missing_builtins` are
counted in `missingBuiltins`, not as findings. The script also runs on its own:

```powershell
pwsh scripts/fuzz-differential.ps1 -ProgramsDir ./programs -Opanet ~/.dotnet/tools/opanet -OutDir ./TestResults/fuzz/differential [-Opa ~/bin/opa-1.23.0]
```

It refuses (exit 2, nothing run) unless `opa version` is exactly 1.23.0, prints the JSON summary
(`iterations`, `crashes`, `findings`, `missingBuiltins`) and exits 1 on any finding. Its Pester tests
(`scripts/tests/fuzz-differential.Tests.ps1`, fake `opa` and `opanet` scripts) run on the gate.

## Authoring in VS Code

1. Install the **Suite Authoring** extension at release 0.8.1 (the version of `Smartpcr.BddSuite` in
   `Directory.Packages.props`), and open the repository root. The committed `.vscode/settings.json` points it at
   this catalog, these suites and the C# binding.
2. Build the binding once: *Suite: Build lint tool*, or
   `dotnet build tests/bdd/bindings/dotnet/OpaNet.Acceptance.Cli/OpaNet.Acceptance.Cli.csproj`.
3. Edit a case. Every step has one Gherkin keyword (`given`, then `when`, then `then`; `and` continues), an
   `action` and that action's parameters; assertions go on the step whose capture they read, or on a following
   `then`/`and` step with `action: core.noop`. Write a literal dollar-brace as `$NAME`: `${...}` is always an
   expression and has no escape.
4. Need a new action? Use *Declare action* on the step: it adds the catalog entry, regenerates the schema and
   writes a registration and a stub. Keep every new handler a stub that throws `NotImplementedException` until
   the action is implemented.

From `tests/bdd`:

```powershell
$suiterun = 'bindings/dotnet/OpaNet.Acceptance.Cli/bin/Debug/net10.0/suiterun.exe'
& $suiterun lint --path 'suites/*.yml' --schema-root schema --binding-check --binding csharp --strict
& $suiterun list --path 'suites/*.yml' --schema-root schema --tags cover
& $suiterun run  --path 'suites/*.yml' --schema-root schema --tags cover --dry-run
```

Both linters are clean today: this `suiterun` with the binding check, and the TypeScript runtime the extension
bundles.

## The C# binding

`OpaNetExtension` registers every catalog action, one `["name"] = OpaNetActions.Handler,` line each: the shape the
extension reads for navigation, hover, the binding table and *Implement in C#*. Each handler is a documented stub:

```csharp
/// <summary>Builds a named engine through RegoEngineBuilder ...</summary>
/// <remarks>Parameters ... Returns the value published under the step's captureAs, with ok, name, errors ...</remarks>
public static object? EngineBuild(ActionRequest request) =>
    throw new NotImplementedException("engine.build: not implemented in the C# binding yet (tests/bdd/README.md)");
```

Implementing an action means replacing its stub: read parameters from `request.Step`, call OpaNet, and return an
object whose keys match the catalog's capture shape, then add its name to `OpaNetActions.Implemented`. Keep the hard
test rules: no real clock, DNS, random source or non-loopback network on the gate (C-43); ports are always
`127.0.0.1:0`.

### The product load context

The harness runs in BddSuite's load context, which pins JsonSchema.Net 7 and YamlDotNet 16; the product needs 9 and
18. So no harness project references the product. `AcceptanceProduct.targets` (imported by the MsTest, UnitTest and
Cli projects) builds `OpaNet.Acceptance.ProductBridge` and copies its output to `bin/<cfg>/net10.0/product/`, and
`ProductLoadContext` (namespace `OpaNet.Acceptance.Product`) loads it in its own `AssemblyLoadContext`. Only the
framework, NodaTime, `Microsoft.Extensions.*`, `Bdd.Suite` and the harness assemblies are shared, so the bridge
implements the harness's `IProductHost` contracts and drivers (`Drivers/`) call the product only through it.
`HarnessDependencyClosureTests` fails if the product closure stops loading there or leaks into the harness context.
A relative path parameter (`path`, `modulePaths`, a capabilities or schema file) is resolved against the case's
most recent `fixture.workspace`. A `modulePaths` entry names its module as given, except that an absolute path inside
that workspace is named by its workspace-relative path with `/` separators, as `opa` names a module by the path it was
loaded from (POL-008); an absolute path outside the workspace keeps its full path as the name.

`engine.build` builds a `RegoEngine` whose `BuiltinServices` are the case's `ServiceSeams`, adapted one to one by
the bridge's `SeamsAdapter`: scripted clock, seeded random, HTTP, DNS and print sink, with no product default left.
The engine is kept as an `EngineEntry` in the case's items and on its resource stack (`engine <name>`). Only a
rebuild under the same name that builds replaces and disposes the old entry and increments `Version`. A rebuild that
fails leaves the engine already serving that name, and its `Version`, in place, so a later `engine.eval` or
`engine.inspect` still sees it, as a write transaction that never commits leaves the store unchanged (STO-006); its
capture still reports `ok: false` and the errors. When no built engine serves the name, a failed build is kept as the
entry, so later steps report its errors. `engine.dispose` removes the entry from the
stack, so `case.end` no longer lists it. Options the facade cannot honour fail the step with the owning `PG-NN`,
including `services.timeProvider`, `autoAdvance` and `autoAdvanceMs` (PG-17, D-17 (d)). `printOutput` is always
`[]`, because the product erases `print` at compile time (D-16). `customBuiltins` registers test builtins
(`TestBuiltinSpec`, D-17 (b)): `{ name, decl, behavior, returns, message, sleepMs }`, `decl` in the short form
(`{ args: [number], result: number }`) or the long `capabilities.json` form, and `behavior` one of `return` (the
`returns` JSON literal, or the result type's zero value), `throw` (a builtin error carrying `message`), `block` (waits
only on the evaluation's cancellation token) and `sleepMs` (waits `sleepMs` on that token's wait handle, never
`Thread.Sleep`). Any other key (in the long form, at any depth of a type node), behavior or computed `returns`
(`2 * x`, `argument`) fails the step naming it. The bridge registers each one through `ConfigureBuiltins` and declares
it in the capabilities profile with the spec's signature. This applies whether or not `capabilities` is given, and it
replaces any declaration of that name in the profile or in a capabilities file. **This differs from the suites'
product contract**: PLG-015 says "customBuiltins registers implementations only; capabilities declare them".
Under this binding, its step "with the default profile acme.lookup is an undefined-function rego_type_error" builds
with `ok: true`, and no step fails. A capabilities file that declares the name with a different signature is also
overridden without an error. The harness cases (EVA-019, SDK-009 and others in D-17 (b)) need the auto-declaration,
so it stays. `stage-pg-17` owns the gap: it must separate registration from declaration before it switches on
PLG-015 (D-17 (b)). A per-engine `TestBuiltinProbe` counts entries; `engine.eval` `cancelWhenBuiltinEntered: <name>` cancels
the evaluation once that builtin is entered (a name that is not a test builtin of the engine fails the step; the
step's `timeoutSec` bounds the wait), and `builtinCalls` lists every test builtin, 0 when not called.
`engine.inspect` `what: annotations` and `what: ruleIndex` fail as not supported by OpaNet yet.
Folder `modulePaths` and directory or YAML `dataPaths` fail too (D-17 (g)).
`builtinCalls` counts per evaluation, so the bridge runs one evaluation of an engine at a time.

### Run and case state

`OpaNetExtension.Start` returns an `AcceptanceRun` (namespace `OpaNet.Acceptance.Hosting`), which the runtime hands
every handler as `request.State` (`AcceptanceRun.Of(request)`). It holds the repository root, the packages folder
(`--packages-dir`, default `<repo>/packages`), the `OPANET_E2E_FS_ROOT` sandbox and the live cases.

Relative values of `--packages-dir`, `OPANET_E2E_FS_ROOT` and `OPANET_ACCEPTANCE_JOURNAL` are resolved against the
repository root (the folder holding `OpaNet.sln`), never the process working directory, which is
`bin/<cfg>/net10.0` under `dotnet test`. So `OPANET_ACCEPTANCE_JOURNAL=TestResults/acceptance-executed.jsonl`
writes `<repo>/TestResults/acceptance-executed.jsonl`, where `scripts/verify-acceptance-run.ps1` reads it.

Every suite runs `case.begin` in `beforeEach` and `case.end` in `afterEach` (there is no suite-level `teardown`):

- `case.begin` creates the `AcceptanceCase` for the step's `CaseKey` (suite, case, examples row, read from
  `request.Ref`) and fails if that case has already begun. The key's case is the runtime's expanded name, kept
  verbatim: an examples row keeps its ` [column=value, ...]` suffix, so names with brackets never collide. When
  `OPANET_ACCEPTANCE_JOURNAL` names a file, it appends `{"suite","case","row"}` as one JSON line and flushes it
  before returning.
- An action that starts something registers it on `AcceptanceRun.Of(request).For(request).Resources` (or
  `AddWorkspace(path)` for a directory), with an optional "still running" check and stop budget. Once `case.end`
  starts, the stack is closed: a later registration throws, the case does not take the resource (the caller still
  owns it), and one made while cleanup is still running fails the case as a leak.
- `case.end` disposes those resources newest first, removes the case and captures `{ disposed, leaks }`. It runs
  after a failed step too. A resource that throws, overruns its budget or still runs afterwards is a leak, and any
  leak fails the case with a message naming each one. Workspace deletes retry a few times on a locked file.

`FileSystemDriver` (`Drivers/FileSystemDriver.cs`) backs `fixture.workspace`, `fixture.writeFiles`, `fixture.copy`,
`fixture.generate` and `fs.*`:

- `fixture.workspace` creates a `TempDirFixture` under `OPANET_E2E_FS_ROOT` or the OS temp directory, registered
  so `case.end` deletes it. A relative path resolves against the case's latest workspace; reads and lists take any
  path, every write and `fs.mutate` stays inside one of the case's workspaces and fails when its path goes through a
  link or junction (only `delete`, `rename` and `symlink` may name a link itself, and `delete` removes the link only).
- `fixture.writeFiles` writes UTF-8 without a BOM, line endings as authored (an object or array as compact JSON).
- `fixture.copy` reads `corpus:<dir>` from the embedded `opa-1.23.0/cases.tar.gz` (`EmbeddedCorpus`), never from the
  checkout, and any other `from` read-only from the repository through `RepoPath`. A folder copy creates its
  destination even when the source is empty, and may target the workspace root (`to: .`).
- `fixture.generate` (`FixtureGenerator`) draws from its own `System.Random(seed)`, so a seed gives the same bytes on
  every OS. It generates kinds `json`/`input` (one of `depth`, `count`, `size`; shape `arrays`, `root`, `reverse`, or
  `count` with one record layout: `{ array, element }` whose templates are `index`, strings with `<index>` and
  `<index mod N>`, or lists of those, `{ wrapIn, keys: 0..n, value: role, adminEvery }` as an array indexed by key, or
  `{ field, keys: a..b, distinct }` with integer keys), `module`
  (`count`; shape `package`, `rule`, `guard` with a `<value>` placeholder, `include`, `distinctValues`), `policySet`
  (shape `source: benchmark`) and `bundle` (a seeded one-root `.tar.gz` at `path`, with tar times, owners and modes
  fixed and the gzip header's OS byte set to `0xFF`, "unknown", rather than the build platform, so its SHA-256 is
  pinned in `FileSystemDriverTests`); any other
  kind or shape key fails the step until a stage implements it, and so does a `package`, `rule` or `guard` that is not
  a non-empty string.
- `fs.list` returns paths with `/`, sorted ordinally, on both OSes (folders or `.tar.gz` entries; a missing path lists
  nothing). `fs.mutate` takes exactly the parameters of its `op`; `rename` moves a file or folder to `target`, which
  must not exist; `chmod` fails the step on Windows. `symlink` replaces a file or link at `path` (never a folder)
  with a link to `target`, which may lie outside the workspace and, when relative, resolves against the workspace,
  not the link's folder. Creating a symbolic link on Windows needs `SeCreateSymbolicLinkPrivilege` or Developer Mode;
  without it a folder target falls back to a directory junction (no privilege needed, and still a link every write
  refuses), while a file target fails the step with `op symlink needs symlink privilege on Windows`.

`HttpStubDriver` (`Drivers/HttpStubDriver.cs`) backs `httpstub.start`, `httpstub.requests` and `httpstub.update`
(Stage 5.1, `service:loopback-http`):

- A stub is a `LoopbackHttpFixture` (`tests/OpaNet.TestFixtures`): Kestrel in the test process on `127.0.0.1:0`, the
  port read back from the OS into the captured `url`. Its `HttpStubEntry` (the fixture plus the certificate loaded from
  `tls`) is registered on the case's `ResourceStack` as `httpstub <name>`, so `case.end` stops it, releases the port and
  disposes the certificate; a request handler still running afterwards is a leak. A start the stack refuses (cleanup
  already began) removes its own registration and disposes the entry. A certificate passed straight to the fixture stays
  the caller's. `LoopbackHttpFixture.cs` is the only test source the hygiene rule `socket-bind` allows to bind a socket.
- A route is `{ method, path, status, headers, body, json, delayMs, fault, abort }` or `{ method, path, sequence:
  [responses] }` (served in order, the last one repeating; `httpstub.update` starts every sequence over). `path` is
  exact, with the query only when it contains `?`; an unmatched request gets 404 and is journaled too. `json` sets
  `Content-Type: application/json` unless `headers` gives one. `fault` is `reset`, `timeout` (never answers) or
  `truncated` (half the announced body, then abort); `abort: true` is `fault: reset`. Any other key, `body` with `json`,
  or response keys next to `sequence` fail the step.
- `delayMs` waits on the stub's own `FakeTimeProvider` (`HttpStubDriver.TimeOf`), never on the real clock; nothing
  advances it until an engine shares it (PG-17, D-17 (d)).
- `tls: { cert, key }` names PEM files (relative to the workspace). `engine.build` `services.http: <stub>` gets
  `HttpStubDriver.ClientHandler`, which sends any URL to the stub (keeping the authority in `Host`) and trusts exactly
  its certificate.
- `httpstub.requests` captures `{ count, requests }` in arrival order, each `{ method, path, query, url, headers, body,
  matched, cancelled }`; `path` filters them. A request is journaled, and takes its place in a `sequence`, when its
  headers arrive, so a slow upload keeps its place; its `body` stays empty until the whole body has arrived.

`HostDriver` (`Drivers/HostDriver.cs`, `HostEntry.cs`, `LspSession.cs`) backs `host.start`, `host.request`,
`host.lsp` and `host.stop` (Stage 5.4, `service:designer-host`, D-33):

- `mode: testServer` (default) starts the real host pipeline in memory through `IProductHost.StartDesignerHost`
  (bridge `ProductBridgeHost.Designer.cs` over `OpaNet.TestFixtures.Designer.DesignerHostFactory`; no harness project
  references the fixture or the host). `options` and `env` (`ASPNETCORE_` dropped, `__` read as `:`) become
  configuration, `workspaceRoot` (default: the case's workspace) becomes `Workspace:Root`, and `services` replaces the
  evaluator's builtin services and, with `timeProvider: fake`, the host's `TimeProvider`. `services` takes the
  `ServicesSpec` keys plus two `testServer`-only keys that `HostDriver` reads first (D-44 (c)): `customBuiltins`
  (the `engine.build` D-17 (b) vocabulary, registered with `TestBuiltins.Register` and declared with
  `TestBuiltins.Declare` in every evaluation engine the host builds, through an `EvalEngineCustomization`) and
  `autoAdvanceMs` (a non-negative integer, the fake `TimeProvider`'s `AutoAdvanceAmount`; without
  `timeProvider: fake` the step fails naming `services.autoAdvanceMs`). A product
  `InvalidOperationException` captures `{ started: false, error }`. `AcceptanceProduct.targets` places
  `OpaNet.Designer.Host.deps.json` and `MvcTestingAppManifest.json` in the output root, where `WebApplicationFactory`
  looks for them.
- `mode: process` runs `dotnet <AcceptanceRun.DesignerHostDir>/OpaNet.Designer.Host.dll --urls http://127.0.0.1:0`
  (`OPANET_DESIGNER_HOST_DIR`, default `artifacts/designer-host`), with `options` as `--Key=value` arguments and `env`
  on the child. The address comes from the `Now listening on:` line as it is written (never a sleep); a missing host
  fails the step naming the path before any process starts, and a host that exits first captures `started: false`
  with its output. `pid` is captured only here; `services` fails the step.
- One host per case, registered on the case's `ResourceStack` as `designer host`; `case.end` closes its LSP sessions
  and stops it (a process tree is killed). `host.stop` `graceful` sends SIGTERM on Unix and kills after 30 s; on
  Windows, and with `kill`, it kills. It captures the closed shape `{ exitCode, durationMs }` and removes the host
  from the case, so a later `host.start` starts a new one (D-44 (d)). With no host running in a case that started
  one, `host.stop` is a cleanup no-op capturing the last host's `exitCode` and `durationMs: 0`. A `host.start` that
  captured `started: false` counts as a start (it is an expected outcome, not a step failure), so the `host.stop` in
  the `cleanup` of a failed-start case such as REL-019 or FUZ-016 is that no-op, with the exited process's code in
  `mode: process` and 0 in memory. In a case that never started a host it fails the step.
- `host.request` captures `{ status, headers, body, json, durationMs }`, `json` parsed only from a JSON content type,
  up to the 1000 levels the host writes (a `JsonDocument`'s default is 64);
  header names keep the casing `HttpClient` reports (canonical for known headers, so suites read
  `headers.Content-Type` and `headers.ETag`; lookups are case-sensitive). It runs under `AcceptanceCase.TraceRequest`.
  `cancelAfterMs` that fires captures `{ cancelled: true, durationMs }`; any other cancellation (`HttpClient.Timeout`,
  a handler's) fails the step, and the step's own timeout times it out.
- `host.lsp` opens the session `session` on first use (a WebSocket to `/lsp`, one JSON-RPC message per frame) and
  captures `{ result, error, notifications, waited, closeCode }`, leaving out `error` on success, `waited` without
  `waitForNotification` and `closeCode` while the
  session is open. A request from the server is answered with a null result. `waitForNotification` before the
  session's `initialize` fails the step at once (the server drops messages until then, so it would never arrive).
  `waitForNotificationCount` (default 1, needs `waitForNotification`) waits for that many of them, counted from the
  send: a `didOpen` publishes its syntax diagnostics at once and its compile diagnostics in a second publish, so a
  case asserting a compile error (PAR-007's unsafe `y`) waits for 2 and reads `waited.1`. `notifications` holds
  every notification the step read, including ones queued before the send and ones of other methods
  (`window/logMessage`), so a position in it is not stable; `waited` holds only the `waitForNotification` ones read
  after the send.
  After a successful `shutdown` it sends
  `exit` and waits for the host's close (1000); the closed session is released.

`HostDriverProcessIntegrationTests` (class `ci-only`) runs `mode: process` against the published host in
`acceptance-process`.

`KeyMaterialDriver` (`Drivers/KeyMaterialDriver.cs`) backs `fixture.keys`, `fixture.certificates`, `fixture.jwt` and
`fixture.patchJson`. Key material is generated per case and written only into the case's latest workspace, so
`case.end` deletes it and none is committed (HC-11); a generated file is never overwritten. Every timestamp comes from
the injected clock (HC-8): `fixture.certificates` and `fixture.jwt` take `services: { clock: <ISO-8601 instant> }`
(one instant; any other `services` key fails the step), and without it the clock is `ServiceSeams.DefaultInstant`,
2026-01-01T00:00:00Z. A real TLS client (`httpstub.start` `tls` with `SocketsHttpHandler`) checks the real clock, so a
certificate it validates needs an explicit window spanning the run, as suites 18 and 20 give
(`notBefore: '2000-01-01'`, `notAfter: '2999-12-31'`); the defaults, the clock and one day later, are already past.

- `fixture.keys` writes `keys/<keyId>.<kind>.key.pem` (PKCS#8), `.pub.pem`, `.jwk.json` and `.pub.jwk.json` for
  `rsa` (`bits`: a multiple of 256 from 1024 to 16384) and `ecdsa-p256|384|521`; `hmac` captures a 64-hex-character
  `secret` and writes only the `oct` JWK. `ed25519` fails the step: System.Security.Cryptography has no Ed25519.
- `fixture.certificates` generates a root CA (`certs/ca.crt.pem`, `ca.key.pem`) and per entry an ECDSA P-256
  `certs/<name>.crt.pem`, `.key.pem` and `.chain.pem`. Beyond the catalog's keys an entry takes `ca: true` (an
  intermediate) and `issuer` (an earlier `ca` entry); `notBefore`/`notAfter` are exact RFC 3339 dates (`2030-01-02`, UTC
  midnight) or date-times with `Z` or `±hh:mm`, or clock offsets (`1d`, `-12h`), defaulting to the clock and one day
  later; a partial value such as `12:00` fails the step rather than taking today's date. An unknown entry key fails the step.
- `fixture.jwt` signs `HS*` with `key` as the secret, `RS*`/`PS*`/`ES*` with the private key PEM at `key`; `none`
  takes no key; `EdDSA` fails. `iat` comes from the clock unless `claims` gives one (`iat: null` omits it).
- `fixture.patchJson` applies RFC 6902 operations in order (`Support/JsonPatch.cs`) to `value` or the JSON file at
  `path`, which it does not change; a failing operation, including `test`, fails the step naming `patch[<index>]`.
  Members an operation does not define are ignored (RFC 6902 section 4); a pointer `~` not followed by `0` or `1`
  fails the step (RFC 6901).

`ToolDriver` (`Drivers/ToolDriver.cs`) backs `tool.install`, `tool.run` and `tool.uninstall` (Stage 6.2) over the packed
`OpaNet.Cli` tool, each a child process started through `IToolProcessRunner` (`Drivers/ToolProcess.cs`):

- `tool.install` reads `packagesDir` (`./packages` is the run's `PackagesDir`, `--packages-dir` /
  `BDD_SUITE_OPTION_PACKAGES_DIR`) and fails the step naming that folder and the missing `OpaNet.Cli` package, before
  any `dotnet` process starts, when the folder or an `OpaNet.Cli.<version>.nupkg` in it is absent (never a skip; ID-3,
  HC-9). It picks `version` or the newest by SemVer precedence, writes `<workspace>/.opanet-tool/nuget.config` with
  `<clear />` and one source, the packages folder (E2E-P9-10), and runs `dotnet tool install OpaNet.Cli --tool-path
  <toolPath> --version <v> --add-source <packages> --configfile <config>` with its own `NUGET_PACKAGES`. `toolPath`
  defaults to `<workspace>/tools`; the case gets a workspace if it has none. An install that exits 0 is registered on
  the case's `ResourceStack` as `tool <toolPath>` (`case.end` uninstalls it off its thread, the child killed after 60 s
  and reported as a leak, inside a 105 s stop budget: the 60 s, four `ToolProcessRunner.ReapGrace`
  waits of 10 s for the killed run to settle, and a 5 s margin); a reinstall into the same path keeps the one registration. An
  install the stack refuses (cleanup began) is uninstalled at once and the step fails saying whether that rollback
  worked. A non-zero exit code is capture data.
- `tool.run` starts `<toolPath>/opanet` (`toolPath`, or the case's one install) in the workspace or `cwd`, with
  `stdin` and an explicit environment: `PATH`, the home, temp and Windows system folders and `DOTNET_*` of the test
  host (never `MSBuild*`, `VSTEST_*` or `OPANET_*`), then the step's `env`. An argument naming a non-loopback address
  fails the step before the process starts: a network URL, the value of an address option (`-a`, `--addr`,
  `--address`, `--diagnostic-addr`, `--bind`, `--listen`, `--host`, as `--addr=v` or `--addr v`) and a `--x=host:port`
  value must name `localhost` or a loopback IP; a bare `host:port` must too unless its host is a word (`x:1` is Rego). `json`/`stderrJson` are stdout/stderr parsed when each is one JSON document.
- `tool.uninstall` runs `dotnet tool uninstall OpaNet.Cli --tool-path <toolPath>`; `removed` is whether it exited 0,
  and a removed install is taken off the case's resources.
- Cancelling a child (step timeout, uninstall budget) kills its whole tree, which also ends a stdin write it never
  reads and a drain a descendant holds open. The tree is owned before the child runs any code
  (`Drivers/ProcessTree.cs`, `Drivers/ProcessTree.Windows.cs`): on Windows the child is created suspended
  (`CreateProcess`, `CREATE_SUSPENDED`, only its three pipe ends inherited), added to a kill-on-close job object and only
  then resumed; on Linux it is started through `setsid`, so it is a new process group's leader before `exec`. The kill
  therefore reaches every descendant, including ones that outlived the started process; every wait is also bounded by
  the token on its own, so the run returns `Cancelled` within a few `ToolProcessRunner.ReapGrace` even when nothing
  could be killed.
- `ToolDriverTests` (gate) replace the process runner; `ToolDriverIntegrationTests` (`ci-only`, `acceptance-process`)
  install the packed tool, run `eval "1 + 1" --format json` and check `dotnet tool list --tool-path` (D-43 (c): no
  `opanet --version`); `ToolProcessRunnerIntegrationTests` (`ci-only`) cancel a real shell that ignores a 16 MB stdin,
  and one that exits first, leaving a descendant holding stdin unread and stdout open, which must be dead afterwards.
  That descendant writes its id to a pidfile in the test's own scratch directory (the test kills nothing else), and the
  runner's `started` observer holds the launch window open for seconds: on Windows no descendant may appear in it.

`StoreDriver` (`Drivers/StoreDriver.cs`) backs `store.create`, `store.transact` and `store.contend` (Stage 5.5) over the
product's `InMemoryStore` through `IStore` and `IStoreTransaction` (bridge `BridgeStore`, harness contract
`IProductStore`):

- A store is a `StoreEntry` in `AcceptanceCase.Items`, registered on the case's `ResourceStack` as `store <name>`;
  `case.end` disposes every named transaction (aborting one still open) and then the store. A transaction name stays
  bound after `commit`, `abort` or `dispose`, so a later step on it gets the product's `ObjectDisposedException`; a
  `begin*` under a name still open fails the step.
- Every product exception is data: `error: { type, message, code }`, with `type` `StoreException` and `code` its OPA
  storage code (such as `storage_not_found_error`) for a product `StoreException`. `beginWrite` without `timeoutMs`
  waits until the step's `timeoutSec`; `beginWriteAsync` `cancelAfterMs: 0` is an already-cancelled token.
- `store.contend` starts the writers first; with `whileHeld` it waits until every writer is queued on the write lock
  (its `BeginWriteAsync` task still pending) before starting the readers, records `writersQueuedAtRelease`, and commits
  that transaction once every reader has finished or a 5-second hold bound has passed, whichever is first.
  `readsCompletedWhileHeld` counts only the reads whose `BeginRead` and `Read` returned before that release began, so a
  reader blocked by the held write lock lowers it instead of timing the step out. A writer counts itself open from
  `BeginWriteAsync` until just
  before `Commit`, so `maxOpenWriters` is 1 exactly when the write lock serializes the writers. Two writers on one path
  never conflict in `InMemoryStore`; they commit in turn (ES-5.12).
- The store owns its contention workers (`StoreEntry.Track`): a step that times out or is cancelled leaves them to the
  store, and `case.end` cancels and drains them before disposing the transactions and the store. A store whose
  registration is refused because cleanup began is disposed and removed again.

`EngineDriver.EvalMany` (`Drivers/EngineDriver.EvalMany.cs`) backs `engine.evalMany` (Stage 5.5). It prepares the
query once per engine through `IProductEngine.Prepare` (bridge `BridgeQuery`) and runs `iterations` evaluations with
`Parallel.ForEachAsync` straight on the product's `PreparedQuery.EvaluateAsync`, never through the serialized
`engine.eval` path:

- With `swapTo`, iterations below `iterations / 2` use `engine`, the rest `swapTo`; `expect` then holds one value per
  engine, otherwise one value for every input or one per input (inputs cycle). Undefined matches an expected `null`.
- `seed` (default 42) plans which iterations are cancelled (`cancelRatio`); two runs with one seed cancel the same
  iterations (`cancelPoints`). On an engine with a `behavior: block` test builtin, a picked evaluation starts with a live
  token and is cancelled in flight: `TestBuiltinProbe.WatchFlow` reports that evaluation's own entries into the builtin,
  and once as many picked evaluations are blocked as can be (`parallelism`, or the picked evaluations still outstanding
  when fewer) all their tokens are cancelled at once, so the builtin wakes on `BuiltinContext.CancellationToken`
  (REL-024, CON-014). On any other engine a picked iteration gets an already-cancelled token, so the product raises
  `eval_cancel_error` without timing and two runs with one seed return the same results.
- Captures `total`, `ok`, `errors`, `cancelled`, `mismatches`, `mixedVersions` (a mismatching object or array whose
  members each come from one of the two versions, and from both) and `errorCodes`, plus `seed`, `swapAt`,
  `cancelPoints` and `values` (result multiset: value JSON, `undefined` or `error:<code>` with counts); with `swapTo`
  also `versionsSeen` (how many of the two expected values were returned, BND-032).
- `resultsDigest` is the SHA-256 of the sorted distinct `canonical input JSON, tab, outcome` lines (canonical JSON
  sorts object members), so runs agree exactly when each input got the same results, whatever the input order,
  parallelism or repeats (HA-010 compares a sequential, a parallel and a reversed-input run).

`TelemetryDriver` (`Drivers/TelemetryDriver.cs`, `TelemetryEntry.cs`, `OtlpDecoder.cs`) backs `telemetry.listen` and
`telemetry.collect` (Stage 5.5, AD-12, R-13):

- `engine.build`, `engine.eval` and `engine.evalMany` run under a root W3C activity from `AcceptanceCase.StartTrace`,
  which ignores any ambient activity, records its trace id in `AcceptanceCase.TraceIds` and is `Recorded`, so the
  product's `rego.compile` and `rego.eval` spans are children in a trace only that case started.
- A request the case sends to a host (`host.request`, `HostDriver`) runs under `AcceptanceCase.TraceRequest(action,
  traceparent)`, called before the request is sent. With a valid caller-supplied `traceparent` header the case adopts
  its trace id (`AcceptanceCase.AdoptTrace`, also recorded in `TraceIds`), so the host's activities in the caller's
  trace reach the case's listeners (SDK-019 expects the `rego.eval` span with trace id
  `4bf92f3577b34da6a3ce929d0e0e4736`); without one, or with one that does not parse, the request runs under
  `StartTrace` like `engine.eval`. An adopted trace id is whatever the suite wrote, so two cases that send the same
  literal `traceparent` concurrently would see each other's spans; such cases must not run in parallel.
- An in-process listener (`otlp: none`) is an `ActivityListener` and a `MeterListener` on `sources` (default
  `OpaNet.Rego`), registered on the case's `ResourceStack` as `telemetry <name>` and disposed by `case.end`. It samples
  and keeps only spans whose `TraceId` the case started or adopted, and only measurements recorded while such a trace
  is `Activity.Current`, so a concurrent case's telemetry never reaches it. A span is `{ name, source, traceId, spanId,
  parentSpanId, status, statusDescription, durationMs, tags }`; a measurement is `{ instrument, meter, value,
  unit, traceId, tags }`.
- `otlp: http` starts the OTLP/HTTP receiver instead: a `LoopbackHttpFixture` on `127.0.0.1:0` answering `POST
  /v1/traces` and `POST /v1/metrics` with 200, its base URL captured as `endpoint`. `telemetry.collect` decodes the
  journaled protobuf bodies (`OtlpDecoder`): spans `{ name, traceId, spanId, parentSpanId, kind, tags, resource,
  resourceTags }` (`resource` is `key=value, ...` text) and one measurement per data point, plus `requests`, the
  number of `POST /v1/traces` with a body. `otlp: grpc` fails the step (the fixture serves HTTP/1.1 only).

`ConformanceDriver` (`Drivers/ConformanceDriver.cs`) backs `conformance.run` (Stage 3.3) through
`IProductHost.RunConformance` (bridge `ProductBridgeHost.Conformance.cs`, harness contracts `ConformanceRunSpec`,
`ConformanceRunOutcome`; the harness never references `OpaNet.Conformance.Core`, D-26 (d)):

- `source` loads `ConformanceCorpus.Load(ConformanceSource)`: `corpus`, `compilecases` and `scheduler` are embedded,
  and `authz` is the port of upstream's `v1/test/authz` workload (`AuthzWorkload`, Stage 7.4; cases `forbid-identity`,
  `forbid-path`, `forbid-method`, `allow-10-paths`, `allow-100-paths`, `allow-1000-paths`, datasets of 1,000 tokens
  generated in memory once per process); `integration` fails the step naming the source. Its policy calls
  `regex.match`, so AUTH-013 and AUTH-014 are `pending` in `stage-pg-06` (HC-23 moves 21 and 22, D-49 (b) answer A)
  until PG-06 adds the `regex.*` builtins. `categories` (the corpus directory, the first
  segment of a case's file) and `cases` (case ids) select cases, unioned, and `all: true` selects every one; no
  selection, an unknown category or an unknown case id fails the step.
- Each selected case runs through `ConformanceRunner` against `ConformanceCorpus.Target` (`FacadeConformanceTarget`)
  with the committed exclusions, or none with `ignoreExclusions: true`, and `ConformanceSummary` tallies them. `fail`
  counts failed and inconclusive cases (listed in `failures` as `{ id, kind, message }`), `excluded` excluded and
  skipped ones, and `missingBuiltins` counts the `unsupported_builtin: <name>` reasons.
- The corpus target's clock is fixed at `2026-01-01T00:00:00Z` and its builder registers every plug-in package, so a
  different `now` or a `builtinPackages` other than all four is unsupported (PG-17).

`GoldenDriver` (`Drivers/GoldenDriver.cs`) backs `golden.compare` (Stage 3.3) over `GoldenSet.Load(assembly, kind)`
and `GoldenComparer`; `OpaNet.Acceptance` embeds the goldens under the logical names `Embedded.props` gives them:

- A kind with no embedded `<kind>.meta.json`, a stale kind (the `GoldenSidecar` check, cached per kind) or an unknown
  `name` fails the step.
- A string `actual` is compared byte for byte as UTF-8, after the listed `normalize` only. Any other `actual` is
  compared as JSON with the parsed golden: member order never matters, array order unless `order` is listed, numbers
  are equal only when their decimal values are exactly equal (`1` and `1.0` are, `0` and `1e-29` are not), the other
  normalizations apply to string values and `timings` also to a `"timer_*"` member's integer, as on text; the diff
  names the first differing JSON pointer.
- A mismatch is `match: false` with a non-empty `diff`, never an exception.

Smartpcr.BddSuite 0.8.1 sets `request.Ref` only when the run has a step observer (`suiterun --events`, or a
`SuiteSession` whose `RunOptions.Observer` implements `IStepObserver`). The generated MSTest code calls
`Bdd.Suite.Testing.BddSuiteRun`, whose run has none, and no run setting, environment variable or
`bddsuite.tests.yaml` key adds one. This was first accepted as a known limitation (operator decision
`generated-runs-step-ref-null`), with the stage that activates the first case owing generated runs a case identity.
Stage 2.5 (Generated Run Case Identity, D-18) settles it by the third AD-14 rewrite, which the operator approved in
answer `generated-run-case-identity` (2026-12-09): `BddSuiteMsTest3Compatibility` turns every
`global::Bdd.Suite.Testing.BddSuiteRun.` of the generated files into
`global::OpaNet.Acceptance.MsTest.ObservedSuiteRun.`. `ObservedSuiteRun` (in `OpaNet.Acceptance.MsTest`) has the same
`Start`, `Open`, `Stop` and `Context` members and behaviour as `BddSuiteRun`: run settings win over the environment, and
the trace is written once at `Stop`. It is built only on public API (`RunContext.Create`, `SuiteSession.OpenFile`,
`new SuiteTests(...)`), with a `CaseIdentityObserver` as `RunOptions.Observer`, so `case.begin` takes its `CaseKey`
from `request.Ref` in generated runs exactly as under `suiterun --events` (AD-5). A host that still supplies no `Ref`
fails `case.begin` with a message naming D-18. `GeneratedRunCaseIdentityTests` drives a fixture suite through the
generated call sequence. **Removal trigger**: an upstream release that sets `Ref` in generated runs; pin it, then
delete the third rewrite and `ObservedSuiteRun`.

## Running the suites as tests

`OpaNet.Acceptance.MsTest` has no hand-written tests. At every build, `Smartpcr.BddSuite.Testing` (same version as
`Smartpcr.BddSuite`) reads `bddsuite.tests.yaml` and lints every suite; a lint error fails the build. It then writes
`obj/<cfg>/net10.0/BddSuite/*.g.cs` with one `[TestClass] Suite_<SuiteId>` per suite (named from the suite's `id`,
for example `Suite_RegoLanguage`) and one `[TestMethod]` per case or examples row. Each method gets one
`[TestCategory]` per effective tag: the case's tags plus its suite's. Every action family is in `offlineActions`, so
no suite is guarded and `BDD_SUITE_ALLOW_GUARDED` is never needed.

Two project-level filters decide what a plain `dotnet test OpaNet.sln` runs:

| Project | `VSTestTestCaseFilter` | Effect on the gate |
| --- | --- | --- |
| `OpaNet.Acceptance.MsTest` | `TestCategory=active&TestCategory=gate` | Only switched-on gate cases run. Every other case is filtered out before execution, so it is not reported as skipped. |
| `OpaNet.Acceptance.UnitTest` | `TestCategory!=ci-only` | Driver integration tests that need `./packages`, a published host or a child process do not run. `CiOnlyFilterCanaryTests` fails if this filter ever stops applying. |

A command-line `--filter` reaches each project as the global property `VSTestTestCaseFilter`. Both projects declare it
with `TreatAsLocalProperty` and compose it with their default in
[`bindings/dotnet/AcceptanceTestCaseFilter.targets`](bindings/dotnet/AcceptanceTestCaseFilter.targets):

- A filter with a positive `TestCategory` **predicate** **replaces** the default. A positive predicate is a clause
  that starts with `TestCategory` followed by `=` or `~` (case-insensitive). Every job and stage filter below has one.
- Any other filter is **ANDed** with the default, `(<filter>)&<default>`, so it can narrow the gate but never pull in
  pending cases or `ci-only` tests. That covers a `FullyQualifiedName` or `Name` selection, such as a gate runner's
  `--filter "FullyQualifiedName!~CloudVsrDiscovery&FullyQualifiedName!~PostUpdateOperation"`, and a filter whose
  only `TestCategory` predicates are negated (`!=` or `!~`), such as `--filter "TestCategory!=slow"`.
  `TestCategory` inside a value (`FullyQualifiedName!~TestCategory`) or after an escaped separator
  (`Name=a\|TestCategory=x`) is not a predicate. `TestCaseFilterCompositionTests` evaluates both projects against
  these rules.

```powershell
$ms = 'tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest/OpaNet.Acceptance.MsTest.csproj'
$ut = 'tests/bdd/bindings/dotnet/OpaNet.Acceptance.UnitTest/OpaNet.Acceptance.UnitTest.csproj'

# acceptance-process job (both OSes, Release, ./packages packed and the designer host published first): active ci-only
# cases through the wrapper (never a direct dotnet test of $ms), then ci-only unit tests
$env:OPANET_ACCEPTANCE_PROCESS = '1'
$env:BDD_SUITE_OPTION_PACKAGES_DIR = 'packages'; $env:OPANET_DESIGNER_HOST_DIR = 'artifacts/designer-host'
pwsh scripts/run-acceptance-selection.ps1 -Selection ci-only -Configuration Release
dotnet test $ut -c Release --filter "TestCategory=ci-only" --logger trx --results-directory TestResults/ci-only-unit

# Manual off-gate evidence run (stage owner; attach the TRX to the evidence record)
dotnet test $ms --filter "TestCategory=active&TestCategory=off-gate"

# Stage rehearsal: a stage's gate cases while they are still pending (replace hN with the stage)
dotnet test $ms --filter "TestCategory=stage-hN&TestCategory=gate"

# One suite, one case or one examples row while working on it (pending cases included: name a TestCategory)
dotnet test $ms --filter "TestCategory=ts_01"
dotnet test $ms --filter "TestCategory=REGO-001"
dotnet test $ms --filter "TestCategory=PAR-002&Name=par-002-reject-invalid-syntax [source\=package, row\=1]"
```

In an MSTest `Name=` filter, escape `= ( ) ! ~ & |` with a backslash. VSTest reports zero tests and exits 0
when a filter matches nothing, so check the count. `BDD_SUITE_DRY_RUN=1` runs the selected cases without calling any
handler.

**MSTest 3.6.4 compatibility (H0, R-2).** The repository stays on MSTest 3.6.4 (AD-2). `Smartpcr.BddSuite.Testing`
0.8.1 generates two MSTest 4-only constructs: `[TestMethod(DisplayName = "...")]` (CS0617 on 3.x, where the display
name is a constructor argument) and `TestContext.Properties.TryGetValue` in `BddSuite.Run.g.cs` (CS1061: 3.x exposes
a non-generic `IDictionary`). No generator configuration, suite content or later 0.8.x removes both, so, as the
operator decided (`mstest3-generator-blocker`, 2026-12-08 UTC; architecture AD-14, tech-spec R-2), the project's
`BddSuiteMsTest3Compatibility` target compiles rewritten copies from
`obj/<cfg>/net10.0/BddSuite.MsTest3/` instead: `[TestMethod("...")]` and `Properties.Contains(name) ?
Properties[name]`. A third literal rewrite, `global::Bdd.Suite.Testing.BddSuiteRun.` to
`global::OpaNet.Acceptance.MsTest.ObservedSuiteRun.`, gives generated runs their case identity (D-18, see above).
Nothing else changes; the build fails if a copy still has either MSTest 4 construct or still calls
`Bdd.Suite.Testing.BddSuiteRun.`. The rewrite runs in the
inline `RoslynCodeTaskFactory` task `BddSuiteMsTest3Rewrite`, which reads and writes the files itself (UTF-8, no BOM,
only when the bytes differ), so the text never passes through an MSBuild item, where MSBuild on Unix would turn the
`\` of a `\"` escape into `/` (D-15). Remove the two MSTest 3 rewrites
once an upstream 0.8.x emits MSTest 3-compatible code, and the third once an upstream release sets `Ref` in generated
runs. `GeneratedSuitesTests` in `OpaNet.Acceptance.UnitTest`
reflects over the generated assembly: 30 `Suite_*` classes, display names kept, effective tags as categories, and
MSTest 3.6.4 (`AssemblyInformationalVersion`; its `AssemblyVersion` is 14.0.0.0). `GeneratedSuitesRewriteTests`
requires every `BddSuite.MsTest3/*.g.cs` copy of the build configuration to equal its `BddSuite/*.g.cs` source after
the three rewrites, byte for byte, no copy to call `global::Bdd.Suite.Testing.BddSuiteRun.`, and the copies to contain
a `\"` escape.

**Fixtures and goldens the suites name but that do not exist yet.** They are owed by the deliverable in brackets
([feature-parity.md §4.2](../../docs/parity/feature-parity.md#42-deliverables)):

- `testdata/integration/{k8s,authz,terraform,cicd,cloud}`: Kubernetes AdmissionReview and application
  authorization fixture policies and inputs (PG-36).
- `testdata/opa-1.23.0/cli/parse-errors/`, `cli/compile-errors/`, and several new CLI goldens such as
  `eval-profile.json` and `eval-missing-input.json`: opa 1.23.0 goldens (PG-34, regenerated with
  `scripts/regen-goldens.ps1`).
- `testdata/fuzz/`: seed and regression inputs (PG-35).

**Cases that approximate their scenario.** The authoring notes recorded these; tighten them when the action they
need exists:

- Trace event counts (REGO-014, BLT-039, EVA-018, EVA-027, REGO-023, CMP-014) are matched on trace text, not
  counted; `engine.eval` now captures `traceCounts`, so they can assert exact counts.
- "Every corpus module" cases (PAR-001, PAR-004, PAR-005, PAR-008, REGO-031) check one or two real corpus modules
  against their goldens rather than the whole corpus.
- Some outline rows with different outcomes (PAR-009, PAR-014, CMP-004 to CMP-006, CMP-011, STS-011) choose their
  steps with `ifCapture`, because table cells must be scalars.
- Concurrency and swap cases (CON-005 to CON-007, DEP-016, PLG-016, SEC-028) swap or cancel once rather than
  repeatedly; REL-002, SEC-024, POL-011 and API-031 run what should overlap one after the other.
- CPT-001 to CPT-005 stand in `conformance.run` and `repo.check` for a full `dotnet test` on another platform.

**Action proposals not adopted yet** (from authoring; add them with *Declare action* when a case needs them):
`host.await` with a background `host.request`, `host.logs`, `host.inspect`, `syntax.corpus`, an in-process
`lsp.request`, `tool.pack` / `tool.update`, `engine.evalMany` `swapEvery` and `engines`, httpstub route options
`pathPrefix`, `echoPath` and `requireClientCertificate` and `tls.clientCa`, `fs.read` `allocatedBytes`, `ci.*` checks for other
platforms.
