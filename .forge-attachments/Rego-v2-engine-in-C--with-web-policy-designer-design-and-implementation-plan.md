# Rego v2 engine in C# with web policy designer: design and implementation plan

Dec 3, 2026 · @Xiaodong Li

## Summary

Build a managed C# implementation of Rego that defaults to the v2 language level, a language server on the same parser and compiler, and a TypeScript web designer where a drag-and-drop canvas and a text editor edit one Rego source. My estimate is about 42 engineer-months: four engineers for twelve months.

I read "this effort" as the core engine plus bundles and tooling from the earlier analysis, not full OPA parity. Say so if you meant the whole server.

| In scope | Out of scope |
| --- | --- |
| Parser, compiler, type checker, evaluator, all 207 builtins | OPA REST server, plugins, decision logs, discovery |
| Rego v1 and v2 baselines, v2 default | Rego v0 and the v0/v1 compatibility mode |
| In-memory store, bundle loading, formatter, test runner, CLI | Wasm target, IR planner, disk store |
| Language server (LSP) and evaluation API | Partial evaluation (revisit after conformance) |
| Web designer: canvas, editor with IntelliSense, run panel | Multi-user collaboration, policy deployment |

All OPA facts below were read from a clone of [open-policy-agent/opa](https://github.com/open-policy-agent/opa) at commit `9849c20` (2026-12-03); the latest tagged release in its changelog is 1.23.0. Effort figures are my estimates.

## Rego v2 target

Rego v2 is v1 plus the `and` and `or` keywords and new `not` semantics, and it is opt-in upstream: `DefaultRegoVersion` is still `RegoV1` in `v1/ast/rego_version.go`. The `rego.v2` import shipped in OPA 1.22.0.

| Aspect | What the OPA source says | Where |
| --- | --- | --- |
| How a module becomes v2 | `import rego.v2`, bundle manifest `rego_version: 2` or `file_rego_versions`, or the `ast.RegoV2` parser option | `CHANGELOG.md` (1.22.0) |
| `and`, `or` | Infix control-flow operators. They produce no value, cannot bind variables visible outside, short-circuit, and never branch evaluation | `docs/.../keywords/logical.md` |
| Precedence, tightest first | Other expressions, `not`, `and`, `or`, `with` | `logical.md` |
| Explicit bodies | An operand or a `not` can take a `{ ... }` body of several expressions | `logical.md`, `not.md` |
| `not` semantics | The compiler wraps the whole expansion of a negated composite expression in an implicit body, so an undefined intermediate makes `not` succeed. Under v1 the rule fails instead | `not.md` |
| Reserved words | `and` and `or` cannot be rule or variable names | `v1/ast/rego_v2.go` |
| Implied features | `rego_v2` implies `keywords_in_refs` and `template_strings` | `v1/ast/capabilities.go` |
| Future keywords | None remain importable at the v2 baseline (`futureKeywordsV2` is empty) | `v1/ast/parser.go` |

```rego
package example

import rego.v2

allow if input.user.admin or not (input.user.suspended or input.user.locked)
```

Design consequences:

- **Implement both v1 and v2 baselines, drop v0.** The conformance suite lives in `testdata/v1` (1,208 files). Its v2 coverage is 24 of those files, which opt in by import: 21 in `logic_operators`, 2 in `negation`, 1 in `indexing`.
- **Default to v2** in the API, the CLI and the designer. The designer only emits v2.
- **Pin to OPA 1.23.0 capabilities.** v2 parsing was still being corrected in that release (issue #9540), so expect to re-sync.
- **Treat the `not` change as a behaviour switch per module**, not a syntax flag: the same text evaluates differently at v1 and v2.

## Architecture

Three layers: C# engine libraries, an ASP.NET Core host that exposes them, and a browser designer. The canvas and the text editor both talk to the same language server, so there is one parser and one notion of what the policy means.

&#91;embedded content: architecture · browser designer, ASP.NET Core host, C# engine\]

The language server is the only component that turns canvas actions into text changes; the browser never generates Rego itself.

| Project | Responsibility | Depends on |
| --- | --- | --- |
| `Rego.Syntax` | Lexer, lossless syntax tree, AST, source locations, formatter | none |
| `Rego.Compiler` | Compiler stages, type checker, rule index, capabilities | Syntax |
| `Rego.Runtime` | Values, evaluator, tracing, builtin registry, core builtins, in-memory store | Compiler |
| `Rego.Builtins.Crypto`, `.Net`, `.GraphQL`, `.JsonSchema` | Builtins that pull in external libraries, kept separate so embedders can trim them | Runtime |
| `Rego.Bundles` | Bundle read and write, manifests with `rego_version` | Compiler |
| `Rego` | Public facade: prepare a query, evaluate with input | all above |
| `Rego.LanguageServer` | LSP handlers, block model, structured edits | Syntax, Compiler |
| `Rego.Designer.Host` | WebSocket LSP endpoint, evaluation API, static files | LanguageServer, Rego |
| `Rego.Cli` | `eval`, `test`, `fmt`, `check`, `build` | Rego, Bundles |
| `web/designer` | TypeScript single-page app | Host endpoints |
| `tests/Rego.Conformance` | Runner for OPA's YAML cases, differential tests against the `opa` binary | Rego |

## Engine design

The compiler and evaluator are ported file by file to stay diffable against upstream; the parser is the one part written fresh, because the designer needs a lossless tree that OPA's parser does not produce.

### Syntax

- A hand-written recursive-descent parser produces a lossless tree: every token, comment and whitespace run is kept, and broken input still yields a tree with error nodes.
- The lossless tree is lowered to an AST with the same node set as OPA's `v1/ast` (`Module`, `Rule`, `Head`, `Body`, `Expr`, `Term`, `LogicalAnd`, `LogicalOr`, `Every`, `SomeDecl`, `With`, template strings). The compiler only sees the AST.
- Baseline is a parser option (`V1` or `V2`). `import rego.v2` and the `future.keywords.and`, `.or`, `.not` imports upgrade a v1 module, as upstream does.
- The formatter prints from the lossless tree and must match `opa fmt` output byte for byte.
- Cost: `parser.go` (4.3k lines) cannot be translated mechanically, and parse error codes and messages still have to match OPA's.

### Compiler

- Port `compile.go` (8.9k lines) stage by stage, keeping stage names and order so upstream changes map to one place.
- Port the type checker (`check.go`, 1.8k) and rule index (`index.go`, 1.5k), including the index support for `and` and `or` operands added in 1.23.0.
- The v2 `not` rewrite is a compiler stage: wrap the expansion of a negated composite expression in an implicit body when the module baseline is v2.
- Capabilities are loaded from OPA's `capabilities.json` format so a policy can be checked against a specific OPA version.

### Values

- Immutable value types: null, boolean, number, string, array, object, set, ordered as OPA orders them (null, boolean, number, string, array, object, set).
- Numbers keep a 64-bit integer fast path and fall back to arbitrary-precision decimal. OPA compares numbers beyond float64 precision exactly, so `double` alone is not enough.
- Strings compare and index by Unicode code point, not UTF-16 unit.
- Objects and sets are hash-based with sorted iteration, because result order is observable.

### Evaluator

- Port `topdown/eval.go` (5.9k lines) as it is: a continuation-passing evaluator with unification, virtual-document caching, early exit and comprehension indexing.
- `not`, `and` and `or` are separate evaluator nodes upstream (`evalNot`, `evalLogicalAnd`, `evalLogicalOr`); mirror them. `and` and `or` short-circuit and yield at most one result.
- Keep trace events (`topdown/trace.go`, 930 lines). The designer's run panel needs them to explain why a rule did or did not fire.
- Cancellation and deadlines map to `CancellationToken`.
- Optimise only after conformance passes: static lambdas, pooled binding frames, interned terms.

### Builtins

`capabilities.json` lists 207 builtins. Each is declared once in a table (name, argument types, result type, determinism flag) that feeds the type checker, the evaluator and IntelliSense signatures.

| Group | Count in `builtin_metadata.json` | .NET basis | Difficulty |
| --- | --- | --- | --- |
| strings, including `sprintf` | 26 | Hand port of Go `fmt` verbs, `System.Text.Rune` | High |
| encoding (JSON, YAML, base64, hex, URL) | 19 | `System.Text.Json`, YamlDotNet | Medium |
| tokens and token signing (JWT) | 17 | JWS over `System.Security.Cryptography` | Medium |
| crypto (hashes, HMAC, X.509) | 15 | `System.Security.Cryptography` | Medium |
| object, sets, array, aggregates, types, comparison | 42 | Hand port | Low |
| numbers, bits | 18 | `BigInteger` plus a decimal type | Medium |
| time | 10 | NodaTime plus a port of Go layout strings | High |
| regex | 8 | `Regex` with `NonBacktracking`, plus an RE2 syntax translator | High |
| net, `http.send` | 8 | `System.Net.IPNetwork`, `HttpClient` | Medium |
| graphql | 6 | A GraphQL parser package | Medium |
| glob, semver, units, uri, uuid, graph, rego, other | about 25 | Hand port | Low to medium |

### Public API (proposed)

```csharp
using Rego;

var engine = new RegoEngineBuilder()
    .WithRegoVersion(RegoVersion.V2)
    .AddModule("authz.rego", File.ReadAllText("authz.rego"))
    .AddData(JsonDocument.Parse(File.ReadAllText("data.json")))
    .Build();                       // parse + compile; throws RegoCompileException

PreparedQuery query = engine.Prepare("data.authz.allow");

ResultSet result = await query.EvaluateAsync(
    input: JsonDocument.Parse("""{"user":{"admin":true}}"""),
    options: new EvalOptions { Trace = TraceLevel.Off },
    cancellationToken);

bool allowed = result.Allowed;      // true when the single result is `true`
```

## Language services

IntelliSense comes from a C# language server that reuses `Rego.Syntax` and `Rego.Compiler` and speaks LSP over a WebSocket. Every keystroke reparses the changed file into the lossless tree; compile stages run up to type checking on a debounce.

| Feature | LSP method | Driven by |
| --- | --- | --- |
| Syntax and compile errors | `textDocument/publishDiagnostics` | Parser error nodes, compiler and type checker errors |
| Completion | `textDocument/completion` | Keywords for the module baseline, builtin table, rules and packages in the workspace, `input` and `data` paths from JSON Schema |
| Signature help | `textDocument/signatureHelp` | Builtin table, user function heads |
| Hover | `textDocument/hover` | Inferred types from the type checker, builtin docs, rule annotations |
| Go to definition, find references | `textDocument/definition`, `references` | Reference resolution in the compiler (upstream has the same idea in `v1/ast/oracle`) |
| Rename | `textDocument/rename` | Same resolution, applied as text edits |
| Format | `textDocument/formatting` | Formatter over the lossless tree |
| Highlighting | `textDocument/semanticTokens` | Token kinds plus resolved symbol kinds |
| Outline | `textDocument/documentSymbol` | Packages and rules |
| Quick fixes | `textDocument/codeAction` | Add `import rego.v2`, convert sibling rule bodies to `or`, wrap in `not { }` |

Two custom requests serve the canvas:

- `rego/blockModel` returns a JSON projection of one module: rules, their heads, and each body as a tree of condition nodes with source ranges and stable ids.
- `rego/applyBlockEdit` takes a structured edit (insert, move, delete, change operator, set operand) and returns ordinary LSP text edits. Comments and formatting outside the edited range are untouched.

JSON Schema for `input` and `data` uses the same schema annotations and `--schema` inputs OPA accepts, so completions for `input.` match what the type checker enforces.

The server is transport-agnostic. Running it in the browser as .NET WebAssembly, for an offline designer, is possible later without changing the client; it is not in this plan.

## Web designer

The designer is a TypeScript single-page app with a block canvas and a Monaco editor side by side. Rego text is the only stored state; the canvas is a view of it that the language server computes.

### Layout

| Region | Contents |
| --- | --- |
| Left rail | Palette of blocks; schema tree for `input` and `data`; file list |
| Centre, split | Block canvas and text editor for the same module, selection kept in sync |
| Right | Inspector for the selected block (operator, operands, types) |
| Bottom | Problems, run panel (input JSON, result, trace), tests and coverage |

### Blocks

v2 is what makes a condition tree practical: nested any-of, all-of and none-of groups map one to one onto `or`, `and` and `not { }`. In v1 a disjunction needs separate rule bodies.

| Block | Rego v2 it stands for | Drop targets |
| --- | --- | --- |
| Rule (boolean, value, set member, object entry, function, default) | Rule head with `if`, `:=`, `contains` | Module |
| All of | `and` chain, or the rule body itself at the top level | Rule body, any group |
| Any of | `or` chain | Rule body, any group |
| None of | `not { ... }` | Rule body, any group |
| Comparison | `==`, `!=`, `<`, `<=`, `>`, `>=`, `in` | Any group |
| Call | Builtin or user function, with typed argument slots | Any group, operand slot |
| Iterate | `some x in xs`, `every x in xs { }` | Rule body, explicit body |
| Assign | `x := expr` | Rule body, explicit body |
| Reference | `input.a.b`, `data.x.y`, a rule | Operand slot |
| Literal, template string | Scalars, collections, `$"..."` | Operand slot |
| Code | Any construct the canvas does not model, shown as text | Rule body |

One language rule shapes the canvas: `and` and `or` operands cannot bind variables that are visible outside them. So Iterate and Assign blocks are only allowed directly in a rule body or inside a group marked as an explicit body, and the canvas refuses other drops with the reason.

### Drag-and-drop interactions

1. Drag a block from the palette into a group: inserts a placeholder condition at that position.
2. Drag a field from the schema tree onto an operand slot: inserts the reference, for example `input.user.role`.
3. Drag a field onto a group: inserts a comparison with that reference on the left and a typed empty slot on the right.
4. Drag a condition between groups or reorder inside one: moves the expression.
5. Drag a rule from the outline onto an operand slot: inserts a reference to it.
6. Change a group's kind in the inspector: rewrites `and` to `or`, or wraps in `not { }`.

Every interaction sends one `rego/applyBlockEdit` request, applies the returned text edits to the Monaco model, and re-renders from the next `rego/blockModel`. Undo and redo are the editor's own, so they cover both views.

### Round-trip rules

- Typing in the editor updates the canvas after the next successful parse. While the text has syntax errors, the canvas keeps the last good view and marks the affected rule.
- Anything unmodelled becomes a Code block, so no valid module is ever rejected by the canvas.
- Canvas edits never reformat text outside the edited expression.
- Operand slots carry the expected type from the type checker; a drop of the wrong type is allowed but shows the diagnostic immediately.

### Block model (wire format, proposed)

```ts
type BlockId = string; // stable across edits that do not touch the node

interface ModuleModel {
  uri: string;
  regoVersion: 1 | 2;
  package: string;
  rules: RuleBlock[];
}

interface RuleBlock {
  id: BlockId;
  kind: 'boolean' | 'value' | 'set' | 'object' | 'function' | 'default';
  name: string;
  range: Range;            // LSP range in the source
  body: GroupBlock | null;
}

interface GroupBlock {
  id: BlockId;
  kind: 'all' | 'any' | 'none';
  explicitBody: boolean;   // written with { }
  children: ConditionBlock[];
  range: Range;
}

type ConditionBlock =
  | GroupBlock
  | { id: BlockId; kind: 'compare'; op: string; left: Operand; right: Operand; range: Range }
  | { id: BlockId; kind: 'call'; name: string; args: Operand[]; range: Range }
  | { id: BlockId; kind: 'iterate'; form: 'some' | 'every'; vars: string[]; domain: Operand; body?: GroupBlock; range: Range }
  | { id: BlockId; kind: 'assign'; name: string; value: Operand; range: Range }
  | { id: BlockId; kind: 'code'; text: string; range: Range };

interface Operand {
  kind: 'ref' | 'literal' | 'call' | 'template' | 'empty' | 'code';
  text: string;
  type?: string;           // from the type checker
  range: Range;
}
```

## Tech stack

Target .NET 10 for the libraries and TypeScript with React for the designer. The last column says whether I confirmed the item's current state today or am going from prior knowledge; pin exact versions when each milestone starts.

| Area | Choice | Why | Checked 2026-12-03 |
| --- | --- | --- | --- |
| Runtime | .NET 10 (LTS, supported to 2028-11-14) | Widest reach for an embeddable library. .NET 11 (STS, released 2026-11-10) ends support the same day | Yes, [.NET support policy](https://dotnet.microsoft.com/support/policy) |
| Parser | Hand-written, no generator | Lossless tree and error recovery | Design choice |
| JSON, YAML | `System.Text.Json`, YamlDotNet | Raw number text must be preserved | No |
| Big numbers | `System.Numerics.BigInteger` plus an in-repo decimal type | No arbitrary-precision decimal in the base library | No |
| Regex | `System.Text.RegularExpressions` with `NonBacktracking` | Linear-time matching like RE2; syntax needs translating | No |
| Time | NodaTime | IANA zones; Go layout strings ported in-repo | No |
| Crypto, JWT, X.509 | `System.Security.Cryptography` | Raw control over JWS needed by `io.jwt.*` | No |
| JSON Schema, GraphQL | JsonSchema.Net; a GraphQL parser package | Only parsing and validation are needed | No |
| LSP server | StreamJsonRpc over an ASP.NET Core WebSocket | JSON-RPC plumbing only; handlers are ours | No |
| Host | ASP.NET Core minimal APIs | WebSocket and HTTP in one process | No |
| CLI | System.CommandLine | Standard .NET option parsing | No |
| Editor | Monaco through monaco-languageclient v10, with `@typefox/monaco-editor-react` | Connects Monaco to a language server over WebSocket; built on monaco-vscode-api | Yes, [TypeFox v10 announcement](https://www.typefox.io/blog/monaco-languageclient-v10/) |
| Block drag-and-drop | dnd-kit (`@dnd-kit/react`) | Nested sortable containers, which the group tree needs | Partly, [dnd-kit repository](https://github.com/clauderic/dnd-kit) |
| Rule dependency graph | React Flow 13 (MIT) | Custom nodes as React components, built-in pan and zoom | Yes, [reactflow.dev](https://reactflow.dev/) |
| UI build | TypeScript strict, React, Vite | Mainstream toolchain | No |
| Tests | xUnit, BenchmarkDotNet, Vitest, Playwright | Unit, performance, UI unit, end to end | No |

React Flow 13.0.0 is about two weeks old as of today. Start on it only if the first spike is clean; otherwise use the 12.x line.

## Testing and conformance

OPA's language-neutral YAML suite is the acceptance oracle: 2,547 cases in 1,208 files under `v1/test/cases/testdata/v1`. The engine is done when every case passes or is on a short, reviewed exclusion list.

| Layer | What it checks | How |
| --- | --- | --- |
| Conformance | Results, error codes and error text | xUnit runner that reads each case's `query`, `modules`, `data`, `input` and compares `want_result`. 263 cases assert `want_error_code`, 250 assert `want_error` text, 248 set `strict_error`, 298 set `sort_bindings` |
| Differential | Behaviour outside the suite | Run the same policy and input through a pinned `opa` 1.23.0 binary in CI and diff: `opa eval --format json` for results, `opa parse --format json` for ASTs, `opa fmt` for formatting |
| Parser round trip | Losslessness | Parse then print every module in the corpus and require identical bytes |
| Block round trip | Canvas safety | Property tests: `blockModel` then a no-op edit yields no text change; a random edit then `blockModel` reflects exactly that edit |
| Language server | IntelliSense | Snapshot tests of LSP responses on fixture workspaces, including broken files |
| Designer | Drag-and-drop flows | Playwright: each interaction in the list above, plus undo and redo |
| Performance | Regressions | BenchmarkDotNet on a fixed policy set; compare trend against `opa bench` on the same policies |

The first deliverable of the project is the conformance and differential harness, before any evaluator code, so progress is a pass count from week one.

## Implementation plan

Twelve months with four engineers: two on the engine, one on language services and the host, one on the designer. The plan carries 42 engineer-months of work against 48 of capacity.

&#91;embedded content: timeline · 12 workstreams over 12 months\]

The designer and language server start at month 3 because both need the lossless parser; the canvas does not need the evaluator until the run panel at month 9.

| Milestone | Month | Exit criteria |
| --- | --- | --- |
| M0 Harness | 1 | Conformance runner loads all 2,547 cases and reports 0 passing; differential job runs pinned `opa` in CI; value model and lexer merged |
| M1 Syntax | 3 | Every module in the suite parses at its baseline; print round trip is byte-identical; `fmt` matches `opa fmt` on the corpus; AST JSON matches `opa parse` |
| M2 Compiler | 6 | Compile-time cases pass, including those asserting `want_error_code`; type checker accepts schema annotations |
| M3 Evaluator | 8 | At least 90% of conformance cases pass with core builtins; all 24 v2 files pass; trace output available |
| M4 Builtins | 10 | All 207 builtins implemented; 100% of conformance cases pass or are on the exclusion list with a reason each |
| M5 Tooling | 11 | Bundles with `rego_version: 2` load; `test`, `eval`, `fmt`, `check`, `build` commands work; NuGet packages build |
| L1 Language server | 9 | Every feature in the language services table works on broken and valid files; `rego/blockModel` and `rego/applyBlockEdit` pass round-trip property tests |
| D1 Shell | 5 | Monaco with diagnostics, completion, hover and format over WebSocket |
| D2 Canvas, read-only | 7 | Any valid module renders; unmodelled constructs show as Code blocks; selection syncs both ways |
| D3 Canvas, editing | 10 | All six drag-and-drop interactions work with undo and redo; Playwright suite green |
| D4 Run panel | 11 | Evaluate with input, show result and trace on the canvas; run tests with coverage |
| Beta | 12 | Performance baseline recorded; docs; internal pilot on real policies |

| Workstream | Engineer-months |
| --- | --- |
| Harness and foundations | 2 |
| Parser and formatter | 4 |
| Compiler and type checker | 4 |
| Evaluator | 5 |
| Builtins | 5 |
| Bundles, test runner, CLI | 2 |
| Language server | 6 |
| Designer (shell 2, read-only canvas 2, editing 4, run panel 2) | 10 |
| Hardening and beta | 4 |
| **Total** | **42** |

The engine share, 22 engineer-months, is above the 13 to 18 in the earlier analysis. The difference is the lossless parser, supporting two baselines, and building the harness first.

First two weeks:

- [ ] Create the repository and CI; vendor OPA's `testdata/v1` and `capabilities.json` at 1.23.0
- [ ] Write the YAML case runner and the differential job
- [ ] Spike the lossless tree on `logic_operators` cases, including `not (a or b)` and explicit bodies
- [ ] Spike Monaco with monaco-languageclient against a stub C# language server over WebSocket
- [ ] Decide the open items below

## Risks and open decisions

The largest risk is exact-match behaviour in builtins and error text, not the language core; the largest design bet is the lossless parser.

| Risk | Effect | Mitigation |
| --- | --- | --- |
| Rego v2 keeps changing upstream | Rework in parser and compiler | Pin to 1.23.0; monthly diff of `v1/ast` and `testdata` against the pin; keep compiler stages one-to-one with upstream |
| Error text must match in 250 cases | Long tail at the end of M4 | Port message strings verbatim with the code that raises them; track want\_error pass rate separately from M2 |
| Regex, time layouts, `sprintf`, number formatting differ between Go and .NET | Subtle wrong results | Port the Go behaviour in-repo instead of mapping to .NET equivalents; differential fuzzing per builtin |
| Lossless parser diverges from OPA's AST | Compiler sees different input | M1 gate compares AST JSON with `opa parse` for the whole corpus |
| Continuation-passing evaluator allocates heavily in .NET | Slow evaluation | Measure at M3; optimise after conformance; keep the structure so upstream fixes still apply |
| Canvas cannot express a construct | Users blocked | Code block fallback from day one; never make the canvas the source of truth |
| `and` and `or` scoping surprises users | Invalid drops | Enforce in `rego/applyBlockEdit` and explain in the drop feedback |
| React Flow 13 and monaco-languageclient major versions move fast | Upgrade churn | Isolate each behind one adapter module; pin versions per milestone |

Open decisions:

- [ ] Scope: confirm the server, plugins and partial evaluation stay out
- [ ] .NET 10 only, or multi-target .NET 11 to use C# 15 union types for AST nodes
- [ ] Whether v1-baseline modules are a supported product feature or only a test vehicle
- [ ] Language server hosted on the server only, or also compiled to WebAssembly for offline use
- [ ] Where designer workspaces are stored (local files, Git, a service)
- [ ] Open source or internal, which decides whether upstream OPA tests can be vendored as-is (Apache-2.0)
- [ ] Performance target relative to `opa eval`; none is set in this plan
