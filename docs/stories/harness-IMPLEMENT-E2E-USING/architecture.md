# Architecture: Implement e2e using the YAML acceptance suites

| | |
| --- | --- |
| Story | `harness:IMPLEMENT-E2E-USING-` (21 points) |
| Operator prompt | "follow docs\test-scenarios\implementation.md" |
| Source plan | [docs/test-scenarios/implementation.md](../../test-scenarios/implementation.md) (outcomes `IO-*`, decisions `ID-*`, deliverables `HD-*`, stages `H0`-`H7`, checks `AC-*`) |
| Baseline | `main` at `d67d0f7` ("impl plan, tags"): 30 suites, 691 cases, 54 catalog actions, every handler a `NotImplementedException` stub |
| Sibling docs | [tech-spec.md](tech-spec.md), [implementation-plan.md](implementation-plan.md), [e2e-scenarios.md](e2e-scenarios.md) |
| This document | Components, data model, interfaces, sequence flows and the Test & Environment Contract for the acceptance harness. It does not re-plan stages or re-count the ledger; it names the parts that make the source plan executable and pins what the source plan left open after checking it against the code. |

---

## 0. Situation report

The source plan is a plan; nothing in it is built. Before drawing boxes, the plan's assumptions were checked
against the tree and the packages. Facts marked **gap** change the design below.

| # | Fact (checked in this worktree) | Evidence | Consequence |
| --- | --- | --- | --- |
| F-1 | `OpaNet.Acceptance` registers all 54 catalog actions in `OpaNetExtension.Handlers`; every `OpaNetActions.<Family>.cs` method throws `NotImplementedException`. | `tests/bdd/bindings/dotnet/OpaNet.Acceptance/*.cs` | Every handler is written in this story's harness stages; the registration shape is kept (the Suite Authoring extension reads it). |
| F-2 | The runtime `Smartpcr.BddSuite` 0.8.1 exposes `IExtension.Start(options) -> RunState { State, Context, Redact }`, `ActionRequest { Step: OrderedMap, Ref: StepRef, State, Cancellation, Note() }`, `StepRef { Suite, Case, ExamplesRow, Phase, ... }`, `ActionException.Failed/AssertionFailed/Skipped/TimedOut`. | reflection over `lib/net10.0/Bdd.Suite.dll` | Run-scoped state hangs off `RunState.State`; a case is keyed by `StepRef`; handlers signal failure with `ActionException`, never with assertion libraries. |
| F-3 | **gap**: the runtime already exports `Bdd.Suite.Execution.CaseContext`. | same | The source plan's per-case type `CaseContext` (ID-4) would collide in every handler file. It is named `AcceptanceCase` here (AD-3). |
| F-4 | `Smartpcr.BddSuite.Testing` 0.8.1 **is published** on nuget.org (versions 0.7.5 ... 0.8.1); the local cache only had 0.8.0. | `api.nuget.org/v3-flatcontainer/smartpcr.bddsuite.testing/index.json` | Both packages pin 0.8.1 (AD-1); the source plan's "or pin both to 0.8.0" fallback is not needed. |
| F-5 | **gap**: the Testing package documents MSTest 4 as its minimum (only because MSTest 3 misattributes a failed `[ClassCleanup]`); the repo pins `MSTest.TestFramework`/`TestAdapter` 3.6.4 and `Directory.Build.props` injects them into every `IsTestProject`. No suite has a suite-level `setup`, `teardown`, `beforeEach` or `afterEach` today. | `smartpcr.bddsuite.testing/0.8.0/README.md`; `Directory.Packages.props`; grep of `tests/bdd/suites` | AD-2: stay on 3.6.4 and forbid suite-level `teardown` by guard; per-case cleanup lives in `afterEach` (`[TestCleanup]`), which MSTest 3 reports correctly. Pinned by operator decision `mstest-version`. |
| F-6 | **gap**: `TestHygieneTests`, which the source plan says "already scans test projects" (ID-6, H0 step 13), does not exist in code; it exists only as a scenario in the previous story's `e2e-scenarios.md`. | `rg -i hygiene` over `*.cs` | AD-9: H0 creates the scanner and the test; `repo.check check: testHygiene` reuses the same scanner. |
| F-7 | **gap**: `CliApp.Run(string[] args, IConsole console, IFileSystemView files)` is the only entry point: no environment, no stdin, no `BuiltinServices`, no custom builtins, no `CancellationToken`. `cli.run` declares `env`, `stdin`, `services`, `customBuiltins`; `cli.start`/`cli.stop` need cancellation. | `src/OpaNet.Cli/CliApp.cs:38`; catalog `cli.*` | AD-10: an additive `CliApp.Run(string[] args, CliRunContext context)` overload (product code, owned by H3, cancellation completed by H5). |
| F-8 | **gap**: 5 suites write `tags:` as a flow sequence wrapped over two lines (API-023, BND-010, CLI-003, SEC-024, CPT-014). | scan of `tests/bdd/suites/*.yml` | AD-6: the tagging tool edits by YAML node position, never by line regex. |
| F-9 | **gap**: three Cover cases are not `gate` and not `process`: SEC-029 (`local-fs, ci-only`), DEP-009 (`local-fs, ci-only`), FUZ-019 (`golden, off-gate`). The source plan's `acceptance-process` filter `active&ci-only&process` would never run SEC-029 or DEP-009, and no runner is defined for `off-gate`. | same scan | AD-8: the CI job filters `active&ci-only`; `off-gate` cases get an explicit manual evidence path. |
| F-10 | The vendored corpus is embedded into the *calling* test assembly through `testdata/opa-1.23.0/Embedded.props`; `EmbeddedCorpus.Load()` uses `Assembly.GetCallingAssembly()`. | `Embedded.props`; `tests/OpaNet.TestFixtures/EmbeddedCorpus.cs` | AD-11: `OpaNet.Conformance.Core` imports `Embedded.props` itself and always reads from `typeof(ConformanceCorpus).Assembly`. |
| F-11 | `TempDirFixture` always roots under `Path.GetTempPath()/opanet-tests`; it does not read `OPANET_E2E_FS_ROOT`, which the catalog's `fixture.workspace` note promises. Story step classes each re-implement that variable. | `tests/OpaNet.TestFixtures/TempDirFixture.cs`; `tests/Steps/**` | `TempDirFixture` gains an optional root (additive constructor); the handler passes `OPANET_E2E_FS_ROOT` when set. |
| F-12 | No test project sets `[assembly: Parallelize]`; MSTest therefore runs one test at a time per assembly. `ActivityListener`/`MeterListener` are process-wide. | grep `Parallelize` | AD-12: the acceptance test assembly stays non-parallel (guarded), and telemetry capture is additionally filtered per case. |
| F-13 | The facade builder offers `WithRegoVersion`, `WithCapabilities`, `WithBuiltinServices`, `AddModule`, `AddBundle`, `AddData`, `AddSchema`, `ConfigureBuiltins`; `EvalOptions` offers `Trace`, `Timeout`, `StrictBuiltinErrors`, `Metrics`, `Now`, `Seed`, `MaxTraceEvents`. `engine.build` also declares `printStatements`, `strict`, `interQueryCache`, `unsafeBuiltins`, `typeCheckAnnotations`. | `src/OpaNet/RegoEngineBuilder.cs`, `src/OpaNet.Runtime/Rego/EvalOptions.cs` | A parameter the product cannot honour fails the step loudly (4.7), which keeps such cases in their product stage (PG-17/PG-18) instead of passing vacuously. |
| F-14 | Tier mix of the Cover/Merge cases (single-line tag scan, 686 of 691): 228 `in-process`, 24 `golden`, 20 `in-process+local-fs+golden`, 18 `local-fs`, 13 more mixing `local-fs`/`golden`/`in-process`, 13 involving `designer-host`, 3 `loopback-http`, 2 `process`; 323 `gate`, 4 `ci-only`, 1 `off-gate`. | same scan | The gate carries almost all proof; only the `process` and `ci-only` slice needs the CI job (section 9). |
| F-15 | **gap** (found in H0 Stage 1.1): `Smartpcr.BddSuite.Testing` 0.8.1 emits two MSTest 4-only constructs that do not compile on 3.6.4: `[TestMethod(DisplayName = "...")]` (CS0617: on 3.x `DisplayName` is read-only and set through the `TestMethodAttribute(string)` constructor) and `context.Properties.TryGetValue(...)` in `BddSuite.Run.g.cs` (CS1061: on 3.x `TestContext.Properties` is a non-generic `IDictionary`). `output.host: taef` removes only the second; no suite content changes either; no 0.8.x later than 0.8.1 is published. | upstream `smartpcr/bdd-code-extension` tag `v0.8.1`, `runtimes/csharp/Bdd.Suite/Testing/MsTestTemplate.cs`; H0 build errors; nuget.org version index | None of the three AD-2 fixes applies, so H0 escalated; the operator answered with decision `mstest3-generator-blocker` (AD-14). |
### 0.1 Pinned architecture decisions

These refine the source plan's `ID-*` decisions where the code forced a choice. Each is binding on the sibling
documents.

