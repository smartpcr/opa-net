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
| F-5 | **gap**: the Testing package documents MSTest 4 as its minimum (only because MSTest 3 misattributes a failed `[ClassCleanup]`); the repo pins `MSTest.TestFramework`/`TestAdapter` 3.6.4 and `Directory.Build.props` injects them into every `IsTestProject`. No suite has a suite-level `setup`, `teardown`, `beforeEach` or `afterEach` today. | `smartpcr.bddsuite.testing/0.8.0/README.md`; `Directory.Packages.props`; grep of `tests/bdd/suites` | AD-2: stay on 3.6.4 and forbid suite-level `teardown` by guard; per-case cleanup lives in `afterEach` (`[TestCleanup]`), which MSTest 3 reports correctly. Open question `mstest-version`. |
| F-6 | **gap**: `TestHygieneTests`, which the source plan says "already scans test projects" (ID-6, H0 step 13), does not exist in code; it exists only as a scenario in the previous story's `e2e-scenarios.md`. | `rg -i hygiene` over `*.cs` | AD-9: H0 creates the scanner and the test; `repo.check check: testHygiene` reuses the same scanner. |
| F-7 | **gap**: `CliApp.Run(string[] args, IConsole console, IFileSystemView files)` is the only entry point: no environment, no stdin, no `BuiltinServices`, no custom builtins, no `CancellationToken`. `cli.run` declares `env`, `stdin`, `services`, `customBuiltins`; `cli.start`/`cli.stop` need cancellation. | `src/OpaNet.Cli/CliApp.cs:38`; catalog `cli.*` | AD-10: an additive `CliApp.Run(string[] args, CliRunContext context)` overload (product code, owned by H3, cancellation completed by H5). |
| F-8 | **gap**: 5 suites write `tags:` as a flow sequence wrapped over two lines (API-023, BND-010, CLI-003, SEC-024, CPT-014). | scan of `tests/bdd/suites/*.yml` | AD-6: the tagging tool edits by YAML node position, never by line regex. |
| F-9 | **gap**: three Cover cases are not `gate` and not `process`: SEC-029 (`local-fs, ci-only`), DEP-009 (`local-fs, ci-only`), FUZ-019 (`golden, off-gate`). The source plan's `acceptance-process` filter `active&ci-only&process` would never run SEC-029 or DEP-009, and no runner is defined for `off-gate`. | same scan | AD-8: the CI job filters `active&ci-only`; `off-gate` cases get an explicit manual evidence path. |
| F-10 | The vendored corpus is embedded into the *calling* test assembly through `testdata/opa-1.23.0/Embedded.props`; `EmbeddedCorpus.Load()` uses `Assembly.GetCallingAssembly()`. | `Embedded.props`; `tests/OpaNet.TestFixtures/EmbeddedCorpus.cs` | AD-11: `OpaNet.Conformance.Core` imports `Embedded.props` itself and always reads from `typeof(ConformanceCorpus).Assembly`. |
| F-11 | `TempDirFixture` always roots under `Path.GetTempPath()/opanet-tests`; it does not read `OPANET_E2E_FS_ROOT`, which the catalog's `fixture.workspace` note promises. Story step classes each re-implement that variable. | `tests/OpaNet.TestFixtures/TempDirFixture.cs`; `tests/Steps/**` | `TempDirFixture` gains an optional root (additive constructor); the handler passes `OPANET_E2E_FS_ROOT` when set. |
| F-12 | No test project sets `[assembly: Parallelize]`; MSTest therefore runs one test at a time per assembly. `ActivityListener`/`MeterListener` are process-wide. | grep `Parallelize` | AD-12: the acceptance test assembly stays non-parallel (guarded), and telemetry capture is additionally filtered per case. |
| F-13 | The facade builder offers `WithRegoVersion`, `WithCapabilities`, `WithBuiltinServices`, `AddModule`, `AddBundle`, `AddData`, `AddSchema`, `ConfigureBuiltins`; `EvalOptions` offers `Trace`, `Timeout`, `StrictBuiltinErrors`, `Metrics`, `Now`, `Seed`, `MaxTraceEvents`. `engine.build` also declares `printStatements`, `strict`, `interQueryCache`, `unsafeBuiltins`, `typeCheckAnnotations`. | `src/OpaNet/RegoEngineBuilder.cs`, `src/OpaNet.Runtime/Rego/EvalOptions.cs` | A parameter the product cannot honour fails the step loudly (4.7), which keeps such cases in their product stage (PG-17/PG-18) instead of passing vacuously. |
| F-14 | Tier mix of the Cover/Merge cases (single-line tag scan, 686 of 691): 228 `in-process`, 24 `golden`, 20 `in-process+local-fs+golden`, 18 `local-fs`, 13 more mixing `local-fs`/`golden`/`in-process`, 13 involving `designer-host`, 3 `loopback-http`, 2 `process`; 323 `gate`, 4 `ci-only`, 1 `off-gate`. | same scan | The gate carries almost all proof; only the `process` and `ci-only` slice needs the CI job (section 9). |

