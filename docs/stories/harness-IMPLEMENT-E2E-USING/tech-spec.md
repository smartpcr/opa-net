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
**190 harness-owned ledger cases** active and passing. Product stages (`PG-*`) and H7 are not in this story.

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
the 190 cases that need no new product feature, one stage at a time, each stage closing only with the whole gate
green.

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
| S-4 | The **190 harness-owned ledger cases** (H1 29, H2 60, H3 37, H4 40, H5 15, H6 9) are tagged `active` and pass on their runner. 190 is the operator-pinned boundary (`story-scope`, architecture 7); this spec does not change it. The only permitted difference is a case moved out of a harness stage by a reviewed ledger change under HC-23 (source plan 8 row 2), recorded in `movedCases[]` of the evidence record. Adding cases to the boundary needs an operator amendment of `story-scope`. | PF-3b, PF-4.1a to PF-4.6b | IO-3, AC-04 |
| S-5 | 49 handlers are real (the 47 catalog actions other than `server.*`, `container.*`, `load.run`, plus the new `case.begin` and `case.end`), each listed in `OpaNetActions.Implemented` and each with driver/handler unit tests covering parameters, error results, capture shape against the catalog, and `case.end` cleanup. The 7 out-of-scope actions remain `NotImplementedException` stubs, and no active case reaches one. | PF-5a, PF-5b, PF-3a, PF-3b | IO-2, AC-03, ID-7 |
| S-6 | `AcceptanceGuardTests` pass: catalog = registrations = schema (56 actions); every active case has a closed stage; tag grammar holds; no suite-level `teardown`; no MSTest parallelization; lint clean (`suiterun lint --binding-check --binding csharp --strict`); pending counts per stage written to the test log. | PF-3a, PF-3b, PF-3c | IO-5, AC-06 |
| S-7 | Job `acceptance-process` (Release, both OSes) runs `TestCategory=active&TestCategory=ci-only` and passes for every active `ci-only` harness case; `WorkflowGuardTests` keeps the job, its filter and the pack list in sync. | PF-7a to PF-7e | IO-6, AC-07, AD-8 |
| S-8 | After the two moves (conformance runner to `OpaNet.Conformance.Core`, `DesignerHostFactory` to `OpaNet.TestFixtures`) every existing test still passes, and the preservation baselines under `testdata/harness-baselines/` hold **under the comparison rule of each file** (architecture 9.5): (1) outcome, behaviour-probe and API files compare raw bytes, except that the conformance API file may additionally contain exactly the lines declared in `conformance-api.additions.txt`; (2) the moved `DesignerHostFactory.cs` compares byte for byte with `designer-host-factory.premove.cs.txt` after replacing only the `namespace` line and normalising line endings; (3) each `moved-test-inventory.v1.txt` compares by **containment**: every baseline test must still be discovered, tests added later are logged and do not fail, and classes marked `[BaselineInfrastructure]` are excluded on both sides (`InfrastructureMarkerIsClosed` keeps that marker to the two baseline classes). | PF-8a to PF-8h | AC-02, architecture 9.5 |
| S-9 | `TestHygieneTests` exists and passes over every test project, including the three new acceptance projects. | PF-9a, PF-9b | ID-6, AD-9 |
| S-10 | The PR template and `CLAUDE.md` carry the product-stage switch-on rule (HD-10), and `tests/bdd/README.md` describes the running harness instead of "specified, not implemented". | PF-10 | HD-10, section 3 IS-H0-9 |
| S-11 | One evidence record per stage (seven), in the format of architecture 3.6, with the post-merge `main` run confirmed. | PF-11 | AC-08 |
| S-12 | The additive `CliApp.Run(string[] args, CliRunContext context)` overload is unit tested, and the existing three-argument overload keeps its behaviour by delegating to it (HC-19). | PF-12 | AD-10 |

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
| PF-3a | S-3, S-5, S-6 (rules): stage closure and `needs`, tag grammar, catalog = registrations = schema set logic, no active case reaching a stub, no `teardown`, no `ParallelizeAttribute` | `in-process` | Rule functions over in-memory documents; `OpaNetExtension.Actions`, `OpaNetActions.Implemented` and assembly attributes by reflection | C4a |
| PF-3b | S-3, S-4 (counts), S-5, S-6 (applied): the same rules over the committed catalog, `suite.schema.json`, suites and `stages.yaml`; `owes` equals tag-derived counts; pending counts logged | `service:repo-tree` | `AcceptanceGuardTests` and `LedgerTests` reading the checkout, read-only | C4b |
| PF-3c | S-6: runtime lint clean with binding check | `service:repo-tree` | `suiterun lint --binding-check --binding csharp --strict` invoked by `AcceptanceGuardTests` over the checked-out suites and schema | C4b |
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
| IS-H0-5 | Split of the 18 Cover/Merge cases that also exercise a scope-gated product (PG-25, PG-28, PG-29, PG-32): the gated part becomes a separate case tagged `out`; the coverage map and ledger are updated in the same PR. The in-scope remainder keeps its `stage-pg-NN` tag and stays `pending`, so the pinned 190 is unchanged (section 11). | ID-10 |
| IS-H0-6 | `tests/bdd/stages.yaml` (stage status, `needs`, `owes`) and `OpaNet.Acceptance.UnitTest` with `AcceptanceGuardTests`, `LedgerTests` and the shape-test pattern. | HD-03, AD-7 |
| IS-H0-7 | `HygieneScanner` in `OpaNet.TestFixtures` and `TestHygieneTests` in `tests/OpaNet.Syntax.Tests` (created, not confirmed; P-8). | AD-9 |
| IS-H0-8 | `scripts/verify-acceptance-run.ps1` with Pester tests in `scripts/tests/`; the gate's `dotnet test` step gains `--logger trx` and `OPANET_ACCEPTANCE_JOURNAL`, followed by the verification step. | architecture 2.13 |
| IS-H0-9 | Process text: PR-template checklist and `CLAUDE.md` rule for product stages (HD-10); `tests/bdd/README.md` status, the "vote is the last tag" sentence replaced by "exactly one vote tag" (AD-6), and the `stage`/`switch` tag rows added. | HD-10 |

