# Architecture: Port OPA (Rego v2) to .NET with a web policy designer

Story: `harness:PORT-OPA-TO-.NET` -- "port opa to .net and support web ui editor" (13 points).
Source of truth for scope and upstream facts: `.forge-attachments/Rego-v2-engine-in-C--with-web-policy-designer-design-and-implementation-plan.md` (referred to below as **the design brief**).
Sibling docs: `tech-spec.md` (detailed contracts, error codes, package versions), `implementation-plan.md` (phasing, task breakdown), `e2e-scenarios.md` (scenario scripts). This document owns: component boundaries, the data model, the interfaces between components, the end-to-end sequence flows, and the Test & Environment Contract (section 9) that the other three documents MUST honor.

---

## 0. Situation report

| Item | Current state of the repo (read 2026-12-03) | Consequence for this architecture |
| --- | --- | --- |
| Solution | `OpaNet.sln` with one project, `src/OpaNet/OpaNet.csproj`, which is an empty SDK project (no source files) | Greenfield. `src/OpaNet` becomes the public facade assembly (the brief's `Rego` project); every other project is new |
| Target frameworks | `Directory.Build.props` sets `net462;net10.0` for every project | Engine needs `System.Text.Rune`, `RegexOptions.NonBacktracking`, `System.Net.IPNetwork`, `System.Formats.Tar`, ASP.NET Core -- none exist on `net462`. All new projects override to `net10.0` (decision D2, open question `tfm-net462`) |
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
| D1 | Rego **v2 is the default** baseline everywhere (API, CLI, LSP, designer). v1 is supported as a baseline; **v0 is not**. The designer only emits v2 | Brief, "Rego v2 target" |
| D2 | All new projects target `net10.0` only. `src/OpaNet` drops `net462` | Repo + brief tech stack |
| D3 | Upstream pin: OPA **1.23.0** capabilities and `v1/test/cases/testdata/v1` (commit `9849c20`). Re-sync is a deliberate, reviewed change | Brief |
| D4 | One parser, one compiler: the language server reuses `OpaNet.Syntax`/`OpaNet.Compiler`; the browser never generates Rego text | Brief, "Architecture" |
| D5 | Rego source text is the **only** persisted state. The block canvas is a projection computed server-side (`rego/blockModel`) | Brief, "Web designer" |
| D6 | Out of scope: OPA REST server, plugins, decision logs, discovery, Wasm, IR planner, disk store, partial evaluation, multi-user collaboration, policy deployment | Brief scope table |
| D7 | Naming: assemblies are `OpaNet.*` (repo convention); root namespace `OpaNet.Rego.*`; public type names follow the brief (`RegoEngineBuilder`, `PreparedQuery`, `ResultSet`) | Repo + brief |
| D8 | Test framework is MSTest + FluentAssertions (repo-injected); designer unit tests use Vitest; browser E2E uses Playwright (Node) | Repo + brief |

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
|   - EvalEndpoints (/api/v1/eval, /api/v1/test)  -> OpaNet facade               |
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

Dependency rule: arrows point down only. `OpaNet.Syntax` depends on nothing in the solution. `OpaNet.Runtime` depends on `OpaNet.Compiler` (it evaluates compiled plans). `OpaNet.LanguageServer` never depends on `OpaNet.Runtime`; evaluation from the designer goes through the host's HTTP API and the facade, so a language-server crash cannot take down evaluation and vice versa.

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
| `src/OpaNet.Bundles` | lib | Read/write bundles (directory and `.tar.gz`), `.manifest` incl. `rego_version` and `file_rego_versions`, `data.json`/`data.yaml` merge | Compiler | yes |
| `src/OpaNet` | lib | Public facade (`RegoEngineBuilder`, `RegoEngine`, `PreparedQuery`, `EvalOptions`, `ResultSet`); wires all builtin packages by default; `RegoCompileException` | all libs above | yes (existing package id kept) |
| `src/OpaNet.LanguageServer` | lib | Transport-agnostic LSP server: `DocumentStore`, `WorkspaceAnalyzer`, handlers for the LSP methods in section 4.4, custom `rego/blockModel` and `rego/applyBlockEdit`, `BlockProjector`, `BlockEditPlanner`, `BlockIdAllocator` | Syntax, Compiler | yes |
| `src/OpaNet.Designer.Host` | exe (web) | Kestrel host: `/lsp` WebSocket, `/api/v1/*` eval/test/workspace endpoints, static designer bundle, OTel, `/healthz` | LanguageServer, OpaNet | no |
| `src/OpaNet.Cli` | exe (dotnet tool `opanet`) | `eval`, `test`, `fmt`, `check`, `build`, `parse` | OpaNet, Bundles | yes (tool) |
| `web/designer` | npm package | SPA: canvas, Monaco editor, palette, schema tree, inspector, problems, run panel | Host endpoints only | no (bundled into host `wwwroot`) |
| `tests/OpaNet.Syntax.Tests`, `.Compiler.Tests`, `.Runtime.Tests`, `.LanguageServer.Tests`, `.Designer.Host.Tests`, `.Cli.Tests` | MSTest | Unit and component tests per project | project under test | no |
| `tests/OpaNet.Conformance` | MSTest | Runs vendored OPA YAML cases; compares against committed `opa` 1.23.0 goldens | OpaNet, Syntax | no |
| `tests/OpaNet.Benchmarks` | console | BenchmarkDotNet (0.13.5 pinned) | OpaNet | no |
| `testdata/opa-1.23.0/` | data | Vendored `v1/test/cases/testdata/v1/**` (Apache-2.0, with NOTICE), `capabilities.json`, `builtin_metadata.json`, `goldens/**` | -- | no |

---

## 2. Component responsibilities

### 2.1 OpaNet.Syntax

- **SourceText**: immutable UTF-8/UTF-16 text with line map; positions are exposed in two coordinate systems: OPA `Location` (1-based row, 1-based column counted in **bytes**, as OPA reports) and LSP `Position` (0-based line, UTF-16 code units). Conversion lives here and nowhere else.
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
- **Capabilities**: loads `capabilities.json` (OPA format); compile fails with `rego_type_error` / unknown-function errors when a builtin or feature (`rego_v2`, `keywords_in_refs`, `template_strings`) is absent.
- **BuiltinCatalog**: the single declaration table (name, `FunctionType` args/result, `Nondeterministic`, `Categories`, docs) loaded from vendored `builtin_metadata.json` + `capabilities.json`. Feeds the type checker, the runtime registry (by name) and LSP completion/signature help.
- **SymbolTable / ReferenceResolver**: maps every `Ref`/`Var` occurrence to its definition (rule, function, local, import, package). Shared by the LSP (definition, references, rename, hover) and by the block projector (rule-reference operands).

### 2.3 OpaNet.Runtime

- **Value model** (section 3.3): ordering null < boolean < number < string < array < object < set; numbers keep `long` fast path and fall back to `BigInteger` / in-repo `BigDecimal`; strings compare by Unicode code point.
- **Evaluator**: port of `topdown/eval.go` -- continuation-passing, unification, virtual-document cache, early exit, comprehension indexing. Mirrors `evalNot`, `evalLogicalAnd`, `evalLogicalOr`; `and`/`or` short-circuit and yield at most one result.
- **Tracer**: `ITracer` receiving `TraceEvent`s (Enter, Exit, Eval, Redo, Fail, Note, Unify, Index) -- port of `topdown/trace.go`. The designer run panel consumes these.
- **BuiltinRegistry**: `name -> IBuiltinImplementation`; registry construction validates that every catalog entry required by the active capabilities has an implementation (fails fast at `Build()`).
- **InMemoryStore**: `IStore` with snapshot-isolated read transactions; data is a `RegoValue` tree. No disk store (D6).
- **Cancellation**: `CancellationToken` checked at every rule entry and every builtin call; deadline via `EvalOptions.Timeout` -> linked CTS; surfaced as `RegoEvalException(code: "eval_cancel_error")`.

### 2.4 Builtin plug-in packages

`OpaNet.Builtins.{Crypto,Net,GraphQL,JsonSchema}` each expose `static IRegoBuilder AddXxxBuiltins(this IRegoBuilder)`. They exist so embedders can trim heavy dependencies. All side-effecting builtins take their effectful dependency by injection (`HttpMessageHandler`, `IDnsResolver`, `IClock`, `IRandom`) so tests stay `in-process` (section 9).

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

`eval`, `test`, `fmt`, `check`, `build`, `parse` with flags mirroring `opa` where they exist (`--data/-d`, `--input/-i`, `--bundle/-b`, `--format`, `--v1-compatible` is NOT offered; `--rego-version 1|2` default 2, `--capabilities`, `--schema/-s`, `--fail`, `--fail-defined`). Output formats `json` and `pretty`. Exit codes: 0 ok, 1 policy/eval error, 2 usage error.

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
| `run/` | Input JSON editor, `POST /api/v1/eval`, result + trace overlay on canvas, `POST /api/v1/test` with coverage |
| `graph/` | Rule dependency graph (React Flow), read-only |
| `workspace/` | File list; load/save via `/api/v1/workspaces` |

### 2.11 tests/OpaNet.Conformance

Loads vendored YAML (YamlDotNet) into `ConformanceCase` records; one MSTest data row per case. Compares `want_result` (honoring `sort_bindings`), `want_error_code`, `want_error` (substring vs exact per `strict_error`). Reads `testdata/opa-1.23.0/exclusions.json` -- every exclusion has a reason and an owner. Also runs the golden-based differential suites (section 9).

---

## 3. Data model

Entities are grouped by owning project. Field lists are the key fields that cross a component boundary; private caches are omitted. Exact C# signatures and validation rules belong to `tech-spec.md`.

### 3.1 Source and syntax (OpaNet.Syntax)

| Entity | Key fields | Notes |
| --- | --- | --- |
| `RegoVersion` (enum) | `V1 = 1`, `V2 = 2` | No `V0` (D1). Default `V2` |
| `SourceText` | `Uri`, `Text`, `LineStarts[]`, `Version` (LSP doc version, nullable) | Immutable; `WithChanges(TextChange[])` returns new instance |
| `TextSpan` | `Start`, `Length` (UTF-16 offsets) | Internal coordinate system |
| `Location` | `File`, `Row` (1-based), `Col` (1-based, byte column), `Offset`, `Text` | Matches OPA JSON `location` |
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
| `Capabilities` | `Builtins[]`, `Features[]` (`rego_v2`, `keywords_in_refs`, `template_strings`, ...), `FutureKeywords[]`, `AllowNet[]?`; loaded from OPA `capabilities.json` |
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
| `DocumentState` | `Uri`, `Version`, `SourceText`, `SyntaxTree`, `LastGoodModel: ModuleModel?` (for "canvas keeps last good view"), `SyntaxDiagnostics[]`, `CompileDiagnostics[]`, `IdMap` |
| `Workspace` | `Id`, `RootUri`, `Documents[]`, `DataFiles[]`, `Schemas: SchemaSet`, `Capabilities`, `DefaultRegoVersion = V2` |
| `ModuleModel` | `uri`, `version` (doc version it was computed from), `regoVersion: 1 or 2`, `package`, `rules: RuleBlock[]`, `stale: boolean`, `staleRuleIds: BlockId[]` |
| `RuleBlock` | `id`, `kind` (`boolean`, `value`, `set`, `object`, `function`, `default`), `name`, `range`, `body: GroupBlock or null` |
| `GroupBlock` | `id`, `kind` (`all`, `any`, `none`), `explicitBody`, `children: ConditionBlock[]`, `range` |
| `ConditionBlock` | union: `GroupBlock`, `compare {op,left,right}`, `call {name,args}`, `iterate {form,vars,domain,body?}`, `assign {name,value}`, `code {text}` -- each with `id`, `range` |
| `Operand` | `kind` (`ref`, `literal`, `call`, `template`, `empty`, `code`), `text`, `type?` (from type checker), `expectedType?` (slot type), `range` |
| `BlockEdit` | `uri`, `version`, `op` (see 4.4.2), `target: BlockId`, `parent?: BlockId`, `index?: int`, `payload` |
| `BlockEditResult` | `edits: TextEdit[]` or `rejected {reason, code}` |
| `WorkspaceFile` (host) | `workspaceId`, `path`, `content`, `etag`; persisted by `IWorkspaceStore` |

The wire types above are the brief's `ModuleModel` / `RuleBlock` / `GroupBlock` / `ConditionBlock` / `Operand` verbatim, plus three additive fields: `ModuleModel.version`, `ModuleModel.stale`/`staleRuleIds`, and `Operand.expectedType`. They are generated once from C# records into `web/designer/src/lsp/protocol.ts` so the two sides cannot drift.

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

---

## 4. Interfaces between components

### 4.1 Facade API (embedders, CLI, host -> OpaNet)

```csharp
namespace OpaNet.Rego;

public sealed class RegoEngineBuilder
{
    public RegoEngineBuilder WithRegoVersion(RegoVersion version);           // default V2
    public RegoEngineBuilder WithCapabilities(Capabilities capabilities);     // default: OPA 1.23.0
    public RegoEngineBuilder AddModule(string path, string text);
    public RegoEngineBuilder AddBundle(Bundle bundle);
    public RegoEngineBuilder AddData(JsonDocument data, string? path = null);
    public RegoEngineBuilder AddSchema(string reference, JsonDocument schema);
    public RegoEngineBuilder ConfigureBuiltins(Action<IBuiltinRegistryBuilder> configure);
    public RegoEngine Build();                                               // throws RegoCompileException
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

public static class RegoTestRunner                                           // used by CLI 'test' and /api/v1/test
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
| `IWorkspaceStore` | `FileSystemWorkspaceStore` (default) | Host | `List`, `Read`, `Write(etag)`, `Delete`; optimistic concurrency via etag |

### 4.3 CLI (`opanet`) -> facade

| Command | Facade path | Output |
| --- | --- | --- |
| `opanet eval -d policy/ -i input.json 'data.authz.allow'` | Builder -> `Prepare` -> `EvaluateAsync` | `opa eval --format json` shape |
| `opanet test policy/` | `RegoTestRunner` | pass/fail per `test_` rule, coverage optional |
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
| `textDocument/definition`, `textDocument/references`, `textDocument/rename` | `ReferenceResolver` |
| `textDocument/formatting`, `rangeFormatting` | `Formatter` |
| `textDocument/semanticTokens/full` | Token kinds + resolved symbol kinds |
| `textDocument/documentSymbol` | Package and rules |
| `textDocument/codeAction` | Add `import rego.v2`; convert sibling rule bodies to `or`; wrap in `not { }` |

#### 4.4.2 Custom methods (canvas)

| Method | Params | Result | Errors |
| --- | --- | --- | --- |
| `rego/blockModel` | `{ textDocument: {uri} }` | `ModuleModel` for the server's current version; if the text has syntax errors returns `LastGoodModel` with `stale: true` and `staleRuleIds` | `-32602` unknown uri |
| `rego/applyBlockEdit` | `BlockEdit` = `{ uri, version, op, target, parent?, index?, payload }` with `op` in `insert`, `move`, `delete`, `setGroupKind`, `setOperator`, `setOperand`, `insertRule`, `wrapInGroup` | `{ edits: TextEdit[] }` or `{ rejected: { code, reason } }` | `-32801` ContentModified when `version` != server version; rejection codes: `scope_binding_in_operand` (Iterate/Assign into a non-explicit `and`/`or` operand), `unknown_block`, `unmodelled_target` (edit into a `code` block), `invalid_payload` |
| `rego/schemaTree` | `{ workspaceId }` | Tree of `{ path, type, children[] }` for `input` and `data` | -- |

Contract: `applyBlockEdit` is **pure** -- it does not mutate server state. The client applies the edits to Monaco, which sends `didChange`; the server state advances only through `didChange`. This keeps exactly one path for text mutation and makes Monaco undo/redo cover canvas edits.

### 4.5 Host HTTP API (web/designer -> OpaNet.Designer.Host)

| Method + path | Request | Response |
| --- | --- | --- |
| `GET /lsp` (WebSocket upgrade) | -- | LSP session (4.4) |
| `POST /api/v1/eval` | `{ workspaceId?, modules?: [{path,text}], data?: object, input?: any, query: string, regoVersion?: 1 or 2, trace?: "off" or "notes" or "full", timeoutMs?: int }` | `200 { results, trace?, metrics, durationMs }`; `422 { errors: Diagnostic[] }` for compile errors; `408 { code: "eval_cancel_error" }` on timeout; `400` on bad JSON |
| `POST /api/v1/test` | `{ workspaceId, filter?, coverage?: bool }` | `{ tests: [{name, package, passed, durationMs, error?}], coverage? }` |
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

Branch: if v=7 has syntax errors, step 9 returns `LastGoodModel` with `stale: true` and `staleRuleIds`; the canvas keeps the last good view and marks those rules.

### S4. Canvas drag-and-drop (interaction 3: schema field dropped onto a group)

```
Canvas (dnd-kit)     BlockEditClient       LanguageServer (BlockEditPlanner)      Monaco model
 | 1 drop input.user.role onto GroupBlock b12 at index 2
 |------------------->| 2 rego/applyBlockEdit { uri, version:7, op:"insert",
 |                    |      parent:"b12", index:2,
 |                    |      payload:{ kind:"compare", op:"==", left:{kind:"ref",text:"input.user.role"},
 |                    |                right:{kind:"empty"} } } ------------->|
 |                    |                         3 check version==7, b12 exists, scope rules ok
 |                    |                         4 synthesize Expr; print with Formatter.FormatRange
 |                    |                         5 compute minimal TextEdit[] inside b12's range only
 |                    |<------------------------ 6 { edits:[...] }
 |                    | 7 model.pushEditOperations(edits) as ONE undo stop -------------------->|
 |                    |                                         8 didChange(v=8) -> S3 steps 2-10
 |<------------------- 9 ModuleModel(v=8): new compare block, right slot expectedType from checker
```

Other interactions map to `op`: palette block -> `insert`; schema field onto operand -> `setOperand`; reorder/move -> `move`; rule onto operand -> `setOperand` with `kind:"ref"`; inspector group kind change -> `setGroupKind` (rewrites `and` <-> `or`, or wraps in `not { }`). Undo/redo is Monaco's own stack; each undo produces a `didChange` and therefore a fresh `ModuleModel`.

### S5. Rejected drop (and/or scoping rule)

1. User drags an Iterate block (`some x in input.items`) into an `any` group that is not an explicit body.
2. `applyBlockEdit` returns `{ rejected: { code: "scope_binding_in_operand", reason: "Variables bound inside an 'or' operand are not visible outside it; wrap the operand in { } first." } }`.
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
 |                                                       8 overlay: fired / failed / not reached per block
```

Note: the run panel sends unsaved Monaco buffers in `modules` so the result matches what the user sees; the server never reads the LSP session's buffers (keeps LSP and eval isolated, section 1.1).

### S7. CLI: evaluate a v2 bundle

1. `opanet eval -b bundle.tar.gz -i input.json data.authz.allow --format json`.
2. `BundleReader` opens tar.gz, reads `.manifest` (`rego_version: 2`, `file_rego_versions`), assigns each module's `EffectiveVersion`.
3. Builder adds the bundle (modules + data at roots), `Build()`, `Prepare`, `EvaluateAsync`.
4. JSON writer emits the `opa eval --format json` shape; exit code 0 (or 1 with `--fail` on undefined).

### S8. Conformance run (gate)

1. `dotnet test tests/OpaNet.Conformance` enumerates `testdata/opa-1.23.0/cases/**/*.yaml` via `[DynamicData]`.
2. For each case: build engine with case `modules`, `data`; set baseline V1 unless the module imports `rego.v2`; prepare `query`; evaluate with `input`.
3. Compare `want_result` (sorting bindings if `sort_bindings`), or `want_error_code` + `want_error` (exact when `strict_error`).
4. Cases listed in `exclusions.json` are reported `Inconclusive` with their reason; anything else failing fails the gate.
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
| LSP request latency | `opanet.lsp.request.duration` | histogram ms; `method` | LanguageServer |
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

- Host binds `127.0.0.1` by default; non-loopback binding requires explicit `Urls` config. No auth in this story (single-user local tool, D6); the open question `designer-hosting` captures whether a shared deployment is needed.
- Eval sandbox: designer capabilities profile removes `http.send`, `net.lookup_ip_addr`, `opa.runtime`; timeouts and body limits in 4.5; trace size cap.
- Workspace paths are normalized and confined to the workspace root (reject `..`, absolute paths, symlinks out of root).
- Regex builtins use `RegexOptions.NonBacktracking` (linear time) after RE2 syntax translation, removing ReDoS exposure from policy-supplied patterns.

### 6.4 Error model

One `Diagnostic` type (3.1) end to end: parser/compiler -> `RegoCompileException.Errors` -> CLI output / `422` body / LSP `Diagnostic.code`. Messages are ported verbatim from OPA so the 250 `want_error` conformance cases can pass.

### 6.5 Upstream re-sync

Compiler stages and evaluator files map one-to-one to `compile.go` / `eval.go`; each C# file header names its upstream file and the pinned commit. A re-sync updates `testdata/opa-1.23.0` (renamed per version), `capabilities.json`, regenerates goldens off-gate (9.3), and diffs `v1/ast` stage by stage.

---

## 7. Story increment boundary

The brief sizes the full target at ~42 engineer-months; this story is 13 points. This architecture describes the **complete target shape** so component boundaries, data model and wire contracts are fixed once. The increment this story delivers is the subject of open question `story-increment-scope`. Until answered, siblings should plan against the recommended option: a **vertical walking skeleton** -- every project in 1.2 created and wired; conformance + golden harness running with a pass count; Syntax (lossless parse, v1/v2 baselines, formatter) and Compiler/Runtime sufficient for the 24 v2 conformance files and core builtins; LSP diagnostics, completion, hover, `rego/blockModel`, `rego/applyBlockEdit`; host with `/lsp` and `/api/v1/eval`; designer shell with Monaco + canvas covering groups, compare, and the six drag-and-drop interactions. Remaining builtin groups, rename/references, test coverage UI, dependency graph and benchmarks follow in later stories without changing the contracts above.

---

## 8. Alignment notes for sibling documents

- `tech-spec.md` should own: exact C# signatures for section 4.1/4.2, the full `BlockEdit.payload` schema per `op`, error-code catalog, and package versions to add to `Directory.Packages.props` (YamlDotNet, NodaTime, JsonSchema.Net, StreamJsonRpc, Microsoft.AspNetCore.Mvc.Testing; CommandLineParser and BenchmarkDotNet are already pinned).
- `implementation-plan.md` must create projects with `<TargetFrameworks>net10.0</TargetFrameworks>` overrides (D2), including test projects (on Windows they otherwise inherit `net462;net10.0`), and extend `build.yml` with a Node step (`npm ci && npm test` in `web/designer`) and pack steps for each packable project in 1.2.
- `e2e-scenarios.md` should script S1-S8 and label each scenario with the proof strategy from section 9; browser scenarios are only gate-blocking if open question `playwright-on-gate` is answered "yes".
- Deviations from the brief (all deliberate): MSTest instead of xUnit (D8); CommandLineParser instead of System.CommandLine; assembly names `OpaNet.*` instead of `Rego.*` (D7); three additive wire fields in 3.6.

---

## 9. Test & Environment Contract

Gate facts: the gate host runs `dotnet test OpaNet.sln` and, for the designer, `npm` scripts under `web/designer`. It has **no docker, no pre-provisioned services, and no `opa` binary**. Node.js is available. Therefore: nothing in the gate shells out to `opa`; every service a test needs is started **inside the test process** on `127.0.0.1` with an OS-assigned port, and none requires a non-bundled extension.

### 9.1 Proof strategy per acceptance area

| # | Acceptance area | Proof strategy | Dependency and how the gate provides it |
| --- | --- | --- | --- |
| A1 | Lossless parse: parse-then-print every corpus module yields identical bytes; broken input still yields a tree | `in-process` | Vendored corpus in `testdata/opa-1.23.0/cases` (committed). No I/O beyond reading repo files |
| A2 | AST equals OPA's (`opa parse --format json`) for the whole corpus | `golden` | Committed `testdata/opa-1.23.0/goldens/parse/**.json` generated by `opa` 1.23.0 off-gate (9.3). Gate compares only |
| A3 | Rego v2 semantics: `and`/`or` short-circuit and no outward bindings; reserved words; v2 `not` vs v1 `not` on identical text (S2); 24 v2 conformance files pass | `in-process` | Vendored YAML cases (the YAML embeds expected results); paired V1/V2 unit tests in `OpaNet.Runtime.Tests` |
| A4 | Compiler and type checker: `want_error_code` / `want_error` cases; schema annotations | `in-process` | Vendored YAML; verbatim message comparison |
| A5 | Evaluator results across conformance suite (pass or reviewed exclusion) | `in-process` | Vendored YAML + `exclusions.json` (each with reason) |
| A6 | Differential behavior outside the suite (`opa eval` results, `opa fmt` output) | `golden` | Committed `goldens/eval/**.json` and `goldens/fmt/**.rego` from `opa` 1.23.0 off-gate. The live `opa` diff job is an optional CI job, never a gate dependency |
| A7 | Formatter matches `opa fmt` byte for byte | `golden` | Same `goldens/fmt` set as A6 |
| A8 | Deterministic builtins (strings, sprintf, numbers, regex, encoding, crypto, JWT, time, glob, semver, graphql, json schema, net CIDR) | `in-process` | Injected `IClock`/`IRandom`; test vectors from conformance YAML and committed fixtures (certs/keys generated once and committed under `tests/fixtures`) |
| A9 | `http.send` | `service:loopback-http` | Ephemeral Kestrel/`HttpListener` started by the test fixture on `127.0.0.1:0`; embedded, bundled with the .NET SDK, no extensions. Never `inline` |
| A10 | `net.lookup_ip_addr` | `in-process` | Fake `IDnsResolver`; no real DNS |
| A11 | Bundles: directory and `.tar.gz`, `rego_version`, `file_rego_versions` precedence; `build` writes readable bundle | `in-process` | Bundles built in memory / temp dir |
| A12 | CLI `eval`/`test`/`fmt`/`check`/`build`/`parse` outputs and exit codes | `in-process` + `golden` | Invoke the CLI entry point in-process with captured stdout; output shape compared against committed `goldens/cli/**` |
| A13 | LSP features (diagnostics on broken + valid files, completion, hover, signature help, definition, references, rename, formatting, semantic tokens, symbols, code actions) | `in-process` + `golden` | `LanguageServerSession` driven over an in-memory duplex stream (no socket); responses snapshotted in `tests/OpaNet.LanguageServer.Tests/Snapshots/**` |
| A14 | Block round trip: `blockModel` then no-op edit -> no text change; random edit then `blockModel` reflects exactly that edit; bytes outside the edited range unchanged; scope rejection (S5); stale model on syntax error | `in-process` | Seeded property tests in `OpaNet.LanguageServer.Tests` (fixed seeds committed so failures reproduce); byte-preservation asserted by comparing prefix/suffix of before/after text, not by golden |
| A15 | Host HTTP + WebSocket: `/api/v1/eval` (200/422/408/400), `/api/v1/test`, workspace CRUD with etags, `/lsp` handshake and a full S4 exchange, path confinement | `service:designer-host` | Ephemeral in-process host via `WebApplicationFactory<Program>` (`Microsoft.AspNetCore.Mvc.Testing`) and its `WebSocketClient`; `FileSystemWorkspaceStore` on a temp directory. No external process. Never `inline` |
| A16 | Designer unit logic: ModuleModel rendering, drop -> `BlockEdit` mapping, `blockEditClient` applying edits as one undo stop, stale-rule marking | `in-process` | Vitest + jsdom under `web/designer`; LSP mocked. Requires `npm ci` against the committed `package-lock.json` (npm registry or a pre-seeded npm cache on the gate) |
| A17 | Designer browser E2E: six drag-and-drop interactions, undo/redo across both views, run panel trace overlay | `service:designer-host` + `service:chromium` | Playwright `webServer` starts `dotnet run --project src/OpaNet.Designer.Host --urls http://127.0.0.1:5179` (ephemeral, temp workspace root); Chromium via `npx playwright install chromium`. Gate-blocking only if open question `playwright-on-gate` resolves to running it; otherwise CI-only and every behavior in it is also covered by A14 + A15 + A16. Never `inline` |
| A18 | Observability: spans and metrics in 6.2 are emitted with the stated names/tags | `in-process` | `ActivityListener` / `MeterListener` in unit tests |
| A19 | Performance baseline | non-gating (informational) | BenchmarkDotNet (`tests/OpaNet.Benchmarks`) in an optional CI job; no `lab` hardware required; no threshold until the open decision on a target is made |

No acceptance area in this story requires `lab`. No area requires a database: the only store is `InMemoryStore` and the workspace store is the local file system.

### 9.2 Rules downstream documents must follow

1. A criterion proven by `service:*` is never marked `inline`; it names its fixture (`LoopbackHttpFixture`, `DesignerHostFactory`, Playwright `webServer`).
2. Any claim of equality with OPA ("matches `opa fmt`", "same AST as `opa parse`", "same result as `opa eval`") is proven by `golden`, never by invoking `opa` on the gate.
3. "Text outside the edited range is unchanged" (canvas safety) is proven `in-process` by prefix/suffix comparison of the same run's before/after text -- not by a golden, because both states exist in the test.
4. Tests target `net10.0` only; MSTest + FluentAssertions; property tests use committed seeds.
5. No test reads the network or the real clock; builtins receive injected `IClock`, `IRandom`, `HttpMessageHandler`, `IDnsResolver`.

### 9.3 Golden regeneration (off-gate)

`scripts/regen-goldens.ps1` (cross-platform PowerShell) requires `opa` 1.23.0 on PATH, verifies `opa version` reports `1.23.0`, and rewrites `testdata/opa-1.23.0/goldens/{parse,eval,fmt,cli}`. It is run by a developer or an optional CI job; the diff is reviewed like code. The gate never runs it. Each golden file records the `opa` version and the input file hash in a header/sidecar so stale goldens are detected in-process.