### 0.1 Pinned architecture decisions

These refine the source plan's `ID-*` decisions where the code forced a choice. Each is binding on the sibling
documents.

| Id | Decision | Refines | Why |
| --- | --- | --- | --- |
| AD-1 | `Smartpcr.BddSuite` and `Smartpcr.BddSuite.Testing` are both pinned to **0.8.1** in `Directory.Packages.props`. | ID-1 | F-4. One release, one generator, one runtime. |
| AD-2 | The generated tests run on the repository's **MSTest 3.6.4**. Suites may use `beforeEach`/`afterEach` and suite-level `setup`, but **not** suite-level `teardown`; `AcceptanceGuardTests` fails if one appears. All cleanup goes through `case.end` in `afterEach`. If the generated code does not compile or report correctly on 3.6.4 (verified in H0 step 2), the acceptance test project alone moves to MSTest 4 with a CPM `VersionOverride`. | ID-1, ID-4 | F-5. Avoids a repo-wide test framework upgrade inside a test-harness story; the only MSTest 4 benefit (teardown attribution) is designed out. |
| AD-3 | The per-case context type is **`AcceptanceCase`** (namespace `OpaNet.Acceptance.Hosting`). Source-plan prose that says `CaseContext` means this type. | ID-4 | F-3. |
| AD-4 | Run-scoped state is an `AcceptanceRun` returned from `OpaNetExtension.Start(...)` as `RunState.State` and read from `ActionRequest.State`. H0 step 8 verifies the runtime hands that object to every handler; fallback is a process-static `AcceptanceRun.Current` set in `Start`. | ID-4 | F-2. No static mutable state in handlers. |
| AD-5 | A case is identified by **`CaseKey(Suite, Case, ExamplesRow)`** taken from `ActionRequest.Ref`. | ID-4 | Examples rows are separate tests; they must not share engines or workspaces. |
| AD-6 | Tags are parsed **by vocabulary, not position**, and are rewritten only by `opanet-acceptance ledger` (a verb in `OpaNet.Acceptance.Cli`) that locates each `tags` node with `SuiteDocument.At(pointer)` and rewrites that span alone, leaving every other byte of the suite unchanged. The "vote is the last tag" rule in `tests/bdd/README.md` becomes "exactly one vote tag". | ID-2, HD-02 | F-8. Two new tags (stage, switch) are appended after the vote. |
| AD-7 | Stage status lives in a committed, machine-readable **`tests/bdd/stages.yaml`** (3.2). A stage closes by flipping `status: closed` in the PR that satisfies the closing rule. | HD-03, ID-9 | "Every active case's stage is closed" needs a source of truth a test can read. |
| AD-8 | The CI job `acceptance-process` runs `TestCategory=active&TestCategory=ci-only` (all ci-only cases, process or not). `off-gate` cases (today only FUZ-019) are run by the stage owner with `TestCategory=active&TestCategory=off-gate` and the TRX is attached to the stage's evidence record (AC-08). | ID-2, ID-3, HD-12 | F-9. |
| AD-9 | A `HygieneScanner` in `OpaNet.TestFixtures` implements the C-43 scan; `TestHygieneTests` (in `tests/OpaNet.Syntax.Tests`, beside `WorkflowGuardTests`) runs it over every test project on the gate, and `repo.check check: testHygiene` returns its findings. | ID-6 | F-6. |
| AD-10 | `OpaNet.Cli` gains an additive overload `CliApp.Run(string[] args, CliRunContext context)` carrying console, files, stdin, environment, `BuiltinServices`, builtin configuration, `TimeProvider` and `CancellationToken`. The existing overload delegates to it. | HD-06, HD-08 | F-7. `cli.run` must never read the process environment (catalog note). |
| AD-11 | `OpaNet.Conformance.Core` is a non-test library under `tests/OpaNet.Conformance.Core`, imports `Embedded.props`, and reads the corpus from its own assembly. `OpaNet.Conformance` keeps its tests and references it. | ID-5, HD-05 | F-10. |
| AD-12 | `OpaNet.Acceptance.MsTest` never enables MSTest parallelization (guarded). Telemetry handlers additionally keep only spans whose `TraceId` the current `AcceptanceCase` started. | ID-6 | F-12. Process-wide listeners would otherwise see another case's spans. |
| AD-13 | Handlers stay thin: each `OpaNetActions.<Family>.cs` method reads its step with `StepReader`, calls a **driver** class in `OpaNet.Acceptance.Drivers` that owns the product calls, and returns a `CaptureBuilder` result. Drivers are unit tested without the YAML runtime. | ID-7, AC-03 | Keeps handler unit tests cheap and the registration file untouched. |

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
| `tests/OpaNet.Conformance` | changed | `IsTestProject` | Keeps every existing test; references Core | H2 |
| `tests/OpaNet.Designer.Host.Tests` | changed | `IsTestProject` | Uses `DesignerHostFactory` from fixtures | H4 |
| `tests/OpaNet.Syntax.Tests` | changed | `IsTestProject` | + `TestHygieneTests`; `WorkflowGuardTests` learns `acceptance-process` | H0, H5 |
| `tests/OpaNet.Fuzz` | new | library + seeds under `testdata/fuzz` | Seeded fuzz targets with `replay` (PG-35) | H5 |
| `src/OpaNet.Cli` | changed (additive) | product | `CliRunContext` overload (AD-10) | H3, H5 |
| `scripts/regen-goldens.ps1`, `testdata/opa-1.23.0/cli/commands.json` | changed | off-gate tooling | New golden kinds (PG-34) | H2 |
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
committed.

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
| `ServiceSeams` | Translates a step's `services` map into `BuiltinServices(IClock, IRandom, HttpMessageHandler?, IDnsResolver?, IPrintSink?)` and a `FakeTimeProvider`: `clock` -> fixed `IClock`; `seed` -> seeded `IRandom`; `dns` -> map-backed `IDnsResolver`; `http` -> either a scripted `HttpMessageHandler` or a `SocketsHttpHandler` limited to a named loopback stub; `printSink` -> capturing `IPrintSink`; `timeProvider: fake` -> `FakeTimeProvider` (`Microsoft.Extensions.TimeProvider.Testing`). Absent keys default to a fixed clock (`2026-01-01T00:00:00Z`), seed 42, no DNS, no HTTP. **Never** `SystemClock`/`SystemRandom`. |
| `ResourceStack` | LIFO `IAsyncDisposable` list with per-entry stop budgets and leak reporting. |
| `RepoPath` | Resolves repository-relative paths (`testdata/...`) and `corpus:<dir>` sources; rejects paths outside the repository. |

