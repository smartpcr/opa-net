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
| G6 | `opanet eval`, `fmt`, `check`, `parse`, `build` work with OPA-shaped output and exit codes 0/1/2 | CLI tests (in-memory and temp-dir) | A12a, A12b |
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

`architecture.md` section 8 assigns these details to `tech-spec.md`. They refine, and never change, the shapes in `architecture.md` 3.6, 4.1, 4.4 and 4.5.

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
| `opanet_invalid_rego_version` | V0 or unknown version requested (C-2) | `ArgumentOutOfRangeException` / exit 2 / -- / `400` |
| `opanet_invalid_request` | Malformed JSON body or missing `query` | -- / -- / -- / `400` |
| `opanet_body_too_large` | Body over 1 MiB (C-63) | -- / -- / -- / `413` |
| `opanet_invalid_path` | Workspace path escapes root (C-62) | -- / -- / -- / `400` |
| `opanet_etag_mismatch` | `PUT` with stale `If-Match` | -- / -- / -- / `412` |
| `opanet_eval_disabled` | Kill switch `Designer:EvalEnabled=false` | -- / -- / -- / `503` |
| `opanet_session_limit` | 17th concurrent `/lsp` upgrade | -- / -- / -- / `503` before upgrade |

Evaluation-time errors (`eval_*` other than `eval_cancel_error`) are policy outcomes, not request failures: `/api/v1/eval` returns `200 { results: [], error: Diagnostic }` so the run panel can show them next to the trace. This keeps the `/api/v1/eval` "non-policy error rate" SLI in `architecture.md` 6.2 meaningful. `architecture.md` 4.5 lists only `200/422/408/400`; the `200 { error }`, `412`, `413` and `503` rows above are additive and flagged for alignment in the Iteration Summary.

CLI exit codes (`architecture.md` 2.9): `0` success, `1` policy, compile or eval error (and, as in OPA, `eval --fail` with an undefined result or `eval --fail-defined` with a defined result), `2` usage or configuration error.

### 7.2 `BlockEdit` payload schema per `op`

Envelope (`architecture.md` 3.6, 4.4.2): `{ uri, version, op, target, parent?, index?, payload }`. `OperandInput = { kind: 'ref' | 'literal' | 'call' | 'template' | 'empty', text?: string, expectedType?: string }`; `text` is required except for `empty`, and must parse as a single Rego term at the module's baseline or the edit is rejected with `invalid_payload`.