### 3.2 H1 to H6: handlers, data and cases

| Stage | Handlers made real (drivers in `OpaNet.Acceptance.Drivers`) | Supporting work in scope | Cases switched on |
| --- | --- | --- | ---: |
| H1 | `fixture.workspace/writeFiles/copy/generate`, `fs.read/list/mutate`, `engine.build/eval/inspect/dispose`, `compile.check`, `syntax.parse/format`; `services` translated to injected seams | `TempDirFixture` optional root (`OPANET_E2E_FS_ROOT`) | 29 |
| H2 | `conformance.run` (categories, case ids, `source: compilecases/scheduler/authz`), `golden.compare` (`{ match, diff }`, never throws on mismatch) | `OpaNet.Conformance.Core` library (move, with preservation baselines); `regen-goldens.ps1` new kinds and `commands.json` entries; the missing goldens generated off-gate with `opa` 1.23.0 and committed (the PG-34 part the harness cases name); vendored `compilecases`/`scheduler` testdata | 60 |
| H3 | `cli.run`, `bundle.write/read/sign/applyDelta` (sign, delta and verification fail the step as "not supported by OpaNet yet (PG-21)"), `fixture.keys/certificates/jwt/patchJson` | Additive product overload `CliApp.Run(string[] args, CliRunContext context)` in `OpaNet.Rego.Cli`, unit tested in `tests/OpaNet.Cli.Tests` (AD-10) | 37 |
| H4 | `httpstub.start/requests/update`, `host.start/request/lsp/stop` (`testServer` and `process` modes), `telemetry.listen/collect`, `engine.evalMany`, `store.create/transact/contend` | `LoopbackHttpFixture`; `DesignerHostFactory` moved into `OpaNet.TestFixtures` (with preservation baselines and behaviour probe) | 40 |
| H5 | `tool.install/run/uninstall`, `cli.start/output/stop`, `fuzz.run`, `repo.check`, `bench.run` (report only) | `tests/OpaNet.Fuzz` seeded harness and `testdata/fuzz/` seeds (the PG-35 part the harness cases name); `CliRunContext.Cancellation`; CI job `acceptance-process` and its `WorkflowGuardTests` rules (HD-12) | 15 |
| H6 | none new | `testdata/integration/{k8s,authz,terraform,cicd,cloud}` fixtures named by the harness cases, using only builtins OpaNet registers (the PG-36 part the harness cases name) | 9 |
| **Total** | **47 catalog handlers + `case.*`** | | **190** |

Per-suite distribution of the 190 is source plan 7.1 (columns H1 to H6); `stages.yaml` mirrors it and the guard
keeps them equal. Product defects found while switching a case on are handled by HC-23.

---

## 4. Out of scope

### 4.1 Product stages (`PG-*`) and their 142 cases