### 2.8 `OpaNet.Acceptance.UnitTest` (new)

Two kinds of test, both on the gate:

1. **`AcceptanceGuardTests`** (HD-03, AC-06), reading the catalog, the generated schema, the suites, `stages.yaml`
   and `OpaNetExtension.Actions` directly (in-process, with `SuiteDocument.Load`, `SuiteSchema` and
   `Validator.File` from the runtime, not by shelling out to `suiterun`):
   catalog actions = registered actions = schema actions; every action reached by an `active` case (including
   `beforeEach`/`afterEach` steps) is in `OpaNetActions.Implemented`; every `active` case carries `gate`, `ci-only`
   or `off-gate`, a stage tag, and that stage is `closed` in `stages.yaml`; every case's tags are well-formed (3.1);
   every suite's hooks call `case.begin` first and `case.end` last; no suite has a suite-level `teardown` (AD-2);
   lint with binding check is clean; per-stage owed counts in `stages.yaml` equal the counts derived from tags; the
   assembly has no `Parallelize` attribute (AD-12). It writes the per-stage `pending`/`active` counts to the test
   log.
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
| `EmbeddedCorpus`, `GoldenSidecar`, `SnapshotAssert` | unchanged | `fixture.copy corpus:`, `golden.compare` |

Moving `DesignerHostFactory` makes `OpaNet.TestFixtures` reference `Microsoft.AspNetCore.Mvc.Testing` and
`OpaNet.Designer.Host`. Every consumer is a `net10.0` test project, so the extra framework reference is harmless;
the move happens first in H4 with the existing designer tests green (source-plan risk table).