| Id | Decision | Refines | Why |
| --- | --- | --- | --- |
| AD-1 | `Smartpcr.BddSuite` and `Smartpcr.BddSuite.Testing` are both pinned to **0.8.1** in `Directory.Packages.props`. | ID-1 | F-4. One release, one generator, one runtime. |
| AD-2 | **Operator-pinned (`mstest-version`)**: the generated tests run on the repository's **MSTest 3.6.4**, the version `Directory.Packages.props` already pins; no `VersionOverride`, no project-local or repo-wide MSTest upgrade. Suites may use `beforeEach`/`afterEach` and suite-level `setup`, but **not** suite-level `teardown`; `AcceptanceGuardTests` fails if one appears. All cleanup goes through `case.end` in `afterEach`. H0 step 2 verifies the generated code compiles and reports on 3.6.4. A failure there is resolved inside 3.6.4: generator configuration (`bddsuite.tests.yaml`), suite content, or an upstream `Smartpcr.BddSuite.Testing` fix pinned through AD-1. If none works, H0 stops and the blocker goes back to the operator as a new decision; changing the MSTest version is never part of a fix. The one such decision taken so far is AD-14 (`mstest3-generator-blocker`). | ID-1, ID-4 | F-5. Avoids a test-framework upgrade inside a test-harness story; the only MSTest 4 benefit (teardown attribution) is designed out. |
| AD-3 | The per-case context type is **`AcceptanceCase`** (namespace `OpaNet.Acceptance.Hosting`). Source-plan prose that says `CaseContext` means this type. | ID-4 | F-3. |
| AD-4 | Run-scoped state is an `AcceptanceRun` returned from `OpaNetExtension.Start(...)` as `RunState.State` and read from `ActionRequest.State`. H0 step 8 verifies the runtime hands that object to every handler; fallback is a process-static `AcceptanceRun.Current` set in `Start`. | ID-4 | F-2. No static mutable state in handlers. |
| AD-5 | A case is identified by **`CaseKey(Suite, Case, ExamplesRow)`** taken from `ActionRequest.Ref`. | ID-4 | Examples rows are separate tests; they must not share engines or workspaces. |
| AD-6 | Tags are parsed **by vocabulary, not position**, and are rewritten only by `suiterun ledger` (a verb in `OpaNet.Acceptance.Cli`) that locates each `tags` node with `SuiteDocument.At(pointer)` and rewrites that span alone, leaving every other byte of the suite unchanged. The "vote is the last tag" rule in `tests/bdd/README.md` becomes "exactly one vote tag". | ID-2, HD-02 | F-8. Two new tags (stage, switch) are appended after the vote. |
| AD-7 | Stage status lives in a committed, machine-readable **`tests/bdd/stages.yaml`** (3.2). A stage closes by flipping `status: closed` and setting `closedIn: pr-<number>` (known before merge) in the PR that satisfies the closing rule; the merge commit and the post-merge `main` gate run are recorded afterwards in the evidence record (3.6), never committed. | HD-03, ID-9 | "Every active case's stage is closed" needs a source of truth a test can read. |
| AD-8 | The CI job `acceptance-process` runs `TestCategory=active&TestCategory=ci-only` (all ci-only cases, process or not). **Operator-pinned (`off-gate-runner`)**: `off-gate` cases (today only FUZ-019) are run manually by the stage owner with `TestCategory=active&TestCategory=off-gate`, and the TRX is attached to the stage's evidence record (AC-08); no scheduled job, no re-tagging. | ID-2, ID-3, HD-12 | F-9. |
| AD-9 | A `HygieneScanner` in `OpaNet.TestFixtures` implements the C-43 scan; `TestHygieneTests` (in `tests/OpaNet.Syntax.Tests`, beside `WorkflowGuardTests`) runs it over every test project on the gate, and `repo.check check: testHygiene` returns its findings. | ID-6 | F-6. |
| AD-10 | `OpaNet.Cli` gains an additive overload `CliApp.Run(string[] args, CliRunContext context)` carrying console, files, stdin, environment, `BuiltinServices`, builtin configuration, `TimeProvider` and `CancellationToken`. The existing overload delegates to it. | HD-06, HD-08 | F-7. `cli.run` must never read the process environment (catalog note). |
| AD-11 | `OpaNet.Conformance.Core` is a non-test library under `tests/OpaNet.Conformance.Core`, imports `Embedded.props`, and reads the corpus from its own assembly. `OpaNet.Conformance` keeps its tests and references it. | ID-5, HD-05 | F-10. |
| AD-12 | `OpaNet.Acceptance.MsTest` never enables MSTest parallelization (guarded). Telemetry handlers additionally keep only spans whose `TraceId` the current `AcceptanceCase` started. | ID-6 | F-12. Process-wide listeners would otherwise see another case's spans. |
| AD-13 | Handlers stay thin: each `OpaNetActions.<Family>.cs` method reads its step with `StepReader`, calls a **driver** class in `OpaNet.Acceptance.Drivers` that owns the product calls, and returns a `CaptureBuilder` result. Drivers are unit tested without the YAML runtime. | ID-7, AC-03 | Keeps handler unit tests cheap and the registration file untouched. |
| AD-14 | **Operator-pinned (`mstest3-generator-blocker`, answered 2026-12-08 UTC, during H0 Stage 1.1)**: "Allow a build-time rewrite of the two constructs in the MsTest csproj until upstream fixes it." `OpaNet.Acceptance.MsTest.csproj` alone carries the MSBuild target `BddSuiteMsTest3Compatibility` (after the package's `BddSuiteCompileItems`, before `CoreCompile`). It copies each generated `*.g.cs` to `obj/<cfg>/net10.0/BddSuite.MsTest3/`, rewrites exactly two literal texts there, `.TestMethod(DisplayName = ` to `.TestMethod(` and `context.Properties.TryGetValue(name, out var value) ? value as string : null` to `context.Properties.Contains(name) ? context.Properties[name] as string : null`, and compiles the copies in place of the generator's files, which stay as written. Any other change to generated code is not covered and needs a new operator decision. The build fails if a copy still contains `DisplayName =` or `Properties.TryGetValue`, so a generator change cannot pass unnoticed. **Removal trigger**: when a `Smartpcr.BddSuite.Testing` 0.8.x that emits MSTest 3-compatible code is published, pin it under AD-1, delete the target and its properties, and keep `GeneratedSuitesTests` green; the exception then ends. **Third rewrite (D-18, operator answer `generated-run-case-identity`, 2026-12-09, Stage 2.5)**: the same target also rewrites `global::Bdd.Suite.Testing.BddSuiteRun.` to `global::OpaNet.Acceptance.MsTest.ObservedSuiteRun.`, a binding-owned run with `BddSuiteRun`'s `Start`/`Open`/`Stop`/`Context` that attaches a `CaseIdentityObserver` (`IStepObserver`) so BddSuite 0.8.1 sets `ActionRequest.Ref` and `case.begin` gets its `CaseKey` (AD-5); the build fails if a copy still contains `Bdd.Suite.Testing.BddSuiteRun.`. Its own **removal trigger**: an upstream release that sets `Ref` in generated runs; pin it under AD-1, delete this rewrite and `ObservedSuiteRun`, and keep `GeneratedRunCaseIdentityTests` green. | AD-2 | F-15. Keeps MSTest at 3.6.4 (AD-2) without editing upstream code or committing generated files. Proof: the build itself (no CS0617/CS1061, guard `Error`) and `GeneratedSuitesTests` (30 `Suite_*` classes, every method keeps its case name as `DisplayName`, effective tags as categories, MSTest `AssemblyInformationalVersion` 3.6.4). |
---

## 1. Component overview

### 1.1 Layer diagram

```
 tests/bdd/suites/*.yml  ---+    tests/bdd/schema/actions.catalog.yaml (54 + 2 actions)
 tests/bdd/stages.yaml   ---|            |                     |
                            |            v                     v
                            |   suite.schema.json      (lint: suiterun / extension)
                            v
 +---------------------------------------------------------------------------------------+
 | OpaNet.Acceptance.MsTest (NEW, IsTestProject)                                         |
 |   bddsuite.tests.yaml --> Smartpcr.BddSuite.Testing generator (build time)            |
 |   obj/.../BddSuite/*.g.cs : [TestClass] Suite_<id>, [TestMethod] per case,            |
 |   [TestCategory] per tag; VSTestTestCaseFilter = active & gate                        |
 +---------------------------------------------+-----------------------------------------+
                                               | SuiteSession (Smartpcr.BddSuite 0.8.1)
                                               v
 +---------------------------------------------------------------------------------------+
 | OpaNet.Acceptance (binding library, CHANGED)                                          |
 |   OpaNetExtension --Start--> AcceptanceRun --(CaseKey)--> AcceptanceCase              |
 |   OpaNetActions.<Family>.cs (thin handlers) --> Drivers/* --> product APIs            |
 |   StepReader, CaptureBuilder, ServiceSeams, ResourceStack, OpaNetActions.Implemented  |
 +----+-------------+--------------+---------------+--------------+----------------------+
      |             |              |               |              |
      v             v              v               v              v
 OpaNet.TestFixtures  OpaNet.Conformance.Core  src/OpaNet*     ./packages      tests/OpaNet.Fuzz
 (CHANGED: TempDir,   (NEW: runner moved from  (facade,        (opanet tool,   (NEW: seeded
  LoopbackHttp,        OpaNet.Conformance)     Compiler,       ci-only)        harness, PG-35)
  DesignerHostFactory,                          Syntax, Bundles,
  HygieneScanner,                               Cli*, Designer.Host,
  GoldenSidecar ...)                            LanguageServer)
                                                * CliRunContext overload (AD-10)

 OpaNet.Acceptance.UnitTest (NEW, IsTestProject): AcceptanceGuardTests + driver/handler shape tests
 OpaNet.Acceptance.Cli (CHANGED): suiterun + `ledger apply|check|report` verb
 .github/workflows/build.yml (CHANGED): job acceptance-process; WorkflowGuardTests (CHANGED)
```

Dependency direction is strictly downward: product projects never reference test code; `OpaNet.Acceptance`
references fixtures and product projects; the two acceptance test projects reference `OpaNet.Acceptance`.

### 1.2 Project inventory

| Project / artefact | Status | Kind | Owns | Stage |
| --- | --- | --- | --- | --- |
| `tests/bdd/bindings/dotnet/OpaNet.Acceptance` | changed | library, `net10.0`, not packable | Extension, run/case state, handlers, drivers, seams | H0-H6 |
| `tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest` | new | `IsTestProject`, in `OpaNet.sln` | Generated tests, `bddsuite.tests.yaml`, the gate filter | H0 |
| `tests/bdd/bindings/dotnet/OpaNet.Acceptance.UnitTest` | new | `IsTestProject`, in `OpaNet.sln` | `AcceptanceGuardTests`, `LedgerTests`, driver and handler shape tests | H0 onward |
| `tests/bdd/bindings/dotnet/OpaNet.Acceptance.Cli` | changed | console (`suiterun`) | Adds the `ledger` verb in front of `Runner.Run` | H0 |
| `tests/bdd/stages.yaml` | new | data | Stage status and owed counts (3.2) | H0 |
| `tests/OpaNet.TestFixtures` | changed | library | + `LoopbackHttpFixture`, `DesignerHostFactory` (moved), `HygieneScanner`, `TempDirFixture(root)` | H0, H4 |
| `tests/OpaNet.Conformance.Core` | new | library | `ConformanceCorpus`, `ConformanceCase(Loader)`, `FacadeConformanceTarget`, `EvaluatorConformanceTarget`, `CaseBuiltins`, `ResultComparer`, `ExclusionsFile`, `ConformanceSummary`, `ConformanceRunner`, `IConformanceTarget` (moved) | H2 |
| `tests/OpaNet.Conformance` | changed | `IsTestProject` | Keeps every existing test; references Core; + `HarnessBaselineCapture` (capture-tooling PR), `HarnessBaselineTests` (9.5) | H2 |
| `tests/OpaNet.Designer.Host.Tests` | changed | `IsTestProject` | Uses `DesignerHostFactory` from fixtures; + `DesignerHostBehaviorProbe`, `HarnessBaselineCapture` (capture-tooling PR), `HarnessBaselineTests` (9.5) | H4 |
| `tests/OpaNet.Syntax.Tests` | changed | `IsTestProject` | + `TestHygieneTests`; `WorkflowGuardTests` learns `acceptance-process` | H0, H5 |
| `tests/OpaNet.Fuzz` | new | library + seeds under `testdata/fuzz` | Seeded fuzz targets with `replay` (PG-35) | H5 |
| `src/OpaNet.Cli` | changed (additive) | product | `CliRunContext` overload (AD-10) | H3, H5 |
| `scripts/regen-goldens.ps1`, `testdata/opa-1.23.0/cli/commands.json` | changed | off-gate tooling | New golden kinds (PG-34) | H2 |
| `scripts/verify-acceptance-run.ps1`, `scripts/replay-baseline-capture.ps1` (+ Pester tests in `scripts/tests/`) | new | gate step / off-gate review tooling | Execution-identity check (2.13, C1c); baseline replay at `capturedAtCommit` (9.5) | H0; H2 and H4 |
| `testdata/harness-baselines/{conformance,designer-host}/` | new | data (embedded) | Preservation baselines and per-move `baselines.meta.json` (9.5) | H2, H4 |
| `testdata/integration/{k8s,authz,terraform,cicd,cloud}` | new | data | Integration fixtures (PG-36) | H6 |
| `.github/workflows/build.yml` | changed | CI | Job `acceptance-process` (HD-12) | H5 |
| `.github/PULL_REQUEST_TEMPLATE.md`, `CLAUDE.md` | changed | process | Product-stage switch-on checklist (HD-10) | H0 |

---

## 2. Component responsibilities

### 2.1 Suite runtime (external: `Smartpcr.BddSuite` 0.8.1)

Loads suites, expands examples, evaluates `${...}` expressions and assertions, runs `core.*`/`wait`, calls OpaNet's
handlers through `ActionRegistration`, and records the trace. It is not modified. OpaNet relies on four of its
guarantees: cases of one suite never overlap (session case lock); `afterEach` runs after a failed step; a handler's
return value is published under the step's `captureAs`; `ActionRequest.Cancellation` fires on step timeout.

### 2.2 Test generator (external: `Smartpcr.BddSuite.Testing` 0.8.1)

At every build of `OpaNet.Acceptance.MsTest`, reads `bddsuite.tests.yaml`, lints every suite (a lint error is a build
error), and writes `obj/<cfg>/net10.0/BddSuite/*.g.cs`: one `[TestClass] Suite_<id>` per suite, one
`[TestMethod(DisplayName = "<case name>")]` per case or examples row, one `[TestCategory]` per inherited tag, an
`[AssemblyInitialize]` that starts the session with `OpaNet.Acceptance.OpaNetExtension`. Nothing generated is
committed. Because two of those constructs are MSTest 4-only (F-15), the project compiles rewritten copies from
`obj/<cfg>/net10.0/BddSuite.MsTest3/` until an upstream fix lands (AD-14).

There are therefore two different units, and the plan never mixes them:

- a **ledger case** is one catalog id (one YAML case). `stages.yaml owes`, `ledger report` and the 190 of section 7
  count ledger cases;
- an **expanded test** is one generated `[TestMethod]`: one for a case without `examples`, one per examples row
  otherwise, with display name `<case name> [<column>=<value>, ...]` (Testing README, "one case" filter). PAR-002
  (`tests/bdd/suites/02-parser.yml`) is one ledger case and five expanded tests. Its identity is
  `CaseKey(Suite, Case, ExamplesRow)` at run time and `(Suite_<id> class, display name)` in the TRX. Execution
  checks (2.13, C1b/C1c) count and match expanded tests.

### 2.3 `OpaNet.Acceptance.MsTest` (new)

A test project with no hand-written tests. Its only artefacts are the `.csproj` and `bddsuite.tests.yaml`
(contents in 3.3). It sets `VSTestTestCaseFilter` to `TestCategory=active&TestCategory=gate`, so a plain
`dotnet test OpaNet.sln` runs only switched-on gate cases and reports nothing for the rest (ID-2). It does not set
`BDD_SUITE_ALLOW_GUARDED`, and all action families are in `offlineActions` (ID-3), so the runtime's guard never
skips a suite.

### 2.4 `OpaNetExtension` and `AcceptanceRun`

`OpaNetExtension` keeps its one-line-per-action registration table and gains two entries (`case.begin`,
`case.end`) and an implementation of `Start(options)`. `Start` resolves the **repository root** (walk up from the
binding assembly's directory to the folder holding `OpaNet.sln`; `Bdd.Suite.Paths.RepositoryPaths` if it offers the
same), reads `OPANET_E2E_FS_ROOT` and the extension options (`--packages-dir`, default `<repo>/packages`), and
returns `RunState { State = new AcceptanceRun(...) }`.

`AcceptanceRun` is the run-scoped registry: a `ConcurrentDictionary<CaseKey, AcceptanceCase>`, the repository root,
the packages directory and the run's `TimeProvider` (`TimeProvider.System`, used only for step timeouts, never
handed to the product). `AcceptanceRun.For(ActionRequest)` returns the case or throws
`ActionException.Failed("<action>: no case.begin for <suite>/<case>")`.

### 2.5 `AcceptanceCase` (per-case context, ID-4 / AD-3)

Owns every resource a case creates, in a `ResourceStack` disposed in reverse order by `case.end`:

- the workspace stack (`TempDirFixture` per `fixture.workspace`; the most recent is the base for relative paths);
- named engines, stores, bundle results, stubs, hosts, LSP sockets, telemetry listeners, background CLI runs,
  installed tool paths;
- the case's `ServiceSeams` defaults and the set of `ActivityTraceId`s it started (AD-12).

`case.end` disposes everything, then **fails the case** if anything reported a leak: a background CLI run or host
process still alive after its stop budget, a stub with an unfinished request, an engine that `engine.dispose
collect: true` found reachable. Disposal exceptions are aggregated into one `ActionException.Failed` that names each
resource; a later resource is still disposed after an earlier one throws.

### 2.6 Handlers (`OpaNetActions.<Family>.cs`) and drivers (`OpaNet.Acceptance.Drivers`)

A handler is three lines of intent: `var p = StepReader.For(request, "<action>")`, call the driver, return
`capture.Build()`. Drivers own product calls and are where the logic and its unit tests live (AD-13):
`EngineDriver`, `CompileDriver`, `SyntaxDriver`, `ConformanceDriver`, `GoldenDriver`, `CliDriver`,
`BackgroundCliDriver`, `ToolDriver`, `BundleDriver`, `KeyMaterialDriver`, `FileSystemDriver`, `StoreDriver`,
`HttpStubDriver`, `HostDriver`, `TelemetryDriver`, `FuzzDriver`, `RepositoryCheckDriver`, `BenchDriver`. The
`server.*`, `container.*` and `load.run` stubs are left as they are (non-goal; only Out cases reach them).

`OpaNetActions.Implemented` is an `IReadOnlySet<string>` of action names whose handler is real. A handler is added
to it in the same PR that replaces its stub; the guard (2.8) compares it with the actions active cases reach.

### 2.7 Support types inside `OpaNet.Acceptance`