Each `PG-*` deliverable keeps its own design, plan and PR; its PR switches on its own `stage-pg-NN` cases under the
closing rule (ID-9). This story only builds the rule and the machinery (HD-10, the guard). Largest waiting groups:
`opanet test` (PG-19, 21 cases), bundle signing and verification (PG-21, 13), caches and embedding options (PG-17,
12), CLI flag parity (PG-20, 12), `http.send` (PG-12, 11), JWT (PG-10, 10). Their cases stay `pending` with their
stage tag at story end; that is the expected state, not a gap.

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
| The product side of PG-34 / PG-35 / PG-36 beyond what the 190 harness cases name | Those deliverables are wider than the harness (for example the full golden set and fuzz targets for every parser surface). This story commits only the goldens, seeds and fixtures that its own cases load. |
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
| HC-3 | **MSTest stays 3.6.4** (operator-pinned `mstest-version`). No `VersionOverride`, no project-local or repo-wide upgrade. Suites may use `beforeEach`, `afterEach` and suite-level `setup`, never suite-level `teardown`. A generator incompatibility with 3.6.4 is solved by generator configuration, suite content or an upstream 0.8.x fix pinned under HC-2; if none works, H0 stops and the blocker returns to the operator. | AD-2 | `AcceptanceGuardTests` (no `teardown`); review |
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
| HC-23 | **Product-defect rule.** When a case fails because the product is wrong, not the handler: fix the product in the same stage only if the fix is confined to one product type, carries its own unit test in that product's test project, and changes no public API; otherwise move the case to the owning `PG-*` stage through a reviewed ledger change (tag and `stages.yaml owes` updated together, `movedCases[]` and `productDefects[]` in the evidence record). If cumulative moves out of H1 to H6 exceed **19 cases (10% of 190)**, the story stops and returns to the operator: at that volume the ledger, not the harness, is wrong. | source plan 8 row 2, made concrete | `LedgerTests` (`owes` equals tags); review |
| HC-24 | Each harness stage closes in its own PR, meets the closing rule (source plan 5.1) and flips `stages.yaml` to `closed` with `closedIn: pr-<number>`. A stage cannot close while a stage in its `needs` list is open (H1 needs H0; H2, H3, H4, H6 need H1; H5 needs H3). | ID-9; AD-7 | `AcceptanceGuardTests` |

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
| Section 7.2: the in-scope halves of the 18 split cases "move to the harness stages" | The operator-pinned boundary (`story-scope`, architecture 7) is 190 harness cases and was counted before the split | The split happens in H0; the in-scope remainders keep their `stage-pg-NN` tag and stay `pending`; the boundary stays 190 unless the operator amends `story-scope` (section 11) |

---

## 8. Identified risks

Likelihood (L) and impact (I) are High/Medium/Low. "Trigger" is the observable signal that the risk has fired.

