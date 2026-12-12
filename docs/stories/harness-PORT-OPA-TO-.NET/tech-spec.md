# Tech Spec: Port OPA (Rego v2) to .NET with a web UI policy editor

Story: `harness:PORT-OPA-TO-.NET` -- operator prompt: **"port opa to .net and support web ui editor"** (13 points).
Scope input: the operator-uploaded design brief "Rego v2 engine in C# with web policy designer: design and implementation plan" (Dec 3, 2026), referred to below as **the brief**.
Repo baseline read on 2026-12-03 at commit `03f0aaf` (branch `story/harness-PORT-OPA-TO-.NET/plan-tech-spec`).

Document ownership (so the four plan documents do not overlap):

| Document | Owns |
| --- | --- |
| `architecture.md` | Component boundaries, data model, interfaces, sequence flows S1-S8, decisions D1-D12, the Test & Environment Contract (its section 9, acceptance areas A1-A19) |
| **`tech-spec.md` (this file)** | Problem statement, in/out of scope, non-goals, hard constraints (C-ids), contract details delegated by `architecture.md` section 8 (error-code catalog, `BlockEdit` payload schema, package pins), risks (R-ids), cut-line, rollback path |
| `implementation-plan.md` | Phasing, task breakdown, project creation order |
| `e2e-scenarios.md` | Scenario scripts for S1-S8 labelled with A-area proof strategies |

Where this file restates a decision it cites the `architecture.md` id (D*n*, A*n*, S*n*) rather than redefining it. Where it adds a decision, it gives it a C-, R- or K-id that siblings may cite.

---

## 1. Problem statement

### 1.1 What the operator asked for

The prompt has two clauses, and each is a separate deliverable with a separate failure mode:

1. **"port opa to .net"** -- a managed C# implementation of the Rego policy language (parser, compiler, type checker, evaluator, builtins) that a .NET process can embed without shelling out to the Go `opa` binary, without hosting OPA as a sidecar, and without a Wasm runtime. The brief narrows "OPA" to the **language engine plus bundles and tooling**, not the OPA server, and sets **Rego v2** as the default language level (brief, "Summary" and "Rego v2 target"; `architecture.md` D1, D6).
2. **"support web ui editor"** -- a browser-based policy designer in which a **drag-and-drop block canvas and a Monaco text editor edit one Rego source**, with IntelliSense supplied by a C# language server that reuses the same parser and compiler (brief, "Language services" and "Web designer"; `architecture.md` D4, D5).

### 1.2 Why it is a problem today

| Pain | Evidence | Consequence if unsolved |
| --- | --- | --- |
| No managed Rego engine exists in this repo or in the .NET base library | `src/OpaNet/OpaNet.csproj` is an empty SDK project with no source files; `docs/design.md` and `docs/implementation.md` are empty (read 2026-12-03) | .NET hosts must call `opa` over HTTP or a child process, paying a network/process hop per decision and an operational dependency on a Go binary |
| Upstream OPA ships v2 (`and`, `or`, new `not`) only as opt-in | Upstream `DefaultRegoVersion = RegoV1` (`architecture.md` Appendix A, E3); `rego.v2` import since OPA 1.22.0 (E4) | Authors keep writing v1 disjunctions as sibling rule bodies, which a visual editor cannot present as one condition tree |
| Policy authoring is text-only | OPA has no first-party visual editor | Non-specialist authors cannot read or safely change policies; reviewers cannot see "any of / all of / none of" structure at a glance |
| Two notions of "what the policy means" would drift | A browser-side Rego generator would duplicate the parser | Canvas and text disagree; saved policies differ from what was designed. Hence D4: one parser, one compiler, server-side |

### 1.3 The constraint that frames everything

The brief sizes the full target at **42 engineer-months** (four engineers, twelve months). This story is **13 points**. The operator resolved the gap by deciding (`architecture.md` D9, decision `story-increment-scope`, 2026-12-03) that this story delivers a **vertical walking skeleton**: every layer exists end to end and is exercised by tests, but builtins, some LSP features and some designer panels are deferred. Every in/out-of-scope line below follows from that decision. The architecture describes the complete target shape so contracts are fixed once; this spec states which part of that shape is owed **now**.

### 1.4 Problem in two sentences (the readiness test)

A .NET embedder must be able to evaluate a Rego v2 policy in-process with results identical to OPA 1.23.0 for the language core. A policy author must be able to build and edit that same policy in a browser on either a block canvas or a text editor, with the language server as the only component that turns canvas gestures into text.

---

## 2. Success definition for this story

The story is done when all of the following are true on the gate (`dotnet test OpaNet.sln` plus `npm ci && npm test` in `web/designer`, per `architecture.md` section 9):

| # | Outcome | Measured by | Proof area |
| --- | --- | --- | --- |
| G1 | Every module in the vendored OPA 1.23.0 corpus parses at its baseline and prints back byte-identical | Parser round-trip test over the embedded corpus | A1 |
| G2 | AST JSON and `fmt` output equal OPA's for the corpus | Committed goldens from `opa` 1.23.0 | A2, A7 |
| G3 | Every corpus file that imports `rego.v2` passes; v1 vs v2 `not` on identical text differs as upstream specifies | Conformance runner + paired unit tests | A3 |
| G4 | Every corpus case passes, is in `exclusions.json` with reason and owner, or is auto-classified `unsupported_builtin`; the three counts are logged as `conformance.pass_count`, `.excluded_count`, `.unsupported_count` | `tests/OpaNet.Conformance` | A4, A5 |
| G5 | `RegoEngineBuilder -> RegoEngine -> PreparedQuery -> ResultSet` evaluates a v2 policy in-process (S1) | Facade tests | A5, A8 |
| G6 | `opanet eval`, `fmt`, `check`, `parse`, `build` work with OPA-shaped output and exit codes 0/1/2 (and 130 when cancelled) | CLI tests (in-memory and temp-dir) | A12a, A12b |
| G7 | The designer host serves Monaco + canvas over `/lsp`; diagnostics, completion, hover, signature help, formatting, document symbols work on broken and valid files | LSP session tests over in-memory pipes; `TestServer` host tests | A13, A15a |
| G8 | All six drag-and-drop interactions of the brief produce text edits via `rego/applyBlockEdit` only; bytes outside the edited range are unchanged; scope-rule drops are rejected with a reason | Seeded property tests + Vitest | A14, A16 |
| G9 | Run panel evaluates with input and overlays the trace on the canvas | Host eval tests + Vitest | A15a, A16 |
| G10 | No gate test touches the real clock, DNS, non-loopback network, a fixed port, or an `opa` binary | Test & Environment Contract rules 9.0 and 9.2 | all |

Explicitly **not** a success criterion in this story: 100% conformance pass rate (the unsupported-builtin bucket is expected to be large), a performance target (A19 is informational), and Playwright E2E (A17 is CI-only, D10).

---

## 3. In scope (committed in this story)

Scope is the walking skeleton of `architecture.md` section 7. The table restates it with the concrete "done when" for each item, anchored on the clause of the prompt it serves.

| # | Item | Prompt clause | Done when |
| --- | --- | --- | --- |
| S-1 | Solution scaffolding: every project in `architecture.md` 1.2 created under `src/` and `tests/`, added to `OpaNet.sln`, `net10.0` only (D2) | both | `dotnet build OpaNet.sln` succeeds on ubuntu and windows, Debug and Release |
| S-2 | Vendored upstream inputs: `capabilities.json` and `v1/test/cases/testdata/v1` from OPA tag `v1.23.0` under `testdata/opa-1.23.0/`, with `NOTICE` (Apache-2.0) | port | Files embedded as resources; corpus file count logged at test start |
| S-3 | `OpaNet.Syntax`: hand-written lossless parser, v1 and v2 baselines (no v0), AST lowering to the `v1/ast` node set, formatter, AST JSON writer | port | G1, G2 |
| S-4 | `OpaNet.Compiler`: the OPA stages needed to compile every corpus module, including the v2 `not` rewrite stage (`RewriteNegationV2`), type checker with JSON-Schema annotations, rule index with `and`/`or` operand indexing, capabilities loading | port | A4 cases pass or are excluded |
| S-5 | `OpaNet.Runtime`: immutable value model, continuation-passing evaluator with `evalNot`/`evalLogicalAnd`/`evalLogicalOr`, tracer, `InMemoryStore`, the **skeleton builtin set** (`architecture.md` 2.3.1), `Capabilities.Supported` as the default profile (D12) | port | G3, G4, G5 |
| S-6 | Builtin packages `OpaNet.Builtins.{Crypto,Net,GraphQL,JsonSchema}`: projects, `AddXxxBuiltins` extension methods, injection seams; **no builtins registered** | port | Projects build; adding them changes nothing in `Capabilities.Supported` |
| S-7 | `OpaNet.Bundles`: directory and `.tar.gz` read/write; `.manifest` with `rego_version` and `file_rego_versions` | port | A11a, A11b |
| S-8 | `OpaNet` facade (`src/OpaNet`, net462 dropped) and `OpaNet.Cli` (`opanet eval/fmt/check/parse/build`) | port | G5, G6 |
| S-9 | `OpaNet.LanguageServer`: diagnostics, completion, hover, signature help, formatting, document symbols, `rego/blockModel`, `rego/applyBlockEdit`, `rego/schemaTree` | web ui editor | G7, G8 |
| S-10 | `OpaNet.Designer.Host`: `/lsp` WebSocket, `/api/v1/eval`, workspace endpoints, static files, `/healthz`, OTel; loopback only, no auth (D11) | web ui editor | A15a, A15b |
| S-11 | `web/designer`: Monaco shell, canvas rendering every block kind including `code` fallbacks, the six drag-and-drop interactions, inspector, run panel with trace overlay | web ui editor | G8, G9 |
| S-12 | CI: `build.yml` extended with a Node step (`npm ci && npm test` in `web/designer`) and a separate, non-blocking Playwright job (D10) | both | Gate green; Playwright job runs but cannot fail the gate |
| S-13 | Observability: spans and metrics named in `architecture.md` 6.2 | both | A18 |