| Type | Responsibility |
| --- | --- |
| `StepReader` | Typed access to `ActionRequest.Step` (`OrderedMap`): `Text`, `Int`, `Bool`, `Map`, `List`, `Json` (to `JsonDocument`), with the catalog's default when a parameter is absent and `ActionException.Failed` on a wrong type. Rejects parameters the catalog does not declare for that action (catches typos the schema would also catch, at run time). |
| `CaptureBuilder` | Builds the returned `OrderedMap` from a declared key list taken from the catalog's `captures.properties`; `Build()` fails when a required key is missing, or an undeclared key is set on a closed shape (`additionalProperties: false`) (ID-7). |
| `ServiceSeams` | Translates a step's `services` map into harness-owned seams, one per member of `BuiltinServices(IClock, IRandom, HttpMessageHandler?, IDnsResolver?, IPrintSink?)`, and a `FakeTimeProvider`: `clock` -> fixed NodaTime `IClock` (`ScriptedClock`); `seed` -> `SeededRandomSource` (the algorithm of the product's `SeededRandom`); `dns` -> map-backed `MapDnsResolver`; `http` -> either a scripted `HttpMessageHandler` or a `SocketsHttpHandler` limited to a named loopback stub; `printSink` -> `CapturingPrintSink`; `timeProvider: fake` -> `FakeTimeProvider` (`Microsoft.Extensions.TimeProvider.Testing`). Absent keys default to a fixed clock (`2026-01-01T00:00:00Z`), seed 42, no DNS, no HTTP. **Never** `SystemClock`/`SystemRandom`. The seams are harness-owned because `OpaNet.Acceptance` runs in BddSuite's load context, which pins JsonSchema.Net 7 and YamlDotNet 16, while the product's closure needs JsonSchema.Net 9 (binary-incompatible) and YamlDotNet 18. The product load context (Stage 2.3) adapts each seam one to one to the product interface and builds `BuiltinServices` there. `HarnessDependencyClosureTests` and MSB3277-as-error in the gate projects keep product assemblies and version conflicts out of the harness output. |
| `ResourceStack` | LIFO `IAsyncDisposable` list with per-entry stop budgets and leak reporting. |
| `RepoPath` | Resolves repository-relative paths (`testdata/...`) and `corpus:<dir>` sources; rejects paths outside the repository. |

### 2.8 `OpaNet.Acceptance.UnitTest` (new)

Two kinds of test, both on the gate:

1. **`AcceptanceGuardTests`** (HD-03, AC-06). It is built in two layers with different proof labels (9.2):
   - **rule functions** (`GuardRules`) take already-loaded documents (in-memory `SuiteDocument`s, catalog and schema
     models, a `StageLedger`) plus `OpaNetExtension.Actions` and the assembly attributes from reflection. They are
     unit-tested on in-memory fixtures with zero file I/O (`in-process`, C4a);
   - the **applied guard** loads the committed catalog, generated schema, suites and `stages.yaml` from the
     checked-out working tree with `SuiteDocument.Load`, `SuiteSchema` and `Validator.File` from the runtime (not by
     shelling out to `suiterun`), then runs the same rules. Reading the checkout makes it `service:repo-tree` (C4b),
     provided by `actions/checkout` on the gate.

   The rules are:
   catalog actions = registered actions = schema actions; every action reached by an `active` case (including
   `beforeEach`/`afterEach` steps) is in `OpaNetActions.Implemented`; every `active` case carries `gate`, `ci-only`
   or `off-gate`, a stage tag, and that stage is `closed` in `stages.yaml`; every case's tags are well-formed (3.1);
   every suite's hooks call `case.begin` first and `case.end` last; no suite has a suite-level `teardown` (AD-2);
   lint with binding check is clean; per-stage owed counts in `stages.yaml` equal the counts derived from tags; the
   assembly has no `Parallelize` attribute (AD-12). It writes the per-stage `pending`/`active` counts (ledger
   cases) to the test log.
   It also builds the **expected expanded-test set** (3.7): from the suites, one `ExpectedCaseRow` per examples row
   (or one per case) of every `active`+`gate` case. From reflection over the generated `Suite_<id>` classes, it
   takes the `ExpectedTrxTest`s carrying both categories. It asserts that, per `(suite, case)`, the number of
   generated methods whose display name is exactly the case name (no examples) or starts with `<case name> [`
   (examples) equals the number of rows, and that no other `active`+`gate` method exists. The set goes into
   `acceptance-expected.json`, attached with `TestContext.AddResultFile`.
2. **Driver and handler tests** (AC-03): per implemented action, its parameters, its error results, its capture
   shape against the catalog, and that `case.end` releases what it created.

### 2.9 Ledger tool (`OpaNet.Acceptance.Cli`, verb `ledger`)

`Program.cs` checks `args[0] == "ledger"` before delegating to `Runner.Run`, so `suiterun lint/list/run` behave as
today. Sub-verbs: `ledger apply --assignments <file>` (H0 one-shot: adds `pending` to every case and the stage tag to
every Cover/Merge case, from a CSV derived from source-plan section 7), `ledger activate <case-id>...` (flips
`pending` to `active`), `ledger check` (the same consistency rules as the guard, for local use) and `ledger report`
(per-suite, per-stage counts in the layout of source-plan table 7.1). Edits are position-based (AD-6).

### 2.10 `OpaNet.TestFixtures` (changed)

| Type | Change | Used by |
| --- | --- | --- |
| `TempDirFixture` | + constructor `TempDirFixture(string? root)`; `root` null keeps today's `Path.GetTempPath()/opanet-tests` | `fixture.workspace`, all `local-fs` cases |
| `LoopbackHttpFixture` | new: Kestrel inside the test process on `127.0.0.1:0` (HTTP or HTTPS with a supplied `X509Certificate2`), port read from `IServerAddressesFeature`, scripted routes (status, headers, body, JSON, `delayMs`, `fault: reset/timeout`), request journal, route replacement | `httpstub.*`, OTLP receiver of `telemetry.listen` |
| `DesignerHostFactory` | moved from `tests/OpaNet.Designer.Host.Tests`, unchanged API (`WebApplicationFactory<Program>`, `ConnectLspAsync`) | `host.*`, existing designer tests |
| `HygieneScanner` | new: scans `.cs` files of every `IsTestProject` and of `OpaNet.Acceptance` for fixed loopback ports, `DateTime.Now`/`UtcNow`, `DateTimeOffset.Now`/`UtcNow`, `Dns.`, `new Random(` without seed, non-loopback literals; allow-list for `LoopbackHttpFixture` and `ServiceSeams` | `TestHygieneTests`, `repo.check` |
| `GoldenComparer` | new, framework-free (no MSTest reference in its code path): `GoldenComparison Compare(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual, IReadOnlyList<GoldenNormalization> normalize)` -> `{ Match, Diff }`; raw byte equality when `normalize` is empty | `golden.compare` (4.2, S3) |
| `ApiSurface` | new: `string Describe(IEnumerable<Type> types)`: one line per public/protected member signature, ordinal-sorted, `\n`-terminated | preservation baselines (9.5) |
| `TestInventory`, `BaselineInfrastructureAttribute` | new: `string Describe(Assembly)`: every `[TestMethod]`/`DataRow` name, ordinal-sorted, excluding classes marked `[BaselineInfrastructure]`; `Missing(baseline, fresh)` for the containment check | `moved-test-inventory` baselines (9.5 "Test inventory rule") |
| `EmbeddedCorpus`, `GoldenSidecar`, `GoldenSet` | unchanged | `fixture.copy corpus:`, `golden.compare` (name resolution and staleness check only) |
| `SnapshotAssert` | unchanged; **not** used by any action handler (it throws MSTest `AssertFailedException` and normalizes CRLF) | existing hand-written tests only |

Moving `DesignerHostFactory` makes `OpaNet.TestFixtures` reference `Microsoft.AspNetCore.Mvc.Testing` and
`OpaNet.Designer.Host`. Every consumer is a `net10.0` test project, so the extra framework reference is harmless;
the move happens first in H4 with the existing designer tests green (regression, C2b) and the `designer-host/`
baselines (behaviour probe, pre-move source, API, test inventory) captured at the merged capture-tooling commit,
which still holds the unmoved factory (preservation,
C2c, 9.5).

### 2.11 `OpaNet.Conformance.Core` (new, AD-11)

Hosts the conformance runner unchanged in behavior, so `conformance.run` and `tests/OpaNet.Conformance` execute
the same code. Adds `source` selection (`corpus` default, `compilecases`, `scheduler`, `authz`) once the extra
testdata is vendored (PG-01) and returns the existing internal `ConformanceSummary` (`FileCount`, `CaseCount`,
`PassCount`, `FailCount`, `ExcludedCount`, `UnsupportedCount`, `InconclusiveCount`, `SkippedCount`,
`ErrorTextCaseCount`, `ErrorTextPassCount`) plus the per-case outcomes. `ConformanceDriver` maps that internal
summary onto the catalog's public capture (S3); the two shapes are deliberately distinct. The move is proven
unchanged by the preservation baselines of 9.5, captured before the move.

### 2.12 Product seams touched

Only one product change is in this story's harness scope: `CliRunContext` (AD-10, interface in 4.4). Everything else
the handlers need already exists (`RegoEngineBuilder`, `PreparedQuery.EvaluateAsync`, `CompilerPipeline`,
`Parser`/`AstLowerer`/`Formatter`, `BundleReader`/`BundleWriter`, `InMemoryStore`, `RegoTelemetry`,
`DesignerHostFactory`). Missing product behavior (bundle signing, `opanet test`, `http.send` caching, builder
options) is **not** stubbed around in the harness: the step fails, and the case belongs to its `PG-*` stage.

### 2.13 CI (`build.yml`)

`build-and-test` keeps its solution-level `dotnet test`, which picks up the two new test projects; the step gains
`--logger trx --results-directory TestResults` and the environment variable
`OPANET_ACCEPTANCE_JOURNAL=TestResults/acceptance-executed.jsonl`. It is followed by
`pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults` (C1c in 9.2). The script checks
**identity**, not cardinality. It fails the job, listing every offending id, unless all of these hold:

1. the executed `CaseKey` journal (one line per `case.begin`, 3.7) equals `acceptance-expected.json
   expectedCaseRows` as a set, with no missing, no unexpected and no duplicate entry;
2. the `(className, testName)` pairs of the acceptance TRX's `UnitTestResult`s (the TRX whose `UnitTest@storage` is
   `OpaNet.Acceptance.MsTest.dll`) equal `expectedTrxTests` as a set, with no missing, no unexpected and no
   duplicate entry;
3. every one of those results has outcome `Passed`, and the TRX `ResultSummary` reports `notExecuted = 0` and
   `failed = 0`;
4. the TRX result count equals the journal line count, and the number of distinct `(suite, case)` in the journal
   equals `ledgerCases`.

Equal counts over a wrong subset fail rules 1 and 2. New job
`acceptance-process` (Release, `ubuntu-latest` and `windows-latest`): restore, build, `dotnet pack` the packable set
into `./packages` (as the Release/ubuntu leg already does), then
`dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest -c Release --filter "TestCategory=active&TestCategory=ci-only" --logger trx`
and upload TRX, the runtime's `results.xml` (`BDD_SUITE_RECORD_PATH`) and tool logs. It is required for merging a PR
that activates a `ci-only` case. `WorkflowGuardTests` asserts the job, its filter and its pack step stay in sync with
the existing pack list.

---

## 3. Data model

### 3.1 Case tag set (in each suite's `tags:`)

Parsed by vocabulary (AD-6). A case's effective tags are its own plus its suite's.

| Field | Vocabulary | Cardinality | Rule |
| --- | --- | --- | --- |
| `catalogId` | `^[A-Z]+-\d{3}$` (`STO-001`) | exactly 1 | First tag; equals the id in the case name prefix |
| `priority` | `p0`, `p1`, `p2` | exactly 1 | |
| `scenarioIds` | `PAR-*`, `E2E-P*` | 0..n | |
| `tier` | `in-process`, `golden`, `local-fs`, `loopback-http`, `designer-host`, `process`, `container` | 1..n | Maps to a proof strategy (9.1) |
| `gating` | `gate`, `ci-only`, `off-gate` | exactly 1 | Selects the runner (AD-8) |
| `coverage` | `existing`, `planned`, `new`, `scope-gated` | 1..2 | |
| `vote` | `cover`, `defer`, `merge`, `out` | exactly 1 | |
| `stage` | `stage-h1` ... `stage-h6`, `stage-pg-NN` | exactly 1 if vote is `cover`/`merge`; 0 otherwise | Appended by `ledger apply` |
| `switch` | `pending`, `active` | exactly 1 | `active` only with a closed stage; `defer`/`out` cases are always `pending` |
| suite tags | `opanet`, `ts_NN`, group, area | inherited | From the suite's `tags:` (already present at `d67d0f7`) |

### 3.2 Stage ledger (`tests/bdd/stages.yaml`)

```yaml
# Machine-readable mirror of docs/test-scenarios/implementation.md section 7 (AD-7).
stages:
  - id: stage-h1
    kind: harness            # harness | product
    status: open             # open | closed
    closedIn: null           # pr-<number> of the closing PR; set in that PR when status becomes closed (pre-merge id)
    needs: [stage-h0]        # stages that must be closed first (section 5.2 of the source plan)
    owes: 29                 # Cover/Merge cases carrying this stage tag
  - id: stage-pg-19
    kind: product
    status: open
    needs: [stage-h3]
    owes: 21
```

| Field | Meaning | Checked by |
| --- | --- | --- |
| `id` | Stage tag value; `stage-h0` and `stage-h7` exist with `owes: 0` | guard: every stage tag used by a case has an entry |
| `kind` | Harness or product stage | informational |
| `status` | `closed` only after the closing rule (source plan 5.1) passed | guard: `active` case => its stage is `closed`; a stage cannot close while a `needs` stage is open |
| `closedIn` | `pr-<number>` of the PR that closes the stage. The PR number exists before merge, so the file is final when the gate runs; the merge SHA (unknown until merge) lives only in the evidence record (3.6) | guard: matches `^pr-[0-9]+$` and is non-null iff `closed` |
| `needs` | Prerequisite stages | guard |
| `owes` | Count of Cover/Merge cases tagged with the stage | guard: equals the tag-derived count, so a move between stages shows in review |

