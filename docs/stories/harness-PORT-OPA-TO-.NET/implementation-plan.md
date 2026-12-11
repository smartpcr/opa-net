---
title: "port opa to .net"
storyId: "harness:PORT-OPA-TO-.NET"
---

<!--
LIVEDOC. Tick a box only when the PR that implements it is merged and its scenarios are green on the gate
(`dotnet test OpaNet.sln` plus `npm ci && npm test` in `web/designer`).
Scope = the vertical walking skeleton of architecture.md section 7 (decision D9). Project names, decisions (D1-D12),
acceptance areas (A1-A19), sequence flows (S1-S8) and proof strategies come from architecture.md; constraint ids (C-*),
risks (R-*), error codes and package pins come from tech-spec.md. This file owns phasing and task breakdown only.
Proof tags follow architecture.md section 9: in-process | golden | service:local-fs | service:loopback-http |
service:designer-host | service:designer-host-process (A17, CI-only, never gate-blocking per D10). No `lab` work exists.
Every new project sets <TargetFrameworks>net10.0</TargetFrameworks> explicitly (D2, C-20), uses central package
versions only (C-22), and follows .editorconfig (this. qualification, usings inside namespace, file header; C-23).
-->

# Phase 1: Foundations and Harness

## Dependencies
- _none -- start phase_

## Stage 1.1: Solution Scaffolding

### Implementation Steps
- [ ] Retarget `src/OpaNet/OpaNet.csproj` to `<TargetFrameworks>net10.0</TargetFrameworks>` (drops `net462`, D2), set `<RootNamespace>OpaNet.Rego</RootNamespace>` and `<IsPackable>true</IsPackable>`; keep the existing package id so the published `0.6` line continues (R-14)
- [ ] Create library projects `src/OpaNet.Syntax`, `src/OpaNet.Compiler`, `src/OpaNet.Runtime`, `src/OpaNet.Bundles`, `src/OpaNet.LanguageServer`, each `net10.0`-only and packable, with project references exactly as the dependency rule in architecture.md 1.1 (Syntax <- Compiler <- Runtime; Bundles -> Compiler + Runtime; LanguageServer -> Syntax + Compiler, never Runtime), and add them to `OpaNet.sln`
- [ ] Add `src/OpaNet` project references to Syntax, Compiler, Runtime and Bundles so the facade assembly compiles against the full engine graph from day one
- [ ] Create MSTest projects `tests/OpaNet.Syntax.Tests`, `tests/OpaNet.Compiler.Tests`, `tests/OpaNet.Runtime.Tests` with `<IsTestProject>true</IsTestProject>` and an explicit `net10.0` override (otherwise Windows legs inherit `net462;net10.0`, C-20); add to `OpaNet.sln`
- [ ] Create `tests/OpaNet.TestFixtures` (non-test class library) with `EmbeddedResources.Open(assembly, name)`, `TempDirFixture` (creates `Path.GetTempPath()/opanet-tests/<guid>`, deletes on dispose) and a `SnapshotAssert` helper for committed snapshots, per architecture.md 9.0
- [ ] Add `tests/OpaNet.Syntax.Tests/LayeringTests.cs` asserting via `Assembly.GetReferencedAssemblies()` that `OpaNet.LanguageServer` does not reference `OpaNet.Runtime` and that Syntax/Compiler/Runtime/OpaNet reference no `OpenTelemetry*`, `Microsoft.AspNetCore*` or logging assemblies (C-26)
- [ ] Add `tests/OpaNet.Syntax.Tests/TargetFrameworkTests.cs` asserting every `OpaNet.*` engine assembly carries `TargetFrameworkAttribute` `.NETCoreApp,Version=v10.0`
- [ ] Verify `.github/workflows/build.yml` auto-detects the new test projects on ubuntu and windows, Debug and Release; adjust its test-project discovery glob to include `tests/**` if it only scans `src/`
- [ ] Gate publication before any new package exists: add `&& vars.OPANET_PUBLISH_ENABLED == 'true'` to the `Publish NuGet package` step condition in `build.yml` (and the publish step of `release.yml`), because from this stage on the `OpaNet` package depends on unpublished `OpaNet.Syntax`/`Compiler`/`Runtime`/`Bundles` packages; packages remain uploaded as the `nuget-packages` artifact only until publication is approved (rollback: unset the variable)
- [ ] Set `<IncludeBuildOutput>true</IncludeBuildOutput>` in `src/OpaNet` and each new library csproj (overriding the packable default in Directory.Build.props for these projects only) so packed libraries contain their assemblies

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: net10-only outputs -- Given the solution after this stage, When `TargetFrameworkTests` loads each `OpaNet.*` engine assembly, Then every `TargetFrameworkAttribute.FrameworkName` equals `.NETCoreApp,Version=v10.0` and none is `.NETFramework` [proof: in-process; deps: none]
- [ ] Scenario: LSP layering boundary -- Given the built `OpaNet.LanguageServer` assembly, When `LayeringTests` enumerates `GetReferencedAssemblies()`, Then no reference named `OpaNet.Runtime` exists and engine libraries reference no OpenTelemetry or ASP.NET Core assembly [proof: in-process; deps: none]
- [ ] Scenario: temp dir fixture lifecycle -- Given a new `TempDirFixture`, When a test writes `a.rego` into it and disposes the fixture, Then the file existed under `Path.GetTempPath()/opanet-tests/` during the test and the directory no longer exists after dispose [proof: service:local-fs; deps: TempDirFixture creates and deletes its own directory under the OS temp dir, no gate setup]
- [ ] Scenario: publication gated -- Given the committed `.github/workflows/build.yml` and `release.yml`, When `tests/OpaNet.Syntax.Tests/WorkflowGuardTests.cs` splits each file into `- name:` step blocks as plain text (no YAML package is referenced yet in this stage), Then every step whose `run` contains `dotnet nuget push` has an `if:` containing `vars.OPANET_PUBLISH_ENABLED == 'true'` [proof: in-process; deps: workflow files embedded into the test assembly as resources]

## Stage 1.2: Vendored Corpus and Goldens

### Implementation Steps
- [ ] Add `scripts/vendor-opa.ps1` (cross-platform PowerShell) that fetches OPA tag `v1.23.0`, verifies commit `7c0ba9d` (D3, C-1), and packs `v1/test/cases/testdata/v1/**` into one deterministic archive `testdata/opa-1.23.0/cases.tar.gz` (sorted entries, fixed mtime) so the vendoring PR changes a handful of files instead of 1,208
- [ ] Commit `testdata/opa-1.23.0/cases.tar.gz`, `capabilities.json`, `builtin_metadata.json`, `LICENSE` (Apache-2.0), `NOTICE` with attribution (C-64) and `SOURCE.txt` recording tag, commit and archive SHA-256
- [ ] Add `scripts/regen-goldens.ps1` per architecture.md 9.3: refuses to run unless `opa version` reports `1.23.0`; writes `goldens/parse.tar.gz` (`opa parse --format json` per corpus module), `goldens/fmt.tar.gz` (`opa fmt`), `goldens/eval.tar.gz` (`opa eval --format json` for the differential policy set) and `goldens/cli/**`, each with a `*.meta.json` sidecar holding `opa` version and per-input SHA-256
- [ ] Add `testdata/opa-1.23.0/differential/` with the first differential policy set (v2 `and`/`or`/`not` policies outside the corpus, numbers beyond float64, code-point string indexing) used by A6
- [ ] Run `regen-goldens.ps1` off-gate once and commit the generated golden archives and sidecars (reviewed like code; the gate never runs the script)
- [ ] Add `OpaNet.TestFixtures/EmbeddedCorpus.cs` that reads `cases.tar.gz` from a manifest resource stream with `System.Formats.Tar` + `GZipStream` entirely in memory and exposes `IReadOnlyDictionary<string, byte[]>`; same reader serves the golden archives
- [ ] Add a shared `testdata/opa-1.23.0/Embedded.props` imported by test projects that embeds the archives as `EmbeddedResource` (architecture.md 9.0 rule 5)
- [ ] Add `StaleGoldenTests` that recompute each input's SHA-256 and fail with the offending path when it differs from the sidecar (R-16)

### Dependencies
- phase-foundations-and-harness/stage-solution-scaffolding

### Test Scenarios
- [ ] Scenario: corpus integrity -- Given the embedded `cases.tar.gz`, When `EmbeddedCorpus.Load()` runs, Then it yields 1,208 `.yaml` entries, the archive SHA-256 equals `SOURCE.txt`, and the entry count is written to the test log [proof: in-process; deps: embedded resource, no file system access at test time]
- [ ] Scenario: pinned capabilities -- Given embedded `capabilities.json`, When it is deserialized, Then it lists 207 builtins and exactly the features `keywords_in_refs`, `rego_v1`, `rego_v2`, `rego_v2_import`, `template_strings` [proof: in-process; deps: none]
- [ ] Scenario: stale golden detection -- Given a parse golden whose sidecar SHA-256 does not match its corpus input, When `StaleGoldenTests` runs, Then it fails naming that input path, and with matching hashes it passes [proof: golden; deps: embedded goldens/parse.tar.gz + sidecars generated off-gate by scripts/regen-goldens.ps1]

## Stage 1.3: Conformance Runner

### Implementation Steps
- [ ] Add `YamlDotNet` 18.1.0 to `Directory.Packages.props` (tech-spec 7.3.1) and create `tests/OpaNet.Conformance` (MSTest, `net10.0`, `IsTestProject`) referencing `OpaNet`, `OpaNet.Syntax` and `OpaNet.TestFixtures`
- [ ] Implement `ConformanceCase` and `ConformanceCaseLoader` mapping every YAML field the corpus uses (`note`, `query`, `modules`, `data`, `input`, `input_term`, `want_result`, `want_error_code`, `want_error`, `strict_error`, `sort_bindings`, `skip`) from the embedded archive
- [ ] Implement `ConformanceTests` with `[DynamicData]` producing one row per case and a display name `<file>#<note>`
- [ ] Introduce the `IConformanceTarget` seam with an initial `NotReadyTarget` that reports every case `Inconclusive("engine_not_ready")` so the M0 pass count is 0 (brief milestone M0)
- [ ] Implement `ResultComparer`: `want_result` with and without `sort_bindings`, `want_error_code`, and `want_error` as a substring match whether or not `strict_error` is set (upstream `testAssertErrorText`; `strict_error` only sets the engine option), comparing sets in bindings as their sorted arrays (upstream `ast.JSON`)
- [ ] Add `testdata/opa-1.23.0/exclusions.json` (empty array) with schema `{ case, reason, owner }` and `ExclusionsFileTests` rejecting entries without reason/owner or naming a non-existent case
- [ ] Add `ConformanceSummary` that writes `conformance.pass_count`, `.excluded_count`, `.unsupported_count`, `.error_text_pass_count` (R-3) and the discovered v2 file count (files containing `import rego.v2`, never hard-coded; architecture.md A3) to the test log via `TestContext`

### Dependencies
- phase-foundations-and-harness/stage-vendored-corpus-and-goldens

### Test Scenarios
- [ ] Scenario: every case enumerates -- Given the embedded corpus, When `ConformanceCaseLoader` loads all files, Then no file fails to deserialize, every file yields at least one case, and the total case count is logged [proof: in-process; deps: embedded resource]
- [ ] Scenario: sort_bindings honoured -- Given a `want_result` of two bindings in order `[x=1, x=2]` and an actual `[x=2, x=1]`, When `ResultComparer` runs with `sort_bindings: true`, Then it passes, and with `sort_bindings` unset it fails [proof: in-process; deps: none]
- [ ] Scenario: strict_error text -- Given `want_error: "var x is unsafe"` and actual message `1 error occurred: a.rego:3: rego_unsafe_var_error: var x is unsafe`, When compared with `strict_error: false` or `strict_error: true`, Then it passes; with `want_error: "var y is unsafe"` it fails under either flag [proof: in-process; deps: none]
- [ ] Scenario: v2 discovery -- Given the embedded corpus, When the summary runs, Then the discovered v2 file set is non-empty, includes files under `logic_operators` and `negation`, and its count is logged [proof: in-process; deps: embedded resource]

