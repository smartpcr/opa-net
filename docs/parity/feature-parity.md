# Feature parity: OpaNet vs. upstream OPA v1.23.0

This page compares OpaNet with the upstream [Open Policy Agent](https://github.com/open-policy-agent/opa) feature by
feature. For every upstream feature it records what OpaNet does today and what work closes any gap. The end-to-end
scenarios that prove each item are in the companion page, [upstream-e2e-scenarios.md](upstream-e2e-scenarios.md).

| | |
| --- | --- |
| Upstream pin | [`open-policy-agent/opa` tag `v1.23.0`](https://github.com/open-policy-agent/opa/tree/v1.23.0), commit `7c0ba9de299900febb624e46c8255fdf97847b12` (the same pin as [`testdata/opa-1.23.0/SOURCE.txt`](../../testdata/opa-1.23.0/SOURCE.txt), tech-spec C-1) |
| OpaNet state compared | `main` at `c6249a2` (2026-12-07) |
| Document status | **Design and plan.** Nothing on this page was implemented or run for this revision. Conformance numbers are historical evidence from the [story close-out](../stories/harness-PORT-OPA-TO-.NET/close-out.md) (recorded 2026-12-05). |
| Audience | Engineers choosing what to build next, reviewers checking a parity claim, embedders deciding whether OpaNet can replace `opa` for their use, and operators who need to know which `opa` features have no OpaNet equivalent |

**Contents:** [1. Goal (A)](#1-what-we-want-to-achieve-a) ·
[2. Summary](#2-parity-at-a-glance) ·
[3. Comparison](#3-feature-by-feature-comparison) ·
[4. Plan (B)](#4-how-we-get-there-b) ·
[5. Proof (C)](#5-how-we-prove-completion-c) ·
[6. Keeping this page true](#6-keeping-this-page-true)

---

## 1. What we want to achieve (A)

### 1.1 The problem

OpaNet started as a *vertical walking skeleton*: a managed .NET 10 Rego engine, a CLI with five commands, and a web
policy designer (tech-spec D9). The engine is faithful where it exists. It passes 1,400 of 2,538 upstream conformance
cases with zero failures. Almost all of the other 1,138 cases are not wrong; they cannot run, because they call one of
the 125 upstream builtins that OpaNet has not ported (1,133 cases), or they hit one of 5 known engine follow-ups. Beyond
the engine, upstream OPA is also a server, a management agent and a tool suite (`opa test`, `opa bench`, bundle
signing, partial evaluation, Wasm). Several of those were excluded from OpaNet on purpose (tech-spec §4.2, architecture
decision D6).

Without one list there is no way to answer "can I replace `opa` with OpaNet for X?", no order for the remaining work,
and no check that a scenario exists for each upstream behavior.

### 1.2 Vocabulary

| Term | Meaning, and why it matters here |
| --- | --- |
| **Upstream** | The Go implementation of OPA at the pin above. It defines correct behavior; OpaNet ports behavior and does not reinterpret it (tech-spec NG-6). |
| **Parity** | For the same inputs, OpaNet gives the same observable result as upstream: decision values, error codes and messages, CLI output bytes and exit codes, HTTP status and body. Speed is not part of parity (NG-8). |
| **Conformance corpus** | Upstream's 1,208 YAML test files (2,538 cases) under `v1/test/cases/testdata/v1`, vendored in `testdata/opa-1.23.0/cases.tar.gz`. It is the main proof of engine parity. |
| **Golden** | A committed output file produced by the real `opa` 1.23.0 binary off the gate (`scripts/regen-goldens.ps1`). Gate tests compare OpaNet output to goldens, so the gate never needs `opa` installed (NG-9). |
| **Builtin** | A function implemented by the engine, such as `count` or `http.send`. Upstream 1.23.0 declares 207 in `capabilities.json`. |
| **Supported profile** | The builtins OpaNet can actually execute: the upstream list intersected with OpaNet's registry (C-12). A policy calling a builtin outside the profile fails to compile with OPA's own type error, and the conformance runner classifies the case as `unsupported_builtin` instead of failing it. |
| **Deprecated builtin** | One of 11 builtins (`all`, `any`, `cast_*`, `net.cidr_overlap`, `re_match`, `set_diff`) that upstream rejects in Rego v1 modules. OpaNet has no v0, so these are *not applicable*, not gaps. |
| **Scope bucket** | Every row below falls in one of three buckets. **In scope**: built or owed by the current product. **Deferred**: tech-spec §4.1 fixed the contract but postponed the work. **Excluded**: tech-spec §4.2 / D6 says no code, interface or test may assume it. An excluded item becomes work only after an explicit scope decision (decision [PD-3](#41-design-decisions)). |
| **Rego v2** | Upstream's opt-in `import rego.v2` (OPA 1.22+): infix `and`/`or`, block-scoped `not`, template strings. OpaNet makes v2 the default everywhere and also supports v1 (D1); upstream defaults to v1. |

### 1.3 Status legend

Every comparison row has exactly one status.

| Status | Meaning |
| --- | --- |
| **Parity** | Implemented and proven by an existing gate test, golden or scenario. |
| **Partial** | Implemented with a named, documented gap. |
| **Gap** | Not implemented, and in scope or deferred. A deliverable below closes it. |
| **Excluded** | Not implemented, by the scope decision D6. A scope-gated deliverable and scenarios are written so the target is defined, but no work starts until [PD-3](#41-design-decisions) is decided. |
| **N/A** | Has no meaning for a .NET library or tool (for example a Go build tag, `pprof`, or the `gobench` output format), or is a deprecated v0-only feature. The row names the .NET equivalent where one exists. |
| **Differs** | OpaNet deliberately behaves differently (for example the v2 default). The row cites the decision. |
| **Unverified** | Probably at parity because the code is a port at the pin, but no test proves this specific upstream behavior yet. A scenario is listed to settle it. |

### 1.4 Outcomes

Each outcome links to the deliverables that produce it ([§4.2](#42-deliverables)) and the scenarios that prove it
([upstream-e2e-scenarios.md](upstream-e2e-scenarios.md)).

| Id | Observable outcome | Bucket | Deliverables | Proof |
| --- | --- | --- | --- | --- |
| <a id="po-1"></a>PO-1 | Every v1 conformance case passes: `pass_count = 2538`, `unsupported_count = 0`, `excluded_count = 0`. | In scope | PG-02, PG-04 to PG-14 | PAR-ENG-01, PAR-ENG-02, PAR-ENG-06 |
| <a id="po-2"></a>PO-2 | All 196 non-deprecated 1.23.0 builtins run with upstream behavior. The default profile equals the full upstream profile, and an explicit `Capabilities.Opa_1_23_0` builds without error. | Deferred (§4.1) | PG-04 to PG-13 | PAR-BI-01 to PAR-BI-16 |
| <a id="po-3"></a>PO-3 | Language and compiler features that are partial today (print, strict mode, metadata builtins, placeholder stages, affix indexing, caches) behave as upstream. | In scope | PG-06, PG-15 to PG-17 | PAR-LANG-01 to PAR-LANG-07, PAR-BI-05 |
| <a id="po-4"></a>PO-4 | `opanet` covers every upstream engine-level command and flag: `eval`, `fmt`, `parse`, `check`, `build`, `test`, `bench`, `deps`, `inspect`, `capabilities`, `version`, `sign`, `exec`. Output and exit codes match `opa`. | Deferred (§4.1) | PG-18 to PG-23 | PAR-CLI-01 to PAR-CLI-21 |
| <a id="po-5"></a>PO-5 | Bundles are signed, verified and patched (delta) as upstream does, including the 1.21 to 1.23 rule changes. | Deferred (§4.1) | PG-21 | PAR-BND-01 to PAR-BND-07 |
| <a id="po-6"></a>PO-6 | An embedder can do through `RegoEngineBuilder` / `PreparedQuery` everything `v1/rego` offers for local evaluation, or the gap is documented. | In scope | PG-15, PG-17 | PAR-EMB-01, PAR-LANG-05, PAR-LANG-06 |
| <a id="po-7"></a>PO-7 | *(scope-gated)* OpaNet can stand in for `opa run --server`: REST API, transport security, observability, decision logs, control plane, partial evaluation, Compile API, disk store. | Excluded (D6) | PG-24 to PG-31 | PAR-SRV-*, PAR-NET-*, PAR-OBS-*, PAR-CP-*, PAR-CMP-01 to PAR-CMP-03, PAR-STO-01, PAR-CLI-22, PAR-CLI-23, PAR-LANG-08, PAR-EMB-02 |
| <a id="po-8"></a>PO-8 | *(scope-gated, not recommended)* Wasm and IR/plan targets. | Excluded (D6) | PG-32 | PAR-CMP-04, PAR-CMP-05 |
| <a id="po-9"></a>PO-9 | Every upstream feature on this page and every upstream test suite in the companion page has a status, an owner deliverable and a scenario, and a gate test fails if a new upstream item arrives unmapped. | In scope | PG-01, PG-03 | PAR-TRC-01, PAR-TRC-02 |
| <a id="po-10"></a>PO-10 | OpaNet's own surfaces (engine library, CLI, bundles, designer host) are secure, reliable under faults and load, observable, and correctly packaged; performance is measured and reported, never gated (NG-8). Added from the [OPA test catalog](../test-scenarios/coverage-map.md). | In scope | PG-33, PG-35, PG-37 to PG-40 | `PAR-SEC`, `PAR-REL`, `PAR-CON`, `PAR-DES`, `PAR-PERF`, `PAR-FUZZ`, `PAR-DEP` scenarios in [catalog-scenarios.md](../test-scenarios/catalog-scenarios.md) |

### 1.5 Non-goals of this parity effort

- **Go-specific surface.** `pprof`, Go plugin registration, build tags, `gobench` output, `GOMAXPROCS`, and the
  jsonv2 experiment have no .NET meaning. Each such row says N/A and names the .NET equivalent if one exists.
- **Performance parity.** Measured by `tests/OpaNet.Benchmarks`, never gated (NG-8).
- **Rego v0.** Excluded by C-2. The v0 corpus (`v1/test/cases/testdata/v0`, 1,166 files) and every `--v0-compatible`
  path are N/A.
- **Changing scope by documentation.** This page does not lift any D6 exclusion. It writes down what lifting one
  would take, so the scope decision can be made with costs visible.

---

## 2. Parity at a glance

Counts are rows in [section 3](#3-feature-by-feature-comparison). Builtins are counted one per builtin (207), not one
per row.

| Area | Rows | Parity | Partial | Gap | Excluded | N/A | Differs | Unverified |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| [3.1 Language](#31-rego-language) | 27 | 16 | 5 | 1 | 1 | 2 | 1 | 1 |
| [3.2 Compiler and type checker](#32-compiler-and-type-checker) | 8 | 2 | 4 | 0 | 0 | 0 | 0 | 2 |
| [3.3 Evaluator](#33-evaluator) | 16 | 2 | 6 | 2 | 3 | 1 | 0 | 2 |
| [3.4 Builtins](#34-builtins) (per builtin) | 207 | 71 | 0 | 125 | 0 | 11 | 0 | 0 |
| [3.5 Embedding API](#35-embedding-api) | 13 | 3 | 5 | 1 | 3 | 1 | 0 | 0 |
| [3.6 Bundles](#36-bundle-format) | 13 | 5 | 0 | 4 | 2 | 0 | 0 | 2 |
| [3.7 CLI](#37-command-line) | 50 | 7 | 3 | 27 | 8 | 4 | 1 | 0 |
| [3.8 Tooling libraries](#38-tooling-libraries) | 12 | 1 | 1 | 7 | 0 | 2 | 1 | 0 |
| [3.9 Server REST API](#39-server-rest-api) | 22 | 0 | 0 | 0 | 21 | 1 | 0 | 0 |
| [3.10 Server transport and security](#310-server-transport-and-security) | 13 | 0 | 0 | 0 | 13 | 0 | 0 | 0 |
| [3.11 Configuration, plugins, REST credentials](#311-configuration-plugins-and-rest-credentials) | 17 | 0 | 0 | 0 | 16 | 1 | 0 | 0 |
| [3.12 Compile targets](#312-compile-targets-wasm-ir-data-filters) | 7 | 0 | 1 | 0 | 6 | 0 | 0 | 0 |
| [3.13 Storage](#313-storage) | 4 | 0 | 1 | 0 | 2 | 0 | 1 | 0 |
| [3.14 1.x behavior changes](#314-1x-behavior-changes) | 11 | 0 | 1 | 3 | 2 | 1 | 0 | 4 |

Rows in 3.9 to 3.11 group closely related upstream ids (for example all REST credential types are one row), so their
row counts are smaller than the number of upstream ids they cover.

**Headline.** The *language* is close to parity, the *builtin library* is about one third done, the *CLI* covers the
five core commands but few of their flags, and everything that makes `opa` a *server or agent* is excluded by design.
The cheapest large gain is builtins: 447 of the 1,208 corpus files call at least one missing builtin (static text
scan, [§3.4](#34-builtins)), and the 10 most-called missing builtins appear in 177 of those files.

---

## 3. Feature-by-feature comparison

Upstream ids (`LANG-*`, `CLI-*`, `API-*` and so on) are stable names given to upstream features for this comparison. The
"Plan" column names the deliverable in [§4.2](#42-deliverables). Scenario ids are in
[upstream-e2e-scenarios.md](upstream-e2e-scenarios.md); `E2E-P<phase>-<n>` ids are the existing story scenarios in
[e2e-scenarios.md](../stories/harness-PORT-OPA-TO-.NET/e2e-scenarios.md).

### 3.1 Rego language

| Upstream id | Feature (upstream location) | Status | OpaNet today (evidence) | Plan | Proof |
| --- | --- | --- | --- | --- | --- |
| LANG-pkg-import | `package`, `import ... as` (`v1/ast/parser.go`) | Parity | Lossless parser; corpus round-trip (`src/OpaNet.Syntax`) | – | E2E-P2-01, E2E-P2-10 |
| LANG-rules-complete | Complete rules, `default` | Parity | `EvalRules` default fallback (`EvalContext.Documents.cs`) | – | PAR-ENG-01 (`completedoc`, `defaultkeyword`) |
| LANG-rules-partial | `contains` sets, partial objects | Parity | Corpus `partialsetdoc`, `partialobjectdoc` pass | – | PAR-ENG-01 |
| LANG-ref-heads | General refs in rule heads | Partial | Supported; 2 corpus cases excluded: row order (4.6-FU-3), missing deep-injection conflict error (4.6-FU-4) | PG-14 | PAR-ENG-06 |
| LANG-functions | Functions, `default f(_)`, void-call check | Parity | `EvalFunction` (`EvalContext.Documents.cs`) | – | PAR-ENG-01 (`functions`, `functionerrors`) |
| LANG-else | `else` chains | Parity | `rule.Else` iteration | – | PAR-ENG-01 (`elsekeyword`) |
| LANG-if / LANG-contains / LANG-in / LANG-every / LANG-some / LANG-not | v1 keywords | Parity | AST `SomeDecl`, `Every`, `Not` (`src/OpaNet.Syntax/Ast/Policy.cs`); `in` lowered to `internal.member_2/3` | – | PAR-ENG-01 (`every`, `containskeyword`, `negation`) |
| LANG-not-v2 | Block-scoped `not` (1.17) | Parity | Stage `RewriteNegationV2` (`src/OpaNet.Compiler/Pipeline/Stages/NegationV2Stage.cs`) | – | E2E-P3-07, E2E-P4-06 |
| LANG-and-or | `and` / `or` keywords (1.20) | Parity | `LogicalAnd`, `LogicalOr` AST; short-circuit evaluator | – | E2E-P2-04, E2E-P4-08, E2E-P4-09, PAR-ENG-01 (`logic_operators`) |
| LANG-with | `with` on input, data, functions | Parity | `EvalWith` (`EvalContext.Calls.cs`) | – | PAR-ENG-01 (`withkeyword`) |
| LANG-comprehensions | Array, set, object comprehensions and indexing | Partial | One eager-conflict case excluded (4.6-FU-5) | PG-14 | PAR-ENG-06 |
| LANG-assign-unify | `:=`, `=`, `==` | Parity | Corpus `assignments`, `eqexpr` | – | PAR-ENG-01 |
| LANG-template-strings | `$"...{x}..."` (1.12) | Parity | `TemplateString` node, `internal.template_string` | – | E2E-P2-07, PAR-ENG-01 (`stringinterpolation`) |
| LANG-keywords-in-refs | Keywords as ref segments (1.6) | Parity | Capability `keywords_in_refs` honored | – | PAR-ENG-01 (`keywordrefs`) |
| LANG-future-keywords | `import future.keywords.*` | Parity | `future.keywords.and/or/not` upgrade a v1 module (C-3) | – | E2E-P2-06 |
| LANG-rego-v1-import | `import rego.v1` (v0 opt-in) | N/A | Only meaningful for v0 modules; OpaNet has no v0 (C-2). Accepted as a no-op at v1. | – | – |
| LANG-rego-v2-import | `import rego.v2` (1.22) | Parity | Version precedence C-3 | – | E2E-P1-09, E2E-P4-07 |
| LANG-v0-v1-diff | v0 parsing, `--v0-compatible` | N/A | v0 rejected with `opanet_invalid_rego_version` (C-2) | – | E2E-P4-04 |
| LANG-v2 | Rego v2 as a version | Differs | OpaNet default is v2 (D1); upstream default is v1. `--rego-version 1` restores upstream default. | PG-20 (`--compatible` alias) | E2E-P5-08, PAR-CLI-21 |
| LANG-strict | Strict mode checks | Partial | CLI-only `opanet check --strict` (`src/OpaNet.Cli/StrictChecker.cs`); compiler stage `CheckUnusedImports` is a no-op placeholder | PG-16 | PAR-LANG-02 |
| LANG-annotations | `# METADATA`, scopes, schemas, `entrypoint`, `labels` (1.17), `compile` | Partial | Parsed and lowered; `schemas` drive type checks; `labels` and `compile` parsed but unused | PG-16 | PAR-LANG-03, PAR-LANG-04 |
| LANG-metadata-builtins | `rego.metadata.rule()`, `.chain()` | Gap | The `RewriteRegoMetadataCalls` stage is a no-op and both builtins are unregistered (also counted in §3.4) | PG-16 | PAR-LANG-03 |
| LANG-schema-typecheck | Schema-based type checking | Parity | `src/OpaNet.Compiler/Types/*`, `$ref` | – | E2E-P3-11, E2E-P3-12 |
| LANG-print | `print()` statements | Partial | `print` registered and `IPrintSink` exists, but the facade never enables print statements, so calls are erased (`CompilerPipeline.cs:27`) | PG-15 | PAR-LANG-01 |
| LANG-ast-json | AST JSON equal to `opa parse` | Parity | `AstJsonWriter`; goldens | – | E2E-P2-10 |
| LANG-external-rules | External rule sources (Go API) | Excluded | Server/SDK feature with no product need today | – | – |
| LANG-recursion-check | Recursion check, general-ref heads (1.21) | Unverified | Stage `CheckRecursion` ported at the pin | PG-01 | PAR-ENG-03 |

### 3.2 Compiler and type checker

| Upstream id | Feature | Status | OpaNet today (evidence) | Plan | Proof |
| --- | --- | --- | --- | --- | --- |
| CMP-compiler (stage order) | Stage list and order of `v1/ast/compile.go` | Parity | `StageNames.cs` mirrors upstream order; adds `RewriteNegationV2` | – | E2E-P3-03 |
| CMP-compiler (placeholders) | All stages functional | Partial | 5 stages are no-ops: `CheckUnusedImports`, `RewriteRegoMetadataCalls`, `RewriteTestRulesForTracing`, `CheckUnsafeBuiltins`, `CheckDeprecatedBuiltins` (`CompilerPipeline.cs:66-81`) | PG-16 | PAR-LANG-02, PAR-LANG-03, PAR-LANG-06 |
| CMP-options | `WithStrict`, `WithUnsafeBuiltins`, `WithEnablePrintStatements`, `WithKeepModules`, … | Partial | `StopAfter`, schemas, capabilities, print flag exist internally; no strict, unsafe-builtins or keep-modules options | PG-16, PG-17 | PAR-LANG-02, PAR-LANG-06 |
| CMP-typecheck | JSON Schema typing, `allow_net` for remote `$ref` | Partial | Type checker and `$ref` work; `allow_net` restriction not enforced at eval time because schema builtins are missing | PG-13 | PAR-BI-13 |
| CMP-capabilities | Capabilities JSON incl. features, future keywords, `allow_net` | Parity | `Capabilities.Load`; `wasm_abi_versions` ignored (Wasm excluded) | – | E2E-P1-05, E2E-P3-01 |
| Compile-error cases | `v1/test/compilecases` error texts | Unverified | Corpus `want_error_code` cases pass (E2E-P3-05); the separate `compilecases` YAML is not vendored | PG-01 | PAR-ENG-03 |
| Error codes and messages | Same codes, verbatim messages (C-9) | Partial | `error_text_pass_count` 79 of 248 cases that assert error text | PG-14 | PAR-ENG-01 |
| CMP-typecheck (1.21 empty types) | Empty literals get empty types | Unverified | Type checker ported at pin. The vendored v1 corpus asserts only `eval_*` error codes (135 `eval_builtin_error`, 84 `eval_type_error`, 37 `eval_conflict_error`), so no corpus case proves a `rego_type_error` | PG-34 | PAR-LANG-12, PAR-LANG-13 |

### 3.3 Evaluator

| Upstream id | Feature | Status | OpaNet today (evidence) | Plan | Proof |
| --- | --- | --- | --- | --- | --- |
| TD-query | Query evaluation | Parity | `PreparedQuery` | – | E2E-P4-01 |
| TD-indexing (equality, or) | Equality and `or`-operand indexing | Partial | `src/OpaNet.Compiler/Indexing` builds the index and selects candidates when queried directly (E2E-P3-13, E2E-P3-14), but the evaluator does not consult it: 100 `input.method == <M_i>` rules trace `matched 100 rules` where `opa` 1.23.0 traces `matched 1 rule`. Results stay correct; candidates are not narrowed (4.6-FU-6) | PG-14 | E2E-P3-13, E2E-P3-14, REGO-023 |
| TD-indexing (affix) | Glob, prefix, suffix tries | Partial | Not ported (`RefIndices.cs:10`); results stay correct, candidates are not narrowed | PG-06 | PAR-BI-05 |
| TD-early-exit | Early exit for constant rules | Unverified | Ported with the evaluator; results are correct in the corpus, but no test observes that evaluation stops early | PG-18 | PAR-CLI-04 (profile counts) |
| TD-cancel | Cancellation and deadlines | Unverified | `EvalOptions.Timeout` → `eval_cancel_error` is proven (E2E-P4-11); the `CancellationToken` path of `EvaluateAsync` is implemented but no scenario asserts it | PG-33 | E2E-P4-11, PAR-EMB-04 |
| TD-trace | Trace events and lineage filters | Partial | Off/Notes/Full, 50,000-event cap; no `Fails` or `Debug` filter, no pretty trace printer | PG-18 | PAR-CLI-03 |
| TD-print | Print hook | Partial | Seam exists; never enabled | PG-15 | PAR-LANG-01 |
| TD-instrument | Instrumentation timers | Partial | Metrics in `ResultSet.Metrics`; no per-stage instrument timers | PG-18 | PAR-CLI-04 |
| TD-caches | Inter-query and ND builtin caches | Gap | Per-evaluation caches only | PG-17 | PAR-LANG-05 |
| TD-builtin-errors | Non-fatal builtin errors, strict mode, error list | Partial | `StrictBuiltinErrors` supported; no builtin error list | PG-17 | PAR-CLI-05 |
| TD-partial | Partial evaluation | Excluded | D6 ("revisit after conformance") | PG-24 | PAR-LANG-08 |
| TD-resolver | External (Wasm) resolvers | Excluded | D6 | PG-32 | PAR-CMP-05 |
| TD-http-rt | Custom HTTP round tripper | Gap | `BuiltinServices.HttpMessageHandler` seam exists; unused until `http.send` | PG-12 | PAR-BI-11 |
| TD-metadata | Request and response metadata | Excluded | Server feature | PG-25 | PAR-SRV-13 |
| TD-stacktrace | Query stack traces on errors | N/A | Go-specific debugging aid; .NET exceptions carry stack traces | – | – |
| TD-numbers | Arbitrary-precision numbers | Parity | `src/OpaNet.Runtime/Numerics` | – | E2E-P1-13, PAR-ENG-04 |

### 3.4 Builtins

Upstream groups builtins into 30 categories in `builtin_metadata.json`; 14 builtins have no category. OpaNet
registers 71, all through `src/OpaNet.Runtime/Builtins/Core/DefaultBuiltins.cs`. The four plug-in packages
(`OpaNet.Builtins.Crypto`, `.Net`, `.GraphQL`, `.JsonSchema`) exist but register nothing yet (tech-spec S-6).

| Category | Upstream | OpaNet | Status | Missing builtins | Plan |
| --- | ---: | ---: | --- | --- | --- |
| `aggregates` | 6 | 6 | Parity | – | – |
| `array` | 4 | 2 | Gap | `array.flatten`, `array.reverse` | PG-05 |
| `bits` | 6 | 0 | Gap | `bits.and`, `bits.lsh`, `bits.negate`, `bits.or`, `bits.rsh`, `bits.xor` | PG-05 |
| `comparison` | 6 | 6 | Parity | – | – |
| `conversions` | 1 | 1 | Parity | – | – |
| `crypto` | 15 | 0 | Gap | `crypto.hmac.equal`, `crypto.hmac.md5`, `crypto.hmac.sha1`, `crypto.hmac.sha256`, `crypto.hmac.sha512`, `crypto.md5`, `crypto.parse_private_keys`, `crypto.sha1`, `crypto.sha256`, `crypto.x509.parse_and_verify_certificates`, `crypto.x509.parse_and_verify_certificates_with_options`, `crypto.x509.parse_certificate_request`, `crypto.x509.parse_certificates`, `crypto.x509.parse_keypair`, `crypto.x509.parse_rsa_private_key` | PG-09 |
| `encoding` | 19 | 4 | Gap | `base64.is_valid`, `base64url.decode`, `base64url.encode`, `base64url.encode_no_pad`, `hex.decode`, `hex.encode`, `json.is_valid`, `json.marshal_with_options`, `urlquery.decode`, `urlquery.decode_object`, `urlquery.encode`, `urlquery.encode_object`, `yaml.is_valid`, `yaml.marshal`, `yaml.unmarshal` | PG-04 |
| `glob` | 2 | 0 | Gap | `glob.match`, `glob.quote_meta` | PG-06 |
| `graph` | 3 | 1 | Gap | `graph.reachable`, `graph.reachable_paths` | PG-07 |
| `graphql` | 6 | 0 | Gap | `graphql.is_valid`, `graphql.parse`, `graphql.parse_and_verify`, `graphql.parse_query`, `graphql.parse_schema`, `graphql.schema_is_valid` | PG-13 |
| `http` | 1 | 0 | Gap | `http.send` | PG-12 |
| `internal` | 5 | 4 | Gap | `internal.test_case` (needed by `opanet test`) | PG-19 |
| `net` | 7 | 0 | Gap | `net.cidr_contains`, `net.cidr_contains_matches`, `net.cidr_expand`, `net.cidr_intersects`, `net.cidr_is_valid`, `net.cidr_merge`, `net.lookup_ip_addr` | PG-11 |
| `numbers` | 12 | 10 | Gap | `numbers.range_step`, `rand.intn` | PG-05, PG-12 |
| `object` | 13 | 5 | Gap | `json.filter`, `json.match_schema`, `json.patch`, `json.pointer_escape`, `json.remove`, `json.verify_schema`, `object.subset`, `object.union_n` | PG-05, PG-13 |
| `opa` | 1 | 0 | Gap | `opa.runtime` | PG-13 |
| `providers.aws` | 1 | 0 | Gap | `providers.aws.sign_req` | PG-12 |
| `regex` | 8 | 0 | Gap | `regex.find_all_string_submatch_n`, `regex.find_n`, `regex.globs_match`, `regex.is_valid`, `regex.match`, `regex.replace`, `regex.split`, `regex.template_match` | PG-06 |
| `rego` | 3 | 0 | Gap | `rego.metadata.chain`, `rego.metadata.rule`, `rego.parse_module` | PG-16, PG-07 |
| `semver` | 2 | 0 | Gap | `semver.compare`, `semver.is_valid` | PG-07 |
| `sets` | 5 | 5 | Parity | – | – |
| `strings` | 26 | 16 | Gap | `strings.any_prefix_match`, `strings.any_suffix_match`, `strings.count`, `strings.render_template`, `strings.replace_n`, `strings.split_n`, `trim_left`, `trim_prefix`, `trim_right`, `trim_suffix` | PG-04 |
| `time` | 10 | 0 | Gap | `time.add_date`, `time.clock`, `time.date`, `time.diff`, `time.format`, `time.now_ns`, `time.parse_duration_ns`, `time.parse_ns`, `time.parse_rfc3339_ns`, `time.weekday` | PG-08 |
| `tokens` | 15 | 0 | Gap | `io.jwt.decode`, `io.jwt.decode_verify`, `io.jwt.verify_eddsa`, `io.jwt.verify_es256`, `io.jwt.verify_es384`, `io.jwt.verify_es512`, `io.jwt.verify_hs256`, `io.jwt.verify_hs384`, `io.jwt.verify_hs512`, `io.jwt.verify_ps256`, `io.jwt.verify_ps384`, `io.jwt.verify_ps512`, `io.jwt.verify_rs256`, `io.jwt.verify_rs384`, `io.jwt.verify_rs512` | PG-10 |
| `tokensign` | 2 | 0 | Gap | `io.jwt.encode_sign`, `io.jwt.encode_sign_raw` | PG-10 |
| `tracing` | 1 | 1 | Parity | – | – |
| `types` | 8 | 8 | Parity | – | – |
| `units` | 2 | 0 | Gap | `units.parse`, `units.parse_bytes` | PG-07 |
| `uri` | 2 | 0 | Gap | `uri.is_valid`, `uri.parse` | PG-07 |
| `uuid` | 2 | 0 | Gap | `uuid.parse`, `uuid.rfc4122` | PG-07, PG-12 |
| *(uncategorised)* | 14 | 3 | N/A (11) | Implemented: `assign`, `eq`, `print`. Deprecated and rejected by upstream in v1 modules: `all`, `any`, `cast_array`, `cast_boolean`, `cast_null`, `cast_object`, `cast_set`, `cast_string`, `net.cidr_overlap`, `re_match`, `set_diff` | – |

`minus` is in both `numbers` and `sets`, so the category column sums to 208. Unique totals: 207 upstream, 71 implemented,
11 not applicable, **125 gaps**.

**Which gaps block the most corpus files.** A static scan of the vendored corpus text for `name(` calls (not a test
run; one file can call several builtins) finds 447 of 1,208 files that call at least one missing builtin. The top
blockers:

| Missing builtin | Category | Corpus files calling it | Plan |
| --- | --- | ---: | --- |
| `io.jwt.decode_verify` | tokens | 48 | PG-10 |
| `glob.match` | glob | 30 | PG-06 |
| `json.remove` | object | 26 | PG-05 |
| `net.cidr_contains` | net | 15 | PG-11 |
| `json.filter` | object | 12 | PG-05 |
| `io.jwt.decode` | tokens | 12 | PG-10 |
| `net.cidr_contains_matches`, `net.cidr_intersects` | net | 10 each | PG-11 |
| `crypto.x509.parse_certificates`, `io.jwt.encode_sign`, `io.jwt.encode_sign_raw`, `io.jwt.verify_rs256`, `regex.find_all_string_submatch_n`, `time.weekday` | various | 9 each | PG-09, PG-10, PG-06, PG-08 |
| `time.now_ns`, `graph.reachable`, `time.date` | time, graph | 7 each | PG-08, PG-07 |

The full per-directory view is [Appendix A of the scenario page](upstream-e2e-scenarios.md#appendix-a-conformance-corpus-coverage-by-category).
PG-02 replaces this estimate with an exact per-case report.

### 3.5 Embedding API

Upstream's Go `v1/rego` package versus OpaNet's facade (`RegoEngineBuilder` → `RegoEngine` → `PreparedQuery` →
`ResultSet`, architecture.md 4.1).

| Upstream id | Feature | Status | OpaNet today (evidence) | Plan | Proof |
| --- | --- | --- | --- | --- | --- |
| SDK-rego-core | Query, modules, data, input, store | Parity | `RegoEngineBuilder.AddModule`, `AddData`, `AddBundle`; `PreparedQuery.EvaluateAsync(input)` | – | E2E-P4-01 |
| SDK-rego-eval | Prepare once, evaluate many, thread-safe | Parity | `PreparedQuery` | – | E2E-P4-05 |
| SDK-rego-eval-opts | Per-evaluation options (`EvalTime`, `EvalSeed`, metrics, tracer, …) | Partial | `EvalOptions` has `Now`, `Seed`, `Trace`, `Metrics`, `Timeout`, `StrictBuiltinErrors`; no instrument, no builtin error list, no ND/inter-query caches, no rule-index or early-exit toggles | PG-17 | PAR-EMB-01 |
| SDK-rego-builtins | Custom builtins with declarations (`rego.Function*`) | Partial | `ConfigureBuiltins` adds an implementation, but only OPA builtin names count unless a custom capabilities file declares the new one | PG-17 | PAR-LANG-06 |
| SDK-rego-errors | Strict builtin errors, error list, stack traces | Partial | Strict supported | PG-17 | PAR-CLI-05 |
| SDK-rego-print | `EnablePrintStatements`, `PrintHook` | Partial | `IPrintSink` exists; no builder switch | PG-15 | PAR-LANG-01 |
| SDK-rego-trace | Tracer, pretty trace | Partial | `EvalOptions.Trace`; no pretty printer | PG-18 | PAR-CLI-03 |
| SDK-rego-metrics | Metrics, instrumentation | Parity | `ResultSet.Metrics`; `ActivitySource`/`Meter` telemetry (A18) | – | E2E-P4-19 |
| SDK-rego-caches | Inter-query, ND builtin caches | Gap | None | PG-17 | PAR-LANG-05 |
| SDK-rego-partial | `Partial`, `PrepareForPartial` | Excluded | D6 | PG-24 | PAR-LANG-08 |
| SDK-rego-compile-filters | Data filters (`v1/rego/compile`) | Excluded | D6 | PG-30 | PAR-CMP-02 |
| SDK-sdk / SDK-runtime | `v1/sdk` decisions with plugins; `runtime.NewRuntime` | Excluded | D6 (plugins, server) | PG-25, PG-28 | PAR-EMB-02 |
| SDK-rego-plugins | Target plugins (Go registration) | N/A | Go plugin mechanism; .NET uses `IBuiltinImplementation` and DI | – | – |

### 3.6 Bundle format

| Upstream id | Feature | Status | OpaNet today (evidence) | Plan | Proof |
| --- | --- | --- | --- | --- | --- |
| BND-format (directory, tar.gz) | Read directories and tarballs | Parity | `DirectoryBundleSource`, `TarGzBundleSource` | – | E2E-P5-02, E2E-P5-05 |
| BND-manifest | `revision`, `roots`, `rego_version`, `file_rego_versions`, `metadata` | Parity | `BundleManifest.cs` | – | E2E-P5-01 |
| BND-manifest (`generated`) | `generated: true` (1.23) | Gap | Not read. (The manifest `wasm` field belongs to the Excluded Wasm row below.) | PG-21 | PAR-BND-05 |
| BND-store (roots) | Root enforcement and overlap checks | Parity | `BundleReader.CheckDataRoots`, `CheckPackageRoot` | – | E2E-P5-03 |
| BND-loader (data) | `data.json` / `data.yaml` merge, YAML 1.2 | Parity | `YamlData.cs` (core schema) | – | E2E-P5-04 |
| Multiple bundles | Several bundles in one engine; overlapping roots rejected | Unverified | Repeated `-b` and `AddBundle` merge bundles, but E2E-P5-12 loads only one, and `eval -b` / `AddBundle` do not check root overlap across bundles (only `build` does) | PG-21 | PAR-BND-08 |
| PLG-bundle-signing | `.signatures.json` verification, signing | Gap | Not read; the file is silently ignored. Deferred: "requires crypto builtins" (tech-spec §4.1) | PG-21 | PAR-BND-01 to PAR-BND-03 |
| PLG-bundle-delta | `patch.json` delta bundles | Gap | Silently ignored | PG-21 | PAR-BND-04 |
| Silent ignore of unknown files | Upstream processes or rejects these files | Gap | `BundleReader` switch has no default branch | PG-21 | PAR-BND-04 |
| BND-format (plan, Wasm) | `plan.json`, `policy.wasm` | Excluded | D6 | PG-32 | PAR-CMP-04 |
| PLG-bundle-lazy / persist | Lazy loading, persistence | Excluded | Agent features (D6) | PG-29 | PAR-CP-04 |
| BND-writer | Deterministic writer | Parity | `BundleWriter` | – | E2E-P5-12 |
| CHG-1.23-bundle-root | Root is the `.manifest` directory | Unverified | Not tested | PG-21 | PAR-BND-05 |

### 3.7 Command line

OpaNet's tool is `opanet` (package `OpaNet.Cli`). It has `eval`, `fmt`, `check`, `parse`, `build`; exit codes 0/1/2.

| Upstream id | Command and flags | Status | OpaNet today (evidence) | Plan | Proof |
| --- | --- | --- | --- | --- | --- |
| CLI-eval | `eval <query>` JSON output | Parity | `opa eval --format json` shape (golden) | – | E2E-P5-06 |
| CLI-eval-fail | `--fail`, `--fail-defined` | Parity | `CliApp.ExitCodes` | – | E2E-P5-07 |
| CLI-eval-inputs | `-d`, `-b`, `-i` | Partial | Work for `.rego` and `.json`; a `-d` directory silently skips `.yaml`/`.yml` data files (`Commands.cs` `IsRego`/`IsJson`), which `opa eval -d` loads | PG-18 | E2E-P5-05, E2E-P5-12, PAR-CLI-26, PAR-CLI-27 |
| CLI-eval-inputs (rest) | `--stdin`, `-I/--stdin-input`, `--import`, `--package` | Gap | Not present | PG-18 | PAR-CLI-01 |
| CLI-eval-format | `values`, `bindings`, `pretty`, `source`, `raw`, `discard`, `--pretty-limit` | Partial | `json` and `pretty` only | PG-18 | PAR-CLI-02 |
| CLI-eval-explain | `--explain off/full/notes/fails/debug`, `--var-values` | Gap | Not present | PG-18 | PAR-CLI-03 |
| CLI-eval-metrics | `--metrics`, `--instrument` | Gap | Not present | PG-18 | PAR-CLI-04 |
| CLI-eval-profile | `--profile`, `--profile-sort`, `--profile-limit`, `--count` | Gap | Not present | PG-18 | PAR-CLI-04 |
| CLI-eval-coverage | `--coverage`, `--coverage-runs` | Gap | Not present | PG-19 | PAR-CLI-10 |
| CLI-eval-builtin-errors | `--strict-builtin-errors`, `--show-builtin-errors` | Gap | Option exists in the engine, not on the CLI | PG-18 | PAR-CLI-05 |
| CLI-eval-check | `-S/--strict`, `-s/--schema`, `--capabilities` | Partial | `--capabilities` only | PG-18 | PAR-CLI-01, PAR-CLI-05 |
| CLI-eval-misc | `--timeout`, `--ignore`, `--optimize-store-for-read-speed` | Gap | Not present (the last is N/A: OpaNet's store already keeps values) | PG-18 | PAR-CLI-05 |
| CLI-eval-partial | `-p`, `-u`, inlining flags | Excluded | D6 | PG-24 | PAR-CLI-22 |
| CLI-eval-optim / CLI-eval-target | `-O`, `-e`, `-t wasm`, indexing/early-exit toggles | Excluded | Partial eval and Wasm excluded; toggles fold into PG-18 | PG-24, PG-32 | PAR-CLI-23 |
| CLI-fmt | `-w`, `-l`, `--fail` | Parity | Byte-equal to `opa fmt` | – | E2E-P5-09, E2E-P5-11 |
| CLI-fmt (rest) | `-d/--diff`, stdin, `--check-result`, `--capabilities` | Gap | Not present | PG-20 | PAR-CLI-06 |
| CLI-fmt (`--v0-v1`, `--drop-v0-imports`) | v0 interop | N/A | No v0 (C-2) | – | – |
| CLI-parse | `parse --format json` | Parity | Golden | – | E2E-P5-09 |
| CLI-parse (rest) | `--format pretty`, `--json-include` | Gap | Not present | PG-20 | PAR-CLI-07 |
| CLI-check | `check`, `--strict`, `-s`, `-f json`, `--capabilities` | Parity | `opanet check` | – | E2E-P5-10 |
| CLI-check (rest) | `-m/--max-errors`, `-b`, `--ignore` | Gap | Not present | PG-20 | PAR-CLI-08 |
| CLI-build | `build`, `-b`, `-o` | Parity | Deterministic tarball | – | E2E-P5-12 |
| CLI-build-bundle (rest) | `-r/--revision`, `--ignore`, `--follow-symlinks`, `--capabilities` | Gap | Not present | PG-21 | PAR-BND-06, PAR-BND-07 |
| CLI-build-target | `-t wasm`, `-t plan` | Excluded | D6 | PG-32 | PAR-CLI-23 |
| CLI-build-optimize | `-O`, `-e`, `--prune-unused` | Excluded | Needs partial eval (D6) | PG-24 | PAR-CLI-23 |
| CLI-build-sign | `--signing-key`, `--verification-key`, … | Gap | Not present | PG-21 | PAR-BND-01, PAR-BND-02 |
| CLI-sign | `sign` | Gap | No verb | PG-21 | PAR-BND-01 |
| CLI-inspect | `inspect` (manifest, namespaces, capabilities, annotations) | Gap | No verb | PG-20 | PAR-CLI-16 |
| CLI-test | `test` | Gap | No verb (deferred, tech-spec §4.1) | PG-19 | PAR-CLI-09 |
| CLI-test-select / CLI-test-output | `-r`, `-z`, `--fail-on-empty`, `-p`, `--timeout`, formats, `--var-values`, `--explain` | Gap | – | PG-19 | PAR-CLI-09 |
| CLI-test-coverage | `-c`, `--threshold`, `--coverage-runs` | Gap | – | PG-19 | PAR-CLI-10 |
| CLI-test-bench | `--bench`, `--benchmem`, `--count` | Gap | – | PG-22 | PAR-CLI-11 |
| CLI-test (`--watch`) | Re-run on change | Gap | – | PG-22 | PAR-CLI-12 |
| CLI-test-misc (`-t wasm`) | Wasm test target | Excluded | D6 | PG-32 | – |
| CLI-bench | `bench` | Gap | No verb | PG-22 | PAR-CLI-11 |
| CLI-bench-e2e | `bench --e2e` against a server | Excluded | Needs the server (D6) | PG-25 | PAR-SRV-12 |
| CLI-bench (gobench format) | `--format gobench` | N/A | Go tooling format; JSON and pretty are kept | – | – |
| CLI-deps | `deps` | Gap | No verb | PG-20 | PAR-CLI-15 |
| CLI-capabilities | `capabilities --current/--version/--file` | Gap | Flag exists on other verbs; no verb | PG-20 | PAR-CLI-13 |
| CLI-version | `version`, `--check` | Gap | `AutoVersion = false`, no verb | PG-20 | PAR-CLI-14 |
| CLI-exec | `exec` over input files | Gap | No verb; local mode only without plugins | PG-22 | PAR-CLI-18 |
| CLI-oracle | `oracle find-definition` (hidden) | Gap | LSP `definition` is also a follow-on | PG-23 | PAR-CLI-20 |
| CLI-refactor | `refactor move` (hidden) | Gap | – | PG-23 | PAR-CLI-20 |
| CLI-run / CLI-run-* | `run` server and REPL, listeners, TLS, auth, config, logging, lifecycle, watch, bundle verification | Excluded | D6 | PG-25 to PG-29 | PAR-SRV-*, PAR-NET-* |
| CLI-repl | Interactive REPL | Excluded | Part of `opa run`; the designer run panel covers interactive use | – | – |
| CLI-env-flags | `OPA_<CMD>_<FLAG>` environment variables | Gap | – | PG-20 | PAR-CLI-19 |
| CLI-compatible | `--compatible=v0\|v1\|v2` | Differs | `--rego-version 1\|2`; v0 rejected. PG-20 adds `--compatible v1\|v2` as an alias for drop-in scripts | PG-20 | PAR-CLI-21 |
| CLI-capabilities-flag | `--capabilities <version\|file>` | Parity | `Commands.cs:359-377` | – | E2E-P5-10 |
| CLI-branding / CLI-useragent | Embedding commands under another brand; User-Agent | N/A | Go `cobra` embedding; User-Agent becomes relevant with `http.send` (PG-12) | – | – |
| CLI-wasm-buildtag | `opa_wasm` build tag | N/A | Go build tag | – | – |

### 3.8 Tooling libraries

| Upstream id | Feature | Status | OpaNet today | Plan | Proof |
| --- | --- | --- | --- | --- | --- |
| TOOL-format | Formatter | Parity | `Formatter`, byte-equal goldens | – | E2E-P2-11, E2E-P2-12 |
| TST-runner | Test runner (`test_*` rules, parallel, timeout, filter) | Gap | `RegoTestRunner` designed, not built (§4.1) | PG-19 | PAR-CLI-09 |
| TST-param | Parameterized tests via `internal.test_case` | Gap | – | PG-19 | PAR-CLI-09 |
| TST-reporters | Pretty and JSON reporters | Gap | – | PG-19 | PAR-CLI-09 |
| TST-bench | Benchmarks of test rules | Gap | – | PG-22 | PAR-CLI-11 |
| TOOL-cover | Coverage with reasons for uncovered ranges | Gap | – | PG-19 | PAR-CLI-10 |
| TOOL-profiler | Expression profiler | Gap | – | PG-18 | PAR-CLI-04 |
| TOOL-deps | Dependency analysis | Gap | – | PG-20 | PAR-CLI-15 |
| TOOL-refactor / TOOL-oracle | Package move, find-definition | Partial | LSP `documentSymbol` exists; `definition`, `rename` are follow-ons (architecture 4.4.1) | PG-23 | PAR-CLI-20 |
| TOOL-debug | DAP-style debugger library | Differs | OpaNet offers the designer run panel with trace overlay instead (E2E-P8-17). A DAP adapter is not planned. | – | E2E-P8-17 |
| TOOL-index-debug | Mermaid dump of the rule index | N/A | Internal debug aid | – | – |
| TOOL-logging / TOOL-metrics | Logging and metrics registry | N/A | .NET uses `ILogger`, `ActivitySource`, `Meter` (C-26) | – | E2E-P4-19 |

### 3.9 Server REST API

All rows are **Excluded** by D6 ("OPA REST server … no code, interface or test in this story may assume any of
them"). Scope-gated deliverable: PG-25 (`opanet run --server` on ASP.NET Core). The OpaNet designer host
(`src/OpaNet.Designer.Host`) is not a substitute: it serves `/lsp`, `/api/v1/eval` and workspace files on loopback
without auth (C-60), and its eval body is not OPA's.

| Upstream id | Route or feature | Proof if lifted |
| --- | --- | --- |
| API-v1-data-get, API-v1-data-post | `GET`/`POST /v1/data[/{path}]` | PAR-SRV-01 |
| API-v1-data-put, -patch, -delete | Writes to base data, `If-None-Match` | PAR-SRV-02 |
| API-v0-data-post, API-root-post | `POST /v0/data`, `POST /` default decision | PAR-SRV-03 |
| API-root-get | `GET /` HTML query page | PAR-SRV-03 |
| API-v1-policies | Policies CRUD | PAR-SRV-04 |
| API-v1-query | Ad-hoc queries | PAR-SRV-05 |
| API-v1-compile | Partial evaluation endpoint | PAR-CMP-01 |
| API-v1-compile-filters, API-compile-targets, API-compile-hints | Data filters: UCAST, SQL, Lucene | PAR-CMP-02, PAR-CMP-03 |
| API-health, API-health-policy | `/health`, `?bundles`, `?plugins`, `system.health` | PAR-SRV-06 |
| API-metrics | Prometheus `/metrics` | PAR-OBS-01 |
| API-v1-config, API-v1-status | Redacted config, last status | PAR-SRV-11 |
| API-pprof | `/debug/pprof` | N/A (Go); .NET uses `dotnet-counters` / `dotnet-trace` |
| API-extra-routes | Plugin routes and middleware | PAR-SRV-11 |
| SRV-param-pretty, -explain, -metrics, -instrument, -provenance, -strict-builtin, -rule-labels, -input | Query parameters | PAR-SRV-01, PAR-SRV-07 |
| SRV-decision-id | Decision IDs | PAR-OBS-06 |
| SRV-req-metadata | Request and response metadata | PAR-SRV-13 |
| SRV-intermediate-results, SRV-ndb-cache | Extra decision-log fields | PAR-OBS-07 |
| SRV-yaml-body | YAML request bodies | PAR-SRV-02 |
| SRV-errors | Error code set | PAR-SRV-01 to PAR-SRV-05 |
| SRV-hooks, SRV-router | Go hooks, custom mux | PAR-SRV-11 (ASP.NET Core middleware is the .NET equivalent) |
| SRV-access-log | Access-log lines | PAR-SRV-11 |
| SRV-prom-buckets | Histogram buckets | PAR-OBS-01 |

Every row is Excluded except `API-pprof`, which is N/A.

### 3.10 Server transport and security

All **Excluded** (D6). Scope-gated deliverable: PG-26.

| Upstream id | Feature | Proof if lifted |
| --- | --- | --- |
| SRV-tls, CLI-run-tls | HTTPS, CA pool, minimum version, cipher suites | PAR-NET-02 |
| SRV-tls (refresh) | Certificate hot reload | PAR-NET-01 |
| SRV-authn-tls | mTLS client identity | PAR-NET-03 |
| SRV-authn-token | Bearer token identity | PAR-NET-04 |
| SRV-authz-basic | `system.authz` policy | PAR-NET-03, PAR-NET-04 |
| SRV-unix | Unix sockets and permissions | PAR-NET-07 |
| SRV-h2c | HTTP/2 cleartext | PAR-NET-06 |
| SRV-diag-listener | Diagnostic listener | PAR-NET-05 |
| SRV-gzip-req, SRV-gzip-resp | Compression and size limits | PAR-SRV-08 |
| CLI-run-lifecycle | Shutdown grace and wait periods, ready timeout | PAR-NET-08 |
| CLI-run-watch | Reload on file change | PAR-SRV-14 |
| CLI-run-log | Log level, format, timestamp format | PAR-SRV-11 |
| CLI-run-misc | `--max-errors`, history, `--skip-known-schema-check` | PAR-SRV-11 |

### 3.11 Configuration, plugins and REST credentials

All **Excluded** (D6) except `PLG-version-check`, which is N/A. Scope-gated deliverables: PG-27 (observability),
PG-28 (decision logs and status), PG-29 (control plane).

| Upstream ids | Feature | Proof if lifted |
| --- | --- | --- |
| CFG-file, CFG-overrides, CFG-envsubst, CFG-validate | Config file, `--set`, `${ENV}`, validation | PAR-CP-09 |
| CFG-caching | Inter-query cache config | PAR-LANG-05 (engine part is in scope) |
| CFG-disk | Disk store config | PAR-STO-01 |
| CFG-tracing | OpenTelemetry tracing | PAR-OBS-04, PAR-OBS-05, PAR-OBS-11 |
| CFG-metrics-export | OTLP metrics | PAR-OBS-03 |
| CFG-labels | Labels on reports | PAR-OBS-06 |
| PLG-manager, PLG-custom, PLG-trigger | Plugin framework | PAR-CP-06, PAR-OBS-10 |
| PLG-bundle, -polling, -longpoll, -file | Bundle downloads | PAR-CP-01, PAR-CP-02 |
| PLG-bundle-oci | OCI registry | PAR-CP-03 |
| PLG-bundle-persist, -lazy, -generated | Persistence, lazy mode, generated bundles | PAR-CP-04, PAR-BND-05 |
| PLG-bundle-signing (remote) | Verify downloaded bundles | PAR-CP-05 |
| PLG-discovery | Discovery | PAR-CP-06 |
| PLG-dlog, -buffer, -mask, -drop, -fields, -prom | Decision logs | PAR-OBS-06, PAR-OBS-07, PAR-OBS-09 |
| PLG-status | Status reports | PAR-OBS-10 |
| PLG-console-logs, PLG-logger | Console and file loggers | PAR-OBS-06, PAR-OBS-08 |
| PLG-version-check | GitHub release check | N/A (product telemetry choice; not ported) |
| REST-service, REST-bearer, REST-oauth2, REST-client-tls, REST-aws, REST-gcp, REST-azure-mi, REST-custom, REST-ua | Service credentials | PAR-CP-07 |

### 3.12 Compile targets: Wasm, IR, data filters

| Upstream id | Feature | Status | Plan | Proof |
| --- | --- | --- | --- | --- |
| CMP-build (rego target) | Bundle build of plain Rego bundles (E2E-P5-12); remaining flags are in §3.7 | Partial | PG-21 | PAR-BND-06 |
| CMP-build (optimize) | `-O 1/2`, entrypoints | Excluded | PG-24 | PAR-CLI-23 |
| CMP-ir | Planner and IR, JSON/proto | Excluded | PG-32 | PAR-CMP-04 |
| CMP-wasm | Wasm compiler and runtime | Excluded | PG-32 | PAR-CMP-05 |
| API-v1-compile | Partial evaluation endpoint | Excluded | PG-24, PG-30 | PAR-CMP-01 |
| SDK-rego-compile-filters | UCAST and SQL filters | Excluded | PG-30 | PAR-CMP-02 |
| Lucene / Solr (1.23) | Lucene filters | Excluded | PG-30 | PAR-CMP-03 |

### 3.13 Storage

| Upstream id | Feature | Status | OpaNet today | Plan | Proof |
| --- | --- | --- | --- | --- | --- |
| STO-inmem | In-memory store | Partial | `InMemoryStore`, snapshot-isolated reads (E2E-P1-14); no write transactions or triggers | PG-25 | PAR-SRV-02 |
| STO-iface | Transactions, triggers, policy storage | Differs | Read-only store per engine build; writes happen by rebuilding the engine. Only needed for the server. | – | – |
| STO-disk | Badger disk store | Excluded | D6 | PG-31 | PAR-STO-01 |
| STO-custom | Custom store builder | Excluded | D6 | PG-31 | PAR-STO-01 |

### 3.14 1.x behavior changes

| Upstream id | Change | Status | OpaNet today | Plan | Proof |
| --- | --- | --- | --- | --- | --- |
| CHG-1.23-bundle-root | Bundle root is the `.manifest` directory | Unverified | Not tested | PG-21 | PAR-BND-05 |
| CHG-1.23-mysql | MySQL filters reject affix functions | Excluded | Filters excluded | PG-30 | PAR-CMP-02 |
| CHG-1.22-sig-names | Exact `.signatures.json` basename | Gap | Signing not implemented | PG-21 | PAR-BND-03 |
| CHG-1.21.3-signing | `signing` block requires signatures; unsigned deltas rejected | Gap | Signing not implemented | PG-21 | PAR-BND-03, PAR-BND-04 |
| CHG-1.21-yaml12 | YAML 1.2 core schema everywhere | Partial | Bundle data uses YAML 1.2 (`YamlData.cs`); `yaml.unmarshal` missing | PG-04 | PAR-BI-02 |
| CHG-1.21-empty-types | Empty literals have empty types | Unverified | Type checker at pin; no corpus case asserts a compile-time type error | PG-34 | PAR-LANG-12 |
| CHG-1.20-allow-net | `allow_net` limits schema `$ref` fetches | Gap | Schema builtins missing | PG-13 | PAR-BI-13 |
| CHG-1.19-assign-safety | `:=` right-hand side must be safe | Unverified | `CheckSafety` ported at pin | PG-01 | PAR-ENG-03 |
| CHG-1.19-sql-quote | SQL identifiers quoted | Excluded | Filters excluded | PG-30 | PAR-CMP-02 |
| CHG-1.17-annotations-default | Runtime processes annotations by default | Unverified | Annotations always parsed by the facade; not tested as a default | PG-16 | PAR-LANG-03 |
| CHG-1.15-httpauth | Go `HTTPAuthPlugin` caching | N/A | Go plugin API | – | – |

### 3.15 OpaNet-only features

These have no upstream counterpart and are listed so the comparison is complete in both directions.

| Feature | Where | Proof |
| --- | --- | --- |
| Rego v2 by default | D1, `RegoEngineBuilder` | E2E-P4-06, E2E-P5-08 |
| Lossless parser with error nodes; broken files still produce a tree | `OpaNet.Syntax` | E2E-P2-02 |
| Language server with canvas block model (`rego/blockModel`, `rego/applyBlockEdit`, `rego/schemaTree`) | `OpaNet.LanguageServer` | E2E-P6-* |
| Web designer: Monaco plus drag-and-drop canvas, run panel, trace overlay | `web/designer`, `OpaNet.Designer.Host` | E2E-P7-*, E2E-P8-*, E2E-P9-04 to E2E-P9-08 |
| Injected clock, random, DNS and HTTP seams for deterministic tests | `BuiltinServices` (C-43) | E2E-P9-02 |

---

## 4. How we get there (B)

### 4.1 Design decisions

| Id | Decision | Why it is needed | Tradeoff or constraint | Supports | Verified by |
| --- | --- | --- | --- | --- | --- |
| <a id="pd-1"></a>PD-1 | **Keep the single upstream pin (`v1.23.0`) until parity work for the pinned version is done.** A re-sync to a newer tag is one reviewed change that re-vendors corpus, capabilities and goldens and re-runs this comparison. | Parity is only measurable against one fixed target. Chasing upstream while porting would move the finish line every month. | Newer upstream fixes arrive late. Mitigation: a re-sync is cheap once the parity map is data (PD-5). | PO-1 to PO-9 | E2E-P1-05; PAR-TRC-01 |
| <a id="pd-2"></a>PD-2 | **Port builtin behavior, do not map it to .NET idioms** (restates NG-6 and C-13): RE2 syntax translated and run with `RegexOptions.NonBacktracking`; Go time layouts, `sprintf` verbs and number formatting reproduced; X.509 and JWT error texts copied. | Conformance cases assert exact values and error texts. A "close enough" .NET behavior fails the corpus and surprises policy authors moving from `opa`. | More code than calling .NET APIs directly; some Go behaviors (for example RE2 edge cases) need custom handling. | PO-1, PO-2 | PAR-BI-* against corpus and differential goldens |
| <a id="pd-3"></a>PD-3 | **Excluded areas stay excluded until the product owner decides otherwise, one area at a time.** The areas are: server and transport (PG-25, PG-26), observability and agent plugins (PG-27 to PG-29), partial evaluation and filters (PG-24, PG-30), disk store (PG-31), Wasm and IR (PG-32). This page writes their deliverables and scenarios so each decision has its cost visible, and marks them `scope-gated`. | D6 is a standing scope decision; documentation must not silently reverse it. | Scenarios for excluded areas are authored but not linted or run; they may need revision when the area is lifted. | PO-7, PO-8 | Review of this page; PAR-TRC-01 counts scope-gated rows separately |
| <a id="pd-4"></a>PD-4 | **Recommend lifting partial evaluation first, and keeping Wasm/IR excluded permanently.** | Partial evaluation unblocks `eval -p`, `build -O`, the Compile API and data filters, and it is engine work that fits the library. Wasm and IR exist to run policies *outside* the Go engine; OpaNet *is* the alternative engine, so a Wasm target adds a second evaluator to maintain for little gain. | Users of `opa build -t wasm` cannot move to OpaNet. | PO-7, PO-8 | Decision recorded by the product owner |
| <a id="pd-5"></a>PD-5 | **The parity map is data, checked by a gate test.** `testdata/opa-1.23.0/parity/upstream-features.json` lists every upstream id on this page with status, deliverable and scenario; `upstream-tests.json` does the same for upstream test suites. `ParityMapTests` fails when an upstream id is unmapped, a scenario id does not exist, or a status says Parity without a proof link. | "Complete coverage" must stay true after this page is edited or upstream is re-synced. A Markdown table cannot enforce that by itself. | The page and the JSON must be kept in step; the test checks that the Markdown tables and JSON agree. | PO-9 | PAR-TRC-01, PAR-TRC-02 |
| <a id="pd-6"></a>PD-6 | **Builtins that touch the outside world use the existing injected seams** (`IClock`, `IRandom`, `IDnsResolver`, `HttpMessageHandler`, C-43). Gate tests use fakes; real network appears only in `@loopback-http` scenarios on `127.0.0.1:0`. | Keeps the gate hermetic (G10) while still proving the real HTTP stack once. | Two test tiers per effectful builtin. | PO-2 | PAR-BI-07, PAR-BI-10 to PAR-BI-12, E2E-P9-02 |
| <a id="pd-7"></a>PD-7 | **Prefer upstream-compatible CLI spellings.** New flags use `opa`'s names. Where OpaNet already differs (`--rego-version`), add the upstream spelling as an alias (`--compatible v1\|v2`) rather than renaming. Environment variables use the prefix `OPANET_` with `opa`'s naming scheme. | Scripts written for `opa` should run with only the binary name changed. | Two spellings for one flag. | PO-4 | PAR-CLI-19, PAR-CLI-21 |
| <a id="pd-8"></a>PD-8 | **Close the conformance measurement gap before porting builtins.** The runner records only the *first* missing builtin per case, so porting one builtin can reveal another. PG-02 makes the runner list every missing builtin per case and write a JSON report. | Priority and progress need exact numbers, not a text-scan estimate. | One more artifact to maintain. | PO-1 | PAR-ENG-02 |

### 4.2 Deliverables

Priority: **P1** unblocks conformance or measurement, **P2** completes the in-scope product, **P3** is scope-gated
(starts only after PD-3 is decided for its area). Priority orders work; it never weakens completion criteria.

#### Stage PS1: Traceability and measurement (P1)

| Id | Result (plain English) | Why | Implementation | Components | Depends on | Done when |
| --- | --- | --- | --- | --- | --- | --- |
| <a id="pg-01"></a>PG-01 | The parity map exists as data and a gate test keeps it complete. | PO-9; PD-5 | Generate `upstream-features.json` and `upstream-tests.json` from the tables on this page and the matrix in [upstream-e2e-scenarios.md §1](upstream-e2e-scenarios.md#1-coverage-matrix-every-upstream-suite-mapped); add `ParityMapTests` (unmapped id, dangling scenario id, Parity without proof, Markdown/JSON disagreement). Vendor `v1/test/compilecases/testdata/v1` and `v1/test/scheduler/testdata` with `scripts/vendor-opa.ps1`. | `testdata/opa-1.23.0/parity/`, `scripts/vendor-opa.ps1`, `tests/OpaNet.Conformance` | – | PAR-TRC-01, PAR-TRC-02 pass on the gate |
| <a id="pg-02"></a>PG-02 | The conformance run writes an exact report: every case, its outcome and *all* missing builtins. | PD-8 | Extend `FacadeConformanceTarget` to collect the full set from `CaseBuiltins.Referenced`; write `TestResults/conformance-report.json` and a per-builtin summary; keep the first-missing reason for the existing log line. | `tests/OpaNet.Conformance` | – | PAR-ENG-02 passes; the report replaces the static estimate in §3.4 |
| <a id="pg-03"></a>PG-03 | Every existing `E2E-P*` scenario is findable in code by its id. | 86 of 152 ids have no literal reference in tests today, so traceability depends on titles. | Add `@E2E-Pn-nn` tags to the Reqnroll features and id comments to the unit tests that prove scenarios; add a check to `ParityMapTests` that every referenced `E2E-P*` id occurs in `tests/` or `web/designer`. | `tests/Features`, `tests/OpaNet.*.Tests` | PG-01 | PAR-TRC-02 passes |

#### Stage PS2: Deterministic builtins (P1)

| Id | Result | Why | Implementation | Components | Depends on | Done when |
| --- | --- | --- | --- | --- | --- | --- |
| <a id="pg-04"></a>PG-04 | Remaining `strings` and `encoding` builtins (25). | 43 corpus files in 13 directories call them; `yaml.unmarshal` also completes CHG-1.21-yaml12. | Port from `v1/topdown/strings.go`, `encoding.go`; YAML via the existing `YamlData` reader plus a YAML 1.2 writer; `json.marshal_with_options` reproduces Go's indentation rules. | `src/OpaNet.Runtime/Builtins/Core` | PG-02 | PAR-BI-02 passes; corpus dirs listed there move to *runs* in Appendix A |
| <a id="pg-05"></a>PG-05 | `object`/`json` manipulation, `array`, `bits`, `numbers.range_step` (15). | `json.remove` and `json.filter` alone are called by 38 corpus files. | Port from `object.go`, `json.go`, `array.go`, `bits.go`, `numbers.go`; arbitrary-precision bit shifts match Go `big.Int`. | `OpaNet.Runtime` | PG-02 | PAR-BI-03 passes |
| <a id="pg-06"></a>PG-06 | `regex` and `glob` builtins (10) plus glob, prefix and suffix rule indexing. | `glob.match` blocks 30 files; affix indexing completes TD-indexing. | RE2 → .NET translation layer with `RegexOptions.NonBacktracking` (C-13); per-query compiled-pattern cache; port `index_affix.go` tries into `OpaNet.Compiler/Indexing`. | `OpaNet.Runtime`, `OpaNet.Compiler` | PG-02 | PAR-BI-04, PAR-BI-05 pass |
| <a id="pg-07"></a>PG-07 | `semver`, `units`, `uri`, `uuid.parse`, `graph.reachable*`, `rego.parse_module` (10). | Small, independent groups; `rego.parse_module` reuses the AST JSON writer. | Port from upstream files of the same names. | `OpaNet.Runtime` | PG-02 | PAR-BI-06 passes |

#### Stage PS3: Effectful and plug-in builtins (P1)

| Id | Result | Why | Implementation | Components | Depends on | Done when |
| --- | --- | --- | --- | --- | --- | --- |
| <a id="pg-08"></a>PG-08 | `time` builtins (10), driven by the injected clock. | 31 corpus files; JWT validation needs time. | Go layout parser and formatter; IANA zones via `TimeZoneInfo` with an embedded tzdata fallback for Windows; `time.now_ns` reads `IClock` once per query. | `OpaNet.Runtime` | PG-02 | PAR-BI-07 passes |
| <a id="pg-09"></a>PG-09 | `crypto` builtins (15) in `OpaNet.Builtins.Crypto`. | Prerequisite for JWT and bundle signing. | `System.Security.Cryptography`; X.509 output shaped like Go's `x509.Certificate` JSON; PEM parsing ported. | `src/OpaNet.Builtins.Crypto` | PG-02 | PAR-BI-08 passes |
| <a id="pg-10"></a>PG-10 | `io.jwt.*` verify, decode and sign (17). | Largest corpus blocker: 124 corpus files call an `io.jwt.*` builtin. | JOSE parsing and JWK handling ported from `tokens.go`; constraint checks (`exp`, `nbf`, `iss`, `aud`, `alg`, `time`) use `IClock`. | `OpaNet.Builtins.Crypto` | PG-08, PG-09 | PAR-BI-09 passes |
| <a id="pg-11"></a>PG-11 | `net.cidr_*` and `net.lookup_ip_addr` (7) in `OpaNet.Builtins.Net`. | 43 corpus files; A10. | CIDR math on `IPNetwork`; lookup via `IDnsResolver`. | `src/OpaNet.Builtins.Net` | PG-02 | PAR-BI-10 passes |
| <a id="pg-12"></a>PG-12 | `http.send` with caching, `providers.aws.sign_req`, `rand.intn`, `uuid.rfc4122`. | A9a, A9b; designer kill switch C-61 becomes real. | `HttpMessageHandler` seam; request building, `raise_error`, `force_cache`, inter-query cache from PG-17; SigV4 signer; seeded `IRandom`. | `OpaNet.Builtins.Net`, `OpaNet.Runtime` | PG-08, PG-17 | PAR-BI-11, PAR-BI-12, PAR-BI-14, PAR-BI-15, PAR-BI-16 pass |
| <a id="pg-13"></a>PG-13 | `graphql.*` (6), `json.match_schema`, `json.verify_schema`, `opa.runtime`. | Completes the builtin list; enforces `allow_net`. | Port GraphQL parser/validator semantics (gqlparser behavior); JSON Schema draft support matching upstream's `gojsonschema`; `opa.runtime` returns OpaNet version and environment as upstream's shape. | `src/OpaNet.Builtins.GraphQL`, `src/OpaNet.Builtins.JsonSchema`, `OpaNet.Runtime` | PG-02 | PAR-BI-13 passes; PAR-BI-01 passes (full profile) |
| <a id="pg-14"></a>PG-14 | The 6 engine follow-ups (4.6-FU-1 to 4.6-FU-6) are fixed; `exclusions.json` is empty and the evaluator narrows rule candidates through the equality and `or`-operand index. Error-text parity is raised for the 169 error-text cases that do not match yet. | PO-1; 4.6-FU-6 completes TD-indexing (equality, or) | Per follow-up, as described in implementation-plan Stage 4.6; for 4.6-FU-6, rule evaluation asks `RuleIndex` for candidates and the `Index` trace event reports the narrowed count. | `OpaNet.Runtime`, `OpaNet.Compiler` | – | PAR-ENG-06 passes; PAR-ENG-01 passes; REGO-023 passes (`Index` event reports `matched 1 rule`) |

#### Stage PS4: Language and embedding completeness (P2)

| Id | Result | Why | Implementation | Components | Depends on | Done when |
| --- | --- | --- | --- | --- | --- | --- |
| <a id="pg-15"></a>PG-15 | `print()` works for embedders, the CLI and the designer. | LANG-print, SDK-rego-print | `RegoEngineBuilder.WithPrintStatements(bool)` and `WithPrintSink(IPrintSink)`; `opanet eval` prints to stderr like `opa`; designer run panel shows print output. | `OpaNet`, `OpaNet.Cli`, `OpaNet.Designer.Host` | – | PAR-LANG-01 passes |
| <a id="pg-16"></a>PG-16 | Strict mode, deprecated-builtin checks and `rego.metadata.*` live in the compiler; the 5 placeholder stages are real. | LANG-strict, LANG-metadata-builtins | Port `CheckUnusedImports`, `CheckDeprecatedBuiltins`, `CheckUnsafeBuiltins`, `RewriteRegoMetadataCalls`, `RewriteTestRulesForTracing`; `RegoEngineBuilder.WithStrict(bool)`; CLI `check --strict` delegates to the compiler. | `OpaNet.Compiler`, `OpaNet`, `OpaNet.Cli` | – | PAR-LANG-02, PAR-LANG-03, PAR-LANG-04 pass |
| <a id="pg-17"></a>PG-17 | Caches and embedding options match `v1/rego`. | SDK-rego-caches, SDK-rego-builtins, SDK-rego-eval-opts | Inter-query builtin cache and value cache (size and eviction from `caching` config shape); ND builtin cache; builtin error list; `IBuiltinRegistryBuilder.Add(decl, impl)` declares a new builtin without a capabilities file; `WithUnsafeBuiltins`. | `OpaNet.Runtime`, `OpaNet` | PG-16 | PAR-LANG-05, PAR-LANG-06, PAR-EMB-01 pass |

#### Stage PS5: CLI and tooling (P2)

| Id | Result | Why | Implementation | Components | Depends on | Done when |
| --- | --- | --- | --- | --- | --- | --- |
| <a id="pg-18"></a>PG-18 | `opanet eval` accepts every non-excluded `opa eval` flag. | CLI-eval-* | Add the flags in §3.7; pretty trace printer and lineage filters (`fails`, `debug`); profiler; instrumentation timers. | `OpaNet.Cli`, `OpaNet.Runtime` | PG-15 | PAR-CLI-01 to PAR-CLI-05 pass |
| <a id="pg-19"></a>PG-19 | `opanet test` with coverage. | CLI-test, TST-*, TOOL-cover | Build `RegoTestRunner` (designed in architecture.md) with `internal.test_case`, parallelism, timeout, filters, reporters, coverage with `index_excluded`/`early_exit` reasons, `--threshold`. | `OpaNet` (runner), `OpaNet.Cli` | PG-15, PG-16 | PAR-CLI-09, PAR-CLI-10 pass |
| <a id="pg-20"></a>PG-20 | `fmt`, `parse`, `check` flag parity, and the commands `capabilities`, `version`, `deps`, `inspect`; `--compatible` alias; `OPANET_*` environment variables. | CLI-fmt, CLI-parse, CLI-check, CLI-deps, CLI-inspect, CLI-capabilities, CLI-version, CLI-env-flags, CLI-compatible | New verbs in `Verbs.cs`; dependency analysis ported from `v1/dependencies`; inspect output shaped like `opa inspect`. | `OpaNet.Cli`, `OpaNet.Compiler` | PG-16 | PAR-CLI-06 to PAR-CLI-08, PAR-CLI-13 to PAR-CLI-16, PAR-CLI-19, PAR-CLI-21 pass |
| <a id="pg-21"></a>PG-21 | Bundle signing, verification and delta bundles; `opanet sign`; `build` signing and remaining flags; 1.21 to 1.23 bundle rules. | PLG-bundle-signing, PLG-bundle-delta, CHG-1.21.3, CHG-1.22, CHG-1.23 | JWS over the file list as upstream (`v1/bundle/sign.go`, `verify.go`); `patch.json` applied as JSON Patch; unknown files rejected or warned as upstream; `.manifest`-directory root. | `OpaNet.Bundles`, `OpaNet.Cli` | PG-09, PG-10 | PAR-BND-01 to PAR-BND-07 pass |
| <a id="pg-22"></a>PG-22 | `opanet bench`, `test --bench`, `test --watch`, `opanet exec` (local, no plugins). | CLI-bench, CLI-test-bench, CLI-exec | Bench loop with metrics and allocation counts from `GC.GetAllocatedBytesForCurrentThread`; file watcher; exec reads input files and evaluates one decision each. | `OpaNet.Cli` | PG-19 | PAR-CLI-11, PAR-CLI-12, PAR-CLI-18 pass |
| <a id="pg-23"></a>PG-23 | Find-definition and package move, in the language server and as `opanet oracle` / `opanet refactor`. | CLI-oracle, CLI-refactor, LSP follow-ons | Port `v1/ast/oracle` and `v1/refactor`; expose as LSP `definition` and `rename` as well. | `OpaNet.LanguageServer`, `OpaNet.Cli` | PG-20 | PAR-CLI-20 passes |

#### Stage PS6: Scope-gated areas (P3)

Each item starts only after PD-3 is decided for its area. The deliverable descriptions are short on purpose: a lifted
area needs its own design document before implementation.

| Id | Result | Implementation sketch | Components | Depends on | Done when |
| --- | --- | --- | --- | --- | --- |
| <a id="pg-24"></a>PG-24 | Partial evaluation; `eval -p/-u`, `build -O/-e`. | Port the save set, inlining and copy propagation from `v1/topdown/save.go`, `copypropagation`. | `OpaNet.Runtime`, `OpaNet.Cli` | PG-14 | PAR-LANG-08, PAR-CLI-22, PAR-CLI-23 pass |
| <a id="pg-25"></a>PG-25 | `opanet run --server` with the REST API (data, policies, query, health, config, status), writable store, watch mode. | New `src/OpaNet.Server` on ASP.NET Core minimal APIs; reuses the facade. | `OpaNet.Server` (new) | PG-17 | PAR-SRV-01 to PAR-SRV-14, PAR-EMB-02 pass |
| <a id="pg-26"></a>PG-26 | TLS, mTLS, token authn, `system.authz`, unix sockets, h2c, diagnostic listener, shutdown periods, gzip. | Kestrel configuration and middleware. | `OpaNet.Server` | PG-25 | PAR-NET-01 to PAR-NET-08, PAR-SRV-08 pass |
| <a id="pg-27"></a>PG-27 | Prometheus metrics, OpenTelemetry tracing, OTLP metrics export. | OpenTelemetry .NET SDK in the server only (engine stays on `ActivitySource`/`Meter`, C-26). | `OpaNet.Server` | PG-25 | PAR-OBS-01 to PAR-OBS-05, PAR-OBS-11 pass |
| <a id="pg-28"></a>PG-28 | Decision logs (console, remote, file), masking and drop policies, status reports. | Plugin manager port; decision-log event shape identical to upstream. | `OpaNet.Server` | PG-25 | PAR-OBS-06 to PAR-OBS-10 pass |
| <a id="pg-29"></a>PG-29 | Control plane: bundle downloads (polling, long polling, ETag, OCI), persistence, discovery, REST credentials, config file. | Port `v1/download`, `v1/plugins/bundle`, `discovery`, `rest`. | `OpaNet.Server` | PG-21, PG-25 | PAR-CP-01 to PAR-CP-09 pass |
| <a id="pg-30"></a>PG-30 | Compile API and data filters (UCAST, SQL dialects, Lucene). | Port `internal/compile`, `internal/ucast`. | `OpaNet.Server` | PG-24, PG-25 | PAR-CMP-01 to PAR-CMP-03 pass |
| <a id="pg-31"></a>PG-31 | Disk store with partitions. | A .NET embedded key-value store behind the store interface. | `OpaNet.Runtime` | PG-25 | PAR-STO-01 passes |
| <a id="pg-32"></a>PG-32 | Wasm and IR/plan targets. **Recommended: stay excluded** (PD-4). | Planner port and a Wasm runtime host. | – | PG-24 | PAR-CMP-04, PAR-CMP-05 pass |

#### Stage PS7: Catalog-derived acceptance (P1 for PG-33/PG-34, P2 otherwise; PG-41, PG-42 P3)

Added after mapping the imported [OPA test catalog](../test-scenarios/coverage-map.md). PG-33 and PG-34 are test-only
and can start immediately; they prove behavior that already exists, so they are P1 even though they add no feature.

| Id | Result | Why | Implementation | Components | Depends on | Done when |
| --- | --- | --- | --- | --- | --- | --- |
| <a id="pg-33"></a>PG-33 | Gate scenarios for behavior OpaNet already implements but no scenario proves. | Coverage gaps found by the catalog: `trace()` notes, absent/null input, `CancellationToken` cancellation, `InMemoryStore` write transactions and abort, tar path traversal, Host/Origin guard, cancel on client disconnect, engine swap, default deny, cancellation storms. | Reqnroll scenarios and unit assertions only; no product change unless a scenario fails. | `tests/Features`, `tests/OpaNet.*.Tests` | PG-03 | Every catalog scenario citing PG-33 is Accepted |
| <a id="pg-34"></a>PG-34 | Goldens for upstream behavior no corpus case asserts. | The corpus has no `rego_*` compile-error cases, so compile-error parity is barely proven. | New differential policies; `opa parse`, `opa check`, `opa build` error goldens via `scripts/regen-goldens.ps1`. | `testdata/opa-1.23.0/goldens`, `scripts` | PG-01 | PAR-LANG-12, PAR-LANG-13 and the other PG-34 scenarios are Accepted |
| <a id="pg-35"></a>PG-35 | Seeded fuzz and boundary-input harness. | Parser, compiler, JSON/YAML readers, bundle reader and host API must fail safely on hostile input. | `tests/OpaNet.Fuzz`: committed seeds and regression inputs, fixed gate budgets; ci-only `fuzz-extended` job at 100x budget. | `tests/OpaNet.Fuzz` (new), `build.yml` | – | PAR-FUZZ scenarios Accepted |
| <a id="pg-36"></a>PG-36 | Integration fixtures run through the engine. | Show Kubernetes-admission and application-authorization policies work on OpaNet without a server. | Fixture policies and inputs under `testdata/integration/`; scenarios use only registered builtins or wait for the deferred builtin they need. | `testdata/integration`, `tests/` | PG-04 to PG-12 for some fixtures | PAR-INT scenarios Accepted |
| <a id="pg-37"></a>PG-37 | Engine and designer-host observability and health contract. | Runbook error-rate SLI cannot exclude kill-switch responses today; health and telemetry names are untested in places. | Add span tag `opanet.error.code` (design choice to confirm); assert metric, span and health shapes. | `OpaNet`, `OpaNet.Designer.Host` | – | PAR-OBS and PAR-DES scenarios citing PG-37 Accepted |
| <a id="pg-38"></a>PG-38 | Designer-host lifecycle hardening. | `DesignerOptions` are not validated; no graceful-shutdown contract. | Options validation at startup and reload; documented shutdown sequence. | `OpaNet.Designer.Host` | – | PG-38 scenarios Accepted |
| <a id="pg-39"></a>PG-39 | Benchmark, scalability and soak runs (informational). | Catalog performance and scalability items; NG-8 forbids gating on them. | Extend `tests/OpaNet.Benchmarks` with concurrency, data-size, core/heap sweeps and soak modes; results uploaded as artifacts, no thresholds. | `tests/OpaNet.Benchmarks` | – | PAR-PERF scenarios produce their reports |
| <a id="pg-40"></a>PG-40 | Release engineering checks. | Catalog deployment and compatibility items. | CI job for tool install/update/downgrade/uninstall; public API baseline snapshots for every packable library; linux-arm64 and macOS legs; dependency vulnerability scan. | `build.yml`, `tests/` | – | PG-40 scenarios Accepted |
| <a id="pg-41"></a>PG-41 | *(scope-gated)* `OpaNet.Server` deployment packaging: container image, Kubernetes manifests, Windows service. | Only meaningful once PG-25 exists. | – | – | PG-25 | PG-41 scenarios Accepted |
| <a id="pg-42"></a>PG-42 | *(scope-gated)* `opanet run` interactive REPL. | CLI-repl is part of `opa run`. | Port `v1/repl` commands. | `OpaNet.Cli` | PG-25 decision | PG-42 scenario Accepted |

### 4.3 Stages, order and dependencies

```
PS1 traceability ──► PS2 deterministic builtins ──┐
       │                                          ├──► PS4 language/embedding ──► PS5 CLI/tooling
       └──────────► PS3 effectful builtins ───────┘                                   │
                         (PG-08 ► PG-10; PG-09 ► PG-10, PG-21; PG-17 ► PG-12)          ▼
                                                                   PS6 scope-gated (after PD-3 per area)
```

- **Implementation dependencies** are the arrows above and the "Depends on" columns. PS2 and PS3 can run in
  parallel after PS1; inside PS3, time and crypto come before JWT, and the inter-query cache (PG-17, in PS4) comes
  before `http.send` caching. That makes PG-17 the one PS4 item to start early.
- **Runtime prerequisites** are not implementation dependencies: `http.send` needs network only in `@loopback-http`
  scenarios; signing needs keys generated at test time.
- **Enablement.** Each builtin becomes callable the moment it is registered, because the supported profile is
  computed (C-12). No feature flag is needed. CLI flags ship enabled. Scope-gated areas need PD-3 first.

Stage checklists (each at most 20 steps):

| Stage | Entry | Steps | Exit evidence |
| --- | --- | --- | --- |
| **PS1** (P1) | – | 1. Vendor `compilecases` and `scheduler` testdata. 2. Write `upstream-features.json` from §3. 3. Write `upstream-tests.json` from the scenario page §1. 4. Add `ParityMapTests` (unmapped id). 5. Add dangling-scenario check. 6. Add Parity-needs-proof check. 7. Add Markdown/JSON agreement check. 8. Collect all missing builtins per case (PG-02). 9. Write `conformance-report.json`. 10. Add per-builtin summary. 11. Tag existing features with `@E2E-*` ids. 12. Add id comments in unit-test proofs. 13. Add id-presence check. 14. Replace the §3.4 estimate with report numbers. | PAR-TRC-01, PAR-TRC-02, PAR-ENG-02 pass; report attached to the CI run |
| **PS2** (P1) | PS1 | 1. RE2 translation layer. 2. `regex.*`. 3. `glob.*`. 4. Affix tries in the rule index. 5. Strings remainder. 6. base64url, hex. 7. urlquery. 8. YAML builtins. 9. JSON encoding builtins. 10. `json.filter`/`remove`/`patch`/`pointer_escape`. 11. `object.subset`, `union_n`. 12. array, bits, `numbers.range_step`. 13. semver, units. 14. uri, `uuid.parse`. 15. graph. 16. `rego.parse_module`. 17. Differential goldens for new groups. 18. Update Appendix A from the report. | PAR-BI-02 to PAR-BI-06 pass |
| **PS3** (P1) | PS1 | 1. Go time layouts. 2. `time.*` with `IClock`. 3. Hashes and HMAC. 4. X.509 parsing. 5. Private key parsing. 6. JWS verify (HS, RS, PS, ES, EdDSA). 7. `io.jwt.decode`, `decode_verify`. 8. `encode_sign`, `encode_sign_raw`. 9. CIDR math. 10. `net.lookup_ip_addr`. 11. `http.send` request and errors (needs PG-17). 12. `http.send` caching. 13. SigV4 provider. 14. `rand.intn`, `uuid.rfc4122` with ND cache. 15. GraphQL. 16. JSON Schema. 17. `opa.runtime`. 18. Engine follow-ups 4.6-FU-1 to 6. 19. Designer kill switch test. 20. Full-profile check. | PAR-BI-01, PAR-BI-07 to PAR-BI-16, PAR-ENG-01, PAR-ENG-06 pass |
| **PS4** (P2) | PS1 (PG-17 may start during PS3) | 1. Print switch in builder. 2. Print sink in CLI and designer. 3. `CheckUnusedImports`. 4. `CheckDeprecatedBuiltins`. 5. `CheckUnsafeBuiltins`. 6. `RewriteRegoMetadataCalls` and `rego.metadata.*`. 7. `RewriteTestRulesForTracing`. 8. `WithStrict`. 9. Inter-query builtin cache. 10. Inter-query value cache. 11. ND builtin cache. 12. Builtin error list. 13. Declared custom builtins. 14. Option matrix test. | PAR-LANG-01 to PAR-LANG-07, PAR-EMB-01 pass |
| **PS5a** (P2) eval, test | PS4 | 1. eval input flags. 2. eval formats. 3. Pretty trace and lineage filters. 4. Metrics and instrument. 5. Profiler. 6. Builtin error flags and timeout. 7. `RegoTestRunner`. 8. `internal.test_case`. 9. Test reporters. 10. Coverage. 11. Threshold. 12. CLI goldens for all of the above. | PAR-CLI-01 to PAR-CLI-05, PAR-CLI-09, PAR-CLI-10 pass |
| **PS5b** (P2) other commands, bundles | PS4; PG-09/10 for signing | 1. fmt flags. 2. parse flags. 3. check flags. 4. `capabilities`. 5. `version`. 6. `deps`. 7. `inspect`. 8. `--compatible` alias. 9. `OPANET_*` env vars. 10. `sign`. 11. Verification. 12. Delta bundles. 13. Bundle-rule changes. 14. build flags. 15. `bench`, `test --bench`. 16. `test --watch`. 17. `exec`. 18. oracle and refactor. 19. Packed-tool smoke (PAR-CLI-17). | PAR-CLI-06 to PAR-CLI-21, PAR-BND-01 to PAR-BND-07 pass |
| **PS6** (P3) | PD-3 decided per area | One design document and stage plan per lifted area; not detailed here. | The area's scenarios pass |
| **PS7** (P1/P2) | PS1 (PG-33 needs PG-03) | 1. Tag and implement PG-33 engine scenarios. 2. PG-33 store and cancellation scenarios. 3. PG-33 bundle and host security scenarios. 4. Compile-error goldens (PG-34). 5. Differential policies (PG-34). 6. Fuzz project and seeds. 7. Fuzz gate budgets and `fuzz-extended` job. 8. Integration fixtures. 9. Integration scenarios. 10. `opanet.error.code` span tag. 11. Telemetry and health assertions. 12. Options validation. 13. Shutdown contract. 14. Benchmark sweeps and soak modes. 15. Package lifecycle job. 16. API baseline. 17. Extra CI legs. 18. Dependency scanning. | PG-33 to PG-40 scenarios Accepted (PERF: reports produced) |

---

## 5. How we prove completion (C)

- **Where the proof is.** Every deliverable's acceptance scenarios are in
  [upstream-e2e-scenarios.md](upstream-e2e-scenarios.md) (derived from upstream's own test suites) and
  [catalog-scenarios.md](../test-scenarios/catalog-scenarios.md) (derived from the imported OPA test catalog, mapped in
  [coverage-map.md](../test-scenarios/coverage-map.md)), all in Given / When / Then / Cleanup form with environment
  tier and gating. Unit and local integration assertions that a scenario relies on are named inside that scenario.
- **Which scenarios count.** Only scenarios whose result is *Cover* in the
  [coverage vote](upstream-e2e-scenarios.md#3-coverage-vote) are acceptance criteria for a deliverable. A deliverable
  whose scenarios are all Deferred or Out is itself deferred until a later vote; the vote never weakens the criteria of
  a scenario that is kept.
- **Separate statuses.** A row on this page moves to **Parity** only when its scenario has *passed* on the gate (or, for
  `@ci-only` scenarios, in the named CI job) for a recorded commit. Design, implementation, test authoring, local pass
  and CI acceptance are tracked separately in the scenario page's status column. A missing, skipped or failing required
  scenario keeps the row open.
- **Evidence record.** For each stage exit, record: commit SHA and `nbgv` version, gate run URL, conformance report
  (`pass/excluded/unsupported`), the scenarios run, and any cleanup that failed.
- **Scope of the guarantee.** Passing scenarios prove the stated contracts for the tested build, inputs and platforms
  (`ubuntu-latest`, `windows-latest`), against upstream 1.23.0 behavior captured in goldens and the vendored corpus.
  They do not prove behavior that no corpus case, golden or scenario exercises.
- **Current evidence (historical).** As of the close-out run on 2026-12-05: 1,400 pass, 0 fail, 5 excluded, 1,133
  unsupported of 2,538 cases. No new test was run for this document.

## 6. Keeping this page true

1. When OpaNet changes a row's state, update the row and its JSON entry (PG-01) in the same pull request.
   `ParityMapTests` fails if they disagree.
2. When upstream is re-synced (PD-1), re-run the upstream inventory (CLI flag definitions in `cmd/*.go`, routes in
   `v1/server/server.go`, `builtin_metadata.json`, `v1/test/e2e/*`, `cmd/*_test.go`, `CHANGELOG.md`), add new ids as
   **Gap** or **Excluded** rows, and regenerate goldens.
3. The upstream inventory used for this revision was taken from a read-only checkout of the pinned commit; nothing
   from upstream was built or executed.