### 3.3 Test-host configuration (`OpaNet.Acceptance.MsTest/bddsuite.tests.yaml`)

```yaml
suites: [ "../../../suites/*.yml" ]
schemaRoot: ../../../schema
extensions: [ OpaNet.Acceptance.OpaNetExtension ]
offlineActions: [ "core.*", "wait", "case.*", "fixture.*", "fs.*", "engine.*", "compile.*", "syntax.*",
                  "conformance.*", "golden.*", "cli.*", "tool.*", "store.*", "bundle.*", "httpstub.*",
                  "host.*", "telemetry.*", "server.*", "container.*", "load.*", "bench.*", "fuzz.*", "repo.*" ]
output: { namespace: OpaNet.Acceptance.Suites }
```

`.csproj` essentials: `TargetFrameworks=net10.0` (C-20 override), `IsTestProject=true`, `IsPackable=false`,
`PackageReference Smartpcr.BddSuite.Testing`, `ProjectReference ../OpaNet.Acceptance`,
`VSTestTestCaseFilter=TestCategory=active&amp;TestCategory=gate`. Fallback if H0 step 4 finds the property ignored
at solution level on either OS: a committed `acceptance.runsettings` with the same filter, referenced through
`RunSettingsFilePath`.

### 3.4 Run and case state

| Entity | Key fields | Lifetime |
| --- | --- | --- |
| `AcceptanceRun` | `RepoRoot`, `PackagesDir`, `FsRoot?` (`OPANET_E2E_FS_ROOT`), `Cases: ConcurrentDictionary<CaseKey, AcceptanceCase>`, `Journal: ExecutionJournal?` (open when `OPANET_ACCEPTANCE_JOURNAL` is set, 3.7) | `Start` to process exit |
| `CaseKey` | `Suite`, `Case`, `ExamplesRow` | value type |
| `AcceptanceCase` | `Key`, `Workspaces: Stack<TempDirFixture>`, `Engines: Dictionary<string, EngineEntry>`, `Stores: Dictionary<string, StoreEntry>`, `Stubs: Dictionary<string, StubEntry>`, `Hosts: Dictionary<string, HostEntry>`, `Listeners: Dictionary<string, TelemetryEntry>`, `BackgroundRuns: Dictionary<string, BackgroundCliRun>`, `Tools: Dictionary<string, ToolInstall>`, `TraceIds: HashSet<ActivityTraceId>`, `Resources: ResourceStack`, `Notes: List<string>` | `case.begin` to `case.end` |
| `EngineEntry` | `Name`, `Engine: RegoEngine?`, `BuildErrors`, `Services: BuiltinServices`, `PrintSink: CapturingPrintSink`, `Options` (echo of honoured options), `Version` (incremented on rebuild under the same name, for swap cases) | until rebuilt, disposed or case end |
| `StoreEntry` | `Name`, `Store: InMemoryStore` (as `IStore`), `OpenTransactions: Dictionary<string, IStoreTransaction>` (from `IStore.BeginRead`/`BeginWrite`; ended by `IStore.Commit` or `Dispose`, which aborts an uncommitted write) | case |
| `StubEntry` | `Name`, `Fixture: LoopbackHttpFixture`, `BaseUrl`, `Routes`, `Journal: IReadOnlyList<RecordedRequest>` | case |
| `HostEntry` | `Name`, `Mode: testServer or process`, `Factory: DesignerHostFactory?`, `Process: Process?`, `BaseAddress`, `Workspace` | case |
| `TelemetryEntry` | `ActivityListener`, `MeterListener`, `Spans`, `Measurements`, `Otlp: LoopbackHttpFixture?` | case |
| `BackgroundCliRun` | `Name`, `Task<int> Exit`, `CancellationTokenSource`, `Output: SynchronizedConsole`, `FakeTime?` | `cli.start` to `cli.stop` or case end |
| `ToolInstall` | `ToolPath`, `Version`, `PackagesDir` | `tool.install` to `tool.uninstall` or case end |

### 3.5 Step inputs and outputs

- **Inputs** are the step map minus the runtime's own keys (`given/when/then/and`, `action`, `captureAs`,
  `asserts`, `timeoutSec`, ...); their names, types and defaults are the catalog's `params`.
- **`ServicesSpec`** (the `services` parameter of `engine.build`, `cli.run`, `cli.start`): `{ clock: ISO-8601,
  seed: int, dns: { host: [ip...] }, http: { stub: <name> } | { routes: [...] }, printSink: bool,
  timeProvider: fake, advanceTimeMs: int }`.
- **Outputs** are `OrderedMap`s with exactly the catalog's capture keys (ID-7). Examples: `engine.build` ->
  `ok, name, errors, errorCount, profile, missingBuiltins`; `engine.eval` -> `defined, value, results, resultCount,
  error, trace, metrics, printOutput, durationMs, traceCounts, builtinCalls, ndCacheEntries`; `cli.run` ->
  `exitCode, stdout, stderr, json`; `cli.stop` -> `stopped, exitCode, elapsedMs`; `case.begin` -> `case` (the
      `CaseKey` as `suite/case[#row]`; also appended to the `ExecutionJournal` when one is open, 3.7); `case.end` ->
      `disposed` (count), `leaks` (list of resource names).
- **Durations** (`durationMs`, `elapsedMs`) are measured with `Stopwatch` for reporting only; no case asserts on a
  wall-clock threshold (NG-8).

### 3.6 Evidence record (AC-08, in the stage PR description)

Written in two phases, because the merge commit does not exist while the PR is under review:

| Phase | Fields | When / where |
| --- | --- | --- |
| Pre-merge (required for approval) | `stage`, `closedIn` (`pr-<number>`, equal to `stages.yaml`), `headSha` (the PR head commit the gate ran on), `nbgvVersion`, `gateRuns[]` (URL per OS/config, on `headSha`), `acceptanceProcessRun?`, `offGateTrx?` (AD-8), `casesActivated[]` (id, suite, result), `pendingByStage{}` (from `ledger report`), `movedCases[]` (id, from, to, reason), `goldenRegenLog?`, `baselineCapture[]` (one entry per move, 9.5: `move`, `dir`, `capturedAtCommit`, files with SHA-256, `reproducedBy` = the reviewer and the passing JSON verdict of `scripts/replay-baseline-capture.ps1`, 9.5), `productDefects[]` (case id, symptom, owning `PG-*`) | PR description, before merge |
| Post-merge (confirmation) | `mergeCommit`, `mainGateRun` (URL of the `build-and-test` push run on `main` for `mergeCommit`) | PR comment by the stage owner after that run finishes. If it fails, a follow-up PR sets the stage back to `open` and its cases back to `pending` |

Nothing in either phase is committed to the repository after merge; `stages.yaml` only carries the pre-merge id.

### 3.7 Expected and executed test sets (C1b, C1c)

| Entity | Key fields | Producer -> consumer |
| --- | --- | --- |
| `AcceptanceExpected` (`acceptance-expected.json`, schema `opanet-acceptance-expected/v1`) | `ledgerCases` (count of `active`+`gate` **ledger cases**), `expectedCaseRows[]`, `expectedTrxTests[]` | `AcceptanceGuardTests` (attached as a TRX result file) -> `verify-acceptance-run.ps1` |
| `ExpectedCaseRow` | `catalogId`, `suite`, `case`, `row` (examples row index from 0, `null` for a case without examples), `stage` | Expanded from the suite YAML: `max(1, examples.Count)` rows per case |
| `ExpectedTrxTest` | `testClass` (`OpaNet.Acceptance.Suites.Suite_<id>`), `displayName` (the TRX `testName`) | Reflection over the generated assembly, filtered to methods with both `active` and `gate` categories |
| `ExecutionJournal` (`acceptance-executed.jsonl`) | one JSON line per `case.begin`: `{ "suite", "case", "row" }` from `ActionRequest.Ref` | `AcceptanceRun` appends and flushes the line under a lock before `case.begin` returns (the assembly is not parallel, AD-12) -> `verify-acceptance-run.ps1` |
| `RunVerification` (script output) | `missing[]`, `unexpected[]`, `duplicates[]` for both sets, `failed[]`, `notExecuted`, `ledgerCases` | `verify-acceptance-run.ps1` -> job log; non-empty lists fail the job |

`expectedCaseRows.Count == expectedTrxTests.Count` is asserted by the guard. `ledgerCases` stays case-based so it can
be compared with `stages.yaml` and section 7; the two expanded sets are what the run is checked against.

---

## 4. Interfaces between components

### 4.1 Suite runtime <-> `OpaNetExtension` (consumed, not changed)

| Direction | Call | Contract OpaNet relies on |
| --- | --- | --- |
| runtime -> extension | `IExtension.Name` = `"opanet"`, `IExtension.Actions` | Sorted `ActionRegistration(name, Func<ActionRequest, object?>)`; 56 entries after H0 (54 + `case.begin`, `case.end`) |
| runtime -> extension | `IExtension.Start(IReadOnlyDictionary<string,string> options)` -> `RunState` | Called once per session before any case; `RunState.State` = `AcceptanceRun` (AD-4) |
| runtime -> handler | `Func<ActionRequest, object?>` | `Step` = the step's parameters; `Ref.Suite/Case/ExamplesRow` = the case; `Cancellation` = step timeout or run cancel; `Note(text)` adds a trace note |
| handler -> runtime | return `OrderedMap` | Published under `captureAs`; assertions run on it |
| handler -> runtime | throw `ActionException.Failed(reason)` | Step error: harness or setup problem (bad parameter, missing `case.begin`, a parameter the product cannot honour) |
| handler -> runtime | throw `ActionException.AssertionFailed(reason)` | Used only by `case.end` (leaks), where the action itself is the check. `golden.compare` never throws on a mismatch: it returns `{ match: false, diff }` and the suite's `gold.match isTrue` assertion fails (4.2) |
| handler -> runtime | any other exception type (including MSTest `AssertFailedException`) | Never escapes a handler: `OpaNetActions` wraps each driver call and rethrows non-`ActionException` exceptions as `ActionException.Failed("<action>: <type>: <message>")`; drivers do not reference MSTest assertion APIs |
| handler -> runtime | throw `ActionException.Skipped(reason)` | **Never** from a handler on an `active` case. `tool.*` without `./packages` is `Failed`, not `Skipped` (ID-3) |
| handler -> runtime | throw `NotImplementedException` | Stubs only; the guard ensures no `active` case can reach one |

### 4.2 Action families -> product and fixture APIs

| Family (stage) | Driver | Calls | Case tier tags served; self-test proof label (9.2) where it differs |
| --- | --- | --- | --- |
| `case.*` (H0) | `AcceptanceRun` | `AcceptanceCase` create / `ResourceStack.DisposeAsync` | all |
| `fixture.workspace/writeFiles/copy/generate`, `fs.*` (H1) | `FileSystemDriver` | `TempDirFixture(root)`, `EmbeddedCorpus.ReadArchive` for `corpus:<dir>`, `RepoPath` for `testdata/...`; `fixture.generate` uses a seeded `System.Random(seed)` owned by the driver | `local-fs`, `in-process`; a `fixture.copy` from `testdata/...` reads the checkout, so it is `service:repo-tree` (C14); `corpus:<dir>` is embedded (`in-process`) |
| `engine.build/eval/inspect/dispose` (H1) | `EngineDriver` | `RegoEngineBuilder` (`WithRegoVersion`, `WithCapabilities`, `WithBuiltinServices`, `AddModule`, `AddBundle`, `AddData`, `AddSchema`, `ConfigureBuiltins`), `RegoEngine.Prepare`, `PreparedQuery.EvaluateAsync(input, EvalOptions, ct)`, `ResultSet`; custom builtins through `IBuiltinRegistryBuilder` | `in-process` |
| `compile.check` (H1) | `CompileDriver` | `CompilerPipeline` | `in-process` |
| `syntax.parse/format` (H1) | `SyntaxDriver` | `Parser`, `AstLowerer`, `Formatter` | `in-process` |
| `conformance.run` (H2) | `ConformanceDriver` | `OpaNet.Conformance.Core`: `ConformanceCorpus`, `FacadeConformanceTarget`, `ConformanceRunner`, `ExclusionsFile`, `ConformanceSummary` | `in-process`, `golden` |
| `golden.compare` (H2) | `GoldenDriver` | `GoldenSet.Load(assembly, kind)` resolves `name` inside embedded `opa-1.23.0/goldens/<kind>/**` and runs the sidecar staleness check; `GoldenComparer.Compare(goldenBytes, actualBytes, normalize)` (2.10) produces the capture `{ match, diff }`. No `SnapshotAssert`, no exception on mismatch | `golden` |
| `cli.run` (H3) | `CliDriver` | `CliApp.Run(args, CliRunContext)` with `StringConsole`, `PhysicalFileSystemView(workspace)` or `InMemoryFileSystemView` | `in-process`, `local-fs`, `golden` |
| `bundle.write/read/sign/applyDelta` (H3) | `BundleDriver` | `BundleWriter`, `BundleReader`, `Bundle`. `BundleManifest` ignores signing today, so until PG-21 ships a product signing/verification/delta API, `bundle.sign`, `bundle.applyDelta` and `bundle.read` with `verificationKey` (and `skipVerify: false`) **fail the step** with `ActionException.Failed("<action>: not supported by OpaNet yet (PG-21)")` (4.7 rule 3). The driver never fabricates an `{ ok: false }` result: only an error raised by `OpaNet.Bundles` itself is captured as product evidence | `in-process`, `local-fs` |
| `fixture.keys/certificates/jwt/patchJson` (H3) | `KeyMaterialDriver` | `RSA`/`ECDsa`/`HMAC`, `CertificateRequest`, `System.Text.Json` (RFC 6902 applied by the driver); material generated per case, never committed | `local-fs` |
| `httpstub.*` (H4) | `HttpStubDriver` | `LoopbackHttpFixture` | `loopback-http` |
| `host.start/request/lsp/stop` (H4) | `HostDriver` | `DesignerHostFactory` (`TestServer`, `CreateClient`, `ConnectLspAsync`); `mode: process` launches `dotnet <OpaNet.Designer.Host.dll> --urls http://127.0.0.1:0` and parses `Now listening on:` | `designer-host`; `process` |
| `telemetry.listen/collect` (H4) | `TelemetryDriver` | `ActivityListener`/`MeterListener` on `RegoTelemetry` sources; OTLP receiver = `LoopbackHttpFixture` route `POST /v1/traces` | `in-process`, `loopback-http` |
| `engine.evalMany` (H4) | `EngineDriver` | `Parallel.ForEachAsync` over `PreparedQuery`, seeded cancellation | `in-process` |
| `store.create/transact/contend` (H4) | `StoreDriver` | `InMemoryStore` through `IStore` (`BeginRead`, `BeginWrite`, `Read`, `Write`, `Commit`) and `IStoreTransaction`; `StoreException` codes captured as data | `in-process` |
| `tool.install/run/uninstall` (H5) | `ToolDriver` | `dotnet tool install --tool-path <ws> --add-source <packages> --configfile <generated offline nuget.config>`; `Process` with redirected streams | `process` |
| `cli.start/output/stop` (H5) | `BackgroundCliDriver` | `CliApp.Run(args, new CliRunContext(console, files) { Cancellation = run.CancellationTokenSource.Token, TimeProvider = fakeTime })` on a `Task`, where `fakeTime` is a `FakeTimeProvider` (4.4) | `in-process`, `local-fs` |
| `fuzz.run` (H5) | `FuzzDriver` | `tests/OpaNet.Fuzz` targets with seeds read from `testdata/fuzz/**` in the checkout | tag `in-process`; proof label `service:repo-tree` (C11r), because the seeds are working-tree files |
| `repo.check` (H5) | `RepositoryCheckDriver` | `HygieneScanner`, `WorkflowGuard` logic, parity map, `exclusions.json` validation, package verification, over checkout files | tags `in-process`, `local-fs`; proof label `service:repo-tree` (C11r); the pure rule functions are `in-process` (C17a) |
| `bench.run` (H5) | `BenchDriver` | `tests/OpaNet.Benchmarks` in-process dry job; report only (NG-8) | `in-process` |
| `server.*`, `container.*`, `load.run` | none | Stubs stay (non-goal) | `process`, `container` (Out cases only) |

