# Tech Spec: Implement e2e using the YAML acceptance suites

| | |
| --- | --- |
| Story | `harness:IMPLEMENT-E2E-USING-` (21 points) |
| Operator prompt | "follow docs\test-scenarios\implementation.md" |
| Source plan | [docs/test-scenarios/implementation.md](../../test-scenarios/implementation.md) (outcomes `IO-*`, decisions `ID-*`, deliverables `HD-*`, stages `H0`-`H7`, checks `AC-*`, ledger section 7) |
| Baseline | `main` at `1ecc028` (architecture merged on top of `d67d0f7` "impl plan, tags"): 30 suites, 691 cases, 3893 steps, 54 catalog actions, every handler a `NotImplementedException` stub |
| Sibling docs | [architecture.md](architecture.md) (components, pinned `AD-*` decisions, Test & Environment Contract section 9), [implementation-plan.md](implementation-plan.md) (work breakdown, PR sequence), [e2e-scenarios.md](e2e-scenarios.md) (scenarios proving the harness itself) |
| This document | The **why** and the **fence**: problem statement, measurable success, in/out of scope, non-goals, hard constraints, risks, rollback path. It does not redraw components (architecture.md), order the work (implementation-plan.md) or write scenarios (e2e-scenarios.md). Names used here (`AcceptanceRun`, `AcceptanceCase`, `CaseKey`, `stages.yaml`, `opanet-acceptance ledger`, drivers) are the architecture's. |