---

## 4. Out of scope

### 4.1 Deferred to follow-on stories (target architecture, not owed now)

These items are part of the brief's 42 engineer-month target and keep their contracts in `architecture.md`; they are not acceptance criteria of this story.

| Deferred item | Why deferred | Contract that stays fixed |
| --- | --- | --- |
| The remaining OPA 1.23.0 builtins beyond the skeleton set (regex, time, glob, semver, units, uri, uuid, graph, crypto, `io.jwt.*`, X.509, `net.*`, `http.send`, `graphql.*`, `json.*_schema`, the rest of strings and encoding) | Largest exact-match long tail in the brief (strings 26, encoding 19, tokens 17, crypto 15, time 10, regex 8); cannot fit 13 points | `IBuiltinImplementation`, `BuiltinContext` seams; `Capabilities.Supported` grows automatically (2.3.1) |
| 100% conformance and full `want_error` text parity | Depends on the deferred builtins | Conformance runner and `exclusions.json` format |
| `RegoTestRunner`, `opanet test`, coverage, `/api/v1/test`, designer test/coverage UI | Needs a stable evaluator first | `RegoTestRunner.RunAsync` signature (4.1) |
| LSP definition, references, rename, semantic tokens, code actions | Not needed for the canvas round trip | LSP method table (4.4.1) |
| Rule dependency graph (React Flow) | Read-only nicety; React Flow 13 is weeks old (brief) | `graph/` adapter module |
| NuGet publication of every packable project and the `opanet` dotnet tool release | Release engineering, not engine behaviour | Pack step pattern in `build.yml` |
| Bundle signing | Requires crypto builtins | `.signatures.json` slot in bundle reader |
| Performance target and optimisation (static lambdas, pooled frames, interned terms) | Brief: optimise only after conformance | BenchmarkDotNet project exists (A19) |
| Authenticated or shared designer hosting; Git-backed workspace store | D11 makes the host a local single-user tool | `IWorkspaceStore` seam |
| Running the language server in the browser as .NET WebAssembly | Brief: "possible later without changing the client; not in this plan" | Transport-agnostic `LanguageServerSession` |

### 4.2 Excluded from the product line (brief scope table, `architecture.md` D6)

OPA REST server, plugins, decision logs, discovery, the Wasm target, the IR planner, the disk store, partial evaluation (revisit after conformance), Rego v0 and the v0/v1 compatibility mode, multi-user collaboration, and policy deployment. No code, interface or test in this story may assume any of them.

---

## 5. Non-goals

Non-goals are properties the design deliberately does **not** pursue, even where they would be cheap. They are listed so reviewers can reject drift.

| # | Non-goal | Reason |
| --- | --- | --- |
| NG-1 | A Go-to-C# transliteration of `parser.go` | The designer needs a lossless tree with error nodes; OPA's parser does not produce one (brief, "Syntax"). Parse error **codes and messages** still match OPA |
| NG-2 | Defaulting to upstream's v1 baseline | D1: v2 is the default everywhere; the designer only emits v2 |
| NG-3 | Browser-side Rego generation or parsing | D4: the language server is the only component that turns canvas actions into text |
| NG-4 | The canvas as a source of truth or a second persisted format | D5: Rego text is the only stored state; no block JSON is ever saved |
| NG-5 | A canvas that models every Rego construct | Unmodelled constructs become `code` blocks; the canvas never rejects a valid module |
| NG-6 | Idiomatic .NET re-interpretation of Go builtin behaviour (`sprintf` verbs, number formatting, RE2 syntax, Go time layouts) | Results must match OPA; behaviour is ported, not mapped to the nearest .NET API |
| NG-7 | `net462` support for any new or existing assembly | D2; required APIs (`System.Text.Rune`, `RegexOptions.NonBacktracking`, `System.Net.IPNetwork`, `System.Formats.Tar`, ASP.NET Core) do not exist there |
| NG-8 | Performance parity with `opa eval` in this story | No target is set (brief open decision); measured, not gated |
| NG-9 | Running the real `opa` binary on the gate | Gate has no `opa`; equality with OPA is proven by committed goldens only (`architecture.md` 9.2 rule 2) |
| NG-10 | Live collaboration or conflict merge between designer sessions | Etag-guarded saves only (`architecture.md` 6.1) |

---

## 6. Hard constraints

A hard constraint is a rule whose violation fails review regardless of test results. Each has an id, a source, and the mechanism that enforces it.

### 6.1 Language and semantic fidelity

| Id | Constraint | Source | Enforced by |
| --- | --- | --- | --- |
| C-1 | Upstream pin is OPA tag `v1.23.0` (commit `7c0ba9d`) for `capabilities.json` and the conformance corpus. Any re-sync is a reviewed change that renames `testdata/opa-1.23.0` and regenerates goldens off-gate | D3; brief "Pin to OPA 1.23.0 capabilities" | Golden sidecars record `opa` version and input SHA-256; stale-golden test (9.3) |
| C-2 | Baselines are **V1 and V2 only**; **V2 is the default** in `RegoEngineBuilder`, `opanet`, LSP `initialize` and the designer. A V0 request is a configuration error, not a fallback | D1 | `RegoVersion` enum has no `V0`; CLI `--rego-version` accepts `1` or `2` only |
| C-3 | A module becomes v2 by, in precedence order: bundle `file_rego_versions` glob > manifest `rego_version` > in-module `import rego.v2` > engine default. `import rego.v2` and `future.keywords.and`/`.or`/`.not` also upgrade a v1 module, as upstream does | Brief "Rego v2 target"; `architecture.md` 2.5 | A3, A11a |
| C-4 | `and` and `or` are infix control-flow operators: they produce no value, bind nothing visible outside their operand, short-circuit, and yield at most one result. Precedence, tightest first: other expressions, `not`, `and`, `or`, `with` | Brief, upstream `logical.md` | A3; `BlockEditPlanner` scope rule (`scope_binding_in_operand`) |
| C-5 | `and` and `or` are reserved and cannot be rule or variable names under v2 | Upstream `v1/ast/rego_v2.go` | A3 parse-error cases |
| C-6 | The v2 `not` change is a **per-module behaviour switch**, not a syntax flag: the compiler wraps the expansion of a negated composite expression in an implicit body only when the module's baseline is v2. Identical text must evaluate differently at v1 and v2 (S2) | Brief "Design consequences"; upstream `not.md` | Paired V1/V2 tests in `OpaNet.Runtime.Tests` |
| C-7 | `rego_v2` implies `keywords_in_refs` and `template_strings`; no future keywords remain importable at the v2 baseline | Upstream `capabilities.go`, `parser.go` | Parser option tests |
| C-8 | Value ordering is null < boolean < number < string < array < object < set. Numbers keep a 64-bit integer fast path and fall back to arbitrary precision (`BigInteger` plus an in-repo decimal); `double` alone is forbidden for comparison. Strings compare and index by Unicode code point, not UTF-16 unit. Object and set iteration is sorted | Brief "Values" | Value-model unit tests; conformance |
| C-9 | Parse, compile and type error **codes** equal OPA's; **message text** is ported verbatim from the Go code that raises it. Messages are not reworded for .NET style | Brief risk "Error text must match in 250 cases"; `architecture.md` 6.4 | A4 (`want_error_code`, `want_error`, `strict_error`) |
| C-10 | Compiler stage names and order equal `compile.go`; each ported C# file header names its upstream file and the pinned commit | Brief "Compiler"; `architecture.md` 6.5 | Review checklist; `StopAfter(stageName)` uses OPA names |
| C-11 | The formatter prints from the lossless tree and must equal `opa fmt` byte for byte; the AST must equal `opa parse --format json` | Brief "Syntax" | A2, A7 goldens |
| C-12 | Default capabilities are `Capabilities.Supported` = `Opa_1_23_0.Builtins INTERSECT registry.Names`. The engine never advertises (completion, hover, `opanet check`) a builtin it cannot execute. Explicit `WithCapabilities(Capabilities.Opa_1_23_0)` with missing implementations throws at `Build()` | D12; `architecture.md` 2.3.1 | A8 |
| C-13 | Regex builtins, when implemented, use `RegexOptions.NonBacktracking` after RE2 syntax translation; no backtracking regex on policy-supplied patterns | Brief tech stack; `architecture.md` 6.3 | Follow-on A8 row; review |

### 6.2 Platform, build and repository