### 4.3 Fixture library interfaces (new or changed)

```csharp
namespace OpaNet.TestFixtures;

public sealed class TempDirFixture : IDisposable
{
    public TempDirFixture();                    // unchanged
    public TempDirFixture(string? root);        // new: root ?? Path.GetTempPath()/opanet-tests
}

public sealed class LoopbackHttpFixture : IAsyncDisposable
{
    public static Task<LoopbackHttpFixture> StartAsync(LoopbackHttpOptions options, CancellationToken ct);
    public Uri BaseAddress { get; }                       // http(s)://127.0.0.1:<os-assigned>
    public IReadOnlyList<RecordedRequest> Requests { get; }
    public void ReplaceRoutes(IReadOnlyList<StubRoute> routes);
    public HttpMessageHandler CreateClientHandler();       // trusts only the fixture's test CA
}

public static class HygieneScanner
{
    // Pure rule engine: scans in-memory sources (in-process proof, C17a).
    public static IReadOnlyList<HygieneFinding> ScanSources(IEnumerable<(string Path, string Text)> sources, HygieneOptions options);
    // Repository wrapper: enumerates IsTestProject sources under repoRoot and calls ScanSources (service:repo-tree, C17b).
    public static IReadOnlyList<HygieneFinding> Scan(string repoRoot, HygieneOptions options);
}

public enum GoldenNormalization { Paths, Newlines, Timings, Versions, GeneratedVars, Order }  // catalog `normalize` enum

public sealed record GoldenComparison(bool Match, string Diff);  // Diff: "" on match; else byte offset, line:col, 200-char excerpts

public static class GoldenComparer
{
    // Empty `normalize` => ordinal byte-for-byte equality. Each listed normalization is applied to BOTH sides, in catalog order.
    public static GoldenComparison Compare(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual, IReadOnlyList<GoldenNormalization> normalize);
}

public static class ApiSurface
{
    public static string Describe(IEnumerable<Type> types);   // preservation baselines (9.5)
}
```

`GoldenDriver` encodes a string `actual` as UTF-8 without BOM, exactly as captured (no newline rewriting), and
reads the golden's committed bytes (`testdata/** -text` in `.gitattributes`, so CRLF checkouts do not rewrite
them). A non-string `actual` (map or list) is not a byte-identity claim: it is compared as parsed JSON against the
parsed golden (`order` decides whether array order matters) and the `diff` names the first differing JSON pointer.
Suites that assert "byte-identical to opa" pass a string and no `newlines` normalization.

`OpaNet.Conformance.Core` keeps the moved types' public surface unchanged except for one addition,
`ConformanceCorpus.Load(ConformanceSource source)` with `source` in `corpus`, `compilecases`, `scheduler`, `authz`;
that claim is proven by the `conformance-api` baseline (9.5), not asserted by review.

### 4.4 `CliRunContext` (product seam, AD-10)

The seam is added to the **existing** product API in `src/OpaNet.Cli`: namespace `OpaNet.Rego.Cli` (where
`CliApp`, `ExitCodes`, `IConsole` and `IFileSystemView` already live, `src/OpaNet.Cli/CliApp.cs`), on the existing
`public static class CliApp`.

```csharp
namespace OpaNet.Rego.Cli;

public sealed record CliRunContext(IConsole Console, IFileSystemView Files)
{
    public TextReader? Stdin { get; init; }
    public IReadOnlyDictionary<string, string> Environment { get; init; } = EmptyEnvironment; // never process env in tests
    public BuiltinServices? Services { get; init; }                 // null = BuiltinServices.Default (production)
    public Action<IBuiltinRegistryBuilder>? ConfigureBuiltins { get; init; }
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
    public CancellationToken Cancellation { get; init; }
}

public static class CliApp   // existing class; members below are the change
{
    public static int Run(string[] args, CliRunContext context);                     // new
    public static int Run(string[] args, IConsole console, IFileSystemView files)    // existing signature, now delegates
        => Run(args, new CliRunContext(console, files) { Environment = ProcessEnvironment() });
}
```

Callers set the token through the `Cancellation` property, for example
`new CliRunContext(console, files) { Cancellation = cts.Token, TimeProvider = fakeTime }` (4.2 `cli.start`).

The production entry point (`Program.cs`) keeps reading the real environment through the old overload; only the
acceptance harness and unit tests pass an injected one. A command that has no cancellation point yet observes
`Cancellation` between files; `--watch` (PG-19) is where cancellation becomes load-bearing.

### 4.5 Guard inputs (`AcceptanceGuardTests`)

| Input | Read with | Rule |
| --- | --- | --- |
| `tests/bdd/schema/actions.catalog.yaml` | runtime's catalog loader (`SuiteSchema`) | names = registrations = schema actions |
| `tests/bdd/schema/suite.schema.json` | `SuiteSchema` | regenerated (contains `case.begin`/`case.end`) |
| `tests/bdd/suites/*.yml` | `SuiteDocument.Load`, `Validator.File(... binding check ...)` | tags (3.1), hooks, no suite `teardown`, lint clean |
| `OpaNetExtension.Actions`, `OpaNetActions.Implemented` | reflection on the referenced assembly | active cases reach only implemented actions |
| `tests/bdd/stages.yaml` | YamlDotNet | 3.2 rules |
| `OpaNet.Acceptance.MsTest` assembly attributes | reflection | no `ParallelizeAttribute` (AD-12) |
| Generated `Suite_<id>` methods and their categories/display names | reflection | expanded-test count per `(suite, case)` = examples rows; `acceptance-expected.json` (3.7) |

All file rows are read from the checked-out working tree (`service:repo-tree`, C4b, C1b); the rule functions applied
to them are unit-tested in memory (`in-process`, C4a, C1a).

### 4.6 CI and local invocation contracts

| Runner | Command | Selects |
| --- | --- | --- |
| Gate (`build-and-test`, both OSes, Debug and Release) | `OPANET_ACCEPTANCE_JOURNAL=TestResults/acceptance-executed.jsonl dotnet test OpaNet.sln --logger trx --results-directory TestResults`, then `pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults` | `TestCategory=active&TestCategory=gate` via the project property; the script matches the journal and the acceptance TRX against the expected expanded-test sets of `acceptance-expected.json` by identity (2.13, C1c) |
| `acceptance-process` (both OSes, Release) | `dotnet test <MsTest project> -c Release --filter "TestCategory=active&TestCategory=ci-only"` | every active ci-only case (AD-8); `./packages` packed earlier in the job |
| Off-gate evidence (stage owner) | `dotnet test <MsTest project> --filter "TestCategory=active&TestCategory=off-gate"` | FUZ-019 today; TRX attached to the evidence record |
| One suite / one case (developer) | `--filter "FullyQualifiedName~OpaNet.Acceptance.Suites.Suite_<id>."` or `Name=<case>` | overrides the project filter (global property), including pending cases while working on them |
| Dry run | `BDD_SUITE_DRY_RUN=1 dotnet test ...` or `suiterun run --dry-run` | no handler is called |

### 4.7 Error model inside handlers

1. **Expected product failures are data.** A compile error, an evaluation error, a bundle rejection or a non-zero
   CLI exit is captured (`ok: false`, `errors`, `error`, `exitCode`) and asserted by the suite. The handler does not
   throw.
2. **Harness or setup problems are step errors.** Unknown or mistyped parameter, missing workspace, missing
   `case.begin`, a named engine that does not exist: `ActionException.Failed` with the action name and the case key.
3. **Unsupported parameters are loud.** A declared parameter the product cannot honour yet (for example
   `engine.build interQueryCache` before PG-17) fails the step with `"<action>.<param>: not supported by OpaNet yet
   (<PG-NN>)"`. It is never silently ignored, so a case cannot pass while proving nothing.
4. **Timeouts** come from the runtime (`timeoutSec`, default 600 in the suites) through `ActionRequest.Cancellation`;
   drivers pass that token to every product call and child process.
5. **Cleanup failures** surface in `case.end`, which runs in `afterEach` even after a failed step.

---

## 5. End-to-end sequence flows

### S1. Gate run: `dotnet test OpaNet.sln` with switched-on cases

```
OPANET_ACCEPTANCE_JOURNAL=TestResults/acceptance-executed.jsonl
dotnet test OpaNet.sln --logger trx --results-directory TestResults
  build OpaNet.Acceptance.MsTest
    BddSuiteGenerate: suiterun generate --config bddsuite.tests.yaml
      lint every suite (error => build error)
      write Suite_<id>.g.cs: [TestMethod] per case or examples row, [TestCategory] per tag
  vstest (project property VSTestTestCaseFilter = active & gate)
    [AssemblyInitialize] -> SuiteSession(OpaNetExtension)
       OpaNetExtension.Start(options) -> RunState { State = AcceptanceRun(repoRoot, packagesDir, fsRoot, journal) }
    for each selected [TestMethod] (expanded test):
       [TestInitialize]  beforeEach: case.begin -> AcceptanceRun.Cases[key] = new AcceptanceCase(key)
                                     journal.Append({suite, case, row})
       steps             handlers -> drivers -> OpaNet; captures; asserts (runtime)
       [TestCleanup]     afterEach:  case.end -> ResourceStack disposed LIFO; leaks => fail
       verdict           pass / fail (message from the runtime)
  OpaNet.Acceptance.UnitTest: AcceptanceGuardTests + driver tests (always run)
       guard -> acceptance-expected.json { ledgerCases, expectedCaseRows[], expectedTrxTests[] } (AddResultFile)
pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults
  journal set    == expectedCaseRows   (missing / unexpected / duplicate => fail, ids listed)
  TRX (class, testName) set == expectedTrxTests (missing / unexpected / duplicate => fail, ids listed)
  all Passed, notExecuted = 0, failed = 0; TRX count == journal count; distinct cases == ledgerCases
```

Pending, defer and out cases are filtered out before execution, so the run reports 0 skipped (E2E-P9-01).

### S2. Engine case (STO-001, stage H1, `in-process`)

```
case.begin                        -> AcceptanceCase(storage-and-transactions/sto-001-...)
engine.build name=store data={a:1,b:1}
   StepReader: name, data; ServiceSeams defaults (fixed clock, seed 42, no net)
   EngineDriver: new RegoEngineBuilder().WithBuiltinServices(s).AddData(json).Build()
   EngineEntry("store", v1)       -> { ok: true, name: store, errors: [], errorCount: 0, ... }
engine.eval engine=store query=[data.a, data.b]
   Prepare(query).EvaluateAsync(null, EvalOptions{...}, ct) -> ResultSet
   -> { defined: true, value: [1,1], results: [...], resultCount: 1, ... }
engine.build name=store data={a:2,b:1}   (rebuild: old engine disposed, EngineEntry v2)
engine.eval engine=store query=data.a    -> { value: 2 }
case.end                          -> disposes engines; { disposed: 2, leaks: [] }
```

### S3. Corpus and golden case (stage H2, `in-process` + `golden`)

```
conformance.run categories=[jwtdecodeverify] source=corpus captureAs=conf
   ConformanceDriver -> ConformanceCorpus.Load(corpus)            (embedded in OpaNet.Conformance.Core)
                     -> per case: ConformanceRunner.Run(case, FacadeConformanceTarget, ExclusionsFile)
                     -> internal ConformanceSummary.FromOutcomes(cases, outcomes)   (2.11; not the capture)
   map internal -> catalog capture (actions.catalog.yaml conformance.run.captures):
       fileCount <- FileCount           caseCount <- CaseCount
       pass      <- PassCount           fail      <- FailCount + InconclusiveCount
       excluded  <- ExcludedCount + SkippedCount (upstream skip: true)
       unsupported <- UnsupportedCount
       errorTextCases <- ErrorTextCaseCount   errorTextPass <- ErrorTextPassCount
       failures[]      <- { id, kind: failed|inconclusive, message } per non-passing, non-excluded case
       missingBuiltins <- { builtin: cases blocked }: each unsupported case counted once under every builtin in its
                          ConformanceCaseResult.MissingBuiltins (CaseBuiltins.Referenced minus the supported profile),
                          not only the first one its "unsupported_builtin: <name>" reason names
   -> conf = { fileCount, caseCount, pass, fail, excluded, unsupported, errorTextCases, errorTextPass,
               failures, missingBuiltins }                       (exactly the catalog keys, ID-7)
cli.run args=[fmt, policy.rego] captureAs=fmt
golden.compare kind=fmt name=<golden name> actual=${capture.fmt.stdout} captureAs=gold   (normalize omitted)
   GoldenDriver -> GoldenSet.Load(assembly, fmt): resolve <golden name>; sidecar staleness check
                -> GoldenComparer.Compare(goldenBytes, utf8(actual), [])  raw byte equality, no CRLF folding
   -> gold = { match: true|false, diff }      (no exception on mismatch)
   asserts: gold.match isTrue                  (runtime assertion fails the case on mismatch)
```