## Stage 1.4: Value Model and Store

### Implementation Steps
- [ ] Implement `OpaNet.Runtime/Values`: abstract immutable `RegoValue` with `Kind`, plus `RegoNull`, `RegoBoolean` singletons, `RegoString`, `RegoArray` (`ImmutableArray<RegoValue>`)
- [ ] Implement in-repo `OpaNet.Runtime/Numerics/BigDecimal` (parse from JSON literal text, compare, add, subtract, multiply, divide, truncate/round) on top of `System.Numerics.BigInteger`
- [ ] Implement `RegoNumber` with `long` fast path, `BigDecimal` fallback and preserved `RawText`; equality and comparison never go through `double` (C-8)
- [ ] Implement `RegoObject` and `RegoSet` as hash-based collections with a sorted iteration view (result order is observable)
- [ ] Implement the OPA total order `CompareTo` (null < boolean < number < string < array < object < set), `Equals` and `GetHashCode` consistent with it
- [ ] Implement `RegoString` code-point length, indexing and substring via `System.Text.Rune`
- [ ] Implement `RegoJson.Read(ref Utf8JsonReader)` preserving raw number text via `ValueSpan`, and `RegoJson.Write(Utf8JsonWriter, RegoValue)` emitting sorted object keys
- [ ] Implement `IStore` and `InMemoryStore` with snapshot-isolated read transactions and path-based `Read`/`Write`

### Dependencies
- phase-foundations-and-harness/stage-solution-scaffolding

### Test Scenarios
- [ ] Scenario: total order -- Given the values `set()`, `{}`, `[]`, `"a"`, `0`, `true`, `false`, `null` in that order, When sorted with `CompareTo`, Then the result is `null, false, true, 0, "a", [], {}, set()` [proof: in-process; deps: none]
- [ ] Scenario: exact big numbers -- Given `12345678901234567890` and `12345678901234567891` parsed from JSON, When compared, Then they are unequal, while `1.0` and `1` are equal and hash identically [proof: in-process; deps: none]
- [ ] Scenario: code-point strings -- Given the string `"\U0001F600a"` (two code points), When `CodePointLength` and `Substring(1, 1)` are evaluated, Then the length is 2 and the substring is `"a"` [proof: in-process; deps: none]
- [ ] Scenario: raw number round trip -- Given input JSON `{"n": 1e400}`, When read with `RegoJson.Read` and written back with `RegoJson.Write`, Then the output text contains `1e400` unchanged [proof: in-process; deps: none]
- [ ] Scenario: snapshot isolation -- Given an open read transaction on `InMemoryStore`, When a write transaction commits a new value at `/a`, Then the open read transaction still sees the old value and a new read transaction sees the new value [proof: in-process; deps: none]

# Phase 2: Syntax

## Dependencies
- phase-foundations-and-harness

## Stage 2.1: Source Text and Lexer

### Implementation Steps
- [ ] Implement `OpaNet.Syntax/Text/SourceText` (immutable, `LineStarts`, `WithChanges(TextChange[])`), `TextSpan`, and conversion between OPA `Location` (1-based row, 1-based code-point column) and LSP `Position` (0-based line, UTF-16 units) -- the only place this conversion exists (architecture.md 2.1)
- [ ] Implement `RegoVersion` (`V1 = 1`, `V2 = 2`, no `V0`; C-2) and `Diagnostic` with OPA codes (`rego_parse_error`, `rego_compile_error`, `rego_type_error`, `rego_unsafe_var_error`, `rego_recursion_error`) and severity
- [ ] Define the shared error primitives in assembly `OpaNet.Syntax`, namespace `OpaNet.Rego` (tech-spec 7.0.0 type placement, C-27): `Location`, `DiagnosticSeverity`, abstract `RegoException { Code }` and `RegoCompileException { Errors: IReadOnlyList<Diagnostic> }`, so the parser, compiler and facade all raise them without an upward reference
- [ ] Implement `SyntaxKind` covering tokens, trivia kinds (whitespace, newline, comment) and node kinds including `ErrorNode`
- [ ] Implement the `Lexer` producing tokens with leading/trailing trivia for identifiers, numbers, strings, raw strings, template strings (`$"..."`), operators and punctuation
- [ ] Implement version-dependent keyword classification: at V2 `and`/`or` are reserved; `import rego.v2` and `future.keywords.and|or|not` upgrade a V1 module (C-3, C-7)

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: lexer is lossless -- Given every module in the embedded corpus, When lexed, Then concatenating every token's leading trivia, text and trailing trivia reproduces the module bytes exactly [proof: in-process; deps: embedded corpus]
- [ ] Scenario: code-point vs UTF-16 columns -- Given the line `x := "\u00e9" + y` (the escape denotes one U+00E9 character, two UTF-8 bytes) where `y` is at LSP character 11 (0-based UTF-16), When converted to an OPA `Location`, Then the column is code-point column 12 (1-based; the byte offset is 12), and converting back yields the original LSP position [proof: in-process; deps: none]
- [ ] Scenario: keyword set per baseline -- Given the text `and := 1`, When lexed at V2, Then `and` is a keyword token, and at V1 without `import rego.v2` it is an identifier [proof: in-process; deps: none]

## Stage 2.2: Lossless Parser

### Implementation Steps
- [ ] Spike (time-boxed, merged as tests only): parse the `logic_operators` corpus cases including `not (a or b)` and explicit `{ ... }` operand bodies with a throwaway grammar to validate the green/red node design before the full parser
- [ ] Implement green/red tree types: `GreenNode` (immutable, position-free), `SyntaxNode` (red, lazy parent/offset), `SyntaxToken`, `SyntaxTree { Source, Root, EffectiveVersion, Diagnostics }`
- [ ] Implement `Parser` entry and `ParserOptions { RegoVersion }`; parse `package`, `import` (incl. `rego.v2`, `future.keywords.*`) and compute `EffectiveVersion`
- [ ] Parse rule heads: boolean `if`, `:=` values, `contains` multi-value, ref heads, functions with args, `default`, and `else` chains
- [ ] Parse bodies and expressions with precedence tightest-first: other expressions, `not`, `and`, `or`, `with` (C-4); explicit `{ ... }` bodies as `and`/`or`/`not` operands
- [ ] Parse terms: refs (incl. `keywords_in_refs`), arrays, objects, sets, comprehensions, calls, infix arithmetic/comparison, `some ... in`, `every`, template strings
- [ ] Implement error recovery: `Missing` and `Skipped` tokens and `ErrorNode`s so broken input always yields a tree; the parser never throws
- [ ] Enforce max nesting depth (default 1,000) with an OPA-style parse error instead of unbounded recursion (architecture.md 1.1.1)
- [ ] Port parse error messages verbatim from upstream `parser.go` for reserved `and`/`or` names and common syntax errors (C-9)
- [ ] Implement incremental reparse that reuses unchanged top-level rule green nodes after `SourceText.WithChanges`

### Dependencies
- phase-syntax/stage-source-text-and-lexer

### Test Scenarios
- [ ] Scenario: A1 lossless round trip -- Given every module in the embedded corpus parsed at its baseline, When the tree is printed back from its tokens and trivia, Then the bytes are identical to the input for every module [proof: in-process; deps: embedded corpus]
- [ ] Scenario: v2 precedence -- Given `allow if input.a or not input.b and input.c` at V2, When parsed, Then the root body expression is an `or` whose right operand is an `and` whose left operand is a negated expression [proof: in-process; deps: none]
- [ ] Scenario: broken input yields tree -- Given `allow if {` (unterminated), When parsed, Then no exception is thrown, the tree contains an `ErrorNode`, and one `rego_parse_error` diagnostic is reported with a location on line 1 [proof: in-process; deps: none]
- [ ] Scenario: reserved words at V2 -- Given `or := 1` in a module with `import rego.v2`, When parsed, Then a `rego_parse_error` is reported whose message equals the upstream message text [proof: in-process; deps: none]
- [ ] Scenario: nesting limit -- Given an expression nested 1,001 levels deep in parentheses, When parsed, Then a parse diagnostic is returned and the process does not overflow the stack [proof: in-process; deps: none]
- [ ] Scenario: incremental reuse -- Given a three-rule module, When only rule 3's text changes and the tree is reparsed, Then rules 1 and 2 reference the same `GreenNode` instances as before [proof: in-process; deps: none]

## Stage 2.3: AST Lowering and AST JSON

### Implementation Steps
- [ ] Implement `OpaNet.Syntax/Ast` records mirroring `v1/ast`: `Module`, `Package`, `Import`, `Rule`, `Head`, `Body`, `Expr`, `Term` and value kinds, `LogicalAnd`, `LogicalOr`, `SomeDecl`, `Every`, `With`, `TemplateString` (architecture.md 3.2)
- [ ] Implement `AstLowerer.Lower(SyntaxTree) -> (Module?, Diagnostic[])`: rules containing error nodes are dropped with diagnostics, sibling rules still lower
- [ ] Lower rule heads and bodies including generated wildcards and term locations exactly as upstream assigns them
- [ ] Parse `# METADATA` YAML blocks into `Annotations` (scope, title, description, schemas, entrypoint, custom)
- [ ] Implement `AstJsonWriter` emitting the `opa parse --format json` shape
- [ ] Add `ParseGoldenTests` comparing `AstJsonWriter` output with `goldens/parse.tar.gz` for every corpus module (A2)

### Dependencies
- phase-syntax/stage-lossless-parser

### Test Scenarios
- [ ] Scenario: A2 AST equals OPA -- Given every corpus module, When lowered and written with `AstJsonWriter`, Then the JSON is semantically equal to the committed `opa parse --format json` golden for that module [proof: golden; deps: embedded goldens/parse.tar.gz generated off-gate by scripts/regen-goldens.ps1]
- [ ] Scenario: partial lowering -- Given a module with three rules where rule 2 contains a syntax error, When lowered, Then the module contains rules 1 and 3 and one diagnostic points into rule 2 [proof: in-process; deps: none]
- [ ] Scenario: schema annotations -- Given a rule preceded by `# METADATA` with `schemas: [{input: schema.user}]`, When lowered, Then `Annotations.Schemas` contains the path `input` bound to `schema.user` [proof: in-process; deps: none]

## Stage 2.4: Formatter

### Implementation Steps
- [ ] Implement `Formatter.Format(SyntaxTree)` printing from the lossless tree, porting upstream `format.go` layout rules (imports, rule heads, bodies, comments, blank-line handling)
- [ ] Implement v2 layout for `and`/`or` chains, explicit bodies and `not { ... }`
- [ ] Implement `Formatter.FormatRange(SyntaxTree, TextSpan)` used by LSP range formatting and by `BlockEditPlanner`
- [ ] Add `FmtGoldenTests` comparing output with `goldens/fmt.tar.gz` byte for byte (A7, C-11)

### Dependencies
- phase-syntax/stage-lossless-parser

### Test Scenarios
- [ ] Scenario: A7 fmt parity -- Given every corpus module, When formatted, Then the output bytes equal the committed `opa fmt` golden [proof: golden; deps: embedded goldens/fmt.tar.gz generated off-gate by scripts/regen-goldens.ps1]
- [ ] Scenario: idempotence -- Given any corpus module, When formatted twice, Then the second output equals the first [proof: in-process; deps: embedded corpus]
- [ ] Scenario: range formatting preserves outside bytes -- Given a module and a span covering rule 2 only, When `FormatRange` is applied, Then the text before the span start and after the span end is byte-identical to the input (prefix/suffix comparison) [proof: in-process; deps: none]

# Phase 3: Compiler

## Dependencies
- phase-syntax

