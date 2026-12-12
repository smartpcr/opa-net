# Architecture: Port OPA (Rego v2) to .NET with a web policy designer

Story: `harness:PORT-OPA-TO-.NET` -- "port opa to .net and support web ui editor" (13 points).
Scope input: the operator-supplied design brief "Rego v2 engine in C# with web policy designer: design and implementation plan" (Dec 3, 2026), uploaded as a story attachment for planning (referred to below as **the design brief**). That attachment is not committed to the repo, so this document does **not** depend on it for verification: every upstream fact used in sections 0-2 (language baseline, release/commit pin, builtin and corpus counts) is restated with a public, checkable OPA source in **Appendix A (Evidence register)**, verified against `github.com/open-policy-agent/opa` on 2026-12-03. Scope choices taken from the brief (in/out of scope, project layering, tech stack) are restated in full in section 0.1 and 1.2, so the brief is not needed to read this document.
Sibling docs: `tech-spec.md` (detailed contracts, error codes, package versions), `implementation-plan.md` (phasing, task breakdown), `e2e-scenarios.md` (scenario scripts). This document owns: component boundaries, the data model, the interfaces between components, the end-to-end sequence flows, and the Test & Environment Contract (section 9) that the other three documents MUST honor.

---

## 0. Situation report

| Item | Current state of the repo (read 2026-12-03) | Consequence for this architecture |
| --- | --- | --- |
| Solution | `OpaNet.sln` with one project, `src/OpaNet/OpaNet.csproj`, which is an empty SDK project (no source files) | Greenfield. `src/OpaNet` becomes the public facade assembly (the brief's `Rego` project); every other project is new |
| Target frameworks | `Directory.Build.props` sets `net462;net10.0` for every project | Engine needs `System.Text.Rune`, `RegexOptions.NonBacktracking`, `System.Net.IPNetwork`, `System.Formats.Tar`, ASP.NET Core -- none exist on `net462`. All new projects and `src/OpaNet` override to `net10.0` only (decision D2, operator-confirmed) |
| Test stack | `Directory.Build.props` auto-injects MSTest 3.6.3, FluentAssertions 6.12.0, Moq, coverlet when `IsTestProject=true` | Use MSTest, not the brief's xUnit. Data-driven conformance cases use `[DynamicData]` |
| CLI parsing | `CommandLineParser` 2.9.1 already pinned in `Directory.Packages.props` | `OpaNet.Cli` uses it instead of the brief's System.CommandLine (D7) |
| Telemetry | OpenTelemetry 1.9.0 packages pinned | Engine emits via `System.Diagnostics.ActivitySource`/`Meter` only (zero package dependency); only the host references OpenTelemetry |
| JSON | `System.Text.Json` 9.0.7 pinned | Used for JSON in/out and the LSP wire; raw number text preserved via `Utf8JsonReader.ValueSpan` |
| CI | `.github/workflows/build.yml`: ubuntu + windows, Debug + Release, `dotnet test OpaNet.sln`; packs only `src/OpaNet` | Gate = `dotnet test OpaNet.sln` plus `npm test` for `web/designer` (section 9). Pack step must be extended to the new packable projects |
| Docs | `docs/design.md`, `docs/implementation.md` exist but are empty | No prior decisions to reconcile |
| Gate host | No docker, no pre-provisioned services, no `opa` binary on PATH; Node.js is present | Differential tests against `opa` become committed goldens; the designer host is started in-process by tests (section 9) |

### 0.1 Pinned decisions

| Id | Decision | Source |
| --- | --- | --- |
| D1 | Rego **v2 is the default** baseline everywhere (API, CLI, LSP, designer). v1 is supported as a baseline; **v0 is not**. The designer only emits v2. (Upstream keeps v1 as its default and makes v2 opt-in via `import rego.v2`; defaulting to v2 is a product decision of this port) | Brief; upstream facts Appendix A E3, E4 |
| D2 | All new projects target `net10.0` only. `src/OpaNet` drops `net462` | Operator decision `tfm-net462` (2026-12-03) |
| D3 | Upstream pin: OPA tag **`v1.23.0`** (commit `7c0ba9d`) for `capabilities.json` (207 builtins) and `v1/test/cases/testdata/v1` (1,208 YAML files). The brief read `main` at commit `9849c20`; the tag is pinned because it is immutable and matches the capabilities version. Re-sync is a deliberate, reviewed change | Brief; Appendix A E1, E2, E5, E6 |
| D4 | One parser, one compiler: the language server reuses `OpaNet.Syntax`/`OpaNet.Compiler`; the browser never generates Rego text | Brief, "Architecture" |
| D5 | Rego source text is the **only** persisted state. The block canvas is a projection computed server-side (`rego/blockModel`) | Brief, "Web designer" |
| D6 | Out of scope: OPA REST server, plugins, decision logs, discovery, Wasm, IR planner, disk store, partial evaluation, multi-user collaboration, policy deployment | Brief scope table |
| D7 | Naming: assemblies are `OpaNet.*` (repo convention); root namespace `OpaNet.Rego.*`; public type names follow the brief (`RegoEngineBuilder`, `PreparedQuery`, `ResultSet`) | Repo + brief |
| D8 | Test framework is MSTest + FluentAssertions (repo-injected); designer unit tests use Vitest; browser E2E uses Playwright (Node) | Repo + brief |
| D9 | This story delivers the **vertical walking skeleton** defined in section 7; everything else in this document is target architecture for follow-on stories | Operator decision `story-increment-scope` (2026-12-03) |
| D10 | Playwright browser E2E (A17) is **CI-only and never gate-blocking**; the gate's proof of designer behavior is A14 + A15 + A16 | Operator decision `playwright-on-gate` (2026-12-03) |
| D11 | The designer host is a **local single-user tool** bound to `127.0.0.1`, no authentication, workspaces on the local file system (`FileSystemWorkspaceStore`) | Operator decision `designer-hosting` (2026-12-03) |
| D12 | The engine advertises only the builtins it implements: default capabilities are the **supported profile** (section 2.3.1), never the full OPA 1.23.0 set | Architecture, follows from D9 |

---

## 1. Component overview

### 1.1 Layer diagram

```
+--------------------------------------------------------------------------------+
|  Browser: web/designer (TypeScript, React, Vite)                               |
|                                                                                |
|  +-------------+  +------------------+  +----------------+  +---------------+  |
|  | Palette &   |  | Block canvas     |  | Monaco editor  |  | Run panel /   |  |
|  | schema tree |  | (dnd-kit)        |  | (monaco-       |  | Problems /    |  |
|  |             |  | renders          |  |  languageclient)| | Inspector     |  |
|  +------+------+  | ModuleModel      |  +-------+--------+  +-------+-------+  |
|         |         +--------+---------+          |                   |          |
|         |                  | BlockEditClient    | LSP client        | fetch    |
|         +------------------+--------+-----------+                   |          |
|                                     | one WebSocket (JSON-RPC 2.0)  |          |
+-------------------------------------|-------------------------------|----------+
                                      |  ws://host/lsp                | HTTP /api/v1/*
+-------------------------------------v-------------------------------v----------+
|  OpaNet.Designer.Host (ASP.NET Core minimal APIs, Kestrel)                     |
|   - LspWebSocketEndpoint  -> StreamJsonRpc -> OpaNet.LanguageServer session    |
|   - EvalEndpoints (/api/v1/eval; /test follow-on) -> OpaNet facade             |
|   - WorkspaceEndpoints (/api/v1/workspaces/...) -> IWorkspaceStore             |
|   - Static files (built web/designer bundle), OpenTelemetry, health            |
+-----------+---------------------------------------------+----------------------+
            |                                             |
+-----------v-------------------------+   +---------------v----------------------+
| OpaNet.LanguageServer               |   | OpaNet  (public facade)              |
|  DocumentStore, Workspace analysis, |   |  RegoEngineBuilder, RegoEngine,      |
|  LSP handlers, BlockProjector,      |   |  PreparedQuery, ResultSet            |
|  BlockEditPlanner, BlockIdAllocator |   +---+------------+------------+--------+
+-----------+-------------------------+       |            |            |
            |                                 |            |            |
+-----------v---------------------------------v--+  +------v------+ +---v----------+
| OpaNet.Compiler                                |  |OpaNet.Bundles| |OpaNet.Cli   |
|  CompilerPipeline (ported stages), TypeChecker,|  | (tar.gz/dir, | | eval test   |
|  RuleIndex, Capabilities, BuiltinCatalog       |  |  manifest)   | | fmt check   |
+-----------+------------------------------------+  +-------------+ | build       |
            |                                                       +-------------+
+-----------v------------------------------------+  +----------------------------+
| OpaNet.Syntax                                  |  | OpaNet.Runtime             |
|  Lexer, Parser (lossless green/red tree),      |  |  Value model, Evaluator    |
|  AST lowering, Formatter, SourceText           |  |  (CPS), Tracer, Builtin    |
+------------------------------------------------+  |  registry + core builtins, |
                                                    |  InMemoryStore             |
            OpaNet.Builtins.Crypto / .Net /         +-------------+--------------+
            .GraphQL / .JsonSchema  --------------------------->  | (plug-ins)
```

Dependency rule: arrows point down only. `OpaNet.Syntax` depends on nothing in the solution. `OpaNet.Runtime` depends on `OpaNet.Compiler` (it evaluates compiled plans). `OpaNet.Bundles` depends on `OpaNet.Compiler` (module parsing with per-file baseline) **and** `OpaNet.Runtime` (bundle data is materialized as `RegoObject` and loaded into `IStore`). `OpaNet.LanguageServer` never references `OpaNet.Runtime`; this is a **layering and trimming** boundary (an LSP-only embedder does not ship the evaluator), not a fault-isolation boundary.

#### 1.1.1 Failure isolation inside `OpaNet.Designer.Host`

The LSP session and the evaluation API run in the **same host process**. Isolation is therefore defined per failure class, not by assembly references:

| Failure class | Example | Blast radius | Mechanism |
| --- | --- | --- | --- |
| Handled request failure | Exception in a completion handler, `BlockEditPlanner` bug, builtin throws during `/api/v1/eval` | One request | StreamJsonRpc converts handler exceptions into a JSON-RPC error for that request id; ASP.NET Core exception middleware turns eval exceptions into `500 { code: "internal_error" }`. Session and other requests continue. Counted in `opanet.lsp.request.duration{outcome=error}` / `opanet.eval.duration{outcome=error}` |
| Session fault | Corrupt `DocumentState`, WebSocket protocol error | One WebSocket session | Session is disposed and the socket closed with code 1011; the designer reconnects and replays `didOpen` from the Monaco models. Other sessions and the eval API are unaffected |
| Runaway work | Pathological policy, deeply nested input, huge trace | One request | Eval: `CancellationToken` deadline, trace cap, body limit (4.5). Parser and evaluator enforce a max nesting depth (default 1,000, mapped to an OPA-style error) instead of recursing unboundedly, so they cannot cause `StackOverflowException` |
| Process crash | `OutOfMemoryException`, `StackOverflowException`, native fault | **Whole host: LSP and eval both go down** | Not isolated in this story. Mitigated by the depth limits and size caps above; recovery is a host restart (the designer reconnects automatically, Monaco buffers survive in the browser). If stronger isolation is required later, `OpaNet.LanguageServer` is transport-agnostic and can be moved to a child process over stdio without changing the client |

### 1.2 Project inventory

| Project (path) | Kind | Responsibility | Depends on | Packable |
| --- | --- | --- | --- | --- |
| `src/OpaNet.Syntax` | lib | `SourceText`, lexer, lossless syntax tree (green/red), parse diagnostics with OPA error codes, AST lowering to the `v1/ast` node set, formatter (`opa fmt` byte-compatible), AST JSON writer (`opa parse --format json` compatible) | -- | yes |
| `src/OpaNet.Compiler` | lib | `CompilerPipeline` with OPA stage names and order (incl. v2 `not` rewrite stage), `TypeChecker` with JSON-Schema annotations, `RuleIndex` (incl. `and`/`or` operand indexing), `Capabilities` loader, `BuiltinCatalog` (declarations only), `SymbolTable` used by LSP | Syntax | yes |
| `src/OpaNet.Runtime` | lib | Immutable `RegoValue` model, `Evaluator` (port of `topdown/eval.go`), `evalNot`/`evalLogicalAnd`/`evalLogicalOr`, virtual-document cache, `ITracer` + trace events, `BuiltinRegistry` with core builtins (strings, sprintf, numbers, bits, aggregates, object/set/array, regex, time, glob, semver, units, uri, uuid, graph, encoding), `InMemoryStore` | Compiler | yes |
| `src/OpaNet.Builtins.Crypto` | lib | `crypto.*`, `io.jwt.*` (JWS/JWT, X.509) | Runtime | yes |
| `src/OpaNet.Builtins.Net` | lib | `net.*` CIDR builtins, `http.send` (via injected `HttpMessageHandler`), `net.lookup_ip_addr` (via injected resolver) | Runtime | yes |
| `src/OpaNet.Builtins.GraphQL` | lib | `graphql.*` | Runtime | yes |
| `src/OpaNet.Builtins.JsonSchema` | lib | `json.verify_schema`, `json.match_schema` | Runtime | yes |
| `src/OpaNet.Bundles` | lib | Read/write bundles (directory and `.tar.gz`), `.manifest` incl. `rego_version` and `file_rego_versions`, `data.json`/`data.yaml` merge into `RegoObject` | Compiler, Runtime | yes |
| `src/OpaNet` | lib | Public facade (`RegoEngineBuilder`, `RegoEngine`, `PreparedQuery`, `EvalOptions`, `ResultSet`); wires all builtin packages by default; `RegoCompileException` | all libs above | yes (existing package id kept) |
| `src/OpaNet.LanguageServer` | lib | Transport-agnostic LSP server: `DocumentStore`, `WorkspaceAnalyzer`, handlers for the LSP methods in section 4.4, custom `rego/blockModel` and `rego/applyBlockEdit`, `BlockProjector`, `BlockEditPlanner`, `BlockIdAllocator` | Syntax, Compiler | yes |
| `src/OpaNet.Designer.Host` | exe (web) | Kestrel host: `/lsp` WebSocket, `/api/v1/*` eval/test/workspace endpoints, static designer bundle, OTel, `/healthz` | LanguageServer, OpaNet | no |
| `src/OpaNet.Cli` | exe (dotnet tool `opanet`) | `eval`, `test`, `fmt`, `check`, `build`, `parse` | OpaNet, Bundles | yes (tool) |
| `web/designer` | npm package | SPA: canvas, Monaco editor, palette, schema tree, inspector, problems, run panel | Host endpoints only | no (bundled into host `wwwroot`) |
| `tests/OpaNet.Syntax.Tests`, `.Compiler.Tests`, `.Runtime.Tests`, `.LanguageServer.Tests`, `.Designer.Host.Tests`, `.Cli.Tests` | MSTest | Unit and component tests per project | project under test | no |
| `tests/OpaNet.Conformance` | MSTest | Runs vendored OPA YAML cases; compares against committed `opa` 1.23.0 goldens | OpaNet, Syntax | no |
| `tests/OpaNet.Benchmarks` | console | BenchmarkDotNet (0.15.8, bumped from 0.13.5 per tech-spec R-12) | OpaNet | no |
| `testdata/opa-1.23.0/` | data | Vendored `v1/test/cases/testdata/v1/**` (Apache-2.0, with NOTICE), `capabilities.json`, `builtin_metadata.json`, `goldens/**` | -- | no |

---

## 2. Component responsibilities

### 2.1 OpaNet.Syntax

- **SourceText**: immutable UTF-8/UTF-16 text with line map; positions are exposed in two coordinate systems: OPA `Location` (1-based row, 1-based column counted in **code points (runes)**, as OPA's scanner reports; plus a 0-based UTF-8 byte offset) and LSP `Position` (0-based line, UTF-16 code units). Conversion lives here and nowhere else.
- **Lexer**: produces tokens plus trivia (whitespace, newlines, comments). Keyword set depends on `RegoVersion` and module imports: at V2 `and`, `or` are reserved (rule/variable names rejected with OPA's message); `import rego.v2` and `future.keywords.and|or|not` upgrade a V1 module.
- **Parser**: hand-written recursive descent. Precedence tightest-first: other expressions, `not`, `and`, `or`, `with`. Accepts explicit `{ ... }` bodies as operands of `and`/`or`/`not`. Never throws on bad input: emits `Missing`/`Skipped` tokens and `ErrorNode`s, so the LSP always gets a tree.
- **Green/red tree**: green nodes are immutable, position-free, shareable across edits (incremental reparse re-uses unchanged rule subtrees); red nodes add parent pointers and absolute offsets lazily.
- **AstLowerer**: lowers a red tree to `Ast.Module` with the `v1/ast` node set. Lowering of a tree containing error nodes yields `null` for the affected rule plus diagnostics; other rules still lower.
- **Formatter**: prints from the lossless tree; must equal `opa fmt` byte-for-byte (golden-tested). Also exposes `FormatRange` for LSP range formatting and for canvas edits.
- **AstJsonWriter**: emits OPA's `opa parse --format json` shape for golden comparison.

### 2.2 OpaNet.Compiler

- **CompilerPipeline**: ordered list of `ICompilerStage` with OPA's stage names (`ResolveRefs`, `SetRuleTree`, `RewriteLocalVars`, `CheckTypes`, `BuildRuleIndices`, ...) kept one-to-one with `compile.go` so upstream diffs map to one class each. Adds `RewriteNegationV2` which, for modules whose effective baseline is V2, wraps the expansion of a negated composite expression in an implicit body (the v2 `not` semantics).
- **TypeChecker**: port of `check.go`; consumes `SchemaSet` (from `# METADATA` `schemas:` annotations and `--schema` inputs) to type `input`/`data`.
- **RuleIndex**: port of `index.go` incl. 1.23.0 support for indexing `and`/`or` operands.
- **Capabilities**: loads `capabilities.json` (OPA format); compile fails with `rego_type_error` / unknown-function errors when a builtin or feature (`rego_v2`, `rego_v2_import`, `keywords_in_refs`, `template_strings`; Appendix A, E5) is absent.
- **BuiltinCatalog**: the single declaration table (name, `FunctionType` args/result, `Nondeterministic`, `Categories`, docs) loaded from vendored `builtin_metadata.json` + `capabilities.json`. Feeds the type checker, the runtime registry (by name) and LSP completion/signature help.
- **SymbolTable / ReferenceResolver**: maps every `Ref`/`Var` occurrence to its definition (rule, function, local, import, package). Shared by the LSP (definition, references, rename, hover) and by the block projector (rule-reference operands).

### 2.3 OpaNet.Runtime

- **Value model** (section 3.3): ordering null < boolean < number < string < array < object < set; numbers keep `long` fast path and fall back to `BigInteger` / in-repo `BigDecimal`; strings compare by Unicode code point.
- **Evaluator**: port of `topdown/eval.go` -- continuation-passing, unification, virtual-document cache, early exit, comprehension indexing. Mirrors `evalNot`, `evalLogicalAnd`, `evalLogicalOr`; `and`/`or` short-circuit and yield at most one result.
- **Tracer**: `ITracer` receiving `TraceEvent`s (Enter, Exit, Eval, Redo, Fail, Note, Unify, Index) -- port of `topdown/trace.go`. The designer run panel consumes these.
- **BuiltinRegistry**: `name -> IBuiltinImplementation`. Registry construction validates that every builtin named by the **active** capabilities has an implementation and fails fast at `Build()` with `RegoConfigurationException(MissingBuiltins[])`. Because the default active capabilities are the supported profile (2.3.1), an ordinary `Build()` always passes this check.
- **InMemoryStore**: `IStore` with snapshot-isolated read transactions; data is a `RegoValue` tree. No disk store (D6).
- **Cancellation**: `CancellationToken` checked at every rule entry and every builtin call; deadline via `EvalOptions.Timeout` -> linked CTS; surfaced as `RegoEvalException(code: "eval_cancel_error")`.

#### 2.3.1 Supported capabilities profile (skeleton builtin set)

`Capabilities` has two well-known instances:

| Instance | Content | Used by |
| --- | --- | --- |
| `Capabilities.Opa_1_23_0` | The vendored OPA `capabilities.json` verbatim: 207 builtins, features `keywords_in_refs`, `rego_v1`, `rego_v2`, `rego_v2_import`, `template_strings` (Appendix A E5) | Explicit opt-in only (`WithCapabilities(Capabilities.Opa_1_23_0)`); conformance harness bookkeeping |
| `Capabilities.Supported` (**default**) | All five OPA 1.23.0 features + only those OPA 1.23.0 builtins for which the configured `BuiltinRegistry` has an implementation. Computed at `Build()` as `Opa_1_23_0.Builtins INTERSECT registry.Names`; never hand-maintained | `RegoEngineBuilder` default, CLI default, designer host, LSP completion / hover / signature help |

Consequences:

- An ordinary `Build()` never fails registry validation and never advertises an unimplemented builtin.
- A policy that calls a builtin outside the profile (e.g. `crypto.sha256` in this story) fails compilation with OPA's own undefined-function `rego_type_error`, exactly as `opa check --capabilities` would with a reduced capabilities file. LSP completion does not offer it.
- `WithCapabilities(Capabilities.Opa_1_23_0)` on an engine missing implementations throws `RegoConfigurationException` listing the missing names (fail fast, no silent gaps).
- The conformance harness classifies a case whose modules or query reference a builtin outside `Supported` as `Inconclusive("unsupported_builtin: <name>")`, reported separately from `exclusions.json`. Every other case must pass or be excluded.
- As follow-on stories add implementations, the profile grows automatically; no contract changes.

Skeleton builtin set registered by `OpaNet.Runtime` in this story (OPA builtin names):

| Group | Builtins |
| --- | --- |
| Operators and comparison | `assign`, `eq`, `equal`, `neq`, `lt`, `lte`, `gt`, `gte`, `internal.member_2`, `internal.member_3` |
| Numbers | `plus`, `minus`, `mul`, `div`, `rem`, `abs`, `round`, `ceil`, `floor`, `numbers.range`, `to_number`, `format_int` |
| Aggregates | `count`, `sum`, `product`, `max`, `min`, `sort` |
| Sets | `and`, `or`, `intersection`, `union` |
| Strings | `concat`, `contains`, `startswith`, `endswith`, `lower`, `upper`, `split`, `trim_space`, `replace`, `indexof`, `substring`, `sprintf` |
| Types | `is_string`, `is_number`, `is_boolean`, `is_array`, `is_set`, `is_object`, `is_null`, `type_name` |
| Arrays and objects | `array.concat`, `array.slice`, `object.get`, `object.keys`, `object.remove`, `object.union`, `object.filter` |
| Encoding | `json.marshal`, `json.unmarshal`, `base64.encode`, `base64.decode` |
| Other | `walk`, `print`, `internal.print`, `trace`, `internal.template_string` (emitted by the compiler for v2 template strings) |
| v2 coverage rule | Plus every builtin referenced by a corpus file that imports `rego.v2` (the harness lists them at M0; any missing one is added to this set), so A3 is never blocked by the profile |

### 2.4 Builtin plug-in packages

`OpaNet.Builtins.{Crypto,Net,GraphQL,JsonSchema}` each expose `static IRegoBuilder AddXxxBuiltins(this IRegoBuilder)`. They exist so embedders can trim heavy dependencies. In this story they are created with their extension method and injection seams but register no builtins (section 7), so they add nothing to `Capabilities.Supported`. All side-effecting builtins take their effectful dependency by injection (`HttpMessageHandler`, `IDnsResolver`, `IClock`, `IRandom`) so tests stay `in-process` (section 9).

### 2.5 OpaNet.Bundles

Reads a directory or `.tar.gz` (`System.Formats.Tar` + `GZipStream`), parses `.manifest` (`revision`, `roots`, `rego_version`, `file_rego_versions`, `metadata`), assigns each module its effective `RegoVersion` (precedence: `file_rego_versions` glob > manifest `rego_version` > in-module `import rego.v2` > engine default V2), merges `data.json`/`data.yaml` into the store at their directory path, and writes bundles for `opanet build`.

### 2.6 OpaNet (facade)

The only API embedders need. Owns the `RegoEngineBuilder -> RegoEngine -> PreparedQuery -> ResultSet` lifecycle (section 4.1). Thread-safety: `RegoEngine` and `PreparedQuery` are immutable and safe to share; each `EvaluateAsync` creates its own evaluator state.

### 2.7 OpaNet.LanguageServer

- **LanguageServerSession**: one per WebSocket connection; holds `DocumentStore` (uri -> `DocumentState`) and a `Workspace` (all modules + schemas + capabilities of the open workspace).
- **Analysis pipeline**: on `didChange`, reparse the document synchronously (incremental, lossless tree) and publish syntax diagnostics immediately; compile stages up to `CheckTypes` run on a debounce (default 250 ms, cancelled by newer versions) and publish compile/type diagnostics.
- **BlockProjector**: `(red tree, symbol table, types) -> ModuleModel` (section 3.6). Any construct it does not model becomes a `code` block with the exact source text.
- **BlockEditPlanner**: `(DocumentState, BlockEdit) -> TextEdit[]` or a typed rejection. Enforces the `and`/`or` scoping rule (Iterate/Assign only directly in a rule body or in an `explicitBody` group). Edits are planned on the lossless tree and only the affected expression range is re-printed via `Formatter.FormatRange`, so text outside the edited range is byte-identical.
- **BlockIdAllocator**: keeps block ids stable across edits that do not touch a node (see section 3.6.2).

### 2.8 OpaNet.Designer.Host

ASP.NET Core minimal APIs on Kestrel. Endpoints in section 4.5. Binds `127.0.0.1` by default. Applies a **designer capabilities profile** for evaluation: `http.send`, `net.lookup_ip_addr`, `opa.runtime` disabled unless `Designer:AllowNetworkBuiltins=true`. Hosts OTel (traces + metrics, OTLP exporter optional) and `/healthz`. Serves `wwwroot/` built from `web/designer`.

### 2.9 OpaNet.Cli (`opanet`)

`eval`, `test`, `fmt`, `check`, `build`, `parse` with flags mirroring `opa` where they exist (`--data/-d`, `--input/-i`, `--bundle/-b`, `--format`, `--v1-compatible` is NOT offered; `--rego-version 1|2` default 2, `--capabilities`, `--schema/-s`, `--fail`, `--fail-defined`). Output formats `json` and `pretty`. Exit codes: 0 ok, 1 policy/eval error, 2 usage error, 130 cancelled (the run's `CliRunContext.Cancellation` token fired; standard error reads `error: cancelled`, output written before the cancellation is kept, and `build` writes no archive).

### 2.10 web/designer

React + TypeScript strict + Vite. Modules (each an adapter boundary so React Flow / monaco-languageclient upgrades are contained):

| Module | Responsibility |
| --- | --- |
| `lsp/connection.ts` | Opens `ws://<host>/lsp`, one `MessageConnection` shared by Monaco and canvas |
| `editor/` | Monaco via `monaco-languageclient` v10 + `@typefox/monaco-editor-react`; the Monaco text model is the client-side source of truth |
| `canvas/` | Renders `ModuleModel` with dnd-kit nested sortables; converts drops to `BlockEdit`; never edits text directly |
| `canvas/blockEditClient.ts` | `rego/applyBlockEdit` -> apply returned `TextEdit[]` to the Monaco model as one undo stop -> request `rego/blockModel` |
| `schema/` | Schema tree for `input`/`data` from `rego/schemaTree` (section 4.4) |
| `inspector/` | Selected block properties, operator/group kind changes |
| `run/` | Input JSON editor, `POST /api/v1/eval`, result + trace overlay on canvas; `POST /api/v1/test` with coverage is follow-on (7) |
| `graph/` | Rule dependency graph (React Flow), read-only |
| `workspace/` | File list; load/save via `/api/v1/workspaces` |

### 2.11 tests/OpaNet.Conformance

Loads vendored YAML (YamlDotNet) into `ConformanceCase` records; one MSTest data row per case. Compares `want_result` (honoring `sort_bindings`), `want_error_code`, `want_error` (always a substring match, as upstream `testAssertErrorText`; `strict_error` only sets the engine's strict builtin errors). A set in a result binding is compared as the array of its sorted elements, as upstream compares `ast.JSON` values. Reads `testdata/opa-1.23.0/exclusions.json` -- every exclusion has a reason and an owner. Also runs the golden-based differential suites (section 9).

---

## 3. Data model

Entities are grouped by owning project. Field lists are the key fields that cross a component boundary; private caches are omitted. Exact C# signatures and validation rules belong to `tech-spec.md`.

### 3.1 Source and syntax (OpaNet.Syntax)

| Entity | Key fields | Notes |
| --- | --- | --- |
| `RegoVersion` (enum) | `V1 = 1`, `V2 = 2` | No `V0` (D1). Default `V2` |
| `SourceText` | `Uri`, `Text`, `LineStarts[]`, `Version` (LSP doc version, nullable) | Immutable; `WithChanges(TextChange[])` returns new instance |
| `TextSpan` | `Start`, `Length` (UTF-16 offsets) | Internal coordinate system |
| `Location` | `File`, `Row` (1-based), `Col` (1-based, code-point column as upstream's scanner counts), `Offset`, `Text` | Matches OPA JSON `location` |
| `SyntaxKind` (enum) | token kinds, trivia kinds, node kinds, `ErrorNode` | |
| `GreenNode` | `Kind`, `FullWidth`, `Children[]`, `Diagnostics[]` | Position-free, shared |
| `SyntaxNode` (red) | `Green`, `Parent`, `Position`, `Span`, `FullSpan` | Lazily created |
| `SyntaxToken` | `Kind`, `Text`, `LeadingTrivia[]`, `TrailingTrivia[]`, `IsMissing` | |
| `SyntaxTree` | `Source`, `Root`, `EffectiveVersion`, `Diagnostics[]` | `EffectiveVersion` after `import rego.v2` |
| `Diagnostic` | `Code` (OPA code: `rego_parse_error`, `rego_compile_error`, `rego_type_error`, `rego_unsafe_var_error`, `rego_recursion_error`), `Message` (OPA text verbatim), `Location`, `Severity`, `Span` | Same type flows to CLI, facade exceptions and LSP |

### 3.2 AST (OpaNet.Syntax, consumed by OpaNet.Compiler)

Node set mirrors `v1/ast` so the compiler port stays diffable.

| Entity | Key fields |
| --- | --- |
| `Module` | `Package`, `Imports[]`, `Rules[]`, `Annotations[]`, `Comments[]`, `RegoVersion` |
| `Package` | `Path: Ref`, `Location` |
| `Import` | `Path: Term`, `Alias: Var?`, `Location` |
| `Rule` | `Default: bool`, `Head`, `Body`, `Else: Rule?`, `Module` (back-ref), `Location` |
| `Head` | `Name: Var`, `Reference: Ref`, `Args: Term[]` (functions), `Key: Term?` (`contains`), `Value: Term?`, `Assign: bool`, `Kind` (`SingleValue`, `MultiValue`, `Function`) |
| `Body` | `Exprs: Expr[]` |
| `Expr` | `Index`, `Negated: bool`, `Terms` (one of: `Term`, `Term[]` call, `SomeDecl`, `Every`, `LogicalAnd`, `LogicalOr`), `With: With[]`, `Generated: bool`, `Location` |
| `LogicalAnd` / `LogicalOr` | `Operands: Expr[]` (each operand is an `Expr` or an explicit `Body`), `ExplicitBodies: bool[]` | v2 only |
| `Term` | `Value: AstValue` (Null, Boolean, Number, String, Var, Ref, Array, Object, Set, Call, ArrayComprehension, ObjectComprehension, SetComprehension, TemplateString), `Location` |
| `SomeDecl` | `Symbols: Term[]` (vars or `x in xs` / `k, v in xs`) |
| `Every` | `Key: Term?`, `Value: Term`, `Domain: Term`, `Body` |
| `With` | `Target: Term`, `Value: Term` |
| `TemplateString` | `Parts: (string or Term)[]`; enabled by the `template_strings` feature (implied by v2) |
| `Annotations` | `Scope`, `Title`, `Description`, `Schemas[]`, `Entrypoint`, `Custom` | From `# METADATA` blocks |

### 3.3 Values and data (OpaNet.Runtime)

| Entity | Key fields / invariants |
| --- | --- |
| `RegoValue` (abstract, immutable) | `Kind`; `CompareTo` implements OPA total order null < boolean < number < string < array < object < set |
| `RegoNull`, `RegoBoolean` | singletons |
| `RegoNumber` | `Int64? Small`, `BigDecimal? Big`, `string? RawText` (preserves JSON literal for round-trip); equality is exact, never via `double` |
| `RegoString` | `string Value`; `CodePointLength`, indexing/`substring` by `Rune` |
| `RegoArray` | `ImmutableArray<RegoValue>` |
| `RegoObject` | hash map + sorted key view for iteration (result order is observable) |
| `RegoSet` | hash set + sorted view |
| `IStore` / `InMemoryStore` | `Read(path) -> RegoValue?`, `Write(Transaction, path, value)`; snapshot read transactions |
| `Bindings` | `IReadOnlyDictionary<string, RegoValue>` per result |

### 3.4 Compilation and evaluation (OpaNet.Compiler, OpaNet.Runtime, OpaNet)

| Entity | Key fields |
| --- | --- |
| `Capabilities` | `Builtins[]`, `Features[]` (`rego_v1`, `rego_v2`, `rego_v2_import`, `keywords_in_refs`, `template_strings`), `FutureKeywords[]`, `AllowNet[]?`; loaded from OPA `capabilities.json` |
| `BuiltinDescriptor` | `Name`, `Decl: FunctionType` (`Args[]`, `Result`), `Nondeterministic`, `Categories[]`, `Description`, `Infix?` |
| `SchemaSet` | `Map<Ref, JsonSchema>` for `input`, `data.*` |
| `CompiledPolicySet` | `Modules[]` (post-rewrite), `RuleTree`, `RuleIndices`, `TypeEnv`, `Capabilities`, `Diagnostics[]` |
| `PreparedQuery` | `Query: Body` (compiled), `Policy: CompiledPolicySet`, `Store`, `Builtins`; immutable |
| `EvalOptions` | `Trace: TraceLevel` (`Off`, `Notes`, `Full`), `Timeout: TimeSpan?`, `StrictBuiltinErrors: bool`, `Metrics: bool`, `Now: DateTimeOffset?`, `Seed: int?` |
| `ResultSet` | `Results: Result[]`, `Allowed: bool` (single result whose single expression is `true`), `Trace: TraceEvent[]?`, `Metrics?` |
| `Result` | `Expressions: ExprValue[]` (`Value`, `Text`, `Location`), `Bindings` |
| `TraceEvent` | `Op` (`Enter`, `Exit`, `Eval`, `Redo`, `Fail`, `Note`, `Unify`, `Index`), `QueryId`, `ParentId`, `Node` (rule/expr), `Location`, `Locals: Bindings`, `Message?` |
| `RegoCompileException` | `Errors: Diagnostic[]` |
| `RegoEvalException` | `Code` (`eval_conflict_error`, `eval_type_error`, `eval_builtin_error`, `eval_cancel_error`), `Message`, `Location` |

### 3.5 Bundles (OpaNet.Bundles)

| Entity | Key fields |
| --- | --- |
| `Bundle` | `Manifest`, `Modules: BundleModule[]`, `Data: RegoObject`, `Etag?` |
| `BundleManifest` | `Revision`, `Roots[]`, `RegoVersion?` (1 or 2), `FileRegoVersions: Map<glob, int>`, `Metadata` |
| `BundleModule` | `Path`, `Raw: byte[]`, `EffectiveVersion: RegoVersion`, `Parsed: Module` |

### 3.6 Language server and designer (OpaNet.LanguageServer <-> web/designer)

| Entity | Key fields |
| --- | --- |
| `DocumentState` | `Uri`, `Version`, `SourceText`, `SyntaxTree`, `LastGoodRules: Map<ruleKey, RuleBlock>` (per-rule last good projection, see 3.6.3), `SyntaxDiagnostics[]`, `CompileDiagnostics[]`, `IdMap` |
| `Workspace` | `Id`, `RootUri`, `Documents[]`, `DataFiles[]`, `Schemas: SchemaSet`, `Capabilities`, `DefaultRegoVersion = V2` |
| `ModuleModel` | `uri`, `version` (doc version it was computed from), `regoVersion: 1 or 2`, `package`, `rules: RuleBlock[]`, `staleScope` (`none`, `rules`, `module`; see 3.6.3), `stale: boolean` (true iff `staleScope` is not `none`), `staleRuleIds: BlockId[]` (rules served from `LastGoodRules` because their current text has syntax errors; every rule id when `staleScope` = `module`) |
| `RuleBlock` | `id`, `kind` (`boolean`, `value`, `set`, `object`, `function`, `default`, `code`), `name` (for `code`: best-effort head name, else null), `range`, `body: GroupBlock or null` (always null for `code`), `text: string or null` (present iff `kind` = `code`: the exact current source text of the rule), `readOnly: boolean` (true for `code` rules and for every id in `staleRuleIds`; see 3.6.3 rule 3) |
| `GroupBlock` | `id`, `kind` (`all`, `any`, `none`), `explicitBody`, `children: ConditionBlock[]`, `range` |
| `ConditionBlock` | union: `GroupBlock`, `compare {op,left,right}`, `call {name,args}`, `iterate {form,vars,domain,body?}`, `assign {name,value}`, `code {text}` -- each with `id`, `range` |
| `Operand` | `kind` (`ref`, `literal`, `call`, `template`, `empty`, `code`), `text`, `type?` (from type checker), `expectedType?` (slot type), `range`; `kind:'empty'` is the projection of a slot placeholder variable (3.6.3) |
| `BlockEdit` | `uri`, `version`, `op` (see 4.4.2), `target: BlockId`, `parent?: BlockId`, `index?: int`, `payload` |
| `BlockEditResult` | Discriminated union, both variants carry `version` (the document version the planner resolved against): `{ kind: "applied", version, edits: TextEdit[] }` or `{ kind: "rejected", version, code, reason }` |
| `WorkspaceFile` (host) | `workspaceId`, `path`, `content`, `etag`; persisted by `IWorkspaceStore` |

The wire types above are the brief's `ModuleModel` / `RuleBlock` / `GroupBlock` / `ConditionBlock` / `Operand` verbatim, plus additive fields: `ModuleModel.version`, `ModuleModel.staleScope`/`stale`/`staleRuleIds`, `RuleBlock.kind = code` with `RuleBlock.text`/`readOnly`, `Operand.expectedType`, and `BlockEditResult.kind`/`version`. They are generated once from C# records into `web/designer/src/lsp/protocol.ts` so the two sides cannot drift.

#### 3.6.1 Projection rules (text -> blocks)

| Rego construct (v2) | Block |
| --- | --- |
| Rule body (top level) | `GroupBlock{kind:'all', explicitBody:false}` |
| `a and b and c` | `GroupBlock{kind:'all'}` (flattened chain) |
| `a or b` | `GroupBlock{kind:'any'}` |
| `not { ... }` / `not (a or b)` | `GroupBlock{kind:'none'}` whose children are the negated body |
| `x == y`, `!=`, `<`, `<=`, `>`, `>=`, `x in xs` | `compare` |
| `f(a, b)` as a statement | `call` |
| `some x in xs`, `every x in xs { }` | `iterate` |
| `x := expr` | `assign` |
| Anything else (comprehension statements, `with`, unification `=`, `else` chains, partial object refs in heads) | `code` with the exact source text |

#### 3.6.2 Block id stability

`BlockIdAllocator` assigns ids as `r<n>` / `b<n>` from a per-document counter. After each reparse it matches new nodes to the previous tree's nodes in order: (1) same green node instance (unchanged subtree, cheap pointer check), (2) same `kind` + same parent id + same normalized text, (3) same `kind` + same parent id + same sibling position. Unmatched nodes get fresh ids. A `BlockEdit` therefore always references ids from the `ModuleModel.version` it names; ids from older versions are rejected (see 4.4.2).

#### 3.6.3 Incomplete expressions: slot placeholders and per-rule partial projection

Canvas edits must never leave the document syntactically broken, otherwise the newly inserted block could not be projected. Two rules guarantee this:

1. **Slot placeholders are valid Rego.** An `Operand{kind:'empty'}` in a `BlockEdit` payload is written to source as a reserved placeholder variable `__slot_<n>__` (n = per-document counter), e.g. dropping `input.user.role` onto a group produces `input.user.role == __slot_3__`. This parses cleanly. The projector maps any variable matching `__slot_<digits>__` back to `Operand{kind:'empty', expectedType}`, so the block appears immediately and stays editable; `setOperand` on that slot replaces the variable text. The compiler reports the slot as an ordinary `rego_unsafe_var_error`, which the LSP re-labels with the message "Empty slot: choose a value" and the canvas focuses the slot in the inspector when the user clicks that diagnostic (no LSP code action needed). `/api/v1/eval` returns `422` while any slot remains, because the module does not compile. The `__slot_` prefix is documented as reserved for the designer.
2. **Planner post-check.** `BlockEditPlanner` applies its `TextEdit[]` to an in-memory copy and reparses it before replying. If the result contains any error node that the original did not, the edit is rejected with `would_break_syntax` instead of being returned. A canvas edit therefore can never be the cause of a stale view.

Syntax errors can still come from typing in Monaco. For those, projection is **per rule**, not per module: each top-level rule whose subtree has no error node is projected from the current text; a rule whose subtree contains an error node is served from `DocumentState.LastGoodRules[ruleKey]` (ruleKey = rule head name + ordinal among same-named rules) and its id is listed in `staleRuleIds`. A rule with errors and no previous good projection (or a rule head the projector does not model) is returned as `RuleBlock{kind:'code', text, body:null, readOnly:true}`. Package and import errors set `staleScope = module`: every rule is served from `LastGoodRules` (or as `code` when absent) and every rule id is listed in `staleRuleIds`. `staleScope` is `rules` when only some rules are stale and `none` otherwise.

3. **Stale and code blocks are never edit targets.** A matching `version` proves only that the *document* is current, not that a cached range is. Therefore `BlockEditPlanner` resolves every id in a `BlockEdit` (`target`, `parent`, and any id inside `payload`) **only** against the fresh per-rule projection of that version; it never plans against a `LastGoodRules` range and never remaps cached ranges. Rejections: `stale_target` when any referenced id belongs to a rule in `staleRuleIds` (including blocks nested inside it, and moves whose source or destination is such a rule); `stale_model` for every op, including `insertRule`, while `staleScope` = `module` (the insertion point depends on package/import layout that cannot be trusted); `unmodelled_target` for any id inside a `code` rule or `code` condition. Client rendering contract: `code` rules render as a read-only monospace card showing `text` with an "Edit in text editor" action that reveals `range` in Monaco; stale rules render greyed with a "stale -- fix syntax errors" badge; neither exposes drop targets or drag handles, neither is used for canvas-to-Monaco selection sync, and the S6 trace overlay is not drawn on them (their ranges may not match the current text). When `staleScope` = `module` the whole canvas is read-only with a banner.

---

## 4. Interfaces between components

### 4.1 Facade API (embedders, CLI, host -> OpaNet)

```csharp
namespace OpaNet.Rego;

public sealed class RegoEngineBuilder
{
    public RegoEngineBuilder WithRegoVersion(RegoVersion version);           // default V2
    public RegoEngineBuilder WithCapabilities(Capabilities capabilities);     // default: Capabilities.Supported (2.3.1)
    public RegoEngineBuilder AddModule(string path, string text);
    public RegoEngineBuilder AddBundle(Bundle bundle);
    public RegoEngineBuilder AddData(JsonDocument data, string? path = null);
    public RegoEngineBuilder AddSchema(string reference, JsonDocument schema);
    public RegoEngineBuilder ConfigureBuiltins(Action<IBuiltinRegistryBuilder> configure);
    public RegoEngine Build();                                               // throws RegoCompileException; RegoConfigurationException if explicit capabilities name unimplemented builtins
}

public sealed class RegoEngine
{
    public CompiledPolicySet Policy { get; }
    public PreparedQuery Prepare(string query);                              // throws RegoCompileException
}

public sealed class PreparedQuery
{
    public Task<ResultSet> EvaluateAsync(JsonDocument? input = null, EvalOptions? options = null,
                                         CancellationToken cancellationToken = default);
    public Task<ResultSet> EvaluateAsync(RegoValue? input, EvalOptions? options = null,
                                         CancellationToken cancellationToken = default);
}

public static class RegoTestRunner                                           // FOLLOW-ON (7): used by CLI 'test' and /api/v1/test
{
    public static Task<TestReport> RunAsync(RegoEngine engine, TestRunOptions options, CancellationToken ct);
}
```

### 4.2 Internal seams (between engine projects)

| Interface | Implemented by | Consumed by | Contract |
| --- | --- | --- | --- |
| `IRegoParser.Parse(SourceText, ParserOptions) -> SyntaxTree` | `OpaNet.Syntax.Parser` | Compiler, LSP, Bundles, CLI `fmt`/`parse` | Never throws; diagnostics on tree |
| `IAstLowerer.Lower(SyntaxTree) -> (Module?, Diagnostic[])` | Syntax | Compiler, LSP | Rules with error nodes are dropped, others lowered |
| `ICompilerStage.Run(CompilerContext)` | Compiler stages | `CompilerPipeline` | Stage names = OPA stage names; `StopAfter(stageName)` supported (LSP stops after `CheckTypes`) |
| `IBuiltinImplementation.Invoke(BuiltinContext, ReadOnlySpan<RegoValue> args) -> RegoValue?` | Runtime + builtin packages | Evaluator | `null` = undefined; throw `BuiltinException` for errors; context carries `CancellationToken`, `IClock`, `IRandom`, `HttpMessageHandler`, `IDnsResolver`, per-query cache |
| `ITracer.Trace(TraceEvent)` | `BufferedTracer`, `NullTracer` | Evaluator | Synchronous, must not throw |
| `IStore` | `InMemoryStore` | Evaluator, Bundles | Snapshot reads |
| `IWorkspaceStore` | `FileSystemWorkspaceStore` (default), `InMemoryWorkspaceStore` (tests) | Host | `List`, `Read`, `Write(etag)`, `Delete`; optimistic concurrency via etag |
| `IBundleSource` | `DirectoryBundleSource`, `TarGzBundleSource(Stream)`, `InMemoryBundleSource` | `BundleReader` | Enumerates `(path, bytes)`; lets bundle semantics be tested without the file system (9.1 A11a) |
| `IFileSystemView` | `PhysicalFileSystemView`, `InMemoryFileSystemView` | `OpaNet.Cli` (`CliApp.Run(args, IConsole, IFileSystemView)`) | All CLI file reads/writes go through it; `Program.Main` passes the physical view (9.1 A12a/A12b) |

### 4.3 CLI (`opanet`) -> facade

| Command | Facade path | Output |
| --- | --- | --- |
| `opanet eval -d policy/ -i input.json 'data.authz.allow'` | Builder -> `Prepare` -> `EvaluateAsync` | `opa eval --format json` shape |
| `opanet test policy/` (follow-on, 7) | `RegoTestRunner` | pass/fail per `test_` rule, coverage optional |
| `opanet fmt [-w] file.rego` | `Formatter` | `opa fmt` bytes |
| `opanet check [--strict] [-s schema/] policy/` | Builder `Build()` | diagnostics JSON/pretty |
| `opanet build -b policy/ -o bundle.tar.gz` | `BundleWriter` | bundle |
| `opanet parse --format json file.rego` | `AstJsonWriter` | `opa parse` JSON shape |

### 4.4 Language server protocol (web/designer <-> OpaNet.LanguageServer over `ws://host/lsp`)

JSON-RPC 2.0, LSP 3.17 framing as plain WebSocket text messages (no `Content-Length` header; one message per frame).

#### 4.4.1 Standard methods

| Method | Server behavior |
| --- | --- |
| `initialize` | Client passes `initializationOptions: { workspaceId, defaultRegoVersion: 2 }`; server loads the workspace and advertises the capabilities below |
| `textDocument/didOpen`, `didChange` (incremental), `didClose`, `didSave` | Update `DocumentState`; reparse; schedule compile |
| `textDocument/publishDiagnostics` (server -> client) | Syntax diagnostics immediately; compile/type diagnostics after debounce; diagnostic `code` = OPA error code |
| `textDocument/completion` | Keywords per baseline, builtins from `BuiltinCatalog`, rules/packages in workspace, `input.`/`data.` paths from `SchemaSet` |
| `textDocument/signatureHelp` | Builtin decls, user function heads |
| `textDocument/hover` | Inferred type, builtin docs, rule annotations |
| `textDocument/definition`, `textDocument/references`, `textDocument/rename` (follow-on, 7) | `ReferenceResolver` |
| `textDocument/formatting`, `rangeFormatting` | `Formatter` |
| `textDocument/semanticTokens/full` (follow-on, 7) | Token kinds + resolved symbol kinds |
| `textDocument/documentSymbol` | Package and rules |
| `textDocument/codeAction` (follow-on, 7) | Add `import rego.v2`; convert sibling rule bodies to `or`; wrap in `not { }` |

#### 4.4.2 Custom methods (canvas)

| Method | Params | Result | Errors |
| --- | --- | --- | --- |
| `rego/blockModel` | `{ textDocument: {uri} }` | `ModuleModel` for the server's current version, projected per rule (3.6.3): rules without syntax errors are fresh; rules with syntax errors come from `LastGoodRules` and are listed in `staleRuleIds` | `-32602` unknown uri |
| `rego/applyBlockEdit` | `BlockEdit` = `{ uri, version, op, target, parent?, index?, payload }` with `op` in `insert`, `move`, `delete`, `setGroupKind`, `setOperator`, `setOperand`, `insertRule`, `wrapInGroup`; `empty` operands are written as `__slot_<n>__` placeholders (3.6.3) | `BlockEditResult` (3.6): `{ kind: "applied", version, edits: TextEdit[] }` (echoes the version the edits are valid for) or `{ kind: "rejected", version, code, reason }` | `-32801` ContentModified when `version` != server version; rejection codes: `scope_binding_in_operand` (Iterate/Assign into a non-explicit `and`/`or` operand), `unknown_block`, `unmodelled_target` (edit into a `code` block), `invalid_payload`, `would_break_syntax` (post-check found a new error node), `stale_target` (an id belongs to a rule in `staleRuleIds`), `stale_model` (`staleScope` = `module`; all ops rejected) -- see 3.6.3 rule 3. Every rejection also carries `version` |
| `rego/schemaTree` | `{ workspaceId }` | Tree of `{ path, type, children[] }` for `input` and `data` | -- |

Contract: `applyBlockEdit` is **pure** -- it does not mutate server state. The client applies the edits to Monaco, which sends `didChange`; the server state advances only through `didChange`. This keeps exactly one path for text mutation and makes Monaco undo/redo cover canvas edits.

Client-side version guard (`blockEditClient`, mandatory):

1. Before sending, flush any pending `didChange` so the server is at the Monaco model's current LSP version, then send `applyBlockEdit` with that `version` and remember it as `requestVersion`.
2. At most **one** block edit is in flight per document; further drops while it is pending are refused on the canvas with a "busy" cursor (no queueing, so no edit is planned against a version that is about to change).
3. When the reply arrives, compare `reply.version` and the Monaco model's current LSP version with `requestVersion`. Apply the edits (one `pushEditOperations` call, one undo stop) **only if all three are equal**. The check and the apply run in the same synchronous JS task, so no keystroke can interleave between them.
4. If they differ (user typed while the request was pending) or the server answered `-32801` ContentModified: discard the edits, request `rego/blockModel` for the new version, re-resolve the target ids (stable per 3.6.2), and retry **once**. If the retry is stale or a target id no longer exists, drop the gesture and show "Document changed -- drop again". Stale edits are never applied to shifted ranges. A `kind: "rejected"` reply (any code, including `stale_target` / `stale_model`) is never retried automatically; the canvas shows `reason` and re-renders from the latest `ModuleModel`.

### 4.5 Host HTTP API (web/designer -> OpaNet.Designer.Host)

| Method + path | Request | Response |
| --- | --- | --- |
| `GET /lsp` (WebSocket upgrade) | -- | LSP session (4.4) |
| `POST /api/v1/eval` | `{ workspaceId?, modules?: [{path,text}], data?: object, input?: any, query: string, regoVersion?: 1 or 2, trace?: "off" or "notes" or "full", timeoutMs?: int }` | `200 { results, trace?, metrics, durationMs }`; `422 { errors: Diagnostic[] }` for compile errors; `408 { code: "eval_cancel_error" }` on timeout; `400` on bad JSON |
| `POST /api/v1/test` (follow-on, 7) | `{ workspaceId, filter?, coverage?: bool }` | `{ tests: [{name, package, passed, durationMs, error?}], coverage? }` |
| `GET /api/v1/workspaces` | -- | `[{ id, name }]` |
| `GET /api/v1/workspaces/{id}/files` | -- | `[{ path, etag }]` |
| `GET/PUT/DELETE /api/v1/workspaces/{id}/files/{*path}` | `PUT` body = text, `If-Match: etag` | `200`/`201` with `ETag`; `412` on etag mismatch |
| `GET /healthz` | -- | `200 { status, version, opaCapabilities: "1.23.0" }` |
| `GET /` and static | -- | `wwwroot` designer bundle |

Limits (config, defaults): request body 1 MiB, eval timeout 5 s (max 30 s), trace events cap 50,000 (truncated flag set), one LSP session per WebSocket, max 16 concurrent sessions.

---
## 5. End-to-end sequence flows

Notation: `A -> B: message` is a call or send; `A <-- B: reply` is the response. Numbers are steps.

### S1. Embedder evaluates a v2 policy (library path)

```
Embedder           RegoEngineBuilder      Parser/Lowerer     CompilerPipeline      PreparedQuery/Evaluator
   | 1 AddModule("authz.rego", text), AddData(json)
   | 2 Build() ------->|
   |                   | 3 Parse(SourceText, V2) ->|
   |                   |<-- 4 SyntaxTree + diags --|
   |                   | 5 Lower -> Module (RegoVersion=V2)
   |                   | 6 Run stages ------------------------------>|
   |                   |      (ResolveRefs ... RewriteNegationV2 ... CheckTypes ... BuildRuleIndices)
   |                   |<-- 7 CompiledPolicySet or RegoCompileException(errors[]) --|
   |<-- 8 RegoEngine --|
   | 9 Prepare("data.authz.allow") -> compiles query body against Policy
   | 10 EvaluateAsync(input, EvalOptions{Trace=Off}, ct) ------------------------------->|
   |                                                       11 eval rules via RuleIndex, |
   |                                                          evalLogicalOr / evalNot,  |
   |                                                          builtins via registry     |
   |<-- 12 ResultSet { Results, Allowed } ------------------------------------------------|
```

Failure branches: step 7 throws `RegoCompileException` whose `Errors` carry OPA codes and verbatim messages; step 11 cancellation -> `RegoEvalException("eval_cancel_error")`.

### S2. v2 `not` semantics differ from v1 for the same text

1. Module A has `import rego.v2`; module B has none and the engine baseline is set to `V1`. Both contain `deny if not input.user.roles[_] == "admin"` style composite negation where an intermediate ref is undefined.
2. Parser records `EffectiveVersion` V2 for A and V1 for B.
3. `RewriteNegationV2` runs only for A: it wraps the expansion of the negated composite expression in an implicit body.
4. Evaluation: for A an undefined intermediate makes `not` **succeed**; for B the rule **fails** (v1 behavior).
5. Proof: conformance `negation` v2 files plus a dedicated paired unit test (section 9, area A3).

### S3. Typing in the editor -> diagnostics and canvas refresh

```
Monaco          LSP client      Host /lsp ws      LanguageServerSession       BlockProjector
  | 1 keystroke  |                  |                    |
  |------------->| 2 didChange(v=7, incremental) ------->|
  |              |                  |                    | 3 SourceText.WithChanges; incremental reparse
  |              |<----- 4 publishDiagnostics(syntax, v=7) (immediate)
  |              |                  |                    | 5 debounce 250ms (cancelled by v=8)
  |              |                  |                    | 6 CompilerPipeline.StopAfter(CheckTypes)
  |              |<----- 7 publishDiagnostics(syntax+compile+type, v=7)
  | canvas: 8 on diagnostics for v=7, request rego/blockModel(uri) ----->|
  |              |                  |                    | 9 project tree -> ModuleModel(v=7)
  |<----------------------------------------------------- 10 ModuleModel
  | 11 canvas re-renders; selection mapped by BlockId
```

Branch: if v=7 has syntax errors in some rules, step 9 projects the error-free rules from v=7 and serves the broken rules from `LastGoodRules`, listing their ids in `staleRuleIds` (3.6.3); the canvas shows the fresh rules normally and keeps the last good view of the broken rules, marked stale and read-only (3.6.3 rule 3): a drop onto them is impossible in the UI, and a racing `applyBlockEdit` that names one of their ids is rejected `stale_target`. A package/import error yields `staleScope = module` and a read-only canvas; edits return `stale_model`.

### S4. Canvas drag-and-drop (interaction 3: schema field dropped onto a group)

```
Canvas (dnd-kit)     BlockEditClient       LanguageServer (BlockEditPlanner)      Monaco model
 | 1 drop input.user.role onto GroupBlock b12 at index 2
 |------------------->| 2 flush pending didChange; requestVersion := 7; mark doc "edit in flight"
 |                    |   rego/applyBlockEdit { uri, version:7, op:"insert",
 |                    |      parent:"b12", index:2,
 |                    |      payload:{ kind:"compare", op:"==", left:{kind:"ref",text:"input.user.role"},
 |                    |                right:{kind:"empty"} } } ------------->|
 |                    |                         3 check version==7, b12 exists, scope rules ok
 |                    |                         4 synthesize Expr `input.user.role == __slot_3__`;
 |                    |                           print with Formatter.FormatRange
 |                    |                         5 compute minimal TextEdit[] inside b12's range only;
 |                    |                           reparse in memory: no new error node (else would_break_syntax)
 |                    |<------------------------ 6 { version:7, edits:[...] }
 |                    | 7 guard: reply.version == requestVersion == model LSP version (all 7)?
 |                    |     no  -> discard, refetch blockModel, retry once (4.4.2 guard step 4)
 |                    |     yes -> model.pushEditOperations(edits) as ONE undo stop ----------->|
 |                    |                                         8 didChange(v=8) -> S3 steps 2-10
 |<------------------- 9 ModuleModel(v=8): new compare block (fresh, not stale); right operand is
 |                       Operand{kind:'empty', expectedType from checker}; diagnostic "Empty slot"
 | 10 user fills the slot in the inspector -> applyBlockEdit{op:"setOperand"} replaces __slot_3__
```

Other interactions map to `op`: palette block -> `insert`; schema field onto operand -> `setOperand`; reorder/move -> `move`; rule onto operand -> `setOperand` with `kind:"ref"`; inspector group kind change -> `setGroupKind` (rewrites `and` <-> `or`, or wraps in `not { }`). Undo/redo is Monaco's own stack; each undo produces a `didChange` and therefore a fresh `ModuleModel`.

### S5. Rejected drop (and/or scoping rule)

1. User drags an Iterate block (`some x in input.items`) into an `any` group that is not an explicit body.
2. `applyBlockEdit` returns `{ kind: "rejected", version: 8, code: "scope_binding_in_operand", reason: "Variables bound inside an 'or' operand are not visible outside it; wrap the operand in { } first." }`.
3. Canvas shows the reason on the drop target; no text change, no `didChange`, no undo entry.
4. Canvas pre-validates with the same rule (shared table generated from C#) for hover feedback, but the server's answer is authoritative.

### S6. Run panel: evaluate with input, show trace on canvas

```
Run panel          Host /api/v1/eval            OpaNet facade                 Canvas
 | 1 POST { workspaceId, query:"data.authz.allow", input, trace:"full", timeoutMs:5000 }
 |-------------------->| 2 load workspace files (IWorkspaceStore) + unsaved buffers from request.modules
 |                     | 3 Builder(V2, designer capabilities profile).Build()
 |                     |     -> 422 { errors } on compile failure
 |                     | 4 Prepare(query).EvaluateAsync(input, Trace=Full, CTS(timeout))
 |                     |<-- 5 ResultSet + TraceEvent[]
 |<-- 6 200 { results, trace, metrics, durationMs }
 | 7 map TraceEvent.Location -> BlockId via current ModuleModel ranges -------------->|
 |                                                       8 overlay: fired / failed / not reached per fresh block (not on stale/code rules)
```

Note: the run panel sends unsaved Monaco buffers in `modules` so the result matches what the user sees; the server never reads the LSP session's buffers (keeps LSP and eval isolated, section 1.1).

### S7. CLI: evaluate a v2 bundle

1. `opanet eval -b bundle.tar.gz -i input.json data.authz.allow --format json`.
2. `BundleReader` opens tar.gz, reads `.manifest` (`rego_version: 2`, `file_rego_versions`), assigns each module's `EffectiveVersion`.
3. Builder adds the bundle (modules + data at roots), `Build()`, `Prepare`, `EvaluateAsync`.
4. JSON writer emits the `opa eval --format json` shape; exit code 0 (or 1 with `--fail` on undefined).

### S8. Conformance run (gate)

1. `dotnet test tests/OpaNet.Conformance` enumerates the `testdata/opa-1.23.0/cases/**/*.yaml` files compiled into the test assembly as embedded resources (9.0 rule 5) via `[DynamicData]`.
2. For each case: build engine with case `modules`, `data`; set baseline V1 unless the module imports `rego.v2`; prepare `query`; evaluate with `input`.
3. Compare `want_result` (sorting bindings if `sort_bindings`), or `want_error_code` + `want_error` (substring, whether or not `strict_error` is set; `strict_error` is the engine's strict-builtin-errors option). Sets in result bindings compare as their sorted arrays (upstream `ast.JSON`).
4. Cases listed in `exclusions.json` are reported `Inconclusive` with their reason; cases that reference a builtin outside `Capabilities.Supported` are reported `Inconclusive("unsupported_builtin: <name>")` (2.3.1); any other failing case fails the gate.
5. Summary metric `conformance.pass_count` written to the test log so progress is a number from week one.

---

## 6. Cross-cutting concerns

### 6.1 Concurrency and lifetimes

- Engine objects (`RegoEngine`, `PreparedQuery`, `CompiledPolicySet`, values, green nodes) are immutable and freely shared across threads.
- One `LanguageServerSession` per WebSocket; requests for a session are processed on a serialized queue per document (StreamJsonRpc synchronization context), compile work runs on the thread pool and is cancelled by newer document versions.
- `IWorkspaceStore` writes are etag-guarded; concurrent sessions on one workspace see each other's saves only on reload (no live collaboration, D6).

### 6.2 Observability (SLIs first)

The engine emits through `System.Diagnostics` only; the host wires OpenTelemetry 1.9.0 (already pinned) to export.

| Signal | Name | Kind / tags | Emitted by |
| --- | --- | --- | --- |
| Compile latency | `opanet.compile.duration` | histogram ms; `outcome`=ok/error, `rego_version` | Compiler |
| Eval latency | `opanet.eval.duration` | histogram ms; `outcome`=ok/undefined/error/cancelled | Runtime |
| Builtin errors | `opanet.builtin.errors` | counter; `builtin` | Runtime |
| LSP request latency | `opanet.lsp.request.duration` | histogram ms; `method`, `outcome` (`ok`/`error`) | LanguageServer |
| Diagnostics freshness | `opanet.lsp.diagnostics.lag` | histogram ms from `didChange` to compile diagnostics | LanguageServer |
| Block edit rejections | `opanet.blockedit.rejections` | counter; `code` | LanguageServer |
| Active sessions | `opanet.lsp.sessions.active` | up-down counter | Host |
| Spans | `ActivitySource("OpaNet.Rego")`: `rego.compile`, `rego.eval`; host: `lsp.request`, `http.server` | trace context propagated from HTTP/WebSocket upgrade into eval | all |

Designer-host SLOs (owner: language-services engineer; runbook `docs/runbooks/designer-host.md`, created with the host):

| SLI | SLO | Kill switch |
| --- | --- | --- |
| `rego/applyBlockEdit` p95 latency | < 100 ms on a 500-line module | `Designer:CanvasEnabled=false` (designer falls back to text-only) |
| Compile diagnostics lag p95 | < 750 ms (incl. 250 ms debounce) | `Lsp:CompileDebounceMs` raise |
| `/api/v1/eval` non-policy error rate | < 0.5 % of requests | `Designer:EvalEnabled=false` |
| Network builtins in designer | 0 calls unless enabled | `Designer:AllowNetworkBuiltins` (default false) |

### 6.3 Security

- Host binds `127.0.0.1` by default; non-loopback binding requires explicit `Urls` config. No authentication: the host is a local single-user tool (D11). Because loopback binding alone does not stop a hostile web page (DNS rebinding makes its own host name resolve to `127.0.0.1`; browsers open cross-site WebSockets freely), the host also accepts only `localhost`, `127.0.0.1` and `[::1]` as `Host` (`AllowedHosts` default, `400` otherwise; an operator who binds another address sets `AllowedHosts`), and refuses a state-changing `/api/v1` request or a `/lsp` upgrade whose `Origin` is present but is not the host's own with `403 opanet_foreign_origin`. A shared, authenticated deployment is out of scope for this story; `IWorkspaceStore` is the seam a later Git-backed store would plug into.
- Eval sandbox: designer capabilities profile removes `http.send`, `net.lookup_ip_addr`, `opa.runtime`; timeouts and body limits in 4.5; trace size cap.
- Workspace paths are normalized and confined to the workspace root (reject `..`, absolute paths, symlinks out of root).
- Regex builtins use `RegexOptions.NonBacktracking` (linear time) after RE2 syntax translation, removing ReDoS exposure from policy-supplied patterns.

### 6.4 Error model

One `Diagnostic` type (3.1) end to end: parser/compiler -> `RegoCompileException.Errors` -> CLI output / `422` body / LSP `Diagnostic.code`. Messages are ported verbatim from OPA so the 250 `want_error` conformance cases can pass.

### 6.5 Upstream re-sync

Compiler stages and evaluator files map one-to-one to `compile.go` / `eval.go`; each C# file header names its upstream file and the pinned commit. A re-sync updates `testdata/opa-1.23.0` (renamed per version), `capabilities.json`, regenerates goldens off-gate (9.3), and diffs `v1/ast` stage by stage.

---

## 7. Story increment boundary

The brief sizes the full target at ~42 engineer-months; this story is 13 points. This architecture describes the **complete target shape** so component boundaries, data model and wire contracts are fixed once. The operator has decided (D9) that this story delivers a **vertical walking skeleton**. The table below is the committed scope; the right-hand column is follow-on work for later stories and is not part of this story's acceptance.

| Component | Committed in this story (walking skeleton) | Follow-on stories |
| --- | --- | --- |
| Solution and CI | Every project in 1.2 created, `net10.0` only (D2), referenced from `OpaNet.sln`, built and tested by `build.yml`; `npm ci && npm test` step for `web/designer`; Playwright as a separate CI-only job (D10) | NuGet publishing of every packable project, `opanet` dotnet tool release |
| Conformance harness | `tests/OpaNet.Conformance` runs the whole embedded corpus and reports pass / excluded / unsupported-builtin counts (S8); golden comparison suites A2, A6, A7 | Raising the pass count to 100% |
| `OpaNet.Syntax` | Lossless parser, v1 and v2 baselines, AST lowering, formatter, AST JSON writer | -- (complete) |
| `OpaNet.Compiler` | Stages needed to compile every corpus module, incl. `RewriteNegationV2`, type checker with schemas, rule index, capabilities loading | Remaining long-tail `want_error` text parity |
| `OpaNet.Runtime` | Value model, evaluator with `evalNot`/`evalLogicalAnd`/`evalLogicalOr`, tracer, `InMemoryStore`, the **skeleton builtin set** of 2.3.1 | All other builtin groups up to the 207 in OPA 1.23.0 |
| Builtin packages `Crypto`, `Net`, `GraphQL`, `JsonSchema` | Projects exist with their `AddXxxBuiltins` extension and injected seams; they register **no** builtins yet, so they add nothing to the supported profile | Their builtins (`crypto.*`, `io.jwt.*`, `net.*`, `http.send`, `graphql.*`, `json.*_schema`) |
| `OpaNet.Bundles` | Directory and `.tar.gz` read and write, manifest with `rego_version` / `file_rego_versions` | Bundle signing |
| `OpaNet` facade, `OpaNet.Cli` | API in 4.1 (without `RegoTestRunner`); CLI `eval`, `fmt`, `check`, `parse`, `build` | `RegoTestRunner`, CLI `test`, coverage |
| `OpaNet.LanguageServer` | Diagnostics, completion, hover, signature help, formatting, document symbols, `rego/blockModel`, `rego/applyBlockEdit`, `rego/schemaTree` | Definition, references, rename, semantic tokens, code actions |
| `OpaNet.Designer.Host` | `/lsp`, `/api/v1/eval`, workspace endpoints, static files, OTel, `/healthz`; loopback only (D11) | `/api/v1/test` |
| `web/designer` | Monaco shell, canvas rendering every block kind incl. `code` fallbacks, the six drag-and-drop interactions, inspector, run panel with trace overlay | Test and coverage UI, rule dependency graph (React Flow) |
| Benchmarks | Project created, not run in CI | Baseline and performance target |

Follow-on work reuses the contracts in sections 3 and 4 unchanged; it only grows the supported builtin profile and adds handlers behind existing interfaces.

---

## 8. Alignment notes for sibling documents

- `tech-spec.md` should own: exact C# signatures for section 4.1/4.2, the full `BlockEdit.payload` schema per `op`, error-code catalog, and package versions to add to `Directory.Packages.props` (YamlDotNet, NodaTime, JsonSchema.Net, StreamJsonRpc, Microsoft.AspNetCore.Mvc.Testing; CommandLineParser and BenchmarkDotNet are already pinned).
- `implementation-plan.md` must create projects with `<TargetFrameworks>net10.0</TargetFrameworks>` overrides (D2), including test projects (on Windows they otherwise inherit `net462;net10.0`), and extend `build.yml` with a Node step (`npm ci && npm test` in `web/designer`) and pack steps for each packable project in 1.2.
- `e2e-scenarios.md` should script S1-S8 and label each scenario with the proof strategy from section 9. Browser scenarios (A17) are CI-only and never gate-blocking (D10); every gate-blocking designer scenario must be expressed through A14, A15 or A16.
- `implementation-plan.md` and `e2e-scenarios.md` must scope to the walking skeleton in section 7 (D9) and must not assume builtins outside the supported profile of 2.3.1.
- Deviations from the brief (all deliberate): MSTest instead of xUnit (D8); CommandLineParser instead of System.CommandLine; assembly names `OpaNet.*` instead of `Rego.*` (D7); additive wire fields in 3.6 (`version`, `staleScope`/`stale`/`staleRuleIds`, `RuleBlock` kind `code` with `text`/`readOnly`, `expectedType`, `BlockEditResult.kind`/`version`, rejection codes `stale_target`/`stale_model`) and the `__slot_<n>__` placeholder convention (3.6.3).

---

## 9. Test & Environment Contract

Gate facts: the gate runs `dotnet test OpaNet.sln` and, for the designer, `npm ci && npm test` under `web/designer`. It has **no docker, no pre-provisioned services, and no `opa` binary**; Node.js is available. Package restore (`dotnet restore`, `npm ci` from the committed `package-lock.json`) is a build step, not a test-time dependency.

### 9.0 Provisioning policy (single rule set for every area)

1. **Nothing pre-exists.** Every dependency a test needs is created by the test run itself and torn down by it.
2. **Ports are always OS-assigned** (bind `127.0.0.1:0`, read the actual port back). No fixed ports anywhere.
3. **No non-loopback network** at test time. Loopback sockets are allowed **only** inside the named fixtures `service:loopback-http` and `service:designer-host-process`.
4. **Services run inside the test process**, with exactly one listed exception: A17's child processes (`service:designer-host-process`, `service:chromium`), because a real browser cannot run inside the .NET test process.
5. **Fixture data is embedded.** Vendored corpus YAML, goldens, schemas and test certificates are compiled into each test assembly as `EmbeddedResource` and read with `Assembly.GetManifestResourceStream`. Loading them is therefore not file-system I/O, and corpus-based areas stay `in-process`.

Strategy definitions as used below:

| Strategy | Meaning in this story | Provided by |
| --- | --- | --- |
| `in-process` | Pure logic in memory. No file system, socket, clock, DNS, or child process at test time (injected `IClock`, `IRandom`, `HttpMessageHandler`, `IDnsResolver`, in-memory `IFileSystemView`) | The test assembly alone |
| `golden` | Comparison against committed snapshots generated off-gate by `opa` 1.23.0 or by a previous reviewed run (9.3); gate only compares | Embedded resources |
| `service:local-fs` | Real file system | `TempDirFixture`: creates `Path.GetTempPath()/opanet-tests/<guid>`, deletes it in cleanup. Every OS provides a temp dir; no setup on the gate |
| `service:loopback-http` | Real HTTP stack | `LoopbackHttpFixture`: Kestrel inside the test process on `127.0.0.1:0`, port read from `IServerAddressesFeature`. Ships with the .NET SDK; no extensions |
| `service:designer-host` | The full ASP.NET Core host pipeline | `DesignerHostFactory : WebApplicationFactory<Program>` (`Microsoft.AspNetCore.Mvc.Testing`) using `TestServer`: in-memory transport, **no socket**; `TestServer.CreateWebSocketClient()` for `/lsp` |
| `service:designer-host-process` | Host as a real process (A17 only) | Playwright `globalSetup` starts `dotnet <built OpaNet.Designer.Host.dll> --urls http://127.0.0.1:0 --Workspace:Root <temp dir>`, parses the `Now listening on:` log line for the port, exports it as `baseURL`, kills the PID in `globalTeardown` |
| `service:chromium` | Real browser (A17 only) | Playwright-launched child process; binary from `npx playwright install chromium` (network download at CI setup). Used only in the CI-only Playwright job, never on the gate (D10) |
| `lab` | Physical hardware | Not used in this story |

### 9.1 Proof strategy per acceptance area

| # | Acceptance area | Proof strategy | Dependency and how the gate provides it |
| --- | --- | --- | --- |
| A1 | Lossless parse: parse-then-print every corpus module yields identical bytes; broken input still yields a tree | `in-process` | Embedded corpus (`testdata/opa-1.23.0/cases`); before/after bytes compared in memory |
| A2 | AST equals OPA's (`opa parse --format json`) for the whole corpus | `golden` | Embedded `goldens/parse/**.json` (9.3) |
| A3 | Rego v2 semantics: `and`/`or` short-circuit and bind nothing outward; `and`/`or` reserved; v2 `not` vs v1 `not` on identical text (S2); every corpus file that imports `rego.v2` passes | `in-process` | Embedded YAML. The v2 file set is **discovered** by scanning the embedded corpus for `import rego.v2` (the design brief counts 24; see Appendix A, E6), not hard-coded; the test logs the discovered count. Paired V1/V2 unit tests in `OpaNet.Runtime.Tests` |
| A4 | Compiler and type checker: `want_error_code` / `want_error` cases; schema annotations | `in-process` | Embedded YAML; verbatim message comparison |
| A5 | Evaluator results across the corpus: every case passes, is in `exclusions.json`, or is auto-classified `unsupported_builtin` by the supported profile (2.3.1); the three counts are logged | `in-process` | Embedded YAML + embedded `exclusions.json` (each with reason and owner) + `Capabilities.Supported` computed in-process |
| A6 | Differential behavior outside the suite (`opa eval` results) | `golden` | Embedded `goldens/eval/**.json`. A live `opa` diff job may exist as optional CI; never a gate dependency |
| A7 | Formatter matches `opa fmt` byte for byte | `golden` | Embedded `goldens/fmt/**.rego` |
| A8 | Skeleton builtin set of 2.3.1 (operators, numbers, aggregates, sets, strings incl. `sprintf`, types, arrays/objects, encoding, `walk`, `print`, template strings); plus `Supported` equals `Opa_1_23_0 INTERSECT registry`, and explicit `Opa_1_23_0` throws `RegoConfigurationException` listing missing names. Follow-on groups (regex, time, glob, semver, crypto, JWT, graphql, json schema, net CIDR) reuse this row when implemented | `in-process` | Injected `IClock`/`IRandom`; vectors from corpus YAML and embedded fixtures (test keys/certs generated once, committed, embedded) |
| A9a | **Follow-on** (not gated in this story): `http.send` request building, caching, error mapping, `raise_error` | `in-process` | Stub `HttpMessageHandler` injected via `BuiltinContext` |
| A9b | **Follow-on** (not gated in this story): `http.send` over a real HTTP stack (headers, TLS-off loopback, timeouts) | `service:loopback-http` | `LoopbackHttpFixture` (9.0). Never `inline` |
| A10 | **Follow-on** (not gated in this story): `net.lookup_ip_addr` | `in-process` | Fake `IDnsResolver`; no real DNS |
| A11a | Bundle semantics: manifest parsing, `rego_version` / `file_rego_versions` precedence, data merge, `.tar.gz` read/write round trip | `in-process` | `IBundleSource` over a `MemoryStream` tar.gz or an in-memory file map; `BundleWriter` writes to a `MemoryStream` |
| A11b | Bundle loading from a real directory and a real `.tar.gz` file; `opanet build` output readable from disk | `service:local-fs` | `TempDirFixture` (9.0). Never `inline` |
| A12a | CLI command logic and output shape for `eval`/`fmt`/`check`/`build`/`parse`, exit codes (`test` is follow-on) | `in-process` + `golden` | `CliApp.Run(args, IConsole, IFileSystemView)` with in-memory console and file view; stdout compared with embedded `goldens/cli/**` |
| A12b | CLI against real files: `fmt -w` rewrites in place, `build -o` writes a bundle, `-d dir/` loads a directory tree | `service:local-fs` | `TempDirFixture`; `CliApp.Run` with the real `PhysicalFileSystemView`. Never `inline` |
| A13 | LSP features in this story: diagnostics on broken + valid files, completion and hover (offering only `Capabilities.Supported` builtins), signature help, formatting, document symbols. Definition, references, rename, semantic tokens and code actions are follow-on and reuse this row | `in-process` + `golden` | `LanguageServerSession` over an in-memory duplex `Pipe` (no socket); responses snapshotted as embedded `Snapshots/**` |
| A14 | Block round trip: no-op edit -> no text change; random edit -> `blockModel` reflects exactly that edit; bytes outside the edited range unchanged; scope rejection (S5); `empty` operand -> `__slot_<n>__` -> projected back as `empty`; `would_break_syntax` rejection; per-rule stale projection when another rule has a syntax error (3.6.3); `stale_target` for target, parent, nested child, and move source/destination ids inside a stale rule while edits to fresh rules in the same version still apply; `stale_model` for every op including `insertRule` after a package/import error; `code` rule projection (broken rule without last-good, `text` equals the current source slice, `body` null) and `unmodelled_target` on it | `in-process` | Seeded property tests (seeds committed) in `OpaNet.LanguageServer.Tests`; byte preservation asserted by comparing prefix/suffix of the same run's before/after text |
| A15a | Host HTTP + WebSocket: `/api/v1/eval` (200/422/408/400, `422` while slots remain), `/lsp` handshake and a full S4 exchange, request/session failure isolation (1.1.1) | `service:designer-host` | `DesignerHostFactory` (`TestServer`, in-memory, no socket) with an in-memory `IWorkspaceStore`. Never `inline` |
| A15b | Workspace CRUD with etags and path confinement on a real file system (`FileSystemWorkspaceStore`) | `service:designer-host` + `service:local-fs` | `DesignerHostFactory` configured with `Workspace:Root` = `TempDirFixture` path. Never `inline` |
| A16 | Designer unit logic: ModuleModel rendering, drop -> `BlockEdit` mapping, one-in-flight rule, version guard (stale reply discarded, refetch + single retry, never applied to shifted ranges), one undo stop per edit, stale-rule marking; stale and `code` rules render read-only with no drop targets or drag handles and are excluded from selection sync and trace overlay; `staleScope = module` makes the canvas read-only; `code` card shows `text` and "Edit in text editor" reveals its range | `in-process` | Vitest + jsdom under `web/designer`; LSP connection mocked. `node_modules` from `npm ci` (build-time restore) |
| A17 | Designer browser E2E: six drag-and-drop interactions, undo/redo across both views, run panel trace overlay | `service:designer-host-process` + `service:chromium` | Child processes per 9.0 rule 4, OS-assigned port per rule 2. **CI-only, not gate-blocking (D10).** The gate's proof of each of these behaviors is A14 + A15a + A15b + A16. Never `inline` |
| A18 | Observability: spans and metrics in 6.2 emitted with the stated names and tags | `in-process` | `ActivityListener` / `MeterListener` |
| A19 | Performance baseline | non-gating (informational) | BenchmarkDotNet (`tests/OpaNet.Benchmarks`) in an optional CI job; no threshold until a target is decided |

No area requires `lab` or a database: the engine store is `InMemoryStore` and the workspace store is either in-memory (A15a) or the temp file system (A15b).

### 9.2 Rules downstream documents must follow

1. Every criterion carries exactly the strategy label from 9.1; a criterion proven by any `service:*` is never marked `inline` and names its fixture (`TempDirFixture`, `LoopbackHttpFixture`, `DesignerHostFactory`, Playwright `globalSetup`).
2. Any claim of equality with OPA ("matches `opa fmt`", "same AST as `opa parse`", "same result as `opa eval`") is proven by `golden`, never by invoking `opa` on the gate.
3. "Text outside the edited range is unchanged" is proven `in-process` by prefix/suffix comparison of the same run's before/after text, not by a golden, because both states exist in the test.
4. Tests target `net10.0` only; MSTest + FluentAssertions; property tests use committed seeds.
5. No test touches the real clock, real DNS, or any non-loopback address. Loopback sockets appear only in `service:loopback-http` and `service:designer-host-process`; `service:designer-host` uses `TestServer` and opens no socket. Fixed ports are forbidden (9.0 rule 2).
6. A test that needs the file system is labelled `service:local-fs` and uses `TempDirFixture`; `in-process` tests use `IFileSystemView`/`IBundleSource` in-memory implementations.

### 9.3 Golden regeneration (off-gate)

`scripts/regen-goldens.ps1` (cross-platform PowerShell) requires `opa` 1.23.0 on PATH, verifies `opa version` reports `1.23.0`, and rewrites `testdata/opa-1.23.0/goldens/{parse,eval,fmt,cli}`. A developer or an optional CI job runs it; the diff is reviewed like code. The gate never runs it. Each golden records the `opa` version and the SHA-256 of its input in a sidecar, and an `in-process` test fails if an input's hash no longer matches its golden (stale golden detection).

---

## Appendix A. Evidence register (upstream facts used in sections 0-2)

All entries were checked on 2026-12-03 against the public repository `https://github.com/open-policy-agent/opa` with the GitHub API (`gh api`) and raw file downloads. Anyone can re-check them with the commands shown. "Brief" marks a figure taken from the design brief that was not independently re-counted; such figures are never hard-coded into tests (see A3).

| Id | Fact | Value | Verifiable source | Status |
| --- | --- | --- | --- | --- |
| E1 | Release pin | Tag `v1.23.0` -> commit `7c0ba9de299900febb624e46c8255fdf97847b12` | `gh api repos/open-policy-agent/opa/git/ref/tags/v1.23.0` | Verified |
| E2 | Brief's analysis commit | `9849c20d07523a136137e014cad10fabc39a4c94`, committed 2026-12-03T22:28:53Z | `gh api repos/open-policy-agent/opa/commits/9849c20` | Verified. This document pins the **tag** (E1), not this commit |
| E3 | Upstream default baseline is still v1 (v2 is opt-in) | `const DefaultRegoVersion = RegoV1` | `https://github.com/open-policy-agent/opa/blob/v1.23.0/v1/ast/rego_version.go` | Verified |
| E4 | `rego.v2` import introduced in 1.22.0; enables `and`, `or` and the improved `not` semantics; gated by the `rego_v2_import` capability | CHANGELOG section `## 1.22.0`, "New `rego.v2` import" (issues #9224, #9269 in the OPA repo) | `https://github.com/open-policy-agent/opa/blob/v1.23.0/CHANGELOG.md` | Verified |
| E5 | Builtin count and feature flags in capabilities | 207 builtins; features `keywords_in_refs`, `rego_v1`, `rego_v2`, `rego_v2_import`, `template_strings` | `https://raw.githubusercontent.com/open-policy-agent/opa/v1.23.0/capabilities.json` | Verified |
| E6 | Conformance corpus size | 1,208 YAML files under `v1/test/cases/testdata/v1/` | `gh api "repos/open-policy-agent/opa/git/trees/v1.23.0?recursive=1"` filtered by path prefix and `.yaml` | Verified. Brief also states 2,547 cases and 24 v2 files (21 `logic_operators`, 2 `negation`, 1 `indexing`): `logic_operators` holds 21 files at v1.23.0 (verified); the 2,547 / 24 totals are Brief and are recomputed by the harness at M0 |
| E7 | Upstream files the port mirrors | `v1/ast/parser.go`, `v1/ast/compile.go`, `v1/ast/check.go`, `v1/ast/index.go`, `v1/ast/rego_v2.go`, `v1/ast/capabilities.go`, `v1/topdown/eval.go`, `v1/topdown/trace.go` | Same tag, paths under `https://github.com/open-policy-agent/opa/tree/v1.23.0/` | Verified: all eight paths exist in the v1.23.0 tree |
| E8 | v2 language semantics (precedence: other expressions, `not`, `and`, `or`, `with`; explicit `{ }` operand bodies; operands bind nothing outward; v2 `not` wraps composite expansion in an implicit body) | -- | `docs/docs/policy-reference/keywords/logical.md` and `docs/docs/policy-reference/keywords/not.md` at tag v1.23.0 | Files verified to exist; semantics summarized from the brief and proven executable by A3 against the vendored corpus |
| E9 | Upstream license permits vendoring the corpus and `capabilities.json` | Apache-2.0 | `https://github.com/open-policy-agent/opa/blob/v1.23.0/LICENSE` | Verified (file exists at tag); vendored files keep a `NOTICE` |