Goldens themselves come from S9, never from the gate. An unknown `kind`/`name` or a stale sidecar is a step error
(`ActionException.Failed`), not a mismatch.

### S4. CLI case with files (stage H3, `local-fs`)

```
fixture.workspace                   -> TempDirFixture(root = OPANET_E2E_FS_ROOT ?? temp)
fixture.writeFiles files={policy.rego: ...}
cli.run args=[eval, -d, policy.rego, data.x] env={...} services={clock: ...}
   CliDriver -> CliApp.Run(args, new CliRunContext(new StringConsole(), new PhysicalFileSystemView(ws))
                                 { Environment = env, Services = ServiceSeams(...), Cancellation = request.Cancellation })
   -> { exitCode: 0, stdout, stderr, json }
golden.compare (optional)           -> cli goldens
case.end                            -> workspace deleted (failure to delete fails the case)
```

### S5. Loopback HTTP case (stage H4 harness part; `http.send` cases close in PG-12)

```
httpstub.start name=api routes=[GET /items -> 200 {...}]
   LoopbackHttpFixture.StartAsync(127.0.0.1:0)   -> { url: http://127.0.0.1:<port>, ... }
engine.build services={ http: { stub: api } } builtinPackages=[net]
   ServiceSeams: HttpMessageHandler = fixture.CreateClientHandler() (loopback only)
engine.eval query=http.send(...)
httpstub.requests name=api          -> journal for assertions
case.end                            -> engine, then stub disposed (LIFO)
```

### S6. Designer host case (stage H4, `designer-host`)

```
host.start mode=testServer workspaceRoot=<ws>
   HostDriver -> new DesignerHostFactory(settings: { Workspace:Root = ws })   (no socket)
host.request POST /api/v1/eval {...}  -> { status, headers, body, json }
host.lsp method=textDocument/didOpen ... -> ConnectLspAsync -> JSON-RPC -> { reply, notifications }
host.stop                              -> factory.Dispose; { exited: true }
```

`mode: process` (only in `process`/`ci-only` cases) starts the built host DLL on `127.0.0.1:0`, reads the port from
`Now listening on:`, and kills the PID in `host.stop` or `case.end`.

### S7. Process-tier case (stage H5 / PG-40, CI job `acceptance-process`)

```
job acceptance-process (ubuntu-latest, windows-latest; Release)
  dotnet pack <packable set> -o ./packages ; scripts/verify-packages.ps1
  dotnet test OpaNet.Acceptance.MsTest --filter "TestCategory=active&TestCategory=ci-only"
    case.begin
    tool.install packagesDir=./packages
       ToolDriver: write offline nuget.config (<clear/>, one local source) into ws
                   dotnet tool install OpaNet.Cli --tool-path <ws>/tool --configfile ... --version <newest>
       missing ./packages -> ActionException.Failed("tool.install: ./packages not found; run in acceptance-process")
    tool.run args=[version]          -> Process(<ws>/tool/opanet) -> { exitCode, stdout, stderr }
    case.end                         -> tool.uninstall if still installed; process tree killed if alive
  upload TRX, results.xml (BDD_SUITE_RECORD_PATH), tool logs
```

### S8. Switching a case on (any stage)

```
developer: implement the handler(s) the case reaches; add them to OpaNetActions.Implemented
           dotnet test <MsTest> --filter "Name=<case>"        (runs even while pending)
           suiterun ledger activate <CATALOG-ID>      (pending -> active, position-based edit)
PR:        gate runs it (active & gate) + AcceptanceGuardTests
             - action reached but not in Implemented        -> guard fails
             - stage tag's stage still open in stages.yaml  -> guard fails
           stage-closing PR (pre-merge): stages.yaml status: closed, closedIn: pr-<number>;
                                         evidence record phase 1 (3.6) with headSha + gate run URLs
merge:     build-and-test push run on main for the merge commit
post-merge: stage owner adds evidence phase 2 (mergeCommit, mainGateRun) as a PR comment;
            main run red -> follow-up PR reopens the stage and returns its cases to pending
```

A product stage (`stage-pg-NN`) follows the same flow inside the product PR (ID-9, HD-10); its stage can only close
once the `needs` harness stages are closed.

### S9. Golden regeneration (off-gate, H2)

```
stage owner (machine with opa 1.23.0):
  pwsh scripts/regen-goldens.ps1 -Kind parse,fmt,eval,cli     (refuses unless opa version == 1.23.0)
     new kinds / commands.json entries: cli/parse-errors, cli/compile-errors, eval-profile, eval-missing-input ...
  review diff like code; commit goldens + sidecars
gate: StaleGoldenTests fails if an input changed without regeneration; golden.compare consumes the embedded copies
```

### S10. Failure and leak path

```
step N fails (assertion or ActionException)
  runtime skips the remaining steps, still runs afterEach
  case.end: dispose LIFO; each failure collected; leaks listed
  -> MSTest: test failed with the step's message; cleanup failure appended (TestCleanup)
  no resource leaks into the next case: AcceptanceRun.Cases[key] removed even when disposal throws
```

---

## 6. Cross-cutting concerns

### 6.1 Lifetimes and concurrency

- Every resource is owned by exactly one `AcceptanceCase` and released by `case.end`; nothing is cached across
  cases except immutable embedded data (corpus archive, goldens), which `OpaNet.Conformance.Core` loads once per
  process.
- The acceptance test assembly runs one test at a time (AD-12). Concurrency *inside* a case (`engine.evalMany`,
  `store.contend`) is explicit and seeded.
- Background work (`cli.start`, host processes, stubs) has a stop budget (`cli.stop waitSec`, default 5 s); exceeding
  it is a leak, reported by `case.end`.

### 6.2 Determinism and hermeticity (C-43, G10)

- No handler reads the real clock, DNS or random source; `ServiceSeams` defaults are fixed; `fixture.generate` and
  `engine.evalMany` take a seed (default 42) and record it in the trace (`ActionRequest.Note`).
- Sockets bind `127.0.0.1:0` only (`LoopbackHttpFixture`, host `mode: process`, OTLP receiver). `HygieneScanner`
  enforces this for every test project including the binding.
- `cli.run` and `tool.run` pass only the step's `env` (plus `PATH`, `HOME`/`USERPROFILE`, `DOTNET_*` needed to start
  `dotnet` for `tool.*`), never the full process environment.

### 6.3 Observability of the harness (SLIs first)

The harness itself is a system with an SLO: **100% of `active` cases pass on every gate run** (the closing rule).
Signals, all produced by existing outputs, no new dashboard service:

| SLI | Source | Owner action when it moves |
| --- | --- | --- |
| Active-case pass rate per gate run | TRX of `build-and-test` / `acceptance-process` | Any failure blocks merge; a flaky case returns to `pending` with a recorded reason (source-plan risk table) |
| Pending cases per stage | `AcceptanceGuardTests` log line, `ledger report` | Stage owner; evidence record |
| Acceptance project duration per OS | `dotnet test` timing in TRX | Informational; no threshold (NG-8) |
| Leaks reported by `case.end` | test failure messages | Fix the driver; never suppress |

Product telemetry (spans `rego.compile`, `rego.eval`, metric `opanet.compile.duration`) is asserted by
`telemetry.*` cases, filtered to the case's own trace ids (AD-12).

### 6.4 Security

Keys, certificates and JWTs are generated per case into the workspace (`fixture.keys`, `fixture.certificates`,
`fixture.jwt`) and deleted with it; none is committed. `tool.install` uses a generated `nuget.config` with
`<clear/>` and the local `./packages` source only, so no remote feed is consulted. `RepoPath` refuses paths outside
the repository root; `TempDirFixture.Combine` refuses paths escaping the workspace.

---

## 7. Story increment boundary

The operator prompt asks to follow the source plan. **Operator-pinned (`story-scope`)**: this 21-point story
delivers harness stages H0-H6 plus HD-10 and HD-12, with the **190 harness-owned ledger cases** active and passing.
This boundary is binding for the tech spec, the implementation plan and the e2e scenarios:

| In this story | Not in this story |
| --- | --- |
| H0: test host, tags, `stages.yaml`, `case.*`, guard, hygiene scanner, ledger tool, PR checklist (HD-01, HD-02, HD-03, HD-10) | Product deliverables `PG-*` and their 142 cases (each product stage switches its own cases on, ID-9) |
| H1-H6: all handlers except `server.*`, `container.*`, `load.run`; `OpaNet.Conformance.Core`; `LoopbackHttpFixture`; `DesignerHostFactory` move; `CliRunContext`; goldens PG-34 and fixtures PG-36 / PG-35 seeds the harness needs | H7 (deferred cases; waits for the coverage vote) |
| The 190 harness-owned ledger cases active and passing; `acceptance-process` job (HD-12) | The 287 Out cases and their stub actions |

The 190 is a count of **ledger cases** (catalog ids, as in `stages.yaml owes`). The gate executes **expanded tests**
(one per case, or one per examples row), so the executed test count is larger. The 9.2 C1 rows keep the two
counts apart.

The stage order of source-plan 5.2 sets the delivery sequence inside this boundary, not a way to narrow it: H0
and H1 first; H2/H3/H4/H6 independent of each other; H5 after H3. Every stage closes with its own PR (S8).

---

## 8. Alignment notes for sibling documents

1. **Naming**: `AcceptanceCase` (not `CaseContext`), `AcceptanceRun`, `CaseKey`, drivers in
   `OpaNet.Acceptance.Drivers`, `stages.yaml`, `suiterun ledger` verb. Use these names in the tech spec and
   the implementation plan.
2. **CI filter**: `acceptance-process` selects `active&ci-only`, not `active&ci-only&process` (AD-8; SEC-029 and
   DEP-009 are `local-fs, ci-only`). `e2e-scenarios.md` should include a scenario proving a non-process `ci-only`
   case runs in that job.
3. **TestHygieneTests** must be *created* (H0), not "confirmed" (F-6).
4. **MSTest**: pinned to 3.6.4 by the operator (`mstest-version`, AD-2). No `VersionOverride` and no MSTest upgrade
   in any plan; suites must not declare suite-level `teardown`; a 3.6.4 incompatibility is escalated, not upgraded.
   The only approved exception is the build-time rewrite of AD-14 (`mstest3-generator-blocker`).
5. **`CliRunContext`** is the one product change in harness scope; its unit tests live in `tests/OpaNet.Cli.Tests`.
6. **Tag order**: two tags are appended after the vote; any doc that says "the vote is the last tag" must say "one
   vote tag" instead (AD-6), including `tests/bdd/README.md`.
7. **Counts**: section 7.1 of the source plan remains the authority for owed counts; `stages.yaml` mirrors it and the
   guard keeps them equal.
8. **Proof rows**: use the split rows of 9.2 (C1a/b/c, C2a/b/c, C3a/b, C4a/b, C11/C11r, C17a/b) and the providers
   `service:repo-tree` and `service:vstest-trx`; never label a repository-file or TRX read `in-process`.
9. **Preservation**: for each move (H2 conformance, `testdata/harness-baselines/conformance/`; H4 designer,
   `testdata/harness-baselines/designer-host/`, including the behaviour probe), the implementation plan schedules
   two units of work, in order (9.5):
   - a **capture-tooling PR** (`HarnessBaselineCapture`, `ApiSurface`, `GoldenComparer`, probe; moves nothing)
     merged to `main`;
   - the move PR, whose first commit adds the baselines captured at that merged tooling commit, with
     `capturedAtCommit` = that commit.

   Each directory has its own append-only `baselines.meta.json`. A passing `replay-baseline-capture.ps1` verdict
   from a reviewer is part of the evidence record.
10. **Stage closure**: `stages.yaml` carries `closedIn: pr-<number>`; the merge SHA appears only in the post-merge
   evidence comment (3.6).
11. **`golden.compare`** returns `{ match, diff }` and never throws on a mismatch; byte comparison is raw unless the
   step lists `normalize`. Bundle signing/verification/delta steps fail until PG-21, so those cases stay `pending`.
12. **CLI namespace**: `CliRunContext` lives in `OpaNet.Rego.Cli` beside `CliApp`, and the token property is
   `Cancellation`.
13. **Scope**: H0-H6 plus HD-10/HD-12 and the 190 harness ledger cases are operator-pinned (section 7); no doc
   offers a narrower cut.
14. **Counts vs tests**: "190" and every `stages.yaml` count are ledger cases; gate execution is checked on
   expanded tests by identity (2.2, 3.7, C1b/C1c). E2E scenarios for AC-01 must include an examples-row case and an
   equal-count-wrong-subset negative for `verify-acceptance-run.ps1`.
15. **Off-gate**: FUZ-019 evidence is a manually run TRX attached by the stage owner (operator-pinned, AD-8).

---

## Test & Environment Contract

This is section 9 of this document; its subsections keep the `9.x` numbers that the rest of the document cites.

Gate facts: the gate is `dotnet test OpaNet.sln` plus `npm ci && npm test` in `web/designer`, on `ubuntu-latest`
and `windows-latest`, Debug and Release. It has **no docker, no pre-provisioned services, no `opa` binary, and no
`./packages` folder** (packing happens only in the Release/ubuntu leg and in `acceptance-process`). Package restore
is a build step, not a test-time dependency.