## Stage 3.1: Capabilities and Builtin Catalog

### Implementation Steps
- [ ] Implement `Capabilities` loading OPA's `capabilities.json` format (builtins, features, future keywords, `allow_net`) and the well-known instance `Capabilities.Opa_1_23_0` from the embedded vendored file
- [ ] Implement `FunctionType`, `BuiltinDescriptor` (name, args, result, `Nondeterministic`, categories, description, infix) and `BuiltinCatalog` built from `builtin_metadata.json` + `capabilities.json` (one declaration table for checker, registry and IntelliSense)
- [ ] Implement `Capabilities.CreateSupported(IEnumerable<string> implementedNames)` = all five features + `Opa_1_23_0.Builtins INTERSECT implementedNames` (D12, C-12)
- [ ] Implement the pure query `Capabilities.FindMissingBuiltins(IEnumerable<string> registryNames)` returning the sorted capability builtin names absent from the registry; the compiler raises no configuration exception (`RegoConfigurationException` is Runtime-owned and is created in Stage 4.1, tech-spec 7.0.0)

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: pinned instance -- Given `Capabilities.Opa_1_23_0`, When inspected, Then it has 207 builtins and the five features, and `BuiltinCatalog` resolves `count` to one array/set/object/string argument and a number result [proof: in-process; deps: embedded capabilities.json]
- [ ] Scenario: supported profile is an intersection -- Given implemented names `{count, plus, not_a_builtin}`, When `CreateSupported` runs, Then the profile contains exactly `count` and `plus` plus all five features [proof: in-process; deps: none]
- [ ] Scenario: missing builtins are reported -- Given `Opa_1_23_0` and registry names `{count}`, When `FindMissingBuiltins` runs, Then it returns 206 sorted names including `crypto.sha256` and excluding `count` [proof: in-process; deps: none]

## Stage 3.2: Compiler Pipeline Stages

### Implementation Steps
- [ ] Implement `CompilerContext`, `ICompilerStage`, and `CompilerPipeline` with `StopAfter(stageName)` using OPA stage names (C-10); each ported file header names its upstream file and commit `7c0ba9d`
- [ ] Port the module-tree stages from `compile.go` in upstream order: duplicate-import and keyword-override checks, rule head ref rewriting, `ResolveRefs`, `SetModuleTree`, `SetRuleTree`, `SetGraph`
- [ ] Port `RewriteLocalVars`, `RewriteExprTerms`, `RewriteComprehensionTerms`, `RewriteWithValues`, `RewritePrintCalls`, template-string rewriting (emitting `internal.template_string`)
- [ ] Port safety stages (`CheckSafetyRuleHeads`, `CheckSafetyRuleBodies`) with verbatim `rego_unsafe_var_error` messages, `CheckRecursion` (`rego_recursion_error`), `CheckRuleConflicts`, `CheckUndefinedFuncs`, `CheckVoidCalls`
- [ ] Port metadata stages (`ParseMetadataBlocks`, `SetAnnotationSet`) and `BuildRequiredCapabilities`
- [ ] Implement `QueryCompiler` for ad-hoc queries used by `RegoEngine.Prepare`
- [ ] Add `StageOrderTests` asserting the pipeline's stage-name list equals the list transcribed from `compile.go` at the pin
- [ ] Add `CompileConformanceTests` running the compile-time corpus cases (`want_error_code`, `want_error`) directly against the pipeline (A4)

### Dependencies
- phase-compiler/stage-capabilities-and-builtin-catalog

### Test Scenarios
- [ ] Scenario: stage order -- Given the constructed `CompilerPipeline`, When its stage names are listed, Then they equal the committed upstream list in order (incl. `RewriteNegationV2` at its documented position once Stage 3.4 lands) [proof: in-process; deps: none]
- [ ] Scenario: unsafe variable message -- Given `p if { x > 1 }`, When compiled, Then exactly one `rego_unsafe_var_error` is raised with the message `var x is unsafe` at row 1 [proof: in-process; deps: none]
- [ ] Scenario: recursion -- Given `p if q` and `q if p` in one package, When compiled, Then a `rego_recursion_error` is raised naming both rules [proof: in-process; deps: none]
- [ ] Scenario: A4 compile-time cases -- Given every corpus case asserting `want_error_code` with a compile-time code, When compiled, Then each passes, is excluded with reason and owner, or is classified `unsupported_builtin` [proof: in-process; deps: embedded corpus + embedded exclusions.json]
- [ ] Scenario: StopAfter -- Given a pipeline with `StopAfter("CheckTypes")`, When run on a valid module, Then `BuildRuleIndices` did not execute and no index is attached to the result [proof: in-process; deps: none]

## Stage 3.3: Type Checker and Schemas

### Implementation Steps
- [ ] Port the upstream `types` model (`Any`, `Null`, `Boolean`, `Number`, `String`, `Array`, `Object`, `Set`, `Function`) into `OpaNet.Compiler/Types`
- [ ] Port `check.go` as the `CheckTypes` stage, typing refs, calls (from `BuiltinCatalog` and user function heads), comprehensions and rule values with verbatim `rego_type_error` messages
- [ ] Add `JsonSchema.Net` 9.7.1 to `Directory.Packages.props` and implement `SchemaSet` (validate against declared draft, resolve `$ref`) plus schema-to-type conversion for `input`/`data`
- [ ] Wire schema sources: `# METADATA` `schemas:` annotations and `SchemaSet.Add` from the builder / `--schema` paths
- [ ] Raise OPA's undefined-function `rego_type_error` for calls to builtins absent from the active capabilities (C-12)

### Dependencies
- phase-compiler/stage-compiler-pipeline-stages

### Test Scenarios
- [ ] Scenario: builtin outside profile -- Given capabilities that exclude `crypto.sha256` and a rule calling it, When compiled, Then a `rego_type_error` with upstream's undefined-function message is raised [proof: in-process; deps: none]
- [ ] Scenario: schema typing -- Given a schema declaring `input.user.age` as integer and a rule `input.user.age == "x"`, When compiled with that schema, Then a `rego_type_error` reporting the type mismatch is raised; without the schema it compiles [proof: in-process; deps: embedded schema fixture]
- [ ] Scenario: schema $ref -- Given a schema whose `user` property is a `$ref` to `#/definitions/user`, When added to `SchemaSet`, Then `input.user.name` types as string [proof: in-process; deps: embedded schema fixture]

## Stage 3.4: Rego V2 Compiler Semantics

### Implementation Steps
- [ ] Implement the `RewriteNegationV2` stage: for modules whose effective baseline is V2, wrap the expansion of a negated composite expression in an implicit body (C-6)
- [ ] Extend safety checking so variables bound inside an `and`/`or` operand are not visible outside it (C-4), reporting `rego_unsafe_var_error` on outward use
- [ ] Compile `LogicalAnd`/`LogicalOr` operands with explicit bodies, including nested `not { ... }`
- [ ] Honour per-module effective versions in one compilation (a V1 module and a V2 module side by side)

### Dependencies
- phase-compiler/stage-compiler-pipeline-stages

### Test Scenarios
- [ ] Scenario: per-module negation rewrite -- Given identical text `deny if not count(input.user.roles) > 0` in module A (`import rego.v2`) and module B (V1), When compiled together, Then A's compiled body contains the implicit-body wrapper and B's does not [proof: in-process; deps: none]
- [ ] Scenario: no outward binding -- Given `p if { { x := 1 } or true; x > 0 }` at V2, When compiled, Then `rego_unsafe_var_error` for `x` is raised (the brace-less `x := 1 or true` is rejected earlier, as upstream does, with `rego_compile_error` "cannot assign vars inside implicit or operand") [proof: in-process; deps: none]
- [ ] Scenario: v2 compile cases -- Given every discovered `import rego.v2` corpus case asserting a compile error, When compiled, Then each matches `want_error_code` and `want_error` [proof: in-process; deps: embedded corpus]

## Stage 3.5: Rule Indexing

### Implementation Steps
- [x] Port the equality, `in` and ref-based parts of `index.go` as `RuleIndex` and the `BuildRuleIndices` stage (value trie, ref indices for locals and collection-key memberships); the glob/affix parts are the open step below
- [x] Port the OPA 1.23.0 indexing of `and`/`or` operands
- [x] Port `BuildComprehensionIndices`
- [ ] Deferred (owned by this stage; Stage 3.5 stays open until done): port the rest of `index.go`. This covers ref indices for `glob.match`, `startswith`/`endswith` and `strings.any_prefix_match`/`strings.any_suffix_match`, the prefix/suffix tries, the glob value mappers, the `ending` alternation kind, `oneAffixEnd` and `trieNode.compact`. Then remove the "Not ported yet" notes from `RefIndices.cs` and `RuleTrie.cs`. Until this is done, rules guarded by these builtins remain unfiltered candidates. Results stay correct, but those rules are not narrowed by the index

### Dependencies
- phase-compiler/stage-rego-v2-compiler-semantics

### Test Scenarios
- [ ] Scenario: equality indexing -- Given 100 rules `allow if input.method == "<M_i>"` with distinct methods, When the index is queried with `input.method = "GET"`, Then exactly the one matching rule is returned as a candidate [proof: in-process; deps: none]
- [ ] Scenario: or-operand indexing -- Given `allow if input.method == "GET" or input.method == "HEAD"` at V2 plus a rule for `"POST"`, When queried with `"HEAD"`, Then only the first rule is a candidate [proof: in-process; deps: none]
- [ ] Scenario: glob/affix indexing (proves the deferred step) -- Given rules `allow if startswith(input.path, "/api/")`, `allow if endswith(input.path, ".json")` and `allow if glob.match("/admin/*", ["/"], input.path)`, When the index is queried with `input.path = "/api/x"`, Then only the `startswith` rule is a candidate [proof: in-process; deps: none]

# Phase 4: Runtime and Facade

## Dependencies
- phase-compiler

## Stage 4.1: Evaluator Core