| Id | Risk | L | I | Trigger | Mitigation | Owner |
| --- | --- | :-: | :-: | --- | --- | --- |
| R-1 | **Capacity.** 21 points for 49 handlers, two code moves with preservation baselines, three new projects, a ledger tool, a verification script, a CI job, goldens and fixtures. The scope is operator-pinned (`story-scope`) and is not narrowed by this spec. | H | H | H1 and H2 together take more than half the story's elapsed time | Stage PRs are independently mergeable and leave the gate green (section 9), so an unfinished stage is visible as `status: open` with its cases `pending`, never as a red gate. Drivers (AD-13) keep handler work mechanical. If the trend holds after H2, the stage owner reports remaining stages and pending counts to the operator; nothing is cut silently. | story lead |
| R-2 | MSTest 3.6.4 rejects or misreports generated code from `Smartpcr.BddSuite.Testing` 0.8.1. | M | H | H0 build fails, or a failed hook is attributed to the wrong test | HC-3 sequence: generator configuration, suite content, upstream 0.8.x fix; then operator escalation. No suite-level `teardown`, so the known MSTest 3 defect is designed out. | H0 owner |
| R-3 | `VSTestTestCaseFilter` in the project file is ignored by solution-level `dotnet test` on one OS; pending cases run and fail the gate. | M | H | H0 step "plain run shows 0 acceptance tests" fails on a leg | Verified on both OSes before any case activates; fallback committed `.runsettings` through `RunSettingsFilePath`; `verify-acceptance-run.ps1` catches any leak afterwards. | H0 owner |
| R-4 | A harness case fails because the product is wrong. | H | M | A switched-on case fails with a correct handler | HC-23: small fix in stage, or reviewed move to the `PG-*` stage; escalation past 19 moves. | stage owner |
| R-5 | The H2 goldens need `opa` 1.23.0, which the gate lacks; H2 waits on a person. | M | M | H2 PR without goldens for its owed cases | Off-gate by design (ID-8); the stage owner runs `regen-goldens.ps1` once, attaches the log to the evidence record; H3, H4 and H6 proceed in parallel. This is the one step that depends on a person rather than a contract; the contract is the version check inside the script plus `StaleGoldenTests`. | H2 owner |
| R-6 | The conformance or designer move silently changes behaviour while every existing test still passes. | L | H | Baseline replay differs | HC-20: baselines captured at the merged capture-tooling commit before the move; byte comparison; reviewer replays with `replay-baseline-capture.ps1`. | H2, H4 owners |
| R-7 | Gate duration grows past what developers tolerate: the acceptance assembly is non-parallel (HC-10) and at story end runs every expanded test of 190 cases on four legs. | M | M | The acceptance project duration per OS (TRX timing, architecture 6.3 SLI) rises stage over stage in the evidence records | Duration is **informational, with no threshold** (architecture 6.3); it is recorded in every evidence record and never blocks a stage. Parallelization is not the remedy (it breaks telemetry isolation, AD-12). If the trend becomes a problem, the story lead raises a policy change to architecture 6.3 with the operator; until such a change is approved, no stage-close condition depends on duration. | story lead |
| R-8 | Cross-OS divergence: path separators, temp roots, CRLF in captured stdout, file-lock timing in `fs.mutate` or `case.end` on Windows. | M | M | A case passes on one OS leg only | `testdata/** -text` (HC-13); drivers normalize only what a step's `normalize` lists; `case.end` retries deletes with bounded attempts on Windows; both OS legs are required by the closing rule. A case may not be tagged one-OS. | stage owners |
| R-9 | Process-tier flakiness in `acceptance-process` (tool install, child-process startup, port read-back). | M | M | Intermittent failure in the job | Poll on conditions (`Now listening on:`), never sleep; retries are not allowed to hide a failure: a flaky case returns to `pending` with a recorded reason (source plan 8). | H5 owner |
| R-10 | `Build-Schema.ps1` (external, from the Suite Authoring extension) is unavailable or at a different release when `case.*` is added. | L | M | Regenerated schema differs from what the 0.8.1 runtime expects | Use the extension at release 0.8.1 (`tests/bdd/README.md`); the guard compares catalog, registrations and schema, so a mismatched schema fails the gate rather than shipping. | H0 owner |
| R-11 | The ID-10 split renames or adds cases, shifting counts in `stages.yaml`, the coverage map and source plan 7.1. | M | L | `LedgerTests` fails after the split | Split, coverage-map update and ledger update in one PR; the new `out` cases carry no stage tag and the remainders keep their `stage-pg-NN` tag, so harness `owes` stay at 190 (section 11). | H0 owner |
| R-12 | Bundle steps that fail until PG-21 are mistaken for harness defects, or "fixed" by fabricating `{ ok: false }`. | L | M | A driver returns a synthetic result for sign, delta or verification | HC-17 and architecture 4.2: those steps fail with `not supported by OpaNet yet (PG-21)`; their cases stay at `stage-pg-21`. | H3 owner |
| R-13 | Process-wide `ActivityListener`/`MeterListener` pick up spans from another engine in the same case or from test infrastructure. | L | M | Telemetry case sees unexpected spans | TraceId filter per `AcceptanceCase` (HC-10); the listener is created and disposed per case. | H4 owner |

---

## 9. Rollback path

Every change in this story can be reverted without touching product behaviour, because the harness sits beside the
product and pending cases never run.

**Reopen cascade (applies to every row below).** Two guard rules constrain any recovery: an `active` case needs a
`closed` stage, and a `closed` stage cannot have an `open` stage in its `needs` (HC-24; architecture 3.2). So
reopening a stage S is never done alone. The recovery PR computes the **dependent closure** of S: every stage in
`stages.yaml` whose `needs` contains S directly or transitively. In that same PR it sets S and every **closed** stage
in the closure to `status: open` with `closedIn: null`, and returns every `active` case of those stages to
`pending`. The PR description lists the reopened stages and the cases returned to pending. Handlers and drivers may
stay; only stage status and switch tags change. The `needs` graph in this story is H0 -> H1 -> {H2, H3, H4, H6} and
H3 -> H5. Product stages add edges from source plan 7.2 (for example PG-19 needs H3). Reopening H3 therefore also
reopens H5 and any closed `PG-*` stage that needs H3 or H5.