**Label discipline.** `in-process` means zero external I/O: inputs are in-memory values, embedded resources of a
loaded assembly, or reflection over loaded assemblies. Anything that opens a repository file, a temp file, a socket,
a child process or a test-runner artifact carries a `service:*` label naming its provider, even when the provider is
as humble as the checked-out working tree.

### 9.0 Provisioning policy

1. **Nothing pre-exists.** Every dependency a case needs is created by the case (through its actions) and released
   by `case.end`.
2. **Ports are OS-assigned** (`127.0.0.1:0`, read back). No fixed port anywhere.
3. **No non-loopback network at test time**, on the gate or in `acceptance-process`.
4. **Services run inside the test process**, except two child processes allowed only in `ci-only` cases: the packed
   `opanet` tool (`tool.run`) and the designer host in `mode: process`.
5. **Corpus, goldens and preservation baselines are embedded resources** (`Embedded.props`, 9.5); reading them is
   not file-system I/O. Committed files read *from the working tree at test time* (suites, catalog, schema,
   `stages.yaml`, `.cs` sources, `build.yml`, `testdata/integration/**`, `testdata/fuzz/**`) are
   `service:repo-tree`.

### 9.1 Tier tag -> proof strategy

| Case tier tag | Strategy label | How the gate (or named job) provides it |
| --- | --- | --- |
| `in-process` | `in-process` | The test assembly alone; seams from `ServiceSeams` |
| `golden` | `golden` | Embedded `opa-1.23.0/goldens/**` generated off-gate by `opa` 1.23.0 (S9) |
| `local-fs` | `service:local-fs` | `TempDirFixture` under the OS temp dir (or `OPANET_E2E_FS_ROOT`); every OS provides one |
| `loopback-http` | `service:loopback-http` | `LoopbackHttpFixture`: Kestrel in the test process on `127.0.0.1:0`; ships with the SDK |
| `designer-host` | `service:designer-host` | `DesignerHostFactory` on `TestServer`: in-memory, no socket |
| `process` | `service:opanet-tool` / `service:designer-host-process` | **Not on the gate.** CI job `acceptance-process` packs `./packages` in the same job and runs the child process on loopback |
| `container` | never switched on | Out cases only (no docker anywhere) |
| (none) | `lab` | Not used: no `lab-*` environment exists for OpaNet |

Providers used by harness self-tests rather than by case tier tags:

| Strategy label | Provider | How the gate provides it |
| --- | --- | --- |
| `service:repo-tree` | The read-only git working tree of the commit under test, located by `RepoPath` (walks up to `OpaNet.sln`); never written | `actions/checkout@v4` runs before `dotnet test` in `build-and-test` and `acceptance-process`; locally, the developer's clone |
| `service:vstest-trx` | The TRX files written by the gate's own `dotnet test` run (`--logger trx --results-directory TestResults`), the `acceptance-expected.json` result file attached by `AcceptanceGuardTests` via `TestContext.AddResultFile`, and the `acceptance-executed.jsonl` journal written to `OPANET_ACCEPTANCE_JOURNAL` during the same run | Produced by the `dotnet test` step of `build-and-test`; consumed by the next step, `scripts/verify-acceptance-run.ps1` (2.13, 4.6) |

### 9.2 Proof strategy per acceptance area

| # | Acceptance area | Proof strategy | Dependency and how it is provided |
| --- | --- | --- | --- |
| C1a | AC-01 (logic): tag selection (`TagSet.IsGateSelected`); expansion of a ledger case into expanded tests (`max(1, examples.Count)` `ExpectedCaseRow`s, for example 5 for a PAR-002-shaped case, 1 without examples); grouping of generated display names per case (`<case name>` or `<case name> [`); `GuardRules` over in-memory documents | `in-process` | `OpaNet.Acceptance.UnitTest` over in-memory suite models and reflection over the loaded generated `OpaNet.Acceptance.Suites` types. No file read |
| C1b | AC-01 (expected set): from the committed suites, the `expectedCaseRows` (one per examples row of every `active`+`gate` case) and from the generated assembly the `expectedTrxTests`. The guard asserts a 1:1 count per `(suite, case)` and no extra `active`+`gate` method, and records `ledgerCases` separately (case-based, comparable with `stages.yaml`) | `service:repo-tree` | `AcceptanceGuardTests` reads `tests/bdd/suites/*.yml` from the checkout (`actions/checkout`) and attaches `acceptance-expected.json` (3.7) with `TestContext.AddResultFile` |
| C1c | AC-01 (execution identity): the plain `dotnet test OpaNet.sln` executed exactly the expected expanded tests. Journal set = `expectedCaseRows` and TRX `(className, testName)` set = `expectedTrxTests`, each with no missing, unexpected or duplicate entry; all passed; `notExecuted = 0`; TRX count = journal count | `service:vstest-trx` | `build-and-test` step `pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults` after the `--logger trx` test step, which ran with `OPANET_ACCEPTANCE_JOURNAL` set. Its Pester tests in `scripts/tests/` cover the equal-count-wrong-subset, duplicate, missing, unexpected and not-executed cases with sample TRX and journal files under `TestDrive:` (`service:local-fs`) |
| C2a | AC-02 (preservation, conformance move H2): the runner's outcomes and public surface are unchanged | `golden` | Baselines `testdata/harness-baselines/conformance/` (9.5), captured off-gate at the merged capture-tooling commit on `main` (unmoved code plus `HarnessBaselineCapture`), embedded, compared with raw bytes (outcomes, API); the test inventory is compared by containment (every original test still present, 9.5). The compared text is produced from the embedded corpus and reflection (`in-process`) |
| C2b | AC-02 (regression): the existing conformance tests and designer tests still pass after the moves | `in-process` (conformance: embedded corpus) + `service:designer-host` (designer: `TestServer`) | Existing test classes, assertions unchanged, run by the gate. This shows the tests pass; C2a/C2c show behaviour and surface did not change. Never `inline` for the designer part |
| C2c | AC-02 (preservation, `DesignerHostFactory` move H4): behaviour of `ConfigureWebHost` and `ConnectLspAsync`, not only signatures, is unchanged | `golden` compared against text produced with `service:designer-host` + `service:local-fs`; source baseline with `service:repo-tree` | Baselines `testdata/harness-baselines/designer-host/` (9.5), captured at the merged capture-tooling commit on `main` (unmoved factory plus `HarnessBaselineCapture`). The behaviour probe builds the factory on `TestServer` (in memory, no socket) with a `TempDirFixture` web root. The source baseline reads the moved `.cs` file from the checkout. Never `inline` |
| C3a | AC-03: handler/driver unit tests for parameter parsing, error results, capture shape vs catalog, `case.end` cleanup of in-memory resources | `in-process` | `OpaNet.Acceptance.UnitTest`; drivers called directly with fake `ActionRequest`s; catalog shapes taken from the embedded copy of `actions.catalog.yaml` |
| C3b | AC-03: drivers that touch files (`FileSystemDriver`, `CliDriver` with `PhysicalFileSystemView`, `KeyMaterialDriver`) | `service:local-fs` | `TempDirFixture` per test, deleted in cleanup |
| C4a | AC-06 (rules): catalog = registrations = schema set logic; "no active case reaches a stub"; stage rules (3.2); tag grammar (3.1); hook and no-`teardown` rules; no `ParallelizeAttribute` | `in-process` | Rule functions over in-memory documents; `OpaNetExtension.Actions`, `OpaNetActions.Implemented` and assembly attributes by reflection |
| C4b | AC-06 (applied): the same rules over the committed catalog, `suite.schema.json`, `suites/*.yml`, `stages.yaml`; runtime lint clean; pending counts logged | `service:repo-tree` | `AcceptanceGuardTests` reads the checkout (`actions/checkout`), read-only |
| C5 | AC-04, H1 cases (engine, compiler, syntax, fixtures, fs) | `in-process` / `service:local-fs` | Facade in memory; `TempDirFixture` for files |
| C6 | AC-04, H2 cases (corpus, goldens) | `in-process` + `golden` | Embedded corpus in `OpaNet.Conformance.Core`; embedded goldens compared by `GoldenComparer` (raw bytes unless `normalize` is given). Equality with OPA is **only** proven by `golden`, never by running `opa` |
| C7 | AC-04, H3 cases (CLI, bundles, keys) | `in-process` / `service:local-fs` / `golden` | `CliApp.Run(args, CliRunContext)` with `StringConsole`; `PhysicalFileSystemView` over `TempDirFixture`; CLI goldens. Bundle signing/verification/delta cases stay `pending` until PG-21 (4.2) |
| C8 | AC-04, H4 cases: `httpstub.*`, OTLP receiver | `service:loopback-http` | `LoopbackHttpFixture` (in-process Kestrel, `127.0.0.1:0`). Never `inline` |
| C9 | AC-04, H4 cases: `host.*` `mode: testServer` | `service:designer-host` | `DesignerHostFactory` (`TestServer`). Never `inline` |
| C10 | AC-04, H4 cases: telemetry listeners, `engine.evalMany`, `store.*` | `in-process` | `ActivityListener`/`MeterListener`, seeded concurrency, `InMemoryStore` via `IStore` |
| C11 | AC-04, H5 gate cases: `cli.start/output/stop`, `bench.run` | `in-process` / `service:local-fs` | `FakeTimeProvider` + `Cancellation` through `CliRunContext`; `TempDirFixture` when the command reads files |
| C11r | AC-04, H5 gate cases: `fuzz.run` (seeds), `repo.check` | `service:repo-tree` | Seeds from `testdata/fuzz/**` and repository files read from the checkout, read-only |
| C12 | AC-07: `process` and `ci-only` cases (`tool.*`, host `mode: process`, SEC-029, DEP-009, DEP-001) | `service:opanet-tool`, `service:designer-host-process`, `service:local-fs` | **CI job `acceptance-process` only** (both OSes): packs `./packages` in the job, offline `nuget.config`, child processes on loopback. Never on the gate, never `inline` |
| C13 | `off-gate` cases (FUZ-019) | `golden` (off-gate run) | Operator-pinned (`off-gate-runner`): the stage owner runs `--filter active&off-gate` manually and attaches the TRX to the evidence record (AD-8, 3.6). Not a gate dependency |
| C14 | AC-04, H6 cases (integration fixtures) | `service:repo-tree` + `service:local-fs` | Committed `testdata/integration/**` read from the checkout and copied into a `TempDirFixture` with `fixture.copy`; only registered builtins |
| C15 | AC-05: product-stage cases switch on in their `PG-*` PR | per case tier (rows C5-C14) | Same providers; the guard enforces stage closure |
| C16 | AC-08: evidence record per stage | review (not a test) | PR description (phase 1) and PR comment (phase 2), 3.6 |
| C17a | `TestHygieneTests` and `WorkflowGuardTests` rules | `in-process` | `HygieneScanner.ScanSources` over in-memory source strings; workflow rules over an in-memory YAML string |
| C17b | The same rules applied to every test project's `.cs` files and to `.github/workflows/build.yml` (job `acceptance-process`, its filter, the gate's `--logger trx` and `verify-acceptance-run.ps1` step) | `service:repo-tree` | `HygieneScanner.Scan(repoRoot, ...)` and `WorkflowGuardTests` read the checkout, read-only |

No area needs a database, a container or a `lab`. `InMemoryStore` is the only store; there is no embedded-versus-
extension question for any service.

### 9.3 Rules downstream documents must follow