| `op` | `target` | `parent` / `index` | `payload` | Brief interaction |
| --- | --- | --- | --- | --- |
| `insert` | Group id to insert into (a rule's top-level body group for rule-level inserts) | -- / position in `children` (append when absent) | `{ block: NewCondition }` where `NewCondition` is `{ kind:'compare', op, left: OperandInput, right: OperandInput }`, `{ kind:'call', name, args: OperandInput[] }`, `{ kind:'iterate', form:'some' or 'every', vars: string[], domain: OperandInput }`, `{ kind:'assign', name, value: OperandInput }`, or `{ kind:'group', groupKind:'all' or 'any' or 'none', explicitBody: bool }` | 1 (palette -> group), 3 (schema field -> group, as `compare` with `left` = ref and `right` = `empty`) |
| `move` | Condition id to move | Destination group id / position | `{}` | 4 |
| `delete` | Condition or rule id | -- | `{}` | -- |
| `setGroupKind` | Group id | -- | `{ kind: 'all' or 'any' or 'none', explicitBody?: bool }` | 6 |
| `setOperator` | `compare` id | -- | `{ op: '==' or '!=' or '<' or '<=' or '>' or '>=' or 'in' }` | inspector |
| `setOperand` | Condition id owning the slot | -- | `{ slot: 'left' or 'right' or 'domain' or 'value' or 'arg:<i>', operand: OperandInput }` | 2 (schema field -> slot), 5 (rule -> slot) |
| `insertRule` | `ModuleModel` uri sentinel `"module"` | -- / rule position | `{ kind: 'boolean' or 'value' or 'set' or 'object' or 'function' or 'default', name: string, args?: string[] }`; emits a v2 head (`if`, `:=`, `contains`) with an empty body placeholder | palette rule block |
| `wrapInGroup` | First condition id of a contiguous sibling run | -- | `{ ids: BlockId[], groupKind: 'all' or 'any' or 'none', explicitBody: bool }`; `ids` must be contiguous siblings in `target`'s parent | inspector |

Validation order inside `BlockEditPlanner` (first failure wins): `version` mismatch -> JSON-RPC `-32801`; `stale_model`; `unknown_block`; `stale_target`; `unmodelled_target`; `invalid_payload`; `scope_binding_in_operand`; `would_break_syntax`. A fixed order makes rejection codes deterministic for A14 property tests.

### 7.3 Package additions

Only packages consumed by code that lands in this story are added. Exact versions are pinned in `Directory.Packages.props` in the first PR that references them and must be the latest stable release supporting `net10.0` on that day; the floors below are the oldest acceptable.

| Package | Floor | Consumer in this story | Notes |
| --- | --- | --- | --- |
| `YamlDotNet` | 16.3.0 | `tests/OpaNet.Conformance` (corpus YAML), `OpaNet.Bundles` (`data.yaml`) | -- |
| `StreamJsonRpc` | 2.22.x | `OpaNet.LanguageServer`, `OpaNet.Designer.Host` | JSON-RPC plumbing only; handlers are ours |
| `Microsoft.AspNetCore.Mvc.Testing` | 10.0.0 | `tests/OpaNet.Designer.Host.Tests` | Must match the `Microsoft.AspNetCore.App` 10.0 shared framework |
| `CommandLineParser` | 2.9.1 (already pinned) | `OpaNet.Cli` | Replaces the brief's System.CommandLine (`architecture.md` 0) |
| `BenchmarkDotNet` | 0.13.5 (already pinned) -- see R-12 | `tests/OpaNet.Benchmarks` | Non-gating |
| `OpenTelemetry*` | 1.9.0 (already pinned) | `OpaNet.Designer.Host` only (C-26) | -- |
| `System.Text.Json` | 9.0.7 (already pinned) | All JSON | On `net10.0` the in-box 10.x assembly wins; the pin is inert but harmless |

Deferred until their consuming builtins land (follow-on): `NodaTime` (time), `JsonSchema.Net` (`json.verify_schema`; the type checker reads schema annotations with `System.Text.Json` only), a GraphQL parser package, React Flow. This deliberately differs from `architecture.md` section 8, which lists NodaTime and JsonSchema.Net for this story.

npm (`web/designer/package.json`, exact versions in `package-lock.json`): `react`, `react-dom`, `typescript` (strict), `vite`, `monaco-languageclient` 10.x, `@typefox/monaco-editor-react` (the line matching monaco-languageclient 10), `@dnd-kit/react`, `vitest`, `jsdom`, `@playwright/test` (CI-only job). No package outside this list without a tech-spec update.

---

## 8. Identified risks

Likelihood (L) and impact (I) are High / Medium / Low. "Signal" is the earliest observable sign; every mitigation names something that exists in this plan.

| Id | Risk | L | I | Signal | Mitigation | Fallback if mitigation fails |
| --- | --- | --- | --- | --- | --- | --- |
| R-1 | **The walking skeleton itself exceeds 13 points.** It still contains a lossless parser for a 4.3k-line Go grammar, ports of `compile.go` (8.9k lines), `check.go`, `index.go` and `eval.go` (5.9k lines), a language server with a block projector/planner, and a React canvas | H | H | Parser round trip (G1) not green by the first third of the story; conformance pass count flat for two consecutive checkpoints | Harness first so progress is a number (`conformance.pass_count`) from day one; cut-line in section 9 decides in advance what is dropped | Execute the cut-line in order; never lower a gate criterion silently -- each cut is an operator-visible scope change |
| R-2 | Upstream v2 still moving (issue #9540 corrections in 1.23.0) | M | M | Upstream commits touching `v1/ast/rego_v2.go`, `parser.go`, or `testdata/v1/logic_operators` after the pin | Pin to tag (C-1); stage-by-stage file mapping (C-10) so a re-sync is a diff, not a rewrite | Stay on 1.23.0 semantics; record the delta as known divergences in `exclusions.json` |
| R-3 | `want_error` text parity: 250 cases assert message text, 248 set `strict_error` | H | M | `want_error` pass rate lags `want_result` pass rate | Port messages verbatim with the raising code (C-9); track the error-text pass rate as its own counter | Exclude with reason and owner; parity is follow-on (section 4.1) |
| R-4 | Lossless parser AST diverges from OPA's AST | M | H | A2 golden mismatches | A2 gate compares AST JSON for the whole corpus; lowering is a separate step from parsing so fixes are local | Treat each divergence as a lowering bug; the compiler never sees the lossless tree |
| R-5 | Go-vs-.NET behaviour drift in `sprintf`, number formatting and big-number comparison (skeleton builtins) | M | M | Conformance failures clustered in `strings` / `numbers` cases | Port Go `fmt` verbs and number printing in-repo (NG-6); arbitrary-precision fallback (C-8) | Exclude specific verbs with reason; never map to `string.Format` |
| R-6 | Continuation-passing evaluator allocates heavily in .NET | M | L (this story) | BenchmarkDotNet allocations per eval | No target this story (NG-8); keep structure one-to-one with `eval.go` | Optimise in a follow-on story after conformance, as the brief prescribes |
| R-7 | Canvas cannot express a construct authors use | H | M | Proportion of `code` blocks in real policies during pilot | `code` fallback from day one (C-56); canvas is never the source of truth (C-50) | Users edit that rule in Monaco; no data loss is possible |
| R-8 | `and`/`or` scoping surprises authors (Iterate or Assign dropped into an operand) | H | L | `opanet.blockedit.rejections{code=scope_binding_in_operand}` | Planner rejects with a human-readable reason (C-54); Vitest covers the drop feedback | -- |
| R-9 | Block ids unstable across edits, so a drop targets the wrong node | M | H | A14 property-test failures; `stale_target` spikes | Id allocator matching rules (`architecture.md` 3.6.2); version guard with one retry (4.4.2); deterministic rejection order (7.2) | Gesture is dropped with "Document changed -- drop again"; never applied to shifted ranges |
| R-10 | monaco-languageclient 10 / monaco-vscode-api churn breaks the editor shell | M | M | Build or Vitest failures after dependency bumps | One adapter module per library (C-29); exact versions locked in `package-lock.json` | Hold the lockfile at the last green version |
| R-11 | Designer host in one process: a native fault or OOM takes down both LSP and eval | L | M | Host restarts during pilot | Body, depth and trace caps (C-63); kill switches `Designer:CanvasEnabled`, `Designer:EvalEnabled` (`architecture.md` 6.2) | Local single-user tool (D11): restart is the recovery; isolation is follow-on |
| R-12 | Pinned `BenchmarkDotNet` 0.13.5 predates .NET 10 and may not recognise the `net10.0` runtime moniker | H | L | `tests/OpaNet.Benchmarks` fails to run (it still builds) | Benchmarks are non-gating (A19); bump the central pin when the benchmark job is enabled | Leave the project unbuilt in CI until bumped |
| R-13 | `Microsoft.Extensions.*` pinned at 9.0.0 while the host's `Microsoft.AspNetCore.App` 10.0 shared framework carries 10.x | M | L | NU1605 downgrade warnings, or binding to framework assemblies | The host does not add explicit `Microsoft.Extensions.*` references; it uses the shared framework | Raise the central pins to 10.0.x in the same PR that creates the host |
| R-14 | Dropping `net462` from `src/OpaNet` breaks a consumer of the already-published `OpaNet` package | L | L | A `net462` consumer restore fails after upgrade | The published package is an empty assembly (version line `0.6`); no API exists to break | Consumers stay on the old package version |
| R-15 | Vendoring Apache-2.0 tests into an internal-only repo conflicts with company policy (brief open decision) | L | M | Legal review comment | `NOTICE` and attribution (C-64) | Replace vendored files with a CI download step plus SHA-256 check; goldens unaffected |
| R-16 | Gate has no `opa`, so goldens can go stale silently | M | M | Sidecar input SHA-256 mismatch | Stale-golden test fails the gate (`architecture.md` 9.3) | Regenerate off-gate with `scripts/regen-goldens.ps1` and review the diff |

---

## 9. Cut-line (pre-agreed descoping order for R-1)

If R-1 materialises, scope is cut in this order and no other. Each step is a visible operator decision recorded in the story, not a silent reduction. Items above the line are never cut, because without them neither clause of the prompt is met.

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
| "port opa" -- the Rego language engine | 1.1 (1), 2 G1-G6, 3 S-2..S-8, 6.1, 7.1, 8 R-2..R-6 |
| "to .net" -- managed, in-process, repo conventions | 1.2, 6.2 (C-20..C-29), 7.3, 8 R-12..R-14 |
| "support web ui editor" -- canvas + Monaco on one source | 1.1 (2), 2 G7-G9, 3 S-9..S-11, 6.4, 7.2, 8 R-7..R-11 |
| 13 points vs 42 engineer-month target | 1.3, 4.1, 8 R-1, 9 |