### Implementation Steps
- [ ] Define the Runtime evaluation contracts first, in assembly `OpaNet.Runtime`, namespace `OpaNet.Rego` (tech-spec 7.0.0): `EvalOptions` (all members of tech-spec 7.0.4: `Trace`, `Timeout`, `StrictBuiltinErrors`, `Metrics`, `Now`, `Seed`, `MaxTraceEvents` = 50,000), `TraceLevel` (`Off`, `Notes`, `Full`), `ResultSet` (`Results`, `Allowed`, `Trace: IReadOnlyList<TraceEvent>?`, `Metrics`, `IsUndefined`, `TraceTruncated`), `Result(Expressions, Bindings)` (bindings live on each `Result`, architecture.md 3.4), `ExprValue(Value, Text, Location)`, `EvalMetrics`, `TraceOp` (`Enter`, `Exit`, `Eval`, `Redo`, `Fail`, `Note`, `Unify`, `Index`), the `TraceEvent` record struct (`Op`, `QueryId`, `ParentId`, `Node`, `Location?`, `Locals`, `Message?`), `RegoEvalException : RegoException` and `RegoConfigurationException : RegoException { MissingBuiltins }` (code `opanet_missing_builtins`)
- [ ] Define the injection seams `IRandom` (default `SystemRandom`, test `SeededRandom`) and `IDnsResolver` (no default implementation) in `OpaNet.Runtime`, namespace `OpaNet.Rego.Runtime`, before any consumer
- [ ] Add `NodaTime` 3.3.7 and `NodaTime.Testing` 3.3.7 to `Directory.Packages.props`; define `BuiltinContext` carrying `CancellationToken`, `NodaTime.IClock`, `IRandom`, `HttpMessageHandler?`, `IDnsResolver?` and a per-query cache
- [ ] Implement `IBuiltinImplementation`, `BuiltinRegistry`/`IBuiltinRegistryBuilder` (name -> implementation) and `BuiltinException` mapped to `eval_builtin_error`; `BuiltinRegistry.ValidateAgainst(Capabilities)` calls `Capabilities.FindMissingBuiltins` and throws `RegoConfigurationException` when the list is non-empty
- [ ] Port `topdown/eval.go` core as `Evaluator`: continuation-passing evaluation, unification, ref evaluation over base documents in `IStore`
- [ ] Port virtual-document evaluation: complete rules, partial set/object rules, functions, `default`, `else`, and the virtual-document cache
- [ ] Port comprehensions (array/set/object) with comprehension indexing, `some ... in`, `every`, and `with` modifiers on `input`, `data` and functions
- [ ] Port early exit for complete rules and `eval_conflict_error` / `eval_type_error` with verbatim messages
- [ ] Check the `CancellationToken` at every rule entry and builtin call; map cancellation and `EvalOptions.Timeout` to `RegoEvalException("eval_cancel_error")`; enforce max evaluation depth (default 1,000)

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: partial set ordering -- Given `s contains x if some x in input.xs` and input `{"xs":[3,1,2,1]}`, When `data.p.s` is evaluated, Then the result is the set `{1,2,3}` serialized in sorted order [proof: in-process; deps: none]
- [ ] Scenario: complete rule conflict -- Given `p := 1 if true` and `p := 2 if true`, When `data.x.p` is evaluated, Then `RegoEvalException` with code `eval_conflict_error` and upstream's message is thrown [proof: in-process; deps: none]
- [ ] Scenario: cancellation -- Given a test-only builtin that waits on its `CancellationToken`, When evaluation is started with a token cancelled after the builtin is entered, Then `RegoEvalException` with code `eval_cancel_error` is thrown and no result is returned [proof: in-process; deps: none]
- [ ] Scenario: with modifier -- Given `allow if input.user == "alice"`, When evaluated as `data.x.allow with input.user as "alice"` with empty input, Then the result is `true` [proof: in-process; deps: none]
- [ ] Scenario: registry fails fast -- Given a `BuiltinRegistry` containing only `count` and `Capabilities.Opa_1_23_0`, When `ValidateAgainst` runs, Then `RegoConfigurationException` with code `opanet_missing_builtins` is thrown and `MissingBuiltins` has 206 names including `crypto.sha256` [proof: in-process; deps: none]

## Stage 4.2: Logical Operators and Tracing

### Implementation Steps
- [ ] Port `evalNot`, `evalLogicalAnd`, `evalLogicalOr` as separate evaluator nodes; `and`/`or` short-circuit and yield at most one result (C-4)
- [ ] Add paired V1/V2 tests in `tests/OpaNet.Runtime.Tests/NegationV1V2Tests.cs` covering sequence flow S2
- [ ] Port `topdown/trace.go` emission points so the evaluator raises the Stage 4.1 `TraceEvent`/`TraceOp` values (no new trace contract types here), and implement `ITracer` with `NullTracer` and `BufferedTracer` that fills `ResultSet.Trace`
- [ ] Implement the trace cap (default 50,000 events) driven by `EvalOptions.MaxTraceEvents`, setting `ResultSet.TraceTruncated` (architecture.md 4.5 limits)
- [ ] Add `V2CorpusTests` running every discovered `import rego.v2` corpus file end to end (A3)

### Dependencies
- phase-runtime-and-facade/stage-evaluator-core
- phase-runtime-and-facade/stage-skeleton-builtins

### Test Scenarios
- [ ] Scenario: S2 v1 vs v2 not -- Given identical text `deny if not count(input.user.roles) > 0` with input `{"user":{}}`, When evaluated with the module at V2 and at V1, Then V2 yields `deny == true` and V1 yields `deny` undefined [proof: in-process; deps: none]
- [ ] Scenario: or short-circuits -- Given a counting test builtin `t.count()` and `p if true or t.count()`, When `data.x.p` is evaluated, Then the result is `true` and `t.count` was invoked 0 times [proof: in-process; deps: none]
- [ ] Scenario: A3 v2 corpus -- Given every discovered corpus file importing `rego.v2`, When run through the evaluator with the skeleton builtins, Then every case passes (none may be excluded or classified unsupported; architecture.md 2.3.1 v2 coverage rule) [proof: in-process; deps: embedded corpus]
- [ ] Scenario: trace cap -- Given a policy producing more than 50,000 trace events and `Trace = Full`, When evaluated, Then `ResultSet.Trace` holds exactly 50,000 events and `ResultSet.TraceTruncated` is true [proof: in-process; deps: none]

## Stage 4.3: Skeleton Builtins

### Implementation Steps
- [ ] Register operators and comparison (`assign`, `eq`, `equal`, `neq`, `lt`, `lte`, `gt`, `gte`, `internal.member_2`, `internal.member_3`)
- [ ] Implement numbers (`plus`, `minus`, `mul`, `div`, `rem`, `abs`, `round`, `ceil`, `floor`, `numbers.range`, `to_number`, `format_int`) on `RegoNumber` exact arithmetic, porting Go number formatting (NG-6)
- [ ] Implement aggregates (`count`, `sum`, `product`, `max`, `min`, `sort`) and sets (`and`, `or`, `intersection`, `union`)
- [ ] Implement strings (`concat`, `contains`, `startswith`, `endswith`, `lower`, `upper`, `split`, `trim_space`, `replace`, `indexof`, `substring`) by code point
- [ ] Port Go `fmt` verbs for `sprintf` in-repo (`%v`, `%d`, `%s`, `%f`/`%.Nf`, `%e`, `%x`, `%q`, `%t`, width/flags) instead of `string.Format` (R-5)
- [ ] Implement types (`is_*`, `type_name`), arrays/objects (`array.concat`, `array.slice`, `object.get`, `object.keys`, `object.remove`, `object.union`, `object.filter`), encoding (`json.marshal`, `json.unmarshal`, `base64.encode`, `base64.decode`)
- [ ] Implement `walk`, `print`/`internal.print` (to an injected print sink), `trace`, `internal.template_string`
- [ ] Add `V2BuiltinCoverageTests` listing every builtin referenced by v2 corpus files and failing if any is not registered; register any missing one (architecture.md 2.3.1 v2 coverage rule)

### Dependencies
- phase-runtime-and-facade/stage-evaluator-core

### Test Scenarios
- [ ] Scenario: sprintf parity -- Given `sprintf("%v|%d|%.2f|%q", [[1,"a"], 42, 3.14159, "x"])`, When evaluated, Then the result is `[1, "a"]|42|3.14|"x"` exactly as Go formats it [proof: in-process; deps: none]
- [ ] Scenario: supported profile matches registry -- Given the default registry, When `Capabilities.CreateSupported(registry.Names)` is computed, Then every builtin in the skeleton table of architecture.md 2.3.1 is present and `crypto.sha256` is absent [proof: in-process; deps: embedded capabilities.json]
- [ ] Scenario: big number through json.unmarshal -- Given `json.unmarshal("12345678901234567890") + 1`, When evaluated, Then the result is `12345678901234567891` exactly [proof: in-process; deps: none]
- [ ] Scenario: v2 builtin coverage -- Given the discovered v2 corpus files, When `V2BuiltinCoverageTests` scans their calls, Then every referenced builtin has a registered implementation [proof: in-process; deps: embedded corpus]

## Stage 4.4: Builtin Plugin Packages

### Implementation Steps
- [ ] Create `src/OpaNet.Builtins.Crypto`, `src/OpaNet.Builtins.Net`, `src/OpaNet.Builtins.GraphQL`, `src/OpaNet.Builtins.JsonSchema` (`net10.0`, packable with `<IncludeBuildOutput>true</IncludeBuildOutput>`, reference `OpaNet.Runtime` only) and add to `OpaNet.sln`
- [ ] Add `AddCryptoBuiltins`, `AddNetBuiltins(HttpMessageHandler?, IDnsResolver?)`, `AddGraphQLBuiltins`, `AddJsonSchemaBuiltins` extension methods that register no builtins in this story (architecture.md 2.4, tech-spec S-6)
- [ ] Consume the `IDnsResolver` and `IRandom` seams already defined in Stage 4.1 (no new seam types here) and document them in each package's XML docs as the follow-on injection points

### Dependencies
- phase-runtime-and-facade/stage-skeleton-builtins

### Test Scenarios
- [ ] Scenario: plug-ins add nothing yet -- Given a registry built with and without all four `AddXxxBuiltins` calls, When `Capabilities.CreateSupported` is computed for both, Then the two profiles are equal [proof: in-process; deps: none]
- [ ] Scenario: runtime does not depend on plug-ins -- Given the built `OpaNet.Runtime` assembly, When its referenced assemblies are listed, Then none of the four `OpaNet.Builtins.*` assemblies appears [proof: in-process; deps: none]

## Stage 4.5: Public Facade API

### Implementation Steps
- [ ] Implement `RegoEngineBuilder` in `src/OpaNet` (`WithRegoVersion` default V2, `WithCapabilities` default `Capabilities.Supported`, `AddModule`, `AddData`, `AddSchema`, `ConfigureBuiltins`, `Build`) per architecture.md 4.1; `AddBundle` is added in Stage 5.1
- [ ] Implement `RegoEngine` (`Policy`, `Prepare`) and `PreparedQuery.EvaluateAsync` (both `JsonDocument` and `RegoValue` overloads) passing through the Runtime-owned `EvalOptions` and `ResultSet` from Stage 4.1 (the facade defines no evaluation contract types)
- [ ] Surface the Syntax-owned `RegoCompileException` (Stage 2.1) from `Build()` and the Runtime-owned `RegoEvalException` / `RegoConfigurationException` (Stage 4.1) unchanged; `Build()` calls `BuiltinRegistry.ValidateAgainst`; `WithRegoVersion` rejects undefined enum values with `ArgumentOutOfRangeException` (`opanet_invalid_rego_version`, C-2)
- [ ] Wire all four builtin plug-in packages by default in the facade
- [ ] Emit `ActivitySource("OpaNet.Rego")` spans `rego.compile`/`rego.eval` and `Meter` instruments `opanet.compile.duration`, `opanet.eval.duration`, `opanet.builtin.errors` with the tags of architecture.md 6.2 (no OpenTelemetry package, C-26)
- [ ] Add `FacadeTests` reproducing the brief's public-API sample (S1) and XML doc comments on every public type

### Dependencies
- phase-runtime-and-facade/stage-logical-operators-and-tracing
- phase-runtime-and-facade/stage-builtin-plugin-packages

### Test Scenarios
- [ ] Scenario: S1 library evaluation -- Given `authz.rego` with `import rego.v2` and `allow if input.user.admin or not (input.user.suspended or input.user.locked)`, When built and `data.authz.allow` is evaluated with input `{"user":{"admin":true}}`, Then `ResultSet.Allowed` is true [proof: in-process; deps: none]
- [ ] Scenario: compile failure surface -- Given a module `p if { x > 1 }`, When `Build()` is called, Then `RegoCompileException` is thrown whose single error has code `rego_unsafe_var_error` and message `var x is unsafe` [proof: in-process; deps: none]
- [ ] Scenario: explicit full capabilities fail fast -- Given `WithCapabilities(Capabilities.Opa_1_23_0)`, When `Build()` is called, Then `RegoConfigurationException` is thrown listing the unimplemented builtins [proof: in-process; deps: none]
- [ ] Scenario: A18 engine telemetry -- Given an `ActivityListener` and `MeterListener` on `OpaNet.Rego`, When one query is evaluated, Then a `rego.eval` activity and one `opanet.eval.duration` measurement tagged `outcome=ok` are observed [proof: in-process; deps: none]

## Stage 4.6: Conformance Burn Down