1. Every scenario or criterion carries exactly one strategy label from 9.1/9.2 per proof row and names its provider
   (`TempDirFixture`, `LoopbackHttpFixture`, `DesignerHostFactory`, `actions/checkout` for `service:repo-tree`,
   the gate's TRX for `service:vstest-trx`, `acceptance-process`). A criterion mixing pure logic with file or runner
   I/O is split into an `in-process` row and a `service:*` row (as C1, C3, C4, C17 are).
2. A criterion proven by any `service:*` is never marked `inline`.
3. "Same as OPA" claims are proven by `golden`; the gate never runs `opa`.
4. "Unchanged after the move" (C2a, C2c) is proven by `golden`: the preservation baselines of 9.5, captured from the
   pre-move code before the move commit and compared byte-for-byte afterwards (the test inventory by containment,
   with baseline infrastructure excluded on both sides). For `DesignerHostFactory` that
   includes a behaviour baseline, because an API or test-name snapshot cannot detect a changed `ConfigureWebHost`.
   Running the existing tests after the
   move (C2b) is a separate regression proof and never substitutes for the baselines, because the pre-move code no
   longer exists in the tree once the move lands.
5. No case is `active` unless it passes on its runner; a failing case is `pending`, never skipped, never weakened.
6. Tests target `net10.0` only; MSTest (AD-2) + FluentAssertions for hand-written tests; generated tests use the
   runtime's assertions.

### 9.4 Golden regeneration

Unchanged from the previous story: `scripts/regen-goldens.ps1` requires `opa` 1.23.0, refuses any other version,
writes goldens and SHA-256 sidecars; `StaleGoldenTests` detects stale goldens on the gate. H2 extends its kinds and
`testdata/opa-1.23.0/cli/commands.json` entries; the gate only compares.

### 9.5 Preservation baselines for the moves (C2a)

Two moves in this story relocate code that existing tests depend on, in two independently scheduled PRs: the
conformance runner types (`tests/OpaNet.Conformance` -> `tests/OpaNet.Conformance.Core`, AD-11, move
`H2-conformance-core`) and `DesignerHostFactory` (`tests/OpaNet.Designer.Host.Tests` -> `tests/OpaNet.TestFixtures`,
move `H4-designer-host-factory`). Their preservation is proven by committed goldens captured **before** each move,
each move in its own directory with its own provenance file.

**`testdata/harness-baselines/conformance/`** (captured in the H2 move PR):

| Baseline file | Content (UTF-8, no BOM, `\n` line ends, ordinal-sorted) | Produced from |
| --- | --- | --- |
| `conformance-outcomes.v1.txt` | One line per corpus case `<id>\t<ConformanceOutcomeKind>\t<message>`, then `ConformanceSummary.MetricLines()` | `ConformanceRunner.Run(case, FacadeConformanceTarget, exclusions)` over the whole embedded corpus |
| `conformance-api.v1.txt` | `ApiSurface.Describe(...)` of every type that moves (`ConformanceCase`, `ConformanceCaseLoader`, `ConformanceCorpus`, `ConformanceRunner`, `ConformanceSummary`, `ExclusionsFile`, `IConformanceTarget`, `FacadeConformanceTarget`, `EvaluatorConformanceTarget`, `NotReadyTarget`, `ResultComparer`, `CaseBuiltins`) | Reflection over the pre-move `OpaNet.Conformance` assembly |
| `conformance-api.additions.txt` | The only lines allowed to appear after the move (`ConformanceCorpus.Load(ConformanceSource)`, the `ConformanceSource` enum) | Hand-written in the capture commit, reviewed |
| `moved-test-inventory.v1.txt` | `TestInventory.Describe(assembly)` (9.5 "Test inventory rule"): fully qualified name of every `[TestMethod]` (with `DataRow` display names) in `OpaNet.Conformance`, excluding `[BaselineInfrastructure]` classes | Reflection over the test assembly at `capturedAtCommit` |
| `baselines.meta.json` | Provenance for this directory only (schema below) | Capture tool |

**`testdata/harness-baselines/designer-host/`** (captured in the H4 move PR):

| Baseline file | Content | Produced from |
| --- | --- | --- |
| `designer-host-factory-behavior.v1.txt` | `key\tvalue` lines, ordinal-sorted, paths made relative to the probe's temp root (`<root>`), see the probe below | `DesignerHostBehaviorProbe` run against the pre-move factory |
| `designer-host-factory.premove.cs.txt` | The exact bytes of the pre-move `tests/OpaNet.Designer.Host.Tests/DesignerHostFactory.cs` | Copied by the capture tool |
| `designer-host-factory-api.v1.txt` | `HarnessBaselineCapture.DescribeApi(...)`: `ApiSurface.Describe(...)` of `DesignerHostFactory` and the public types its members expose, with every moved type written as `<ns>.Name` instead of its namespace (types that do not move keep theirs), so the file still compares as raw bytes after the move changes the `namespace` line; `HarnessBaselineTests` calls the same method | Reflection over the pre-move `OpaNet.Designer.Host.Tests` assembly |
| `moved-test-inventory.v1.txt` | `TestInventory.Describe(assembly)`: fully qualified name of every `[TestMethod]` in `OpaNet.Designer.Host.Tests`, excluding `[BaselineInfrastructure]` classes | Reflection over the test assembly at `capturedAtCommit` |
| `baselines.meta.json` | Provenance for this directory only | Capture tool |

**Behaviour probe** (`DesignerHostBehaviorProbe`, in `OpaNet.Designer.Host.Tests`, called by both
`HarnessBaselineCapture` and `HarnessBaselineTests`). It
exercises every branch of `ConfigureWebHost` and `ConnectLspAsync` as they exist today, so a factory that ignores
`settings`, drops `UseWebRoot`, stops pointing the static-web-assets manifest away from the project, applies
`configureTestServices` differently or opens a different socket path produces different text:

| Key | Probe (factory built with all three constructor parameters set to sentinels, `<root>` = a `TempDirFixture`) |
| --- | --- |
| `webRoot` | `IWebHostEnvironment.WebRootPath`, relative to `<root>` (expected `<root>/web`) |
| `staticWebAssets` | host configuration value of `WebHostDefaults.StaticWebAssetsKey` (expected `<root>/web/no.staticwebassets.runtime.json`) |
| `settings.Harness:Sentinel`, `settings.Workspace:Root` | `IConfiguration[...]` for the two in-memory settings passed in `settings` (`s-1`, `<root>/ws`) |
| `services.sentinel` | whether `Services.GetService<BaselineSentinel>()` returns the instance registered by `configureTestServices` (`same-instance`) |
| `static.probe` | status code and SHA-256 of `GET /probe.txt`, a file written into `<root>/web` (`200 <sha>`) |
| `lsp.connect` | `ConnectLspAsync()` result: `WebSocket.State` after connect (`Open`) and after a normal close (`Closed`); the request URI path (`/lsp`) |
| `default.webRootIsProjectWwwroot`, `default.settings.Harness:Sentinel` | a second factory built with no arguments: whether the web root ends in `wwwroot` (`true`) and that the sentinel setting is absent (`<null>`) |

The probe deliberately avoids LSP payloads and product configuration defaults, so a product change to the designer
does not break a move baseline. The source baseline is compared with the moved
`tests/OpaNet.TestFixtures/DesignerHostFactory.cs` after replacing only the `namespace` line and normalising line
endings; any other difference fails.

**Provenance (`baselines.meta.json`, one per directory, append-only)**:

```json
{
  "schema": "opanet-harness-baselines/v1",
  "move": "H4-designer-host-factory",
  "movedPaths": ["tests/OpaNet.Designer.Host.Tests/DesignerHostFactory.cs"],
  "entries": [
    { "file": "designer-host-factory-behavior.v1.txt",
      "capturedAtCommit": "<sha of the merged capture-tooling commit on main; contains the tooling and the unmoved code>",
      "captureTest": "OpaNet.Designer.Host.Tests.HarnessBaselineCapture.CaptureDesignerHostFactoryBaselines",
      "command": "dotnet test tests/OpaNet.Designer.Host.Tests -c Release --filter \"FullyQualifiedName~HarnessBaselineCapture\" --logger \"trx;LogFileName=capture.trx\" --results-directory <out>/trx",
      "environment": { "OPANET_CAPTURE_BASELINES": "<out>/files" },
      "sha256": "<hex>" }
  ]
}
```

Each entry carries its own `capturedAtCommit`, so the H2 and H4 captures, made on different commits weeks apart,
never share or overwrite provenance. A later capture of the same baseline adds a `.v2` file and a new entry; the
existing entry and file are never edited. The evidence record of each move PR lists its directory in
`baselineCapture[]` (3.6).

**Capture tooling and comparison are separate classes, landed in separate PRs**, so the commit a baseline was
captured at always contains the code that captured it:

| Class (per affected test project) | Lands in | Without `OPANET_CAPTURE_BASELINES` (gate) | With `OPANET_CAPTURE_BASELINES=<dir>` (off-gate) |
| --- | --- | --- | --- |
| `HarnessBaselineCapture` (one `[TestMethod]` per move: `CaptureConformanceBaselines`, `CaptureDesignerHostFactoryBaselines`), marked `[BaselineInfrastructure]` | **capture-tooling PR**, before the move PR | Writes every baseline file into a `TempDirFixture`. Asserts each expected file exists and is non-empty, and that two consecutive runs are byte-equal (determinism). No skip and no `Inconclusive` | Writes the same files into `<dir>` |
| `HarnessBaselineTests` (`Compare*`, `InventoryContainsBaseline`, `InfrastructureMarkerIsClosed`, `MetaMatchesFiles`), marked `[BaselineInfrastructure]` | move PR, capture commit | Compares the embedded baselines with fresh output: `GoldenComparer.Compare(..., [])` (raw bytes) for outcome, API, behaviour and source files; the containment rule below for the test inventory | Not affected |

The tooling PR also adds `ApiSurface`, `GoldenComparer` (2.10), `TestInventory`, the `BaselineInfrastructureAttribute`
(class-level, in `OpaNet.TestFixtures`) and `DesignerHostBehaviorProbe`. It changes no moved file.

**Test inventory rule.** The inventory must not change just because the baseline machinery adds its own tests, yet
it must catch a lost or renamed original test:

1. **One filter on both sides.** Capture and comparison call the same `TestInventory.Describe(assembly)`. It lists
   every `[TestMethod]` (and `DataRow` display name) of the assembly, except methods of classes carrying
   `[BaselineInfrastructure]`. `HarnessBaselineCapture` already exists at `C`, and `HarnessBaselineTests` is added
   only afterwards, but both carry the marker. So the inventory at `C` and on every later commit contains original
   tests only.
2. **Containment, not equality.** `InventoryContainsBaseline` fails, listing each name, when any line of
   `moved-test-inventory.v1.txt` is missing from the fresh inventory (a removed, renamed or no longer discovered
   original test). Fresh lines that are not in the baseline (tests added later) are written to the test log and do
   not fail. The raw-byte rule applies to the other baseline files, not to this one.
3. **The marker cannot hide real tests.** `InfrastructureMarkerIsClosed` asserts that the types carrying
   `[BaselineInfrastructure]` in the assembly are exactly `{ HarnessBaselineCapture, HarnessBaselineTests }`.
   Marking an original test class to drop it from the inventory fails the gate.

Unit tests for `TestInventory` (in `OpaNet.Acceptance.UnitTest`, `in-process`, reflection over in-memory sample
types) cover the exclusion and the missing, added and renamed cases.

Lifecycle (per move):

1. **Capture-tooling PR (merged to `main` first).** It adds `HarnessBaselineCapture` and its helpers to the
   still-unmoved test project. Its gate run proves the tooling executes and produces every expected file. Once it
   merges, its commit on `main` is the **capture commit** `C`. `C` is on `main`, so it stays reachable whatever merge
   strategy is used later.
2. **Capture (off-gate, first commit of the move PR, before any file moves).** The move PR branches from a `main`
   commit that contains `C`. The developer checks out `C` exactly (`git worktree add <tmp> C`) and runs the entry's
   `command` with its `environment`. They copy the produced files to `testdata/harness-baselines/<dir>/` and write
   `baselines.meta.json` with `capturedAtCommit = C`. That commit also adds `HarnessBaselineTests` and the embedding.
   `WorkflowGuardTests` asserts no workflow sets `OPANET_CAPTURE_BASELINES`, so the gate can only compare.
3. **Gate on the capture commit.** `HarnessBaselineTests` must pass on the still-unmoved code. Its own methods are
   excluded from the inventory by the marker, so the inventory at the capture commit equals the captured one.
   `HarnessBaselineCapture` keeps passing.
4. **Move commits.** `HarnessBaselineTests` keeps its assertions and must still pass against the moved code: byte for
   byte for the outcome, API (minus `conformance-api.additions.txt`), behaviour and source baselines (namespace line
   replaced in the source), and by containment for the test inventory.
   `HarnessBaselineCapture` moves with the code and stays green.
5. **Afterwards** the baselines stay as permanent regression goldens; changing them needs a new `v2` file, a new
   meta entry (with its own `capturedAtCommit` that contains its capture tooling) and a reviewed reason, like any
   golden.

**Replay (`scripts/replay-baseline-capture.ps1 -Directory testdata/harness-baselines/<dir>`, off-gate).** For each
distinct `capturedAtCommit` in the meta file, the script:

1. requires `C` to be an ancestor of `origin/main` (`git merge-base --is-ancestor`);
2. requires the capture-tooling source to exist at `C` (`git cat-file -e C:<path of HarnessBaselineCapture.cs>`);
3. requires `movedPaths` to be unchanged between `C` and the parent of the move PR's first move commit
   (`git diff --quiet C <pre-move> -- <movedPaths>`), so the capture describes the exact code that moved;
4. requires every entry's `command` to be exactly the recorded shape above (`dotnet test tests/<namespace of its
   captureTest> -c Release --filter "FullyQualifiedName~HarnessBaselineCapture" --logger "trx;LogFileName=capture.trx"
   --results-directory <out>/trx`) and its `environment` to be exactly `{ "OPANET_CAPTURE_BASELINES": "<out>/files" }`.
   The meta file comes from the PR under review, so a command or environment of any other shape (an appended
   statement, `DOTNET_STARTUP_HOOKS`, an MSBuild property variable) would run PR-authored code outside `C`; it fails
   the verdict and is never run. It then runs the recorded `command` and `environment` in a fresh worktree of `C`,
   with `<out>` a new scratch directory;
5. parses `capture.trx` and requires every `captureTest` of those entries to be present, executed and `Passed`,
   with `notExecuted = 0`. A filter that matched nothing (VSTest exits 0 with 0 tests) fails here;
6. requires every `file` of those entries to exist in `<out>/files`, then compares each with the committed file
   (raw bytes) and with its `sha256`;
7. prints a JSON verdict (`commit`, `ancestorOfMain`, `toolingPresent`, `movedPathsUnchanged`, `testsExecuted`,
   `testsPassed`, `filesExpected`, `filesProduced`, `filesMatched`) and removes the worktree.

Any failed check makes the verdict `fail`, and a reviewer cannot record `reproducedBy` from a failed verdict.
Pester tests in `scripts/tests/` cover the TRX and file checks with sample TRX files and directories under
`TestDrive:` (`service:local-fs`): zero tests executed, a missing or failed `captureTest`, a missing file, a byte
mismatch, and a non-ancestor commit using a fixture git repository created in `TestDrive:`.

**What the integrity checks do and do not prove.** `HarnessBaselineTests.MetaMatchesFiles` recomputes each file's
SHA-256 and compares it with its meta entry. That detects **checksum inconsistency** only: a baseline edited without
its meta entry, a truncated file, or a missing entry. It cannot detect a baseline and its recorded hash replaced
together, because both live in the same editable tree. Protection against that replacement comes from outside the
tree:

- **Versioning.** A `.v1` file is never edited; any change is a new `.v2` file plus a new meta entry, visible as an
  added file in review.
- **Review.** The stage PR checklist (HD-02) requires a reviewer sign-off on any change under
  `testdata/harness-baselines/**`.
- **Independent re-capture.** For the move PR, a reviewer other than the author runs the replay script above. It
  checks out `capturedAtCommit`, which contains its own capture tooling, runs the capture tests, and checks they
  executed and that every expected file was produced and matches. The reviewer records the passing JSON verdict as
  `baselineCapture[].reproducedBy` in the evidence record (3.6). This is the only provenance proof, and it is a
  review step, not a gate test.

Strategy labels: the comparison is `golden`. The conformance texts are produced in process from embedded resources
and reflection. The designer behaviour text needs `service:designer-host` (`TestServer`) and `service:local-fs`
(the `TempDirFixture` web root). The source baseline reads the moved file from the checkout (`service:repo-tree`).
The capture step and the replay are off-gate and never a gate dependency. The `HarnessBaselineCapture` smoke run on
the gate uses the same providers as the comparison: in-process plus `service:local-fs` for conformance, and
`service:designer-host` plus `service:local-fs` for the designer.
