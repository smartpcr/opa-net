# Implementation plan: making the YAML acceptance suites run

This plan takes OpaNet's 30 YAML acceptance suites in [tests/bdd](../../tests/bdd/README.md) from *specified*
(every step lint-clean, every C# action a stub that throws `NotImplementedException`) to *running and passing*. It
covers the C# action handlers, the test fixtures and goldens the suites need, the test host that runs the suites
under `dotnet test`, the CI wiring, and the rule by which each case is switched on. The product features the cases
exercise (builtins, `opanet test`, bundle signing and so on) are planned in
[feature-parity.md](../parity/feature-parity.md) (deliverables `PG-*`); this plan says when their cases switch on.

| | |
| --- | --- |
| Document status | **Harness stages H0 to H6 closed** (`stages.yaml` on `main` `b9058f1`: H0 `pr-103`, H1 `pr-118`, H2 `pr-183`, H3 `pr-175`, H4 `pr-206`, H5 `pr-211`, H6 `pr-214`; Stage 8.2's merge `eeceee9` (#221) corrected H2 and H5, and its `build.yml` push run 49263806213 is the story main confirmation, all eight gate legs and both `acceptance-process` legs `success`). The 183 owed harness cases (H1 30, H2 54, H3 36, H4 42, H5 13, H6 8; the frozen H0 baseline of 205 less 22 HC-23 moves, table 7.1) are `active`. 148 cases are `pending` in product stages: PG-04 4, PG-05 4, PG-06 6, PG-07 4, PG-08 4, PG-09 3, PG-10 10, PG-11 4, PG-12 11, PG-13 3, PG-14 7, PG-17 15, PG-18 14, PG-19 21, PG-20 14, PG-21 17, PG-22 1, PG-37 3, PG-40 3 (PG-25, PG-28, PG-29 and PG-32 owe none). The 72 Defer cases wait for H7, which is still open, and the 305 Out cases stay `pending` with no stage. |
| Audience | Engineers implementing the binding or a product deliverable, reviewers closing a stage, CI owners |
| Scope | The 331 cases recommended **Cover** or **Merge** by the [coverage vote](../parity/upstream-e2e-scenarios.md#3-coverage-vote) (332 before WASM-013 went back to the vote under ID-10). The 72 **Defer** cases join after a later vote (stage H7). The 305 **Out** cases are never switched on by this plan. |
| Closing rule | **No stage closes unless every test in the repository passes**: the whole gate, every switched-on case, and every check this plan adds. A case that cannot pass is not switched on; it never counts as passed (section 6). |

**Contents:** [1. Goal (A)](#1-what-we-want-to-achieve-a) · [2. Vocabulary](#2-vocabulary) ·
[3. Decisions](#3-design-decisions) · [4. Deliverables (B)](#4-deliverables-b) · [5. Stages](#5-stages) ·
[6. Proof (C)](#6-how-we-prove-completion-c) · [7. Case ledger](#7-case-ledger) · [8. Risks](#8-risks)

---

## 1. What we want to achieve (A)

### 1.1 The problem

The suites describe 708 cases in the format of the Suite Authoring extension, and they lint clean against the
54-action catalog. None of them can run: every handler in `tests/bdd/bindings/dotnet/OpaNet.Acceptance` is a stub,
there is no test host that turns suites into tests, some fixtures and goldens the cases name do not exist, and many
cases exercise product features that are not built yet. Switching everything on at once would turn the gate red for
months; switching nothing on proves nothing.

### 1.2 Outcomes

| Id | Observable outcome | Delivered by | Proven by |
| --- | --- | --- | --- |
| <a id="io-1"></a>IO-1 | `dotnet test OpaNet.sln` runs every switched-on case as an MSTest test, alongside the existing gate, and the gate is green. | HD-01, HD-02 | AC-01, AC-02 |
| <a id="io-2"></a>IO-2 | Every action used by a Cover or Merge case has a real handler with its own unit tests; actions used only by Out cases stay stubs. | HD-04 to HD-08 | AC-03 |
| <a id="io-3"></a>IO-3 | All 205 Cover/Merge cases that need no new product feature are switched on and pass, in stages H1 to H6. | HD-04 to HD-09 | AC-04 |
| <a id="io-4"></a>IO-4 | Each of the 126 Cover/Merge cases that waits for a product deliverable is switched on by that deliverable's stage, which cannot close until those cases pass. | HD-10 | AC-05 |
| <a id="io-5"></a>IO-5 | Catalog, registrations, schema, suites, tags and the ledger cannot drift apart: a guard test fails the gate when they do. | HD-03 | AC-06 |
| <a id="io-6"></a>IO-6 | Process-tier cases (the packed `opanet` tool) run in a named CI job and pass there. | HD-08, HD-12 | AC-07 |

### 1.3 Non-goals

- Building product features. Each `PG-*` deliverable keeps its own design and plan; this plan only defines how its
  cases switch on (HD-10).
- Switching on **Out** cases (OPA server, plugins, Wasm, disk store, performance runs): they need a scope decision
  first (PD-3, PD-4, NG-8). Their actions (`server.*`, `container.*`, `load.run`) stay stubs.
- Performance thresholds. `bench.run` and `load.run` report numbers; no case fails on timing (NG-8).
- A lab. Every tier runs on a CI runner or a developer machine (no `lab-*` environment exists for OpaNet).

---

## 2. Vocabulary

| Term | Meaning, and why it matters |
| --- | --- |
| **Case** | One test in a suite (one catalog id). It passes or fails as a whole. |
| **Action / handler** | A step names an action (`engine.build`); the C# **handler** registered for it in `OpaNetExtension` does the work. Today every handler throws `NotImplementedException`. |
| **Switched on (`active`)** | A case tagged `active` is generated as a test that `dotnet test` runs. A case tagged `pending` is generated but filtered out, so it is neither run nor reported as skipped. Switching a case on is a one-word change in its tags, made in the same pull request that makes it pass. |
| **Stage tag** | Every Cover/Merge case carries the stage that switches it on: `stage-h1` to `stage-h6` (this plan) or `stage-pg-NN` (a product deliverable). It tells a reviewer which stage owes the case. |
| **Suite tags** | Every suite carries `opanet`, `ts_NN` (its catalog category, as upstream tags its features), a group (`rego`, `management`, `api`, `embedding`, `tooling`, `nonfunctional`, `lifecycle`, `integration`, `quality`) and an area (`language`, `security`, ...), derived from the catalog's category definitions. Cases inherit them, so `--tags nonfunctional` or `TestCategory=security` selects a whole group. |
| **Harness stage** | A stage of this plan (H0 to H7): test code, fixtures, goldens and CI only. |
| **Product stage** | A stage of a `PG-*` deliverable: product code. It inherits the closing rule and switches on its own cases. |
| **Ledger** | The list of which cases each stage owes ([section 7](#7-case-ledger)), mirrored in the stage tags. |
| **Gate** | `dotnet test OpaNet.sln` plus `npm ci && npm test` in `web/designer`, on `ubuntu-latest` and `windows-latest`, Debug and Release (`build.yml` job `build-and-test`). |

---

## 3. Design decisions

| Id | Decision | Why | Tradeoff / constraint | Supports | Verified by |
| --- | --- | --- | --- | --- | --- |
| <a id="id-1"></a>ID-1 | **Run the suites as generated MSTest tests** in a new project `OpaNet.Acceptance.MsTest`, using `Smartpcr.BddSuite.Testing`, which generates one `[TestClass]` per suite and one `[TestMethod]` per case at build time from `bddsuite.tests.yaml` (the Update Service's pattern). | The gate already is `dotnet test OpaNet.sln`; generated tests join it with no new runner, and test explorer, filters and TRX work. | Both bdd-suite packages must be the same release. The local cache has `Smartpcr.BddSuite` 0.8.1 but `.Testing` only up to 0.8.0, so H0 restores 0.8.1 from nuget.org (or pins both to 0.8.0). | IO-1 | AC-01 |
| <a id="id-2"></a>ID-2 | **Switch cases on by tag.** Every case gets `pending`; a stage changes it to `active` when the case passes. The test project sets `VSTestTestCaseFilter` to `TestCategory=active&TestCategory=gate`, so a plain `dotnet test OpaNet.sln` runs only active gate cases. | The closing rule needs a gate where every test that runs passes. The generator cannot filter cases (only files), and skipped tests are not allowed on the gate (E2E-P9-01), so pending cases must be filtered out, not skipped. | A filtered case is invisible in the run; the ledger test (HD-03) makes the pending count visible instead. A `--filter` on the command line overrides the project filter (global property), which the CI jobs use deliberately. H0 verifies that the property is honoured on both OSes; fallback: a committed `.runsettings` with the same filter. | IO-1, IO-3 | AC-01, AC-06 |
| <a id="id-3"></a>ID-3 | **No guarded suites.** `bddsuite.tests.yaml` lists every action family in `offlineActions`. Where a case may run is decided by its gating tag (`gate`, `ci-only`, `off-gate`) and the filter, not by the generator's guard. | A guard applies to a whole suite: one process-tier case would make every case of its suite skip on the gate. | Process-tier actions (`tool.*`) must fail fast and clearly when the packed tool is absent, instead of relying on the guard. | IO-1, IO-6 | AC-01, AC-07 |
| <a id="id-4"></a>ID-4 | **Per-case context with explicit begin and end.** Add actions `case.begin` and `case.end`; every suite calls them in `beforeEach` and `afterEach`. `case.begin` creates a `CaseContext` keyed by `StepRef.Case` (workspace, engines, stubs, hosts, listeners, background CLI runs); `case.end` disposes it in reverse order and fails the case if anything is left running. | The runtime has no case-end hook for extensions (its observer only reports). Without an explicit end, engines, hosts and sockets leak across cases. | Thirty suites gain two hook steps. `afterEach` runs even after a failure, so cleanup still happens. | IO-2 | AC-03 |
| <a id="id-5"></a>ID-5 | **Handlers reuse the existing test infrastructure**, moved into libraries the binding can reference: `TempDirFixture`, `EmbeddedCorpus`, `GoldenSidecar`, `SnapshotAssert` (already in `OpaNet.TestFixtures`); the conformance runner (`ConformanceCorpus`, `FacadeConformanceTarget`, `CaseBuiltins`) moves from the `OpaNet.Conformance` test project into a library `OpaNet.Conformance.Core`; `DesignerHostFactory` moves into `OpaNet.TestFixtures`; a new `LoopbackHttpFixture` (Kestrel on `127.0.0.1:0`) joins it. | One implementation of "run a corpus case" or "start the designer host" for unit tests, story scenarios and suites; a test project cannot be referenced cleanly by another. | A refactor of existing test code, which must keep the existing gate green in the same stage. | IO-2 | AC-02, AC-03 |
| <a id="id-6"></a>ID-6 | **Deterministic by construction.** Handlers translate `services` (`clock`, `seed`, `dns`, `http`, `printSink`, `timeProvider`) into OpaNet's injected seams (`IClock`, `IRandom`, `IDnsResolver`, `HttpMessageHandler`, `IPrintSink`, `FakeTimeProvider`). No handler reads the real clock, DNS or random source, or binds a non-loopback address. | C-43 and the gate's hermetic rule (G10). `TestHygieneTests` already scans test projects for violations and will scan the new ones. | Some handlers need a fake for behavior the product only reaches through a real resource. | IO-2 | AC-02, AC-03 |
| <a id="id-7"></a>ID-7 | **A handler returns exactly the catalog's capture shape.** Each handler builds its result as an `OrderedMap` with the keys its catalog entry declares; an extra key is allowed only where the shape is open. | Suites assert on those paths; a key a handler forgets fails a case far from the cause. | None beyond discipline; HD-03 checks it per handler with a unit test. | IO-2, IO-5 | AC-03, AC-06 |
| <a id="id-8"></a>ID-8 | **Goldens come only from the real `opa` 1.23.0**, generated off-gate by extending `scripts/regen-goldens.ps1` (new kinds and `testdata/opa-1.23.0/cli/commands.json` entries) and reviewed like code; never hand-written (architecture.md 9.3). | Cases compare OpaNet's output with OPA's byte for byte; a hand-written golden would encode a guess. | A case that needs a missing golden cannot switch on until the golden is committed. | IO-3 | AC-04 |
| <a id="id-9"></a>ID-9 | **A product stage owns its cases.** The pull request that completes a `PG-*` deliverable switches on the cases tagged `stage-pg-NN` and cannot merge until they pass; if one cannot pass, the deliverable is not done. | Keeps "done" honest for product work and stops cases rotting as pending. | Product stages now carry acceptance work; their estimates must include it. | IO-4 | AC-05 |
| <a id="id-10"></a>ID-10 | **Cover cases that call excluded features are split, not switched on as they are.** 18 Cover cases also exercise a scope-gated product (OPA server PG-25, plugins PG-28/PG-29, Wasm PG-32). H0 moves each gated part into a separate case tagged `out` and keeps the in-scope part as the Cover case; where nothing in scope remains, the case goes back to the vote. | Such a case can never pass while the area is excluded, so it would block its stage forever. | Splits change case names; the coverage map and ledger are updated in the same PR. | IO-3, IO-4 | AC-06 |

---

## 4. Deliverables (B)

Priority: **P1** is needed by every later stage or switches on cases that prove existing behavior; **P2** switches
on further cases; **P3** is last or optional. Priority orders the work and never weakens a stage's closing rule.

| Id | Result (plain English) | Implementation | Files / components | Depends on | Priority | Done when |
| --- | --- | --- | --- | --- | --- | --- |
| <a id="hd-01"></a>HD-01 | The suites run under `dotnet test`. | New `tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest` (`IsTestProject`, `net10.0`, `Smartpcr.BddSuite.Testing`), its `bddsuite.tests.yaml` (`suites: ../../../suites/*.yml`, `schemaRoot: ../../../schema`, `extensions: [OpaNet.Acceptance.OpaNetExtension]`, `offlineActions` = every family), `VSTestTestCaseFilter` (ID-2), added to `OpaNet.sln`. | `OpaNet.Acceptance.MsTest`, `Directory.Packages.props` | – | P1 | AC-01 |
| <a id="hd-02"></a>HD-02 | Every case can be switched on one at a time. | A script tags every case `pending` and every Cover/Merge case with its stage tag from [section 7](#7-case-ledger); `case.begin`/`case.end` hooks added to every suite (ID-4); the 18 mixed cases split (ID-10). | `tests/bdd/suites/*.yml`, catalog | HD-01 | P1 | AC-01, AC-06 |
| <a id="hd-03"></a>HD-03 | Drift between catalog, code, suites and ledger fails the gate. | `OpaNet.Acceptance.UnitTest` with `AcceptanceGuardTests`: catalog actions = registered actions = schema actions; every action used by an `active` case is implemented (listed in `OpaNetActions.Implemented`, never a stub); every `active` case has a stage tag of a closed stage; tags are well-formed (one coverage, one vote, one gating); lint (with binding check) is clean; the pending count per stage is printed to the test log. Plus one shape test per implemented handler (ID-7). | `OpaNet.Acceptance.UnitTest` | HD-01 | P1 | AC-06 |
| <a id="hd-04"></a>HD-04 | Engine, compiler, syntax, fixture and file actions work. | Handlers for `case.*`, `fixture.workspace/writeFiles/copy/generate`, `fs.*`, `engine.build/eval/inspect/dispose`, `compile.check`, `syntax.parse/format` over `RegoEngineBuilder`, `CompilerPipeline`, `Parser`/`AstLowerer`/`Formatter`, with `services` mapped to injected seams (ID-6). | `OpaNet.Acceptance` (`OpaNetActions.Engine.cs` and siblings), `OpaNet.TestFixtures` | HD-02 | P1 | Stage H1 exit |
| <a id="hd-05"></a>HD-05 | Corpus runs and golden comparisons work; the goldens the suites name exist. | Move the conformance runner to `OpaNet.Conformance.Core` (ID-5); `conformance.run` (categories, case ids, `source: compilecases/scheduler/authz`), `golden.compare` over `GoldenSidecar`/`SnapshotAssert`; extend `regen-goldens.ps1` and commit the missing goldens (`cli/parse-errors`, `cli/compile-errors`, new eval and CLI goldens: PG-34); vendor `compilecases` and `scheduler` testdata (PG-01). | `OpaNet.Conformance.Core`, `scripts/regen-goldens.ps1`, `testdata/opa-1.23.0` | HD-04 | P1 | Stage H2 exit |
| <a id="hd-06"></a>HD-06 | CLI, bundle and key actions work. | `cli.run` over `CliApp.Run(args, IConsole, IFileSystemView)` with injected environment and `services`; `bundle.write/read/sign/applyDelta` over `OpaNet.Bundles` (sign and delta return "not supported" results until PG-21); `fixture.keys/certificates/jwt/patchJson` with `System.Security.Cryptography` and `System.Text.Json`. | `OpaNet.Acceptance` | HD-04 | P1 | Stage H3 exit |
| <a id="hd-07"></a>HD-07 | Network, designer host, telemetry, concurrency and store actions work. | `LoopbackHttpFixture` and `httpstub.*`; `host.*` over `DesignerHostFactory` (TestServer) and a published host process; `host.lsp` over `ConnectLspAsync`; `telemetry.*` with `ActivityListener`/`MeterListener` and an in-test OTLP receiver; `engine.evalMany`; `store.create/transact/contend` over `InMemoryStore`. | `OpaNet.Acceptance`, `OpaNet.TestFixtures` | HD-04 | P2 | Stage H4 exit |
| <a id="hd-08"></a>HD-08 | Packed tool, background CLI, fuzz and repository-check actions work. | `tool.install/run/uninstall` over `./packages` with the offline NuGet config (E2E-P9-10 procedure); `cli.start/output/stop` over a background `CliApp` run with cancellation; `fuzz.run` over a seeded harness in `tests/OpaNet.Fuzz` with committed seeds (PG-35); `repo.check` over existing guards (`TestHygieneTests` logic, `WorkflowGuardTests`, parity map PG-01) and new checks; `bench.run` over `tests/OpaNet.Benchmarks` (report only). | `OpaNet.Acceptance`, `tests/OpaNet.Fuzz`, `testdata/fuzz` | HD-06 | P2 | Stage H5 exit |
| <a id="hd-09"></a>HD-09 | The integration fixtures exist. | `testdata/integration/{k8s,authz,terraform,cicd,cloud}`: policies, data and inputs the Kubernetes and application-authorization cases name, using only builtins OpaNet registers (PG-36). | `testdata/integration` | HD-04 | P3 | Stage H6 exit |
| <a id="hd-10"></a>HD-10 | Product deliverables switch on their own cases. | A checklist in the PR template and `CLAUDE.md`: a PR that completes `PG-NN` changes `pending` to `active` on every `stage-pg-NN` case, implements any stub those cases still reach, and merges only with the gate green. HD-03 rejects an `active` case whose stage is not closed. | `.github/PULL_REQUEST_TEMPLATE.md`, `CLAUDE.md`, ledger | HD-03 | P1 | AC-05 |
| <a id="hd-11"></a>HD-11 | Deferred cases are handled once the vote closes. | After the coverage vote, re-tag each Defer case Cover (it gets a stage), Out, or leave it Defer; repeat this plan's stage assignment for the new Cover cases. | suites, ledger | vote closed | P3 | Stage H7 exit |
| <a id="hd-12"></a>HD-12 | Process-tier cases run in CI. | `build.yml` job `acceptance-process` (Release, `ubuntu-latest` and `windows-latest`): pack, run `dotnet test` on `OpaNet.Acceptance.MsTest` with `--filter "TestCategory=active&TestCategory=ci-only&TestCategory=process"`, upload TRX, `results.xml` and the tool's logs. It is required for merging any PR that switches on a process case. | `.github/workflows/build.yml`, `WorkflowGuardTests` | HD-08 | P2 | AC-07 |

---

## 5. Stages

### 5.1 The closing rule (applies to every stage, harness and product)

A stage closes only when, on the stage's final commit:

1. **The whole gate passes**: `dotnet test OpaNet.sln -c Release` on `ubuntu-latest` and `windows-latest` with 0
   failed tests, and no skipped or inconclusive test except the conformance rows classified by `exclusions.json`
   or `unsupported_builtin` (E2E-P9-01); `npm ci && npm test` in `web/designer` passes.
2. **Every case the stage owes is `active` and passes** on the gate, or in `acceptance-process` for process-tier
   cases (AC-07). A case the stage owes that cannot pass keeps the stage open; it is never switched on failing,
   skipped or with weakened assertions. Moving it to another stage is a ledger change reviewed like a scope change.
3. **Lint is clean**: `suiterun lint --binding-check --binding csharp --strict` and the extension's bundled lint.
4. **`AcceptanceGuardTests` pass** (HD-03), including "no active case reaches a stub".
5. **Every handler the stage implemented has unit tests**, which pass as part of step 1.
6. **The evidence record is written** (AC-08).

### 5.2 Order and dependencies

```
H0 test host, tags, guards
 └─ H1 engine, compiler, syntax, fixtures ─┬─ H2 corpus and goldens
                                           ├─ H3 CLI, bundles, keys ── H5 packed tool, background CLI, fuzz, repo checks
                                           ├─ H4 network, host, telemetry, concurrency, store
                                           └─ H6 integration fixtures
 Product stages (PG-NN) switch on their cases once the harness stages they need have closed (section 7.2)
 H7 deferred cases, after the coverage vote
```

H2, H3, H4 and H6 can run in parallel after H1; H5 needs H3. A product stage's cases also need every harness stage
listed for them in [section 7.2](#72-cases-owned-by-product-stages); a product stage that finishes before those
harness stages stays open until they close.

### 5.3 Stage checklists

Each stage lists at most 20 steps. Counts are the cases the stage switches on (section 7.1).

| Stage | Result | Entry | Steps | Exit evidence |
| --- | --- | --- | --- | --- |
| **H0** (P1) | Suites run under `dotnet test`; every case is tagged; drift fails the gate. 0 cases switched on. | – | 1. Restore `Smartpcr.BddSuite.Testing` at the runtime's release (ID-1). 2. Create `OpaNet.Acceptance.MsTest` and `bddsuite.tests.yaml`. 3. Add it to `OpaNet.sln`. 4. Set `VSTestTestCaseFilter`; verify it on Windows and Linux, else use `.runsettings` (ID-2). 5. Prove a plain `dotnet test OpaNet.sln` runs 0 acceptance tests and reports 0 skipped. 6. Script the tags: `pending` on every case, stage tags on Cover/Merge cases (section 7). 7. Add `case.begin`/`case.end` to the catalog and every suite's hooks (ID-4); regenerate schema and stubs. 8. Implement `case.begin`/`case.end` and `CaseContext`. 9. Split the 18 mixed cases (ID-10); update the coverage map. 10. Create `OpaNet.Acceptance.UnitTest` with `AcceptanceGuardTests` (HD-03). 11. Add the `OpaNetActions.Implemented` list (empty but for `case.*`). 12. Add the PR-template checklist and `CLAUDE.md` rule (HD-10). 13. Confirm `TestHygieneTests` scans the new projects. 14. Run the closing rule. | Closing rule; `dotnet test` log shows the acceptance project with 0 tests run and the guard tests passing |
| **H1** (P1) | Engine, compiler, syntax, fixture and file actions; 33 cases on. | H0 | 1. `fixture.workspace` over `TempDirFixture`. 2. `fixture.writeFiles`, `fixture.copy` (incl. `corpus:` sources via `EmbeddedCorpus`). 3. `fixture.generate` (seeded). 4. `fs.read/list/mutate`. 5. `services` translation (ID-6). 6. `engine.build` (modules, data, bundles, versions, capabilities, plug-in packages, options). 7. `engine.eval` (results, errors, trace, metrics, print, cancellation, `traceCounts`). 8. `engine.inspect`, `engine.dispose`. 9. `compile.check`. 10. `syntax.parse`, `syntax.format`. 11. Shape unit test per handler (ID-7). 12. Switch on the 33 `stage-h1` cases one suite at a time. 13. Fix every failure in the binding, or prove it a product defect and record it. 14. Run the closing rule. | Closing rule; 33 active cases pass |
| **H2** (P1) | Corpus and golden actions; missing goldens committed; 58 cases on. | H1 | 1. Move the conformance runner into `OpaNet.Conformance.Core`; keep `OpaNet.Conformance` green. 2. `conformance.run` for categories and case ids. 3. `source: compilecases`, `scheduler`, `authz` (vendor the testdata, PG-01). 4. `golden.compare` with normalizers. 5. Extend `regen-goldens.ps1` kinds. 6. Add `commands.json` entries for the new CLI goldens. 7. Generate goldens off-gate with `opa` 1.23.0. 8. Review and commit goldens. 9. Confirm `StaleGoldenTests` covers the new goldens. 10. Shape unit tests. 11. Switch on the 58 `stage-h2` cases. 12. Run the closing rule. | Closing rule; 58 active cases pass; golden regeneration log attached |
| **H3** (P1) | CLI, bundle and key actions; 43 cases on. | H1 | 1. `cli.run` over `CliApp` with injected `IConsole`/`IFileSystemView`. 2. `cli.run` `env`, `services`, `customBuiltins`. 3. `bundle.write` incl. `rawEntries`. 4. `bundle.read` incl. verification parameters (returns "not supported" until PG-21). 5. `bundle.sign`, `bundle.applyDelta` (same). 6. `fixture.keys`. 7. `fixture.certificates`. 8. `fixture.jwt`, `fixture.patchJson`. 9. Shape unit tests. 10. Switch on the 43 `stage-h3` cases. 11. Run the closing rule. | Closing rule; 43 active cases pass |
| **H4** (P2) | Network, host, telemetry, concurrency and store actions; 47 cases on. | H1 | 1. `LoopbackHttpFixture` in `OpaNet.TestFixtures` (allow-listed by `TestHygieneTests`). 2. `httpstub.start/requests/update` (routes, delays, faults, TLS). 3. Move `DesignerHostFactory` into `OpaNet.TestFixtures`. 4. `host.start/stop` (TestServer). 5. `host.request`. 6. `host.lsp`. 7. `host.start mode: process` (published host on `127.0.0.1:0`). 8. `telemetry.listen/collect` incl. OTLP receiver. 9. `engine.evalMany` (swap, cancellation, expectations). 10. `store.create/transact/contend`. 11. Shape unit tests. 12. Switch on the 47 `stage-h4` cases. 13. Run the closing rule. | Closing rule; 47 active cases pass |
| **H5** (P2) | Packed tool, background CLI, fuzz and repository checks; 14 cases on; `acceptance-process` job. | H3 | 1. `tool.install/run/uninstall` with the offline config. 2. Clear failure when `./packages` is absent (ID-3). 3. `cli.start/output/stop`. 4. `tests/OpaNet.Fuzz` harness with seeds and regression inputs (PG-35). 5. `fuzz.run` incl. `replay`. 6. `repo.check` checks. 7. `bench.run` (report only). 8. `acceptance-process` job in `build.yml` (HD-12); update `WorkflowGuardTests`. 9. Shape unit tests. 10. Switch on the 14 `stage-h5` cases. 11. Run the closing rule, including the `acceptance-process` job. | Closing rule; 14 active cases pass; `acceptance-process` run URL |
| **H6** (P3) | Integration fixtures; 10 cases on. | H1 | 1. Kubernetes AdmissionReview fixtures and policies. 2. Application-authorization policies, data and inputs. 3. Terraform, CI/CD and cloud fixtures named by the cases. 4. Check every fixture uses only registered builtins. 5. Switch on the 10 `stage-h6` cases. 6. Run the closing rule. | Closing rule; 10 active cases pass |
| **PG-NN** (product) | The deliverable's cases on (section 7.2). | The product work, and the harness stages listed for its cases | 1. Implement the product change. 2. Implement any stub its cases still reach. 3. Switch on its `stage-pg-NN` cases. 4. Run the closing rule. | Closing rule; its cases pass |
| **H7** (P3) | Deferred cases re-voted and placed. | Coverage vote closed | 1. Apply the vote to the 72 Defer cases. 2. Assign stages to new Cover cases. 3. Run the closing rule. | Closing rule; ledger updated |

---

## 6. How we prove completion (C)

| Id | Acceptance check | Proves | Where it runs |
| --- | --- | --- | --- |
| <a id="ac-01"></a>AC-01 | `OpaNet.Acceptance.MsTest` builds, generates one test per case, and a plain `dotnet test OpaNet.sln` runs exactly the `active`+`gate` cases, with 0 skipped. | HD-01, HD-02, ID-2, ID-3 | Gate |
| <a id="ac-02"></a>AC-02 | The existing gate stays green through every refactor (conformance runner move, `DesignerHostFactory` move, new fixtures). | ID-5, ID-6 | Gate |
| <a id="ac-03"></a>AC-03 | Each implemented handler has unit tests: its parameters, its error results, its capture shape (ID-7), and its cleanup through `case.end` (ID-4). | HD-04 to HD-08 | Gate (`OpaNet.Acceptance.UnitTest`) |
| <a id="ac-04"></a>AC-04 | Every case a harness stage owes is `active` and passes. | IO-3 | Gate; `acceptance-process` for process cases |
| <a id="ac-05"></a>AC-05 | Every case a product stage owes is `active` and passes before the deliverable is marked done. | IO-4, ID-9 | Gate |
| <a id="ac-06"></a>AC-06 | `AcceptanceGuardTests`: catalog = registrations = schema; no active case reaches a stub; every active case's stage is closed; tags well-formed; lint clean; pending counts logged. | IO-5 | Gate |
| <a id="ac-07"></a>AC-07 | `acceptance-process` passes for every active process-tier case, on both operating systems. | IO-6 | CI job `acceptance-process` |
| <a id="ac-08"></a>AC-08 | Evidence record per stage: commit SHA and nbgv version, gate run URL(s), the list of cases switched on with their results, pending counts per stage, any case moved between stages and why, and golden regeneration logs. Kept in the stage's PR description. | All | Review |

**Statuses stay separate.** A case is *specified* (lint clean), *implemented* (its handlers exist), *active* (switched
on) and *passing*; only an active, passing case counts as proof. A pending case is open, never a pass. A stage that
is "built" but fails the closing rule is not "done".

**Scope of the guarantee.** A passing case proves its assertions for the tested build, on `ubuntu-latest` and
`windows-latest`, against opa 1.23.0 behavior captured in goldens and the vendored corpus. It proves nothing about
cases still pending, deferred or out.

---

## 7. Case ledger

How each of the 708 cases is owed. A case belongs to the latest stage it needs: the harness stage of its
most-advanced action, or, if it exercises a product feature not built yet, that product deliverable's stage. Cases
whose coverage is *existing* (the behavior is proven today) need no product stage.

### 7.1 Cases per suite and stage

| Suite | H1 | H2 | H3 | H4 | H5 | H6 | Product stages | Defer | Out | Total |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| [01-rego-language](../../tests/bdd/suites/01-rego-language.yml) | 1 | 30 | 2 | 0 | 1 | 0 | 6 | 0 | 0 | 40 |
| [02-parser](../../tests/bdd/suites/02-parser.yml) | 2 | 4 | 3 | 1 | 0 | 0 | 3 | 1 | 0 | 14 |
| [03-compiler](../../tests/bdd/suites/03-compiler.yml) | 3 | 2 | 4 | 0 | 0 | 0 | 8 | 0 | 8 | 25 |
| [04-built-in-functions](../../tests/bdd/suites/04-built-in-functions.yml) | 2 | 12 | 0 | 0 | 0 | 0 | 29 | 0 | 0 | 43 |
| [05-policy-evaluation-engine](../../tests/bdd/suites/05-policy-evaluation-engine.yml) | 5 | 5 | 2 | 5 | 0 | 0 | 12 | 0 | 1 | 30 |
| [06-policy-management](../../tests/bdd/suites/06-policy-management.yml) | 5 | 1 | 0 | 6 | 0 | 0 | 0 | 0 | 12 | 24 |
| [07-data-management](../../tests/bdd/suites/07-data-management.yml) | 0 | 0 | 1 | 0 | 1 | 0 | 0 | 0 | 17 | 19 |
| [08-rest-api](../../tests/bdd/suites/08-rest-api.yml) | 0 | 0 | 0 | 0 | 0 | 0 | 1 | 0 | 32 | 33 |
| [09-bundle-management](../../tests/bdd/suites/09-bundle-management.yml) | 0 | 0 | 8 | 2 | 0 | 0 | 11 | 0 | 16 | 37 |
| [10-discovery](../../tests/bdd/suites/10-discovery.yml) | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 15 | 15 |
| [11-decision-logging](../../tests/bdd/suites/11-decision-logging.yml) | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 22 | 22 |
| [12-status-reporting-and-health](../../tests/bdd/suites/12-status-reporting-and-health.yml) | 0 | 0 | 0 | 0 | 0 | 0 | 1 | 0 | 13 | 14 |
| [13-storage-and-transactions](../../tests/bdd/suites/13-storage-and-transactions.yml) | 5 | 0 | 0 | 3 | 0 | 0 | 0 | 3 | 9 | 20 |
| [14-go-sdk](../../tests/bdd/suites/14-go-sdk.yml) | 7 | 0 | 0 | 8 | 1 | 0 | 1 | 0 | 4 | 21 |
| [15-webassembly](../../tests/bdd/suites/15-webassembly.yml) | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 20 | 20 |
| [16-command-line-interface](../../tests/bdd/suites/16-command-line-interface.yml) | 0 | 0 | 9 | 0 | 0 | 0 | 10 | 3 | 4 | 26 |
| [17-policy-testing-framework](../../tests/bdd/suites/17-policy-testing-framework.yml) | 0 | 0 | 0 | 0 | 0 | 0 | 20 | 2 | 0 | 22 |
| [18-security](../../tests/bdd/suites/18-security.yml) | 0 | 0 | 1 | 5 | 0 | 0 | 8 | 0 | 16 | 30 |
| [19-concurrency](../../tests/bdd/suites/19-concurrency.yml) | 0 | 0 | 0 | 8 | 0 | 0 | 1 | 0 | 5 | 14 |
| [20-reliability-and-fault-injection](../../tests/bdd/suites/20-reliability-and-fault-injection.yml) | 0 | 0 | 0 | 1 | 0 | 0 | 9 | 7 | 8 | 25 |
| [21-high-availability](../../tests/bdd/suites/21-high-availability.yml) | 0 | 0 | 1 | 3 | 0 | 0 | 0 | 0 | 10 | 14 |
| [22-performance](../../tests/bdd/suites/22-performance.yml) | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 25 | 25 |
| [23-scalability](../../tests/bdd/suites/23-scalability.yml) | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 15 | 15 |
| [24-observability](../../tests/bdd/suites/24-observability.yml) | 0 | 0 | 0 | 0 | 0 | 0 | 4 | 6 | 12 | 22 |
| [25-compatibility](../../tests/bdd/suites/25-compatibility.yml) | 0 | 0 | 2 | 0 | 2 | 0 | 6 | 3 | 3 | 16 |
| [26-deployment-lifecycle](../../tests/bdd/suites/26-deployment-lifecycle.yml) | 0 | 0 | 2 | 0 | 1 | 0 | 2 | 3 | 13 | 21 |
| [27-kubernetes-integration](../../tests/bdd/suites/27-kubernetes-integration.yml) | 0 | 0 | 0 | 0 | 0 | 2 | 0 | 23 | 5 | 30 |
| [28-application-and-authorization-integration](../../tests/bdd/suites/28-application-and-authorization-integration.yml) | 0 | 0 | 0 | 0 | 0 | 6 | 6 | 18 | 3 | 33 |
| [29-extensibility-and-plugins](../../tests/bdd/suites/29-extensibility-and-plugins.yml) | 0 | 0 | 0 | 0 | 0 | 0 | 2 | 1 | 15 | 18 |
| [30-fuzz-and-regression-testing](../../tests/bdd/suites/30-fuzz-and-regression-testing.yml) | 0 | 0 | 1 | 0 | 7 | 0 | 8 | 2 | 2 | 20 |
| **Total** | **30** | **54** | **36** | **42** | **13** | **8** | **148** | **72** | **305** | **708** |

183 cases close with the harness stages alone (H1 to H6); 148 wait for a product stage; 72 wait for the vote; 305
are out of scope. Stage 2.4 moved three H1 cases, Stage 3.5 four H2 cases, Stage 4.4 seven H3 cases, Stage 5.6 five H4 cases, Stage 6.9 one H5 case and Stage 7.4 two H6 cases to product
stages under HC-23 (H1 33 to 30, H2 58 to 54, H3 43 to 36, H4 47 to 42, H5 14 to 13, H6 10 to 8, product 126 to 148; 22 moves, within HC-23's 20 plus moves 21 and 22, which answer A to Open Question `h6-hc23-escalation` allows for AUTH-013 and AUTH-014 only, D-49 (b)):

| Case | Was | Now | Cause |
| --- | --- | --- | --- |
| SEC-027 (18) | H1 | PG-17 | `engine.build` `services.timeProvider`/`autoAdvanceMs`: no `TimeProvider` seam on the facade (D-17 (d)). |
| CMP-014 (03) | H1 | PG-06 | The policy calls `glob.match`, which the product does not implement yet. |
| EVA-007 (05) | H1 | PG-14 | The conflict error lacks upstream's value listing (`1 at x.rego:3`, `opa` 1.23.0 `topdown/conflicts.go`). |
| BLT-016 (04) | H2 | PG-04 | Corpus `base64builtins/test-base64builtins-0935` calls `base64.is_valid`, which the product does not implement yet. |
| REGO-026 (01) | H2 | PG-07 | Corpus `functionerrors` `undefined builtin result` calls `units.parse_bytes`, which the product does not implement yet. |
| REGO-023 (01) | H2 | PG-14 | The evaluator does not consult the rule index: 100 `input.method == <M_i>` rules trace `matched 100 rules`, `opa` 1.23.0 `matched 1 rule`. Tracked as 4.6-FU-6 in PG-14's scope; TD-indexing (equality, or) is Partial until it closes. |
| CMP-020 (03) | H2 | PG-21 | Template strings are rejected at compile time with OpaNet's text, not by the parser against the capabilities (D-29 (c)). |
| BND-010 (09) | H3 | PG-21 | The split remainder runs `opanet build --revision`, which the CLI does not have yet (D-23 (a)). |
| CMP-006 (03) | H3 | PG-20 | `check --format json` has no structured type-error details, which `opa` 1.23.0 writes for each argument type error (D-29 (b5)). |
| REGO-003 (01) | H3 | PG-04 | 98 corpus `strings` cases call `strings.any_prefix_match`, `strings.any_suffix_match`, `strings.count`, `strings.replace_n` or `strings.split_n`, which the product does not implement yet. |
| CMP-024 (03) | H3 | PG-17 | The split remainder builds with `engine.build` `disableIndexing`, which the facade does not offer yet. |
| OBS-019 (24) | H3 | PG-18 | The split remainder compares `opanet eval --explain` with the `opa` goldens; the CLI has no `--explain`/`--var-values` (PAR-CLI-03). |
| EVA-005 (05) | H3 | PG-18 | `opa` 1.23.0 `eval` exits 2 on a compile error (`v2-unsafe-wildcard`); `opanet eval` exits 1 (PO-4). |
| EVA-010 (05) | H3 | PG-18 | `opa` 1.23.0 `eval -i` of malformed input exits 2 with `unable to parse input: yaml: ...`; `opanet` exits 1 with its own text (PO-4; the catalog names PG-33, which has no ledger stage). |
| OBS-008 (24) | H4 | PG-17 | `engine.build` `services.timeProvider`: no `TimeProvider` seam on the facade (D-17 (d)), as SEC-027. |
| EVA-030 (05) | H4 | PG-18 | `opa` 1.23.0 `eval` exits 2 on `v2-unsafe-wildcard`'s compile error; `opanet eval` exits 1 (PO-4), as EVA-005. |
| CPT-018 (25) | H4 | PG-18 | `opanet eval --format json` writes a non-BMP character as a `\uD83D\uDE00` surrogate pair; `opa` 1.23.0 writes it as UTF-8 (`strings.json` golden, PO-4). |
| DEP-016 (26) | H4 | PG-18 | The remainder runs `opanet eval -b r2.tar.gz -I` (input on stdin); the CLI has no `-I/--stdin-input` (CLI-eval-inputs (rest), PAR-CLI-01). |
| PLG-017 (29) | H4 | PG-20 | The setup runs `opanet capabilities --current`; the CLI has no `capabilities` command (CLI-capabilities, CLI-012). |
| FUZ-019 (30) | H5 | PG-18 | The off-gate differential run of 5,000 generated programs found 3,715 mismatches, all compile errors: `opa` 1.23.0 `eval` exits 2 where `opanet eval` exits 1 (PO-4, as EVA-005), and `opanet` writes each `rego_type_error` without the `details` object (`ref`, `have`, `want`) that `opa` writes. |
| AUTH-013 (28) | H6 | PG-06 | `conformance.run` of the ported upstream authz workload (`v1/test/authz`): its `policy.restauthz` module calls `regex.match`, which the product does not implement yet (`opanet eval`: `rego_type_error` `undefined function regex.match`; `conformance.run` counts each case `unsupported_builtin`). It still copies `testdata/integration/authz`, so PG-06 also needs H6 (7.2). |
| AUTH-014 (28) | H6 | PG-06 | The same workload and builtin as AUTH-013, for the `forbid-method` and `allow-10-paths` cases. |

REGO-039 (01) stays in H2: it proves that `withkeyword` cases calling a builtin the product lacks are classified
`unsupported_builtin`, not failed, which H2 can prove. Its expected unsupported count was corrected from 4, a count of
files, to 21, the observed count of cases (98 cases in 45 files: 77 pass, 0 fail and 21 unsupported, in 4 files calling
`time.now_ns`, `http.send`, `object.union_n`, `array.reverse`, `opa.runtime` or `io.jwt.decode_verify`; D-17 (e)).
Those builtins belong to PG-05, PG-08, PG-10, PG-12 and PG-13 (`docs/parity/feature-parity.md` Appendix A), so no
single product stage could make all 21 run.

The H0 `ledger apply` derived four stages that differ from the first version of this table (29/60/37/40/15/9),
giving the pre-split harness totals (29/58/39/40/14/10):

| Case | Was | Now | Cause |
| --- | --- | --- | --- |
| DEP-010, DEP-017 (26) | one counted H6 | both H3 | Both use only H1/H3 actions (`bundle.*`, `cli.run`) and no integration fixture. |
| AUTH-013, AUTH-014 (28) | H2 | H6 | Both copy `testdata/integration/authz`, which only H6 vendors. |
| FUZ-005 (30) | H5 | H3 | Uses only `bundle.write`/`bundle.read`, gate and in-process; no fuzz or process action. |

The H0 split (ID-10) then added 17 cases. Of the 18 Cover/Merge cases that also exercised a scope-gated product, 17
keep their id and in-scope steps as a remainder, and each gated part became a new `out` case named
`<case>-scope-gated` (first step `core.skip`, no stage tag). WASM-013 is not split: comparing Wasm with native
results needs a Wasm result (PAR-CMP-05, PG-32), and the native corpus run alone is PAR-ENG-01, which other cases
already prove. With nothing in scope left, it went back to the vote and is one `out` case with no stage tag (Cover/Merge
332 to 331). The remainders take the stage their remaining actions derive, which gave the harness totals
33/58/43/47/14/10 (30/54/36/42/13/8 after the Stage 2.4, 3.5, 4.4, 5.6, 6.9 and 7.4 moves above, as `tests/bdd/stages.yaml` mirrors):

| Remainder (suite) | Gated part moved to the out case | Was | Now |
| --- | --- | --- | --- |
| POL-006, POL-007, POL-012 (06) | OPA server policies API (PAR-SRV-04) | PG-25 | H1 |
| SDK-014 (14) | v1/sdk plugin reconfiguration | PG-28 | H1 |
| DAT-017 (07) | Server data API (PAR-SRV-02) | PG-25 | H3 |
| OBS-019 (24) | Server explain (PAR-SRV-07) | PG-25 | H3 |
| CMP-024 (03) | Wasm and `-O` builds (PAR-CLI-23) | PG-32 | H3 |
| BND-010 (09) | Server bundle polling, the published revision and status (PAR-CP-02, PAR-OBS-10) | PG-29 | H3 |
| POL-001, POL-002, POL-004, POL-005, POL-010 (06) | OPA server policies API (PAR-SRV-04) | PG-25 | H4 |
| POL-011 (06) | Concurrent designer load (`load.run`) | PG-25 | H4 |
| DEP-016 (26) | Plugin activation (PAR-CP-02) | PG-29 | H4 |
| BND-026 (09) | Control-plane verification of downloaded bundles (PAR-CP-05) | PG-29 | PG-21 |
| SEC-015 (18) | Control-plane verification of downloaded bundles (PAR-CP-05) | PG-29 | PG-21 |

### 7.2 Cases owned by product stages

Each row's cases switch on in that deliverable's stage (ID-9). "Harness stages also needed" must have closed first.
The rows for PG-25, PG-28, PG-29 and PG-32 are scope-gated areas: 17 of their 18 cases were split in H0 (ID-10). Each
remainder moved to the harness stage it derives (7.1), except BND-026 and SEC-015, which need bundle signing and moved
to PG-21; each gated part is a separate `out` case that no stage owes. WASM-013 had nothing in scope left and is out as
a whole.

| Product deliverable | Cases | Harness stages also needed | Case ids |
| --- | ---: | --- | --- |
| PG-04 | 4 | H1, H2, H3 | BLT-015, BLT-016, BLT-017, REGO-003 |
| PG-05 | 4 | H1, H2, H5 | BLT-034, BLT-035, BLT-036, FUZ-012 |
| PG-06 | 6 | H1, H2, H5, H6 | BLT-010, BLT-011, CMP-014, FUZ-009, AUTH-013, AUTH-014 |
| PG-07 | 4 | H2 | BLT-031, BLT-032, BLT-033, REGO-026 |
| PG-08 | 4 | H1, H2, H6 | AUTH-017, BLT-024, BLT-025, BLT-026 |
| PG-09 | 3 | H2, H3 | BLT-018, BLT-019, BLT-020 |
| PG-10 | 10 | H2, H3, H5, H6 | AUTH-021, BLT-021, BLT-022, BLT-023, FUZ-010, FUZ-011, REL-022, SEC-016, SEC-017, SEC-018 |
| PG-11 | 4 | H1, H2, H6 | AUTH-019, BLT-027, BLT-028, BLT-029 |
| PG-12 | 11 | H1, H4, H6 | AUTH-028, BLT-030, BLT-037, REL-008, REL-009, REL-010, REL-011, REL-021, REL-023, SEC-014, SEC-020 |
| PG-13 | 3 | H1, H2, H5 | BLT-038, BLT-040, FUZ-013 |
| PG-14 | 7 | H1, H2, H3, H4 | CMP-005, CMP-015, EVA-007, EVA-015, REGO-012, REGO-023, REGO-028 |
| PG-17 | 15 | H1, H2, H3, H4 | BLT-042, BLT-043, CON-009, EVA-016, EVA-017, EVA-023, EVA-024, EVA-025, PLG-015, REL-012, REL-013, SDK-011, SEC-027, CMP-024, OBS-008 |
| PG-18 | 14 | H1, H2, H3, H4, H5 | CLI-017, CLI-019, CLI-020, CMP-013, EVA-018, EVA-028, OBS-020, OBS-019, EVA-005, EVA-010, DEP-016, EVA-030, CPT-018, FUZ-019 |
| PG-19 | 21 | H3 | CLI-004, TST-001 to TST-019, TST-022 |
| PG-20 | 14 | H2, H3, H4 | BND-035, CLI-009, CLI-011, CLI-012, CLI-013, CLI-015, CLI-016, CMP-006, CMP-011, PAR-003, PAR-011, PAR-012, REGO-040, PLG-017 |
| PG-21 | 17 | H2, H3, H5 | BND-006, BND-009, BND-010, BND-013, BND-022, BND-023, BND-024, BND-025, BND-026, BND-027, CMP-020, CPT-010, CPT-014, CPT-017, FUZ-007, FUZ-008, SEC-015 |
| PG-22 | 1 | H3 | CPT-016 |
| PG-37 | 3 | H4 | API-031, OBS-004, STS-011 |
| PG-40 | 3 | H5 | CPT-012, DEP-001, SEC-029 |
| *PG-25 (scope-gated, split in H0)* | 0 | - | none: DAT-017, OBS-019 and the POL remainders moved to H1, H3 and H4 (OBS-019 then to PG-18 under HC-23, Stage 4.4) |
| *PG-28 (scope-gated, split in H0)* | 0 | - | none: the SDK-014 remainder moved to H1 |
| *PG-29 (scope-gated, split in H0)* | 0 | - | none: BND-010 moved to H3 (then to PG-21 under HC-23, Stage 4.4), DEP-016 to H4, BND-026 and SEC-015 to PG-21 |
| *PG-32 (scope-gated, split in H0)* | 0 | - | none: CMP-024 moved to H3 (then to PG-17 under HC-23, Stage 4.4); WASM-013 had nothing in scope left and is out (ID-10) |

Product stages with the most cases waiting: `opanet test` (PG-19, 21 cases), bundle signing (PG-21, 17), caches and
embedding options (PG-17, 15), CLI flag parity (PG-20, 14), `http.send` (PG-12, 11), JWT (PG-10, 10).

---

## 8. Risks

| Risk | Effect | Mitigation |
| --- | --- | --- |
| `VSTestTestCaseFilter` in the project is not honoured by `dotnet test` at solution level on one OS | Pending cases run and fail the gate | H0 step 4 verifies on both OSes before any case switches on; fallback `.runsettings` (ID-2) |
| A switched-on case fails because the product is wrong, not the handler | A harness stage cannot close | Record the defect with the failing case as evidence; fix the product in the same stage if small, otherwise move the case to the owning product stage through a reviewed ledger change |
| Moving the conformance runner or `DesignerHostFactory` breaks existing tests | Gate red mid-stage | Move first, gate green, then build on it (H2 step 1, H4 step 3) |
| Golden regeneration needs `opa` 1.23.0, which the gate does not have | H2 waits on a developer machine | Goldens are generated off-gate by design (NG-9); the stage owner runs `regen-goldens.ps1` once and commits |
| Process-tier cases are slower and flakier | `acceptance-process` noise | Poll on conditions, never sleep; one retry is not allowed to hide a failure: a flaky case goes back to `pending` with a recorded reason |
| The coverage vote changes Cover/Defer after stages are planned | Ledger drift | H7 re-runs the assignment; HD-03 rejects active cases without a closed stage |