### Implementation Steps
- [ ] Replace `NotReadyTarget` with `FacadeConformanceTarget` that builds an engine per case (baseline V1 unless the module imports `rego.v2`, per S8 step 2) and evaluates the case query with `data`/`input`
- [ ] Classify cases referencing builtins outside `Capabilities.Supported` as `Inconclusive("unsupported_builtin: <name>")` (architecture.md 2.3.1)
- [ ] Triage every remaining failure: fix it, or add it to `exclusions.json` with reason and owner; the gate fails on any unclassified failure
- [ ] Track `conformance.error_text_pass_count` separately from result passes (R-3)
- [ ] Add `EvalGoldenTests` comparing `opa eval --format json` goldens for the differential policy set (A6)

### Dependencies
- phase-runtime-and-facade/stage-public-facade-api
- phase-foundations-and-harness/stage-conformance-runner

### Test Scenarios
- [ ] Scenario: A5 conformance gate -- Given the full embedded corpus, When `tests/OpaNet.Conformance` runs, Then every case is Passed, Inconclusive with an `exclusions.json` reason, or Inconclusive `unsupported_builtin`, zero cases fail, and the three counts are logged [proof: in-process; deps: embedded corpus + embedded exclusions.json]
- [ ] Scenario: unsupported classification -- Given a corpus case calling `crypto.sha256`, When run, Then it is reported `Inconclusive("unsupported_builtin: crypto.sha256")` and counted in `unsupported_count`, not in `excluded_count` [proof: in-process; deps: embedded corpus]
- [ ] Scenario: A6 differential results -- Given every policy in the differential set, When evaluated through the facade, Then results equal the committed `opa eval --format json` golden [proof: golden; deps: embedded goldens/eval.tar.gz generated off-gate by scripts/regen-goldens.ps1]
- [ ] Scenario: exclusions are tracked -- Given the committed `exclusions.json`, When `ExclusionsFileTests.CommittedFile_EveryEntry_CitesATrackedFollowUp` runs, Then every entry's reason cites a `4.6-FU-N` id from the register below; and `FormerlyExcludedCoreCase_PassesAndStaysOffTheList` proves the fixed core cases (set `k, v in` membership, number-key partial objects, `data[2]` over base data, non-string and set ref-head leaves) pass and are not excluded [proof: in-process; deps: embedded corpus + embedded exclusions.json]

### Exclusion follow-ups

Every `exclusions.json` entry cites one of these items. An exclusion is temporary: the item is done when its cases pass through the facade and the entry is deleted. Priority does not weaken that condition. All items must close, or be re-reviewed and accepted onto the design's short exclusion list, before the M4 exit (design: Testing and conformance).

| ID | Excluded case(s) | User-visible effect | Owner | Priority | Done when |
|----|------------------|---------------------|-------|----------|-----------|
| 4.6-FU-1 | `baseandvirtualdocs/test-baseandvirtualdocs-0704.yaml#baseandvirtualdocs/base/virtual: conflicts` | The compiler rejects a virtual rule nested under a base-data path ("conflicting rule for data path"); upstream compiles it and merges base and virtual data at evaluation time | runtime-and-facade | P1 | Policy compiles and the case passes |
| 4.6-FU-2 | `baseandvirtualdocs/test-baseandvirtualdocs-0705.yaml#baseandvirtualdocs/enumerate virtual errors` | Enumerating `data` when a virtual document's rules error or are undefined returns no result instead of the merged base and virtual document | runtime-and-facade | P1 | Case passes |
| 4.6-FU-3 | `refheads/test-generic-refs.yaml#refheads/general, multiple result-set entries` | General ref-head enumeration returns the same rows as upstream but in key order rather than rule order; results are correct, ordering differs | runtime-and-facade | P2 | Row order matches upstream and the case passes |
| 4.6-FU-4 | `refheads/test-generic-refs.yaml#refheads/general, overlapping rule, deep injection into other rule object value, conflict` | An object key conflict between an overlapping ref-head rule and a rule's object value is not reported (upstream `eval_conflict_error`), so a wrong merged value is returned | runtime-and-facade | P1 | The conflict error is raised and the case passes |
| 4.6-FU-5 | `comprehensions/test-comprehensions-indexed-object-conflict.yaml#comprehensions/indexed object conflict in another group` | The comprehension index raises an object key conflict from a group the query never selects; upstream evaluates lazily and returns the result | runtime-and-facade | P1 | Unselected groups are not evaluated and the case passes |
| 4.6-FU-6 | None (results are correct, so no corpus case is excluded); found by BDD case REGO-023 | The evaluator does not consult the equality and `or`-operand rule index: 100 `allow if input.method == <M_i>` rules trace `matched 100 rules` where `opa` 1.23.0 traces `matched 1 rule`, so every rule body is evaluated | runtime-and-facade | P1 | Rule evaluation narrows candidates through `RuleIndex`, the `Index` trace event reports `matched 1 rule`, and REGO-023 passes |

4.6-FU-6 has no `exclusions.json` entry because its corpus results are correct; it is registered here so PG-14
(`docs/parity/feature-parity.md`) owns it and TD-indexing (equality, or) stays Partial until it closes.

# Phase 5: Bundles and CLI

## Dependencies
- phase-runtime-and-facade

## Stage 5.1: Bundle Reader and Writer

### Implementation Steps
- [ ] Implement `IBundleSource` with `InMemoryBundleSource`, `TarGzBundleSource(Stream)` (`System.Formats.Tar` + `GZipStream`) and `DirectoryBundleSource`
- [ ] Implement `.manifest` parsing (`revision`, `roots`, `rego_version`, `file_rego_versions`, `metadata`) and effective version precedence `file_rego_versions` glob > manifest `rego_version` > `import rego.v2` > engine default (C-3)
- [ ] Implement `BundleReader` merging `data.json` and `data.yaml` (YamlDotNet) into `RegoObject` at their directory path, rejecting data outside `roots`
- [ ] Implement deterministic `BundleWriter` for directory and `.tar.gz` output
- [ ] Add `RegoEngineBuilder.AddBundle(Bundle)` loading modules with their effective versions and data into the store

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: version precedence -- Given an in-memory bundle with manifest `rego_version: 1`, `file_rego_versions: {"v2/*.rego": 2}`, and modules `v2/a.rego`, `v2/sub/c.rego`, `b.rego`, When read, Then `v2/a.rego` is V2 and `v2/sub/c.rego` (outside the glob, since `*` does not cross `/`) and `b.rego` are V1 [proof: in-process; deps: none]
- [ ] Scenario: engine default fallback -- Given an in-memory bundle whose manifest has no `rego_version` and `file_rego_versions: {"v1/*.rego": 1}`, and modules `v1/a.rego`, `v1/sub/c.rego`, `b.rego`, When read with the default engine version, Then `v1/a.rego` is V1 and `v1/sub/c.rego` and `b.rego` fall back to the engine default V2 [proof: in-process; deps: none]
- [ ] Scenario: tar.gz round trip in memory -- Given a bundle with two modules and `data.json`, When written with `BundleWriter` to a `MemoryStream` and read back via `TarGzBundleSource`, Then modules, data and manifest are equal to the originals [proof: in-process; deps: none]
- [ ] Scenario: A11b real directory and archive -- Given a bundle directory and a `.tar.gz` written to a `TempDirFixture` directory, When each is loaded with `DirectoryBundleSource` / `TarGzBundleSource(File.OpenRead(...))` and `data.authz.allow` is evaluated, Then both yield the same result [proof: service:local-fs; deps: TempDirFixture creates and deletes the temp directory in-test]

## Stage 5.2: Opanet CLI Commands

### Implementation Steps
- [ ] Create `src/OpaNet.Cli` (`net10.0`, `PackAsTool`, `ToolCommandName=opanet`, `<IncludeBuildOutput>true</IncludeBuildOutput>` overriding the packable default; `AssemblyName` and `PackageId` stay the inherited `OpaNet.Cli`, so the package is `OpaNet.Cli`, the entry assembly is `OpaNet.Cli.dll` and only the shell command is `opanet`) using the already-pinned `CommandLineParser` 2.9.1; add `tests/OpaNet.Cli.Tests`
- [ ] Implement `IConsole`, `IFileSystemView` with `PhysicalFileSystemView` and `InMemoryFileSystemView`, and `CliApp.Run(args, IConsole, IFileSystemView)`; `Program.Main` passes the physical view
- [ ] Implement `opanet eval` (`-d`, `-i`, `-b`, `--format json|pretty`, `--rego-version 1|2` default 2, `--capabilities`, `--fail`, `--fail-defined`) emitting the `opa eval --format json` shape
- [ ] Implement `opanet fmt [-w]`, `opanet check [--strict] [-s]`, `opanet parse --format json`, `opanet build -b -o`
- [ ] Implement exit codes 0/1/2 (architecture.md 2.9) and map `opanet_missing_builtins`/`opanet_invalid_rego_version` to 2
- [ ] Add CLI golden tests comparing stdout with `goldens/cli/**` (A12a)

### Dependencies
- phase-bundles-and-cli/stage-bundle-reader-and-writer

### Test Scenarios
- [ ] Scenario: A12a eval output shape -- Given an in-memory file view with `policy/authz.rego` and `input.json`, When `CliApp.Run(["eval","-d","policy/","-i","input.json","data.authz.allow","--format","json"])` runs, Then stdout equals the committed `goldens/cli/eval-authz.json` and the exit code is 0 [proof: golden; deps: embedded goldens/cli generated off-gate by scripts/regen-goldens.ps1]
- [ ] Scenario: usage error -- Given `--rego-version 0`, When `CliApp.Run` executes `eval`, Then the exit code is 2 and stderr names `opanet_invalid_rego_version` [proof: in-process; deps: none]
- [ ] Scenario: fail on undefined -- Given a query that is undefined, When `eval --fail` runs, Then the exit code is 1 [proof: in-process; deps: none]
- [ ] Scenario: A12b fmt -w on disk -- Given an unformatted `a.rego` in a `TempDirFixture` directory, When `opanet fmt -w a.rego` runs with `PhysicalFileSystemView`, Then the file on disk equals the formatter output and a second run leaves it byte-identical [proof: service:local-fs; deps: TempDirFixture creates and deletes the temp directory in-test]
- [ ] Scenario: A12b build to disk -- Given a policy directory in a `TempDirFixture`, When `opanet build -b policy/ -o bundle.tar.gz` runs, Then `bundle.tar.gz` exists on disk and `opanet eval -b bundle.tar.gz` returns the same result as `-d policy/` (S7) [proof: service:local-fs; deps: TempDirFixture creates and deletes the temp directory in-test]

# Phase 6: Language Server

## Dependencies
- phase-compiler

## Stage 6.1: LSP Session and Diagnostics