### 2.11 `OpaNet.Conformance.Core` (new, AD-11)

Hosts the conformance runner unchanged in behavior, so `conformance.run` and `tests/OpaNet.Conformance` execute
the same code. Adds `source` selection (`corpus` default, `compilecases`, `scheduler`, `authz`) once the extra
testdata is vendored (PG-01) and returns a `ConformanceSummary` (passed, failed, excluded, unsupported, per-category
counts, failing case ids).

### 2.12 Product seams touched

Only one product change is in this story's harness scope: `CliRunContext` (AD-10, interface in 4.4). Everything else
the handlers need already exists (`RegoEngineBuilder`, `PreparedQuery.EvaluateAsync`, `CompilerPipeline`,
`Parser`/`AstLowerer`/`Formatter`, `BundleReader`/`BundleWriter`, `InMemoryStore`, `RegoTelemetry`,
`DesignerHostFactory`). Missing product behavior (bundle signing, `opanet test`, `http.send` caching, builder
options) is **not** stubbed around in the harness: the step fails, and the case belongs to its `PG-*` stage.

### 2.13 CI (`build.yml`)

`build-and-test` is unchanged: its solution-level `dotnet test` picks up the two new test projects. New job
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
    closedBy: null           # commit SHA of the closing PR's merge, set when status becomes closed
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
| `closedBy` | Merge SHA, for the evidence record | guard: non-null iff `closed` |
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
| `AcceptanceRun` | `RepoRoot`, `PackagesDir`, `FsRoot?` (`OPANET_E2E_FS_ROOT`), `Cases: ConcurrentDictionary<CaseKey, AcceptanceCase>` | `Start` to process exit |
| `CaseKey` | `Suite`, `Case`, `ExamplesRow` | value type |
| `AcceptanceCase` | `Key`, `Workspaces: Stack<TempDirFixture>`, `Engines: Dictionary<string, EngineEntry>`, `Stores: Dictionary<string, StoreEntry>`, `Stubs: Dictionary<string, StubEntry>`, `Hosts: Dictionary<string, HostEntry>`, `Listeners: Dictionary<string, TelemetryEntry>`, `BackgroundRuns: Dictionary<string, BackgroundCliRun>`, `Tools: Dictionary<string, ToolInstall>`, `TraceIds: HashSet<ActivityTraceId>`, `Resources: ResourceStack`, `Notes: List<string>` | `case.begin` to `case.end` |
| `EngineEntry` | `Name`, `Engine: RegoEngine?`, `BuildErrors`, `Services: BuiltinServices`, `PrintSink: CapturingPrintSink`, `Options` (echo of honoured options), `Version` (incremented on rebuild under the same name, for swap cases) | until rebuilt, disposed or case end |
| `StoreEntry` | `Name`, `Store: InMemoryStore`, `OpenTransactions: Dictionary<string, ITransaction>` | case |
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
    `CaseKey` as `suite/case[#row]`); `case.end` -> `disposed` (count), `leaks` (list of resource names).
- **Durations** (`durationMs`, `elapsedMs`) are measured with `Stopwatch` for reporting only; no case asserts on a
  wall-clock threshold (NG-8).

### 3.6 Evidence record (AC-08, in the stage PR description)

`stage`, `commit`, `nbgvVersion`, `gateRuns[]` (URL per OS/config), `acceptanceProcessRun?`, `offGateTrx?` (AD-8),
`casesActivated[]` (id, suite, result), `pendingByStage{}` (from `ledger report`), `movedCases[]` (id, from, to,
reason), `goldenRegenLog?`, `productDefects[]` (case id, symptom, owning `PG-*`).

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
| handler -> runtime | throw `ActionException.AssertionFailed(reason)` | Used only by `golden.compare` and `case.end` (leaks), where the action itself is the check |
| handler -> runtime | throw `ActionException.Skipped(reason)` | **Never** from a handler on an `active` case. `tool.*` without `./packages` is `Failed`, not `Skipped` (ID-3) |
| handler -> runtime | throw `NotImplementedException` | Stubs only; the guard ensures no `active` case can reach one |

### 4.2 Action families -> product and fixture APIs