| What is reverted | How | Effect |
| --- | --- | --- |
| A single case, product defect | Reviewed ledger move to the owning `PG-*` stage under HC-23 (tag and both `owes` updated together) | The case leaves the harness stage, so its stage stays closed and nothing cascades. This is the preferred path when HC-23 applies. |
| A single case, any other reason | Its switch tag back to `pending` via `opanet-acceptance ledger`; its stage and that stage's dependent closure reopened in the same PR (cascade above) | The case stops running; a closed stage never owes a pending case and no closed stage depends on an open one, so the guard stays green. |
| A stage (H1 to H6) | Reopen its dependent closure first (cascade above, own PR or first commit), then `git revert` the stage PR | Its cases return to `pending`, its handlers return to the previous state (stubs or the earlier driver), and `stages.yaml` returns to `open`. No later stage is left closed above an open prerequisite. |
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
| A-6 | Source plan section 7 counts are correct at `d67d0f7` (691 cases: 190 harness, 142 product, 72 Defer, 287 Out). | `LedgerTests` fails on first `ledger apply`; the counts are corrected in the H0 PR with the diff shown. |
| A-7 | Product APIs named by the drivers exist as listed in architecture 4.2 (`RegoEngineBuilder`, `PreparedQuery.EvaluateAsync`, `CompilerPipeline`, `Parser`, `AstLowerer`, `Formatter`, `BundleWriter`, `BundleReader`, `InMemoryStore` via `IStore`). | Parameter fails the step (HC-17); case stays in or moves to a product stage (HC-23). |

---

## 11. Open decisions

**None open.** Iteration 1 raised two questions. Both are answered by decisions already pinned upstream, so this spec
applies those pins and asks nothing new. Changing either one is an operator amendment of the named pin, not a
default this spec may assume.

| Former question | Answered by | Applied rule |
| --- | --- | --- |
| `split-case-ownership`: does the story owe the in-scope halves of the 18 scope-gated cases split in H0 (PG-25: DAT-017, OBS-019, POL-001, POL-002, POL-004 to POL-007, POL-010 to POL-012; PG-28: SDK-014; PG-29: BND-010, BND-026, DEP-016, SEC-015; PG-32: CMP-024, WASM-013)? | Operator pin `story-scope` (architecture 7, alignment note 13): 190 harness ledger cases; no doc changes the boundary | The split is done in H0 (IS-H0-5). Gated parts become `out` cases with no stage tag. Remainders keep their `stage-pg-NN` tag and stay `pending`. S-4 stays at 190. |
| `gate-time-budget`: what run-time ceiling applies to the acceptance project per gate leg? | Architecture 6.3: "Acceptance project duration per OS ... Informational; no threshold" | Duration is recorded in every evidence record and never blocks a stage (R-7). A ceiling would be a policy change to architecture 6.3 approved by the operator. |

---

## 12. Traceability: prompt -> source plan -> this spec

| Source plan element | Covered here | Delegated to |
| --- | --- | --- |
| 1.1 Problem, 1.2 Outcomes IO-1 to IO-6 | 1.3, 1.5, section 2 (S-1 to S-11) | |
| 1.3 Non-goals | 4.3, section 5 | |
| 2 Vocabulary | used as defined; `CaseContext` -> `AcceptanceCase` (section 7) | architecture 3.1 |
| 3 Decisions ID-1 to ID-10 | HC-2, HC-3, HC-7 to HC-12, HC-15 to HC-17, HC-20, section 7 | architecture 0.1 (AD-1 to AD-13) |
| 4 Deliverables HD-01 to HD-10, HD-12 | section 3 | implementation-plan.md (work units, PRs) |
| HD-11 | 4.2 (out) | later story |
| 5.1 Closing rule | 1.4, HC-18, HC-24 | |
| 5.2 / 5.3 Stage order and checklists | 3.2 (scope per stage), HC-24 (`needs`) | implementation-plan.md |
| 6 AC-01 to AC-08 | section 2 | e2e-scenarios.md (scenarios), architecture 9.2 (proof strategy) |
| 7 Case ledger | 3.2 totals, 4.1, 4.2, section 7 (split row), section 11 | `tests/bdd/stages.yaml` (H0) |
| 8 Risks | section 8 (R-3, R-4, R-5, R-9 restate; others new) | |