### Implementation Steps
- [ ] Add `StreamJsonRpc` 2.26.150 to `Directory.Packages.props`; create `tests/OpaNet.LanguageServer.Tests` (`net10.0`) with an in-memory duplex `Pipe` harness using `HeaderDelimitedMessageHandler` (no socket)
- [ ] Implement transport-agnostic `LanguageServerSession` taking an `IJsonRpcMessageHandler`; handle `initialize` with `initializationOptions { workspaceId, defaultRegoVersion: 2 }` and advertise only the committed capabilities (architecture.md 7)
- [ ] Implement `DocumentStore` and `DocumentState` (`Uri`, `Version`, `SourceText`, `SyntaxTree`, `SyntaxDiagnostics`, `CompileDiagnostics`, `IdMap`, `LastGoodRules`) with `didOpen`, incremental `didChange`, `didClose`, `didSave`
- [ ] Implement `Workspace` and `WorkspaceAnalyzer` (all modules, data files, `SchemaSet`, capabilities = `Capabilities.Supported`, `DefaultRegoVersion = V2`)
- [ ] Publish syntax diagnostics immediately after reparse; run `CompilerPipeline.StopAfter("CheckTypes")` behind an injected `IDebounceScheduler` (default 250 ms, cancelled by newer versions) so tests never use the real clock
- [ ] Map `Diagnostic.Code` to the LSP diagnostic `code` and relabel `rego_unsafe_var_error` on `__slot_<n>__` variables to "Empty slot: choose a value" (C-53)
- [ ] Emit `opanet.lsp.request.duration` and `opanet.lsp.diagnostics.lag` via `Meter`
- [ ] Add LSP snapshot infrastructure: fixture workspaces under `tests/OpaNet.LanguageServer.Tests/Fixtures/**` and committed responses under `Snapshots/**`, both embedded

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: immediate syntax diagnostics -- Given an open document, When `didChange` makes it `allow if {`, Then a `publishDiagnostics` for that version arrives with one diagnostic of code `rego_parse_error` before any debounce tick is advanced [proof: in-process; deps: in-memory Pipe, fake IDebounceScheduler]
- [ ] Scenario: debounce coalesces -- Given two `didChange` notifications (v2, v3) inside one debounce window, When the fake scheduler is advanced past 250 ms, Then the compiler ran once, for v3 only [proof: in-process; deps: fake IDebounceScheduler]
- [ ] Scenario: empty-slot relabel -- Given a document containing `input.user.role == __slot_3__`, When compile diagnostics are published, Then the diagnostic has code `rego_unsafe_var_error` and message `Empty slot: choose a value` [proof: in-process; deps: none]
- [ ] Scenario: A13 diagnostics snapshot -- Given the `broken-and-valid` fixture workspace, When every file is opened and the scheduler is drained, Then the published diagnostics equal the committed snapshot [proof: golden; deps: embedded Snapshots/diagnostics/*.json committed after review]

## Stage 6.2: IntelliSense Features

### Implementation Steps
- [ ] Implement `textDocument/completion`: keywords for the document's baseline, builtins from `BuiltinCatalog` filtered by `Capabilities.Supported`, rules and packages in the workspace, `input.`/`data.` paths from `SchemaSet`
- [ ] Implement `textDocument/signatureHelp` from builtin declarations and user function heads
- [ ] Implement `textDocument/hover`: inferred type from the type checker, builtin docs, rule annotations
- [ ] Implement `textDocument/formatting` and `rangeFormatting` via `Formatter`
- [ ] Implement `textDocument/documentSymbol` (package and rules)
- [ ] Implement `rego/schemaTree` returning `{ path, type, children[] }` for `input` and `data`
- [ ] Add A13 snapshot tests for each method on valid and broken fixture files

### Dependencies
- phase-language-server/stage-lsp-session-and-diagnostics

### Test Scenarios
- [ ] Scenario: completion honours supported profile -- Given `x := cry` with the cursor after `cry`, When `textDocument/completion` is requested, Then no item whose label starts with `crypto.` is returned, while `co` yields `count` and `concat` [proof: in-process; deps: none]
- [ ] Scenario: schema completion -- Given a workspace schema declaring `input.user.role`, When completion is requested after `input.us`, Then `user` is offered and after `input.user.` `role` is offered with detail `string` [proof: in-process; deps: embedded schema fixture]
- [ ] Scenario: completion on broken file -- Given a file whose rule 1 is syntactically broken, When completion is requested inside rule 2, Then rule names and builtins are still returned [proof: in-process; deps: none]
- [ ] Scenario: A13 feature snapshots -- Given the fixture workspace, When completion, hover, signatureHelp, formatting and documentSymbol are requested at the fixture positions, Then each response equals its committed snapshot [proof: golden; deps: embedded Snapshots/features/*.json committed after review]

## Stage 6.3: Block Projection

### Implementation Steps
- [ ] Define C# wire records `ModuleModel`, `RuleBlock`, `GroupBlock`, `ConditionBlock` variants, `Operand`, `BlockEdit`, `BlockEditResult` exactly as architecture.md 3.6 (incl. additive `version`, `staleScope`, `stale`, `staleRuleIds`, `code` rules with `text`/`readOnly`, `expectedType`)
- [ ] Add `tools/ProtocolGen` (console, non-packable) generating `web/designer/src/lsp/protocol.ts` and the shared scope-rule table from the C# records; commit the generated file
- [ ] Implement `BlockProjector` per the projection rules of architecture.md 3.6.1 (flattened `and` chains, `or` -> `any`, `not { }`/`not (...)` -> `none`, `compare`, `call`, `iterate`, `assign`, everything else -> `code` with exact source text)
- [ ] Map `__slot_<digits>__` variables to `Operand { kind: 'empty', expectedType }` and fill `type`/`expectedType` from the type checker
- [ ] Implement `BlockIdAllocator` with the three matching rules of architecture.md 3.6.2 (same green node, same kind+parent+normalized text, same kind+parent+position)
- [ ] Implement per-rule stale projection from `LastGoodRules` (ruleKey = head name + ordinal), `code` rules for broken rules without last-good, and `staleScope = module` on package/import errors (architecture.md 3.6.3)
- [ ] Implement the `rego/blockModel` handler (`-32602` for unknown uri)

### Dependencies
- phase-language-server/stage-lsp-session-and-diagnostics

### Test Scenarios
- [ ] Scenario: every corpus module projects -- Given every v2 corpus module, When projected, Then no exception occurs and every `code` block's `text` equals the source slice at its `range` [proof: in-process; deps: embedded corpus]
- [ ] Scenario: v2 condition tree -- Given `allow if input.a == 1 or (input.b == 2 and not { input.c == 3 })`, When projected, Then the rule body is a `GroupBlock{kind:'all', explicitBody:false}` with exactly one child, an `any` group whose children are a `compare` (`op: "=="`) and an `all` group; that `all` group's children are a `compare` and a `none` group with `explicitBody: true` containing one `compare` (architecture.md 3.6.1) [proof: in-process; deps: none]
- [ ] Scenario: bare reference falls back to code -- Given `allow if input.a`, When projected, Then the rule body is a `GroupBlock{kind:'all', explicitBody:false}` with one `code` child whose `text` is `input.a` (bare refs have no `ConditionBlock` variant, architecture.md 3.6.1 "Anything else") [proof: in-process; deps: none]
- [ ] Scenario: per-rule stale -- Given a valid two-rule module projected at v1, When rule 2 gets a syntax error at v2, Then `staleScope = rules`, `staleRuleIds` lists only rule 2's id, rule 2 is `readOnly` with its v1 projection, and rule 1 is fresh [proof: in-process; deps: none]
- [ ] Scenario: module stale -- Given a broken `package` line, When projected, Then `staleScope = module` and every rule id is in `staleRuleIds` [proof: in-process; deps: none]
- [ ] Scenario: id stability -- Given a projected module, When an unrelated rule's text changes, Then every block id of the untouched rule is unchanged [proof: in-process; deps: none]
- [ ] Scenario: generated protocol is current -- Given the C# wire records, When `ProtocolGen` runs in memory, Then its output equals the committed `web/designer/src/lsp/protocol.ts` (embedded into the test assembly) [proof: golden; deps: committed protocol.ts embedded as resource]

## Stage 6.4: Block Edit Planner

### Implementation Steps
- [ ] Implement `BlockEditPlanner` envelope validation in the fixed order of tech-spec 7.2.4 (`-32801`, `stale_model`, addressing `invalid_payload`, `unknown_block`, `stale_target`, `unmodelled_target`, content `invalid_payload`, `scope_binding_in_operand`, `would_break_syntax`)
- [ ] Implement `NewCondition` synthesis and printing (compare, call with arity padding, assign, iterate `some`/`every`, group) with `__slot_<n>__` placeholders and parenthesisation rules (tech-spec 7.2.2)
- [ ] Implement ops `insert`, `move`, `delete` planned on the lossless tree with `Formatter.FormatRange` limited to the affected expression
- [ ] Implement ops `setGroupKind` (`and` <-> `or`, wrap/unwrap `not { }`), `setOperator`, `setOperand`
- [ ] Implement ops `insertRule` (`NewRule` per tech-spec 7.2.3) and `wrapInGroup`
- [ ] Enforce the `and`/`or` scope rule: Iterate/Assign only directly in a rule body or an `explicitBody` group; reject with `scope_binding_in_operand` and a human-readable reason (C-54, S5)
- [ ] Implement the post-check: apply edits to an in-memory copy, reparse, reject `would_break_syntax` if a new error node appears (architecture.md 3.6.3 rule 2)
- [ ] Implement `rego/applyBlockEdit` as a pure handler returning `BlockEditResult` with `version`; count rejections in `opanet.blockedit.rejections{code}`
- [ ] Add seeded property tests (`BlockRoundTripProperties`, seeds committed) for A14

### Dependencies
- phase-language-server/stage-block-projection

### Test Scenarios
- [ ] Scenario: no-op edit -- Given any v2 corpus module, When `setOperator` is applied to a compare block with its current operator, Then the returned edits leave the text byte-identical [proof: in-process; deps: embedded corpus]
- [ ] Scenario: random edit round trip -- Given the committed seeds, When a random valid `BlockEdit` is applied and the module re-projected, Then the new `ModuleModel` differs from the old one by exactly that edit and the bytes before and after the edited range are identical (prefix/suffix comparison) [proof: in-process; deps: committed seeds]
- [ ] Scenario: S4 schema field drop -- Given group `b12` at version 7, When `insert { parent: "b12", index: 2, payload: compare input.user.role == empty }` is planned, Then the result is `applied` with version 7 and one `TextEdit` inserting `input.user.role == __slot_<n>__`, and re-projection shows a `compare` whose right operand is `empty` [proof: in-process; deps: none]
- [ ] Scenario: S5 scope rejection -- Given a non-explicit `any` group, When an `iterate` `some x in input.items` is inserted into it, Then the result is `rejected` with code `scope_binding_in_operand`, a non-empty reason, and no edits [proof: in-process; deps: none]
- [ ] Scenario: stale target and stale model -- Given a module whose rule 2 is stale, When a `move` names a block nested in rule 2, Then it is rejected `stale_target` while an edit to rule 1 at the same version applies; and given a package error, When `insertRule` is sent, Then it is rejected `stale_model` [proof: in-process; deps: none]
- [ ] Scenario: would-break-syntax post-check -- Given a `setOperand` whose `text` parses as a term but whose insertion position would create a new error node, When planned, Then the result is rejected `would_break_syntax` and no edits are returned [proof: in-process; deps: none]
- [ ] Scenario: unmodelled target -- Given a `code` condition block, When `setOperand` targets it, Then the result is rejected `unmodelled_target` [proof: in-process; deps: none]

# Phase 7: Designer Host

## Dependencies
- phase-language-server
- phase-runtime-and-facade

## Stage 7.1: Host Endpoints and LSP Bridge

### Implementation Steps
- [ ] Create `src/OpaNet.Designer.Host` (`Microsoft.NET.Sdk.Web`, `net10.0`, not packable) with minimal-API `Program`, binding `127.0.0.1` by default (D11); expose `public partial class Program` for tests
- [ ] Add `Microsoft.AspNetCore.Mvc.Testing` 10.0.15 to `Directory.Packages.props`; create `tests/OpaNet.Designer.Host.Tests` with `DesignerHostFactory : WebApplicationFactory<Program>` using `TestServer` (no socket)
- [ ] Implement `GET /lsp` WebSocket upgrade bridging to `LanguageServerSession` via StreamJsonRpc `WebSocketMessageHandler` (one message per frame)
- [ ] Enforce max 16 concurrent sessions (`503 opanet_session_limit` before upgrade) and session-fault handling (close 1011) per architecture.md 1.1.1
- [ ] Implement `GET /healthz` returning `{ status, version, opaCapabilities: "1.23.0" }`, static file serving from `wwwroot` (`UseDefaultFiles` + `UseStaticFiles`) and `MapFallbackToFile("index.html")` for client routes

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: health endpoint -- Given the host started by `DesignerHostFactory`, When `GET /healthz` is called, Then the response is 200 with `opaCapabilities` equal to `1.23.0` [proof: service:designer-host; deps: DesignerHostFactory (WebApplicationFactory + TestServer, in-memory, no socket) created by the test]
- [ ] Scenario: designer assets served -- Given `DesignerHostFactory` with `WebRootPath` set to a `TempDirFixture` directory holding `index.html` (`<div id="root"></div>`) and `assets/app.js`, When `GET /`, `GET /assets/app.js` and `GET /workspaces/w1` are requested, Then all return 200, `/` and `/workspaces/w1` return the `index.html` body and `/assets/app.js` has content type `text/javascript` [proof: service:designer-host; deps: DesignerHostFactory (TestServer, no socket) + service:local-fs TempDirFixture web root]
- [ ] Scenario: A15a full S4 exchange -- Given a `TestServer.CreateWebSocketClient()` connection to `/lsp`, When the client sends `initialize`, `didOpen`, `rego/blockModel`, `rego/applyBlockEdit` (insert into a group), applies the edits and sends `didChange`, Then the next `rego/blockModel` contains the inserted `compare` block [proof: service:designer-host; deps: DesignerHostFactory with TestServer WebSocket client, in-memory IWorkspaceStore]
- [ ] Scenario: request failure isolation -- Given a session where a test-only handler throws, When that request is sent followed by `textDocument/hover`, Then the first gets a JSON-RPC error and the hover succeeds on the same session [proof: service:designer-host; deps: DesignerHostFactory with a test handler registered via ConfigureTestServices]
- [ ] Scenario: session limit -- Given 16 open `/lsp` sessions, When a 17th upgrade is attempted, Then it receives 503 with code `opanet_session_limit` [proof: service:designer-host; deps: DesignerHostFactory]

## Stage 7.2: Workspace Store and Eval API

### Implementation Steps
- [ ] Implement `IWorkspaceStore` with `InMemoryWorkspaceStore` and `FileSystemWorkspaceStore` (root from `Workspace:Root`, path normalization and confinement rejecting `..`, absolute paths and symlinks out of root, `opanet_invalid_path`)
- [ ] Implement workspace endpoints `GET /api/v1/workspaces`, `GET /api/v1/workspaces/{id}/files`, `GET/PUT/DELETE /api/v1/workspaces/{id}/files/{*path}` with `ETag` and `If-Match` (`412 opanet_etag_mismatch`)
- [ ] Implement `POST /api/v1/eval` (workspace files + unsaved `modules`, `data`, `input`, `query`, `regoVersion`, `trace`, `timeoutMs`) through the facade with the designer capabilities profile (network builtins disabled unless `Designer:AllowNetworkBuiltins`)
- [ ] Map outcomes: `200 { results, trace?, metrics, durationMs }`, `200 { results: [], error }` for eval-time policy errors, `422 { errors }` for compile errors (incl. remaining slots), `408` timeout, `400 opanet_invalid_request`, `413 opanet_body_too_large` (tech-spec 7.1)
- [ ] Inject `TimeProvider` for eval timeouts (`CancellationTokenSource(TimeSpan, TimeProvider)`) so tests use `FakeTimeProvider` instead of the real clock

### Dependencies
- phase-designer-host/stage-host-endpoints-and-lsp-bridge

### Test Scenarios
- [ ] Scenario: eval success with trace -- Given modules sent in the request and `trace: "full"`, When `POST /api/v1/eval` runs `data.authz.allow`, Then the response is 200 with `results[0]` equal to `true` and a non-empty `trace` [proof: service:designer-host; deps: DesignerHostFactory with InMemoryWorkspaceStore]
- [ ] Scenario: slots block eval -- Given a module containing `__slot_3__`, When eval is requested, Then the response is 422 with an error of code `rego_unsafe_var_error` [proof: service:designer-host; deps: DesignerHostFactory]
- [ ] Scenario: timeout -- Given a test-only blocking builtin and `timeoutMs: 100`, When `FakeTimeProvider` is advanced by 100 ms, Then the response is 408 with code `eval_cancel_error` [proof: service:designer-host; deps: DesignerHostFactory with FakeTimeProvider registered]
- [ ] Scenario: A15b etag on real files -- Given `Workspace:Root` pointing at a `TempDirFixture` directory, When a file is PUT twice in sequence and then PUT a third time with the first (now stale) etag, Then the stale PUT returns 412 and the file on disk keeps the second write's content [proof: service:designer-host; deps: DesignerHostFactory + TempDirFixture (service:local-fs) providing Workspace:Root]
- [ ] Scenario: path confinement -- Given `FileSystemWorkspaceStore` on a `TempDirFixture` root, When `PUT /api/v1/workspaces/w/files/..%2Fescape.rego` is sent, Then the response is 400 `opanet_invalid_path` and no file is created outside the root [proof: service:designer-host; deps: DesignerHostFactory + TempDirFixture (service:local-fs)]

## Stage 7.3: Host Observability and Kill Switches

### Implementation Steps
- [ ] Wire OpenTelemetry 1.9.0 (already pinned) in the host only: traces and metrics from `OpaNet.Rego` and host sources, OTLP exporter optional by config
- [ ] Emit `opanet.lsp.sessions.active` and propagate trace context from the HTTP/WebSocket upgrade into eval spans
- [ ] Implement kill switches `Designer:CanvasEnabled` (advertised in the `initialize` result so the designer falls back to text-only), `Designer:EvalEnabled` (`503 opanet_eval_disabled`), `Designer:AllowNetworkBuiltins`
- [ ] Write `docs/runbooks/designer-host.md` with the SLIs/SLOs of architecture.md 6.2, kill switches and restart recovery

### Dependencies
- phase-designer-host/stage-workspace-store-and-eval-api

### Test Scenarios
- [ ] Scenario: eval kill switch -- Given `Designer:EvalEnabled=false`, When `POST /api/v1/eval` is called, Then the response is 503 with code `opanet_eval_disabled` [proof: service:designer-host; deps: DesignerHostFactory with in-memory configuration override]
- [ ] Scenario: canvas kill switch advertised -- Given `Designer:CanvasEnabled=false`, When `initialize` is sent over `/lsp`, Then the result's experimental capabilities report `canvasEnabled: false` [proof: service:designer-host; deps: DesignerHostFactory]
- [ ] Scenario: A18 host metrics -- Given a `MeterListener`, When a `/lsp` session opens and closes, Then `opanet.lsp.sessions.active` records +1 then -1 [proof: service:designer-host; deps: DesignerHostFactory]

# Phase 8: Web Designer

## Dependencies
- phase-language-server

## Stage 8.1: Designer Shell and Monaco Editor

### Implementation Steps
- [ ] Scaffold `web/designer` (React 19.3.1, TypeScript 5.9.3 `strict`, Vite 8.4.0) with exact pins from tech-spec 7.3.2, `.npmrc` `save-exact=true` and a committed `package-lock.json`
- [ ] Configure Vitest 5.1.2 + jsdom 31.0.1 behind `npm test`; add `npm run build` emitting into `src/OpaNet.Designer.Host/wwwroot`
- [ ] Implement `lsp/connection.ts` opening `ws://<host>/lsp` and one shared JSON-RPC connection for Monaco and canvas; reconnect and replay `didOpen` on close code 1011
- [ ] Implement the `editor/` adapter over `monaco-languageclient` 10.7.0 and `@typefox/monaco-editor-react` 7.7.0 (one adapter module, C-29) sending `initializationOptions { workspaceId, defaultRegoVersion: 2 }`
- [ ] Implement layout regions (left rail, centre split, right inspector, bottom problems/run) and the `workspace/` file list with load/save via `/api/v1/workspaces` and etags
- [ ] Extend `.github/workflows/build.yml` with a Node setup step running `npm ci && npm test && npm run build` in `web/designer` on both OS legs before `dotnet build` (tech-spec S-12), so every leg compiles the production frontend into the host's `wwwroot`
- [ ] Add an opt-in `BuildDesignerAssets` MSBuild target to `src/OpaNet.Designer.Host/OpaNet.Designer.Host.csproj` (runs `npm ci` + `npm run build` in `web/designer` before `Publish` when `-p:BuildDesigner=true`) and include `wwwroot/**` in publish output, so `dotnet publish src/OpaNet.Designer.Host -c Release -p:BuildDesigner=true -o artifacts/designer-host` yields one runnable host containing the designer; add `wwwroot/` build output to `.gitignore`
- [ ] Add a Release-ubuntu CI step that runs that publish command and uploads `artifacts/designer-host` as the `designer-host` workflow artifact

### Dependencies
- phase-designer-host/stage-host-endpoints-and-lsp-bridge

### Test Scenarios
- [ ] Scenario: initialize options -- Given a mocked WebSocket, When the editor adapter starts, Then the first JSON-RPC message is `initialize` with `initializationOptions.defaultRegoVersion` equal to 2 and the open workspace id [proof: in-process; deps: Vitest + jsdom, mocked socket, node_modules from npm ci]
- [ ] Scenario: reconnect replays documents -- Given two open Monaco models, When the mocked socket closes with code 1011, Then the client reconnects and sends `didOpen` for both models with their current text [proof: in-process; deps: Vitest + jsdom, mocked socket]
- [ ] Scenario: save conflict surfaced -- Given a mocked `PUT` returning 412, When the user saves, Then the file list shows a conflict state and the buffer is not discarded [proof: in-process; deps: Vitest + jsdom, mocked fetch]
- [ ] Scenario: published host contains the designer -- Given `dotnet publish src/OpaNet.Designer.Host -c Release -p:BuildDesigner=true -o artifacts/designer-host` on the Release-ubuntu leg, When the CI assertion step inspects the output, Then `wwwroot/index.html` exists and every `assets/*.js` / `assets/*.css` file it references exists in `wwwroot/assets` [proof: service:local-fs; deps: CI runner workspace `artifacts/designer-host` produced by the publish step; node_modules from npm ci]

## Stage 8.2: Read Only Canvas

### Implementation Steps
- [ ] Implement the `canvas/` renderer for `ModuleModel` covering every rule kind (incl. `code`), every condition kind (`all`/`any`/`none` groups, `compare`, `call`, `iterate`, `assign`, `code`) and every operand kind (incl. `empty`)
- [ ] Render `code` rules/conditions as read-only monospace cards with "Edit in text editor" revealing `range` in Monaco
- [ ] Render stale rules greyed with a "stale -- fix syntax errors" badge, and a read-only banner when `staleScope = module` (architecture.md 3.6.3 rule 3)
- [ ] Implement selection sync both ways (Monaco cursor -> block id; block click -> reveal range), excluding stale and `code` rules
- [ ] Implement the `schema/` tree from `rego/schemaTree` and a read-only `inspector/` showing operator, operands and types
- [ ] Refresh the canvas via `rego/blockModel` after diagnostics for a new version arrive (S3)
- [ ] Honour the canvas kill switch: when the `initialize` result carries `canvasEnabled: false` (`Designer:CanvasEnabled=false`, E2E-P7-14), render no canvas region and let Monaco fill the centre

### Dependencies
- phase-web-designer/stage-designer-shell-and-monaco-editor

### Test Scenarios
- [ ] Scenario: renders every kind -- Given a fixture `ModuleModel` containing every rule, condition and operand kind, When rendered in jsdom, Then each block has a DOM node with its `data-block-id` and the `code` card shows the exact `text` [proof: in-process; deps: Vitest + jsdom]
- [ ] Scenario: stale rendering -- Given a `ModuleModel` with `staleScope = rules` and one stale rule, When rendered, Then that rule has the stale badge and no drop targets or drag handles, and other rules are interactive [proof: in-process; deps: Vitest + jsdom]
- [ ] Scenario: module read-only -- Given `staleScope = module`, When rendered, Then a banner is shown and no element in the canvas has a drag handle [proof: in-process; deps: Vitest + jsdom]
- [ ] Scenario: selection sync excludes code -- Given a Monaco cursor inside a `code` rule's range, When the cursor moves, Then no canvas block is selected; inside a fresh rule the matching block is selected [proof: in-process; deps: Vitest + jsdom, mocked Monaco model]
- [ ] Scenario: canvas kill switch (E2E-P8-04) -- Given an `initialize` result with `canvasEnabled: false`, When the layout renders, Then no canvas region exists and the Monaco editor fills the centre [proof: in-process; deps: Vitest + jsdom, mocked LSP connection]

## Stage 8.3: Canvas Editing Interactions

### Implementation Steps
- [ ] Add a `canvas/dnd/` adapter over `@dnd-kit/react` 0.5.3 with nested sortable containers for groups (one adapter module, C-29)
- [ ] Map the six drag-and-drop interactions to `BlockEdit`: palette -> group (`insert`), schema field -> operand (`setOperand`), schema field -> group (`insert` compare with `empty` right), move/reorder (`move`), rule -> operand (`setOperand` ref), inspector group kind (`setGroupKind`)
- [ ] Implement `canvas/blockEditClient.ts` with the mandatory version guard of architecture.md 4.4.2: flush `didChange`, one edit in flight (busy cursor), apply only when reply/request/model versions match, refetch and retry once on mismatch or `-32801`, never retry rejections
- [ ] Apply returned edits with one `pushEditOperations` call so each gesture is one undo stop; undo/redo stay Monaco's own
- [ ] Use the generated scope-rule table for hover pre-validation and show the server rejection `reason` on the drop target (S5)
- [ ] Make the inspector editable: `setOperator`, `setOperand` (focus an `empty` slot when its "Empty slot" diagnostic is clicked), `setGroupKind`, `wrapInGroup`, palette rule `insertRule`

### Dependencies
- phase-web-designer/stage-read-only-canvas

### Test Scenarios
- [ ] Scenario: interaction mapping -- Given a rendered fixture model, When each of the six interactions is simulated in jsdom, Then exactly one `rego/applyBlockEdit` request is sent with the `op`, `parent`/`target`, `index` and payload listed in tech-spec 7.2.1 for that interaction [proof: in-process; deps: Vitest + jsdom, mocked LSP connection]
- [ ] Scenario: stale reply discarded -- Given a pending edit at version 7, When the user types (model at 8) before the reply `{version: 7}` arrives, Then the edits are not applied, `rego/blockModel` is refetched and the edit is retried once; a second stale reply drops the gesture with "Document changed -- drop again" [proof: in-process; deps: Vitest + jsdom, mocked LSP connection]
- [ ] Scenario: one edit in flight -- Given an edit awaiting its reply, When a second drop occurs, Then no second request is sent and the canvas shows the busy state [proof: in-process; deps: Vitest + jsdom]
- [ ] Scenario: one undo stop -- Given an applied reply with three `TextEdit`s, When Monaco undo is invoked once, Then the model text equals the pre-edit text [proof: in-process; deps: Vitest + jsdom, Monaco model mock]
- [ ] Scenario: rejection shown not retried -- Given a reply `{kind: "rejected", code: "scope_binding_in_operand"}`, When it arrives, Then the reason is displayed on the drop target, no text changes, and no retry request is sent [proof: in-process; deps: Vitest + jsdom]

### Cross-Stage Dependencies
- phase-language-server/stage-block-edit-planner
- phase-designer-host/stage-host-endpoints-and-lsp-bridge

## Stage 8.4: Run Panel and Trace Overlay

### Implementation Steps
- [ ] Implement `run/` input JSON editor, query field and `POST /api/v1/eval` sending unsaved Monaco buffers in `modules` (S6)
- [ ] Render results, eval-time `error` (200), compile errors (422 -> Problems panel), timeout (408) and disabled (503) states
- [ ] Map `TraceEvent.Location` to block ids via the current `ModuleModel` ranges and overlay fired / failed / not-reached on fresh blocks only (never on stale or `code` rules)

### Dependencies
- phase-web-designer/stage-read-only-canvas
- phase-designer-host/stage-workspace-store-and-eval-api

### Test Scenarios
- [ ] Scenario: trace overlay mapping -- Given a mocked eval response whose trace has `Exit` at the range of compare block `b3` and `Fail` at `b4`, When the overlay renders, Then `b3` shows fired and `b4` shows failed [proof: in-process; deps: Vitest + jsdom, mocked fetch]
- [ ] Scenario: no overlay on stale rules -- Given a trace event located inside a stale rule's range, When the overlay renders, Then that rule shows no overlay state [proof: in-process; deps: Vitest + jsdom]
- [ ] Scenario: compile errors to problems -- Given a mocked 422 response with one `rego_unsafe_var_error`, When the run completes, Then the Problems panel lists it and no result is shown [proof: in-process; deps: Vitest + jsdom, mocked fetch]

# Phase 9: Release Hardening

## Dependencies
- phase-web-designer
- phase-designer-host
- phase-bundles-and-cli

## Stage 9.1: Playwright Browser Suite

### Implementation Steps
- [ ] Add `web/designer/e2e/` with `@playwright/test` 1.65.1, a `globalSetup` that resolves `publishDir = path.resolve(repoRoot, "artifacts/designer-host")` and spawns `dotnet <publishDir>/OpaNet.Designer.Host.dll --contentRoot <publishDir> --urls http://127.0.0.1:0 --Workspace:Root <temp dir>` with `cwd: publishDir` (absolute DLL path, process working directory and ASP.NET Core content root all equal the Stage 8.1 publish output, so `wwwroot` resolves to `<publishDir>/wwwroot` containing the compiled designer), parsing `Now listening on:` for `baseURL`, then failing fast unless `GET /` returns 200 HTML containing `<div id="root">`; a `globalTeardown` kills the PID (architecture.md 9.0 rule 4)
- [ ] Write specs for the six drag-and-drop interactions, undo/redo across both views, and the run panel trace overlay (A17)
- [ ] Add a separate CI-only `playwright` job to `build.yml` that first runs `dotnet publish src/OpaNet.Designer.Host -c Release -p:BuildDesigner=true -o artifacts/designer-host` (frontend compiled by the `BuildDesignerAssets` target), then `npx playwright install chromium` and the specs; it is not a required check and cannot fail the gate (D10); the specs are excluded from `npm test`

### Dependencies
- _none -- start stage_

### Test Scenarios
- [ ] Scenario: A17 drag-and-drop in a browser -- Given the host process and Chromium started by Playwright, When schema field `input.user.role` is dragged onto a rule's group, Then Monaco shows `input.user.role == __slot_<n>__` and the canvas shows the new compare block [proof: service:designer-host-process; deps: Playwright globalSetup starts the host on 127.0.0.1:0 plus service:chromium; CI-only, non-gating per D10]
- [ ] Scenario: A17 undo across views -- Given a completed canvas drop, When Ctrl+Z is pressed in Monaco, Then both the text and the canvas return to the pre-drop state [proof: service:designer-host-process; deps: Playwright globalSetup host process plus service:chromium; CI-only, non-gating per D10]
- [ ] Scenario: A17 run panel -- Given input `{"user":{"admin":true}}`, When Run is clicked, Then the result shows `true` and the `or` group's first operand is marked fired [proof: service:designer-host-process; deps: Playwright globalSetup host process plus service:chromium; CI-only, non-gating per D10]

## Stage 9.2: Packaging Benchmarks and Docs

### Implementation Steps
- [ ] Extend the `build.yml` pack step from `src/OpaNet` to every packable project of architecture.md 1.2 plus the `OpaNet.Cli` tool package (command `opanet`); the packed set stays artifact-only because the Stage 1.1 `OPANET_PUBLISH_ENABLED` gate still blocks `dotnet nuget push` (publishing stays follow-on)
- [ ] Audit that every packable csproj overrides the inherited `IncludeBuildOutput=false` (Directory.Build.props, packable `PropertyGroup`) with `<IncludeBuildOutput>true</IncludeBuildOutput>` (set at creation in Stages 1.1, 4.4 and 5.2; add it to any project missed) (scoped per project so the root default is untouched); add `scripts/verify-packages.ps1` asserting each `.nupkg` contains `lib/net10.0/<PackageId>.dll` (libraries) or, for package `OpaNet.Cli`, `tools/net10.0/any/OpaNet.Cli.dll` + `DotnetToolSettings.xml` containing a `Commands/Command` element with attributes `Name="opanet"`, `EntryPoint="OpaNet.Cli.dll"` and `Runner="dotnet"` as emitted by the SDK `GenerateToolsSettingsFile` task (tool), and run it after packing
- [ ] Bump `BenchmarkDotNet` and `BenchmarkDotNet.Diagnostics.Windows` to 0.15.8 in `Directory.Packages.props` (R-12); create `tests/OpaNet.Benchmarks` (console, `net10.0`) over a fixed policy set; add an optional non-gating benchmark job
- [ ] Add `tests/OpaNet.Runtime.Tests/BenchmarkSmokeTests.cs` invoking each benchmark method once directly and asserting its result
- [ ] Fill `docs/design.md` and `docs/implementation.md` with pointers to this story's architecture and tech spec, and update `README.md` and `CLAUDE.md` with the new projects, the `web/designer` commands and the golden regeneration procedure
- [ ] Review `exclusions.json` (every entry has reason and owner) and record final `conformance.pass_count`, `excluded_count`, `unsupported_count` in the story close-out

### Dependencies
- phase-release-hardening/stage-playwright-browser-suite

### Test Scenarios
- [ ] Scenario: benchmark bodies are correct -- Given `BenchmarkSmokeTests`, When each `[Benchmark]` method is invoked once without the BenchmarkDotNet harness, Then each returns the expected decision (e.g. `allow == true`) [proof: in-process; deps: none]
- [ ] Scenario: every packable project packs -- Given the Release leg on ubuntu, When `dotnet pack` runs for each packable project into `./packages`, Then one `.nupkg` per packable project of architecture.md 1.2 plus the `OpaNet.Cli` tool package (command `opanet`) exists, counted by a CI assertion step [proof: service:local-fs; deps: CI runner workspace directory created by the job, no external service]
- [ ] Scenario: packages carry binaries -- Given the packed `./packages`, When `scripts/verify-packages.ps1` lists each archive's entries, Then every library package contains `lib/net10.0/<PackageId>.dll` and the tool package `OpaNet.Cli.<version>.nupkg` contains `tools/net10.0/any/OpaNet.Cli.dll` and a `DotnetToolSettings.xml` whose `Commands/Command` element is `<Command Name="opanet" EntryPoint="OpaNet.Cli.dll" Runner="dotnet" />` (attributes matched by name, order-insensitive); a package with no assembly fails the step [proof: service:local-fs; deps: CI runner workspace `./packages` produced by the pack step]
- [ ] Scenario: packed tool is consumable offline -- Given a `nuget.config` whose only source is `./packages`, When `dotnet tool install OpaNet.Cli --tool-path <tmp>/tools --configfile <that nuget.config>` runs and the installed command `<tmp>/tools/opanet eval "1 + 1" --format json` executes (the Stage 5.2 `eval` verb; no `version` verb exists), Then the install succeeds without any remote source, the exit code is 0 and stdout is the `opa eval --format json` shape whose `result[0].expressions[0].value` is `2` [proof: service:local-fs; deps: CI packaging step on the Release-ubuntu leg; `<tmp>` under the runner temp dir created and deleted by the step; no network]
- [ ] Scenario: new packages stay unpublished -- Given the committed `build.yml` and `release.yml`, When `WorkflowGuardTests` (Stage 1.1) re-runs against the extended workflows, Then every step that runs `dotnet nuget push` has an `if:` containing `vars.OPANET_PUBLISH_ENABLED == 'true'` and the pack step packs more than one project [proof: in-process; deps: workflow files embedded into the test assembly as resources]
- [ ] Scenario: exclusions audited -- Given the final `exclusions.json`, When `ExclusionsFileTests` runs, Then every entry has non-empty `reason` and `owner` and names an existing case [proof: in-process; deps: embedded exclusions.json]