| Family (stage) | Driver | Calls | Tier tags it serves |
| --- | --- | --- | --- |
| `case.*` (H0) | `AcceptanceRun` | `AcceptanceCase` create / `ResourceStack.DisposeAsync` | all |
| `fixture.workspace/writeFiles/copy/generate`, `fs.*` (H1) | `FileSystemDriver` | `TempDirFixture(root)`, `EmbeddedCorpus.ReadArchive` for `corpus:<dir>`, `RepoPath` for `testdata/...`; `fixture.generate` uses a seeded `System.Random(seed)` owned by the driver | `local-fs`, `in-process` |
| `engine.build/eval/inspect/dispose` (H1) | `EngineDriver` | `RegoEngineBuilder` (`WithRegoVersion`, `WithCapabilities`, `WithBuiltinServices`, `AddModule`, `AddBundle`, `AddData`, `AddSchema`, `ConfigureBuiltins`), `RegoEngine.Prepare`, `PreparedQuery.EvaluateAsync(input, EvalOptions, ct)`, `ResultSet`; custom builtins through `IBuiltinRegistryBuilder` | `in-process` |
| `compile.check` (H1) | `CompileDriver` | `CompilerPipeline` | `in-process` |
| `syntax.parse/format` (H1) | `SyntaxDriver` | `Parser`, `AstLowerer`, `Formatter` | `in-process` |
| `conformance.run` (H2) | `ConformanceDriver` | `OpaNet.Conformance.Core`: `ConformanceCorpus`, `FacadeConformanceTarget`, `ConformanceRunner`, `ExclusionsFile`, `ConformanceSummary` | `in-process`, `golden` |
| `golden.compare` (H2) | `GoldenDriver` | `GoldenSidecar`, `SnapshotAssert`, embedded `opa-1.23.0/goldens/**` | `golden` |
| `cli.run` (H3) | `CliDriver` | `CliApp.Run(args, CliRunContext)` with `StringConsole`, `PhysicalFileSystemView(workspace)` or `InMemoryFileSystemView` | `in-process`, `local-fs`, `golden` |
| `bundle.write/read/sign/applyDelta` (H3) | `BundleDriver` | `BundleWriter`, `BundleReader`, `Bundle`; `sign`/`applyDelta`/verification return `{ ok: false, error: { code: "not_supported" } }` until PG-21 | `in-process`, `local-fs` |
| `fixture.keys/certificates/jwt/patchJson` (H3) | `KeyMaterialDriver` | `RSA`/`ECDsa`/`HMAC`, `CertificateRequest`, `System.Text.Json` (RFC 6902 applied by the driver); material generated per case, never committed | `local-fs` |
| `httpstub.*` (H4) | `HttpStubDriver` | `LoopbackHttpFixture` | `loopback-http` |
| `host.start/request/lsp/stop` (H4) | `HostDriver` | `DesignerHostFactory` (`TestServer`, `CreateClient`, `ConnectLspAsync`); `mode: process` launches `dotnet <OpaNet.Designer.Host.dll> --urls http://127.0.0.1:0` and parses `Now listening on:` | `designer-host`; `process` |
| `telemetry.listen/collect` (H4) | `TelemetryDriver` | `ActivityListener`/`MeterListener` on `RegoTelemetry` sources; OTLP receiver = `LoopbackHttpFixture` route `POST /v1/traces` | `in-process`, `loopback-http` |
| `engine.evalMany` (H4) | `EngineDriver` | `Parallel.ForEachAsync` over `PreparedQuery`, seeded cancellation | `in-process` |
| `store.create/transact/contend` (H4) | `StoreDriver` | `InMemoryStore`, `IStore` transactions | `in-process` |
| `tool.install/run/uninstall` (H5) | `ToolDriver` | `dotnet tool install --tool-path <ws> --add-source <packages> --configfile <generated offline nuget.config>`; `Process` with redirected streams | `process` |
| `cli.start/output/stop` (H5) | `BackgroundCliDriver` | `CliApp.Run(args, CliRunContext { CancellationToken, TimeProvider = FakeTimeProvider })` on a `Task` | `in-process`, `local-fs` |
| `fuzz.run` (H5) | `FuzzDriver` | `tests/OpaNet.Fuzz` targets with seeds from `testdata/fuzz` | `in-process` |
| `repo.check` (H5) | `RepositoryCheckDriver` | `HygieneScanner`, `WorkflowGuard` logic, parity map, `exclusions.json` validation, package verification | `in-process`, `local-fs` |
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
    public static IReadOnlyList<HygieneFinding> Scan(string repoRoot, HygieneOptions options);
}
```

`OpaNet.Conformance.Core` keeps the moved types' public surface byte-for-byte except for one addition:
`ConformanceCorpus.Load(ConformanceSource source)` with `source` in `corpus`, `compilecases`, `scheduler`, `authz`.

### 4.4 `CliRunContext` (product seam, AD-10)

```csharp
namespace OpaNet.Cli;