| Id | Constraint | Source | Enforced by |
| --- | --- | --- | --- |
| C-20 | Every project, including `src/OpaNet` and every test project, sets `<TargetFrameworks>net10.0</TargetFrameworks>` explicitly. Without it, test projects on Windows inherit `net462;net10.0` from `Directory.Build.props` (only `Directory.Build.targets` narrows them on non-Windows) | D2; repo `Directory.Build.props`, `Directory.Build.targets` | CI matrix (windows Debug/Release) |
| C-21 | SDK is pinned by `global.json` to `10.0.100` with `rollForward: latestFeature`; no project may require a preview SDK or .NET 11 features (C# 15 union types are not used; see brief open decision) | Repo `global.json` | CI `setup-dotnet 10.0.x` |
| C-22 | Central Package Management: every package version lives in `Directory.Packages.props`; no `Version=` on `PackageReference` | Repo CLAUDE.md, `ManagePackageVersionsCentrally=true` | Restore fails with NU1008 otherwise |
| C-23 | Repo code style: `this.` qualification (warning), `using` directives inside the namespace (warning), the Microsoft file-header template from `.editorconfig`, camelCase private fields without underscore | Repo `.editorconfig` | Build warnings reviewed; header check in review |
| C-24 | Packable projects set `<IsPackable>true</IsPackable>` and get Nerdbank.GitVersioning automatically; versions come from `version.json` (currently `0.6`), never hard-coded | Repo `Directory.Build.props`, `version.json` | `nbgv` in CI |
| C-25 | Assembly names `OpaNet.*`, root namespace `OpaNet.Rego.*`; public type names from the brief (`RegoEngineBuilder`, `RegoEngine`, `PreparedQuery`, `ResultSet`, `EvalOptions`) | D7 | API review |
| C-26 | The engine libraries (`OpaNet.Syntax`, `.Compiler`, `.Runtime`, `OpaNet`) take **no** package dependency on OpenTelemetry, ASP.NET Core, or logging frameworks; they emit through `System.Diagnostics.ActivitySource` / `Meter` only. Only `OpaNet.Designer.Host` references OpenTelemetry | `architecture.md` 0, 6.2 | Project reference review; A18 |
| C-27 | Dependency arrows point down only (`architecture.md` 1.1); `OpaNet.Syntax` references nothing in the solution; nothing under `src/` references `OpaNet.Designer.Host` or `OpaNet.Cli` | `architecture.md` 1.1 | Project reference review |
| C-28 | `web/designer` is TypeScript `strict`, React, Vite; the lockfile `package-lock.json` is committed and `npm ci` is the only install command used by CI and the gate | Brief tech stack; `architecture.md` 9 | Gate runs `npm ci && npm test` |
| C-29 | `monaco-languageclient` and dnd-kit are each wrapped by exactly one adapter module (`editor/`, `canvas/`); no other module imports them | Brief risk "major versions move fast"; `architecture.md` 2.10 | ESLint `no-restricted-imports` rule |

### 6.3 Test environment (restated from `architecture.md` section 9; not redefined here)

| Id | Constraint |
| --- | --- |
| C-40 | Gate = `dotnet test OpaNet.sln` + `npm ci && npm test` in `web/designer`. No docker, no pre-provisioned service, no `opa` binary, no non-loopback network |
| C-41 | Test framework is MSTest + FluentAssertions (repo-injected), not the brief's xUnit; data-driven conformance uses `[DynamicData]`; designer unit tests use Vitest + jsdom; Playwright is CI-only (D8, D10) |
| C-42 | Corpus, goldens, schemas and test keys are `EmbeddedResource`s; file-system tests use `TempDirFixture`; host tests use `WebApplicationFactory` / `TestServer` (no socket); ports are OS-assigned; property tests use committed seeds |
| C-43 | No test reads the real clock, real DNS, or random source; `IClock`, `IRandom`, `IDnsResolver`, `HttpMessageHandler` are injected through `BuiltinContext` |

### 6.4 Designer and wire contracts

| Id | Constraint | Source |
| --- | --- | --- |
| C-50 | Rego text is the only persisted state; the canvas is recomputed from `rego/blockModel` after every change | D5 |
| C-51 | `rego/applyBlockEdit` is pure: it returns `TextEdit[]` or a typed rejection and never mutates server state. Server state advances only through `textDocument/didChange`, so Monaco undo/redo covers canvas edits | `architecture.md` 4.4.2 |
| C-52 | Canvas edits re-print only the edited expression range; bytes before and after it are identical | Brief "Round-trip rules" |
| C-53 | A canvas edit can never introduce a syntax error: empty operands are written as `__slot_<n>__` placeholders and the planner rejects any edit whose post-parse adds an error node (`would_break_syntax`). The `__slot_` identifier prefix is reserved for the designer | `architecture.md` 3.6.3 |
| C-54 | Iterate and Assign blocks are accepted only directly in a rule body or in a group with `explicitBody = true`; any other drop is rejected with `scope_binding_in_operand` and a human-readable reason | Brief "Blocks"; C-4 |
| C-55 | Wire types in `web/designer/src/lsp/protocol.ts` are generated from the C# records, never hand-written | `architecture.md` 3.6 |
| C-56 | Any valid module renders; unmodelled constructs become `code` blocks; stale and `code` rules are read-only | Brief "Round-trip rules"; `architecture.md` 3.6.3 |

### 6.5 Security and licensing

| Id | Constraint | Source |
| --- | --- | --- |
| C-60 | Designer host binds `127.0.0.1` by default, no authentication, local file-system workspaces | D11 |
| C-61 | Designer evaluation disables `http.send`, `net.lookup_ip_addr` and `opa.runtime` unless `Designer:AllowNetworkBuiltins=true` (no-op in this story because none is registered, but the guard ships with the host) | `architecture.md` 2.8, 6.3 |
| C-62 | Workspace paths are normalised and confined to the workspace root; `..`, absolute paths and symlinks escaping the root are rejected | `architecture.md` 6.3 |
| C-63 | Host limits: body 1 MiB, eval timeout 5 s default / 30 s max, trace cap 50,000 events (truncated flag), max 16 concurrent LSP sessions | `architecture.md` 4.5 |
| C-64 | Vendored OPA files (Apache-2.0) keep their license and a `NOTICE` under `testdata/opa-1.23.0/`; ported Go source files carry an upstream attribution line in addition to the repo header. Whether the repo itself is public is an open decision (brief) and does not change this obligation | `architecture.md` Appendix A, E9 |

---

## 7. Contract details delegated to this spec

`architecture.md` section 8 assigns these details to `tech-spec.md`: exact C# signatures for its sections 4.1 and 4.2 (7.0), the error-code catalog (7.1), the `BlockEdit.payload` schema per `op` (7.2), and package versions (7.3). They refine, and never change, the shapes in `architecture.md` 3.6, 4.1, 4.2, 4.4 and 4.5. Where a refinement is additive (a member or overload `architecture.md` does not list), it is marked `// additive` and listed for alignment in the Iteration Summary.

### 7.0 C# signatures (`architecture.md` 4.1 and 4.2)

Conventions for every signature below: `net10.0`, nullable enabled, file-scoped namespaces with `using` directives inside the namespace (C-23), immutable types are `sealed` and thread-safe. Bodies are omitted; members not shown are `internal`. Field names and shapes follow the authoritative data model in `architecture.md` 3.1-3.5; anything those tables do not list is marked `// additive`.

#### 7.0.0 Type placement (layering rule C-27)

A public type lives in the **lowest assembly whose code constructs or raises it**, so no assembly ever needs a reference upward (`architecture.md` 1.1: Syntax <- Compiler <- Runtime <- OpaNet). The **namespace** is chosen for the embedder, not by assembly: everything an embedder touches on the evaluation path is in `OpaNet.Rego`, whichever assembly defines it. Moving a type between these assemblies therefore never changes a public name.

| Type | Assembly (defined in) | Namespace | Constructed / raised by | Why this assembly |
| --- | --- | --- | --- | --- |
| `RegoVersion`, `Location`, `Diagnostic`, `DiagnosticSeverity`, `RegoException`, `RegoCompileException` | `OpaNet.Syntax` | `OpaNet.Rego` | Parser, compiler, facade | Parser already produces diagnostics; Syntax references nothing |
| `Capabilities`, `BuiltinDescriptor`, `SchemaSet`, `CompiledPolicySet`, `ICompilerStage`, `CompilerPipeline` | `OpaNet.Compiler` | `OpaNet.Rego.Compiler` | Compiler | Type checker needs builtin declarations |
| `EvalOptions`, `TraceLevel`, `ResultSet`, `Result`, `ExprValue`, `EvalMetrics`, `TraceEvent`, `TraceOp` | `OpaNet.Runtime` | `OpaNet.Rego` | **Evaluator** reads options and builds results and trace | The evaluator is in Runtime; the facade only passes these through |
| `RegoEvalException` | `OpaNet.Runtime` | `OpaNet.Rego` | **Evaluator** (conflict, type, builtin errors) and its cancellation path (`eval_cancel_error`) | Runtime must raise it without referencing the facade |
| `RegoConfigurationException` | `OpaNet.Runtime` | `OpaNet.Rego` | `BuiltinRegistry` validation (`opanet_missing_builtins`) | Registry is in Runtime |
| `RegoValue` and subtypes, `IBuiltinImplementation`, `IBuiltinRegistryBuilder`, `BuiltinContext`, `BuiltinServices`, `BuiltinException`, `IRandom`, `IDnsResolver`, `ITracer`, `IStore`, `IStoreTransaction`, `InMemoryStore` | `OpaNet.Runtime` | `OpaNet.Rego.Runtime` | Runtime, builtin packages | Extension seams for builtin authors |
| `RegoEngineBuilder`, `RegoEngine`, `PreparedQuery`, `RegoTestRunner` | `OpaNet` | `OpaNet.Rego` | Facade | Only types that need every engine assembly |

#### 7.0.1 Shared primitives (assembly `OpaNet.Syntax`, namespace `OpaNet.Rego`) -- `architecture.md` 3.1

```csharp
namespace OpaNet.Rego;

using OpaNet.Rego.Syntax;

public enum RegoVersion { V1 = 1, V2 = 2 }                    // no V0 (C-2)

public enum DiagnosticSeverity { Error, Warning, Information }

// Matches OPA JSON "location": Row and Col are 1-based, Col counts code points (runes); Text is the source text of the node.
public sealed record Location(string File, int Row, int Col, int Offset, string Text);

public sealed record Diagnostic(string Code, string Message, Location? Location, DiagnosticSeverity Severity,
                                TextSpan? Span = null);       // Span: UTF-16 internal coordinates (LSP ranges)

public abstract class RegoException : Exception
{
    protected RegoException(string code, string message, Exception? inner = null);
    public string Code { get; }                                // catalog code from 7.1
}

public sealed class RegoCompileException : RegoException
{
    public RegoCompileException(IReadOnlyList<Diagnostic> errors);   // Code = Errors[0].Code
    public IReadOnlyList<Diagnostic> Errors { get; }
}
```

#### 7.0.2 Facade (assembly `OpaNet`, namespace `OpaNet.Rego`) -- refines `architecture.md` 4.1

```csharp
namespace OpaNet.Rego;

using System.Text.Json;
using OpaNet.Rego.Bundles;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Runtime;

public sealed class RegoEngineBuilder
{
    public RegoEngineBuilder();
    public RegoEngineBuilder WithRegoVersion(RegoVersion version);                 // default V2
    public RegoEngineBuilder WithCapabilities(Capabilities capabilities);          // default Capabilities.Supported
    public RegoEngineBuilder WithBuiltinServices(BuiltinServices services);        // additive: default clock/RNG/network seams (C-43)
    public RegoEngineBuilder AddModule(string path, string text);
    public RegoEngineBuilder AddBundle(Bundle bundle);
    public RegoEngineBuilder AddData(JsonDocument data, string? path = null);      // path "a/b" mounts at data.a.b
    public RegoEngineBuilder AddSchema(string reference, JsonDocument schema);     // reference as in OPA schema annotations, e.g. "input"
    public RegoEngineBuilder ConfigureBuiltins(Action<IBuiltinRegistryBuilder> configure);
    public RegoEngine Build();   // throws RegoCompileException; RegoConfigurationException (7.0.4)
}

public sealed class RegoEngine
{
    public CompiledPolicySet Policy { get; }
    public RegoVersion DefaultRegoVersion { get; }                                 // additive
    public Capabilities Capabilities { get; }                                      // additive: the resolved profile, never the Supported sentinel
    public PreparedQuery Prepare(string query);                                    // throws RegoCompileException
}

public sealed class PreparedQuery                                                  // architecture 3.4: Query, Policy, Store, Builtins; immutable
{
    public string Query { get; }                                                   // additive: original query text
    public CompiledPolicySet Policy { get; }
    public Task<ResultSet> EvaluateAsync(JsonDocument? input = null, EvalOptions? options = null,
                                         CancellationToken cancellationToken = default);
    public Task<ResultSet> EvaluateAsync(RegoValue? input, EvalOptions? options = null,
                                         CancellationToken cancellationToken = default);
    // Throws RegoEvalException (defined in OpaNet.Runtime, 7.0.4) exactly as the evaluator raised it; the facade
    // never wraps or re-creates it. OperationCanceledException is never surfaced: it becomes eval_cancel_error.
}

public static class RegoTestRunner                              // FOLLOW-ON (section 4.1); signature fixed now
{
    public static Task<TestReport> RunAsync(RegoEngine engine, TestRunOptions options, CancellationToken cancellationToken);
}
```

#### 7.0.3 Syntax and compiler seams (`architecture.md` 4.2)

```csharp
// assembly OpaNet.Syntax
namespace OpaNet.Rego.Syntax;

public readonly record struct TextSpan(int Start, int Length);  // UTF-16 offsets (architecture 3.1)

public sealed record ParserOptions(RegoVersion Baseline = RegoVersion.V2, bool ProcessAnnotations = true,
                                   IReadOnlySet<string>? Features = null);         // null = all OPA 1.23.0 features (C-7)

public interface IRegoParser
{
    SyntaxTree Parse(SourceText text, ParserOptions options);  // never throws; diagnostics on SyntaxTree.Diagnostics
}

public readonly record struct LoweringResult(Module? Module, IReadOnlyList<Diagnostic> Diagnostics);

public interface IAstLowerer
{
    LoweringResult Lower(SyntaxTree tree);                      // rules containing error nodes are dropped, others lowered
}

public static class Formatter
{
    public static string Format(SyntaxTree tree);                                   // opa fmt bytes (C-11)
    public static IReadOnlyList<TextChange> FormatRange(SyntaxTree tree, TextSpan span); // used by BlockEditPlanner (C-52)
}

// assembly OpaNet.Compiler
namespace OpaNet.Rego.Compiler;

public interface ICompilerStage
{
    string Name { get; }                                        // OPA stage name, e.g. "CheckTypes" (C-10)
    void Run(CompilerContext context);                          // records errors on context; never throws for policy errors
}

public sealed class CompilerPipeline
{
    public static CompilerPipeline CreateDefault(Capabilities capabilities, SchemaSet schemas);
    public IReadOnlyList<string> StageNames { get; }
    public CompileResult Run(IReadOnlyList<Module> modules, string? stopAfter = null); // stopAfter: "CheckTypes" for LSP
}

public sealed record CompileResult(CompiledPolicySet? Policy, IReadOnlyList<Diagnostic> Errors, TypeEnvironment Types);

public sealed record BuiltinDescriptor(string Name, FunctionType Decl, bool Nondeterministic,
                                       IReadOnlyList<string> Categories, string? Description, string? Infix);

public sealed class Capabilities                                // architecture 3.4
{
    public static Capabilities Opa_1_23_0 { get; }              // vendored capabilities.json verbatim
    public static Capabilities Supported { get; }               // sentinel; resolved at Build() to Opa_1_23_0 INTERSECT registry (C-12)
    public static Capabilities Load(Stream capabilitiesJson);
    public IReadOnlyList<BuiltinDescriptor> Builtins { get; }
    public IReadOnlySet<string> Features { get; }
    public IReadOnlyList<string> FutureKeywords { get; }
    public IReadOnlyList<string>? AllowNet { get; }             // null = unrestricted, as OPA
}

public sealed class SchemaSet                                   // architecture 3.4: Map<Ref, JsonSchema>; JsonSchema.Net-backed (7.3)
{
    public static SchemaSet Empty { get; }
    public SchemaSet Add(string reference, JsonDocument schema); // validates the schema document; throws RegoCompileException(rego_type_error) if invalid
}
```

#### 7.0.4 Runtime: evaluation contract and seams (assembly `OpaNet.Runtime`) -- `architecture.md` 3.3, 3.4

The first block is the public evaluation contract. It is defined in `OpaNet.Runtime` because the evaluator constructs and raises every type in it (7.0.0), and it uses namespace `OpaNet.Rego` so embedders see one namespace with the facade.

```csharp
namespace OpaNet.Rego;

using OpaNet.Rego.Runtime;

public enum TraceLevel { Off, Notes, Full }                    // brief name; /api/v1/eval "trace": "off" | "notes" | "full"

public sealed record EvalOptions                                // architecture 3.4, all six members
{
    public TraceLevel Trace { get; init; } = TraceLevel.Off;
    public TimeSpan? Timeout { get; init; }                     // linked CTS; null = no deadline (host passes 5 s, C-63)
    public bool StrictBuiltinErrors { get; init; }              // OPA --strict-builtin-errors
    public bool Metrics { get; init; }                          // false -> ResultSet.Metrics is null
    public DateTimeOffset? Now { get; init; }                   // fixes time.now_ns for this evaluation; see precedence note
    public int? Seed { get; init; }                             // seeds rand.* / uuid.* for this evaluation; see precedence note
    public int MaxTraceEvents { get; init; } = 50_000;          // additive: ResultSet.TraceTruncated set when exceeded (C-63)
}

public sealed class ResultSet                                   // architecture 3.4
{
    public IReadOnlyList<Result> Results { get; }
    public bool Allowed { get; }                                // exactly one result whose single expression value is boolean true
    public IReadOnlyList<TraceEvent>? Trace { get; }            // null when EvalOptions.Trace == Off
    public EvalMetrics? Metrics { get; }                        // null unless EvalOptions.Metrics
    public bool IsUndefined { get; }                            // additive: Results.Count == 0
    public bool TraceTruncated { get; }                         // additive
}

public sealed record Result(IReadOnlyList<ExprValue> Expressions,                 // architecture 3.4
                            IReadOnlyDictionary<string, RegoValue> Bindings);

// One entry per query expression, as in OPA's `opa eval --format json` "expressions": [{ "value", "text", "location" }].
public sealed record ExprValue(RegoValue Value, string Text, Location Location);

public sealed record EvalMetrics(TimeSpan Duration, long RuleEvaluations, long BuiltinCalls, long CacheHits);

public enum TraceOp { Enter, Exit, Eval, Redo, Fail, Note, Unify, Index }

public readonly record struct TraceEvent(                       // architecture 3.4
    TraceOp Op,
    int QueryId,
    int ParentId,
    string Node,                                                // rule or expression, printed as Rego
    Location? Location,
    IReadOnlyDictionary<string, RegoValue> Locals,              // bindings visible at this event; empty, never null
    string? Message);                                           // Note events only

public sealed class RegoEvalException : RegoException           // architecture 3.4: Code, Message, Location
{
    public RegoEvalException(string code, string message, Location? location, Exception? inner = null);
    public Location? Location { get; }                          // Code and Message come from RegoException / Exception
    public Diagnostic ToDiagnostic();                           // additive: for CLI, HTTP 200 { error } and LSP
}

public sealed class RegoConfigurationException : RegoException  // Code = "opanet_missing_builtins"
{
    public IReadOnlyList<string> MissingBuiltins { get; }
}
```

Precedence of `Now` / `Seed` over injected services: `EvalOptions` is per evaluation and the authoritative public contract; `BuiltinServices` (below) is the per-engine default. For one evaluation the evaluator uses `options.Now` when set, otherwise one `Clock.GetCurrentInstant()` read at evaluation start (so `time.now_ns` is constant within a query, as in OPA); it uses an internal deterministic `IRandom` seeded with `options.Seed.Value` when `Seed` is set, otherwise `BuiltinServices.Random`. Tests may use either seam; C-43 is satisfied by both.

```csharp
namespace OpaNet.Rego.Runtime;

using System.Net;

public abstract class RegoValue : IEquatable<RegoValue>, IComparable<RegoValue>  // ordering per C-8 (architecture 3.3)
{
    public abstract RegoValueKind Kind { get; }
    public static RegoValue FromJson(JsonElement element);       // preserves raw number text (RegoNumber.RawText)
    public abstract void WriteJson(Utf8JsonWriter writer);
}
public enum RegoValueKind { Null, Boolean, Number, String, Array, Object, Set }   // declaration order == sort order

public interface IBuiltinImplementation
{
    string Name { get; }                                         // OPA builtin name, e.g. "sprintf"
    RegoValue? Invoke(BuiltinContext context, ReadOnlySpan<RegoValue> args);       // null = undefined; throw BuiltinException on error
}

public interface IBuiltinRegistryBuilder
{
    IBuiltinRegistryBuilder Add(IBuiltinImplementation implementation);           // duplicate name -> ArgumentException
    IBuiltinRegistryBuilder Remove(string name);                                  // used by the designer profile (C-61)
}

public sealed record BuiltinServices(NodaTime.IClock Clock, IRandom Random,
                                     HttpMessageHandler? HttpHandler = null, IDnsResolver? DnsResolver = null)
{
    public static BuiltinServices Default { get; }               // SystemClock.Instance, crypto RNG, no network
}

public sealed class BuiltinContext
{
    public CancellationToken CancellationToken { get; }
    public NodaTime.Instant Now { get; }                         // resolved per evaluation (precedence note above)
    public IRandom Random { get; }                               // resolved per evaluation (precedence note above)
    public BuiltinServices Services { get; }
    public IDictionary<object, object?> QueryCache { get; }       // per-query; cleared after EvaluateAsync
    public Location? CallSite { get; }
}

public interface IRandom { int NextInt32(int maxExclusive); void NextBytes(Span<byte> buffer); }
public interface IDnsResolver { IReadOnlyList<IPAddress> Resolve(string host, CancellationToken cancellationToken); }

public class BuiltinException : Exception                        // evaluator converts it to RegoEvalException(eval_builtin_error)
{
    public BuiltinException(string message, string code = "eval_builtin_error");
    public string Code { get; }
}

public interface ITracer
{
    bool Enabled { get; }
    void Trace(in TraceEvent traceEvent);                         // synchronous; must not throw
}

// architecture 3.3: Read(path), Write(Transaction, path, value), snapshot read transactions
public interface IStore
{
    IStoreTransaction BeginRead();                               // snapshot isolation
    IStoreTransaction BeginWrite();                              // used by builder / bundle loading only, before Build() returns
    RegoValue? Read(IStoreTransaction transaction, IReadOnlyList<string> path);
    void Write(IStoreTransaction transaction, IReadOnlyList<string> path, RegoValue value);
    void Commit(IStoreTransaction transaction);
}
public interface IStoreTransaction : IDisposable { bool IsWrite { get; } }
```
#### 7.0.5 Bundles, CLI and host seams

```csharp
// assembly OpaNet.Bundles
namespace OpaNet.Rego.Bundles;

public readonly record struct BundleEntry(string Path, ReadOnlyMemory<byte> Content);
public interface IBundleSource { IEnumerable<BundleEntry> Enumerate(); }          // DirectoryBundleSource, TarGzBundleSource(Stream), InMemoryBundleSource
public static class BundleReader { public static Bundle Read(IBundleSource source, RegoVersion defaultVersion = RegoVersion.V2); } // precedence C-3
public static class BundleWriter { public static void Write(Bundle bundle, Stream destination); }   // .tar.gz

// assembly OpaNet.Cli
namespace OpaNet.Rego.Cli;

public interface IConsole { TextWriter Out { get; } TextWriter Error { get; } TextReader In { get; } }
public interface IFileSystemView
{
    bool FileExists(string path);
    bool DirectoryExists(string path);
    IEnumerable<string> EnumerateFiles(string directory, string searchPattern, bool recursive);
    Stream OpenRead(string path);
    Stream OpenWrite(string path);                               // create or truncate
}
public static class CliApp { public static int Run(string[] args, IConsole console, IFileSystemView fileSystem); } // exit codes 7.1

// assembly OpaNet.Designer.Host
namespace OpaNet.Rego.Designer;

public sealed record WorkspaceInfo(string Id, string Name);
public sealed record WorkspaceFileInfo(string Path, string ETag);
public sealed record WorkspaceFile(string WorkspaceId, string Path, string Content, string ETag);
public enum WriteOutcome { Created, Updated, ETagMismatch }
public readonly record struct WriteResult(WriteOutcome Outcome, string? ETag);

public interface IWorkspaceStore                                 // FileSystemWorkspaceStore, InMemoryWorkspaceStore
{
    Task<IReadOnlyList<WorkspaceInfo>> ListWorkspacesAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<WorkspaceFileInfo>> ListFilesAsync(string workspaceId, CancellationToken cancellationToken);
    Task<IReadOnlyList<WorkspaceFile>?> ReadFilesAsync(string workspaceId, string extension, CancellationToken cancellationToken); // one pass; null = no such workspace
    Task<WorkspaceFile?> ReadAsync(string workspaceId, string path, CancellationToken cancellationToken);
    Task<WriteResult> WriteAsync(string workspaceId, string path, string content, string? ifMatch, CancellationToken cancellationToken);
    Task<WriteOutcome?> DeleteAsync(string workspaceId, string path, string? ifMatch, CancellationToken cancellationToken); // null = not found
    // all methods throw ArgumentException (mapped to 400 opanet_invalid_path) for paths escaping the root (C-62)
}

// assembly OpaNet.LanguageServer
namespace OpaNet.Rego.LanguageServer;

public sealed class LanguageServerSession : IAsyncDisposable
{
    public static LanguageServerSession Start(StreamJsonRpc.IJsonRpcMessageHandler transport,
                                              LanguageServerOptions options, IWorkspaceLoader loader);
    public Task Completion { get; }
}
public sealed class BlockEditPlanner
{
    public BlockEditResult Plan(DocumentState document, BlockEdit edit);   // pure (C-51); never mutates document
}
```

The host passes a `StreamJsonRpc.WebSocketMessageHandler` (one message per frame, `architecture.md` 4.4); A13 tests pass a `HeaderDelimitedMessageHandler` over an in-memory `System.IO.Pipelines.Pipe` pair.

### 7.1 Error-code catalog

One `Diagnostic { code, message, location?, severity }` flows end to end (`architecture.md` 6.4). Codes are OPA's where OPA has one; `opanet_*` codes exist only where OPA has no equivalent.

| Code | Raised by | Surface: API / CLI / LSP / HTTP |
| --- | --- | --- |
| `rego_parse_error` | `OpaNet.Syntax` parser | `RegoCompileException.Errors` / exit 1 / `Diagnostic.code` / `422` |
| `rego_compile_error` | Compiler stages | same as above |
| `rego_type_error` | Type checker, including calls to builtins outside `Capabilities.Supported` (C-12) | same as above |
| `rego_unsafe_var_error` | Safety check; for `__slot_<n>__` variables the LSP relabels the message "Empty slot: choose a value" (C-53) | same as above |
| `rego_recursion_error` | Recursion check | same as above |
| `eval_conflict_error` | Evaluator (complete rule / function conflicts) | `RegoEvalException` / exit 1 / -- / `200 { error }` (see note below) |
| `eval_type_error` | Evaluator, builtin argument type checks | `RegoEvalException` / exit 1 / -- / `200 { error }` |
| `eval_builtin_error` | `BuiltinException` thrown by a builtin | same as above |
| `eval_cancel_error` | `CancellationToken` or `EvalOptions.Timeout` | `RegoEvalException` / exit 1 / -- / `408` |
| `opanet_missing_builtins` | `Build()` with explicit capabilities naming unimplemented builtins | `RegoConfigurationException.MissingBuiltins` / exit 2 / -- / -- |
| `opanet_invalid_bundle` | `OpaNet.Bundles` reader/writer: malformed `.manifest` (bad JSON, duplicate keys, invalid glob or version), data or package outside `roots`, invalid `data.json`/`data.yaml`, or a bundle path that escapes the root or passes through a link in the output directory | `RegoBundleException` / -- / -- / -- |
| `opanet_invalid_rego_version` | V0 or unknown version requested (C-2) | `ArgumentOutOfRangeException` / exit 2 / -- / `400` |
| `opanet_invalid_request` | Malformed JSON body or missing `query` | -- / -- / -- / `400` |
| `opanet_body_too_large` | Body over 1 MiB (C-63) | -- / -- / -- / `413` |
| `opanet_invalid_path` | Workspace path escapes root (C-62) or passes through a link that cannot be resolved (cycle) | -- / -- / -- / `400` |
| `opanet_path_conflict` | Workspace `PUT`/`DELETE` whose target is a directory, or whose parent segment is an existing file | -- / -- / -- / `409` |
| `opanet_etag_mismatch` | `PUT` with stale `If-Match` | -- / -- / -- / `412` |
| `opanet_workspace_not_found` | `/api/v1/eval` with a `workspaceId` that names no existing workspace | -- / -- / -- / `404` |
| `opanet_eval_disabled` | Kill switch `Designer:EvalEnabled=false` | -- / -- / -- / `503` |
| `opanet_session_limit` | 17th concurrent `/lsp` upgrade | -- / -- / -- / `503` before upgrade |

Evaluation-time errors (`eval_*` other than `eval_cancel_error`) are policy outcomes, not request failures: `/api/v1/eval` returns `200 { results: [], error: Diagnostic }` so the run panel can show them next to the trace. This keeps the `/api/v1/eval` "non-policy error rate" SLI in `architecture.md` 6.2 meaningful. `architecture.md` 4.5 lists only `200/422/408/400`; the `200 { error }`, `404`, `412`, `413` and `503` rows above are additive and flagged for alignment in the Iteration Summary.

CLI exit codes (`architecture.md` 2.9): `0` success, `1` policy, compile or eval error (and, as in OPA, `eval --fail` with an undefined result or `eval --fail-defined` with a defined result), `2` usage or configuration error, `130` cancelled (128 + SIGINT: the run was cancelled through `CliRunContext.Cancellation`; standard error reads `error: cancelled`, output written before the cancellation is kept, and `build` writes no archive).

### 7.2 `BlockEdit` payload schema per `op`

Envelope (`architecture.md` 3.6, 4.4.2): `{ uri, version, op, target?, parent?, index?, payload }`. Addressing follows the exchange in `architecture.md` S4 exactly: **ops that create a node address the container through `parent` + `index` and carry no `target`; ops that act on an existing node address it through `target`.** `architecture.md` 3.6 types `target` as required; S4 omits it for `insert`, so this spec makes `target` optional for `insert` and `insertRule` only, and the planner rejects any other combination with `invalid_payload` (alignment item in the Iteration Summary).

`OperandInput = { kind: 'ref' | 'literal' | 'call' | 'template' | 'empty', text?: string }`. `text` is required except for `empty`, and must parse as a single Rego term at the module's baseline, otherwise `invalid_payload`. An `empty` operand is written as a fresh `__slot_<n>__` variable (C-53).

#### 7.2.1 Addressing per `op`

| `op` | `target` | `parent` | `index` | `payload` | Brief interaction |
| --- | --- | --- | --- | --- | --- |
| `insert` | absent | Group id that receives the new condition (a rule's top-level body group for rule-level inserts) | Position in `parent.children`; append when absent | A `NewCondition` object **directly** (discriminated by `kind`, 7.2.2) -- e.g. S4's `{ kind:"compare", op:"==", left:{kind:"ref",text:"input.user.role"}, right:{kind:"empty"} }` | 1 (palette -> group), 3 (schema field -> group) |
| `move` | Condition id to move | Destination group id | Position in destination | `{}` | 4 |
| `delete` | Condition or rule id | absent | absent | `{}` | -- |
| `setGroupKind` | Group id | absent | absent | `{ kind: 'all' or 'any' or 'none', explicitBody?: bool }` | 6 |
| `setOperator` | `compare` id | absent | absent | `{ op: '==' or '!=' or '<' or '<=' or '>' or '>=' or 'in' }` | inspector |
| `setOperand` | Condition id owning the slot | absent | absent | `{ slot: 'left' or 'right' or 'domain' or 'value' or 'arg:<i>', operand: OperandInput }` | 2 (schema field -> slot), 5 (rule -> slot) |
| `insertRule` | absent | absent | Position among the module's rules; append when absent | `NewRule` (7.2.3) | palette rule block |
| `wrapInGroup` | First condition id of a contiguous sibling run | absent | absent | `{ ids: BlockId[], groupKind: 'all' or 'any' or 'none', explicitBody: bool }`; `ids` must be contiguous siblings under `target`'s parent and start with `target` | inspector |

#### 7.2.2 `NewCondition` and body synthesis

Every `NewCondition` must print to syntactically valid Rego on its own, because the planner's post-parse check (C-53) runs before the reply. Where the user has not supplied content yet, the planner synthesises **placeholder conditions** from slots instead of emitting an empty body. The placeholder condition is `__slot_<a>__ == __slot_<b>__`; it parses, compiles only to `rego_unsafe_var_error` (relabelled "Empty slot", 7.1), and projects back through the ordinary `compare` rule of `architecture.md` 3.6.1 as `compare` with two `empty` operands -- so it is a normal, editable, droppable block, never a `code` block.

| `kind` | Fields | Printed as | Synthesis when content is missing |
| --- | --- | --- | --- |
| `compare` | `op`, `left: OperandInput`, `right: OperandInput` | `<left> <op> <right>` | Missing operands are `empty` -> slots |
| `call` | `name`, `args: OperandInput[]` | `<name>(<args>)` | `args` padded with `empty` to the declared arity from `BuiltinCatalog` / user function head; unknown `name` -> `invalid_payload` |
| `assign` | `name`, `value: OperandInput` | `<name> := <value>` | `value` `empty` -> slot |
| `iterate`, `form: 'some'` | `vars: string[]` (1 or 2), `domain: OperandInput` | `some <vars> in <domain>` | `domain` `empty` -> slot. `body` must be absent, else `invalid_payload` (a `some ... in` declaration has no body) |
| `iterate`, `form: 'every'` | `vars: string[]` (1 or 2), `domain: OperandInput`, `body?: NewCondition[]` | `every <vars> in <domain> {` newline, each body condition on its own line in the given order, `}` | `body` absent or empty -> exactly one placeholder condition. The `every` body projects as `GroupBlock{kind:'all', explicitBody:true}` (3.6.1), so later `insert`s with `parent` = that group id add the intended nested conditions; `iterate` and `assign` are allowed inside it (C-54) |
| `group` | `groupKind: 'all' or 'any' or 'none'`, `explicitBody: bool`, `children?: NewCondition[]` | `all`: children joined with `and`; `any`: joined with `or`; `none`: `not { <children, one per line> }`. With `explicitBody` each operand is written as `{ ... }` | `all`/`any` need at least two children and `none` at least one; missing children are filled with placeholder conditions up to that minimum. Children are printed in the given order, so supplied nested conditions are never dropped |

Nesting rules applied by the printer, so the inserted text parses with the intended structure (precedence C-4):

1. A `group` of kind `any` inserted as an operand of an `and` chain, or any `group` inserted as an operand of a `not`, is parenthesised: `a and (b or c)`, `not (b or c)`.
2. `NewCondition` arrays (`every.body`, `group.children`) are validated recursively; `iterate`/`assign` children are allowed only where C-54 allows them (directly in a rule body, or in a group with `explicitBody: true`; an `every` body and a `none` group printed as `not { ... }` are always explicit), otherwise the whole edit is rejected `scope_binding_in_operand` -- nothing is partially applied.
3. Reply edits contain the whole synthesised text in one `TextEdit`, so Monaco records one undo stop (`architecture.md` 4.4.2).

#### 7.2.3 `NewRule`

`{ kind: 'boolean' | 'value' | 'set' | 'object' | 'function' | 'default', name: string, args?: string[] }`. Every rule is emitted in v2 syntax with a placeholder body so the new rule projects immediately:

| `kind` | Printed as |
| --- | --- |
| `boolean` | `<name> if <placeholder>` |
| `value` | `<name> := __slot_<a>__ if <placeholder>` |
| `set` | `<name> contains __slot_<a>__ if <placeholder>` |
| `object` | `<name>[__slot_<a>__] := __slot_<b>__ if <placeholder>` |
| `function` | `<name>(<args>) := __slot_<a>__ if <placeholder>`; `args` required, at least one |
| `default` | `default <name> := false` (default values must be ground terms, so no slot is used) |

`name` must be a valid Rego identifier, must not be `and` or `or` (C-5) and must not start with `__slot_`; otherwise `invalid_payload`.

#### 7.2.4 Validation order

Inside `BlockEditPlanner` (first failure wins): `version` mismatch -> JSON-RPC `-32801`; `stale_model`; `invalid_payload` for addressing shape (7.2.1); `unknown_block` (any of `target`, `parent`, `payload.ids` missing); `stale_target`; `unmodelled_target`; `invalid_payload` for content (7.2.2, 7.2.3); `scope_binding_in_operand`; `would_break_syntax`. A fixed order makes rejection codes deterministic for A14 property tests.

### 7.3 Package versions

Every version below is an **exact pin**, verified against nuget.org and the npm registry on 2026-12-03. NuGet pins go into `Directory.Packages.props` (C-22) in the PR that creates the first consuming project; npm pins go into `web/designer/package.json` as exact versions (no `^` or `~`; `web/designer/.npmrc` sets `save-exact=true`) and are frozen by the committed `package-lock.json`. Changing any pin requires a PR that edits this table.

#### 7.3.1 NuGet -- additions and changes to `Directory.Packages.props`

| Package | Exact version | Action | Consumer in this story | Why this version |
| --- | --- | --- | --- | --- |
| `YamlDotNet` | 18.1.0 | add | `tests/OpaNet.Conformance` (corpus YAML), `OpaNet.Bundles` (`data.yaml`) | Latest stable |
| `StreamJsonRpc` | 2.26.150 | add | `OpaNet.LanguageServer`, `OpaNet.Designer.Host` (`WebSocketMessageHandler`), LSP tests (`HeaderDelimitedMessageHandler`) | Latest stable 2.26 patch |
| `NodaTime` | 3.3.7 | add | `OpaNet.Runtime`: `BuiltinServices.Clock` is `NodaTime.IClock` (7.0.4), so every clock read in the engine is injectable (C-43). Time builtins (follow-on) build on the same type | Latest stable; assigned by `architecture.md` section 8 |
| `NodaTime.Testing` | 3.3.7 | add | `tests/OpaNet.Runtime.Tests` (`FakeClock`) | Must equal `NodaTime` |
| `JsonSchema.Net` | 9.7.1 | add | `OpaNet.Compiler`: `SchemaSet.Add` validates each schema document (from `AddSchema`, `--schema`, workspace schemas) against its declared draft and resolves `$ref` before the type checker converts it to Rego types; `rego/schemaTree` walks the resolved schema. `json.verify_schema` / `json.match_schema` (follow-on) reuse it | Latest stable; assigned by `architecture.md` section 8 |
| `Microsoft.AspNetCore.Mvc.Testing` | 10.0.15 | add | `tests/OpaNet.Designer.Host.Tests` (`WebApplicationFactory`, `TestServer`) | Latest 10.0 servicing release; 11.0.0 targets .NET 11 and is excluded by C-21 |
| `BenchmarkDotNet` | 0.15.8 | **change** from 0.13.5 | `tests/OpaNet.Benchmarks` | 0.13.5 predates .NET 10 (R-12); 0.15.8 is latest stable. No other project references it today |
| `BenchmarkDotNet.Diagnostics.Windows` | 0.15.8 | **change** from 0.13.5 | none yet | Kept in lock-step with `BenchmarkDotNet` |
| `CommandLineParser` | 2.9.1 | keep | `OpaNet.Cli` | Already pinned; replaces the brief's System.CommandLine (`architecture.md` 0) |
| `OpenTelemetry`, `OpenTelemetry.Api`, `OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Exporter.OpenTelemetryProtocol` | 1.9.0 | keep | `OpaNet.Designer.Host` only (C-26) | Already pinned |
| `System.Text.Json` | 9.0.7 | keep, not referenced | -- | In-box on `net10.0`; no `PackageReference` is added by this story |

Not added in this story because no code in the walking skeleton consumes them (section 4.1): a GraphQL parser package (`graphql.*`) and any regex/RE2 helper. They are chosen and pinned by the follow-on story that implements those builtins.

#### 7.3.2 npm -- `web/designer/package.json`

| Package | Exact version | Role | Compatibility note |
| --- | --- | --- | --- |
| `react`, `react-dom` | 19.3.1 | UI | Within the peer range of both Monaco and dnd-kit packages below |
| `typescript` | 5.9.3 | Compiler (`strict`, C-28) | 7.0.2 is the npm `latest` tag but is the new native compiler line; 5.9.3 is the last 5.x and is what the Vite/Vitest/ESLint plugin ecosystem targets today |
| `vite` | 8.4.0 | Build | -- |
| `@vitejs/plugin-react` | 6.3.0 | Build | Peer `vite ^8.0.0` |
| `monaco-languageclient` | 10.7.0 | LSP client (brief mandates v10) | 11.0.3 exists; staying on 10.x per the brief. Depends on `@codingame/monaco-vscode-*` `^25.1.2` |
| `@typefox/monaco-editor-react` | 7.7.0 | React wrapper | Last line built on `@codingame/monaco-vscode-*` 25.x, matching `monaco-languageclient` 10.7.0; 8.x requires `monaco-languageclient` 11 |
| `@codingame/monaco-vscode-api` (and the `*-service-override` packages it pulls in) | 25.1.2 | Monaco runtime | Declared explicitly so the lockfile cannot drift to a 25.x minor that the two packages above were not released against |
| `@codingame/monaco-vscode-editor-api` | 25.1.2 | Monaco `editor` namespace (models, Monarch registration) | Peer of `@typefox/monaco-editor-react` 7.7.0; imported only by the `editor/` adapter (C-29); same 25.1.2 line as above |
| `@types/react`, `@types/react-dom` | 19.3.3, 19.3.0 | Type declarations for `strict` TSX (C-28) | Dev-only; React 19 ships no bundled typings |
| `@dnd-kit/react` | 0.5.3 | Canvas drag-and-drop | Pre-1.0 (R-17); peer `react ^19` |
| `vitest` | 5.1.2 | Unit tests (A16) | Peer `vite ^8.0.0` |
| `jsdom` | 31.0.1 | Vitest DOM | -- |
| `@playwright/test` | 1.65.1 | CI-only E2E job (A17, D10) | npm `latest` tag currently points at an alpha; 1.65.1 is the newest stable |

No package outside these two tables may be added without a PR that updates them. React Flow is not installed in this story (rule dependency graph is follow-on, section 4.1).

---

## 8. Identified risks

Likelihood (L) and impact (I) are High / Medium / Low. "Signal" is the earliest observable sign; every mitigation names something that exists in this plan.

| Id | Risk | L | I | Signal | Mitigation | Fallback if mitigation fails |
| --- | --- | --- | --- | --- | --- | --- |
| R-1 | **The walking skeleton itself exceeds 13 points.** It still contains a lossless parser for a 4.3k-line Go grammar, ports of `compile.go` (8.9k lines), `check.go`, `index.go` and `eval.go` (5.9k lines), a language server with a block projector/planner, and a React canvas | H | H | Parser round trip (G1) not green by the first third of the story; conformance pass count flat for two consecutive checkpoints | Harness first so progress is a number (`conformance.pass_count`) from day one; section 9 proposes a provisional cut order for operator approval (open question `skeleton-cut-line`) | Only after the operator approves: execute the approved order; until then every criterion in sections 2 and 3 stays committed, and no gate criterion is ever lowered silently |
| R-2 | Upstream v2 still moving (issue #9540 corrections in 1.23.0) | M | M | Upstream commits touching `v1/ast/rego_v2.go`, `parser.go`, or `testdata/v1/logic_operators` after the pin | Pin to tag (C-1); stage-by-stage file mapping (C-10) so a re-sync is a diff, not a rewrite | Stay on 1.23.0 semantics; record the delta as known divergences in `exclusions.json` |
| R-3 | `want_error` text parity: 250 cases assert message text, 248 set `strict_error` | H | M | `want_error` pass rate lags `want_result` pass rate | Port messages verbatim with the raising code (C-9); track the error-text pass rate as its own counter | Exclude with reason and owner; parity is follow-on (section 4.1) |
| R-4 | Lossless parser AST diverges from OPA's AST | M | H | A2 golden mismatches | A2 gate compares AST JSON for the whole corpus; lowering is a separate step from parsing so fixes are local | Treat each divergence as a lowering bug; the compiler never sees the lossless tree |
| R-5 | Go-vs-.NET behaviour drift in `sprintf`, number formatting and big-number comparison (skeleton builtins) | M | M | Conformance failures clustered in `strings` / `numbers` cases | Port Go `fmt` verbs and number printing in-repo (NG-6); arbitrary-precision fallback (C-8) | Exclude specific verbs with reason; never map to `string.Format` |
| R-6 | Continuation-passing evaluator allocates heavily in .NET | M | L (this story) | BenchmarkDotNet allocations per eval | No target this story (NG-8); keep structure one-to-one with `eval.go` | Optimise in a follow-on story after conformance, as the brief prescribes |
| R-7 | Canvas cannot express a construct authors use | H | M | Proportion of `code` blocks in real policies during pilot | `code` fallback from day one (C-56); canvas is never the source of truth (C-50) | Users edit that rule in Monaco; no data loss is possible |
| R-8 | `and`/`or` scoping surprises authors (Iterate or Assign dropped into an operand) | H | L | `opanet.blockedit.rejections{code=scope_binding_in_operand}` | Planner rejects with a human-readable reason (C-54); Vitest covers the drop feedback | -- |
| R-9 | Block ids unstable across edits, so a drop targets the wrong node | M | H | A14 property-test failures; `stale_target` spikes | Id allocator matching rules (`architecture.md` 3.6.2); version guard with one retry (4.4.2); deterministic rejection order (7.2.4) | Gesture is dropped with "Document changed -- drop again"; never applied to shifted ranges |
| R-10 | monaco-languageclient 10 / monaco-vscode-api churn breaks the editor shell | M | M | Build or Vitest failures after dependency bumps | One adapter module per library (C-29); exact versions locked in `package-lock.json` | Hold the lockfile at the last green version |
| R-11 | Designer host in one process: a native fault or OOM takes down both LSP and eval | L | M | Host restarts during pilot | Body, depth and trace caps (C-63); kill switches `Designer:CanvasEnabled`, `Designer:EvalEnabled` (`architecture.md` 6.2) | Local single-user tool (D11): restart is the recovery; isolation is follow-on |
| R-12 | The repo's central `BenchmarkDotNet` pin (0.13.5) predates .NET 10 and does not know the `net10.0` runtime moniker | H | L | `tests/OpaNet.Benchmarks` builds but fails at run time with an unknown-runtime error | Bump the central pin to 0.15.8 (7.3.1) in the PR that creates the project. The project is compiled by `dotnet build OpaNet.sln` on every CI leg like every other project (S-1); only **running** benchmarks is non-gating (A19) | If 0.15.8 still fails at run time, the optional benchmark job is marked `continue-on-error` while the project keeps compiling on the gate; the issue is filed against the benchmark job, never resolved by excluding the project from the build |
| R-13 | `Microsoft.Extensions.*` pinned at 9.0.0 while the host's `Microsoft.AspNetCore.App` 10.0 shared framework carries 10.x | M | L | NU1605 downgrade warnings, or binding to framework assemblies | The host does not add explicit `Microsoft.Extensions.*` references; it uses the shared framework | Raise the central pins to 10.0.x in the same PR that creates the host |
| R-14 | Dropping `net462` from `src/OpaNet` breaks a consumer of the already-published `OpaNet` package | L | L | A `net462` consumer restore fails after upgrade | The published package is an empty assembly (version line `0.6`); no API exists to break | Consumers stay on the old package version |
| R-15 | Vendoring Apache-2.0 tests into an internal-only repo conflicts with company policy (brief open decision) | L | M | Legal review comment | `NOTICE` and attribution (C-64) | Replace vendored files with a CI download step plus SHA-256 check; goldens unaffected |
| R-16 | Gate has no `opa`, so goldens can go stale silently | M | M | Sidecar input SHA-256 mismatch | Stale-golden test fails the gate (`architecture.md` 9.3) | Regenerate off-gate with `scripts/regen-goldens.ps1` and review the diff |
| R-17 | `@dnd-kit/react` is pre-1.0 (0.5.3) and the Monaco stack (`monaco-languageclient` 10.7.0, `@codingame/monaco-vscode-*` 25.1.2) is one major behind npm `latest` | M | M | Breaking change in a dnd-kit minor; security advisory against the 25.x Monaco line | Exact pins and committed lockfile (7.3.2); one adapter module per library (C-29) so a swap touches one folder | Hold pins; an upgrade to `monaco-languageclient` 11 / `@typefox/monaco-editor-react` 8 is a separate PR that edits 7.3.2 |

---

## 9. Cut-line (provisional descoping order for R-1 -- awaiting operator approval)

**Status: provisional.** This order is a proposal; the operator has not approved it (open question `skeleton-cut-line`, section 12). Until approval, **nothing in this table is cut**: every success criterion in section 2 and every in-scope item in section 3 remains committed and is gated as written. 

If the operator approves this order and R-1 then materialises, scope is cut in this order and no other, one step at a time, and each step is recorded in the story as an operator-visible scope change. If the operator chooses a different answer (split the story, or keep full scope), this section is replaced by that decision. The "never cut" row lists what neither clause of the prompt can be met without.

| Order | Cut | What remains true | Prompt clause still met? |
| --- | --- | --- | --- |
| 1 | Playwright job (A17) | Gate proof unchanged (A14 + A15 + A16, D10) | both |
| 2 | Rule-level `insertRule` and `wrapInGroup` ops | The remaining ops (`insert`, `move`, `delete`, `setGroupKind`, `setOperator`, `setOperand`) still cover all six brief interactions (section 7.2) | both |
| 3 | Run panel trace overlay on canvas (keep result display) | Eval works; trace available via API | both |
| 4 | `OpaNet.Bundles` `.tar.gz` write and `opanet build` | Directory bundles still load | both |
| 5 | LSP signature help and hover | Diagnostics, completion, formatting, symbols remain | both |
| 6 | Builtin set reduced to operators, comparison, aggregates and the v2-corpus builtins | A3 still green; A5 unsupported bucket grows | both |
| -- | **Never cut:** lossless parser (A1), v2 semantics (A3), facade S1, `rego/blockModel` + `rego/applyBlockEdit` with the six interactions' text round trip (A14), Monaco shell with diagnostics and completion | -- | -- |

---

## 10. Rollback path

Every change in this story is additive except one, so rollback is a revert, not a migration.

| Change | Rollback |
| --- | --- |
| New projects under `src/` and `tests/`, `web/designer`, `testdata/opa-1.23.0` | Revert the PRs; nothing outside the solution depends on them |
| `src/OpaNet` drops `net462` (only breaking change) | Revert restores the empty dual-target project; the published `0.6` line is unaffected (R-14) |
| `build.yml` Node step and Playwright job | Revert the workflow change; .NET build and test steps are untouched |
| Designer host at runtime | Kill switches `Designer:CanvasEnabled=false` (text-only editor), `Designer:EvalEnabled=false` (eval returns `503 opanet_eval_disabled`), `Designer:AllowNetworkBuiltins=false` (default); no persisted state other than Rego files, so no data migration exists to undo |
| Central package pins | Each addition is a single line in `Directory.Packages.props`; removing it is safe once its consumer is reverted |

---

## 11. Assumptions and dependencies

| Id | Assumption / dependency | If false |
| --- | --- | --- |
| AS-1 | OPA tag `v1.23.0` remains downloadable for vendoring and golden generation | Vendored copy in repo is the source of truth; regeneration blocked until a mirror is chosen |
| AS-2 | A developer machine or optional CI job with `opa` 1.23.0 exists to regenerate goldens off-gate (`architecture.md` 9.3) | Golden-based areas (A2, A6, A7, A12a) cannot be extended; existing goldens still gate |
| AS-3 | Node.js is available on the gate for `npm ci && npm test` (`architecture.md` 0) | Designer unit proof (A16) cannot run; story cannot close |
| AS-4 | Brief figures not independently re-counted (2,547 cases, 24 v2 files) are recomputed by the harness and never hard-coded in tests (`architecture.md` Appendix A, E6) | -- (by construction) |
| AS-5 | The designer's users run it locally (D11); no tenant, identity or audit requirements apply in this story | A shared deployment requires a new story with auth and a non-file workspace store |

---

## 12. Open decisions carried from the brief

| Brief open decision | Status for this story |
| --- | --- |
| Scope: server, plugins, partial evaluation stay out | **Closed**: out (D6, section 4.2) |
| .NET 10 only, or multi-target .NET 11 for C# 15 union types | **Closed for this story**: `net10.0` only (D2, C-21). Revisit when .NET 11 is LTS-adjacent |
| v1 baseline: product feature or test vehicle | **Closed**: supported product baseline (C-2), default is v2 |
| Language server server-only or also WebAssembly | **Closed for this story**: server-only (section 4.1) |
| Where designer workspaces live | **Closed**: local file system (D11) |
| Open source or internal (vendoring Apache-2.0 tests) | **Open**: does not block this story; C-64 and R-15 cover both answers |
| Performance target relative to `opa eval` | **Open**: none in this story (NG-8); measured only |
| Cut-line order if R-1 materialises | **Open**: proposed in section 9; operator confirmation requested (see Iteration Summary) |

---

## 13. Traceability: prompt -> spec

| Prompt fragment | Sections |
| --- | --- |
| "port opa" -- the Rego language engine | 1.1 (1), 2 G1-G6, 3 S-2..S-8, 6.1, 7.0, 7.1, 8 R-2..R-6 |
| "to .net" -- managed, in-process, repo conventions | 1.2, 6.2 (C-20..C-29), 7.3, 8 R-12..R-14 |
| "support web ui editor" -- canvas + Monaco on one source | 1.1 (2), 2 G7-G9, 3 S-9..S-11, 6.4, 7.0.5, 7.2, 7.3.2, 8 R-7..R-11, R-17 |
| 13 points vs 42 engineer-month target | 1.3, 4.1, 8 R-1, 9 |