**Contents:** [1. Problem](#1-problem-statement) - [2. Success](#2-success-definition-for-this-story) -
[3. In scope](#3-in-scope-committed-in-this-story) - [4. Out of scope](#4-out-of-scope) -
[5. Non-goals](#5-non-goals) - [6. Hard constraints](#6-hard-constraints) -
[7. Source-plan corrections](#7-corrections-to-the-source-plan-carried-by-this-story) - [8. Risks](#8-identified-risks) -
[9. Rollback](#9-rollback-path) - [10. Assumptions and dependencies](#10-assumptions-and-dependencies) -
[11. Open decisions](#11-open-decisions) - [12. Traceability](#12-traceability-prompt---source-plan---this-spec)

---

## 1. Problem statement

### 1.1 What the operator asked for

The operator prompt is one line: *follow `docs\test-scenarios\implementation.md`*. That document plans how OpaNet's 30
YAML acceptance suites under `tests/bdd/suites/` go from **specified** (lint clean against the 54-action catalog
`tests/bdd/schema/actions.catalog.yaml`) to **running and passing** under `dotnet test`. It defines twelve harness
deliverables (`HD-01` to `HD-12`), eight harness stages (`H0` to `H7`), a closing rule (section 5.1) and a case ledger
(section 7) that assigns each of the 691 cases to the stage that owes it.

The story boundary inside that plan is **operator-pinned (`story-scope`)** and recorded in
[architecture.md section 7](architecture.md#7-story-increment-boundary): this 21-point story delivers harness stages
**H0 to H6**, plus **HD-10** (product-stage switch-on rule) and **HD-12** (CI job `acceptance-process`), with the
**190 harness-owned ledger cases** active and passing. The operator's answer to `split-case-ownership` amends that
pin: the story also owes the **in-scope remainders of the 18 cases split in H0** (source plan ID-10), assigned to
harness stages in section 3.3 (16 at the provisional count, so **206** owed cases). Product stages (`PG-*`) and H7
are not in this story.

### 1.2 Where the repository is today (checked in this worktree)

| # | Fact | Evidence |
| --- | --- | --- |
| P-1 | Every one of the 54 handlers in `tests/bdd/bindings/dotnet/OpaNet.Acceptance` (`OpaNetActions.<Family>.cs`, 19 family files) throws `NotImplementedException`. `OpaNetExtension` registers all 54, one `["name"] = OpaNetActions.Handler,` line each. | `OpaNetExtension.cs` lines 25-97 |
| P-2 | There is no test host: `OpaNet.Acceptance.Cli` (`suiterun`) can `lint`, `list` and `run --dry-run`, but nothing turns a suite into an MSTest test, so `dotnet test OpaNet.sln` runs zero acceptance cases. | `tests/bdd/README.md` "Status: specified, not implemented" |
| P-3 | `Smartpcr.BddSuite` is pinned to 0.8.1; `Smartpcr.BddSuite.Testing` (the build-time test generator) is not referenced anywhere. MSTest is pinned to 3.6.4 and injected into every `IsTestProject` by `Directory.Build.props`. | `Directory.Packages.props` lines 79, 85-86 |
| P-4 | No case carries a switch tag (`pending`/`active`) or a stage tag (`stage-hN`, `stage-pg-NN`); no suite has `beforeEach`/`afterEach` hooks. The vote is today the last tag of each case. | `tests/bdd/suites/*.yml`; `tests/bdd/README.md` "Case tags" |
| P-5 | The fixtures the handlers should reuse live in two places: `TempDirFixture`, `EmbeddedCorpus`, `GoldenSidecar`, `SnapshotAssert`, `EmbeddedResources` in `tests/OpaNet.TestFixtures`; `ConformanceCorpus`, `FacadeConformanceTarget`, `CaseBuiltins` inside the test project `tests/OpaNet.Conformance`; `DesignerHostFactory` inside the test project `tests/OpaNet.Designer.Host.Tests`. A test project cannot be cleanly referenced by another. | file locations |
| P-6 | `CliApp.Run(string[] args, IConsole console, IFileSystemView files)` is the CLI's only entry point: no environment, stdin, builtin services or cancellation, which `cli.run`/`cli.start`/`cli.stop` declare. | `src/OpaNet.Cli/CliApp.cs:38` |
| P-7 | Data the suites name does not exist: `testdata/integration/`, `testdata/fuzz/`, `testdata/opa-1.23.0/cli/parse-errors/` and other new CLI goldens. | `Test-Path` on each |
| P-8 | `TestHygieneTests`, which the source plan treats as existing, does not exist in code. `StaleGoldenTests` and `WorkflowGuardTests` do exist (`tests/OpaNet.Syntax.Tests`). | architecture.md F-6; file search |
| P-9 | `.gitattributes` marks `testdata/** -text`, so goldens and corpus files keep their bytes on Windows and Linux checkouts. | `.gitattributes` |
| P-10 | The gate (`build.yml` job `build-and-test`) runs a plain `dotnet test OpaNet.sln` on `ubuntu-latest` and `windows-latest`, Debug and Release; `playwright` and `benchmarks` are non-gating (`continue-on-error`). There is no `opa` binary, no docker and no `./packages` folder on the gate legs. | `.github/workflows/build.yml` |

### 1.3 Why this is a problem

1. **The acceptance suites prove nothing today.** 691 cases describe OPA-parity behaviour in executable form, but
   every one fails at its first OpaNet step. The only automated parity proof is the conformance corpus and the
   goldens; the end-to-end behaviour the suites describe (CLI, bundles, designer host, telemetry, concurrency,
   store) is unverified.
2. **"Switch everything on" and "switch nothing on" are both wrong** (source plan 1.1). Turning on all cases makes the
   gate red for months, which destroys the gate as a merge signal. Leaving them all off lets the suites rot as the
   product changes underneath them.
3. **Nothing stops drift.** The catalog, the 54 registrations, `suite.schema.json`, the suites and the ledger counts
   are kept consistent by hand. A renamed action, an unregistered handler, a case activated in a stage that has not
   closed, or a pending case silently counted as covered: none of these fails anything today.
4. **Product work has no acceptance hook.** A `PG-*` deliverable (for example `opanet test`, PG-19, 21 cases) has no
   mechanism by which its merge is tied to its suite cases passing.

### 1.4 The constraint that frames everything

**The gate stays green at every commit, and only an active, passing case counts.** The closing rule of source plan
5.1 applies to every stage: the whole gate passes with zero failed and zero skipped acceptance tests, every case the
stage owes is `active` and passes on its runner, lint is clean, the guards pass, every new handler is unit tested,
and the evidence record is written. A case that cannot pass is not switched on; it is never switched on failing,
skipped, or with weakened assertions. Every design choice below is a consequence of this constraint.

### 1.5 Problem in two sentences (the readiness test)

OpaNet's 691 YAML acceptance cases are authored and lint clean but cannot execute, because every action handler is a
stub, no test host runs suites under `dotnet test`, and some fixtures and goldens are missing. This story builds the
test host, the switch-on mechanism and its guards, the 49 real handlers and the missing harness data, and switches on
the 190 ledger cases plus the in-scope split remainders that need no new product feature (206 provisional), one stage
at a time, each stage closing only with the whole gate green.

```
 tests/bdd/suites/*.yml --(Smartpcr.BddSuite.Testing, build time)--> OpaNet.Acceptance.MsTest (generated tests)
        |  tags: pending|active, stage-hN                                   |  VSTestTestCaseFilter: active & gate
        v                                                                   v
 tests/bdd/stages.yaml <-- AcceptanceGuardTests --> OpaNetExtension (49 real handlers, 7 stubs) --> OpaNet APIs
                                                                            |
                                              verify-acceptance-run.ps1 <-- TRX + execution journal (gate)
```

---

## 2. Success definition for this story

The story is **done** when all of the following hold on the final commit of the last stage PR and on the
post-merge `main` run. Each item is measurable; "built but failing the closing rule" is not done (source plan 6).
Section 2.1 states the criteria; section 2.2 states how each is proven.

### 2.1 Criteria

| Id | Criterion | Proof rows (2.2) | Source |
| --- | --- | --- | --- |
| S-1 | `dotnet test OpaNet.sln` on `ubuntu-latest` and `windows-latest`, Debug and Release, reports 0 failed tests and 0 skipped or inconclusive tests outside the conformance rows classified by `exclusions.json` / `unsupported_builtin`; `npm ci && npm test` in `web/designer` passes. | PF-1a, PF-1b | IO-1, closing rule 5.1 step 1 |
| S-2 | The plain gate run executes **exactly** the expanded tests of every `active`+`gate` case, by identity, not count: `scripts/verify-acceptance-run.ps1` reports empty `missing`, `unexpected`, `duplicates` and `failed`, and `notExecuted = 0`. | PF-2a to PF-2d | AC-01, architecture 2.13, 3.7 |
| S-3 | `tests/bdd/stages.yaml` has `stage-h0` to `stage-h6` at `status: closed`, each with `closedIn: pr-<number>`. | PF-3a, PF-3b | AD-7 |
| S-4 | **Every owed case is `active` and passes on its runner.** Owed = the 190 harness ledger cases (H1 29, H2 58, H3 39, H4 40, H5 14, H6 10, after the four H0 reconciliation moves recorded under source plan 7.1) **plus the in-scope split remainders** assigned to harness stages in section 3.3 (provisional: H1 +4, H3 +3, H4 +8, H5 +1, so H1 33, H2 58, H3 42, H4 48, H5 15, H6 10, **206** in total). The boundary is the operator-pinned `story-scope` (architecture 7) **as amended by the operator answer `split-case-ownership`** (section 11). The remainder count is fixed by the H0 split PR and recorded in `stages.yaml owes` and the H0 evidence record; after H0 the only permitted difference is a case moved out of a harness stage by a reviewed ledger change under HC-23, recorded in `movedCases[]`. | PF-3b, PF-4.1a to PF-4.6b, PF-4.0 | IO-3, AC-04, ID-10 |
| S-5 | 49 handlers are real (the 47 catalog actions other than `server.*`, `container.*`, `load.run`, plus the new `case.begin` and `case.end`), each listed in `OpaNetActions.Implemented` and each with driver/handler unit tests covering parameters, error results, capture shape against the catalog, and `case.end` cleanup. The 7 out-of-scope actions remain `NotImplementedException` stubs, and no active case reaches one. | PF-5a, PF-5b, PF-3a, PF-3b | IO-2, AC-03, ID-7 |
| S-6 | `AcceptanceGuardTests` pass: catalog = registrations = schema (56 actions); every active case has a closed stage; every action an active case uses has a closed provider stage (HC-26); tag grammar holds; no suite-level `teardown`; no MSTest parallelization; lint clean (`suiterun lint --binding-check --binding csharp --strict`); pending counts per stage written to the test log. | PF-3a, PF-3b, PF-3c | IO-5, AC-06 |
| S-7 | Job `acceptance-process` (Release, both OSes) runs `TestCategory=active&TestCategory=ci-only` and passes for every active `ci-only` harness case; `WorkflowGuardTests` keeps the job, its filter and the pack list in sync. | PF-7a to PF-7e | IO-6, AC-07, AD-8 |
| S-8 | After the two moves (conformance runner to `OpaNet.Conformance.Core`, `DesignerHostFactory` to `OpaNet.TestFixtures`) every existing test still passes, and the preservation baselines under `testdata/harness-baselines/` hold **under the comparison rule of each file** (architecture 9.5): (1) outcome, behaviour-probe and API files compare raw bytes, except that the conformance API file may additionally contain exactly the lines declared in `conformance-api.additions.txt`; (2) the moved `DesignerHostFactory.cs` compares byte for byte with `designer-host-factory.premove.cs.txt` after replacing only the `namespace` line and normalising line endings; (3) each `moved-test-inventory.v1.txt` compares by **containment**: every baseline test must still be discovered, tests added later are logged and do not fail, and classes marked `[BaselineInfrastructure]` are excluded on both sides (`InfrastructureMarkerIsClosed` keeps that marker to the two baseline classes). | PF-8a to PF-8h | AC-02, architecture 9.5 |
| S-9 | `TestHygieneTests` exists and passes over every test project, including the three new acceptance projects. | PF-9a, PF-9b | ID-6, AD-9 |
| S-10 | The PR template and `CLAUDE.md` carry the product-stage switch-on rule (HD-10), and `tests/bdd/README.md` describes the running harness instead of "specified, not implemented". | PF-10 | HD-10, section 3 IS-H0-9 |
| S-11 | One evidence record per stage (seven), in the format of architecture 3.6 plus the HC-25 fields `gateDurations[]` (os, configuration, acceptance seconds) and `budgetOverrun?` (legs, cause, remedy, owner, approving reviewer), with the post-merge `main` run confirmed. The H0 record also lists the final split-remainder assignment (section 3.3). | PF-11 | AC-08 |
| S-12 | The additive `CliApp.Run(string[] args, CliRunContext context)` overload is unit tested, and the existing three-argument overload keeps its behaviour by delegating to it (HC-19). | PF-12 | AD-10 |
| S-13 | **Gate time soft budget (HC-25).** Every stage's evidence record carries the acceptance project duration on each of the four gate legs (`ubuntu-latest`/`windows-latest` x Debug/Release), read from the TRX. No leg exceeds **10 minutes**, or, for every leg that does, the stage PR carries a reviewed overrun note with a remedy, approved before `stages.yaml` flips to `closed`. No test or script fails on duration. | PF-13a, PF-13b | operator answer `gate-time-budget` |

### 2.2 Proof rows

Labels and providers follow the Test & Environment Contract (architecture 9.1 to 9.3): every row carries **exactly
one** strategy label and names its provider; a criterion mixing pure logic with file, socket, process or runner I/O
is split into separate rows; no row proven by a `service:*` provider is `inline`; "same as OPA" is proven only by
`golden`. `review` marks evidence that is read by a reviewer, not executed by a test (architecture C16).

| Row | Proves | Strategy label | Provider | Architecture row |
| --- | --- | --- | --- | --- |
| PF-1a | S-1: all .NET test projects, 0 failed, 0 unclassified skipped, four legs | `service:vstest-trx` | TRX written by the `build-and-test` step `dotnet test OpaNet.sln --logger trx --results-directory TestResults` | C1c, C2b |
| PF-1b | S-1: designer unit tests | `review` | `build-and-test` job log of `npm ci && npm test` (Vitest) in `web/designer` | (gate definition) |
| PF-2a | S-2: tag selection (`TagSet.IsGateSelected`), expansion of a case into `max(1, examples.Count)` rows, display-name grouping | `in-process` | `OpaNet.Acceptance.UnitTest` over in-memory suite models and reflection over the loaded generated types | C1a |
| PF-2b | S-2: expected set (`expectedCaseRows`, `expectedTrxTests`, `ledgerCases`) computed from the committed suites | `service:repo-tree` | `AcceptanceGuardTests` reading `tests/bdd/suites/*.yml` from the `actions/checkout` working tree; attaches `acceptance-expected.json` | C1b |
| PF-2c | S-2: execution identity of the plain gate run | `service:vstest-trx` | `scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults` over the gate TRX and the `OPANET_ACCEPTANCE_JOURNAL` journal | C1c |
| PF-2d | S-2: the verifier rejects equal-count-wrong-subset, duplicate, missing, unexpected and not-executed inputs | `service:local-fs` | Pester tests in `scripts/tests/` over sample TRX and journal files under `TestDrive:` | C1c |
| PF-3a | S-3, S-5, S-6 (rules): stage closure and `needs`, handler-provider closure (HC-26), tag grammar, catalog = registrations = schema set logic, no active case reaching a stub, no `teardown`, no `ParallelizeAttribute` | `in-process` | Rule functions over in-memory documents; `OpaNetExtension.Actions`, `OpaNetActions.Implemented` and assembly attributes by reflection | C4a |
| PF-3b | S-3, S-4 (counts), S-5, S-6 (applied): the same rules over the committed catalog, `suite.schema.json`, suites and `stages.yaml`; `owes` equals tag-derived counts; pending counts logged | `service:repo-tree` | `AcceptanceGuardTests` and `LedgerTests` reading the checkout, read-only | C4b |
| PF-3c | S-6: runtime lint clean with binding check | `service:repo-tree` | `suiterun lint --binding-check --binding csharp --strict` invoked by `AcceptanceGuardTests` over the checked-out suites and schema | C4b |
| PF-4.0 | S-4 (split): each of the 18 ID-10 cases is split; every gated part is a separate `out` case with no stage tag and no step using `server.*`, `container.*`, `load.run` or a scope-gated feature left in its remainder; each remainder carries the stage tag of section 3.3 and is counted in that stage's `owes` | `service:repo-tree` | `LedgerTests` reading the committed suites, coverage map and `stages.yaml` from the checkout | C4b |
| PF-4.1a | S-4, H1: engine, compile and syntax cases | `in-process` | Generated tests on the gate; facade in memory (`RegoEngineBuilder`, `CompilerPipeline`, `Parser`) | C5 |
| PF-4.1b | S-4, H1: `fixture.*` and `fs.*` cases | `service:local-fs` | `TempDirFixture` (or `OPANET_E2E_FS_ROOT`) | C5 |
| PF-4.2a | S-4, H2: corpus cases | `in-process` | Corpus embedded in `OpaNet.Conformance.Core` | C6 |
| PF-4.2b | S-4, H2: output equal to OPA | `golden` | Embedded `opa-1.23.0/goldens/**` generated off-gate by `opa` 1.23.0, compared by `GoldenComparer` | C6 |
| PF-4.3a | S-4, H3: CLI and bundle cases without files | `in-process` | `CliApp.Run(args, CliRunContext)` with `StringConsole` and `InMemoryFileSystemView`; `BundleWriter`/`BundleReader` in memory | C7 |
| PF-4.3b | S-4, H3: CLI, bundle and key cases with files | `service:local-fs` | `PhysicalFileSystemView` over `TempDirFixture`; key material generated per case | C7 |
| PF-4.3c | S-4, H3: CLI output equal to OPA | `golden` | Embedded CLI goldens (`testdata/opa-1.23.0/cli/**`) | C7 |
| PF-4.4a | S-4, H4: `httpstub.*` and OTLP receiver cases | `service:loopback-http` | `LoopbackHttpFixture` (in-process Kestrel on `127.0.0.1:0`) | C8 |
| PF-4.4b | S-4, H4: `host.*` cases in `mode: testServer` | `service:designer-host` | `DesignerHostFactory` on `TestServer` | C9 |
| PF-4.4c | S-4, H4: telemetry listener, `engine.evalMany` and `store.*` cases | `in-process` | `ActivityListener`/`MeterListener` filtered by trace id; `InMemoryStore` via `IStore` | C10 |
| PF-4.5a | S-4, H5: `cli.start/output/stop` and `bench.run` cases without files | `in-process` | `FakeTimeProvider` and `CliRunContext.Cancellation` | C11 |
| PF-4.5b | S-4, H5: background CLI cases that read files | `service:local-fs` | `TempDirFixture` | C11 |
| PF-4.5c | S-4, H5: `fuzz.run` seeds and `repo.check` cases | `service:repo-tree` | `testdata/fuzz/**` and repository files read from the checkout | C11r |
| PF-4.5d | S-4: the `off-gate` case FUZ-019 | `golden` | Manual run with `TestCategory=active&TestCategory=off-gate` by the stage owner; TRX attached to the evidence record (HC-22) | C13 |
| PF-4.6a | S-4, H6: integration fixtures read from the tree | `service:repo-tree` | Committed `testdata/integration/**` in the checkout | C14 |
| PF-4.6b | S-4, H6: fixtures copied into the case workspace | `service:local-fs` | `fixture.copy` into `TempDirFixture` | C14 |
| PF-5a | S-5: driver/handler parameters, error results, capture shape against the embedded catalog copy, `case.end` cleanup of in-memory resources | `in-process` | `OpaNet.Acceptance.UnitTest`, drivers called with fake `ActionRequest`s | C3a |
| PF-5b | S-5: drivers that touch files (`FileSystemDriver`, `CliDriver` with `PhysicalFileSystemView`, `KeyMaterialDriver`) | `service:local-fs` | `TempDirFixture` per test | C3b |
| PF-7a | S-7: `tool.*` cases | `service:opanet-tool` | Job `acceptance-process`: `./packages` packed in the job, offline `nuget.config`, child process on loopback | C12 |
| PF-7b | S-7: `host.start mode: process` cases | `service:designer-host-process` | Job `acceptance-process`: published host on `127.0.0.1:0` | C12 |
| PF-7c | S-7: non-process `ci-only` cases (for example DEP-009, `local-fs, ci-only`) | `service:local-fs` | Job `acceptance-process`: `TempDirFixture` on the job runner | C12 |
| PF-7d | S-7 (rules): job present, filter `active&ci-only`, pack list in sync, no workflow sets `OPANET_CAPTURE_BASELINES` | `in-process` | `WorkflowGuardTests` rules over an in-memory YAML string | C17a |
| PF-7e | S-7 (applied): the same rules over `.github/workflows/build.yml` | `service:repo-tree` | `WorkflowGuardTests` reading the checkout | C17b |
| PF-8a | S-8 (1) and (2): outcome, API (with declared additions), behaviour-probe and namespace-normalised source baselines | `golden` | `HarnessBaselineTests` comparing embedded `testdata/harness-baselines/**` with `GoldenComparer` | C2a, C2c |
| PF-8b | S-8 (3): test-inventory containment and the closed marker set | `golden` | `HarnessBaselineTests.InventoryContainsBaseline` and `InfrastructureMarkerIsClosed` against embedded `moved-test-inventory.v1.txt` | C2a |
| PF-8c | S-8: the behaviour probe exercises the moved factory | `service:designer-host` | `DesignerHostBehaviorProbe` building `DesignerHostFactory` on `TestServer` | C2c |
| PF-8d | S-8: the probe's web root and workspace | `service:local-fs` | `TempDirFixture` used as `<root>` by the probe | C2c |
| PF-8e | S-8: the moved source file read for the source baseline | `service:repo-tree` | `tests/OpaNet.TestFixtures/DesignerHostFactory.cs` read from the checkout | C2c |
| PF-8f | S-8: existing conformance tests still pass | `in-process` | `tests/OpaNet.Conformance` over the embedded corpus | C2b |
| PF-8g | S-8: existing designer tests still pass | `service:designer-host` | `tests/OpaNet.Designer.Host.Tests` on `TestServer` | C2b |
| PF-8h | S-8: baselines were captured at the merged capture-tooling commit | `review` | Reviewer's passing `scripts/replay-baseline-capture.ps1` verdict in the evidence record | 9.5 |
| PF-9a | S-9 (rules): hygiene scan rules | `in-process` | `HygieneScanner.ScanSources` over in-memory source strings | C17a |
| PF-9b | S-9 (applied): every test project's `.cs` files | `service:repo-tree` | `HygieneScanner.Scan(repoRoot, ...)` from `TestHygieneTests` | C17b |
| PF-10 | S-10: process text present | `review` | PR diff of `.github/PULL_REQUEST_TEMPLATE.md`, `CLAUDE.md`, `tests/bdd/README.md` | (none) |
| PF-11 | S-11: evidence records | `review` | Stage PR descriptions (pre-merge) and comments (post-merge) | C16 |
| PF-12 | S-12: `CliRunContext` overload and delegation | `in-process` | `tests/OpaNet.Cli.Tests` with `StringConsole` and `InMemoryFileSystemView` | (AD-10) |
| PF-13a | S-13: per-leg acceptance duration measured | `service:vstest-trx` | The gate TRX of `OpaNet.Acceptance.MsTest` on each of the four legs: `TestRun/Times` `start` to `finish`, copied into `gateDurations[]` of the evidence record | 6.3 SLI |
| PF-13b | S-13: overrun note and remedy approved before close | `review` | Stage PR reviewer approving `budgetOverrun` in the evidence record before the closing commit merges | C16 |

---

## 3. In scope (committed in this story)

Grouped by stage; the work order and PR breakdown belong to implementation-plan.md. "IS" ids are referenced by the
risks and constraints below.

### 3.1 H0: test host, tags, guards (0 cases switched on)

| Id | Item | Deliverable |
| --- | --- | --- |
| IS-H0-1 | New test project `tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest` (`net10.0`, `IsTestProject`, not packable) generating one `[TestClass]` per suite and one `[TestMethod]` per case (per examples row) from `bddsuite.tests.yaml`; added to `OpaNet.sln`; `Smartpcr.BddSuite.Testing` 0.8.1 added to `Directory.Packages.props`. | HD-01 |
| IS-H0-2 | Gate filter `VSTestTestCaseFilter=TestCategory=active&TestCategory=gate`, verified on Windows and Linux at solution level; fallback committed `.runsettings`. A plain `dotnet test OpaNet.sln` runs 0 acceptance tests and reports 0 skipped at H0 exit. | ID-2 |
| IS-H0-3 | Tagging: every case gets `pending`; every Cover/Merge case gets its `stage-*` tag from source plan section 7; done by the new `opanet-acceptance ledger apply` verb editing YAML nodes in place (AD-6), never by line regex. | HD-02 |
| IS-H0-4 | Actions `case.begin` / `case.end` added to the catalog, schema regenerated, `beforeEach`/`afterEach` hooks added to all 30 suites; `AcceptanceRun`, `AcceptanceCase`, `CaseKey`, `ResourceStack` and the execution journal implemented. | ID-4, AD-3 to AD-5 |
| IS-H0-5 | Split of the 18 Cover/Merge cases that also exercise a scope-gated product (PG-25, PG-28, PG-29, PG-32): every step that needs the gated product (and every `server.*`, `container.*` or `load.run` step) moves into a separate case tagged `out` with no stage tag; the in-scope remainder keeps the original case id and is re-tagged with the stage section 3.3 assigns (`stage-hN` when that is a harness stage), and `stages.yaml owes` grows by the same count. A case with nothing in scope left goes back to the vote (ID-10). The coverage map and ledger are updated in the same PR. | ID-10; operator answer `split-case-ownership` |
| IS-H0-6 | `tests/bdd/stages.yaml` (stage status, `needs`, `owes`) and `OpaNet.Acceptance.UnitTest` with `AcceptanceGuardTests`, `LedgerTests` and the shape-test pattern. | HD-03, AD-7 |
| IS-H0-7 | `HygieneScanner` in `OpaNet.TestFixtures` and `TestHygieneTests` in `tests/OpaNet.Syntax.Tests` (created, not confirmed; P-8). | AD-9 |
| IS-H0-8 | `scripts/verify-acceptance-run.ps1` with Pester tests in `scripts/tests/`; the gate's `dotnet test` step gains `--logger trx` and `OPANET_ACCEPTANCE_JOURNAL`, followed by the verification step. | architecture 2.13 |
| IS-H0-9 | Process text: PR-template checklist and `CLAUDE.md` rule for product stages (HD-10); `tests/bdd/README.md` status, the "vote is the last tag" sentence replaced by "exactly one vote tag" (AD-6), and the `stage`/`switch` tag rows added. | HD-10 |

### 3.2 H1 to H6: handlers, data and cases

| Stage | Handlers made real (drivers in `OpaNet.Acceptance.Drivers`) | Supporting work in scope | Cases switched on |
| --- | --- | --- | ---: |
| H1 | `fixture.workspace/writeFiles/copy/generate`, `fs.read/list/mutate`, `engine.build/eval/inspect/dispose`, `compile.check`, `syntax.parse/format`; `services` translated to injected seams | `TempDirFixture` optional root (`OPANET_E2E_FS_ROOT`) | 29 + 4 = 33 |
| H2 | `conformance.run` (categories, case ids, `source: compilecases/scheduler/authz`), `golden.compare` (`{ match, diff }`, never throws on mismatch) | `OpaNet.Conformance.Core` library (move, with preservation baselines); `regen-goldens.ps1` new kinds and `commands.json` entries; the missing goldens generated off-gate with `opa` 1.23.0 and committed (the PG-34 part the harness cases name); vendored `compilecases`/`scheduler` testdata | 58 |
| H3 | `cli.run`, `bundle.write/read/sign/applyDelta` (sign, delta and verification fail the step as "not supported by OpaNet yet (PG-21)"), `fixture.keys/certificates/jwt/patchJson` | Additive product overload `CliApp.Run(string[] args, CliRunContext context)` in `OpaNet.Rego.Cli`, unit tested in `tests/OpaNet.Cli.Tests` (AD-10) | 39 + 3 = 42 |
| H4 | `httpstub.start/requests/update`, `host.start/request/lsp/stop` (`testServer` and `process` modes), `telemetry.listen/collect`, `engine.evalMany`, `store.create/transact/contend` | `LoopbackHttpFixture`; `DesignerHostFactory` moved into `OpaNet.TestFixtures` (with preservation baselines and behaviour probe) | 40 + 8 = 48 |
| H5 | `tool.install/run/uninstall`, `cli.start/output/stop`, `fuzz.run`, `repo.check`, `bench.run` (report only) | `tests/OpaNet.Fuzz` seeded harness and `testdata/fuzz/` seeds (the PG-35 part the harness cases name); `CliRunContext.Cancellation`; CI job `acceptance-process` and its `WorkflowGuardTests` rules (HD-12) | 14 + 1 = 15 |
| H6 | none new | `testdata/integration/{k8s,authz,terraform,cicd,cloud}` fixtures named by the harness cases, using only builtins OpaNet registers (the PG-36 part the harness cases name) | 10 |
| **Total** | **47 catalog handlers + `case.*`** | | **190 + 16 = 206** |

Per-suite distribution of the 190 is source plan 7.1 (columns H1 to H6, as reconciled in H0: DEP-010/DEP-017 H6 to H3, AUTH-013/AUTH-014 H2 to H6, FUZ-005 H5 to H3); the split remainders are added per section
3.3. `stages.yaml` mirrors both and the guard keeps them equal. Product defects found while switching a case on are
handled by HC-23.

### 3.3 Split remainders owed by this story (operator answer `split-case-ownership`)

**Assignment rule.** Source plan section 7: "a case belongs to the latest stage it needs: the harness stage of its
most-advanced action, or, if it exercises a product feature not built yet, that product deliverable's stage". It is
applied to the **remainder** after the H0 split, with stage order H1 < H2 < ... < H6 and handlers per section 3.2.
`core.*`, `wait` and `case.*` belong to H0. A remainder that still carries `ci-only` cannot close before H5, because
`acceptance-process` arrives in H5 (HC-21). A remainder that still needs an unbuilt product feature goes to that
product stage and is not owed here (section 4.1). A remainder whose actions span parallel stages (DEP-016 and
BND-010 use H3's `cli.run`/`bundle.*` but sit at H4) can only pass once both handlers are real. Its stage therefore
closes after the other stage. This is enforced by the closing rule (the case must pass) and by HC-26 (the provider
stage of every action an active case uses is closed), not by a new `needs` edge. The same handler-provider edge
drives recovery: reopening H3 also reopens H4 while such a case is active (section 9). The split
re-derives each remainder's tier tags. If BND-010's remainder keeps `ci-only` once `server.start` is removed, it
moves to H5 (H4 7, H5 2; total unchanged).

The table is provisional and was derived from the actions in `tests/bdd/suites/*.yml` at the baseline. The H0 split
PR produces the final assignment with `opanet-acceptance ledger`. It shows any difference from this table in its
description and records the final count in `stages.yaml owes` and the H0 evidence record. `LedgerTests` (PF-4.0)
then holds it.

| Case (suite) | Gated part moved to the `out` case | Remainder actions (latest first) | Stage |
| --- | --- | --- | --- |
| POL-006, POL-007, POL-012 (06) | OPA-server policy API (PAR-SRV-04) | `engine.build/eval/inspect` | H1 |
| SDK-014 (14) | Go-SDK plugin reconfiguration (PG-28) | `engine.build/eval` | H1 |
| DAT-017 (07) | Server data API (PAR-SRV-02) | `cli.run`, `fs.mutate`, `fixture.*`, `engine.*` | H3 |
| OBS-019 (24) | Server explain output (PAR-SRV-07) | `cli.run` (H3) after `golden.compare` (H2) | H3 |
| CMP-024 (03) | Wasm compile target (PG-32) | `cli.run` (H3) after `conformance.run` (H2), `engine.eval`, `fs.list` | H3 |
| POL-001, POL-002, POL-004, POL-005, POL-010 (06) | Server policy API (PAR-SRV-04) | `host.start/request` (designer host), `fs.read`, `fixture.workspace` | H4 |
| POL-011 (06) | `load.run` steps (concurrency load, out-of-scope stub) | `host.start`, `engine.evalMany`, `engine.*` | H4 |
| DEP-016 (26) | Discovery/plugin bundle activation (PAR-CP-02, PG-29) | `engine.evalMany` (H4), `cli.run`, `bundle.write/read` | H4 |
| BND-010 (09) | `server.start/logs` polling and status plugin (PG-29) | `httpstub.start/update` (H4), `cli.run`, `bundle.*` | H4 |
| WASM-013 (15) | Wasm target run (PAR-CMP-05, PG-32) | `tool.install/run` (H5, `ci-only`), `conformance.run`, `fixture.copy` | H5 |
| BND-026 (09), SEC-015 (18) | Control-plane plugin part (PAR-CP-05, PG-29) | `opanet sign` / `--verification-key`, which need bundle signing | PG-21, not owed (`pending`) |

Provisional totals: 16 owed (H1 4, H3 3, H4 8, H5 1); 2 move to PG-21; 18 new `out` cases. The ledger after H0
is therefore 206 harness, 126 product (142 - 18 + 2), 72 Defer and 305 Out (287 + 18), 709 cases in total. If
a remainder has nothing in scope it goes back to the vote (ID-10) and the H0 PR lowers the counts to match.

---

## 4. Out of scope

### 4.1 Product stages (`PG-*`) and their cases (142 at baseline, 126 after the H0 split)

Each `PG-*` deliverable keeps its own design, plan and PR; its PR switches on its own `stage-pg-NN` cases under the
closing rule (ID-9). This story only builds the rule and the machinery (HD-10, the guard). Largest waiting groups:
`opanet test` (PG-19, 21 cases), bundle signing and verification (PG-21, 13), caches and embedding options (PG-17,
12), CLI flag parity (PG-20, 12), `http.send` (PG-12, 11), JWT (PG-10, 10). Their cases stay `pending` with their
stage tag at story end; that is the expected state, not a gap. After the H0 split (section 3.3) the 16 owed remainders leave this group, and BND-026 and SEC-015 join PG-21, whose bundle signing they need.

### 4.2 H7 and the 72 Defer cases

H7 waits for the coverage vote in `docs/parity/upstream-e2e-scenarios.md` section 3. Defer cases receive no stage tag
and stay `pending` (architecture 3.1). Re-tagging them is HD-11, not this story.

### 4.3 The 287 Out cases and their actions

OPA server, discovery, decision logging, status plugins, Wasm, disk store, performance and scalability runs. Their
first step stays `core.skip` with the ruling decision (D6/PD-3, PD-4, NG-8); they stay `pending`, so the gate filter
never selects them. Their actions `server.start/request/signal/logs`, `container.start/exec` and `load.run` stay
`NotImplementedException` stubs; the guard proves no active case reaches them.

### 4.4 Items the source plan mentions that this story does not do

| Item | Why not here |
| --- | --- |
| The product side of PG-34 / PG-35 / PG-36 beyond what the owed cases (S-4) name | Those deliverables are wider than the harness (for example the full golden set and fuzz targets for every parser surface). This story commits only the goldens, seeds and fixtures that its own cases load. |
| Bundle signing, verification and delta in `OpaNet.Bundles` | PG-21. The H3 handlers fail those steps loudly until PG-21 ships an API; the cases stay at `stage-pg-21`. |
| `opanet test`, `http.send`, JWT, caches and the other features the 142 product cases need | Product scope (4.1). |
| Action proposals not adopted (`host.await`, `host.logs`, `syntax.corpus`, `lsp.request`, `tool.pack`, `engine.evalMany swapEvery`, extra httpstub route options, `ci.*`) | `tests/bdd/README.md` "Known gaps"; added only when an owed case needs one, via *Declare action*, under HC-15. |
| Tightening approximating cases (trace counts on text, single-module "every corpus module" checks, sequential "overlap" cases) | The cases are switched on as authored; tightening is follow-up authoring, recorded as such, never a reason to hold a stage open. |
| Any performance threshold | NG-8; `bench.run` reports numbers only. |

---

## 5. Non-goals

| Id | Non-goal | Consequence |
| --- | --- | --- |
| NG-S1 | Building OPA-parity product features. | A case that fails because the product lacks a feature belongs to that feature's `PG-*` stage; this story never implements a feature to make a harness case pass, except the additive `CliRunContext` seam (AD-10) and small defect fixes under HC-23. |
| NG-S2 | Replacing the existing gate tests (conformance runner, `StaleGoldenTests`, Reqnroll story scenarios under `tests/Features` and `tests/Steps`, designer tests). | The suites run beside them. The two moves relocate code; they do not rewrite or drop a test (S-8). |
| NG-S3 | Proving equivalence with OPA by running `opa`. | "Same as OPA" is proven only by goldens generated off-gate by `opa` 1.23.0; the gate never runs `opa` (architecture 9.3 rule 3). |
| NG-S4 | A second runner or framework (xUnit, NUnit, a custom console runner on the gate). | Generated MSTest tests on 3.6.4 are the only gate runner (ID-1, AD-2). `suiterun` stays an authoring and lint tool. |
| NG-S5 | Raising coverage numbers. | Success is cases switched on and passing with honest assertions, not line coverage. |
| NG-S6 | Changing the coverage vote, case scope, or the Cover/Defer/Out recommendation of any case. | Vote changes are HD-11/H7. The only case-shape change is the ID-10 split, which follows rules already decided. |
| NG-S7 | A lab or long-lived test environment. | Every tier runs on a CI runner or developer machine; there is no `lab-*` environment for OpaNet. |
| NG-S8 | Publishing new NuGet packages. | `OpaNet.Acceptance*`, `OpaNet.Conformance.Core`, `OpaNet.TestFixtures`, `OpaNet.Fuzz` are not packable; the packable set and `verify-packages.ps1` expectations do not change. |

---

## 6. Hard constraints

A hard constraint is not traded against schedule. Breaking one fails review, a guard, or the gate. "Enforced by"
names the mechanism; "review" means no automated check exists and the reviewer owns it.

### 6.1 Platform, build and packages

| Id | Constraint | Source | Enforced by |
| --- | --- | --- | --- |
| HC-1 | Every new project (`OpaNet.Acceptance.MsTest`, `OpaNet.Acceptance.UnitTest`, `OpaNet.Conformance.Core`, `OpaNet.Fuzz`) sets `<TargetFrameworks>net10.0</TargetFrameworks>` explicitly; `Directory.Build.props` still defaults to `net462;net10.0`, and no `net462` target or code path may appear. SDK stays `10.0.100` (`global.json`). | `CLAUDE.md` (C-20) | build; review |
| HC-2 | Central Package Management: versions only in `Directory.Packages.props`. `Smartpcr.BddSuite` and `Smartpcr.BddSuite.Testing` are both **0.8.1** (one release, one generator, one runtime). | `CLAUDE.md`; AD-1 | restore (CPM errors on inline versions); review |
| HC-3 | **MSTest stays 3.6.4** (operator-pinned `mstest-version`). No `VersionOverride`, no project-local or repo-wide upgrade. Suites may use `beforeEach`, `afterEach` and suite-level `setup`, never suite-level `teardown`. A generator incompatibility with 3.6.4 is solved by generator configuration, suite content or an upstream 0.8.x fix pinned under HC-2; if none works, H0 stops and the blocker returns to the operator. The one operator-approved exception is the build-time rewrite of two generated constructs in `OpaNet.Acceptance.MsTest.csproj` (`mstest3-generator-blocker`, AD-14, R-2). | AD-2, AD-14 | `AcceptanceGuardTests` (no `teardown`); `GeneratedSuitesTests`; review |
| HC-4 | Repository code style applies to all new C#: `this.` qualification, camelCase private fields without underscore, PascalCase statics, usings inside the namespace, Microsoft file header. `TreatWarningsAsErrors` is `false`, so the reviewer, not the compiler, holds this line. | `.editorconfig`; `CLAUDE.md` | review |
| HC-5 | New test projects set `IsTestProject=true` and `IsPackable=false` and are added to `OpaNet.sln`; the packable set, `verify-packages.ps1` expectations and the `vars.OPANET_PUBLISH_ENABLED` gate on every `dotnet nuget push` are unchanged (NG-S8). | `CLAUDE.md` "GitHub Actions" | `WorkflowGuardTests` |

### 6.2 Gate and hermeticity

| Id | Constraint | Source | Enforced by |
| --- | --- | --- | --- |
| HC-6 | The gate is unchanged in shape: `dotnet test OpaNet.sln` plus `npm ci && npm test`, four legs. The only additions are `--logger trx --results-directory TestResults`, the `OPANET_ACCEPTANCE_JOURNAL` variable and the `verify-acceptance-run.ps1` step. No gate job gains `continue-on-error`. | source plan 2 "Gate"; architecture 2.13 | `WorkflowGuardTests` |
| HC-7 | **Zero skipped acceptance tests on the gate.** Pending cases are filtered out by `VSTestTestCaseFilter`, never generated as skipped or inconclusive; `core.skip` Out cases are never selected. | E2E-P9-01; ID-2 | `verify-acceptance-run.ps1` (`notExecuted = 0`) |
| HC-8 | **Deterministic by construction** (C-43, G10): no handler or driver reads the real clock, DNS, random source or binds a non-loopback address. `services` (`clock`, `seed`, `dns`, `http`, `printSink`, `timeProvider`) map onto `IClock`, `IRandom`, `IDnsResolver`, `HttpMessageHandler`, `IPrintSink`, `FakeTimeProvider`. Ports are always `127.0.0.1:0`, read back. Durations are reported, never asserted. | ID-6; architecture 9.0 | `TestHygieneTests` (created in H0, IS-H0-7) |
| HC-9 | The gate legs have **no docker, no `opa` binary and no `./packages` folder**. `process`-tier and `ci-only` cases run only in `acceptance-process`; `tool.*` and `host.start mode: process` fail fast with a clear message when their prerequisite is absent instead of relying on a generator guard. | ID-3; P-10 | handler unit tests; guard (process cases are never `gate`) |
| HC-10 | The acceptance test assembly never enables MSTest parallelization; per-case isolation is by `CaseKey(Suite, Case, ExamplesRow)`; telemetry capture keeps only spans whose `TraceId` the current `AcceptanceCase` started. | AD-5, AD-12 | `AcceptanceGuardTests` (no `ParallelizeAttribute`) |
| HC-11 | Nothing pre-exists: every dependency a case uses is created by its actions and released by `case.end` in reverse order; `case.end` fails the case if anything is still running (`leaks` non-empty). Key material is generated per case and never committed. | ID-4; architecture 6.4, 9.0 | handler unit tests (cleanup); `case.end` |

### 6.3 Data and goldens

| Id | Constraint | Source | Enforced by |
| --- | --- | --- | --- |
| HC-12 | Goldens come **only** from the real `opa` 1.23.0 via `scripts/regen-goldens.ps1` (which refuses any other version), are reviewed like code and never hand-written. A case whose golden is missing cannot switch on until the golden is committed. | ID-8; `CLAUDE.md` "Regenerating OPA goldens" | `StaleGoldenTests`; review |
| HC-13 | New `testdata/` content (`integration/`, `fuzz/`, `harness-baselines/`, new goldens) inherits `testdata/** -text`; nothing converts line endings, and comparisons are raw bytes unless a step lists `normalize`. | `.gitattributes`; architecture 4.2 `golden.compare` | `StaleGoldenTests`; preservation baselines |
| HC-14 | Integration fixtures use only builtins OpaNet registers, and are authored in this repository or copied from Apache-2.0 sources with attribution kept beside them (the vendored corpus precedent, `testdata/opa-1.23.0/LICENSE`). | HD-09; licensing | review; a `repo.check` rule if one is added |

### 6.4 Suites, catalog and handlers

| Id | Constraint | Source | Enforced by |
| --- | --- | --- | --- |
| HC-15 | The catalog `actions.catalog.yaml` is the single source for actions. `suite.schema.json` and `suite.schema.md` are regenerated by the Suite Authoring extension's `Build-Schema.ps1`, never hand-edited. Registration stays one `["name"] = OpaNetActions.Handler,` line per action (the extension reads that shape). After H0 the set is 56 actions everywhere. | `tests/bdd/README.md`; ID-7 | `AcceptanceGuardTests` (catalog = registrations = schema) |
| HC-16 | Case tags are rewritten only by `opanet-acceptance ledger`, by YAML node, leaving every other byte of a suite unchanged. Each case has exactly one vote tag, exactly one switch tag, and exactly one stage tag when its vote is `cover` or `merge`. | AD-6; architecture 3.1 | `AcceptanceGuardTests`; `LedgerTests` |
| HC-17 | A handler returns exactly the catalog's capture keys (an extra key only where the shape is open) and signals failure with `ActionException` (`Failed`, `AssertionFailed`, `TimedOut`), never with an assertion library. A parameter the product cannot honour **fails the step**; it is never ignored, so no case passes vacuously. | ID-7; architecture 4.7, F-2, F-13 | shape test per handler (S-5) |
| HC-18 | **No case is switched on failing, skipped or weakened.** Editing an owed case's assertions is allowed only to correct an authoring error, with the reason in the evidence record; loosening an assertion to make a product mismatch pass is forbidden. | source plan 5.1 rule 2 | review; evidence record |

### 6.5 Product code and moves

| Id | Constraint | Source | Enforced by |
| --- | --- | --- | --- |
| HC-19 | The only planned product change is the **additive** `CliApp.Run(string[] args, CliRunContext context)` overload in `OpaNet.Rego.Cli` (token property `Cancellation`); the existing three-argument overload keeps its signature and delegates to it. No public API of a packable package is removed or changed in this story. | AD-10; architecture 8 item 12 | `tests/OpaNet.Cli.Tests`; review |
| HC-20 | Each move (conformance runner H2, `DesignerHostFactory` H4) is preceded by a merged capture-tooling PR, and the move PR's first commit adds baselines captured at that merged commit. The existing tests keep their assertions unchanged. | ID-5; architecture 9.5 | preservation baselines (C2a, C2c); gate (C2b) |

### 6.6 CI and stage process

| Id | Constraint | Source | Enforced by |
| --- | --- | --- | --- |
| HC-21 | `acceptance-process` runs `TestCategory=active&TestCategory=ci-only` (not `...&process`), Release, `ubuntu-latest` and `windows-latest`, packing `./packages` in the job and installing the tool from an offline `nuget.config`. It is required for merging any PR that activates a `ci-only` case. | AD-8; HD-12 | `WorkflowGuardTests` |
| HC-22 | `off-gate` cases (today only FUZ-019) are run manually by the stage owner with `TestCategory=active&TestCategory=off-gate`; the TRX is attached to the evidence record. No scheduled job, no re-tagging. | AD-8 (operator-pinned `off-gate-runner`) | review |
| HC-23 | **Product-defect rule.** When a case fails because the product is wrong, not the handler: fix the product in the same stage only if the fix is confined to one product type, carries its own unit test in that product's test project, and changes no public API; otherwise move the case to the owning `PG-*` stage through a reviewed ledger change (tag and `stages.yaml owes` updated together, `movedCases[]` and `productDefects[]` in the evidence record). If cumulative moves out of H1 to H6 exceed **10% of the owed total, rounded down (20 of the provisional 206)**, the story stops and returns to the operator: at that volume the ledger, not the harness, is wrong. | source plan 8 row 2, made concrete | `LedgerTests` (`owes` equals tags); review |
| HC-24 | Each harness stage closes in its own PR, meets the closing rule (source plan 5.1) and flips `stages.yaml` to `closed` with `closedIn: pr-<number>`. A stage cannot close while a stage in its `needs` list is open (H1 needs H0; H2, H3, H4, H6 need H1; H5 needs H3). | ID-9; AD-7 | `AcceptanceGuardTests` |
| HC-25 | **Gate time soft budget: 10 minutes per gate leg** for the `OpaNet.Acceptance.MsTest` project, on each of `ubuntu-latest` and `windows-latest`, Debug and Release. The duration on every leg is read from the gate TRX (`TestRun/Times` start to finish) and recorded in `gateDurations[]` of every stage's evidence record. An **overrun** (any leg above 10 minutes on the stage PR's `headSha`) needs, before the stage closes, a `budgetOverrun` note reviewed and approved in the stage PR. The note names the legs and durations, the slowest suites and cases from the TRX, and the remedy. The remedy is either applied in the same PR with a re-measured duration, or a follow-up change with an owner and the stage by which it lands. The budget is **not** an automatic check: no test, guard or `verify-acceptance-run.ps1` rule fails on duration, the gate stays a pass/fail signal on behaviour, and cases never assert on time (HC-8). It does not apply to `acceptance-process` or the off-gate run, whose durations stay informational. A remedy may not use MSTest parallelization (HC-10) or weaken a case (HC-18). Moving a slow family to `ci-only` is a reviewed ledger change. | operator answer `gate-time-budget` (amends architecture 6.3) | review at stage close (PF-13b); TRX (PF-13a) |
| HC-26 | **Handler-provider closure.** Each catalog action has exactly one provider stage: the stage whose PR makes its handler real (section 3.2). `core.*`, `wait` and `case.*` belong to H0. The provider is recorded as `provides:` on that stage in `stages.yaml`. Every action used by an `active` case must have a `closed` provider stage, whatever stage owns the case. A stage cannot close while any of its cases uses an action whose provider is open, and any recovery reopens consumers through the handler-provider edges of section 9. | ID-9; section 3.3 (split remainders that span H3/H4); section 9 | `AcceptanceGuardTests` (rule over suites + `stages.yaml`); the existing "no active case reaches a stub" rule as backstop |

---

## 7. Corrections to the source plan carried by this story

The source plan was written before its assumptions were checked against code. Where the code disagreed, the
architecture pinned a resolution; this spec treats those resolutions as binding. Any sibling document still using
the left-hand column is out of date.

| Source plan says | Reality | Resolution (binding) |
| --- | --- | --- |
| Per-case type `CaseContext` (ID-4) | `Bdd.Suite.Execution.CaseContext` already exists in the runtime | `AcceptanceCase` (AD-3) |
| `Smartpcr.BddSuite.Testing` only up to 0.8.0, "or pin both to 0.8.0" (ID-1) | 0.8.1 is published on nuget.org | Both 0.8.1 (AD-1, HC-2) |
| Generated tests need nothing from MSTest | The Testing package documents MSTest 4 as minimum (suite `[ClassCleanup]` attribution) | Stay on 3.6.4, forbid suite-level `teardown` (AD-2, HC-3) |
| `TestHygieneTests` "already scans test projects" (ID-6, H0 step 13) | It does not exist | Created in H0 (AD-9, IS-H0-7) |
| `acceptance-process` filter `active&ci-only&process` (HD-12) | SEC-029 and DEP-009 are `local-fs, ci-only`, not `process`; FUZ-019 is `off-gate` with no runner | Filter `active&ci-only`; manual `off-gate` TRX (AD-8, HC-21, HC-22) |
| "The vote is the last tag" (`tests/bdd/README.md`) | Two tags (stage, switch) are appended after it; five suites wrap `tags:` over two lines | "Exactly one vote tag", parsed by vocabulary (AD-6, HC-16) |
| `cli.run` over `CliApp.Run(args, IConsole, IFileSystemView)` with injected environment (HD-06) | That overload cannot carry environment, stdin, services or cancellation | Additive `CliRunContext` overload (AD-10, HC-19) |
| `TempDirFixture` honours `OPANET_E2E_FS_ROOT` (catalog note) | It always roots under the OS temp dir | Optional root constructor (architecture F-11) |
| "Done when the count of active cases matches" (implicit in AC-01) | Equal counts over a wrong subset pass a count check | Identity check by `verify-acceptance-run.ps1` (S-2) |
| Section 7.2: the in-scope halves of the 18 split cases "move to the harness stages", without naming which | The `story-scope` count of 190 (architecture 7) was taken before the split; 7.2's "harness stages also needed" column describes the unsplit cases (for example PG-25 lists H5 because of `server.start`) | Operator answer `split-case-ownership` amends `story-scope`: the story owes the in-scope remainders. Stages per section 3.3, using the source plan 7 "latest stage it needs" rule on the remainder; total 190 + 16 = 206 provisional, final after the H0 split PR |

---

## 8. Identified risks

Likelihood (L) and impact (I) are High/Medium/Low. "Trigger" is the observable signal that the risk has fired.

| Id | Risk | L | I | Trigger | Mitigation | Owner |
| --- | --- | :-: | :-: | --- | --- | --- |
| R-1 | **Capacity.** 21 points for 49 handlers, two code moves with preservation baselines, three new projects, a ledger tool, a verification script, a CI job, goldens and fixtures. The scope is operator-pinned (`story-scope`) and is not narrowed by this spec. | H | H | H1 and H2 together take more than half the story's elapsed time | Stage PRs are independently mergeable and leave the gate green (section 9), so an unfinished stage is visible as `status: open` with its cases `pending`, never as a red gate. Drivers (AD-13) keep handler work mechanical. If the trend holds after H2, the stage owner reports remaining stages and pending counts to the operator; nothing is cut silently. | story lead |
| R-2 | MSTest 3.6.4 rejects or misreports generated code from `Smartpcr.BddSuite.Testing` 0.8.1. | M | H | H0 build fails, or a failed hook is attributed to the wrong test | HC-3 sequence: generator configuration, suite content, upstream 0.8.x fix; then operator escalation. No suite-level `teardown`, so the known MSTest 3 defect is designed out. **Materialized in H0** (F-15): 0.8.1 emits `[TestMethod(DisplayName = ...)]` (CS0617) and `TestContext.Properties.TryGetValue` (CS1061), and none of the three fixes removes both. Escalated; operator decision `mstest3-generator-blocker` (2026-12-08 UTC, AD-14) approved a build-time rewrite of exactly those two constructs by the `BddSuiteMsTest3Compatibility` target in `OpaNet.Acceptance.MsTest.csproj`; the build fails if either construct survives the rewrite, and `GeneratedSuitesTests` proves the result. **Removal trigger**: a published `Smartpcr.BddSuite.Testing` 0.8.x that emits MSTest 3-compatible code; pin it under HC-2 and delete the target in the same PR. | H0 owner |
| R-3 | `VSTestTestCaseFilter` in the project file is ignored by solution-level `dotnet test` on one OS; pending cases run and fail the gate. | M | H | H0 step "plain run shows 0 acceptance tests" fails on a leg | Verified on both OSes before any case activates; fallback committed `.runsettings` through `RunSettingsFilePath`; `verify-acceptance-run.ps1` catches any leak afterwards. | H0 owner |
| R-4 | A harness case fails because the product is wrong. | H | M | A switched-on case fails with a correct handler | HC-23: small fix in stage, or reviewed move to the `PG-*` stage; escalation past 10% of the owed total (20 of the provisional 206). | stage owner |
| R-5 | The H2 goldens need `opa` 1.23.0, which the gate lacks; H2 waits on a person. | M | M | H2 PR without goldens for its owed cases | Off-gate by design (ID-8); the stage owner runs `regen-goldens.ps1` once, attaches the log to the evidence record; H3, H4 and H6 proceed in parallel. This is the one step that depends on a person rather than a contract; the contract is the version check inside the script plus `StaleGoldenTests`. | H2 owner |
| R-6 | The conformance or designer move silently changes behaviour while every existing test still passes. | L | H | Baseline replay differs | HC-20: baselines captured at the merged capture-tooling commit before the move; byte comparison; reviewer replays with `replay-baseline-capture.ps1`. | H2, H4 owners |
| R-7 | Gate duration grows past what developers tolerate: the acceptance assembly is non-parallel (HC-10) and at story end runs every expanded test of the 206 owed cases on four legs. | M | M | Any gate leg's acceptance project duration (TRX, `gateDurations[]`) exceeds the **10-minute soft budget** (HC-25), or rises stage over stage toward it | HC-25: the duration is recorded in every evidence record. An overrun does not fail the gate, but the stage cannot close until a reviewed `budgetOverrun` note with a remedy is approved in its PR. Candidate remedies: cheaper fixtures, `suite.setup` instead of per-case setup, fewer examples rows where the assertion is unchanged, or a reviewed move of a slow family to `ci-only`. Parallelization is excluded (it breaks telemetry isolation, AD-12). | story lead |
| R-8 | Cross-OS divergence: path separators, temp roots, CRLF in captured stdout, file-lock timing in `fs.mutate` or `case.end` on Windows. | M | M | A case passes on one OS leg only | `testdata/** -text` (HC-13); drivers normalize only what a step's `normalize` lists; `case.end` retries deletes with bounded attempts on Windows; both OS legs are required by the closing rule. A case may not be tagged one-OS. | stage owners |
| R-9 | Process-tier flakiness in `acceptance-process` (tool install, child-process startup, port read-back). | M | M | Intermittent failure in the job | Poll on conditions (`Now listening on:`), never sleep; retries are not allowed to hide a failure: a flaky case returns to `pending` with a recorded reason (source plan 8). | H5 owner |
| R-10 | `Build-Schema.ps1` (external, from the Suite Authoring extension) is unavailable or at a different release when `case.*` is added. | L | M | Regenerated schema differs from what the 0.8.1 runtime expects | Use the extension at release 0.8.1 (`tests/bdd/README.md`); the guard compares catalog, registrations and schema, so a mismatched schema fails the gate rather than shipping. | H0 owner |
| R-11 | The ID-10 split renames or adds cases, shifting counts in `stages.yaml`, the coverage map and source plan 7.1, and the remainder stage assignment differs from section 3.3. | M | L | `LedgerTests` fails after the split, or the H0 PR's ledger output differs from section 3.3 | Split, coverage-map update and ledger update in one PR. The new `out` cases carry no stage tag. Each remainder gets the section 3.3 stage tag, and that stage's `owes` grows by the same count (206 provisional). Any difference from section 3.3 is listed in the H0 PR and reviewed there. | H0 owner |
| R-12 | Bundle steps that fail until PG-21 are mistaken for harness defects, or "fixed" by fabricating `{ ok: false }`. | L | M | A driver returns a synthetic result for sign, delta or verification | HC-17 and architecture 4.2: those steps fail with `not supported by OpaNet yet (PG-21)`; their cases stay at `stage-pg-21`. | H3 owner |
| R-13 | Process-wide `ActivityListener`/`MeterListener` pick up spans from another engine in the same case or from test infrastructure. | L | M | Telemetry case sees unexpected spans | TraceId filter per `AcceptanceCase` (HC-10); the listener is created and disposed per case. | H4 owner |

---

## 9. Rollback path

Every change in this story can be reverted without touching product behaviour, because the harness sits beside the
product and pending cases never run.

**Reopen cascade (applies to every row below).** Three guard rules constrain any recovery:
- an `active` case needs a `closed` stage;
- a `closed` stage cannot have an `open` stage in its `needs` (HC-24; architecture 3.2);
- every action an `active` case uses must have a `closed` **provider stage** (HC-26).

So reopening a stage S is never done alone. The recovery PR computes the **dependent closure** of S as a fixpoint over
two kinds of edge, starting from the set {S}:

1. **`needs` edges:** add every closed stage whose `needs` contains a member of the set.
2. **Handler-provider edges:** add every closed stage that owns an `active` case using an action whose provider stage
   (the stage that made its handler real, per section 3.2 and `provides:` in `stages.yaml`) is a member of the set.

Repeat until nothing is added. In that same PR, the recovery sets every stage in the closure to `status: open` with
`closedIn: null` and returns every `active` case of those stages to `pending`. The PR description lists the reopened
stages, the edge that pulled each one in, and the cases returned to pending. Handlers and drivers may stay; only stage
status and switch tags change.

Edges in this story:
- `needs`: H0 -> H1 -> {H2, H3, H4, H6} and H3 -> H5; product stages add edges from source plan 7.2 (for example PG-19
  needs H3).
- Handler-provider: wherever a case uses an action from a stage that is not in its `needs` chain. Examples are the
  split remainders DEP-016 and BND-010 at H4, which use H3's `cli.run` and `bundle.*` (section 3.3). Any base-ledger
  case at H2, H4 or H6 that calls `cli.run` or `golden.compare` is the same.

So reopening H3 reopens H5 (a `needs` edge) and H4 (a provider edge through DEP-016 and BND-010). It then reopens any
closed `PG-*` stage that needs or uses H3, H4 or H5. No active case is left calling a handler that the revert returns
to a stub.

| What is reverted | How | Effect |
| --- | --- | --- |
| A single case, product defect | Reviewed ledger move to the owning `PG-*` stage under HC-23 (tag and both `owes` updated together) | The case leaves the harness stage, so its stage stays closed and nothing cascades. This is the preferred path when HC-23 applies. |
| A single case, any other reason | Its switch tag back to `pending` via `opanet-acceptance ledger`; its stage and that stage's dependent closure reopened in the same PR (cascade above) | The case stops running; a closed stage never owes a pending case and no closed stage depends on an open one, so the guard stays green. |
| A stage (H1 to H6) | Reopen its dependent closure first (cascade above, both edge kinds; own PR or first commit), then `git revert` the stage PR | Its cases return to `pending`, its handlers return to the previous state (stubs or the earlier driver), and `stages.yaml` returns to `open`. No later stage is left closed above an open prerequisite, and no active case in another stage still calls a handler the revert removed (HC-26; the "no active case reaches a stub" guard is the backstop). |
| A failed post-merge `main` run | Follow-up PR reopens the failing stage **and its dependent closure**, returning all their active cases to `pending` (architecture 3.6, cascade above) | Gate green again within one PR; the evidence record of each reopened stage notes the reversal and the triggering run. |
| A move (H2, H4) | Reopen the stage that depends on the moved code (H2 or H4) and its dependent closure (cascade above), then `git revert` the move PR | Code returns to `tests/OpaNet.Conformance` or `tests/OpaNet.Designer.Host.Tests`; the baselines stay valid because they were captured from the pre-move code. |
| `CliRunContext` (H3, H5) | `git revert` | Additive overload removed; the three-argument `CliApp.Run` was never changed; only acceptance drivers depend on the overload. |
| `acceptance-process` (H5) | Remove the job and its `WorkflowGuardTests` rule in one PR, which also reopens every stage owning an active `ci-only` case and its dependent closure (cascade above) | `ci-only` cases return to `pending`; the gate is unaffected. |
| H0 (the whole harness) | Revert H0 after all later stages | The solution loses the three acceptance projects and the verification step; the suites return to "specified, not implemented". |

No rollback requires data migration, a package unpublish or a product release.

---

## 10. Assumptions and dependencies

| Id | Assumption or dependency | If false |
| --- | --- | --- |
| A-1 | `Smartpcr.BddSuite.Testing` 0.8.1 stays available on nuget.org and the restore on CI can reach it. | Restore fails; pin to a mirrored feed in `NuGet.config` (operator action). |
| A-2 | The runtime hands the object returned by `OpaNetExtension.Start` to every handler as `ActionRequest.State`. | Fallback `AcceptanceRun.Current` set in `Start` (AD-4); verified in H0. |
| A-3 | `afterEach` runs after a failed step, so `case.end` cleanup always happens. | Leaks across cases; H0 proves it with a deliberately failing case in the unit tests before any case activates. |
| A-4 | A developer with `opa` 1.23.0 is available once for H2 (R-5). | H2 cannot close; H3, H4 and H6 are unaffected. |
| A-5 | The coverage vote does not change Cover/Merge recommendations during the story. | Re-tag through HD-11 after the story; this story's owed set is frozen at the H0 ledger, plus recorded moves. |
| A-6 | Source plan section 7 counts are correct at `d67d0f7` (691 cases: 190 harness, 142 product, 72 Defer, 287 Out); after the H0 split they become 709 (206 harness, 126 product, 72 Defer, 305 Out) per section 3.3. | `LedgerTests` fails on first `ledger apply`; the counts are corrected in the H0 PR with the diff shown. |
| A-7 | Product APIs named by the drivers exist as listed in architecture 4.2 (`RegoEngineBuilder`, `PreparedQuery.EvaluateAsync`, `CompilerPipeline`, `Parser`, `AstLowerer`, `Formatter`, `BundleWriter`, `BundleReader`, `InMemoryStore` via `IStore`). | Parameter fails the step (HC-17); case stays in or moves to a product stage (HC-23). |

---

## 11. Open decisions

**None open.** Iteration 1 raised two questions, and the operator has answered both; H0 Stage 1.1 escalated a third
(R-2), also answered. The answers are binding and **amend** the earlier upstream pins named below. This spec applies
them; it does not ask for them again. Architecture sections 6.3 and 7 still state the pre-answer values and need to
be aligned (section 12).

| Decision | Operator answer (binding) | Amends | Applied in this spec |
| --- | --- | --- | --- |
| `split-case-ownership`: does the story owe the in-scope halves of the 18 scope-gated cases split in H0 (PG-25: DAT-017, OBS-019, POL-001, POL-002, POL-004 to POL-007, POL-010 to POL-012; PG-28: SDK-014; PG-29: BND-010, BND-026, DEP-016, SEC-015; PG-32: CMP-024, WASM-013)? | "Yes: split in H0 and owe the in-scope halves (190 plus remainders)" | `story-scope` count of 190 (architecture 7) | The split is done in H0 (IS-H0-5). Each remainder is tagged with the harness stage of section 3.3, and `owes` grows to match. S-4 owes 190 + 16 = 206 (provisional, final after the H0 PR). A remainder that still needs an unbuilt product feature (BND-026 and SEC-015: bundle signing, PG-21) stays with that product stage under the source plan 7 rule. The HC-23 escalation threshold scales to 10% of the owed total. |
| `gate-time-budget`: what run-time ceiling applies to the acceptance project per gate leg? | "Soft budget 10 min per leg: recorded, overrun needs a reviewed note and remedy before stage close" | Architecture 6.3 "Acceptance project duration per OS ... Informational; no threshold" | HC-25, S-13, PF-13a/b, R-7. The duration is recorded per leg in every evidence record. An overrun is a **stage-close condition enforced by review**: a reviewed note and remedy are needed before `status: closed`. It is **not** a gate or test failure. |
| `mstest3-generator-blocker` (raised in H0 Stage 1.1 under R-2, answered 2026-12-08 UTC): `Smartpcr.BddSuite.Testing` 0.8.1 generates MSTest 4-only code that does not compile on MSTest 3.6.4, and no allowed fix (generator configuration, suite content, upstream 0.8.x) exists. How should H0 proceed? | "Allow a build-time rewrite of the two constructs in the MsTest csproj until upstream fixes it" | HC-3 and AD-2 "fix only through generator configuration, suite content or an upstream 0.8.x fix" | HC-3, R-2, AD-14, implementation plan Stage 1.1 step 4. Scope: the two literal constructs of F-15, in `OpaNet.Acceptance.MsTest.csproj` only; MSTest stays 3.6.4. Ends when an upstream 0.8.x emits MSTest 3-compatible code (R-2 removal trigger). |

---

## 12. Traceability: prompt -> source plan -> this spec

| Source plan element | Covered here | Delegated to |
| --- | --- | --- |
| 1.1 Problem, 1.2 Outcomes IO-1 to IO-6 | 1.3, 1.5, section 2 (S-1 to S-13) | |
| 1.3 Non-goals | 4.3, section 5 | |
| 2 Vocabulary | used as defined; `CaseContext` -> `AcceptanceCase` (section 7) | architecture 3.1 |
| 3 Decisions ID-1 to ID-10 | HC-2, HC-3, HC-7 to HC-12, HC-15 to HC-17, HC-20, section 7 | architecture 0.1 (AD-1 to AD-13) |
| 4 Deliverables HD-01 to HD-10, HD-12 | section 3 | implementation-plan.md (work units, PRs) |
| HD-11 | 4.2 (out) | later story |
| 5.1 Closing rule | 1.4, HC-18, HC-24, HC-26 | |
| 5.2 / 5.3 Stage order and checklists | 3.2 (scope per stage), HC-24 (`needs`) | implementation-plan.md |
| 6 AC-01 to AC-08 | section 2 | e2e-scenarios.md (scenarios), architecture 9.2 (proof strategy) |
| 7 Case ledger | 3.2 totals, 3.3 split remainders, 4.1, 4.2, section 7 (split row), section 11 | `tests/bdd/stages.yaml` (H0) |
| 8 Risks | section 8 (R-3, R-4, R-5, R-9 restate; others new) | |