public sealed record CliRunContext(IConsole Console, IFileSystemView Files)
{
    public TextReader? Stdin { get; init; }
    public IReadOnlyDictionary<string, string> Environment { get; init; } = EmptyEnvironment; // never process env in tests
    public BuiltinServices? Services { get; init; }                 // null = BuiltinServices.Default (production)
    public Action<IBuiltinRegistryBuilder>? ConfigureBuiltins { get; init; }
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
    public CancellationToken Cancellation { get; init; }
}

public static int Run(string[] args, CliRunContext context);         // new
public static int Run(string[] args, IConsole console, IFileSystemView files)  // existing, delegates
    => Run(args, new CliRunContext(console, files) { Environment = ProcessEnvironment() });
```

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

### 4.6 CI and local invocation contracts

| Runner | Command | Selects |
| --- | --- | --- |
| Gate (`build-and-test`, both OSes, Debug and Release) | `dotnet test OpaNet.sln` | `TestCategory=active&TestCategory=gate` via the project property |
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
dotnet test OpaNet.sln
  build OpaNet.Acceptance.MsTest
    BddSuiteGenerate: suiterun generate --config bddsuite.tests.yaml
      lint every suite (error => build error)
      write Suite_<id>.g.cs: [TestMethod] per case, [TestCategory] per tag
  vstest (project property VSTestTestCaseFilter = active & gate)
    [AssemblyInitialize] -> SuiteSession(OpaNetExtension)
       OpaNetExtension.Start(options) -> RunState { State = AcceptanceRun(repoRoot, packagesDir, fsRoot) }
    for each selected [TestMethod]:
       [TestInitialize]  beforeEach: case.begin -> AcceptanceRun.Cases[key] = new AcceptanceCase(key)
       steps             handlers -> drivers -> OpaNet; captures; asserts (runtime)
       [TestCleanup]     afterEach:  case.end -> ResourceStack disposed LIFO; leaks => fail
       verdict           pass / fail (message from the runtime)
  OpaNet.Acceptance.UnitTest: AcceptanceGuardTests + driver tests (always run)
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
conformance.run categories=[...] source=corpus
   ConformanceDriver -> ConformanceCorpus.Load(corpus)   (embedded in OpaNet.Conformance.Core)
                     -> ConformanceRunner.Run(FacadeConformanceTarget, cases, ExclusionsFile)
   -> { passed, failed, excluded, unsupported, failingIds[] }
cli.run args=[fmt, ...] / syntax.format ...
golden.compare actual=${fmt.stdout} golden=fmt/<name>
   GoldenDriver -> GoldenSidecar (sha256 of input matches) -> SnapshotAssert byte compare
   mismatch -> ActionException.AssertionFailed(diff head)
```

Goldens themselves come from S9, never from the gate.

### S4. CLI case with files (stage H3, `local-fs`)

```
fixture.workspace                   -> TempDirFixture(root = OPANET_E2E_FS_ROOT ?? temp)
fixture.writeFiles files={policy.rego: ...}
cli.run args=[eval, -d, policy.rego, data.x] env={...} services={clock: ...}
   CliDriver -> CliApp.Run(args, CliRunContext{ StringConsole, PhysicalFileSystemView(ws),
                                               Environment=env, Services=ServiceSeams(...) })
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
           opanet-acceptance ledger activate <CATALOG-ID>      (pending -> active, position-based edit)
PR:        gate runs it (active & gate) + AcceptanceGuardTests
             - action reached but not in Implemented        -> guard fails
             - stage tag's stage still open in stages.yaml  -> guard fails
           stage-closing PR: stages.yaml status: closed, closedBy: <sha>; evidence record (3.6)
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

The operator prompt asks to follow the source plan. This document's components cover the whole harness the plan
describes. The recommended boundary for this 21-point story (open question `story-scope`) is:

| In this story | Not in this story |
| --- | --- |
| H0: test host, tags, `stages.yaml`, `case.*`, guard, hygiene scanner, ledger tool, PR checklist (HD-01, HD-02, HD-03, HD-10) | Product deliverables `PG-*` and their 142 cases (each product stage switches its own cases on, ID-9) |
| H1-H6: all handlers except `server.*`, `container.*`, `load.run`; `OpaNet.Conformance.Core`; `LoopbackHttpFixture`; `DesignerHostFactory` move; `CliRunContext`; goldens PG-34 and fixtures PG-36 / PG-35 seeds the harness needs | H7 (deferred cases; waits for the coverage vote) |
| The 190 harness-owned cases active and passing; `acceptance-process` job (HD-12) | The 287 Out cases and their stub actions |

If the operator narrows the scope, the stage order of source-plan 5.2 is the cut line: H0 and H1 are always first;
H2/H3/H4/H6 are independent of each other; H5 needs H3.

---

## 8. Alignment notes for sibling documents

1. **Naming**: `AcceptanceCase` (not `CaseContext`), `AcceptanceRun`, `CaseKey`, drivers in
   `OpaNet.Acceptance.Drivers`, `stages.yaml`, `opanet-acceptance ledger` verb. Use these names in the tech spec and
   the implementation plan.
2. **CI filter**: `acceptance-process` selects `active&ci-only`, not `active&ci-only&process` (AD-8; SEC-029 and
   DEP-009 are `local-fs, ci-only`). `e2e-scenarios.md` should include a scenario proving a non-process `ci-only`
   case runs in that job.
3. **TestHygieneTests** must be *created* (H0), not "confirmed" (F-6).
4. **MSTest**: no repo-wide MSTest 4 upgrade unless the open question resolves that way; suites must not declare
   suite-level `teardown` (AD-2).
5. **`CliRunContext`** is the one product change in harness scope; its unit tests live in `tests/OpaNet.Cli.Tests`.
6. **Tag order**: two tags are appended after the vote; any doc that says "the vote is the last tag" must say "one
   vote tag" instead (AD-6), including `tests/bdd/README.md`.
7. **Counts**: section 7.1 of the source plan remains the authority for owed counts; `stages.yaml` mirrors it and the
   guard keeps them equal.

---

## 9. Test & Environment Contract

Gate facts: the gate is `dotnet test OpaNet.sln` plus `npm ci && npm test` in `web/designer`, on `ubuntu-latest`
and `windows-latest`, Debug and Release. It has **no docker, no pre-provisioned services, no `opa` binary, and no
`./packages` folder** (packing happens only in the Release/ubuntu leg and in `acceptance-process`). Package restore
is a build step, not a test-time dependency.

### 9.0 Provisioning policy

1. **Nothing pre-exists.** Every dependency a case needs is created by the case (through its actions) and released
   by `case.end`.
2. **Ports are OS-assigned** (`127.0.0.1:0`, read back). No fixed port anywhere.
3. **No non-loopback network at test time**, on the gate or in `acceptance-process`.
4. **Services run inside the test process**, except two child processes allowed only in `ci-only` cases: the packed
   `opanet` tool (`tool.run`) and the designer host in `mode: process`.
5. **Corpus and goldens are embedded resources** (`Embedded.props`); reading them is not file-system I/O.
   Integration fixtures under `testdata/integration` and fuzz seeds under `testdata/fuzz` are read from the
   committed repository tree (`local-fs`).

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

### 9.2 Proof strategy per acceptance area

| # | Acceptance area | Proof strategy | Dependency and how it is provided |
| --- | --- | --- | --- |
| C1 | AC-01: the MsTest project builds, generates one test per case, and a plain `dotnet test OpaNet.sln` runs exactly the `active`+`gate` cases with 0 skipped | `in-process` | Generator runs at build; TRX count compared with the guard's tag-derived count of `active`+`gate` cases. No external I/O beyond the build |
| C2 | AC-02: existing gate stays green through the moves (`OpaNet.Conformance.Core`, `DesignerHostFactory`) | `in-process` + `golden` + `service:designer-host` | Existing tests unchanged in assertions; embedded corpus/goldens; `TestServer`. Never `inline` for the designer part |
| C3 | AC-03: handler/driver unit tests: parameters, error results, capture shape vs catalog, cleanup via `case.end` | `in-process` | `OpaNet.Acceptance.UnitTest`; drivers called directly with fake `ActionRequest`s; file-touching drivers use `TempDirFixture` and are labelled `service:local-fs` |
| C4 | AC-06: catalog = registrations = schema; no active case reaches a stub; active stage closed; tags well-formed; hooks present; no suite `teardown`; no parallelization; lint clean; pending counts logged | `in-process` | Reads committed YAML/JSON from the repository tree and reflects over assemblies; no service |
| C5 | AC-04, H1 cases (engine, compiler, syntax, fixtures, fs) | `in-process` / `service:local-fs` | Facade in memory; `TempDirFixture` for files |
| C6 | AC-04, H2 cases (corpus, goldens) | `in-process` + `golden` | Embedded corpus in `OpaNet.Conformance.Core`; embedded goldens. Equality with OPA is **only** proven by `golden`, never by running `opa` |
| C7 | AC-04, H3 cases (CLI, bundles, keys) | `in-process` / `service:local-fs` / `golden` | `CliApp.Run(args, CliRunContext)` with `StringConsole`; `PhysicalFileSystemView` over `TempDirFixture`; CLI goldens |
| C8 | AC-04, H4 cases: `httpstub.*`, OTLP receiver | `service:loopback-http` | `LoopbackHttpFixture` (in-process Kestrel, `127.0.0.1:0`). Never `inline` |
| C9 | AC-04, H4 cases: `host.*` `mode: testServer` | `service:designer-host` | `DesignerHostFactory` (`TestServer`). Never `inline` |
| C10 | AC-04, H4 cases: telemetry listeners, `engine.evalMany`, `store.*` | `in-process` | `ActivityListener`/`MeterListener`, seeded concurrency, `InMemoryStore` |
| C11 | AC-04, H5 gate cases: `cli.start/output/stop`, `fuzz.run`, `repo.check`, `bench.run` | `in-process` / `service:local-fs` | `FakeTimeProvider` + `CancellationToken` through `CliRunContext`; committed seeds; repository tree read-only |
| C12 | AC-07: `process` and `ci-only` cases (`tool.*`, host `mode: process`, SEC-029, DEP-009, DEP-001) | `service:opanet-tool`, `service:designer-host-process`, `service:local-fs` | **CI job `acceptance-process` only** (both OSes): packs `./packages` in the job, offline `nuget.config`, child processes on loopback. Never on the gate, never `inline` |
| C13 | `off-gate` cases (FUZ-019) | `golden` (off-gate run) | Stage owner runs `--filter active&off-gate`; TRX in the evidence record (AD-8). Not a gate dependency |
| C14 | AC-04, H6 cases (integration fixtures) | `in-process` / `service:local-fs` | Committed `testdata/integration/**`, copied with `fixture.copy`; only registered builtins |
| C15 | AC-05: product-stage cases switch on in their `PG-*` PR | per case tier (rows C5-C13) | Same providers; the guard enforces stage closure |
| C16 | AC-08: evidence record per stage | review (not a test) | PR description fields (3.6) |
| C17 | `TestHygieneTests` (AD-9) and `WorkflowGuardTests` (`acceptance-process` job shape) | `in-process` | Reads source files and `build.yml` from the repository tree |

No area needs a database, a container or a `lab`. `InMemoryStore` is the only store; there is no embedded-versus-
extension question for any service.

### 9.3 Rules downstream documents must follow

1. Every scenario or criterion carries exactly one strategy label from 9.2 and names its fixture
   (`TempDirFixture`, `LoopbackHttpFixture`, `DesignerHostFactory`, `acceptance-process`).
2. A criterion proven by any `service:*` is never marked `inline`.
3. "Same as OPA" claims are proven by `golden`; the gate never runs `opa`.
4. "Unchanged after the move" (C2) is proven by the existing tests running unmodified against the moved code, not by
   new goldens: the pre-move code no longer exists after the move commit, and the existing assertions are the
   preserved specification.
5. No case is `active` unless it passes on its runner; a failing case is `pending`, never skipped, never weakened.
6. Tests target `net10.0` only; MSTest (AD-2) + FluentAssertions for hand-written tests; generated tests use the
   runtime's assertions.

### 9.4 Golden regeneration

Unchanged from the previous story: `scripts/regen-goldens.ps1` requires `opa` 1.23.0, refuses any other version,
writes goldens and SHA-256 sidecars; `StaleGoldenTests` detects stale goldens on the gate. H2 extends its kinds and
`testdata/opa-1.23.0/cli/commands.json` entries; the gate only compares.
