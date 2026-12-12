# Scenarios added from the OPA test catalog

These scenarios close the gaps found when the imported [OPA test catalog](upstream/README.md) was mapped onto OpaNet
([coverage-map.md](coverage-map.md)). They extend the upstream-derived scenarios in
[upstream-e2e-scenarios.md](../parity/upstream-e2e-scenarios.md) and use the same shape, tiers, tags and statuses
(defined in its [section 0](../parity/upstream-e2e-scenarios.md#0-how-to-read-this-page)). Ids continue each track's
numbering from that page, so every `PAR-*` id is unique across both pages.

| | |
| --- | --- |
| Document status | **Design.** 222 scenarios, all Authored (144) or Scope-gated (78). Nothing was implemented or run. |
| Coverage decision | Each scenario's verdict (Cover, Defer, Merge, Out) is voted in [upstream-e2e-scenarios.md §3](../parity/upstream-e2e-scenarios.md#3-coverage-vote). Only *Cover* scenarios are acceptance criteria. |
| Grouping | By catalog category, in catalog order. Each scenario's `Catalog:` line lists the catalog ids it covers. |
| Deliverables | `PG-*` ids are defined in [feature-parity.md §4.2](../parity/feature-parity.md#42-deliverables); PG-33 to PG-42 were added for this catalog. |
| Outcome tags | `@PO-1` to `@PO-9` as in feature-parity.md; `@PO-10` is OpaNet's own operational quality (designer host, security, reliability, performance information). |

New tracks used here: `TST` (policy test runner), `SEC` (security), `REL` (reliability and fault handling), `CON`
(concurrency), `PERF` (performance and scalability, informational only), `COMPAT` (compatibility), `FUZZ` (fuzz and
regression), `DES` (designer host), `INT` (integration fixtures), `DEP` (packaging and deployment), `EXT`
(extensibility).

## TS-01 Rego language

#### PAR-LANG-09 Precedence, non-string object keys and comprehension scoping match `opa eval`  `@PO-3 @golden @gate`
Catalog: REGO-012, REGO-028, REGO-038 · Upstream: `v1/ast/parser.go` (binary operator precedence), `v1/ast/compile.go` (`rewriteLocalVars`), `opa eval --format json` object serialisation · Deliverable: PG-34 · Status: Authored
- **Given** three new differential policies registered in `testdata/opa-1.23.0/differential/manifest.json`, with `opa eval --format json` goldens regenerated off-gate by `scripts/regen-goldens.ps1 -Kind eval` (opa exactly 1.23.0): `lang_precedence.rego` (`package diff.prec`, rules `a := 2 + 3 * 4`, `b := (2 + 3) * 4`, `c := 10 - 4 - 3`, `d := 7 % 3 * 2`, `e := 2 * 3 > 5`), `lang_objkeys.rego` (`package diff.objkeys`, `o := {x: x * 2 | some x in [1, 2]}`), `lang_scope.rego` (`package diff.scope`, `x := 1`, `ys := [x | some x in [2, 3]]`, `zs := [y | some y in [1]; y == x]`)
- **When** the differential test (E2E-P4-18 harness) evaluates `data.diff.prec`, `data.diff.objkeys` and `data.diff.scope` through the facade and serialises each result in the `opa eval --format json` shape
- **Then** `data.diff.prec` is `{"a": 14, "b": 20, "c": 3, "d": 2, "e": true}` (multiplicative binds tighter than additive; same-level operators associate left)
- **And** `data.diff.objkeys.o` is written as `{"1": 2, "2": 4}`: number keys become JSON string keys, as `opa eval` prints them
- **And** `data.diff.scope` is `{"x": 1, "ys": [2, 3], "zs": [1]}`: the comprehension-local `x` hides the rule `x` only inside the comprehension, and the closure in `zs` reads the rule value `1`
- **And** each serialised output equals its golden byte for byte, and `StaleGoldenTests` (E2E-P1-06) fails if a policy changes without regeneration
- **Cleanup** none (embedded resources only)

## TS-02 Parser

#### PAR-LANG-10 Empty files, syntax errors and malformed metadata are reported exactly as `opa parse` reports them  `@PO-3 @golden @gate`
Catalog: PAR-003, PAR-011, PAR-012 · Upstream: `v1/ast/parser.go`, `v1/ast/annotations.go` (METADATA parsing), `cmd/parse_test.go` · Deliverable: PG-34; PG-20 (`parse` error output) · Status: Authored
- **Given** parse-error fixtures under `testdata/opa-1.23.0/cli/parse-errors/` with goldens of `opa parse --format json <file>` (stdout, stderr, exit code) regenerated off-gate by `scripts/regen-goldens.ps1 -Kind cli`: (a) a 0-byte file, (b) a file with only `# comment` lines, (c) `package p` alone, (d) the existing `broken.rego` (`allow if {` / `input.x ==` / `}`), (e) an unterminated string `x := "abc`, (f) a `# METADATA` block whose YAML is invalid (`title: [unclosed`), (g) a `# METADATA` block with `scope: nowhere`, (h) a `# METADATA` block with `scope: rule` placed directly above the `package` line
- **When** each file is parsed by `OpaNet.Syntax` at V1 and at V2, by `opanet parse --format json <file>`, and opened in the language server (`textDocument/didOpen`)
- **Then** (a) and (b) fail with `rego_parse_error` whose message equals the golden (upstream reports an empty module), and (c) parses to a module with a package and zero rules whose AST JSON equals the golden
- **And** for (d) to (h) every error's code, message, row and column equal the golden, and `opanet parse` exits 1 with the same stderr text
- **And** the LSP `publishDiagnostics` for each file reports the same row and the UTF-16 character mapped from the golden's code-point column (E2E-P2-09 conversion)
- **And** printing each tree still reproduces the file byte for byte (lossless, as E2E-P2-02)
- **Cleanup** none (fixtures are embedded)

#### PAR-LANG-11 Rego v1 grammar rules: bare keywords and v0-style rule bodies are rejected at both baselines  `@PO-3 @golden @gate`
Catalog: PAR-009, PAR-014 · Upstream: `v1/ast/parser.go` (v1 keyword set, `if`/`contains` requirement), `v1/ast/compile.go` (rego.v1 checks) · Deliverable: PG-34 · Status: Authored
- **Given** modules, each in `package p`, with goldens from `opa parse --format json` 1.23.0: (a) `every := 1`, (b) `in := 1`, (c) `p { true }` (v0 body without `if`), (d) `deny[msg] { msg := "x" }` (v0 partial set without `contains`), (e) `q[k] = v { k := "a"; v := 1 }` (v0 partial object without `if`), (f) `p contains x if { some x in [1] }` (valid v1)
- **When** each is parsed and compiled at V1 and at V2 through `RegoEngineBuilder.WithRegoVersion(...)` and `opanet parse --format json`
- **Then** (a) to (e) fail at both baselines with the code, message, row and column of the golden (OPA 1.x rejects bare keywords as rule names and requires `if` / `contains`), and `opanet parse` exits 1
- **And** (f) parses at both baselines and its AST JSON equals the golden
- **And** none of (a) to (e) is accepted under any OpaNet setting, because there is no v0 mode (C-2)
- **Cleanup** none

#### PAR-PERF-01 Very large modules parse, lower and round-trip correctly; parse time is measured only  `@PO-3 @in-process @gate`
Catalog: PAR-015 · Upstream: `v1/ast` parser benchmarks (`BenchmarkParseModule*`) · Deliverable: PG-35`tests/OpaNet.Fuzz`, committed seeds and regression inputs, gate budgets, ci-only extended job) · Status: Authored
- **Given** three modules generated in memory from the committed seed `1`: (a) 20,000 rules `r_<n> if input.x == <n>` (about 0.7 MB), (b) one rule whose value is a 1 MiB string literal, (c) one rule whose value is an array literal of 100,000 numbers
- **When** each is parsed at V2, lowered, compiled with `RegoEngineBuilder.Build()`, and `data.p.r_19999` is evaluated with input `{"x": 19999}` for (a)
- **Then** each produces zero diagnostics; (a) lowers to exactly 20,000 rules, (b) keeps the string length 1,048,576 code points, (c) keeps 100,000 elements
- **And** printing each tree reproduces the generated text byte for byte, and (a)'s query returns `true`
- **And** a `ParseLargeModule` BenchmarkDotNet benchmark exists in `tests/OpaNet.Benchmarks` with a same-named smoke test in `BenchmarkSmokeTests` that returns 20,000 rules; no timing threshold is asserted (NG-8)
- **Cleanup** none (inputs are generated in memory)

## TS-03 Compiler

#### PAR-LANG-12 Dependency cycles through functions, packages, imports and general ref heads are rejected as upstream  `@PO-3 @golden @gate`
Catalog: CMP-004 · Upstream: `v1/ast/compile.go` (`checkRecursion`, rule dependency graph), CHG-1.21 general ref heads; LANG-recursion-check (Unverified) · Deliverable: PG-34 · Status: Authored
- **Given** module sets in `testdata/opa-1.23.0/cli/compile-errors/` with `opa check --format json` goldens regenerated off-gate: (a) functions `f(x) := g(x)` and `g(x) := f(x)`; (b) `package a` with `p if data.b.q` in `a.rego` and `package b` with `q if data.a.p` in `b.rego`; (c) the same cycle written through `import data.b as other` and `p if other.q`; (d) a self-reference through a comprehension, `p := [x | some x in p]`; (e) a general ref head `a.b[x] := 1 if data.p.a.c[x]` plus `a.c[x] := 1 if data.p.a.b[x]`; (f) a control set with no cycle, `p if data.b.q` and `q := true`
- **When** each set is compiled with `RegoEngineBuilder.AddModule(...).Build()` and checked with `opanet check --format json <dir>`
- **Then** (a) to (e) throw `RegoCompileException` whose errors all have code `rego_recursion_error`, and the error list (messages naming the cycle, files, rows and columns) equals the golden
- **And** each cycle is reported as many times as the golden reports it, no more (no duplicate per module), and `opanet check` exits 1
- **And** (f) builds and `data.a.p` evaluates to `true`
- **Cleanup** none (fixtures are embedded)

#### PAR-LANG-13 Conflicting rule definitions are rejected at compile time  `@PO-3 @golden @gate`
Catalog: CMP-005 · Upstream: `v1/ast/compile.go` (`checkRuleConflicts`) · Deliverable: PG-34 · Status: Authored
- **Given** modules in `package x`, each with an `opa check --format json` golden: (a) `p := 1` and `p contains 1`; (b) `default p := 1` and `default p := 2`; (c) `f(a) := a` and `f(a, b) := a`; (d) `p := 1` in `one.rego` and `p[k] := 1 if k := "a"` in `two.rego`; (e) a function `f(a) := a` and a rule `f := 1`; (f) a control `p := 1 if input.a` and `p := 2 if input.b`
- **When** each set is compiled through the facade and checked with `opanet check --format json`
- **Then** (a) to (e) throw `RegoCompileException` whose codes, messages, rows and columns equal the golden (upstream reports conflicting rules and multiple default rules with their locations), and `opanet check` exits 1
- **And** (f) compiles, and evaluating `data.x.p` with input `{"a": true, "b": true}` throws `RegoEvalException` with `eval_conflict_error`, so the conflict is detected at evaluation time as E2E-P4-10 already asserts
- **Cleanup** none

#### PAR-LANG-14 Builtin and function arguments are type- and arity-checked at compile time  `@PO-3 @golden @gate`
Catalog: CMP-006 · Upstream: `v1/ast/check.go` (argument checks, `too many arguments`, `too few arguments`, `invalid argument(s)`) · Deliverable: PG-34 · Status: Authored
- **Given** modules in `package x`, each with an `opa check --format json` golden: (a) `p := count(1)`; (b) `p := upper()`; (c) `p := concat(",", [1, 2])`; (d) `f(a) := a` and `p := f(1, 2, 3)`; (e) `p := count([1], [2], [3])`; (f) the control `p := count([1, 2])`
- **When** each is compiled through `RegoEngineBuilder.Build()` and through `CompilerPipeline.StopAfter("CheckTypes")` (the language-server path), and checked with `opanet check --format json`
- **Then** (a) to (e) fail with `rego_type_error`; the message (including upstream's `have:` and `want:` lines for (a) and (c)), row and column equal the golden
- **And** the `StopAfter("CheckTypes")` diagnostics are the same errors, so the editor shows what the CLI shows
- **And** (f) compiles and evaluates to `2`
- **Cleanup** none

#### PAR-LANG-15 Package paths that collide with rules are rejected  `@PO-3 @golden @gate`
Catalog: CMP-011 · Upstream: `v1/ast/compile.go` (`checkRuleConflicts` package/rule path checks) · Deliverable: PG-34 · Status: Authored
- **Given** module sets with `opa check --format json` goldens: (a) `a.rego` = `package a` with `b := 1`, and `ab.rego` = `package a.b` with `c := 2`; (b) `a.rego` = `package a` with ref-head rule `b.c := 1`, and `abc.rego` = `package a.b.c` with `d := 1`; (c) the control `package a` with `b := 1` and `package a.x` with `c := 2`
- **When** each set is compiled through the facade and with `opanet check --format json <dir>`
- **Then** (a) and (b) fail with the code, message, file, row and column of the golden (upstream reports that the package conflicts with the rule), and no `PreparedQuery` can be created
- **And** (c) compiles and `data.a` evaluates to `{"b": 1, "x": {"c": 2}}`
- **Cleanup** none

#### PAR-LANG-16 Comprehension indexes are built for the same comprehensions and keys as upstream  `@PO-3 @in-process @gate`
Catalog: CMP-015 · Upstream: `v1/ast/compile.go` (`buildComprehensionIndices`, `getComprehensionIndex`, the `walk` denylist) · Deliverable: PG-34 · Status: Authored
- **Given** three rules in `package ci`: (a) `p contains [k, ys] if { some k in input.keys; ys := [x | some x in data.items; x.k == k] }`; (b) the same body with `ys := [x | some x in data.items]` (no closure over `k`); (c) the same as (a) with `walk(data.items, [_, x])` as the generator
- **When** the module is compiled with `CompilerPipeline` and `CompilerPipeline.ComprehensionIndices` is read; then `data.ci.p` is evaluated with input `{"keys": ["a", "b", "a"]}` and 1,000 items in `data.items`
- **Then** exactly one `ComprehensionIndex` exists, for the comprehension of (a), with `Keys` naming the rewritten local of `k`; (b) and (c) have none, as upstream (no candidate key; `walk` is denylisted)
- **And** the result of (a) equals the result of an equivalent rule whose comprehension is moved into a function `items_for(k)`, which is never indexed
- **Cleanup** none

#### PAR-CMP-06 Optimised builds prune dead code exactly as `opa build -O`  `@PO-7 @local-fs @gate @scope-gated`
Catalog: CMP-019 · Upstream: `cmd/build_test.go` (optimize, `--prune-unused`), `v1/compile` optimizer · Deliverable: PG-24 · Status: Scope-gated
- **Given** a policy in `TempDirFixture` with entrypoint annotation on `x/allow`, a rule `unused` that nothing references, a helper reachable only from `unused`, and a constant rule `limit := 10` used by `allow`; goldens from `opa build -O 1 -e x/allow`, `-O 2 -e x/allow` and `--prune-unused`
- **When** `opanet build` runs with each flag set and the produced bundles are unpacked
- **Then** the optimised module files (paths and text, including the `optimized/` prefix) and the manifest equal the goldens: `unused` and its helper are gone, and `limit` is folded into `allow`
- **And** `opanet eval -b <bundle> -i <input> data.x.allow` gives the same decision as the unoptimised bundle for the four fixture inputs (the PAR-CLI-23 check)
- **Cleanup** `TempDirFixture` deletes the directory; on failure the bundles are kept as test artifacts

#### PAR-LANG-17 Indexing and early exit never change evaluation results  `@PO-3 @in-process @gate`
Catalog: CMP-024 · Upstream: `opa eval --disable-indexing`, `--disable-early-exit` (CLI-eval-optim toggles that fold into PG-18); `v1/rego` `DisableInlining`-style options · Deliverable: PG-17 (evaluation toggles in `EvalOptions`), PG-18 (CLI flags) · Status: Authored
- **Given** the runnable corpus directories `indexing`, `disjunction`, `comprehensions`, `logic_operators`, `virtualdocs`, `elsekeyword` and `completedoc`, plus the differential set, and `EvalOptions` toggles that disable rule indexing, comprehension indexing and early exit
- **When** every case is evaluated twice through the facade: once with defaults and once with all three disabled
- **Then** both runs give the same outcome for every case: equal result sets (compared as the conformance runner compares them, honouring `sort_bindings`) or the same error code
- **And** in the default run the trace's `Index` events report fewer candidate rules than the rule count for at least the `indexing` directory, so the comparison is not vacuous
- **And** `opanet eval --disable-indexing --disable-early-exit` prints the same JSON as `opanet eval` for `authz.rego`
- **Cleanup** none

## TS-04 Built-in functions

#### PAR-BI-17 `http.send` returns the endpoint's status, body and headers  `@PO-2 @loopback-http @gate`
Catalog: BLT-030 · Upstream: `v1/topdown/http.go` response object (`status`, `status_code`, `body`, `raw_body`, `headers`) · Deliverable: PG-12 · Status: Authored
- **Given** `AddNetBuiltins()` with the default `HttpMessageHandler`, and `LoopbackHttpFixture` on `127.0.0.1:0` serving `GET /items` → 200, `Content-Type: application/json`, body `{"items":[1,2]}`, and `GET /missing` → 404, `Content-Type: text/plain`, body `nope`
- **When** a prepared query `r := http.send({"method": "get", "url": "<fixture>/items"})` is evaluated, then the same query for `<fixture>/missing`
- **Then** for `/items`: `r.status_code = 200`, `r.status = "200 OK"`, `r.body = {"items": [1, 2]}`, `r.raw_body = "{\"items\":[1,2]}"`, and `r.headers["content-type"] = ["application/json"]`
- **And** for `/missing`: the evaluation does not fail, `r.status_code = 404` and `r.raw_body = "nope"` (a non-2xx status is a value, not an error, as upstream)
- **And** the fixture recorded exactly 2 requests, each with method `GET` and a `User-Agent` header of the form `OpaNet/<version>`
- **Cleanup** the fixture disposes the server

#### PAR-BI-18 `rand.intn` keeps its range contract  `@PO-2 @in-process @gate`
Catalog: BLT-037 · Upstream: `v1/topdown/rand.go` (`rand.intn`, nondeterministic) · Deliverable: PG-12 · Status: Authored
- **Given** the full profile with `rand.intn` registered and `EvalOptions.Seed = 7` (seeded `IRandom`, C-43)
- **When** the query `xs := [rand.intn(sprintf("key-%d", [i]), 10) | some i in numbers.range(1, 1000)]` is evaluated, then `rand.intn("k", 0)` and `rand.intn("k", -10)`
- **Then** `xs` has 1,000 elements, every element is an integer with `0 <= x < 10`, and each of the values 0 to 9 occurs at least once
- **And** `rand.intn("k", 0) = 0`, and `rand.intn("k", -10)` is an integer in `[0, 10)` (upstream uses the absolute value of `n`)
- **And** within one evaluation `rand.intn("k", 10) == rand.intn("k", 10)` is `true`, and re-running with the same seed gives an identical `xs`
- **Cleanup** none
- **Relies on** corpus `rand` passing (PAR-ENG-01) and PAR-BI-14 (seeding and ND cache)

#### PAR-BI-19 `trace()` notes appear only when tracing is on  `@PO-2 @in-process @gate`
Catalog: BLT-039 · Upstream: `v1/topdown/trace.go` (`trace` builtin, `--explain notes`) · Deliverable: PG-33 · Status: Authored
- **Given** a default `RegoEngineBuilder` with module `package x` / `p if { trace("marker"); true }`
- **When** `data.x.p` is evaluated three times with `EvalOptions.Trace` = `Notes`, `Full` and `Off`
- **Then** every evaluation returns `true` (`trace` always succeeds)
- **And** with `Notes`, `ResultSet.Trace` holds exactly one event, with `Op = Note` and `Message = "marker"`
- **And** with `Full`, the trace contains that same `Note` event between the rule's `Enter` and `Exit` events
- **And** with `Off`, `ResultSet.Trace` is `null`
- **Cleanup** none
- **Relies on** `SkeletonBuiltinsTests` trace test and `LogicalOperatorsAndTraceTests.NotesLevel_RecordsOnlyNotes_WithTheirQuery`, tagged with this scenario's id

#### PAR-BI-20 A failing builtin is undefined by default and an error in strict mode  `@PO-2 @in-process @gate`
Catalog: BLT-041 · Upstream: `v1/topdown` builtin error handling, `StrictBuiltinErrors`; corpus `casts/test-casts-0827` · Deliverable: PG-33 · Status: Authored
- **Given** a default `RegoEngineBuilder` and the query `x := to_number("invalid")`
- **When** it is evaluated with default `EvalOptions`, then with `EvalOptions.StrictBuiltinErrors = true`
- **Then** with defaults no exception is thrown and `ResultSet.IsUndefined` is `true`
- **And** with strict builtin errors `RegoEvalException` is thrown with code `eval_builtin_error` and a message that ends with `invalid syntax` (the corpus expectation)
- **And** `to_number("42")` returns `42` in both modes, so only the failing call is affected
- **Cleanup** none

## TS-05 Policy evaluation engine

#### PAR-EMB-03 Absent, null and empty input are three different documents  `@PO-6 @in-process @gate`
Catalog: EVA-008, EVA-009 · Upstream: `v1/rego` (no `rego.Input` → `input` undefined; `null` input is a value) · Deliverable: PG-33 · Status: Authored
- **Given** a default `RegoEngineBuilder` with module `package x` / `kind := type_name(input)` / `missing if not input`, and a prepared query `data.x`
- **When** it is evaluated with (a) `EvaluateAsync((JsonDocument?)null)`, (b) `JsonDocument.Parse("null")`, (c) `JsonDocument.Parse("{}")`
- **Then** (a) returns `{"missing": true}` with no `kind` key (input is undefined)
- **And** (b) returns `{"kind": "null"}` (null is a defined value, so `not input` fails because it is not `false`)
- **And** (c) returns `{"kind": "object"}`
- **And** `opanet eval -d x.rego data.x` without `-i` prints (a), and with `-i null.json` prints (b), each equal to the `opa eval` golden for the same arguments
- **Cleanup** `TempDirFixture` deletes the CLI files

#### PAR-CLI-24 A malformed input file is rejected before evaluation  `@PO-4 @in-process @local-fs @golden @gate`
Catalog: EVA-010 · Upstream: `cmd/eval.go` input loading (`-i`) · Deliverable: PG-33 · Status: Authored
- **Given** `TempDirFixture` with `policy.rego` (`package x` / `allow if input.user == "ann"`), `bad.json` containing `{"user": ` (truncated), and no file named `missing.json`
- **When** `opanet eval -d policy.rego -i bad.json data.x.allow` runs in-process through `CliApp`, then the same with `-i missing.json`
- **Then** both runs exit with the code of the `opa eval` golden for the same arguments, and stdout contains no `result`
- **And** stderr names `bad.json` (respectively `missing.json`) and, for `bad.json`, the position of the syntax error
- **And** with a valid `{"user": "ann"}` input the same command prints `true` and exits 0, so the policy itself is not the cause
- **Cleanup** `TempDirFixture` deletes the directory

#### PAR-ENG-07 Large and deeply nested input documents evaluate correctly  `@PO-6 @in-process @gate`
Catalog: EVA-011, EVA-012 · Upstream: `v1/topdown` input handling (no size limit in the engine) · Deliverable: PG-33 · Status: Authored
- **Given** module `package x` / `n := count(input.items)` / `r3 := count([i | some i in input.items; i.role == "r3"])` / `deepest := max({count(p) | walk(input, [p, _])})`
- **And** input A: `{"items": [...]}` with 100,000 objects `{"id": <i>, "role": "r<i mod 10>"}` (about 4 MB); input B: an object nested 500 levels deep (`{"a": {"a": ... 1}}`), within `RegoJson.DefaultMaxDepth = 512`
- **When** both are parsed with `RegoJson` and evaluated through one `PreparedQuery`, and input B is also passed to `opanet eval -i` from `TempDirFixture`
- **Then** A returns `n = 100000` and `r3 = 10000`; B returns `deepest = 500` through both the facade and the CLI
- **And** an input nested 513 levels deep is rejected while parsing with an error that names the maximum depth 512, and the process does not crash (no stack overflow)
- **And** the designer host still rejects a request body over 1 MiB with 413 `opanet_body_too_large` (E2E-P7-09), which is the configured limit for that surface
- **Cleanup** `TempDirFixture` deletes the CLI input file

#### PAR-ENG-08 Indexing and early exit never change a decision  `@PO-6 @in-process @gate`
Catalog: EVA-016, EVA-017, EVA-018 · Upstream: `v1/ast/index.go`, early exit in `v1/topdown/eval.go`; `rego.EvalRuleIndexing`, `rego.EvalEarlyExit` options · Deliverable: PG-17 · Status: Authored
- **Given** every case of the runnable corpus directories (Appendix A), including all 27 `indexing` cases, and `EvalOptions` switches that disable rule indexing and early exit (added by PG-17 under the names mapped in PAR-EMB-01)
- **When** each case is evaluated three times: defaults, indexing disabled, early exit disabled
- **Then** for every case the three result sets are equal (same values in the same order) and equal the case's expectation
- **And** for E2E-P3-14's policy of 100 `allow if input.method == "<M_i>"` rules with `Trace = Full`, the `Index` event reports 1 candidate with indexing and 100 with indexing disabled, and both decide `true` for `GET`
- **And** for three complete rules `p := true if input.a`, `p := true if input.b`, `p := true if input.c` and input `{"a": true, "b": true, "c": true}`, the default trace has one `Exit` for `p` and the early-exit-disabled trace has three; both return `true`
- **Cleanup** none

#### PAR-EMB-04 A cancellation token stops evaluation with `eval_cancel_error`  `@PO-6 @in-process @gate`
Catalog: EVA-019, SDK-009 · Upstream: `rego.EvalContext` cancellation, `topdown.Cancel` · Deliverable: PG-33 · Status: Authored
- **Given** a test builtin `test.block()` registered through `ConfigureBuiltins` (as in E2E-P4-11) that signals when entered and then waits on `BuiltinContext.CancellationToken`, a module calling it, and `MeterListener` on `OpaNet.Rego`
- **When** `EvaluateAsync(input, null, cts.Token)` is started and `cts.Cancel()` is called after the builtin signals; then a second evaluation is started with an already-cancelled token
- **Then** the first task faults with `RegoEvalException` code `eval_cancel_error` (never `OperationCanceledException`), and the builtin observed the cancellation and returned
- **And** the second task faults with the same code and `test.block()` was not invoked
- **And** `opanet.eval.duration` recorded two measurements tagged `outcome=cancelled`
- **And** both tasks are completed when the assertions run (polled, at most 5 s), so no evaluation thread is left running
- **And** a third prepared query `data.x.allow` whose token is cancelled only after its task completed returns `true`, and both prepared queries evaluate normally afterwards with a fresh token
- **Cleanup** dispose the `CancellationTokenSource`

#### PAR-ENG-09 A failing builtin inside a rule leaves the rest of the decision intact  `@PO-6 @in-process @gate`
Catalog: EVA-021 · Upstream: `v1/topdown` builtin error handling, `rego.StrictBuiltinErrors` · Deliverable: PG-33 · Status: Authored
- **Given** module `package x` / `default allow := false` / `allow if to_number(input.limit) > 10` / `other := 1`, and a prepared query `data.x`
- **When** it is evaluated with input `{"limit": "abc"}` and default options, then with `StrictBuiltinErrors = true`, then with input `{"limit": "42"}` in both modes
- **Then** with defaults and `"abc"` the result is `{"allow": false, "other": 1}`: only the failing expression is undefined
- **And** with strict builtin errors and `"abc"` `RegoEvalException` is thrown with code `eval_builtin_error`, a message ending in `invalid syntax` and a location on row 3, and no partial result is returned
- **And** with `"42"` both modes return `{"allow": true, "other": 1}`
- **Cleanup** none

#### PAR-EMB-05 An expired cache entry is refetched and the new value is used  `@PO-6 @in-process @gate`
Catalog: EVA-024 · Upstream: `http.send` inter-query cache freshness (`Cache-Control: max-age`), `v1/topdown/cache` · Deliverable: PG-12, PG-17 · Status: Authored
- **Given** `AddNetBuiltins()` with a stub `HttpMessageHandler` that counts requests and answers `GET https://svc.example.test/v` with `{"v": 1}` and `Cache-Control: max-age=60`, an inter-query cache enabled, and a prepared query `x := http.send({"method": "get", "url": "https://svc.example.test/v", "cache": true}).body.v`
- **When** it is evaluated with `EvalOptions.Now` = `2026-01-01T00:00:00Z`; the stub is switched to answer `{"v": 2}`; it is evaluated at `+30 s` and again at `+61 s`
- **Then** the results are `1`, `1`, `2`, and the stub's request counts after each evaluation are `1`, `1`, `2`
- **And** a new `RegoEngine` built from the same modules starts with an empty cache: its first evaluation makes a request
- **Cleanup** none (the cache is discarded with the engine)

#### PAR-CMP-07 Partially evaluated queries decide exactly like direct evaluation  `@PO-7 @in-process @gate @scope-gated`
Catalog: EVA-026 · Upstream: `v1/rego` `Partial` / `PrepareForPartial`, `v1/topdown` partial-eval tests · Deliverable: PG-24 · Status: Scope-gated
- **Given** a policy with three `allow` rules over `input.user.role`, `input.action` and `data.acl`, the unknowns `["input"]`, and 20 inputs covering every rule, no rule and undefined fields
- **When** `data.x.allow` is partially evaluated once, the residual queries and support modules are compiled into a new engine, and every input is evaluated against both the residual engine and the original engine
- **Then** for every input the two decisions are equal, including undefined
- **And** the residual contains no reference to `data.acl` (data is fully inlined), as upstream
- **Cleanup** none

## TS-06 Policy management

#### PAR-DES-01 Workspace policy lifecycle in the designer host drives the decision  `@PO-10 @designer-host @local-fs @gate`
Catalog: POL-001, POL-002, POL-004, POL-005, POL-010 · Upstream: `v1/server/server_test.go` `TestPolicies*` (create, get, update, delete, missing id), mapped to the designer's workspace file API · Deliverable: PG-33 · Status: Authored
- **Given** `DesignerHostFactory` with default options and an empty `HostWorkspace` `{ws}` (E2E-P7-11 per-test mapping), and the source `S1` = `package example` + `allow := true`
- **When** the test sends, in order: `PUT /api/v1/workspaces/{ws}/files/example.rego` with `S1`; `PUT .../files/lib.rego` with `package lib` + `ok := true`; `GET .../files`; `GET .../files/example.rego`; `POST /api/v1/eval {workspaceId: "{ws}", query: "data.example.allow"}`
- **Then** the PUTs return 201 with etags `E1` and `L1`; the listing holds exactly `example.rego` (`E1`) and `lib.rego` (`L1`), each once; the GET returns 200, `Content-Type: text/plain`, `ETag: E1` and a body byte-equal to `S1`; the eval returns 200 with `results[0]` = `true`
- **When** `PUT .../files/example.rego` with `If-Match: E1` and `allow := false`, then the same eval
- **Then** the PUT returns 200 with a new etag `E2` and the eval returns `results[0]` = `false`
- **When** `DELETE .../files/example.rego` with `If-Match: E2`, then the same eval, then `DELETE .../files/example.rego` again and `DELETE .../files/never.rego`
- **Then** the first DELETE returns 200, the eval returns 200 with `results: []` (undefined), `data.lib.ok` still evaluates to `true`, and both later DELETEs return 404 with no file created on disk
- **Cleanup** `HostWorkspace` disposal deletes `DiskPath`; a failed delete fails the test and prints the path

#### PAR-EMB-06 A failed engine rebuild never replaces the engine that is serving  `@PO-6 @in-process @gate`
Catalog: POL-006, POL-007, POL-008, POL-012, POL-013 · Upstream: `TestPolicies*` (parse error, compile error, conflicting rules, delete with dependants), `v1/ast/compile.go` errors · Deliverable: PG-33 · Status: Authored
- **Given** engine `A` built from `example.rego` (`package example` + `allow := true`), `lib.rego` (`package lib` + `helper(x) := x` + `ok := true`) and `use.rego` (`package use` + `r := data.lib.helper(1)`), and `qA` = `A.Prepare("data.example.allow")` returning `true`
- **When** a fresh builder rebuilds the set with `example.rego` replaced by `package example` + `allow if {` and `Build()` is called
- **Then** `RegoCompileException` is thrown with `Errors[0].Code` = `rego_parse_error` at `example.rego`
- **And** replacing it with `allow if { x > 1 }` throws `rego_unsafe_var_error` `var x is unsafe`; adding `conflict.rego` = `package example` + `allow contains 1` throws `rego_type_error` `conflicting rules data.example.allow found`; adding `example.rego` twice throws `ArgumentException` `A module named 'example.rego' was already added.`
- **And** rebuilding without `lib.rego` throws `rego_type_error` `undefined function data.lib.helper`, while a set without `lib.rego` whose `use2.rego` reads only `data.lib.ok` builds and evaluates `data.use2.r` to undefined (compilation requires the module only for function calls)
- **And** after every failed rebuild `qA.EvaluateAsync()` still returns `true` and `A.Policy` still lists exactly the three original modules with their original text
- **Cleanup** none
- **Relies on** E2E-P4-02 (compile errors carry OPA codes through the facade). The server variant (failed `PUT /v1/policies` keeps the old module) is PAR-SRV-04, scope-gated.

#### PAR-CON-01 Swapping the engine under load never mixes two policy versions  `@PO-10 @in-process @designer-host @gate`
Catalog: POL-011 · Upstream: `TestPolicies*` concurrent PUT, `v1/storage` transaction isolation · Deliverable: PG-33 · Status: Authored
- **Given** engine `A` from `package d` + `decision := {"rev": "r1", "v": data.cfg.v}` with data `{"cfg": {"v": "r1"}}`, and engine `B` from the same module with `"r2"` in both places; a shared `volatile` reference holds `A.Prepare("data.d.decision")`
- **When** 8 tasks each evaluate through the current reference 1,000 times while the test swaps the reference to `B`'s prepared query after the first 2,000 total evaluations
- **Then** every result is exactly `{"rev": "r1", "v": "r1"}` or `{"rev": "r2", "v": "r2"}`; no result mixes them, is undefined, or throws
- **And** within each task, once `r2` is seen `r1` never reappears, and at least one `r1` and one `r2` result are observed overall
- **And** in the designer host, 8 concurrent `POST /api/v1/eval {workspaceId}` loops over `data.d.decision` while one `PUT .../files/d.rego` replaces the saved module (100 rounds) return only 200 with one of the two complete decisions, never 422 from a half-written file
- **Cleanup** `HostWorkspace` disposal deletes `DiskPath`

#### PAR-SRV-15 Bundle-owned policies cannot be changed through the policies API  `@PO-7 @process @ci-only @scope-gated`
Catalog: POL-015 · Upstream: `v1/server/server_test.go` `TestBundleScope*` (policy part), `TestPoliciesPutV1BundleScope` behavior · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common server setup (upstream-e2e-scenarios.md §2.8) with a bundle `b` whose manifest has `roots: ["example"]` and module id `example/policy.rego` (`package example` + `allow := true`), activated from a loopback bundle service
- **When** the test sends `PUT /v1/policies/example/policy.rego` with `allow := false`, `DELETE /v1/policies/example/policy.rego`, and `PUT /v1/policies/extra` with `package example.extra` + `p := 1`
- **Then** each request returns 400 with OPA's error code and message naming the owning bundle (golden text from `TestBundleScope*`)
- **And** `GET /v1/data/example/allow` still returns `true`, and `GET /v1/policies` lists `example/policy.rego` with its original source
- **And** `PUT /v1/policies/other` with `package other` + `q := 1` (outside the roots) returns 200
- **Cleanup** common; stop the bundle service

## TS-07 Data management

#### PAR-SRV-16 Data API replace and nested add, update and remove  `@PO-7 @process @ci-only @scope-gated`
Catalog: DAT-003, DAT-006, DAT-007, DAT-008 · Upstream: `v1/server/server_test.go` (`TestDataV1` PUT/PATCH sequences), `v1/storage/inmem` patch semantics · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common server setup of §2.8 and `PUT /v1/data/example` with `{"a":1,"items":[1,2]}`
- **When** the test sends, in order: (1) `PATCH /v1/data/example` `[{"op":"add","path":"/nested","value":{"k":"v"}}]`; (2) `PATCH` `[{"op":"replace","path":"/items/1","value":9}]`; (3) `PATCH` `[{"op":"remove","path":"/nested/k"}]`; (4) `PUT /v1/data/example` `{"b":2}`, with `GET /v1/data/example` after each
- **Then** every write returns 204, and the four GETs return exactly `{"a":1,"items":[1,2],"nested":{"k":"v"}}`, `{"a":1,"items":[1,9],"nested":{"k":"v"}}`, `{"a":1,"items":[1,9],"nested":{}}` and `{"b":2}`
- **And** after (4) `GET /v1/data/example/a` returns `{}` (no `result`): the replacement removed the obsolete field
- **Cleanup** common

#### PAR-SRV-17 Rejected data writes change nothing  `@PO-7 @process @ci-only @scope-gated`
Catalog: DAT-010, DAT-011, DAT-012, DAT-013 · Upstream: `TestDataV1` error rows, `v1/storage` transaction abort on error · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common server setup of §2.8 with `/v1/data/example` = `{"a":1,"items":[1,2]}` and policy `package x` / `a := data.example.a`
- **When** the test sends (1) `PUT /v1/data/example` with body `{"a":` ; (2) `PATCH /v1/data/example` `[{"op":"frobnicate","path":"/a"}]`; (3) `PATCH /v1/data/example` `[{"op":"replace","path":"/a","value":2},{"op":"remove","path":"/missing"}]`
- **Then** (1) and (2) return 400 with error code `invalid_parameter`, and (3) returns 404 with `resource_not_found`, each with upstream's message (golden captured from `opa run` 1.23.0 off-gate)
- **And** after every request `GET /v1/data/example` still returns `{"a":1,"items":[1,2]}`: the first operation of (3) was not applied
- **And** `POST /v1/data/x/a` still returns `{"result": 1}`
- **Cleanup** common

#### PAR-SRV-18 Data writes that collide with rules are rejected  `@PO-7 @process @ci-only @scope-gated`
Catalog: DAT-014 · Upstream: `v1/server` write path-conflict check against compiled rules · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common server setup of §2.8 with policy `package example.rules` / `allow := true`
- **When** the test sends `PUT /v1/data/example/rules` with `{"allow": false}` and `PUT /v1/data/example/rules/allow/x` with `1`
- **Then** each returns 400 with upstream's error code and message naming the conflicting path (golden from `opa run` 1.23.0)
- **And** `POST /v1/data/example/rules/allow` still returns `{"result": true}` and `GET /v1/data/example` is unchanged
- **Cleanup** common

#### PAR-STO-02 A large data document loads and is queryable  `@PO-6 @in-process @local-fs @gate`
Catalog: DAT-016 · Upstream: `v1/loader` data loading; `opa eval -d`, bundle `data.json` · Deliverable: PG-33 · Status: Authored
- **Given** a generated `data.json` `{"users": [...]}` with 100,000 objects `{"id": "u<i>", "roles": ["r<i mod 10>"]}` (about 6 MB) in `TempDirFixture`, and a bundle directory with the same file and `.manifest` `{"roots": ["users"]}`
- **When** the document is loaded (1) with `RegoEngineBuilder.AddData`, (2) with `opanet eval -d data.json`, (3) with `opanet eval -b bundle/`, each evaluating `[count(data.users), data.users[99999].id, count([u | some u in data.users; "r3" in u.roles])]`
- **Then** all three return `[100000, "u99999", 10000]`
- **And** a BenchmarkDotNet benchmark `LoadLargeData` measures the three load paths with a smoke test in `BenchmarkSmokeTests` (informational, no threshold, NG-8)
- **Cleanup** `TempDirFixture` deletes the directory

#### PAR-EMB-07 Updated data is used by the next engine, never by an existing one  `@PO-6 @in-process @local-fs @gate`
Catalog: DAT-017 · Upstream: `TestDataV1` (write then decide); OpaNet replaces writes with engine rebuilds (STO-iface, Differs) · Deliverable: PG-33 · Status: Authored
- **Given** module `package x` / `allow if data.example.a == 2`, engine E1 built with data `{"example": {"a": 1}}` and a prepared query Q1 for `data.x.allow`
- **When** the embedder builds E2 from the same module with data `{"example": {"a": 2}}` and prepares Q2; and, on disk, `data.json` is rewritten from `a: 1` to `a: 2` between two `opanet eval -d policy.rego -d data.json data.x.allow` runs
- **Then** Q2's first evaluation returns `true`, while Q1 still returns undefined (an engine is an immutable snapshot)
- **And** the first CLI run prints an undefined result and the second prints `true`
- **Cleanup** `TempDirFixture` deletes the files

#### PAR-SRV-19 Concurrent reads during writes see a whole old or new document  `@PO-7 @process @ci-only @scope-gated`
Catalog: DAT-018 · Upstream: `v1/storage/inmem` snapshot reads under the server's transactions · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common server setup of §2.8 with `/v1/data/example` = `{"v":0,"items":[0,0]}` and policy `package x` / `consistent if data.example.items == [data.example.v, data.example.v]`
- **When** one writer PUTs `{"v":n,"items":[n,n]}` for n = 1 to 500 while 8 readers loop `GET /v1/data/example` and `POST /v1/data/x/consistent` until the writer finishes
- **Then** every GET body satisfies `items == [v, v]`, every decision is `{"result": true}`, and the `v` values seen by each reader never decrease
- **And** no request fails and no error is logged
- **Cleanup** common

## TS-08 REST API

#### PAR-SRV-20 Request validation errors use upstream's status codes and error body  `@PO-7 @process @ci-only @scope-gated`
Catalog: API-019, API-020, API-021, API-022 · Upstream: `v1/server/server.go` (gorilla/mux route table, `readInputPostV1`, `v1QueryHandler`), `v1/server/writer` error writer · Deliverable: PG-25 · Status: Scope-gated
- **Given** the PAR-SRV common setup (`opanet run --server --addr 127.0.0.1:0 --log-format json`) with `x.rego` = `package x` / `allow if input.user == "alice"` on the command line, and a recorded `GET /v1/data/x` body as the baseline
- **When** the test sends, in order: `PATCH /v1/query`; `TRACE /v1/data/x/allow`; `POST /v1/data/x/allow` with `Content-Type: text/plain` and body `{"input":{"user":"alice"}}`; `POST /v1/data/x/allow` with body `{"input": {`; `POST /v1/data/x/allow` with `Content-Type: application/x-yaml` and body `input: [`; `GET /v1/query` with no `q`
- **Then** both unsupported methods return 405 and `GET /v1/data/x` still equals the baseline
- **And** the `text/plain` request returns 200 `{"result": true}` (upstream switches decoders only for a YAML content type)
- **And** the malformed JSON and YAML bodies return 400 with `code` `invalid_parameter` and a `message` starting `body contains malformed input document`
- **And** `GET /v1/query` without `q` returns 400 with `code` `invalid_parameter` naming the missing `q` parameter; every 4xx body is upstream's error object (`code`, `message`)
- **Cleanup** common: interrupt, wait 10 s, kill the process tree, delete the temp directory; keep the server log on failure

#### PAR-NET-09 Plain request bodies honour `server.decoding.max_length`  `@PO-7 @process @ci-only @scope-gated`
Catalog: API-025, API-032 · Upstream: `v1/server/handlers/decoding.go`, `server.decoding.max_length` (`TestDataPostV1CompressedDecodingLimits` covers only gzip) · Deliverable: PG-26 · Status: Scope-gated
- **Given** the common setup with `--set server.decoding.max_length=1048576` and `n.rego` = `package x` / `n := count(input.items)`, plus a second server with the default limit
- **When** the test POSTs uncompressed JSON to `/v1/data/x/n` on the first server with a body of exactly 1,048,576 bytes, then 1,048,577 bytes, then a 200-byte body; and an 8 MiB body to the second server
- **Then** the 1,048,576-byte body returns 200 with `result` equal to the number of items sent
- **And** the 1,048,577-byte body is rejected with 400, `code` `invalid_parameter` and upstream's decoding-limit message (`request body too large`), and nothing is evaluated (no decision is logged)
- **And** the following 200-byte request returns 200 (the server keeps serving); the 8 MiB body on the default limit returns 200
- **Cleanup** common

#### PAR-NET-10 HTTP keep-alive reuses one connection  `@PO-7 @process @ci-only @scope-gated`
Catalog: API-027 · Upstream: Go `net/http` server keep-alive default used by `opa run --server` · Deliverable: PG-26 · Status: Scope-gated
- **Given** the common setup and an `HttpClient` over `SocketsHttpHandler` with `MaxConnectionsPerServer = 1` whose `ConnectCallback` counts TCP connections
- **When** the client sends 50 sequential HTTP/1.1 `POST /v1/data/x/allow` requests, then one request with `Connection: close`, then one more request
- **Then** the 50 requests all return 200 over exactly 1 TCP connection and no response carries `Connection: close`
- **And** the `Connection: close` request's response carries `Connection: close`, and the next request opens a second connection (count = 2)
- **Cleanup** common

#### PAR-OBS-12 Every decision response carries a unique decision ID  `@PO-7 @process @ci-only @scope-gated`
Catalog: API-029 · Upstream: `TestDecisionIDs` (`v1/server/server_test.go`), `decision_id` response field · Deliverable: PG-25, PG-28 · Status: Scope-gated
- **Given** the common setup with `--set decision_logs.console=true`
- **When** the test sends 100 `POST /v1/data/x/allow` requests with distinct inputs and 1 `GET /v1/data/x`
- **Then** each of the 101 responses has a `decision_id` matching `^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$`, and the 101 ids are distinct
- **And** each id equals the `decision_id` of exactly one console decision-log entry
- **Cleanup** common

#### PAR-DES-02 The designer host cancels an evaluation when the client disconnects  `@PO-10 @designer-host @gate`
Catalog: API-031 · Upstream: the server passes the request context to evaluation, so a disconnect cancels topdown (`v1/server/server.go`) · Deliverable: PG-37 · Status: Authored
- **Given** `DesignerHostFactory` with a `FakeTimeProvider`, the test builtin `test.block()` registered through `ConfigureBuiltins` (as in E2E-P7-16) that signals when entered and records whether `BuiltinContext.CancellationToken` fired, and a `MeterListener` on `OpaNet.Rego`
- **When** the test POSTs `/api/v1/eval` with a module calling `test.block()` and `timeoutMs: 30000`, waits for the "entered" signal, then cancels the client request (the TestServer client turns this into `HttpContext.RequestAborted`) without advancing the fake time
- **Then** the builtin observes cancellation, and `opanet.eval.duration` records exactly one measurement tagged `outcome=cancelled`
- **And** the `rego.eval` activity ends with status `Error` and description `eval_cancel_error`
- **And** the fake time was never advanced, so the 30 s deadline did not cause the cancellation
- **And** a following E2E-P7-08 request returns 200 with `results[0] = true`
- **Cleanup** dispose the factory; nothing is written to disk

#### PAR-SRV-21 Encoded data paths resolve the same keys as upstream  `@PO-7 @process @ci-only @scope-gated`
Catalog: API-033 · Upstream: `v1/server` data-path parsing (`stringPathToDataRef`, encoded-path router), `TestDataV1` · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common setup with data file `{"a b": {"x/y": 1, "é": 2, "100%": 3}}`
- **When** the test sends `GET /v1/data/a%20b/x%2Fy`, `GET /v1/data/a%20b/%C3%A9`, `GET /v1/data/a%20b/100%25`, `PUT /v1/data/a%20b/new%20key` with body `4`, then `GET /v1/data/a%20b`
- **Then** the three reads return `{"result": 1}`, `{"result": 2}` and `{"result": 3}`, matching the golden recorded off-gate from `opa run --server` 1.23.0
- **And** the PUT returns 204, and the final read returns `{"result": {"x/y": 1, "é": 2, "100%": 3, "new key": 4}}`
- **Cleanup** common

## TS-09 Bundle management

#### PAR-BND-08 Independent bundles coexist; overlapping roots are rejected  `@PO-5 @in-process @local-fs @gate`
Catalog: BND-006, BND-009 · Upstream: `v1/bundle` `CheckBundleRoots`/manifest root checks, `cmd/eval_test.go` and `cmd/build_test.go` multi-bundle cases · Deliverable: PG-21 (root overlap across bundles in `eval -b` and `AddBundle`) · Status: Authored
- **Given** a `TempDirFixture` with bundle `a/` (`.manifest` `{"roots": ["a"]}`, `package a` + `allow if data.a.x == 1`, `a/data.json` `{"x": 1}`), bundle `b/` (`{"roots": ["b"]}`, `package b` + `allow if data.b.y == 2`, `b/data.json` `{"y": 2}`), and bundle `c/` (`{"roots": ["a/sub"]}`, `package a.sub` + `q := 1`)
- **When** `opanet eval -b a/ -b b/ '[data.a.allow, data.b.allow]' --format json` runs, and a builder evaluates the same query after `AddBundle(a).AddBundle(b)`
- **Then** both print or return `[true, true]` and exit 0
- **When** `opanet eval -b a/ -b c/ 'data.a'`, `opanet build -b a/ -b c/ -o out.tar.gz`, and `AddBundle(a).AddBundle(c).Build()` run
- **Then** each fails with `opanet_invalid_bundle` whose message contains `overlapped roots`, `'a'` and `'a/sub'`; the CLI runs exit 1, print no result and write no `out.tar.gz`
- **And** a single manifest `{"roots": ["a", "a/b"]}` is rejected with `manifest has overlapped roots: 'a' and 'a/b'`
- **Cleanup** `TempDirFixture` deletes the directory
- **Relies on** `BundleTests.Read_OverlappingRoots_AreRejected`, `CliExitCodeTests.Build_TwoBundlesWithOverlappingRoots_ExitsOneAndWritesNoArchive`

#### PAR-BND-09 Malformed manifests, corrupt archives and invalid Rego are rejected without touching a built engine  `@PO-5 @in-process @local-fs @gate`
Catalog: BND-007, BND-012, BND-013 · Upstream: `v1/bundle/bundle.go` reader errors, `cmd/eval_test.go` bundle errors · Deliverable: PG-33 · Status: Authored
- **Given** an engine `R1` built from a valid bundle (`.manifest` `{"revision": "r1", "roots": ["x"], "rego_version": 1, "metadata": {"k": "v"}}`, `package x` + `allow := true`) and a `TempDirFixture` holding broken inputs written at test time
- **When** each broken input is read with `BundleReader.Read` (through `InMemoryBundleSource` or `TarGzBundleSource`) and passed to `opanet eval -b <input> 'data.x.allow'`: manifest `[1]`; manifest `{"rego_version": 3}`; manifest `{"revision": "a", "revision": "b"}`; a zero-byte `.tar.gz`; a file holding the ASCII text `not a gzip`; the first half of a valid archive; a bundle whose `x/policy.rego` is `package x` + `allow if {`; a bundle whose policy is `allow if { y > 1 }`
- **Then** the manifest and archive inputs fail with `RegoBundleException` code `opanet_invalid_bundle` and messages containing, in turn, `.manifest must be a JSON object`, `rego_version 3 is not supported; use 1 or 2`, `.manifest is invalid`, and `is not a valid .tar.gz` (three times)
- **And** the Rego inputs fail with `RegoCompileException` codes `rego_parse_error` (location file `x/policy.rego`) and `rego_unsafe_var_error` `var y is unsafe`
- **And** every CLI run exits 1 and prints no `result`; `R1` still evaluates `data.x.allow` to `true`
- **And** the valid manifest is read with `Revision = "r1"`, `Roots = ["x"]`, `RegoVersion = V1` and `Metadata = {"k": "v"}`
- **Cleanup** `TempDirFixture` deletes the directory

#### PAR-CON-02 A new bundle revision becomes visible atomically to concurrent queries  `@PO-5 @in-process @gate`
Catalog: BND-011, BND-032 · Upstream: `v1/plugins/bundle` activation in one store transaction · Deliverable: PG-33 · Status: Authored
- **Given** bundle `r1` (`.manifest` `{"revision": "r1", "roots": ["app"]}`, `package app` + `decision := {"rev": "r1", "v": data.app.v}`, `data.json` `{"app": {"v": "r1"}}`) and bundle `r2` with `"r2"` in all three places, both read with `BundleReader`; a `volatile` reference holds the prepared `data.app.decision` of an engine built with `AddBundle(r1)`
- **When** 8 tasks evaluate through the reference 1,000 times each while another task builds the `r2` engine and swaps the reference after 2,000 total evaluations
- **Then** every result is exactly `{"rev": "r1", "v": "r1"}` or `{"rev": "r2", "v": "r2"}`, never mixed, undefined or an exception
- **And** within each task `r1` never follows `r2`, and both revisions are observed
- **Cleanup** none
- **Note** the agent's bundle plugin (activation inside a live store) is scope-gated with PG-29

#### PAR-CP-10 Download timeouts, retries, outages and polling bounds  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: BND-015, BND-016, BND-017, BND-019 · Upstream: `v1/download` (timeouts, backoff), `v1/plugins/bundle` (error handling) · Deliverable: PG-29 · Status: Scope-gated
- **Given** a loopback bundle service (`LoopbackHttpFixture`) that serves `r1` (`allow := true`) and records the time of every request, and the common server setup with `polling.min_delay_seconds=1`, `polling.max_delay_seconds=2` and `services.s.response_header_timeout_seconds=1`
- **When** `r1` activates; then the service, in turn, holds the next response for 5 s, answers 500 twice, stops listening (connection refused) for 5 s, and finally serves `r2` (`allow := false`)
- **Then** the held request is abandoned after 1 s (±0.5 s) and logged as a download error; each 500 and the outage are logged as errors and retried
- **And** every interval between consecutive requests while polling normally lies within [1 s, 2 s] plus 0.5 s tolerance, and retry intervals follow upstream's backoff and stay at or below `max_delay_seconds`
- **And** `GET /v1/data/app/allow` returns `true` throughout the failures and `false` within 3 s of `r2` being served; `/health?bundles` stays 200 after the first activation
- **Cleanup** common; stop the bundle service

#### PAR-CP-11 Snapshot activation replaces owned roots and a republished revision rolls back  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: BND-021, BND-030 · Upstream: `v1/plugins/bundle` (snapshot activation erases and writes owned roots), `v1/bundle/store.go` · Deliverable: PG-29 · Status: Scope-gated
- **Given** the common server setup with a loopback bundle service serving `r1` (`roots: ["app"]`, data `{"app": {"a": 1, "b": 2}}`), and `{"z": 9}` written to `/v1/data/other` after activation
- **When** the service publishes `r2` (data `{"app": {"a": 3}}`), then republishes `r1`
- **Then** after `r2` activates `GET /v1/data/app` is `{"a": 3}` (key `b` removed) and `GET /v1/data/other` is still `{"z": 9}`
- **And** after `r1` is republished `GET /v1/data/app` is `{"a": 1, "b": 2}` and the bundle revision reported by `?provenance` is `r1`
- **Cleanup** common; stop the bundle service

#### PAR-BND-10 A rejected delta bundle leaves the base data unchanged  `@PO-5 @in-process @gate`
Catalog: BND-023 · Upstream: `v1/bundle` delta (`patch.json`) validation, `v1/plugins/bundle` delta activation · Deliverable: PG-21 · Status: Authored
- **Given** a base bundle `r1` (`roots: ["app"]`, data `{"app": {"a": 1, "list": [1, 2]}}`) and these deltas: an unknown operation `{"op": "move", "path": "/app/a"}`; `[{"op": "upsert", "path": "/app/n", "value": 5}, {"op": "remove", "path": "/app/missing"}]`; a delta that also contains `app/p.rego`; a `patch.json` that is not JSON
- **When** each delta is applied to the base through the PG-21 delta API, then a valid delta `[{"op": "replace", "path": "/app/a", "value": 2}]` is applied
- **Then** each invalid delta is rejected with OPA's error text for that case (golden from `v1/bundle`), and after each rejection the base data equals `{"app": {"a": 1, "list": [1, 2]}}` and its revision is still `r1`
- **And** the two-operation delta leaves no trace: `data.app.n` is undefined (deltas apply all or nothing)
- **And** the valid delta then yields `{"app": {"a": 2, "list": [1, 2]}}`
- **Cleanup** none
- **Relies on** PAR-BND-04 (delta application, roots and signing rules)

#### PAR-BND-11 Signing key rotation by key id  `@PO-5 @local-fs @gate`
Catalog: BND-027 · Upstream: `v1/bundle/verify.go` (key lookup by `keyid`), `cmd/build_test.go` `--verification-key-id`, `--claims-file` · Deliverable: PG-21 · Status: Authored
- **Given** RSA key pairs `k1` and `k2` generated at test time in `TempDirFixture`; bundle `r1` signed with `opanet sign --signing-key k1.pem --signing-alg RS256 --claims-file c1.json` where `c1.json` = `{"keyid": "k1"}`, and `r2` signed the same way with `k2`
- **When** `opanet eval -b r2/ --verification-key k2.pub --verification-key-id k2 'data.x.allow'` runs, then the same for `r1` with only `k2` trusted, then `r2` with key id `k2` mapped to `k1.pub`
- **Then** the first prints the decision and exits 0; the second exits 1 with OPA's error `verification key corresponding to ID k1 not found`; the third exits 1 with OPA's signature-verification error; neither failing run prints a decision
- **And** the reader API with a verification configuration trusting `{k1, k2}` accepts both bundles, and with only `{k2}` accepts `r2` and rejects `r1` with the same error
- **Cleanup** `TempDirFixture` deletes keys and bundles
- **Relies on** PAR-BND-01 (signature structure and digest checks)

#### PAR-PERF-02 Reading and building a large bundle (informational)  `@PO-5 @in-process @local-fs @ci-only`
Catalog: BND-031 · Upstream: `v1/bundle` read benchmarks, `bench_*` bundle variants · Deliverable: PG-33 · Status: Authored
- **Given** a deterministic generator (fixed content, no random) writing a bundle with 2,000 modules (`package p<n>`, 5 rules each) and a 50 MB `data.json` to `TempDirFixture` as `large.tar.gz`
- **When** the `benchmarks` CI job runs `LargeBundleBenchmarks.ReadAndBuild` (`TarGzBundleSource` → `BundleReader.Read` → `AddBundle` → `Build`), and the gate's `BenchmarkSmokeTests` invokes the same benchmark once
- **Then** the smoke test's engine evaluates `data.p1999.allow` with input `{"n": 1999}` to `true`
- **And** the CI artifact records mean time, allocated bytes and peak working set; no threshold is applied (NG-8)
- **Cleanup** `TempDirFixture` deletes the bundle
- **Note** downloading a large bundle belongs to PAR-CP-01 (scope-gated)

#### PAR-SEC-01 Archive entries cannot reach outside the bundle  `@PO-5 @local-fs @gate`
Catalog: BND-033 · Upstream: `v1/bundle` path cleaning, tar reader · Deliverable: PG-33 · Status: Authored
- **Given** `.tar.gz` archives built at test time in `TempDirFixture/in/`, one per entry name: `../evil.rego`, `a/../../evil.rego`, `C:/evil.rego`, `..\evil.rego`, `policy.rego:stream`; one archive whose entries are a symlink `link -> ../../` and a hard link `hl -> /etc/passwd` beside a valid `x/p.rego`; and a snapshot of the file listing of the fixture's parent directory
- **When** each archive is read with `TarGzBundleSource` + `BundleReader.Read` and passed to `opanet eval -b <archive> 'data'`; then the valid bundle is written with `BundleWriter.WriteDirectory` to `out/`, where the test pre-created `out/x` as a link to a directory outside `out/`
- **Then** each traversal entry fails with `opanet_invalid_bundle` `bundle file path '<entry>' is not a relative path inside the bundle`, and the CLI exits 1
- **And** the link entries are skipped (only `x/p.rego` is read), and `WriteDirectory` refuses to write through `out/x`
- **And** the parent directory listing and the link target's contents are unchanged afterwards
- **Cleanup** the test removes the links first, then `TempDirFixture` deletes the directory
- **Relies on** `BundleTests.Read_PathEscapingTheBundleRoot_IsRejected`, `WriteDirectory_RejectsLinkInsideDestination_AndWritesNothingThroughIt`

## TS-10 Discovery

#### PAR-CP-12 A discovery bundle holding only static configuration data  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: DSC-002 · Upstream: `v1/plugins/discovery` (configuration read from bundle data at `discovery.decision`) · Deliverable: PG-29 · Status: Scope-gated
- **Given** a loopback service (`LoopbackHttpFixture`) serving `/disco.tar.gz`, a discovery bundle with no `.rego` file and `data.json` = `{"config": {"bundles": {"main": {"service": "s", "resource": "/main.tar.gz"}}}}`, and `/main.tar.gz` built by `opanet build` from `package x` / `allow := true`; the server is started with a bootstrap config holding only `services.s.url` and `discovery: {service: s, resource: /disco.tar.gz, decision: config}`
- **When** the test polls `GET /health?bundles` (60 s) and then requests `POST /v1/data/x/allow`
- **Then** health becomes 200, the decision is `{"result": true}`, and `GET /v1/config` shows `bundles.main` merged with the bootstrap `services` and `discovery` blocks
- **Cleanup** PAR-SRV common cleanup; stop the loopback service

#### PAR-CP-13 Discovered decision-log and status services are used  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: DSC-005, DSC-006 · Upstream: `v1/plugins/discovery` (plugin reconfiguration), `v1/plugins/logs`, `v1/plugins/status` · Deliverable: PG-28, PG-29 · Status: Scope-gated
- **Given** a loopback service recording `POST /logs` and `POST /status` bodies and serving a discovery bundle whose `config` decision returns `{"decision_logs": {"service": "s", "reporting": {"min_delay_seconds": 1, "max_delay_seconds": 2}}, "status": {"service": "s"}}`; the bootstrap config holds only `services.s` and `discovery`
- **When** the server starts and the test makes 3 decisions, then polls the service (60 s)
- **Then** the service receives decision-log uploads containing exactly the 3 decision ids returned to the test
- **And** it receives a status report whose `discovery.name` is the discovery bundle's name and whose `plugins` list `decision_logs` and `status` with `state: "OK"`
- **Cleanup** common; stop the loopback service

#### PAR-CP-14 Invalid discovered configuration is rejected and the previous one kept  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: DSC-008 · Upstream: `v1/plugins/discovery` (validation of the discovered config before reconfiguring) · Deliverable: PG-29 · Status: Scope-gated
- **Given** PAR-CP-12's setup with the discovery bundle as revision `r1`, and a revision `r2` whose config is `{"bundles": {"main": {"service": "missing", "resource": "/main.tar.gz"}}}` (unknown service)
- **When** `r1` is active and the service then publishes `r2`; the test waits until the service has served `r2` twice
- **Then** the server logs upstream's error for `r2` naming the unknown service `missing`
- **And** `GET /v1/config` is unchanged from `r1`, and `POST /v1/data/x/allow` still returns `{"result": true}`
- **Cleanup** common; stop the loopback service

#### PAR-CP-15 Discovery service unavailable, then recovered  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: DSC-009, DSC-010 · Upstream: `v1/plugins/discovery` (retry with backoff), `v1/download` · Deliverable: PG-29 · Status: Scope-gated
- **Given** PAR-CP-12's setup, except that the loopback service answers every request with 503 until the test switches it to serving the discovery bundle
- **When** the server starts; the test waits until the service has seen 3 discovery requests, then switches the service to serve the bundle
- **Then** while unavailable the server process stays up, `GET /health?plugins` returns 500, `POST /v1/data/x/allow` returns `{}` (no bundle yet), and each failed attempt is logged with status 503
- **And** after the switch, without a restart, `main` activates, `GET /health?plugins` returns 200 and the decision is `{"result": true}`
- **Cleanup** common; stop the loopback service

#### PAR-CP-16 Signed discovery bundles are verified  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: DSC-011 · Upstream: `v1/plugins/discovery` with `signing` (same verifier as `v1/bundle/verify.go`) · Deliverable: PG-21, PG-29 · Status: Scope-gated
- **Given** PAR-CP-12's setup with `discovery.signing.keyid: k1` and `keys.k1` holding an RSA public key generated at test time; the service serves `r1` signed with that key, then `r2` whose `data.json` was changed after signing, then `r3` signed with a different key
- **When** each revision is served in turn and polled twice
- **Then** `r1` is applied; `r2` is rejected with the digest-mismatch error and `r3` with the signature-verification error, both logged
- **And** after `r2` and `r3` the effective config (`GET /v1/config`) is still `r1`'s
- **Cleanup** common; stop the service; the keys live only in the temp directory

#### PAR-CP-17 Discovery cannot override bootstrap-only settings  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: DSC-012 · Upstream: `v1/plugins/discovery` (bootstrap labels and the `discovery` block are not overridable) · Deliverable: PG-29 · Status: Scope-gated
- **Given** PAR-CP-12's setup with bootstrap `labels: {region: us}`; revision `r1` returns `{"labels": {"region": "eu"}}`, `r2` returns a config containing a `discovery` key, `r3` returns `{"labels": {"team": "a"}}`
- **When** the revisions are served in turn
- **Then** `r1` and `r2` are rejected with upstream's errors and leave the effective config unchanged: `labels.region` stays `us` and the `discovery` block equals the bootstrap one
- **And** `r3` is applied: `GET /v1/config` shows `labels` containing `region: us` and `team: a`
- **Cleanup** common; stop the loopback service

#### PAR-CP-18 Discovery selects configuration per environment and region  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: DSC-013, DSC-014 · Upstream: discovery bundles evaluated with `opa.runtime()` (`v1/plugins/discovery`) · Deliverable: PG-29 (relies on `opa.runtime()` from PG-13) · Status: Scope-gated
- **Given** one discovery bundle whose `config` rule reads `opa.runtime().config.labels` and returns bundle resource `/bundles/<region>.tar.gz`, plus `decision_logs.console: true` only when `env == "prod"`; bundles `us` (`allow := true`) and `eu` (`allow := false`) are served
- **When** two servers start from the same bootstrap config except labels `{region: us, env: prod}` and `{region: eu, env: dev}`, and each serves one `POST /v1/data/x/allow`
- **Then** the service log shows server 1 fetching `/bundles/us.tar.gz` and server 2 fetching `/bundles/eu.tar.gz`; the decisions are `true` and `false`
- **And** only server 1 writes a decision-log entry, and only its `GET /v1/config` contains `decision_logs`
- **Cleanup** common for both servers; stop the loopback service

#### PAR-CP-19 A persisted discovery bundle is used at restart  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: DSC-015 · Upstream: `v1/plugins/discovery` with `persist: true` · Deliverable: PG-29 · Status: Scope-gated
- **Given** PAR-CP-12's setup with `discovery.persist: true` and `persistence_directory` inside the temp directory
- **When** the discovered config activates `main`; the server is stopped; the loopback service is stopped; the server starts again with the same bootstrap config
- **Then** before any discovery download can succeed, `GET /v1/config` already shows `bundles.main` and a persisted discovery bundle file exists under `persistence_directory`
- **And** the server logs the failed discovery download without dropping the persisted configuration
- **Cleanup** common; delete `persistence_directory`

## TS-11 Decision logging

#### PAR-OBS-13 Undefined and failed decisions are logged  `@PO-7 @process @ci-only @scope-gated`
Catalog: LOG-003, LOG-004 · Upstream: `v1/plugins/logs` event shape (`result` omitted when undefined, `error` set on failure), `v1/server` decision logging · Deliverable: PG-28 · Status: Scope-gated
- **Given** the PAR-SRV common setup with `--set decision_logs.console=true` and `x.rego` = `package x` / `allow if input.user == "alice"` / `p := 1 if input.c` / `p := 2 if input.c`
- **When** the test POSTs `{"input": {"user": "bob"}}` to `/v1/data/x/allow` and `{"input": {"c": true}}` to `/v1/data/x/p`
- **Then** the first response is 200 with no `result` key; its log entry has `path: "x/allow"`, the input, the response's `decision_id`, and no `result` key
- **And** the second response is 500 with upstream's error body naming `eval_conflict_error`; its log entry has an `error` object with `code: "eval_conflict_error"` and no `result` key
- **Cleanup** common: interrupt, wait 10 s, kill the process tree, delete the temp directory; keep the server log on failure

#### PAR-OBS-14 Decision-log events carry unique, well-formed decision IDs  `@PO-7 @process @ci-only @scope-gated`
Catalog: LOG-005 · Upstream: `TestDecisionIDs`, `v1/plugins/logs` · Deliverable: PG-28 · Status: Scope-gated
- **Given** the common setup with console decision logs
- **When** 4 tasks send 250 `POST /v1/data/x/allow` requests each (1,000 in total)
- **Then** the log holds exactly 1,000 decision events, every `decision_id` matches the RFC 4122 version-4 pattern and the 1,000 ids are distinct
- **And** the set of logged ids equals the set of `decision_id` values in the 1,000 responses
- **Cleanup** common

#### PAR-OBS-15 Events carry the active bundle revision  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: LOG-007 · Upstream: `v1/plugins/logs` (`bundles.<name>.revision` in each event) · Deliverable: PG-28, PG-29 · Status: Scope-gated
- **Given** a loopback bundle service serving bundle `main` with `.manifest` revision `r1` and `allow := true`, and the common setup with `bundles.main` (min/max delay 1/2 s) and console decision logs
- **When** one decision is made; the service then publishes revision `r2` with `allow := false`; the test polls decisions until they return `false`, then makes one more decision
- **Then** the first event has `bundles: {"main": {"revision": "r1"}}` and the last has `bundles: {"main": {"revision": "r2"}}`
- **And** every event's revision matches the result it logged (`true` with `r1`, `false` with `r2`)
- **Cleanup** common; stop the bundle service

#### PAR-REL-01 Failed uploads are retried without loss or duplication  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: LOG-012, LOG-013 · Upstream: `v1/plugins/logs` (upload retry with backoff, events kept in the buffer on failure) · Deliverable: PG-28 · Status: Scope-gated
- **Given** a loopback log service that answers the first 2 uploads with 500 and later ones with 204, and the common setup with `decision_logs.service` and `reporting` min/max delay 1/2 s
- **When** the test makes 5 decisions and polls the service (60 s)
- **Then** the accepted uploads contain exactly the 5 decision ids returned to the test, each once
- **And** the 2 rejected uploads contained those same events (retried, not dropped), and the server log has upstream's upload-failure line with status 500
- **And** all 5 decisions returned 200 while uploads were failing
- **Cleanup** common; stop the log service

#### PAR-OBS-16 The buffer limit drops the oldest events and reports the drops  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: LOG-014, LOG-015 · Upstream: `v1/plugins/logs` event buffer (`reporting.buffer_type: event`, `buffer_size_limit_events`) and its drop counter · Deliverable: PG-28 · Status: Scope-gated
- **Given** a loopback log service answering 500 until switched, a loopback status service, and the common setup with `decision_logs.reporting.buffer_type: event`, `buffer_size_limit_events: 3`, and `status.service`
- **When** the test makes 10 decisions, then switches the log service to 204 and polls (60 s)
- **Then** the service receives exactly 3 events, the ids of decisions 8, 9 and 10 (the oldest 7 were dropped)
- **And** the next status report's metrics give upstream's buffer-drop counter (`decision_logs_dropped_buffer_size_limit_exceeded`) the value 7
- **Cleanup** common; stop both services

#### PAR-OBS-17 Output fields are masked in the log but not in the response  `@PO-7 @process @ci-only @scope-gated`
Catalog: LOG-017 · Upstream: `system.log.mask` on `/result` paths (`v1/plugins/logs/mask.go`) · Deliverable: PG-28 · Status: Scope-gated
- **Given** the common setup with console decision logs, a policy whose `data.x.r` is `{"secret": "s", "user": {"ssn": "123", "name": "a"}}`, and `system.log.mask` returning `{"op": "remove", "path": "/result/secret"}` and `{"op": "upsert", "path": "/result/user/ssn", "value": "***"}`
- **When** the test sends `POST /v1/data/x/r`
- **Then** the response's `result` is the unmasked object
- **And** the log entry's `result` is `{"user": {"ssn": "***", "name": "a"}}`, with `erased: ["/result/secret"]` and `masked: ["/result/user/ssn"]`
- **Cleanup** common

#### PAR-EXT-01 A custom decision-log sink receives the events  `@PO-7 @in-process @gate @scope-gated`
Catalog: LOG-020 · Upstream: `decision_logs.plugin` naming a custom Go plugin (`v1/plugins/logs`); .NET equivalent: an `IDecisionLogSink` registered through DI · Deliverable: PG-28 · Status: Scope-gated
- **Given** `OpaNet.Server` hosted in-process through `WebApplicationFactory`, a test sink registered as `test_sink` that records events, config `decision_logs: {plugin: test_sink}`, and a `system.log.drop` policy dropping `input.user == "drop"`
- **When** the test makes 3 decisions, one with `input.user = "drop"`
- **Then** the sink receives exactly 2 events with upstream's event fields (`decision_id`, `path`, `input`, `result`, `timestamp`), and no console or remote output is produced
- **And** a second host configured with `decision_logs.plugin: unknown` fails to start with upstream's configuration error naming `unknown`
- **Cleanup** dispose both factories

#### PAR-OBS-18 An oversized event never exceeds the upload limit  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: LOG-021 · Upstream: `v1/plugins/logs` chunk encoder (`upload_size_limit_bytes`, oversized-event handling) · Deliverable: PG-28 · Status: Scope-gated
- **Given** a loopback log service recording raw upload bodies, and the common setup with `decision_logs.reporting.upload_size_limit_bytes: 4096`
- **When** the test makes one decision with a 64 KiB random-text input and 3 decisions with small inputs, then polls (60 s)
- **Then** no upload body is larger than 4,096 bytes, and the 3 small events are delivered
- **And** the oversized event is handled as upstream 1.23.0 does: it is not delivered whole; the server logs an error naming the event size and the limit, and upstream's drop counter increases by 1
- **Cleanup** common; stop the log service

#### PAR-PERF-03 High-volume decision logging (informational)  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: LOG-022 · Upstream: `v1/plugins/logs` throughput (no upstream threshold) · Deliverable: PG-28 · Status: Scope-gated
- **Given** a loopback log service accepting every upload, and the common setup with `decision_logs.service` and default buffer settings
- **When** 8 tasks send 50,000 decisions in total, then the test polls the service until it has seen all of them (5 min limit)
- **Then** every decision returns 200, and the service receives exactly 50,000 distinct decision ids
- **And** decisions per second, upload count and the server's peak working set are written to a CI artifact; no value is compared to a threshold (NG-8)
- **Cleanup** common; stop the log service

## TS-12 Status reporting and health

#### PAR-OBS-19 A failed bundle activation is reported  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: STS-003 · Upstream: `v1/plugins/status` bundle status (`code`, `message`, `errors`, `active_revision`) · Deliverable: PG-28, PG-29 · Status: Scope-gated
- **Given** a loopback bundle service serving `main` revision `r1` (`allow := true`), a loopback status service, and the PAR-SRV common setup with `bundles.main` and `status.service`
- **When** `r1` activates; the service then publishes `r2` containing `package x` / `p if {` (parse error); the test polls the status service (60 s)
- **Then** a report after `r2` has `bundles.main.code: "bundle_error"`, a `message`, an `errors` list naming the parse error, and `active_revision: "r1"`
- **And** `last_successful_activation` is unchanged from the `r1` report, decisions still return `true`, and `GET /health?bundles` stays 200
- **Cleanup** common: interrupt, wait 10 s, kill the process tree, delete the temp directory; stop both services

#### PAR-OBS-20 Discovery and decision-log delivery failures are reported  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: STS-006, STS-007 · Upstream: `v1/plugins/status` report fields `discovery` and `decision_logs` (`code`, `message`, `http_code`) · Deliverable: PG-28, PG-29 · Status: Scope-gated
- **Given** PAR-CP-12's discovery setup plus a loopback status service and a loopback log service that answers 500, with `status.service` and `decision_logs.service` configured
- **When** a decision is made (its upload fails), and the discovery service then publishes an invalid revision (unknown service); the test polls the status service (60 s)
- **Then** a report has `decision_logs.code: "decision_log_error"` with `http_code` 500, and `discovery.code` and `discovery.message` describing the rejected revision
- **And** after the log service is switched to 204 and the discovery service back to a valid revision, a later report has neither error
- **Cleanup** common; stop all services

#### PAR-REL-02 An unavailable status service does not affect decisions  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: STS-008 · Upstream: `v1/plugins/status` (report upload failure handling) · Deliverable: PG-28 · Status: Scope-gated
- **Given** a port reserved on `127.0.0.1` with nothing listening, and the common setup with `status.service` pointing at it and a policy file on the command line
- **When** the test makes 10 decisions, then starts a status service on that port and waits for a report (60 s)
- **Then** all 10 decisions return 200 and `GET /health` returns 200 while the status service is down, and the server logs the failed status upload
- **And** once the service listens it receives a report whose `labels.id` equals the server's instance id
- **Cleanup** common; stop the status service

#### PAR-DES-03 The designer host's `/healthz` reports liveness while busy or degraded  `@PO-10 @designer-host @gate`
Catalog: STS-011 · Upstream: `GET /health` liveness during normal operation (`TestUnversionedGetHealth`) · Deliverable: PG-37 · Status: Authored
- **Given** `DesignerHostFactory` with a `FakeTimeProvider` and the test builtin `test.block()` registered through `ConfigureBuiltins` (as in E2E-P7-16)
- **When** the test calls `GET /healthz` (a) on an idle host, (b) while a `POST /api/v1/eval` is blocked inside `test.block()`, (c) after an `/lsp` session was faulted and closed with 1011 (E2E-P7-06 hook), (d) with 16 open `/lsp` sessions, and (e) on a host with `Designer:EvalEnabled=false` and `Designer:CanvasEnabled=false`
- **Then** every call returns 200 with `{"status": "ok", "version": <v>, "opaCapabilities": "1.23.0"}`, where `<v>` equals the `AssemblyInformationalVersionAttribute` of `OpaNet.Designer.Host`
- **And** in (b) `/healthz` answers while the evaluation is still blocked; the evaluation then ends with 408 `eval_cancel_error` when the fake time is advanced past its `timeoutMs`
- **Cleanup** close the sessions, dispose both factories; nothing is written to disk

#### PAR-REL-03 Health recovers when a plugin returns to OK  `@PO-7 @in-process @gate @scope-gated`
Catalog: STS-014 · Upstream: `/health?plugins` with plugin state changes (`TestUnversionedGetHealthCheckPlugins*`, `plugins.Manager.UpdatePluginStatus`) · Deliverable: PG-25, PG-28 · Status: Scope-gated
- **Given** `OpaNet.Server` hosted in-process through `WebApplicationFactory` with a test plugin `probe` registered through DI whose state the test sets, and a loopback status sink
- **When** the test sets `probe` to `ERROR`, calls the health endpoints, sets it back to `OK`, and calls them again
- **Then** with `ERROR`: `GET /health?plugins` returns 500 with upstream's body; `GET /health?plugins&exclude-plugin=probe` and `GET /health` return 200
- **And** with `OK`: `GET /health?plugins` returns 200, and the status sink saw `plugins.probe.state` go `ERROR` then `OK`
- **Cleanup** dispose the factory

## TS-13 Storage and transactions

#### PAR-STO-03 Aborted writes vanish and commits are all-or-nothing  `@PO-6 @in-process @gate`
Catalog: STO-006, STO-007 · Upstream: `v1/storage/inmem` (`Abort`, `Commit`), `v1/storage` transaction contract · Deliverable: PG-33 · Status: Authored
- **Given** `new InMemoryStore({"a": 1, "b": 1})` (`src/OpaNet.Runtime/Storage/InMemoryStore.cs`)
- **When** (1) a write transaction writes `/a = 2` and `/b = 2` and is disposed without `Commit`; (2) a second write transaction writes `/a = 2` and `/b = 2` and commits while 8 reader threads loop 10,000 times over `BeginRead`, read `/a`, read `/b`, `Commit`
- **Then** after (1) a new read sees `a = 1, b = 1`, and `BeginWrite(TimeSpan.Zero)` succeeds at once (the aborted writer released the lock)
- **And** in (2) every reader observation is `(1, 1)` or `(2, 2)`, never mixed, and a read after the commit sees `(2, 2)`
- **And** `Write` inside a read transaction throws `InvalidOperationException` "Cannot write in a read transaction."; writing `/a/x` when `/a` is a number throws `StoreException` with code `storage_not_found_error`, and disposing that transaction publishes nothing
- **Cleanup** dispose the store
- **Relies on** `InMemoryStoreTests.DisposedWrite_WithoutCommit_IsAborted_AndReleasesWriter`, tagged with this scenario's id

#### PAR-STO-04 Many readers and serialized writers lose no update  `@PO-6 @in-process @gate`
Catalog: STO-008, STO-009 · Upstream: `v1/storage/inmem` concurrency (single writer, many readers) · Deliverable: PG-33 · Status: Authored
- **Given** `new InMemoryStore({"counter": 0})`
- **When** 32 writer tasks each run 100 times: `BeginWriteAsync`, read `/counter`, write `counter + 1`, `Commit`; while 32 reader tasks loop `BeginRead`, read `/counter`, `Commit` until the writers finish
- **Then** the final `/counter` is `3200` (writers are serialized; no lost update) and no task throws
- **And** the values each reader sees never decrease
- **And** while the test holds one write transaction open, 32 new readers each complete a read before the test commits it (readers never wait for the writer)
- **Cleanup** dispose the store; the MSTest timeout (60 s) turns a hang into a failure

#### PAR-STO-05 Waiting for the write lock can time out or be cancelled  `@PO-6 @in-process @gate`
Catalog: STO-011 · Upstream: `storage.Transaction` context cancellation · Deliverable: PG-33 · Status: Authored
- **Given** an `InMemoryStore` whose write lock is held by an open write transaction W
- **When** another caller calls `BeginWrite(TimeSpan.Zero)`, then `BeginWriteAsync(cts.Token)` followed by `cts.Cancel()`
- **Then** the first throws `TimeoutException` whose message contains "waiting for the store write lock; another write transaction was not committed or disposed"
- **And** the second faults with `OperationCanceledException`, and no transaction was started: after W commits, exactly one new `BeginWrite(TimeSpan.Zero)` succeeds
- **And** after `store.Dispose()` W can still be committed without throwing, while `BeginRead` throws `ObjectDisposedException`
- **Cleanup** none (the store is disposed by the scenario)

#### PAR-STO-06 Store triggers fire once per committed change  `@PO-7 @in-process @gate @scope-gated`
Catalog: STO-012 · Upstream: `v1/storage` `Register` / `TriggerConfig`, `v1/storage/inmem` trigger tests · Deliverable: PG-25 · Status: Scope-gated
- **Given** the writable store of OpaNet.Server (PG-25) initialized with `{"a": 1, "b": 1}` and a trigger callback registered in a write transaction
- **When** a write transaction writes `/a = 2` and `/b = 2` and commits; another writes `/a = 3` and aborts; a third upserts policy `p.rego`
- **Then** the callback ran exactly twice: once after the first commit with an event listing both data paths and no policy change, and once for the policy upsert naming `p.rego`
- **And** no event is raised for the aborted transaction
- **And** registering a trigger in a read transaction fails with upstream's invalid-transaction error
- **Cleanup** unregister the trigger; dispose the store

#### PAR-STO-07 A bundle that changes policy and data activates atomically  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: STO-013 · Upstream: `v1/plugins/bundle` activation (policy and data written in one transaction) · Deliverable: PG-25, PG-29 · Status: Scope-gated
- **Given** the common server setup of §2.8 with a loopback bundle service serving revision `r1`: policy `rev := {"policy": "r1", "data": data.meta.rev}` and data `{"meta": {"rev": "r1"}}`
- **When** 8 workers POST `/v1/data/x/rev` continuously while the service publishes revision `r2` (policy and data both say `r2`) and the server activates it
- **Then** every decision is `{"policy": "r1", "data": "r1"}` or `{"policy": "r2", "data": "r2"}`, never a mix
- **And** after `/health?bundles` reports `r2` active, every decision is the `r2` pair
- **Cleanup** common; stop the bundle service

#### PAR-STO-08 A large store keeps old snapshots intact and shares unchanged data  `@PO-6 @in-process @gate`
Catalog: STO-014 · Upstream: `v1/storage/inmem` large-document tests and benchmarks · Deliverable: PG-33 · Status: Authored
- **Given** an `InMemoryStore` initialized with `/users` holding 200,000 objects keyed `u<i>` with value `{"id": "u<i>"}`
- **When** a read transaction R1 is opened, then a write transaction sets `/users/u42/role = "admin"` and commits, then a read transaction R2 is opened
- **Then** R1 reads no `role` under `/users/u42` and R2 reads `"admin"`; 1,000 sampled other users read identical values in both
- **And** `/users/u1` in R1 and R2 is the same object instance (`ReferenceEquals`), so the commit shared unchanged subtrees instead of copying 200,000 entries
- **And** a BenchmarkDotNet benchmark `StoreLargeWrite` with a smoke test records the commit time (informational, NG-8)
- **Cleanup** dispose the store

#### PAR-STO-09 Disk store reports full and unwritable directories  `@PO-7 @container @ci-only @scope-gated`
Catalog: STO-015, STO-016 · Upstream: `v1/storage/disk` (Badger) error handling · Deliverable: PG-31 · Status: Scope-gated
- **Given** OpaNet.Server in a container with `storage.disk.directory` on a 1 MiB tmpfs (run A), and a second container where that directory is owned by root with mode `0500` while the server runs as a non-root user (run B)
- **When** in run A the test PUTs 64 KiB documents until a write fails; in run B the server is started
- **Then** in run A the failing PUT returns 500 with upstream's storage error, every earlier committed document still reads back unchanged, and no partial document is visible
- **And** in run B the server exits with a non-zero code before listening, and its log names the directory and "permission denied"
- **Cleanup** `docker rm -f` the labelled containers in a `finally` step; on failure keep the server logs as CI artifacts

#### PAR-STO-10 Disk store refuses corrupt or incompatible data  `@PO-7 @process @ci-only @scope-gated`
Catalog: STO-018, STO-019 · Upstream: `v1/storage/disk` metadata and partition migration · Deliverable: PG-31 · Status: Scope-gated
- **Given** a disk store directory written by OpaNet.Server with partitions `/users/*` and 100 documents, copied three times
- **When** the server restarts on copy (a) with a value file truncated, (b) with the store's format-version marker set to an unsupported version, (c) with the partition list changed to `/users/*/*`
- **Then** (a) startup fails with a corruption error naming the directory (it never starts with an empty store); (b) startup fails with upstream's unsupported-version error
- **And** (c) starts, migrates the partitions as upstream does, and all 100 documents read back unchanged
- **Cleanup** common; delete the three copies

#### PAR-PERF-04 Disk store read and write throughput is measured  `@PO-7 @process @off-gate @scope-gated`
Catalog: STO-020 · Upstream: `v1/storage/disk` benchmarks, `bench_disk` variants · Deliverable: PG-31 · Status: Scope-gated
- **Given** BenchmarkDotNet benchmarks for the disk store and for `InMemoryStore` with the same 10,000-document data set
- **When** `dotnet run -c Release --project tests/OpaNet.Benchmarks -- --filter "*Store*"` runs manually
- **Then** read, write and commit times are reported for both stores and saved as an artifact; nothing is compared to a threshold (NG-8)
- **And** each benchmark has a smoke test in `BenchmarkSmokeTests` that runs it once on the gate and checks the read-back value
- **Cleanup** the benchmark deletes its temp store directory

## TS-14 Go SDK

#### PAR-EMB-08 `AddData` mounts, merges and rejects conflicting base documents  `@PO-6 @in-process @gate`
Catalog: SDK-003 · Upstream: `v1/rego` `rego.Store`/`rego.Data` options, `v1/storage/inmem` merge · Deliverable: PG-33 · Status: Authored
- **Given** a builder with `AddData({"a": {"x": 1}})`, `AddData({"y": 2}, "a")`, `AddData({"z": 3}, "b/c")` and the module `package q` + `r := [data.a.x, data.a.y, data.b.c.z]`; each `JsonDocument` is disposed right after its `AddData` call
- **When** the engine is built and `data.q.r` is evaluated
- **Then** the result is `[1, 2, 3]` (the builder copied each document)
- **And** on a second builder, `AddData([1])` throws `ArgumentException` `Data mounted at the root of data must be a JSON object.`, and `AddData({"x": 2}, "a")` after `AddData({"a": {"x": 1}})` throws `ArgumentException` `Data conflict: data.a.x is already defined.`
- **And** `AddBundle` of a bundle whose `data.json` defines `/a/x` after the same `AddData` throws the same conflict, and no engine is built
- **Cleanup** none


#### PAR-STO-11 A caller-supplied store backs `data`  `@PO-7 @in-process @gate @scope-gated`
Catalog: SDK-012 · Upstream: `v1/rego` `rego.Store`, `v1/storage` interface (STO-custom) · Deliverable: PG-31 · Status: Scope-gated
- **Given** a builder configured with a caller-supplied store through the PG-31 store seam; the store serves `/users/alice` = `{"role": "admin"}`, counts reads and records every transaction it opens and closes
- **When** `data.users.alice.role` is evaluated 3 times and a query reading a missing path once
- **Then** the results are `"admin"` three times and undefined once
- **And** every transaction the engine opened is closed (opens equal closes), and no write transaction is opened
- **And** a store that throws on read makes the evaluation fail with OPA's storage error code, and the engine stays usable
- **Cleanup** none

#### PAR-EXT-02 A custom plugin is started, reconfigured and stopped by the plugin manager  `@PO-7 @in-process @gate @scope-gated`
Catalog: SDK-013 · Upstream: `v1/plugins` `Manager`, `v1/sdk` custom plugin factories (PLG-custom) · Deliverable: PG-28 · Status: Scope-gated
- **Given** the PG-28 plugin manager with a registered factory `test_plugin` whose `Validate` rejects a missing `greeting`, and a recording plugin instance
- **When** the manager starts with config `{"plugins": {"test_plugin": {"greeting": "hi"}}}`, is reconfigured with `{"greeting": "bye"}`, and is stopped; then it is started with `{"plugins": {"test_plugin": {}}}`
- **Then** the plugin records exactly `Start`, `Reconfigure(bye)`, `Stop`, in that order, and its reported state goes `NotReady` → `OK` → stopped
- **And** the last start fails with the factory's validation error and no plugin instance is created
- **Cleanup** the manager is stopped

#### PAR-EMB-10 Separately configured engines are isolated; reconfiguring means building a new engine  `@PO-6 @in-process @gate`
Catalog: SDK-014, SDK-015 · Upstream: `v1/sdk` `Configure`, `v1/rego` per-instance options · Deliverable: PG-33 · Status: Authored
- **Given** builder `A` (default v2, `negation.rego` from E2E-P4-06, data `{"cfg": {"mode": "a"}}`) and builder `B` (`WithRegoVersion(V1)`, the same module, data `{"cfg": {"mode": "b"}}`, test builtin `t.count()` added through `ConfigureBuiltins` with a capabilities file declaring it)
- **When** both engines are built and evaluated alternately on 4 threads: `data.neg.deny` with input `{"user": {}}` and `data.cfg.mode`; then `A2` is built from `A`'s inputs with data mode `"a2"`
- **Then** `A` returns `true` and `"a"`, `B` returns undefined and `"b"`, on every call; `A.DefaultRegoVersion` is `V2` and `B.DefaultRegoVersion` is `V1`
- **And** a module calling `t.count()` fails to build with `A`'s configuration (`rego_type_error` `undefined function t.count`) and builds with `B`'s
- **And** after `A2` is built, `A`'s prepared queries still return `"a"` and `A2`'s return `"a2"`
- **Cleanup** none
- **Note** `v1/sdk` `Configure` with plugin configuration is scope-gated with PAR-EMB-02

#### PAR-EMB-11 An engine leaves nothing running or reachable after use  `@PO-6 @in-process @gate`
Catalog: SDK-016, SDK-017 · Upstream: `v1/sdk` `Stop`, goroutine-leak checks in `v1/sdk` and `v1/plugins` tests · Deliverable: PG-33 · Status: Authored
- **Given** an `ActivityListener` on `OpaNet.Rego`, and a `[MethodImpl(NoInlining)]` helper that builds an engine, prepares `data.authz.allow`, runs 100 evaluations (some with `Trace = Full` and `Metrics = true`), awaits them all, and returns only `WeakReference`s to the engine and the prepared query
- **When** the helper returns and the test runs `GC.Collect()`, `GC.WaitForPendingFinalizers()`, `GC.Collect()`
- **Then** both weak references report `IsAlive = false` (no static cache, timer or thread holds the engine)
- **And** every `rego.compile` and `rego.eval` activity observed was stopped, and every evaluation task is `RanToCompletion`
- **And** `RegoEngine` and `PreparedQuery` implement neither `IDisposable` nor `IAsyncDisposable`, which the parity map records as the .NET equivalent of `sdk.Stop` (no shutdown step needed)
- **Cleanup** none

#### PAR-REL-04 A failed build or bundle read releases files and records the failure  `@PO-10 @local-fs @gate`
Catalog: SDK-018 · Upstream: `v1/sdk` `New` failure cleanup · Deliverable: PG-33 · Status: Authored
- **Given** a `TempDirFixture` with `corrupt.tar.gz` (the ASCII bytes `not a gzip`) and a bundle directory `bad/` whose `p.rego` is `package p` + `allow if {`; an `ActivityListener` and `MeterListener` on `OpaNet.Rego`
- **When** `new TarGzBundleSource(File.OpenRead(corrupt.tar.gz))` is called, then `BundleReader.Read(new DirectoryBundleSource(bad/))`, then a builder with the module `p if { x > 1 }` calls `Build()`
- **Then** they throw `RegoBundleException` (`opanet_invalid_bundle`), `RegoCompileException` (`rego_parse_error`) and `RegoCompileException` (`rego_unsafe_var_error`) respectively
- **And** immediately afterwards `File.Delete(corrupt.tar.gz)` and `Directory.Delete(bad/, recursive: true)` succeed on Windows and Linux (no handle left open)
- **And** the failed `Build()` stopped its `rego.compile` activity with error status and recorded one `opanet.compile.duration` measurement tagged `outcome=error`
- **Cleanup** `TempDirFixture` deletes the directory

## TS-15 WebAssembly

#### PAR-CMP-08 Wasm instances keep their own data and reuse memory across evaluations  `@PO-8 @in-process @gate @scope-gated`
Catalog: WASM-008, WASM-017, WASM-018, WASM-019 · Upstream: `internal/wasm/sdk/opa` (`SetData`, instance pool), `v1/test/wasm` · Deliverable: PG-32 · Status: Scope-gated (PD-4 recommends never lifting)
- **Given** `policy.wasm` built from `package x` / `allow if input.user in data.admins` with entrypoint `x/allow`, loaded twice into the PG-32 .NET Wasm host as instances A and B; A gets data `{"admins":["ann"]}`, B gets `{"admins":["bob"]}`
- **When** A's data is replaced with `{"admins":["bob"]}`, then 8 tasks per instance each evaluate 1,000 times, alternating input `{"user":"ann"}` and `{"user":"bob"}`
- **Then** after the update A returns `true` only for `bob`; B still returns `true` only for `bob` from its own data and is unaffected by A's update (no shared heap or data)
- **And** all 16,000 results equal the native `PreparedQuery` result for the same data and input, and no evaluation throws
- **And** each instance's linear-memory size after evaluation 10,000 equals its size after evaluation 1 (the heap pointer is reset per evaluation)
- **Cleanup** dispose both instances; the host reports 0 live instances

#### PAR-CMP-09 Host-provided builtins are called; missing ones fail at load  `@PO-8 @in-process @gate @scope-gated`
Catalog: WASM-010, WASM-011 · Upstream: Wasm ABI `builtins` export and `opa_builtin0..4` imports · Deliverable: PG-32 · Status: Scope-gated (PD-4 recommends never lifting)
- **Given** a Wasm build of `allow if time.now_ns() > 0` and of a module calling `acme.unknown(1)` built with a capabilities file that declares `acme.unknown`; the host is created with `EvalOptions.Now = 2026-01-01T00:00:00Z`
- **When** the first module is loaded and evaluated, then the second module is loaded
- **Then** the first module's `builtins` export lists `time.now_ns`, the host implementation is invoked exactly once, and the result is `true`, equal to native evaluation with the same clock
- **And** loading the second module fails before any evaluation with an error naming `acme.unknown` as a builtin the host does not provide; no instance is created
- **Cleanup** none

#### PAR-CMP-10 Several entrypoints in one Wasm module  `@PO-8 @local-fs @gate @scope-gated`
Catalog: WASM-012 · Upstream: `opa build -t wasm -e`, `entrypoints` export · Deliverable: PG-32 · Status: Scope-gated (PD-4 recommends never lifting)
- **Given** a policy with `allow` and `deny` rules in package `x` in `TempDirFixture`
- **When** `opanet build -t wasm -e x/allow -e x/deny -o b.tar.gz` runs and the host loads `/policy.wasm` from the tarball
- **Then** the `entrypoints` export is `{"x/allow": 0, "x/deny": 1}`, and evaluating id 0 and id 1 with input `{"user":"ann"}` returns the native values of `data.x.allow` and `data.x.deny`
- **And** asking for entrypoint `x/missing` fails with an error naming it, and the instance stays usable
- **Cleanup** `TempDirFixture` deletes the directory

#### PAR-CMP-11 Invalid modules, ABI mismatch and memory exhaustion fail cleanly  `@PO-8 @in-process @gate @scope-gated`
Catalog: WASM-014, WASM-015, WASM-016 · Upstream: `internal/wasm/sdk` (module validation, `opa_wasm_abi_version`), memory limits · Deliverable: PG-32 · Status: Scope-gated (PD-4 recommends never lifting)
- **Given** (1) the first 100 bytes of a valid `policy.wasm`; (2) a module whose `opa_wasm_abi_version` global is `2`; (3) a valid module loaded with a maximum memory of 2 pages, evaluating `x := [i | numbers.range(1, 1000000)[i]]`
- **When** each is loaded and, where loading succeeds, evaluated
- **Then** (1) fails to load with an invalid-module error and creates no instance; (2) fails with an error naming ABI version `2` and the supported major version `1`
- **And** (3) the evaluation fails with a controlled out-of-memory error (no process crash), and a new instance of the same module then evaluates `{"user":"ann"}` correctly
- **Cleanup** dispose any instance created

#### PAR-PERF-05 Wasm and native evaluation cost is measured  `@PO-8 @in-process @off-gate @scope-gated`
Catalog: WASM-020 · Upstream: `v1/test/e2e/wasm/authz` · Deliverable: PG-32 · Status: Scope-gated (PD-4 recommends never lifting)
- **Given** the PAR-ENG-05 REST-authz workload built both natively and as Wasm
- **When** a BenchmarkDotNet class in `tests/OpaNet.Benchmarks` runs each of the 6 profiles on both targets
- **Then** mean time and allocations per decision are recorded as an artifact, with no threshold (NG-8)
- **And** a `BenchmarkSmokeTests` entry of the same name runs each benchmark body once on the gate and checks the decisions
- **Cleanup** none

## TS-16 Command-line interface

#### PAR-CLI-25 `opanet run` interactive mode answers queries like the `opa run` REPL  `@PO-7 @process @ci-only @scope-gated`
Catalog: CLI-001 · Upstream: `cmd/run.go` (REPL mode), `v1/repl/repl_test.go` · Deliverable: PG-42 · Status: Scope-gated
- **Given** the CI job `parity-process` with `opanet` installed offline from `./packages` (E2E-P9-10 procedure), and a temp directory with `policy.rego` (`package example` + `allow if input.user == "alice"`) and `input.json` = `{"user": "alice"}`
- **When** `opanet run policy.rego repl.input:input.json` starts as a child process with piped stdin, and the test writes, one line at a time, `data.example.allow`, `input.user`, `x := 1 + 1`, `x`, `show`, `exit`
- **Then** stdout equals the transcript golden produced by `opa run policy.rego repl.input:input.json` 1.23.0 with the same lines (`true`, `"alice"`, `2`, and the `show` output), after replacing the banner's version line
- **And** the process exits 0 after `exit`; a second run closed with end-of-input (no `exit`) also exits 0; a line with a syntax error prints OPA's `rego_parse_error` and the session continues
- **And** no file in the temp directory is created or modified
- **Cleanup** kill the process tree if still running; delete the temp directory; on failure keep the directory and the captured streams as CI artifacts

#### PAR-CLI-26 `eval -d` loads a nested directory of Rego, JSON and YAML  `@PO-4 @in-process @local-fs @golden @gate`
Catalog: CLI-016, CLI-017 · Upstream: `v1/loader` (directory walk, data mounted at directory path, `.yaml`/`.yml` data), `cmd/eval_test.go` data loading · Deliverable: PG-18 (YAML data through `-d`) · Status: Authored
- **Given** a `TempDirFixture` with `root/a/p.rego` (`package a` + `allow if data.a.cfg.on`), `root/a/b/q.rego` (`package a.b` + `n := count(data.a.b.items)`), `root/a/cfg.json` = `{"cfg": {"on": true}}`, `root/a/b/items.yaml` = `items: [1, 2, 3]`, `root/a/c/d/extra.yml` = `k: v`, `root/top.json` = `{"t": 1}`, and `root/README.txt`
- **When** `opanet eval -d root/ '[data.a.allow, data.a.b.n, data.a.c.d.k, data.t]' --format json` runs, then `opanet eval -d root/a/b/items.yaml 'data.items'`
- **Then** the first prints `[true, 3, "v", 1]`: modules at every depth are loaded and each data file is mounted at its directory path below `root/`; the output equals the `opa eval` 1.23.0 golden for the same arguments and exits 0
- **And** the second prints `[1, 2, 3]` (a single data file mounts at `data`), equal to its golden
- **And** `README.txt` is ignored; a YAML file with a syntax error makes the command exit 1 with OPA's YAML error and print no result
- **Cleanup** `TempDirFixture` deletes the directory

## TS-17 Policy testing framework

#### PAR-TST-01 A test whose body is undefined fails  `@PO-4 @in-process @local-fs @golden @gate`
Catalog: TST-004 · Upstream: `v1/tester/runner.go` (undefined result is a failure), `cmd/test_test.go` · Deliverable: PG-19 · Status: Authored
- **Given** a `TempDirFixture` with `x_test.rego`: `package x_test` + `test_ok if true` + `test_false if false` + `test_undefined if input.missing == 1`
- **When** `opanet test .`, `opanet test -v .` and `opanet test --format json .` run
- **Then** each output equals the `opa test` 1.23.0 golden for the same arguments: `test_undefined` and `test_false` are reported `FAIL`, `test_ok` `PASS`, with the summary `PASS: 1/3` and `FAIL: 2/3`
- **And** in the JSON report both failing entries have `"fail": true` and no `error` field
- **And** every run exits 2
- **Cleanup** `TempDirFixture` deletes the directory

#### PAR-TST-02 Tests read fixture data files and run from bundles  `@PO-4 @in-process @local-fs @golden @gate`
Catalog: TST-009, TST-019 · Upstream: `cmd/test_test.go` (data and bundle loading, `-b`), `v1/tester` · Deliverable: PG-19 · Status: Authored
- **Given** a `TempDirFixture` with `policy/authz.rego` (`package authz` + `allow if input.user in data.admins`), `fixtures/data.json` = `{"admins": ["alice"]}`, `fixtures/cases/data.yaml` holding three cases keyed by name (`alice: {user: alice, want: true}`, `bob: {user: bob, want: false}`, `eve: {user: eve, want: false}`), and `tests/authz_test.rego` with `test_case[name] if { some name; c := data.cases[name]; (authz.allow with input as {"user": c.user}) == c.want }` plus `test_all if every c in data.cases { (authz.allow with input as {"user": c.user}) == c.want }`; and a bundle directory `bundle/` (`.manifest` `{"roots": ["authz", "admins"]}`) holding the same policy, `data.json` and a test in `package authz.test` (inside the roots)
- **When** `opanet test policy/ tests/ fixtures/ --format json`, `opanet test -v policy/ tests/ fixtures/`, and `opanet test -b bundle/` run; then the case for `eve` is edited to `want: true` and the first command runs again
- **Then** the first three outputs equal the `opa test` goldens: the JSON data mounts at `data`, the YAML cases at `data.cases`, `test_case` reports 3 passing sub-cases named after the cases, and the bundle run passes its test; all exit 0
- **And** after the edit exactly the `eve` sub-case and `test_all` fail, and the run exits 2
- **And** a bundle whose `data.json` lies outside its roots fails to load with `opanet_invalid_bundle` and exit 1, running no test
- **Cleanup** `TempDirFixture` deletes the directory

#### PAR-TST-03 Tests mock input, data, builtins and user functions with `with`  `@PO-4 @in-process @local-fs @golden @gate`
Catalog: TST-010, TST-011, TST-012, TST-013 · Upstream: `v1/tester`, `v1/topdown` `with` on functions (corpus `withkeyword`) · Deliverable: PG-19 · Status: Authored
- **Given** a `TempDirFixture` with `authz.rego`: `package authz` + `is_admin(u) if u in data.admins` + `allow if is_admin(input.user)` + `too_many if count(input.items) > 3`, `data.json` = `{"admins": ["alice"]}`, and `authz_test.rego` with `test_input if authz.allow with input as {"user": "alice"}`, `test_data if authz.allow with input as {"user": "bob"} with data.admins as ["bob"]`, `test_builtin if authz.too_many with input.items as [1] with count as 100`, `test_builtin_fn if authz.too_many with input.items as [1] with count as mock_count` (`mock_count(_) := 10`), `test_user_fn if authz.allow with input as {"user": "eve"} with data.authz.is_admin as mock_true` (`mock_true(_) := true`)
- **When** `opanet test -v .` runs; then a copy of the test file with every `with` clause removed runs
- **Then** the first output equals the `opa test` golden: 5 of 5 pass, exit 0
- **And** the copy without mocks reports all 5 tests as `FAIL` (each mock was what made its test pass), exit 2
- **And** a test that mocks a function with a value of the wrong arity is a compile error with OPA's `rego_type_error`, exit 1
- **Cleanup** `TempDirFixture` deletes the directory

#### PAR-TST-04 A test that runs past `--timeout` is reported as an error  `@PO-4 @in-process @gate`
Catalog: TST-018 · Upstream: `cmd/test.go` `--timeout`, `v1/tester` per-test cancellation · Deliverable: PG-19 · Status: Authored
- **Given** `CliApp` run in-process with an injected `FakeTimeProvider` and the test-only blocking builtin `test.block()` (as in E2E-P4-11), and an in-memory file view with `t_test.rego`: `test_fast if true`, `test_slow if test.block()`, `test_after if true`
- **When** `opanet test --timeout 100ms --format json .` runs and the fake time advances 100 ms once `test_slow` has entered the builtin
- **Then** `test_slow` is reported with an `error` whose code is `eval_cancel_error`, and `test_fast` and `test_after` pass (a timed-out test does not stop the run)
- **And** the exit code is 2, and the pretty output for the same run names `test_slow` under `ERROR` as the `opa test` golden does
- **And** with `--timeout 1s` the same 100 ms advance does not cancel `test_slow`; once the harness releases the builtin all 3 tests pass and the run exits 0
- **Cleanup** none

#### PAR-TST-05 Tests are isolated from each other  `@PO-4 @in-process @local-fs @gate`
Catalog: TST-022 · Upstream: `v1/tester` (each test is its own query; parallel runner) · Deliverable: PG-19 · Status: Authored
- **Given** a `TempDirFixture` with `data.json` = `{"cfg": {"enabled": true}}` and two test packages: `a_test` with `test_mock_data if data.cfg.enabled == false with data.cfg.enabled as false`, `test_mock_input if input.user == "x" with input as {"user": "x"}`, and `b_test` with `test_data_intact if data.cfg.enabled == true`, `test_no_input if not input.user`, `test_mock_data if true` (same name, other package)
- **When** `opanet test --format json .` runs 5 times with the default parallelism, then with `--parallel 1`, `--parallel 4`, and `-r 'b_test'`
- **Then** every run reports all selected tests passing (5 of 5, or 3 of 3 for `-r`), and the JSON reports are identical across runs after removing `duration` fields, ordered as `opa test` orders them
- **And** the two `test_mock_data` rules are reported separately under `data.a_test` and `data.b_test`
- **Cleanup** `TempDirFixture` deletes the directory

## TS-18 Security

#### PAR-NET-11 TLS server authentication rejects untrusted and expired certificates  `@PO-7 @process @ci-only @scope-gated`
Catalog: SEC-004, SEC-006, SEC-007 · Upstream: `v1/test/e2e/tls`, `v1/server` TLS options (`--tls-ca-cert-file`, `--authentication=tls`) · Deliverable: PG-26 · Status: Scope-gated
- **Given** the PAR-SRV common setup over HTTPS: `--addr https://127.0.0.1:0 --tls-cert-file server.pem --tls-private-key-file server-key.pem --tls-ca-cert-file ca-a.pem --authentication=tls --authorization=basic`, and a `system.authz` policy allowing `CN=my-client`
- **And** material generated at test time with `System.Security.Cryptography`, using fixed validity dates so no clock is read: CA `A`; CA `B`; a server certificate for IP SAN `127.0.0.1` signed by `A` (valid 2000-01-01 to 2999-12-31); client certificates `my-client` (A, same validity), `my-client-expired` (A, valid 2000-01-01 to 2001-01-01) and `my-client-foreign` (B, valid 2000-01-01 to 2999-12-31)
- **When** an `HttpClient` that trusts only `A` calls `GET /v1/data/x/allow` with `my-client`; a client that trusts no extra CA calls the same URL; a plain `http://` client calls the same port; then clients presenting `my-client-expired` and `my-client-foreign` call the same URL
- **Then** the first call returns 200, and the server certificate it saw has IP SAN `127.0.0.1` and issuer `A`
- **And** the client without `A` fails with `HttpRequestException` whose inner `AuthenticationException` reports `RemoteCertificateChainErrors`, and the plain-HTTP call receives no 200
- **And** the expired and foreign client certificates fail the TLS handshake (no HTTP status), the server logs one handshake error per attempt, and no access-log line for `/v1/data` is written for them
- **Cleanup** common; generated keys are deleted with the temp directory

#### PAR-SEC-02 The designer host accepts requests only from pages it served  `@PO-10 @designer-host @gate`
Catalog: SEC-009 · Upstream: `SRV-authz-basic` (server counterpart in PAR-NET-03, PAR-NET-04); OpaNet C-60, D11, `LocalRequestGuard` · Deliverable: PG-33 · Status: Authored
- **Given** `DesignerHostFactory` with default configuration (no `AllowedHosts`; loopback bind per E2E-P7-02) and a `HostWorkspace` `{ws}` whose `authz.rego` is `package authz\n` with etag `E1`
- **When** the test sends `GET /healthz` with `Host: evil.example`; then, each with `Origin: http://evil.example`, `PUT /api/v1/workspaces/{ws}/files/authz.rego` (`If-Match: E1`, body `package authz\nallow := true\n`), `DELETE` of the same file, `POST /api/v1/eval`, and a `/lsp` WebSocket upgrade; then the same PUT with the host's own origin, and once more with no `Origin` header
- **Then** the foreign `Host` gets 400, and every foreign-`Origin` request gets 403 with `code: "opanet_foreign_origin"`; the refused upgrade never opens a session (`opanet.lsp.sessions.active` records no change)
- **And** after the refused PUT and DELETE, `DiskPath/authz.rego` still holds `package authz\n` and `GET` returns etag `E1`
- **And** the same-origin PUT returns 200 and the Origin-less PUT (a non-browser client) returns 200
- **And** with `AllowedHosts=designer.lab`, `Host: designer.lab` gets 200 and `Host: 127.0.0.1` gets 400
- **Cleanup** `HostWorkspace` and `DesignerHostFactory` are disposed; `DiskPath` no longer exists
- **Relies on** `LocalRequestGuardTests`

#### PAR-NET-12 Server authorization protects policies and data from unauthorized clients  `@PO-7 @process @ci-only @scope-gated`
Catalog: SEC-010, SEC-011, SEC-012 · Upstream: `v1/server/authorizer`, `TestAuthorization*` in `v1/server/server_test.go` · Deliverable: PG-25, PG-26 · Status: Scope-gated
- **Given** the PAR-SRV common setup with `--authentication=token --authorization=basic`, a `system.authz` policy that lets token `admin-t` do anything and token `reader-t` only `GET /v1/data/**`, policy `x` = `package x\nallow := true`, and `data.cfg = {"mode": "strict"}` written by `admin-t`
- **When** `reader-t` sends `PUT /v1/policies/x` (body `package x\nallow := false`), `DELETE /v1/policies/x`, `PUT /v1/data/cfg` with `{"mode": "open"}`, `PATCH /v1/data/cfg`, `GET /v1/policies` and `GET /v1/policies/x`; then `admin-t` reads everything back
- **Then** every `reader-t` call returns 401 with `{"code": "unauthorized", "message": "request rejected by administrative policy"}` and the body contains no policy source text
- **And** `admin-t` sees `data.x.allow = true`, `data.cfg = {"mode": "strict"}` and policy `x` with its original raw text
- **And** `reader-t`'s `GET /v1/data/x/allow` returns 200 with `{"result": true}`
- **Cleanup** common

#### PAR-SEC-03 `http.send` validates the server certificate  `@PO-2 @loopback-http @gate`
Catalog: SEC-014 · Upstream: `v1/topdown/http.go` TLS options (`tls_ca_cert`, `tls_insecure_skip_verify`, `tls_client_cert`, `tls_client_key`), `v1/topdown/http_test.go` TLS tests · Deliverable: PG-12 · Status: Authored
- **Given** `LoopbackHttpFixture` serving HTTPS on `127.0.0.1:0` with a server certificate for IP SAN `127.0.0.1` signed by a test-time CA (validity 2000-01-01 to 2999-12-31), `GET /ok` returning `{"ok": true}`, and `GET /mtls` that requires a client certificate from the same CA
- **And** `AddNetBuiltins()` using the real `SocketsHttpHandler` (no stub)
- **When** policies call `http.send({"method": "get", "url": "https://127.0.0.1:<port>/ok", "raise_error": false})` with no TLS option, then with `"tls_ca_cert": <CA PEM>`, then with `"tls_insecure_skip_verify": true`; then `GET /mtls` with `tls_ca_cert` and with and without `tls_client_cert` / `tls_client_key`
- **Then** without options the result has `status_code: 0` and `error.code = "eval_http_send_network_error"`, and the fixture records no request
- **And** with `tls_ca_cert`, and separately with `tls_insecure_skip_verify`, the result is `status_code: 200` with `body: {"ok": true}`
- **And** `/mtls` returns 200 with the client certificate and fails the handshake (`status_code: 0`, network error) without it
- **And** with `raise_error` left at its default and `StrictBuiltinErrors = true`, the untrusted call fails evaluation with `eval_http_send_network_error`
- **Cleanup** the fixture disposes the server; certificates are deleted with the temp directory

#### PAR-SEC-04 `http.send` honours the capabilities `allow_net` list  `@PO-2 @in-process @golden @gate`
Catalog: SEC-020 · Upstream: capabilities `allow_net`; `v1/topdown/http.go` (`unallowed host`) · Deliverable: PG-12 · Status: Authored
- **Given** `AddNetBuiltins()` with a stub `HttpMessageHandler` that records requests and answers 200 `{}`, and three engines whose capabilities are `Opa_1_23_0` with `allow_net: ["allowed.test"]`, with `allow_net: []`, and without `allow_net`
- **When** each engine evaluates `http.send({"method": "get", "url": "http://allowed.test/x"})` and `http.send({"method": "get", "url": "http://blocked.test/x"})` with `StrictBuiltinErrors = true`
- **Then** with `["allowed.test"]` the first call returns `status_code: 200` and the second fails with `eval_builtin_error` and the message `http.send: unallowed host: blocked.test`
- **And** with `[]` both calls fail with the same kind of error, and without `allow_net` both reach the handler
- **And** the handler's recorded requests contain only allowed hosts; a blocked call never reaches it
- **And** `opanet eval --capabilities caps-allow-net.json` on the blocked call prints the same error and exits 1, equal to the `opa eval` 1.23.0 golden
- **Cleanup** none

#### PAR-BND-12 A bundle archive cannot load or write files outside its root  `@PO-5 @local-fs @gate`
Catalog: SEC-022 · Upstream: `v1/bundle` archive path handling (zip-slip / tar path traversal) · Deliverable: PG-33 · Status: Authored
- **Given** a `TempDirFixture` with hand-written archives (built with `System.Formats.Tar`, not `BundleWriter`), each holding `/.manifest` `{"roots": [""]}`, `/policy.rego` (`package p\nallow := true`) and one hostile entry per row: `../escape.rego`, `a/../../escape.rego`, `..\escape.rego`, `C:/escape.rego`, `policy.rego:ads`
- **And** one more archive with a symbolic-link entry `link -> /etc` and a hard-link entry `hard -> policy.rego`
- **When** `opanet eval -b <archive> 'data.p.allow'` runs for each archive, the same archives are added with `RegoEngineBuilder.AddBundle(new TarGzBundleSource(...))`, and the link archive is read and written back with `BundleWriter.WriteDirectory(bundle, <temp>/out)`
- **Then** each hostile row exits 1 with stderr `error: opanet_invalid_bundle: bundle file path '<entry>' is not a relative path inside the bundle`, stdout is empty, and `AddBundle` throws `RegoBundleException` with the same message
- **And** no `escape.rego` exists anywhere under the fixture's parent directory
- **And** the link entries are skipped, not followed: `data.p.allow` is `true`, and `<temp>/out` contains only `.manifest`, `policy.rego` and `data.json`, with no link
- **Cleanup** `TempDirFixture` deletes the directory; a stray `escape.rego` fails the test and is deleted
- **Relies on** `BundleTests.Read_PathEscapingTheBundleRoot_IsRejected`

#### PAR-SEC-05 Untrusted input cannot change policy semantics  `@PO-10 @in-process @local-fs @gate`
Catalog: SEC-023 · Upstream: – (input is a value, never code: `v1/rego` input handling) · Deliverable: PG-33 · Status: Authored
- **Given** one `PreparedQuery` for `data.authz.allow` over `package authz\ndefault allow := false\nallow if input.user.role == "admin"\nadmins := data.admins` with data `{"admins": ["alice"]}`, and a `MeterListener` on `opanet.compile.duration`
- **When** it is evaluated with each hostile input: `{"user": {"role": "user\" }\nallow if { true"}}`; `{"user": {"role": "user"}, "data": {"admins": ["mallory"]}}`; `{"user": {"role": ["admin"]}}`; `{"user": {"role": "ADMIN"}}`; `{"user": {"role": "admin\u0000"}}`; and a 1 MiB string of Rego source as `input.user.role`; and `opanet eval -d authz.rego -i <file> 'data.authz.allow'` runs on the same inputs written to `TempDirFixture`
- **Then** every evaluation returns `false` (`ResultSet.Allowed` is `false`) and every CLI run prints `false` and exits 0
- **And** `data.authz.admins` evaluated with the second input is `["alice"]`: an input key named `data` never reaches `data`
- **And** the compile meter records zero measurements during the evaluations: input is never parsed or compiled as Rego
- **Cleanup** `TempDirFixture` deletes the input files

#### PAR-SEC-06 Deep JSON and CPU-bound evaluations are bounded  `@PO-10 @designer-host @local-fs @gate`
Catalog: SEC-024 · Upstream: `v1/server` request decoding limits (server part is PAR-SRV-08) · Deliverable: PG-33 · Status: Authored
- **Given** `DesignerHostFactory` with a `FakeTimeProvider`, and JSON arrays nested to a chosen depth (`[[[...]]]`) written to `TempDirFixture`
- **When** `POST /api/v1/eval` is sent with an `input` that makes the whole body 256 levels deep, then 257 levels; `opanet eval -i` reads input files 512 and 513 levels deep; `RegoJson.Parse` reads 513 levels
- **Then** the designer returns 200 at depth 256 and 400 `opanet_invalid_request` at 257 (`EvalRequest.MaxJsonDepth`); the CLI evaluates depth 512 and exits 1 with stderr starting `error: ` at 513; `RegoJson.Parse` throws `JsonException`; the test process survives (no `StackOverflowException`)
- **When** the CPU-bound query `count([1 | some i in numbers.range(1, 10000); some j in numbers.range(1, 10000)])` (no cooperative builtin) is posted with `timeoutMs: 100` and the fake clock advances 100 ms
- **Then** the response is 408 `eval_cancel_error` within 10 s of wall time (polled), and `GET /healthz` answers 200 while it runs
- **And** the same query through `PreparedQuery.EvaluateAsync` with `EvalOptions.Timeout = 100 ms` on the fake clock throws `RegoEvalException` with code `eval_cancel_error`
- **Cleanup** the host is disposed; `TempDirFixture` deletes the input files

#### PAR-SEC-07 An embedding integration denies on every outcome except `true`  `@PO-10 @in-process @gate`
Catalog: SEC-027 · Upstream: `v1/rego` `ResultSet.Allowed` · Deliverable: PG-33 · Status: Authored
- **Given** a sample guard `Decide(query, input)` that returns `ResultSet.Allowed` and returns `false` on any `RegoEvalException`, and modules for `data.app.allow` per row: `allow := true`; `default allow := false`; a rule that never matches; `allow := "true"`; `allow := 1`; `allow contains 1`; two complete definitions `allow = true if input.a` and `allow = false if input.b`, all evaluated with input `{"a": true, "b": true}`
- **And** a query `data.app.r[x]` over `r := {"a": true, "b": true}`, and a test blocking builtin for a timeout row with `EvalOptions.Timeout = 100 ms` on a fake `TimeProvider`
- **When** each row is evaluated directly and through `Decide`
- **Then** `ResultSet.Allowed` is `true` only for `allow := true`; it is `false` for `false`, undefined (`IsUndefined = true`), `"true"`, `1`, the set, and the two-result query
- **And** the conflict row throws `RegoEvalException` with code `eval_conflict_error`, the timeout row throws `eval_cancel_error`, and `Decide` returns `false` for both
- **Cleanup** none

#### PAR-SEC-08 Engines and designer workspaces do not see each other's data  `@PO-10 @designer-host @gate`
Catalog: SEC-028 · Upstream: – (hosting pattern: one engine per tenant) · Deliverable: PG-33 · Status: Authored
- **Given** engines `A` and `B` built from the same module `package t\nsecret := data.tenant.secret` with data `{"tenant": {"secret": "sa"}}` and `{"tenant": {"secret": "sb"}}`; and a designer host with workspaces `{wsA}` holding `t.rego` (`package t\nsecret := "sa"`) and `{wsB}` holding `u.rego` (`package u\nsecret := "sb"`)
- **When** 128 evaluations run in parallel, alternating prepared queries of `A` and `B`, half of the `A` calls using the query `data.t.secret with data.tenant.secret as "x"`; then `POST /api/v1/eval` with `workspaceId: wsA` and query `data.u.secret`, and with `workspaceId: "../<wsB>"`
- **Then** every plain `A` call returns `"sa"`, every `with` call returns `"x"`, and every `B` call returns `"sb"`: no override leaks between calls or engines
- **And** the `wsA` eval of `data.u.secret` returns 200 with `results: []`, and the `../<wsB>` request returns 400 `opanet_invalid_path`
- **And** `GET /api/v1/workspaces/{wsA}/files` lists only `t.rego`
- **Cleanup** the workspaces and the host are disposed

#### PAR-SEC-09 Dependencies are audited for known vulnerabilities in CI  `@PO-9 @local-fs @ci-only`
Catalog: SEC-029 · Upstream: – (OPA uses govulncheck and image scanning in its release pipeline) · Deliverable: PG-40 · Status: Authored
- **Given** a CI job `dependency-audit` on `ubuntu-latest` after `dotnet restore OpaNet.sln` and `npm ci` in `web/designer`
- **When** it runs `dotnet list OpaNet.sln package --vulnerable --include-transitive --format json` and `npm audit --omit=dev --audit-level=high`
- **Then** the job fails when any package has a High or Critical advisory and prints the package id, resolved version and advisory URL; the JSON reports are uploaded as artifact `vulnerability-report`
- **And** the gate test `WorkflowGuardTests` asserts that `build.yml` and `release.yml` contain the audit step and that it is not `continue-on-error`
- **And** `Directory.Build.props` sets `NuGetAudit=true` and `NuGetAuditMode=all`, so local restores report NU1901 to NU1904 warnings
- **Cleanup** none

## TS-19 Concurrency

#### PAR-CON-03 Many queries prepared and evaluated in parallel never see another call's input  `@PO-10 @in-process @gate`
Catalog: CON-001 · Upstream: `v1/test/e2e/concurrency` (engine part), `v1/rego` concurrent `PreparedEvalQuery` use · Deliverable: PG-33 · Status: Authored
- **Given** one `RegoEngine` with data `{"roles": {"0": "admin", "1": "dev", ..., "999": "dev"}}` (every id divisible by 10 is `admin`) and module `package x` / `echo := {"id": input.id, "role": data.roles[input.id]}` / `allow if data.roles[input.id] == "admin"`
- **When** 32 tasks start at once; each calls `engine.Prepare` for `data.x.echo` (even tasks) or `data.x.allow` (odd tasks), then evaluates 1,000 times with input `{"id": "<k>"}` for its own distinct sequence of `k`
- **Then** every `echo` result equals `{"id": "<k>", "role": <data.roles[k]>}` for that call's own `k`, and every `allow` result is `true` exactly when `k` is divisible by 10 (undefined otherwise)
- **And** all 32,000 evaluations complete and none throws
- **Cleanup** none; the MSTest timeout (60 s) turns a hang into a failure

#### PAR-SRV-22 Concurrent policy and data writes on the server  `@PO-7 @process @ci-only @scope-gated`
Catalog: CON-003, CON-004 · Upstream: `v1/test/e2e/concurrency`, `v1/server` write handlers under concurrent load · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common server setup of §2.8 with policy `package x` / `v := data.d0.v` and data `/d0 = {"v": 0}`
- **When** 8 writer tasks each send 50 rounds of `PUT /v1/policies/p<i>` (own policy id, `package w<i>` / `n := <round>`) and `PUT /v1/data/d<i>` with `{"v": <round>}`, while 32 reader tasks POST `/v1/data/x/v` and `/v1/data/w<i>/n`
- **Then** every write returns 200 or 204 and every read returns 200
- **And** after the writers finish, `GET /v1/data/d<i>` returns `{"v": 49}` and `POST /v1/data/w<i>/n` returns `49` for every writer (the last write wins; none is lost)
- **And** no error is logged
- **Cleanup** common

#### PAR-CON-04 Swapping engines during evaluation never mixes policy and data  `@PO-10 @in-process @gate`
Catalog: CON-005, CON-006, CON-007 · Upstream: `v1/test/e2e/concurrency`, bundle activation under load · Deliverable: PG-33 · Status: Authored
- **Given** two in-memory bundles (`InMemoryBundleSource`) `r1` and `r2`, each with policy `package x` / `rev := {"policy": "<rev>", "data": data.meta.rev}` and data `{"meta": {"rev": "<rev>"}}`; engines E1 and E2 built with `AddBundle`; and two variants where only the data (E2d) or only the policy (E2p) differs from E1
- **When** 32 worker tasks evaluate `data.x.rev` continuously through a shared engine reference that the test swaps between E1 and E2 every 200 evaluations, for 20,000 evaluations in total; then the run repeats with E2d and with E2p
- **Then** in the E1/E2 run every result is `{"policy": "r1", "data": "r1"}` or `{"policy": "r2", "data": "r2"}`, never a mix
- **And** in the E2d and E2p runs every result equals the expected pair of the engine the evaluation started on
- **And** an evaluation started on E1 that finishes after the swap still returns E1's pair, and no evaluation throws
- **Cleanup** none

#### PAR-CP-20 Reconfiguration and decision-log delivery during evaluation  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: CON-008, CON-010 · Upstream: `v1/plugins/discovery`, `v1/plugins/logs` under load · Deliverable: PG-28, PG-29 · Status: Scope-gated
- **Given** the common server setup of §2.8 configured by a loopback discovery service, and a loopback decision-log service that records events
- **When** 32 workers POST decisions for 30 s, and after 10 s discovery publishes a configuration that adds the label `phase: two` and changes `decision_logs.reporting.min_delay_seconds`
- **Then** every decision returns 200
- **And** every decision id returned to a worker appears exactly once in the log service, and events for decisions made after the new configuration is active carry `labels.phase = "two"`
- **And** no error is logged
- **Cleanup** common; stop both loopback services

#### PAR-CON-05 The inter-query cache is safe under parallel evaluations  `@PO-10 @in-process @gate`
Catalog: CON-009 · Upstream: `v1/topdown/cache` (inter-query cache, concurrent access) · Deliverable: PG-17, PG-12 · Status: Authored
- **Given** `AddNetBuiltins()` with a stub `HttpMessageHandler` that counts requests per URL and answers `https://svc.example.test/<n>` with `{"n": <n>}` and `Cache-Control: max-age=60`, an inter-query cache of `max_size_bytes = 4096`, and a prepared query `x := http.send({"method": "get", "url": input.url, "cache": true}).body.n`
- **When** (1) each of 10 URLs is evaluated once; then 32 workers evaluate 1,000 times each over those 10 URLs; (2) 32 workers evaluate 1,000 times each over 500 distinct URLs (forcing eviction)
- **Then** in (1) the handler's total request count stays at 10 (every parallel evaluation is a cache hit)
- **And** in (2) every result equals the `n` of its own URL, the cache size sampled during the run never exceeds 4,096 bytes, and no evaluation throws
- **Cleanup** none (the cache is discarded with the engine)

#### PAR-CON-06 Write-lock contention and a stuck writer surface as timeouts, never a hang  `@PO-10 @in-process @gate`
Catalog: CON-011, CON-012 · Upstream: `v1/storage/inmem` write-lock behavior · Deliverable: PG-33 · Status: Authored
- **Given** an `InMemoryStore` and a write transaction W opened by the test
- **When** 32 reader tasks read while W is open; another task calls `BeginWrite(TimeSpan.Zero)`; the test's own flow calls `BeginWrite(TimeSpan.FromMilliseconds(100))` again while holding W (the documented non-reentrant hazard); and 16 tasks queue on `BeginWriteAsync()`
- **Then** all 32 reads complete while W is still open
- **And** both `BeginWrite` calls throw `TimeoutException` with the message "... waiting for the store write lock; another write transaction was not committed or disposed."
- **And** after W commits, the 16 queued tasks each obtain a write transaction, at most one is open at any moment (checked with an interlocked counter), and all 16 complete
- **Cleanup** dispose the store; the MSTest timeout (60 s) turns any deadlock into a failure

#### PAR-CON-07 Evaluations leave no threads or tasks behind  `@PO-10 @in-process @gate`
Catalog: CON-014 · Upstream: goroutine leak checks in `v1/test/e2e` and `v1/topdown` cancellation tests · Deliverable: PG-33 · Status: Authored
- **Given** a prepared query that calls the cancellation-aware test builtin `test.block()` (E2E-P4-11), and the process thread count recorded after one warm-up evaluation
- **When** 200 evaluations are started and cancelled through their `CancellationToken` after the builtin is entered, and 200 evaluations of a non-blocking query run to completion
- **Then** all 400 tasks are completed (200 faulted with `eval_cancel_error`, 200 successful)
- **And** within a 10 s poll, `Process.GetCurrentProcess().Threads.Count` returns to at most the baseline plus 4
- **Cleanup** none

#### PAR-NET-13 Server shutdown lets in-flight requests finish  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: CON-015 · Upstream: `v1/test/e2e/shutdown`, `v1/server` graceful shutdown · Deliverable: PG-26 · Status: Scope-gated
- **Given** the common server setup of §2.8 with `--shutdown-grace-period 5`, and a policy whose decision calls `http.send` to a loopback endpoint that holds each response until the test releases it
- **When** 8 decision requests are in flight, the test sends the platform's interrupt, then releases the loopback endpoint after 1 s
- **Then** all 8 in-flight requests complete with 200 and the correct decision
- **And** a new connection attempted after the interrupt is refused or answered 503, and the process exits with code 0 within 5 s of the interrupt
- **Cleanup** common; stop the loopback endpoint

## TS-20 Reliability and fault injection

#### PAR-REL-05 The designer host survives a kill and a graceful restart without losing saved files  `@PO-10 @process @ci-only`
Catalog: REL-001, REL-002 · Upstream: `v1/test/e2e/shutdown` (server counterpart PAR-NET-08), bundle persistence (server counterpart PAR-CP-04) · Deliverable: PG-38 · Status: Authored
- **Given** the host published with `dotnet publish src/OpaNet.Designer.Host -c Release -p:BuildDesigner=true -o artifacts/designer-host`, started as a child process with `--urls http://127.0.0.1:0 --Workspace:Root <temp>/ws`; the address is read from the "Now listening on" log line and readiness is polled on `GET /healthz` (60 s limit)
- **When** the test PUTs `a.rego`, `b.rego`, `c.rego` (etags `Ea`, `Eb`, `Ec`), opens a `/lsp` session, posts `/api/v1/eval` with `count([1 | some i in numbers.range(1, 3000); some j in numbers.range(1, 3000)])` and `timeoutMs: 30000`, and sends the platform interrupt (SIGTERM on Linux, a console Ctrl+C event on Windows) after the request body is sent
- **Then** the in-flight eval returns 200 with `results[0] = 9000000`, the `/lsp` socket is closed with status 1001, new connections are refused, and the process exits with code 0 within 35 s
- **When** the host is started again on the same root, `d.rego` is PUT (201, etag `Ed`), the process tree is killed (`Process.Kill(entireProcessTree: true)`) right after the 201 arrives, and the host is started once more
- **Then** after each restart `GET /healthz` is 200 and `GET /api/v1/workspaces/{ws}/files` lists exactly `a.rego`, `b.rego`, `c.rego`, `d.rego` with etags `Ea`, `Eb`, `Ec`, `Ed`, and no temporary file
- **And** a new `/lsp` client completes `initialize` (the browser's replay of unsaved buffers is E2E-P8-02)
- **Cleanup** kill the process tree if still running; delete the temp directory; on failure keep the host logs and the workspace root as CI artifacts

#### PAR-CP-21 Bundle-service outages and bad responses never replace the active bundle  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: REL-004, REL-014 · Upstream: `v1/plugins/bundle`, `v1/download` (polling delays and backoff) · Deliverable: PG-29 · Status: Scope-gated
- **Given** PAR-CP-01's setup with `polling.min_delay_seconds=1` and `max_delay_seconds=4`, a loopback bundle service with scripted responses that records request times, and revision `r1` active with `data.x.allow = true`
- **When** the service is, in turn: stopped (connection refused); started answering 500, 503, then 429 with `Retry-After: 1`; answering 200 with a body that is not gzip; a truncated `.tar.gz`; a tarball whose `.manifest` is invalid JSON; an HTML page with status 200; and finally a valid revision `r2` with `allow = false`
- **Then** during every failure `POST /v1/data/x/allow` keeps returning `true`, `/health?bundles` stays 200, and the JSON log has one upstream bundle-download or bundle-activation error entry per failed attempt
- **And** the recorded request times show gaps between 1 s and 4 s that grow across consecutive failures, never shorter than `min_delay_seconds`
- **And** no invalid body is activated; after `r2` is served the decision becomes `false` within 4 s (polled)
- **Cleanup** common; stop the bundle service

#### PAR-CP-22 Discovery outages and invalid discovery configs keep the last good configuration  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: REL-005 · Upstream: `v1/plugins/discovery` · Deliverable: PG-29 · Status: Scope-gated
- **Given** PAR-CP-06's setup: a discovery bundle whose config enables bundle `b` (revision `r1`) and console decision logs, both active
- **When** the discovery service is stopped; then answers 503; then serves a discovery bundle whose config is invalid (`bundles.b.resource` is a number); then serves a valid config that adds `labels.env = "test"`
- **Then** while discovery is down or failing, decisions keep coming from `r1` and each decision is still written to the console decision log
- **And** the invalid config is rejected with upstream's error in the log, and `GET /v1/config` is unchanged
- **And** the valid config applies without a restart: `/v1/config` shows `labels.env = "test"` and the next decision-log entry carries that label
- **Cleanup** common; stop the discovery service

#### PAR-OBS-21 Decision-log and status services being down never blocks decisions  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: REL-006, REL-007 · Upstream: `v1/plugins/logs` (event buffer limits), `v1/plugins/status` · Deliverable: PG-28 · Status: Scope-gated
- **Given** the common setup with `decision_logs.service=logsvc`, `decision_logs.reporting.buffer_type=event`, `buffer_size_limit_events=5`, `status.service=statussvc`, and loopback services `logsvc` and `statussvc` that answer 503 until the test tells them to recover
- **When** 10 decisions are made, an upload cycle runs, both services recover, and one more upload cycle runs
- **Then** all 10 decisions return 200 with correct results while both services are down, and `/health` stays 200
- **And** after recovery `logsvc` receives exactly the 5 newest decision events (the 6th to 10th `decision_id`s), and the next status report counts 5 dropped events under upstream's decision-log metric name
- **And** while `statussvc` was down the log has upstream's status-upload error, and after recovery it receives a status report with the active bundle revision
- **Cleanup** common; stop both services

#### PAR-REL-06 Transient DNS and network failures are reported and not remembered  `@PO-2 @in-process @gate`
Catalog: REL-008, REL-011 · Upstream: `v1/topdown/net.go` (`net.lookup_ip_addr`), `v1/topdown/http.go` (`eval_http_send_network_error`) · Deliverable: PG-11, PG-12 · Status: Authored
- **Given** `AddNetBuiltins()` with a fake `IDnsResolver` that throws `SocketException(HostNotFound)` on its first 2 calls and then returns `10.0.0.1`, and a stub `HttpMessageHandler` that throws `HttpRequestException` (inner `SocketException(HostNotFound)`) on its first call and then answers 200 `{"ok": true}` with `Cache-Control: max-age=60`
- **When** `net.lookup_ip_addr("svc.example.test")` is evaluated three times on one engine (non-strict, then `StrictBuiltinErrors = true`, then non-strict), and `http.send({"method": "get", "url": "http://svc.example.test/x", "raise_error": false, "cache": true})` is evaluated twice
- **Then** the first lookup is undefined, the second fails with `eval_builtin_error` carrying upstream's lookup-failure text, and the third returns `{"10.0.0.1"}`: the failure is not cached across evaluations
- **And** the first `http.send` returns `status_code: 0` with `error.code = "eval_http_send_network_error"`, the second returns `status_code: 200` with `body: {"ok": true}`, and the handler saw 2 requests (the failure was not cached)
- **Cleanup** none

#### PAR-REL-07 Network-free decisions are untouched by a partition; network builtins fail as strictness says  `@PO-2 @in-process @gate`
Catalog: REL-009, REL-023 · Upstream: `v1/topdown/http.go` (`raise_error`), strict builtin errors (TD-builtin-errors) · Deliverable: PG-12 · Status: Authored
- **Given** `AddNetBuiltins()` with an `HttpMessageHandler` and an `IDnsResolver` that throw on every call and count calls, and the module `package p\nlocal_ok if input.user == "alice"\nremote := http.send({"method": "get", "url": "http://svc.test/x"}).status_code\nremote_soft := http.send({"method": "get", "url": "http://svc.test/x", "raise_error": false}).status_code`
- **When** `data.p.local_ok` is evaluated 1,000 times with `{"user": "alice"}`; then `data.p.remote` and `data.p.remote_soft` with `StrictBuiltinErrors` false and then true; then `net.lookup_ip_addr("svc.test")` in both modes
- **Then** every `local_ok` evaluation is `true` and both call counters stay at 0 during them
- **And** `remote` is undefined when non-strict and fails with `eval_http_send_network_error` when strict
- **And** `remote_soft` is `0` in both modes, because `raise_error: false` turns the failure into a value
- **And** `net.lookup_ip_addr` is undefined when non-strict and fails with `eval_builtin_error` when strict, as PAR-BI-10 states
- **Cleanup** none

#### PAR-REL-08 Deadlines bound slow outbound calls  `@PO-2 @in-process @gate`
Catalog: REL-010 · Upstream: `http.send` `timeout` option; evaluation deadline · Deliverable: PG-12 · Status: Authored
- **Given** `AddNetBuiltins()` with a stub handler that completes only when its `CancellationToken` fires, and one `FakeTimeProvider` driving both the `http.send` timeout and `EvalOptions.Timeout`
- **When** `http.send({"method": "get", "url": "http://slow.test/", "timeout": "100ms", "raise_error": false})` is evaluated and fake time advances 100 ms; then the same call with `"timeout": "5s"` runs under `EvalOptions.Timeout = 1 s` and fake time advances 1 s
- **Then** the first returns `status_code: 0` with `error.code = "eval_http_send_network_error"` and a message naming the timeout, within 10 s of wall time
- **And** the second throws `RegoEvalException` with code `eval_cancel_error` after 1 s of fake time: the evaluation deadline cuts the longer builtin timeout
- **And** in both cases the handler saw its token cancelled, so no request is left running
- **Cleanup** none

#### PAR-REL-09 HTTP 429 and 5xx answers are values, are not cached, and only transport errors are retried  `@PO-2 @in-process @gate`
Catalog: REL-012, REL-013 · Upstream: `v1/topdown/http.go` (`max_retry_attempts`, cacheable status codes) · Deliverable: PG-12, PG-17 · Status: Authored
- **Given** `AddNetBuiltins()` with a stub handler scripted per path: `/rl` answers 429 with `Retry-After: 1`; `/e500` and `/e503` answer 500 and 503; all three send `Cache-Control: max-age=60`; `/flaky` throws `HttpRequestException` twice and then answers 200; plus an inter-query cache and a `FakeTimeProvider` for retry waits
- **When** `/rl`, `/e500` and `/e503` are each requested twice with `"cache": true`; then `/flaky` with `"max_retry_attempts": 2` while the test advances fake time through each retry wait; then `/flaky` again (reset) with `"max_retry_attempts": 1, "raise_error": false`
- **Then** the first three calls return `status_code` 429, 500 and 503 with no evaluation error, and the handler saw exactly 2 requests for each path: these answers are neither cached nor retried
- **And** `/flaky` with 2 retries returns `status_code: 200` after 3 handler calls, with the waits taken from the fake clock (the run takes under 5 s of wall time)
- **And** `/flaky` with 1 retry returns `status_code: 0` with `eval_http_send_network_error` after 2 handler calls
- **Cleanup** none

#### PAR-REL-10 File-system write failures are explicit and leave existing files intact  `@PO-4 @local-fs @designer-host @gate`
Catalog: REL-015, REL-016 · Upstream: `cmd/fmt.go`, `cmd/build.go` write errors · Deliverable: PG-33 · Status: Authored
- **Given** a `TempDirFixture` with `bundle/` (one policy), a read-only file `ro.rego` = `package p\nallow   :=  true\n` and a read-only directory `ro-dir/` (Linux `chmod 0444` / `0555`; Windows read-only attribute and a deny-write ACL), and a designer `HostWorkspace` `{ws}` with `a.rego` saved (etag `E1`) whose `DiskPath` is then made read-only
- **When** `opanet fmt -w ro.rego`, `opanet build -b bundle/ -o ro-dir/b.tar.gz`, and on Linux `opanet build -b bundle/ -o /dev/full` run; and `PUT /api/v1/workspaces/{ws}/files/a.rego` is sent with `If-Match: E1`
- **Then** each command exits 1 with stderr starting `error: ` that names the path and the OS reason (access denied; "No space left on device" for `/dev/full`), and stdout is empty
- **And** `ro.rego` keeps its original bytes and `ro-dir/` stays empty
- **And** the PUT returns a 5xx status, `GET` still returns etag `E1`, `DiskPath` holds no temporary file, and the host logs one error naming the path
- **And** after permissions are restored the same PUT returns 200
- **Cleanup** restore permissions, then `TempDirFixture` and `HostWorkspace` delete their directories; a failed delete fails the test and prints the path

#### PAR-REL-11 Memory exhaustion fails closed  `@PO-4 @process @ci-only`
Catalog: REL-017 · Upstream: – · Deliverable: PG-33 · Status: Authored
- **Given** the CI job `parity-process`, the packed `opanet` tool installed offline (E2E-P9-10 procedure), `DOTNET_GCHeapHardLimit=0x8000000` (128 MiB) in the child environment, `big.rego` = `package big\nallow if count([x | some x in numbers.range(1, 200000000)]) > 0`, and the benchmark `authz.rego` with `admin.json` = `{"user": {"admin": true}}`
- **When** `opanet eval -d big.rego 'data.big.allow' --format json` runs, then `opanet eval -d authz.rego -i admin.json 'data.authz.allow'` runs 100 times under the same limit
- **Then** the first run exits non-zero, its stdout contains no `"value": true`, and stderr reports an out-of-memory condition
- **And** all 100 authz runs print the value `true` and exit 0
- **Cleanup** delete the tool path and temp directory; on failure keep stdout and stderr as CI artifacts

#### PAR-PERF-06 Under CPU saturation decisions stay correct; latency is recorded, not judged  `@PO-10 @in-process @off-gate`
Catalog: REL-018 · Upstream: – (OpaNet has no latency SLO, NG-8) · Deliverable: PG-39 · Status: Authored
- **Given** the benchmark policy set prepared once (`PolicySet.BuildEngine()`), and `2 × Environment.ProcessorCount` background threads spinning in busy loops
- **When** `4 × ProcessorCount` tasks each evaluate `data.authz.allow` 10,000 times, alternating the admin and suspended inputs, once without and once with the background load
- **Then** every admin evaluation returns `true`, every suspended evaluation is undefined, and no evaluation throws
- **And** p50, p95 and p99 latency and throughput for both runs, with processor count, OS and runtime version, are written to `artifacts/benchmarks/cpu-saturation.json`; no threshold is asserted
- **Cleanup** stop the background threads; a thread still running after 5 s fails the run

#### PAR-DES-04 Designer host configuration is validated at startup and on live reload  `@PO-10 @designer-host @local-fs @gate`
Catalog: REL-019, REL-020 · Upstream: `v1/config` validation, `cmd/run` startup errors (server counterpart PAR-CP-09) · Deliverable: PG-38 · Status: Authored
- **Given** `DesignerHostFactory` whose content root is a `TempDirFixture` holding `appsettings.json` (reload on change), and invalid startup rows: `Designer:MaxEvalTimeoutMs=0`; `Designer:DefaultEvalTimeoutMs=60000` with `MaxEvalTimeoutMs=30000`; `Designer:MaxRequestBodyBytes=-1`; `Designer:EvalEnabled=maybe`
- **When** the host is started with each row
- **Then** startup fails with `OptionsValidationException` whose message names the key and the rule (for example `Designer:DefaultEvalTimeoutMs must not exceed Designer:MaxEvalTimeoutMs`), and no endpoint answers
- **When** a host started with valid settings has `appsettings.json` rewritten with `"EvalEnabled": "maybe"`, and later with `"EvalEnabled": false`
- **Then** after the invalid edit `POST /api/v1/eval` still returns 200 and the log has one warning naming `Designer:EvalEnabled` (the last valid value is kept); after the valid edit eval returns 503 `opanet_eval_disabled` (polled, 10 s)
- **And** for the CLI, `opanet eval --capabilities broken.json '1'` exits 2 with `capabilities file 'broken.json' is invalid: ...`, and `--rego-version 0` exits 2 with `opanet_invalid_rego_version`
- **Cleanup** dispose the host; `TempDirFixture` deletes the content root

#### PAR-REL-12 `http.send` rejects expired and not-yet-valid server certificates  `@PO-2 @loopback-http @gate`
Catalog: REL-021 · Upstream: `v1/topdown/http.go` TLS verification (server-side client-certificate expiry is PAR-NET-11, scope-gated) · Deliverable: PG-12 · Status: Authored
- **Given** `LoopbackHttpFixture` on HTTPS `127.0.0.1:0`, restarted per row with a server certificate from one test-time CA: valid 2000-01-01 to 2999-12-31; expired 2000-01-01 to 2001-01-01; not yet valid 2990-01-01 to 2999-12-31 (fixed dates, so the test reads no clock); `AddNetBuiltins()` with the real handler
- **When** `http.send({"method": "get", "url": "https://127.0.0.1:<port>/ok", "raise_error": false, "tls_ca_cert": <CA PEM>})` is evaluated against each certificate, then against the expired one with `"tls_insecure_skip_verify": true`
- **Then** the valid certificate gives `status_code: 200`; the expired and the not-yet-valid ones give `status_code: 0` with `error.code = "eval_http_send_network_error"`, and the fixture records no request for them
- **And** `tls_insecure_skip_verify` is the only bypass: with it the expired certificate gives 200
- **Cleanup** the fixture disposes the server; certificates are deleted with the temp directory

#### PAR-REL-13 Wall-clock jumps change time builtins but not deadlines  `@PO-2 @in-process @gate`
Catalog: REL-022 · Upstream: `time.now_ns` (one value per query), evaluation cancellation · Deliverable: PG-08, PG-10 · Status: Authored
- **Given** an engine with `AddCryptoBuiltins()`, a scripted `IClock` returning 2026-03-08T02:00:00Z, then 2026-03-08T01:00:00Z (one hour back), then 2026-03-08T03:00:00Z; a `FakeTimeProvider` for deadlines that the test never advances; `EvalOptions.Timeout = 1 s`; and an HS256 token with `exp` = 2026-03-08T01:30:00Z
- **When** `[time.now_ns(), time.now_ns(), io.jwt.decode_verify(<token>, {"secret": "<key>"})[0]]` is evaluated three times
- **Then** each evaluation's two `time.now_ns()` values are equal and match that evaluation's clock reading (02:00, 01:00, 03:00 in nanoseconds): the backwards jump is visible and nothing is cached across evaluations
- **And** the `decode_verify` valid flag is `false`, `true`, `false` in turn
- **And** no evaluation is cancelled: deadlines follow the monotonic `TimeProvider`, not the wall clock
- **Cleanup** none

#### PAR-REL-14 A cancellation storm leaves no work running  `@PO-10 @in-process @designer-host @gate`
Catalog: REL-024 · Upstream: evaluation cancellation (`v1/topdown/cancel.go`) · Deliverable: PG-33 · Status: Authored
- **Given** a test builtin `test.block()` registered with `ConfigureBuiltins` that waits on `BuiltinContext.CancellationToken` and counts active calls; one `PreparedQuery` calling it; the thread-pool minimum raised to 256 for the test; and a designer host with the same builtin
- **When** 200 `EvaluateAsync` calls start, the test polls until the active count is 200 and then cancels all their tokens at once; then 50 `POST /api/v1/eval` requests calling `test.block()` start and their clients abort them
- **Then** all 200 tasks finish within 10 s (polled), each with `RegoEvalException` code `eval_cancel_error`, the active count returns to 0, and `opanet.eval.duration` records 200 measurements tagged `outcome=cancelled`
- **And** after the aborted requests the host's active count returns to 0 within 10 s, `GET /healthz` is 200 and a following ordinary eval returns 200
- **And** weak references to the 200 input values are all collected after `GC.Collect()`: no cancelled evaluation keeps its state alive
- **Cleanup** dispose the host; restore the thread-pool minimum

#### PAR-PERF-07 Seven-day designer host soak  `@PO-10 @process @off-gate`
Catalog: REL-025 · Upstream: – · Deliverable: PG-39 · Status: Authored
- **Given** the published designer host as a child process on `127.0.0.1:0` with `Workspace:Root` in a temp directory, and a manual soak driver with a duration parameter (default 7 days; 1 hour for a smoke run)
- **When** the driver loops: every second one `/api/v1/eval` of the benchmark authz policy (admin and suspended inputs alternately); every 10 s one `/lsp` session that sends `initialize`, `didOpen`, 20 `didChange`, `rego/blockModel` and closes; every minute one workspace PUT and GET
- **Then** every decision is correct (`true` or undefined) and every LSP request succeeds; one wrong decision or 5xx stops and fails the run
- **And** every minute the driver records working set, GC heap size, gen-2 collection count, handle count, thread count and `opanet.lsp.sessions.active` in `soak.csv`, and the report states the linear trend per day; no growth budget is enforced (NG-8) and a person reviews the trend
- **And** `opanet.lsp.sessions.active` is 0 when the driver stops
- **Cleanup** stop the host (interrupt, then kill after 10 s); keep `soak.csv` and the logs

## TS-21 High availability

#### PAR-SRV-23 Server replicas behind a balancer survive termination, scaling and a full outage  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: HA-001, HA-002, HA-003, HA-004, HA-005, HA-006, HA-016 · Upstream: no upstream test (deployment guidance only); behavior from `v1/plugins/bundle`, `/health?bundles`, shutdown periods · Deliverable: PG-25, PG-26, PG-29 · Status: Scope-gated
- **Given** three `OpaNet.Server` processes, each started per the PAR-SRV common setup with the same config (bundle `b`, revision `r1`, from one loopback bundle service, `--shutdown-wait-period 2`); a round-robin proxy inside the test on `127.0.0.1:0` that checks `/health?bundles` on each backend every 500 ms and drops failing ones; and a load driver sending 50 `POST /v1/data/x/allow` per second with an input whose expected decision is `true`
- **When** the driver runs for 10 s; replica 2's process tree is killed; after 10 s replica 2 is started again; replicas 4 and 5 are added; replicas 4 and 5 are sent the platform interrupt; then every replica is killed and restarted with the bundle service up; finally every replica is restarted with the bundle service down and `persist: true`
- **Then** while three replicas are healthy each serves at least 20% of requests (proxy counters)
- **And** no response carries a wrong decision; failed requests are connection errors to the killed replica only, and they stop within 1 s of the kill (two health-check periods); the interrupted replicas cause no failed request
- **And** a restarted or added replica receives traffic only after its `/health?bundles` is 200, and then answers `true`
- **And** after the full outage every replica serves `r1` decisions again; with persistence they do so with the bundle service down
- **Cleanup** kill every server process tree; stop the proxy and the bundle service; delete the temp directories; on failure keep all server logs and proxy counters as CI artifacts

#### PAR-BND-13 Every engine that loads the same bundle makes the same decisions  `@PO-5 @in-process @local-fs @gate`
Catalog: HA-007, HA-010 · Upstream: – (bundle determinism; OPA replicas fed one bundle) · Deliverable: PG-33 · Status: Authored
- **Given** `b.tar.gz` built by `opanet build -b bundle/ -o b.tar.gz` in `TempDirFixture` from the benchmark policy set (`authz`, `rbac`, `inventory`, manifest revision `r1`), and 200 inputs generated from committed seed 42
- **When** three engines are built independently, each with `AddBundle(new TarGzBundleSource(File.OpenRead("b.tar.gz")))`, and each evaluates `data` for all 200 inputs: engine 1 sequentially, engine 2 from 16 parallel tasks, engine 3 in reverse input order
- **Then** for every input the canonical JSON of the result is byte-identical across the three engines
- **And** a second `opanet build` of the same directory produces an archive with the same SHA-256, so replicas fed from either build agree
- **Cleanup** `TempDirFixture` deletes the bundle and inputs
- **Relies on** E2E-P5-02 (deterministic writer), E2E-P4-05 (thread safety)

#### PAR-CP-23 A server fleet converges on a new revision, exposes stragglers, and rides out a control-plane outage  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: HA-008, HA-009, HA-014 · Upstream: `v1/plugins/bundle` polling, `v1/plugins/status`, `?provenance` · Deliverable: PG-28, PG-29 · Status: Scope-gated
- **Given** three servers (PAR-SRV common setup) with `polling.min_delay_seconds=1`, `max_delay_seconds=3` and `status.console=true`, all on revision `r1`; replicas 1 and 2 poll bundle service `S1`, replica 3 polls `S2`, which the test can freeze
- **When** `S1` and `S2` publish `r2` while `S2` is frozen at `r1`, and the test polls every replica's `POST /v1/data/x?provenance` every 250 ms
- **Then** replicas 1 and 2 report `provenance.bundles.b.revision = "r2"` within 4 s, and each replica's convergence time is written to `convergence.json`
- **And** replica 3 keeps reporting `r1` in provenance and in its console status report, so a fleet check comparing revisions flags it as the only straggler
- **When** both services are stopped for 60 s and then `S2` is unfrozen and both restart
- **Then** during the outage every replica answers with its last revision and `/health` stays 200, and afterwards all three report `r2` within 4 s
- **Cleanup** kill the server processes; stop `S1` and `S2`; keep the logs and `convergence.json` as CI artifacts

#### PAR-EMB-12 Swapping engines under load is atomic, forward and back  `@PO-6 @in-process @gate`
Catalog: HA-011, HA-012 · Upstream: – (embedding pattern; upstream `v1/sdk` swaps compiled policies on bundle activation) · Deliverable: PG-33 · Status: Authored
- **Given** engine `E1` from `package p\nallow if input.level >= 1\ndecision := {"rev": "r1", "allow": allow}` with `default allow := false`, engine `E2` from the same text with `>= 2` and `"r2"`, and a holder that swaps the current `PreparedQuery` for `data.p.decision` with `Volatile.Write` and stamps each evaluation with a sequence number
- **When** 16 tasks evaluate continuously with input `{"level": 1}`; the test swaps `E1` to `E2` (upgrade), waits for 1,000 more completed evaluations, then swaps back to `E1` (rollback), and stops after 1,000 more
- **Then** every result is exactly `{"rev": "r1", "allow": true}` or `{"rev": "r2", "allow": false}`: never a mix and never an error
- **And** every evaluation that started after a swap returned uses the new engine's revision
- **And** evaluations in flight on the old engine during a swap complete with the old engine's result, because an engine stays valid while referenced
- **And** building `E2` while `E1` serves changes no `E1` result: engines share no mutable state
- **Cleanup** none

## TS-22 Performance

#### PAR-PERF-08 Baseline benchmarks report percentiles, throughput and allocations  `@PO-10 @in-process @ci-only`
Catalog: PERF-001, PERF-009, PERF-010 · Upstream: `opa bench`; `v1/rego` eval benchmarks · Deliverable: PG-39 · Status: Authored
- **Given** `tests/OpaNet.Benchmarks` `PolicyBenchmarks` (`CompilePolicySet`, `AuthzAdminAllowed`, `AuthzSuspendedUndefined`, `RbacGrantAllowed`, `InventoryPackage`) with a BenchmarkDotNet config that adds `StatisticColumn.P50`, `P95`, `P99` and `Op/s` to the existing `[MemoryDiagnoser]` columns
- **When** the `benchmarks` CI job runs `dotnet run -c Release --project tests/OpaNet.Benchmarks -- --filter '*' --job short --exporters json --artifacts artifacts/benchmarks`
- **Then** the `benchmark-results` artifact has, for every benchmark, Mean, P50, P95, P99, Op/s, Gen0 and Allocated, plus the environment block (CPU, OS, .NET runtime) and the `nbgv` version
- **And** `AuthzAdminAllowed` times a warm prepared query (compilation happens in `[GlobalSetup]`), and `CompilePolicySet` times parse, compile and type-check of the whole set
- **And** the job writes a Markdown table of those columns to the GitHub job summary; nothing is compared with a budget and the job stays `continue-on-error`
- **Cleanup** none
- **Relies on** E2E-P9-12

#### PAR-PERF-09 Engine benchmark matrix: complex policy, prepared versus unprepared, indexed versus unindexed  `@PO-10 @in-process @ci-only`
Catalog: PERF-002, PERF-003, PERF-004 · Upstream: `v1/rego` and `v1/topdown` benchmarks (prepared eval, rule indexing) · Deliverable: PG-39 · Status: Authored
- **Given** new benchmarks: `RestAuthzWorkload` (the PAR-ENG-05 REST-authz policy and its 6 input profiles); `PrepareAndEvaluate` (`engine.Prepare("data.authz.allow")` and one evaluation per operation, compared with `AuthzAdminAllowed`); `Indexed1000` (1,000 rules `allow if input.id == "<n>"`) and `Unindexed1000` (1,000 rules `allow if lower(input.id) == "<n>"`, which the index cannot narrow)
- **When** the `benchmarks` job runs them with the PAR-PERF-08 columns
- **Then** the report lists all four with P50, P95, P99 and Allocated, and the job summary prints the ratios `PrepareAndEvaluate / AuthzAdminAllowed` and `Unindexed1000 / Indexed1000`; no ratio is compared with a threshold (NG-8)
- **And** the gate smoke tests assert: `RestAuthzWorkload` returns PAR-ENG-05's expected decision for each profile; both 1,000-rule benchmarks return `true` for `input.id = "742"`; a `Full` trace of `Indexed1000` reports 1 candidate rule in its `Index` event and `Unindexed1000` reports 1,000
- **Cleanup** none

#### PAR-PERF-10 Server, logging, metrics, download, partial-eval and Wasm overheads  `@PO-7 @PO-8 @process @ci-only @scope-gated`
Catalog: PERF-005, PERF-006, PERF-011, PERF-012, PERF-018, PERF-020 · Upstream: `opa bench --e2e`, `v1/test/e2e/authz` timings, Wasm SDK benchmarks · Deliverable: PG-24, PG-25, PG-27, PG-28, PG-29, PG-32 · Status: Scope-gated
- **Given** the lifted areas: `OpaNet.Server` (PG-25) on `127.0.0.1:0`, decision logs (PG-28), Prometheus `/metrics` (PG-27), bundle polling from a loopback service (PG-29), partial evaluation (PG-24) and, only if PD-4 is reversed, a Wasm target (PG-32); and the benchmark policy set
- **When** the same queries run as pairs: REST `POST /v1/data/authz/allow` against an in-process `PreparedQuery`; decision logs off, console, and remote to a loopback service; `/metrics` scraped every second and not scraped; download plus activation of 1 MiB and 10 MiB bundles; `Partial` plus residual evaluation against full evaluation; Wasm against native
- **Then** each pair's P50, P95, P99, throughput and allocated bytes are written to `artifacts/benchmarks/server-overheads.json` with the environment block
- **And** every timed decision equals the in-process decision for the same input; a wrong decision fails the run
- **And** no number is compared with a threshold
- **Cleanup** the PAR-SRV common cleanup; stop the loopback services

#### PAR-PERF-11 Cold start and first query  `@PO-4 @process @ci-only`
Catalog: PERF-007, PERF-008 · Upstream: `opa eval` process start; first-evaluation cost in `v1/rego` · Deliverable: PG-39 · Status: Authored
- **Given** the packed `opanet` tool installed offline (E2E-P9-10 procedure), the published designer host, and BenchmarkDotNet benchmarks `ColdBuildAndFirstEval` and `SecondEval` under `RunStrategy.ColdStart` with 10 launches
- **When** the `benchmarks` job runs `opanet eval -d authz.rego -i admin.json 'data.authz.allow'` 20 times, timing process start to exit; starts the designer host 10 times, timing start to the first 200 from `GET /healthz` (polled every 50 ms); and runs the two cold-start benchmarks
- **Then** P50, P95 and maximum of each measurement are written to `artifacts/benchmarks/cold-start.json` with OS, CPU and runtime
- **And** every `opanet eval` run prints `true` and exits 0, and every host start answers `/healthz` with `opaCapabilities: "1.23.0"`
- **And** both cold-start benchmarks return `Allowed = true`, and the job summary shows the first-to-second evaluation ratio; no threshold
- **Cleanup** kill any host still running; delete the tool path

#### PAR-PERF-12 Bundle activation and large data loading  `@PO-5 @in-process @ci-only`
Catalog: PERF-013, PERF-014 · Upstream: bundle activation and data loading benchmarks in `v1/bundle`, `v1/storage/inmem` · Deliverable: PG-39 · Status: Authored
- **Given** bundles generated in `[GlobalSetup]` from seed 42 with `data.json` of 1 MiB and 10 MiB (users with roles) and 10 or 100 modules, written to `.tar.gz` by `BundleWriter`; a 100 MiB variant selectable only by an explicit `--filter *Large*` run
- **When** `ActivateBundle` (open `TarGzBundleSource`, `AddBundle`, `Build`, first `Prepare`) and `LoadData` (`RegoJson.Parse`, `AddData`, `Build`) run with `[Params]` over the sizes
- **Then** the report shows time, allocated bytes and GC counts per size, and the results JSON adds `Process.PeakWorkingSet64` per size
- **And** the gate smoke test runs the 1 MiB variant and asserts `data.users.u42.roles` equals the generated value; no number is compared with a threshold (NG-8)
- **Cleanup** generated bundles live in the BenchmarkDotNet artifacts directory and are deleted after the run

#### PAR-PERF-13 Cost of frequent policy and data updates  `@PO-10 @in-process @ci-only`
Catalog: PERF-015, PERF-016 · Upstream: `PUT /v1/policies`, `PUT /v1/data` throughput (server writes are scope-gated) · Deliverable: PG-39 · Status: Authored
- **Given** OpaNet's update model, a rebuild-and-swap of an immutable engine (STO-iface Differs), over a set of 100 modules and 10 MiB of data
- **When** `RebuildAfterPolicyChange` (one module's text changed, full `Build`) and `RebuildAfterDataChange` (one key changed, `AddData`, `Build`) run; and an in-process language-server driver sends 100 `didChange` notifications 10 ms apart
- **Then** the report shows time and allocated bytes per rebuild and the implied updates per second; for the language server, the time from the last `didChange` to the final `publishDiagnostics` and the number of compilations actually run
- **And** the gate smoke tests assert that each rebuilt engine returns the updated decision, and the final diagnostics belong to the last document version; no threshold (NG-8)
- **Cleanup** none

#### PAR-PERF-14 Throughput under concurrent queries  `@PO-10 @in-process @ci-only`
Catalog: PERF-017 · Upstream: `v1/test/e2e/concurrency`, parallel `opa bench` · Deliverable: PG-39 · Status: Authored
- **Given** one `PreparedQuery` per policy-set query and `[Params(1, 2, 4, 8, 16, 32, 64)] Parallelism`
- **When** `ConcurrentAuthz` runs `Parallelism` tasks of 1,000 evaluations each per operation, and a designer-host variant posts `/api/v1/eval` over loopback from `Parallelism` clients
- **Then** throughput and P50, P95, P99 per level are reported with the processor count
- **And** every decision is checked inside the benchmark; one wrong decision throws and marks the run failed; timings have no threshold (NG-8), and the gate smoke test `ConcurrentAuthz` runs `Parallelism = 4` once
- **Cleanup** the designer-host variant disposes its host

#### PAR-PERF-15 Telemetry listener overhead  `@PO-10 @in-process @ci-only`
Catalog: PERF-019 · Upstream: OpenTelemetry tracing overhead in the server · Deliverable: PG-39 · Status: Authored
- **Given** `AuthzAdminAllowed` in three variants: no listener; an `ActivityListener` sampling `AllDataAndRecorded` on the engine's `ActivitySource` plus a `MeterListener` on the `opanet.*` instruments; and the OpenTelemetry .NET SDK with an in-memory exporter, referenced by the benchmark project only (the engine takes no OpenTelemetry dependency, C-26)
- **When** the `benchmarks` job runs them
- **Then** the three variants' P50, P95, P99 and allocated bytes are reported side by side, with the overhead ratio in the job summary
- **And** the smoke tests assert each variant decides `true` and the listener variants observe exactly one `rego.eval` activity per operation
- **Cleanup** listeners and the SDK provider are disposed

#### PAR-PERF-16 `http.send` cost, cache hit and cache miss  `@PO-2 @loopback-http @ci-only`
Catalog: PERF-021, PERF-022 · Upstream: `v1/topdown/http.go` inter-query cache · Deliverable: PG-12, PG-17 · Status: Authored
- **Given** `AddNetBuiltins()` with a stub handler that returns a fixed 1 KiB JSON body with `Cache-Control: max-age=600`, and `LoopbackHttpFixture` on `127.0.0.1:0` serving the same body and counting hits
- **When** `HttpSendStub`, `HttpSendLoopback`, `HttpSendCacheHit` (inter-query cache warmed in `[GlobalSetup]`, `cache: true`) and `HttpSendCacheMiss` (a unique URL per operation) run
- **Then** each variant's P50, P95, P99 and allocated bytes are reported
- **And** the hit counter shows 0 requests during `HttpSendCacheHit` iterations and one per operation during `HttpSendCacheMiss`
- **And** the smoke tests assert the decoded body equals the fixed JSON
- **Cleanup** the fixture disposes the server

#### PAR-PERF-17 Allocation profile, GC modes and a constrained runtime  `@PO-10 @in-process @ci-only`
Catalog: PERF-023, PERF-024 · Upstream: allocation reporting in `opa bench --benchmem` · Deliverable: PG-39 · Status: Authored
- **Given** the `PolicyBenchmarks` and PAR-PERF-09 benchmarks with `[MemoryDiagnoser]`, run under three jobs: default; workstation versus server GC; and `DOTNET_GCHeapHardLimit=0x4000000` (64 MiB) with `DOTNET_PROCESSOR_COUNT=1`
- **When** the `benchmarks` job runs the `Constrained` category
- **Then** each job reports Gen0, Gen1 and Gen2 collections per 1,000 operations, allocated bytes per operation, and P50, P95, P99
- **And** the constrained job completes without `OutOfMemoryException`, with every decision correct
- **And** allocated bytes per operation for `AuthzAdminAllowed` appear in the job summary for review; no threshold
- **Cleanup** none

#### PAR-PERF-18 Long-running engine memory stability  `@PO-10 @in-process @off-gate`
Catalog: PERF-025 · Upstream: – · Deliverable: PG-39 · Status: Authored
- **Given** a soak mode of `tests/OpaNet.Benchmarks` (`--soak <duration>`, default 1 hour, run manually) that evaluates the five policy-set queries in a loop from `ProcessorCount` tasks and rebuilds and swaps the engine every 10,000 evaluations
- **When** it runs for the chosen duration
- **Then** every minute it records the GC heap size after a gen-2 collection, total allocated bytes, gen-2 count and working set in `soak-engine.csv`, and the report states the post-collection heap trend per hour
- **And** every decision is checked; one wrong decision stops and fails the run
- **And** at the end a weak reference to the first engine has been collected: swapped-out engines are released
- **Cleanup** keep `soak-engine.csv`; nothing else persists

## TS-23 Scalability

#### PAR-PERF-19 Policy size and update-rate sweep  `@PO-10 @in-process @off-gate`
Catalog: SCL-001, SCL-002, SCL-011 · Upstream: compiler and evaluation benchmarks over generated policies (`v1/ast`, `v1/topdown` benchmarks) · Deliverable: PG-39 · Status: Authored
- **Given** policies generated from seed 42: one module with 10, 100, 1,000 and 10,000 rules (90% `allow if input.id == "<n>"`, 10% `allow if lower(input.id) == "<n>"`); 1, 10, 100 and 1,000 modules of 10 rules each, one package per module; and rebuild-and-swap rates of 1, 10 and 100 per second under a constant 8-task evaluation load
- **When** the sweep runs each level (BenchmarkDotNet `[Params]` for the sizes; a timed driver for the update rates)
- **Then** every level records compile time, evaluation P50 and P99, throughput, error count and peak working set in `artifacts/benchmarks/scale-policy.json`
- **And** the report names the knee: the first level whose P99 exceeds 10 times the smallest level's P99. This replaces the catalog's "first breached SLO", because OpaNet has no SLO (NG-8); it is information, never a failure
- **And** every evaluation at every level returns `true` for `input.id = "7"`, and the error count is 0; a wrong decision fails the run
- **Cleanup** none

#### PAR-PERF-20 Data and input size sweep  `@PO-10 @in-process @designer-host @off-gate`
Catalog: SCL-003, SCL-004 · Upstream: data-size and input-size evaluation benchmarks · Deliverable: PG-39 · Status: Authored
- **Given** data documents of 1 KiB, 1 MiB, 10 MiB and 100 MiB (users with roles) and inputs of 1 KiB, 64 KiB, about 1 MiB (the largest body under the designer limit) and 10 MiB, all generated from seed 42; and a designer host on loopback
- **When** `data.users[input.id].roles` and `count([i | some i in input.items; i.price > 100])` are evaluated at each level in-process, and through `POST /api/v1/eval` for inputs up to the designer limit
- **Then** each level records load and compile time, evaluation P50 and P99, throughput and peak working set, and the report names the knee as in PAR-PERF-19
- **And** every result equals the generated expectation; the largest body under 1 MiB returns 200 and a body of 1 MiB + 1 byte returns 413 `opanet_body_too_large` (the E2E-P7-09 boundary); the 10 MiB input evaluates correctly through the embedder
- **Cleanup** the host is disposed

#### PAR-PERF-21 Concurrent clients and request-rate sweep  `@PO-10 @in-process @designer-host @off-gate`
Catalog: SCL-005, SCL-006 · Upstream: `v1/test/e2e/concurrency`, `opa bench` · Deliverable: PG-39 · Status: Authored
- **Given** one shared `PreparedQuery` for `data.authz.allow`, a designer host on loopback, and an open-loop driver that issues requests at a target rate
- **When** the driver targets 1,000, 10,000 and 100,000 evaluations per second in-process from 1, 8 and 64 tasks; 10, 100 and 1,000 `/api/v1/eval` requests per second from 1, 8 and 32 loopback clients; and opens 1 to 17 `/lsp` sessions that each send `textDocument/hover` every second
- **Then** each level records achieved rate, P50, P99, errors and peak memory, and the report names the knee: the first level where the achieved rate is below 95% of the target or P99 exceeds 10 times the lowest level's P99
- **And** every decision is correct; the 17th session gets 503 `opanet_session_limit` (E2E-P7-07) while sessions 1 to 16 keep answering hover
- **Cleanup** close all sessions; dispose the host

#### PAR-PERF-22 Bundle size and bundles-per-engine sweep  `@PO-5 @local-fs @off-gate`
Catalog: SCL-007, SCL-008 · Upstream: bundle loading benchmarks in `v1/bundle` · Deliverable: PG-39 · Status: Authored
- **Given** bundles generated from seed 42 into `TempDirFixture` with disjoint roots `b<k>`: single bundles of 1, 10 and 100 MiB, and sets of 1, 10, 50 and 200 bundles of 100 KiB each, every bundle defining `data.b<k>.x = <k>`
- **When** each level is activated with `RegoEngineBuilder.AddBundle` for every bundle, and, for set sizes up to 50, with `opanet eval -b <dir1> ... -b <dirN> 'data.b<N>.x'`
- **Then** each level records activation time, evaluation P50 and P99 and peak working set, and the report names the knee as in PAR-PERF-19
- **And** `data.b1.x` and `data.b<N>.x` return `1` and `N` at every level, and every CLI run exits 0
- **Cleanup** `TempDirFixture` deletes the generated bundles

#### PAR-PERF-23 Server replicas, managed agents and decision-log event rate  `@PO-7 @loopback-http @process @off-gate @scope-gated`
Catalog: SCL-009, SCL-010, SCL-012 · Upstream: deployment guidance; `v1/plugins/bundle`, `v1/plugins/status`, `v1/plugins/logs` · Deliverable: PG-25, PG-28, PG-29 · Status: Scope-gated
- **Given** `OpaNet.Server` processes started per the PAR-SRV common setup, a loopback bundle service, a loopback decision-log service, the test's round-robin proxy, and a load driver
- **When** the sweep runs 1, 2, 4 and 8 replicas behind the proxy; 1, 10 and 50 managed servers polling one bundle service and reporting status with `min_delay_seconds=1`; and decision-log rates of 100, 1,000 and 10,000 events per second
- **Then** each level records aggregate throughput, P99, errors, bundle-service requests per second, log-service events received per second, dropped events, and peak memory per process; the report names the knee as in PAR-PERF-19
- **And** every decision is correct and every received log event matches upstream's event shape
- **Cleanup** kill every server process tree; stop the services; keep the logs

#### PAR-PERF-24 CPU-core and memory-limit sweep  `@PO-10 @process @off-gate`
Catalog: SCL-013, SCL-014 · Upstream: – (`GOMAXPROCS` and container-limit runs; the .NET equivalents are `DOTNET_PROCESSOR_COUNT` and `DOTNET_GCHeapHardLimit`) · Deliverable: PG-39 · Status: Authored
- **Given** the in-process concurrent driver of PAR-PERF-21 packaged as a console mode of `tests/OpaNet.Benchmarks`, run as a child process
- **When** it runs with `DOTNET_PROCESSOR_COUNT` of 1, 2, 4 and 8 and, separately, `DOTNET_GCHeapHardLimit` of 64, 128, 256 and 1,024 MiB, with the 10 MiB data document of PAR-PERF-20 loaded
- **Then** each setting records throughput, P50, P99, GC counts and errors; the report gives throughput per core relative to 1 core, and the smallest heap limit with zero errors
- **And** every completed decision is correct; an `OutOfMemoryException` at a small heap limit is recorded as that limit's result, not as a failure of the sweep
- **Cleanup** none

#### PAR-PERF-25 Continuous-load duration sweep  `@PO-10 @process @off-gate`
Catalog: SCL-015 · Upstream: – · Deliverable: PG-39 · Status: Authored
- **Given** the engine soak mode of PAR-PERF-18 and the designer-host soak driver of PAR-PERF-07, each set to 50% of the throughput that PAR-PERF-21 measured on the same machine
- **When** each runs for 1 hour, 8 hours and 24 hours
- **Then** each duration records throughput, P99, errors and the post-collection heap per hour, and the report names the first duration where P99 or heap is more than twice its first-hour value (information only, NG-8)
- **And** every decision is correct; one wrong decision stops and fails the run
- **Cleanup** stop the host and the driver; keep the CSV files

## TS-24 Observability

#### PAR-DES-05 The designer host writes structured JSON logs and honours log levels  `@PO-10 @process @ci-only`
Catalog: OBS-001, OBS-002 · Upstream: `opa run --log-format json --log-level` (`v1/logging`, `cmd/run_test.go`) · Deliverable: PG-37 · Status: Authored
- **Given** the published host (`dotnet publish src/OpaNet.Designer.Host -c Release -p:BuildDesigner=true -o artifacts/designer-host`, as in E2E-P8-21) started as a child process with `--urls http://127.0.0.1:0 --Logging:Console:FormatterName json` and no `Workspace:Root`; the address is read from the `Now listening on:` message
- **When** the test calls `GET /api/v1/workspaces/w1/files` (this resolves the workspace store) and `GET /healthz`, then interrupts the process; a second run adds `--Logging:LogLevel:OpaNet Error`
- **Then** in run 1 every stdout line is one JSON object with `EventId`, `LogLevel`, `Category` and `Message`
- **And** run 1 has exactly one line with `LogLevel: "Warning"`, `Category: "OpaNet.Rego.Designer.WorkspaceEndpoints"` and `State.Key: "Workspace:Root"`
- **And** run 2 has no line whose `Category` starts with `OpaNet.` at a level below `Error`, while the `Microsoft.Hosting.Lifetime` information lines are still written
- **Cleanup** interrupt, wait 10 s, kill the process tree, delete the temp directory; keep stdout and stderr of both runs as CI artifacts on failure

#### PAR-DES-06 `http.server` spans of `/api/v1/eval` carry route and status for the error-rate SLI  `@PO-10 @designer-host @gate`
Catalog: OBS-004 · Upstream: `http_request_duration_seconds{code,handler,method}` (`v1/server` Prometheus instrumentation) · Deliverable: PG-37 · Status: Authored
- **Given** `DesignerHostFactory` with an in-memory span processor added through `ConfigureOpenTelemetryTracerProvider` (as `HostTelemetryExportTests` does), and a second factory with `Designer:EvalEnabled=false`
- **When** the test sends `POST /api/v1/eval` with the E2E-P7-08 request, a module `p if { x > 1 }`, and the body `{ not json` to the first host, and the E2E-P7-08 request to the second
- **Then** exactly 4 `Microsoft.AspNetCore` spans are recorded for the path, each with `http.request.method = POST`, `http.route = /api/v1/eval`, and `http.response.status_code` 200, 422, 400 and 503 in that order
- **And** each non-200 span carries the response's error code as tag `opanet.error.code` (`rego_unsafe_var_error` from `errors[0]`, `opanet_invalid_request`, `opanet_eval_disabled`; absent on the 200), so the runbook SLI "5xx other than `503 opanet_eval_disabled`" evaluates to 0 of 4
- **Cleanup** dispose both factories

#### PAR-OBS-22 Process CPU and memory series on `/metrics`  `@PO-7 @process @ci-only @scope-gated`
Catalog: OBS-007 · Upstream: Prometheus process collector registered by `v1/server` (`process_*` series) · Deliverable: PG-27 · Status: Scope-gated
- **Given** the PAR-SRV common setup
- **When** the test sends 10 `POST /v1/data/x/allow` requests and then `GET /metrics`
- **Then** the exposition contains `process_cpu_seconds_total`, `process_resident_memory_bytes` and `process_start_time_seconds`, each with one non-negative sample, and on Linux `process_open_fds`
- **And** values are not compared with upstream or with thresholds (NG-8)
- **Cleanup** common: interrupt, wait 10 s, kill the process tree, delete the temp directory; keep the server log on failure

#### PAR-OBS-23 Bundle download and activation metrics  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: OBS-010 · Upstream: `v1/plugins/status/metrics.go` (bundle series), bundle plugin timers · Deliverable: PG-27, PG-29 · Status: Scope-gated
- **Given** a loopback bundle service serving `main` revision `r1`, then `r2` with a parse error; the common setup with `bundles.main` and `status.prometheus: true`
- **When** `r1` activates, `r2` is served and rejected, and the test calls `GET /metrics`
- **Then** `/metrics` has upstream's bundle series with these values: `bundle_loaded_counter{name="main"}` 1 and `bundle_failed_load_counter{name="main"}` 1; `last_success_bundle_activation{name="main"}` and `last_success_bundle_download{name="main"}` are present; and the `bundle_loading_duration_ns` histogram has at least one sample for `main`
- **And** the series names and label sets equal those listed in the fixture copied from the pin's `v1/plugins/status/metrics.go`
- **Cleanup** common; stop the bundle service

#### PAR-OBS-24 Decision-log delivery is visible in status and metrics  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: OBS-011 · Upstream: `v1/plugins/logs` status and metrics reported through `v1/plugins/status` · Deliverable: PG-27, PG-28 · Status: Scope-gated
- **Given** a loopback log service that answers 500 to the first upload and 204 afterwards, a loopback status service, and the common setup with `decision_logs.service`, `status.service` and `status.prometheus: true`
- **When** the test makes 3 decisions and polls until the log service has accepted all 3 (60 s), then reads the next status report and `GET /metrics`
- **Then** a report during the failure has `decision_logs.code: "decision_log_error"` and `http_code` 500, and a later report has no `decision_logs` error
- **And** the decision-log counters in the report's `metrics` and on `/metrics` carry the names listed in the fixture copied from the pin's `v1/plugins/logs`, and count 1 failed and 1 or more successful uploads
- **Cleanup** common; stop both services

#### PAR-OBS-25 Dropped decision events are counted  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Catalog: OBS-012 · Upstream: `v1/plugins/logs` drop counters (`decision_logs_dropped_buffer_size_limit_exceeded`) · Deliverable: PG-27, PG-28 · Status: Scope-gated
- **Given** a loopback log service that always answers 500, and the common setup with `decision_logs.reporting.buffer_type: event`, `buffer_size_limit_events: 2`, `status.console: true` and `status.prometheus: true`
- **When** the test makes 6 decisions and waits for the next console status report
- **Then** the report's metrics and `/metrics` both give the buffer-drop counter the value 4
- **And** with `buffer_size_limit_events: 10` on a fresh server and the same 6 decisions, the counter is 0 or absent, as upstream reports it
- **Cleanup** common; stop the log service

#### PAR-DES-07 The designer host exports traces and metrics over OTLP  `@PO-10 @designer-host @loopback-http @gate`
Catalog: OBS-013 · Upstream: `v1/test/e2e/distributedtracing`, `v1/test/e2e/metricsexport` · Deliverable: PG-37 · Status: Authored
- **Given** a fake OTLP/HTTP collector on `127.0.0.1:0` (`LoopbackHttpFixture`) recording `POST /v1/traces` and `POST /v1/metrics` bodies, and `DesignerHostFactory` with in-memory configuration `Telemetry:OtlpEndpoint = http://127.0.0.1:<port>` and `OTEL_EXPORTER_OTLP_PROTOCOL = http/protobuf` (configuration keys, not process environment)
- **When** the E2E-P7-08 request is sent with a `traceparent` carrying trace id T, and the host's `TracerProvider` and `MeterProvider` are force-flushed
- **Then** a decoded `/v1/traces` request has resource `service.name = opanet-designer-host` and spans `rego.compile`, `rego.eval` and the `Microsoft.AspNetCore` request span, all with trace id T
- **And** a decoded `/v1/metrics` request contains `opanet.compile.duration` and `opanet.eval.duration`
- **And** a second host with only `OTEL_EXPORTER_OTLP_TRACES_ENDPOINT = http://127.0.0.1:<port>/v1/traces` sends traces and no `/v1/metrics` request
- **And** a third host with `Telemetry:OtlpEndpoint = not-a-uri` fails to start with `InvalidOperationException` naming `Telemetry:OtlpEndpoint`
- **Cleanup** dispose the factories and the collector fixture

#### PAR-OBS-26 `http.send` propagates the evaluation's trace context  `@PO-2 @loopback-http @gate`
Catalog: OBS-015 · Upstream: `TestClientSpan` (`v1/test/e2e/distributedtracing`), `http.send` over an instrumented transport · Deliverable: PG-12 · Status: Authored
- **Given** an engine with `AddNetBuiltins()` (PG-12) whose `BuiltinServices.HttpMessageHandler` is a real `SocketsHttpHandler`, a loopback stub on `127.0.0.1:0` (`LoopbackHttpFixture`) that records request headers, and an `ActivityListener` sampling `OpaNet.Rego` and `System.Net.Http`
- **When** `http.send({"method": "GET", "url": "http://127.0.0.1:<port>/x"})` is evaluated inside a test parent activity with trace id T
- **Then** the stub saw exactly one request, whose `traceparent` header has trace id T
- **And** the header's parent span id is the client HTTP span's id, and that span descends from the `rego.eval` activity
- **Cleanup** dispose the engine and the stub fixture

#### PAR-REL-15 An unreachable OTLP collector does not affect the designer host  `@PO-10 @designer-host @loopback-http @gate`
Catalog: OBS-017 · Upstream: `v1/test/e2e/distributedtracing` with an unavailable collector; OTLP exporter error handling · Deliverable: PG-37 · Status: Authored
- **Given** a port P on `127.0.0.1` that was bound and released (nothing listens), and `DesignerHostFactory` with `Telemetry:OtlpEndpoint = http://127.0.0.1:P` and `OTEL_EXPORTER_OTLP_PROTOCOL = http/protobuf`
- **When** the test sends the E2E-P7-08 request 20 times, calls `ForceFlush(5000)` on the host's `TracerProvider` and `MeterProvider`, then calls `GET /healthz`
- **Then** all 20 evaluations return 200 with `results[0] = true`, and `/healthz` returns 200
- **And** both `ForceFlush` calls return (true or false) without throwing, and no log entry from an `OpaNet.*` category is at level `Error`
- **Cleanup** dispose the factory

#### PAR-OBS-27 Trace sampling follows `distributed_tracing.sample_percentage`  `@PO-7 @process @ci-only @scope-gated`
Catalog: OBS-018 · Upstream: `distributed_tracing.sample_percentage` (parent-based ratio sampler in `v1/tracing`, `internal/distributedtracing`) · Deliverable: PG-27 · Status: Scope-gated
- **Given** PAR-OBS-04's in-test OTLP collector and the common setup, run with `sample_percentage: 0` and then with `100`
- **When** each server receives 10 `POST /v1/data/x/allow` without `traceparent`, and 1 with a sampled `traceparent` (flags `01`)
- **Then** at 0 % the collector receives no server span for the 10 unparented requests and one server span for the sampled parent (parent-based sampling)
- **And** at 100 % it receives 11 server spans
- **Cleanup** common; stop the collector

#### PAR-OBS-28 Telemetry tags stay bounded under many distinct requests  `@PO-10 @in-process @gate`
Catalog: OBS-021 · Upstream: label sets of OPA's Prometheus series stay bounded (`handler`, `code`, `method`) · Deliverable: PG-37 · Status: Authored
- **Given** a `MeterListener` on `OpaNet.Rego` and `OpaNet.Rego.LanguageServer` that records every measurement's tag set
- **When** the test builds 500 engines from generated modules (`package p0` … `package p499`, half at Rego v1 and half at v2), 100 of which fail to compile; evaluates each built one once with a distinct input, including 100 undefined results and 100 calls of `json.unmarshal(input.text)` with `{"text": "{"}` and `StrictBuiltinErrors = true`; and sends 200 `textDocument/hover` requests over 200 distinct document URIs
- **Then** `opanet.compile.duration` has at most 4 tag sets (`outcome` in `ok`/`error` times `rego_version` in `1`/`2`), and `opanet.eval.duration` only `outcome` values from `ok`, `undefined`, `error`, `cancelled`
- **And** `opanet.builtin.errors` has the single tag set `builtin=json.unmarshal`, and `opanet.lsp.request.duration` method tags come only from the methods the server advertises
- **And** no tag value anywhere contains a package name, an input value, a document URI or query text
- **Cleanup** none

#### PAR-PERF-26 Telemetry overhead is measured (informational)  `@PO-10 @in-process @ci-only`
Catalog: OBS-022 · Upstream: none (OPA has no telemetry-overhead test; NG-8) · Deliverable: PG-37 · Status: Authored
- **Given** a new benchmark class `TelemetryOverheadBenchmarks` in `tests/OpaNet.Benchmarks` with `[MemoryDiagnoser]` that evaluates the E2E-P4-01 prepared authz query with no listener and with an `ActivityListener` plus `MeterListener` subscribed to all `OpaNet.Rego` instruments, and a matching smoke test in `BenchmarkSmokeTests`
- **When** the gate runs `BenchmarkSmokeTests` (each benchmark once), and the non-gating `benchmarks` CI job runs `dotnet run -c Release --project tests/OpaNet.Benchmarks -- --filter "*TelemetryOverhead*"`
- **Then** both variants return `Allowed = true`, and the smoke test passes on the gate
- **And** the CI job uploads mean time and allocated bytes per operation for both variants; no value is compared with a threshold (NG-8)
- **Cleanup** none

## TS-25 Compatibility

#### PAR-COMPAT-01 The gate and the corpus give the same results on linux-arm64 and macOS  `@PO-1 @in-process @ci-only`
Catalog: CPT-002, CPT-004, CPT-005 · Upstream: OPA release matrix (linux/darwin amd64 and arm64 binaries) · Deliverable: PG-40 · Status: Authored
- **Given** a CI-only job `platform-matrix` with legs on GitHub-hosted `ubuntu-24.04-arm` (linux-arm64), an Intel macOS image (macOS x64) and `macos-latest` (macOS arm64), each using the SDK pinned by `global.json`, for the same commit as the `build-and-test` ubuntu-latest x64 leg
- **When** each leg runs `dotnet test OpaNet.sln -c Release`, then packs and installs the `opanet` tool offline and runs `opanet eval "1 + 1" --format json` (the E2E-P9-10 procedure)
- **Then** every leg exits 0, and the tool prints a result whose `result[0].expressions[0].value` is `2`
- **And** each leg logs `RuntimeInformation.OSArchitecture` and `OSDescription`, and the job fails if a leg's architecture is not the one it is named for
- **And** the conformance counts `pass_count`, `excluded_count` and `unsupported_count` on every leg equal the ubuntu-latest x64 leg's counts, so no case changes outcome by platform
- **Cleanup** runners are ephemeral; on failure the job keeps TRX files and the conformance log of the failing leg as artifacts

#### PAR-COMPAT-02 Bundles built by `opa build` 1.23.0 load and decide as `opa` decides; v0 bundles are refused  `@PO-5 @local-fs @golden @gate`
Catalog: CPT-010 · Upstream: `v1/bundle` reader, `cmd/build_test.go`; C-2, C-3, D1 · Deliverable: PG-21; PG-34 · Status: Authored
- **Given** fixtures committed under `testdata/opa-1.23.0/bundles/` and produced off-gate by real `opa` 1.23.0 with `opa build -b src/ -o opa-built.tar.gz`: (a) a bundle whose policy gives the same result at v1 and v2, (b) a bundle whose policy uses `not` over a composite so v1 and v2 differ, each with `opa eval -b <bundle> -i <input> data.x.allow --format json` goldens for three inputs; plus hand-written bundles (c) whose `.manifest` has `"rego_version": 0` and (d) whose `file_rego_versions` maps `old/*.rego` to `0`
- **When** each bundle is copied into `TempDirFixture` and evaluated with `opanet eval -b <bundle> -i <input> data.x.allow --format json`, and loaded through `RegoEngineBuilder.AddBundle(new TarGzBundleSource(File.OpenRead(...)))`
- **Then** (a) matches the goldens byte for byte with and without `--rego-version 1`
- **And** (b) with `--rego-version 1` matches the goldens byte for byte; without the flag it matches the goldens if the `opa`-written manifest declares `rego_version: 1` (manifest wins, C-3), and otherwise returns the v2 result committed beside the fixture as `expected-v2.json`, which is the documented D1 difference
- **And** (c) and (d) fail with `opanet_invalid_rego_version` naming the manifest or the module path, and `opanet eval` exits 2 with no result on stdout (C-2)
- **Cleanup** `TempDirFixture` deletes the copies; the committed fixtures are untouched

#### PAR-EMB-13 The public .NET API stays backward compatible between releases  `@PO-6 @in-process @gate`
Catalog: CPT-012 · Upstream: Go SDK compatibility promise for `v1/rego` and `v1/sdk` (mapped to the OpaNet facade) · Deliverable: PG-40 · Status: Authored
- **Given** committed snapshots `api/<AssemblyName>.txt` listing every public and protected type and member (with full signatures) of each packable library: `OpaNet`, `OpaNet.Syntax`, `OpaNet.Compiler`, `OpaNet.Runtime`, `OpaNet.Bundles`, `OpaNet.LanguageServer` and the four `OpaNet.Builtins.*` packages, each snapshot recording the `version.json` major version it was taken at
- **When** `PublicApiTests` reflects over each built Release assembly and renders its surface in the snapshot format
- **Then** an unchanged surface equals the snapshot
- **And** removing or changing a member fails the test with the member's full signature, unless `version.json`'s major version is greater than the snapshot's recorded major
- **And** adding a member fails until the snapshot is updated in the same change, so every addition is reviewed
- **And** the E2E-P4-01 sample (`RegoEngineBuilder` → `Build()` → `Prepare` → `EvaluateAsync` → `ResultSet.Allowed`) compiles against the current snapshot's members only (checked by a compile-only test project)
- **Cleanup** none

#### PAR-CMP-12 Wasm modules declare an ABI version that the capabilities list  `@PO-8 @process @ci-only @scope-gated`
Catalog: CPT-013 · Upstream: `internal/wasm` ABI globals `opa_wasm_abi_version` and `opa_wasm_abi_minor_version`; capabilities `wasm_abi_versions` · Deliverable: PG-32 · Status: Scope-gated
- **Given** PD-3 has lifted Wasm (PD-4 recommends never lifting), `opanet build -t wasm -e x/allow` on the authz fixture, and the `wasm_abi_versions` list of the vendored 1.23.0 `capabilities.json`
- **When** the produced `policy.wasm` is loaded by a pinned upstream OPA Wasm SDK host in the CI job and its ABI globals are read
- **Then** the `(version, minor_version)` pair equals an entry of `wasm_abi_versions`, and the host evaluates `x/allow` to the same decisions as `opanet eval` for the three fixture inputs
- **And** a capabilities file without that ABI entry makes `opanet build -t wasm --capabilities <file>` fail with OPA's error text
- **Cleanup** delete the build outputs and the temp directory

#### PAR-COMPAT-03 Capabilities files from earlier OPA versions constrain compilation as `opa` does  `@PO-3 @golden @gate`
Catalog: CPT-014 · Upstream: `capabilities/*.json` shipped with OPA, `opa check --capabilities <version|file>`, `cmd/capabilities_test.go` · Deliverable: PG-20; PG-34 · Status: Authored
- **Given** the upstream `capabilities/v1.0.0.json` vendored at the pin by `scripts/vendor-opa.ps1`, and three modules: (a) `p := $"hi {input.name}"` (template strings, added after 1.0), (b) a module with `import rego.v2` (feature `rego_v2_import`, 1.22), (c) `p := count([1])`; with goldens of `opa check --capabilities v1.0.0 --format json` and of the same command with the file path
- **When** each module is checked with `opanet check --capabilities caps/v1.0.0.json --format json` and with `opanet check --capabilities v1.0.0 --format json`, and compiled with `WithCapabilities(Capabilities.Load(<file>))`
- **Then** (a) and (b) fail with the errors of the golden and exit code 1, and (c) passes, for both the file path and the version name
- **And** the builder throws `RegoCompileException` with the same codes and messages for (a) and (b)
- **And** a version name that upstream does not ship (`v9.9.9`) exits 2 with the usage error of the golden
- **Cleanup** none

#### PAR-CP-24 Configuration files written for earlier OPA 1.x releases still load  `@PO-7 @process @ci-only @scope-gated`
Catalog: CPT-015 · Upstream: `v1/config`, `v1/plugins/bundle` (legacy `bundle` section), `v1/plugins/rest` (`services` as list or map) · Deliverable: PG-29 · Status: Scope-gated
- **Given** PD-3 has lifted the server and control plane, and three config files: (a) the legacy singular `bundle:` section with `service`, `name` and `polling`, (b) `services` written as a list, (c) `services` written as a map; with goldens of `opa run --server -c <file>` `/v1/config` output and startup log lines
- **When** `opanet run --server --addr 127.0.0.1:0 -c <file>` starts for each file and the test reads `/v1/config`
- **Then** each server starts and its redacted `/v1/config` body equals the golden's normalised form; (a) logs upstream's deprecation warning for `bundle`
- **And** an unknown top-level key is reported as upstream reports it (warning, not a crash)
- **Cleanup** kill the process tree and delete the temp directory; on failure keep the process log as a CI artifact

#### PAR-CLI-27 YAML and JSON data and input files are interchangeable on the CLI  `@PO-4 @local-fs @golden @gate`
Catalog: CPT-016 · Upstream: `v1/loader` (`.yaml`, `.yml`, `.json` data), `cmd/eval.go` (`-i` YAML input) · Deliverable: PG-18 · Status: Authored
- **Given** in `TempDirFixture`: `json/users/data.json` and `yaml/users/data.yaml` holding the same document, including the key `on: yes` and the integer `12345678901234567890`; `input.json` and `input.yaml` with the same object; a policy reading both; and `bad.yaml` with invalid YAML; with goldens from `opa eval` for each command
- **When** `opanet eval -d policy/ -d json/ -i input.json data.x --format json` runs, then the same with `-d yaml/ -i input.yaml`, then with `-d bad.yaml`
- **Then** the first two outputs are byte-identical to each other and to the `opa eval` golden: `on` is a key and `yes` a string (YAML 1.2 core schema), and the large integer is exact
- **And** `-d bad.yaml` exits 1 with the golden's error text and writes nothing to stdout
- **And** the same YAML data loaded through a bundle (`data.yaml`, E2E-P5-04) gives the same `data.users` value
- **Cleanup** `TempDirFixture` deletes the directory

#### PAR-COMPAT-04 Paths behave the same on Windows and Linux  `@PO-4 @local-fs @gate`
Catalog: CPT-017 · Upstream: `v1/loader` path handling, `v1/bundle` tar entry names, `cmd/inspect_test.go` (Windows path variant) · Deliverable: PG-21; PG-34 · Status: Authored
- **Given** the gate legs `ubuntu-latest` and `windows-latest`, and in `TempDirFixture`: `policy/sub/a.rego` (package `sub`), `data/x/data.json`, and a `.manifest` with `"file_rego_versions": {"sub/*.rego": 1}`
- **When** `opanet build -b policy -o b.tar.gz` runs (on Windows also with the argument `policy\`), `opanet eval -b b.tar.gz -d data data.x` runs, and the bundle is read with `TarGzBundleSource`
- **Then** on both legs the archive entries are `/.manifest`, `/sub/a.rego` and `/data.json` with forward slashes, and the archive's SHA-256 equals the committed expected value on both legs (deterministic writer)
- **And** `data/x/data.json` mounts at `data.x` on both legs, and `sub/a.rego` gets `EffectiveVersion` V1 from the glob on both legs
- **And** `opanet check` error locations print the file path with the separator `opa` uses on that OS (per-OS golden variants, as PAR-CLI-16 does)
- **Cleanup** `TempDirFixture` deletes the directory; a failed delete fails the test and prints the path

## TS-26 Deployment lifecycle

#### PAR-DEP-01 The `opanet` tool installs, upgrades, rolls back and uninstalls from a local feed  `@PO-4 @process @ci-only`
Catalog: DEP-001, DEP-013, DEP-015, DEP-020 · Upstream: `v1/test/cli/script/smoke.txtar` (installed binary reports its version) · Deliverable: PG-20 (`version` verb); PG-40`opanet` tool from a local feed and check the reported version · Status: Authored
- **Given** the Release / `ubuntu-latest` and `windows-latest` CI legs; `OpaNet.Cli` packed twice, as `0.0.1-lifecycle.1` into `feed-1/` and `0.0.1-lifecycle.2` into `feed-2/` (`dotnet pack -p:PackageVersion=...`); a `nuget.config` per feed whose only source is that folder; an empty `<runner temp>/tools`
- **When** the job runs, in order: `dotnet tool install OpaNet.Cli --tool-path tools --configfile feed-1.config`; `dotnet tool update OpaNet.Cli --tool-path tools --configfile feed-2.config`; `dotnet tool update OpaNet.Cli --tool-path tools --configfile feed-1.config --version 0.0.1-lifecycle.1 --allow-downgrade`; `dotnet tool uninstall OpaNet.Cli --tool-path tools`; after each of the first three it runs `dotnet tool list --tool-path tools`, `tools/opanet version` and `tools/opanet eval "1 + 1" --format json`
- **Then** every command exits 0 and no remote source is contacted
- **And** after install, update and downgrade `dotnet tool list` shows `opanet.cli` at `0.0.1-lifecycle.1`, `.2` and `.1` respectively, and `opanet version` prints `Version: ` with the same value; every eval prints `result[0].expressions[0].value = 2`
- **And** after uninstall the `opanet` shim and `tools/.store/opanet.cli` no longer exist, and running `tools/opanet` fails to start
- **And** the published designer host (E2E-P8-21 output) started with `--urls http://127.0.0.1:0` answers `GET /healthz` with `version` equal to `nbgv get-version -v NuGetPackageVersion` for the same commit
- **Cleanup** kill the host process; delete `tools/`, both feeds and the configs; on failure keep them and the command logs as CI artifacts

#### PAR-DEP-02 OpaNet.Server container image runs non-root on a read-only filesystem under limits and upgrades by tag  `@PO-7 @container @ci-only @scope-gated`
Catalog: DEP-002, DEP-003, DEP-004, DEP-014, DEP-019 · Upstream: OPA's published images (`openpolicyagent/opa:<v>-static`, non-root `1000:1000`) · Deliverable: PG-25; PG-41), Kubernetes manifests and Windows service hosting (scope-gated with PG-25) · Status: Scope-gated
- **Given** the CI job `parity-containers`; images `opanet-server:test-a` and `:test-b` built from the PG-41 Dockerfile at two commits; a bundle `b.tar.gz` mounted read-only at `/bundles`
- **When** `docker run --user 65532:65532 --read-only --memory 256m --cpus 0.5 -p 127.0.0.1:0:8181 opanet-server:test-a run --server --addr 0.0.0.0:8181 -b /bundles/b.tar.gz` starts; the test polls `GET /health`, requests `POST /v1/data/x/allow` with an allow and a deny input, and runs `docker exec <id> sh -c 'id -u; touch /x'`
- **Then** `/health` is 200 within 60 s; the decisions are `true` and `false`; `id -u` prints `65532` and `touch /x` fails with a read-only-filesystem error; `docker inspect` shows `Memory=268435456`, `NanoCpus=500000000`
- **And** after the container is replaced by `:test-b` with the same mounts, the same two decisions are returned and `?provenance` reports test-b's version
- **Cleanup** `docker rm -f` every container labelled `opanet-parity`; remove both images; on failure keep the container logs as artifacts

#### PAR-DEP-03 OpaNet.Server runs as a sidecar and as a standalone service on Kubernetes  `@PO-7 @container @ci-only @scope-gated`
Catalog: DEP-005, DEP-007 · Upstream: OPA deployment docs (sidecar, Deployment + Service) · Deliverable: PG-25; PG-41), Kubernetes manifests and Windows service hosting (scope-gated with PG-25) · Status: Scope-gated
- **Given** a `kind` cluster (node image pinned by digest) created by the CI job `parity-containers`; the PAR-DEP-02 image loaded with `kind load`; manifests for (a) a Pod with a `curlimages/curl` app container and the OpaNet.Server sidecar, (b) a 2-replica Deployment plus ClusterIP Service, both with readiness probes on `/health` and the policy bundle in a ConfigMap
- **When** the manifests are applied and the test waits for `kubectl wait --for=condition=Ready` (120 s); then the app container runs `curl -s -X POST localhost:8181/v1/data/x/allow -d '{"input":{"user":"ann"}}'`, and a Job runs the same request against the Service DNS name
- **Then** both pods become Ready; both requests return `{"result":true}`; with input `{"user":"eve"}` both return `{"result":false}`
- **And** deleting one Deployment replica keeps the Service answering (10 requests, all 200)
- **Cleanup** `kind delete cluster`; on failure keep `kubectl describe` and pod logs as artifacts

#### PAR-DEP-04 OpaNet.Server runs as a Windows service  `@PO-7 @process @ci-only @scope-gated`
Catalog: DEP-008 · Upstream: – (OPA documents running under a service wrapper) · Deliverable: PG-25; PG-41), Kubernetes manifests and Windows service hosting (scope-gated with PG-25) · Status: Scope-gated
- **Given** the `windows-latest` CI leg with OpaNet.Server published to a temp directory; the service host uses `Microsoft.Extensions.Hosting.WindowsServices`
- **When** `sc.exe create opanet-parity binPath= "<dir>\opanet.exe run --server --addr 127.0.0.1:0 --log-file <dir>\server.log <dir>\policy.rego"` and `sc.exe start opanet-parity` run; the test reads the bound address from `server.log`, polls `/health`, and requests a decision; then `sc.exe stop opanet-parity`
- **Then** `sc.exe query` reports `RUNNING` within 60 s; `/health` is 200; the decision equals the `opanet eval` result for the same policy and input
- **And** after stop the service reports `STOPPED` within 10 s and the log ends with a graceful-shutdown line
- **Cleanup** `sc.exe delete opanet-parity`; delete the directory; on failure keep `server.log`

#### PAR-EMB-14 Policies are upgraded and rolled back by rebuilding the engine, without touching in-flight evaluations  `@PO-6 @local-fs @gate`
Catalog: DEP-016, DEP-017 · Upstream: bundle revision activation (`v1/plugins/bundle`), applied to an embedder · Deliverable: PG-36 · Status: Authored
- **Given** bundles `r1.tar.gz` (manifest `revision: "r1"`, `package x` / `allow if input.user == "ann"`) and `r2.tar.gz` (`revision: "r2"`, `allow if input.user == "bob"`) written by `BundleWriter` into `TempDirFixture`; engine A built with `AddBundle(r1)` and `PreparedQuery qa = A.Prepare("data.x.allow")`
- **When** 32 evaluations of `qa` with input `{"user":"ann"}` are started, engine B is built from `r2` while they run, then engine C is built again from `r1` (rollback); and `opanet eval -b r2.tar.gz -i bob.json 'data.x.allow'` runs in-process
- **Then** all 32 `qa` evaluations return `Allowed = true`; B returns `true` for `bob` and undefined for `ann`; C returns `true` for `ann` and undefined for `bob`, the same as A
- **And** `Bundle.Manifest.Revision` is `"r1"`, `"r2"`, `"r1"` for the bundles behind A, B, C; A keeps answering r1 decisions after B and C exist
- **And** the CLI prints `true` with exit code 0, without any tool reinstall
- **Cleanup** `TempDirFixture` deletes the bundles

## TS-27 Kubernetes integration

Common setup for every in-scope `NEW-K8S-*` scenario: **Given** an engine built with `RegoEngineBuilder` (default v2,
supported profile only: the fixture policies use `startswith`, `endswith`, `contains`, `count`, `concat`, `sort`,
`sprintf`, `object.get`) from `testdata/integration/k8s/admission.rego` (`package k8s.admission`, a `deny contains msg`
set and a `response` rule shaped like an AdmissionReview `response`), `audit.rego` and `config.json` added with
`AddData` (approved registries `["registry.example.test/"]`, reserved namespaces `["kube-system"]`, allowed storage
classes `["standard","fast"]`, required label `owner`, required annotation `example.test/cost-center`), and the
compliant fixture `pod-compliant.json`: an `admission.k8s.io/v1` AdmissionReview, `request.uid`
`"705ab4f5-6393-11e8-b7cc-42010a800002"`, `operation: "CREATE"`, Pod `web` in namespace `prod` with labels
`{"app":"web","owner":"team-a"}`, the cost-center annotation, `serviceAccountName: "web"`, and one container `app`
with image `registry.example.test/app@sha256:<64 hex>`, `securityContext.runAsNonRoot: true` and limits
`{"cpu":"500m","memory":"256Mi"}`. Each case changes one field of the fixture (a JSON Patch kept beside it) and
evaluates `data.k8s.admission.deny` and `data.k8s.admission.response`. Messages are the fixture's own strings.
No cluster is involved. **Cleanup** none.

#### PAR-INT-01 Compliant Pods are admitted and noncompliant Pods are denied with an AdmissionReview response  `@PO-6 @in-process @gate`
Catalog: K8S-001, K8S-002 · Upstream: OPA Kubernetes admission-control tutorial (policy shape only) · Deliverable: PG-36 · Status: Authored
- **Given** the common setup
- **When** the compliant fixture is evaluated, then the fixture with `securityContext.privileged: true` on container `app`
- **Then** for the compliant Pod `deny` is the empty set and `response` is `{"uid":"705ab4f5-6393-11e8-b7cc-42010a800002","allowed":true}`
- **And** for the privileged Pod `response` is `{"uid":"705ab4f5-6393-11e8-b7cc-42010a800002","allowed":false,"status":{"message":"container \"app\" must not be privileged"}}`
- **And** the same two decisions come from `opanet eval -d testdata/integration/k8s -i <fixture> 'data.k8s.admission.response'` (exit code 0, JSON output shape of E2E-P5-06)

#### PAR-INT-02 Pod security rules  `@PO-6 @in-process @gate`
Catalog: K8S-003, K8S-004, K8S-005, K8S-006, K8S-007 · Upstream: – · Deliverable: PG-36 · Status: Authored
- **Given** the common setup and five single-field variants: `privileged: true`; `runAsNonRoot` removed; `spec.hostNetwork: true`; a volume `host` with `hostPath: {"path":"/var/run"}`; `resources.limits.memory` removed
- **When** each variant is evaluated
- **Then** `deny` is exactly one message per variant: `container "app" must not be privileged`; `container "app" must set securityContext.runAsNonRoot to true`; `pod must not use hostNetwork`; `volume "host" must not use hostPath`; `container "app" must set resources.limits.cpu and resources.limits.memory`
- **And** `response.allowed` is `false` for each, and the compliant fixture still yields an empty `deny`

#### PAR-INT-03 Image rules  `@PO-6 @in-process @gate`
Catalog: K8S-008, K8S-009, K8S-010 · Upstream: – · Deliverable: PG-36 · Status: Authored
- **Given** the common setup and images `docker.io/library/nginx@sha256:<64 hex>`, `registry.example.test/app:latest` and `registry.example.test/app:1.2.3`
- **When** each image is set on container `app` and evaluated
- **Then** the first gives exactly `image "docker.io/library/nginx@sha256:<64 hex>" is not from an approved registry`
- **And** the second gives exactly two messages: `image "registry.example.test/app:latest" must not use the latest tag` and `image "registry.example.test/app:latest" must be pinned by digest`
- **And** the third gives exactly `image "registry.example.test/app:1.2.3" must be pinned by digest`

#### PAR-INT-04 Metadata, namespace and service-account rules  `@PO-6 @in-process @gate`
Catalog: K8S-011, K8S-012, K8S-013, K8S-014 · Upstream: – · Deliverable: PG-36 · Status: Authored
- **Given** the common setup and variants: label `owner` removed; the cost-center annotation removed; `request.namespace` and `metadata.namespace` set to `kube-system`; `serviceAccountName` set to `default`
- **When** each variant is evaluated
- **Then** `deny` is exactly, in order: `missing required label "owner"`; `missing required annotation "example.test/cost-center"`; `namespace "kube-system" is reserved`; `pod must not use the "default" service account`
- **And** a Pod without `serviceAccountName` is treated as `default` and denied with the same message

#### PAR-INT-05 Rules for RBAC, networking, storage, workloads and custom resources  `@PO-6 @in-process @gate`
Catalog: K8S-015, K8S-016, K8S-017, K8S-018, K8S-019, K8S-020, K8S-021 · Upstream: – · Deliverable: PG-36 · Status: Authored
- **Given** the common setup and one compliant and one violating AdmissionReview per kind: ClusterRole `admin-all`; Ingress `web`; NetworkPolicy `allow-all` in `prod`; PersistentVolume `pv1`; PersistentVolumeClaim `data`; Deployment `web` in `prod`; custom resource `Database` `orders` (`db.example.test/v1`)
- **When** each is evaluated
- **Then** every compliant object yields an empty `deny`, and the violating ones yield exactly: `ClusterRole "admin-all" grants wildcard verbs on wildcard resources`; `ingress "web" host "web.other.test" is not under an allowed domain` and `ingress "web" must define tls`; `NetworkPolicy "allow-all" must not allow ingress from all sources`; `PersistentVolume "pv1" must not use hostPath`; `PersistentVolumeClaim "data" uses storage class "premium" which is not allowed`; `Deployment "web" in namespace "prod" must have at least 2 replicas`; `Database "orders" must enable backups`
- **And** a kind the policy does not know (`ConfigMap`) is admitted with an empty `deny`

#### PAR-INT-06 Updates, deletions and dry-run requests  `@PO-6 @in-process @gate`
Catalog: K8S-022, K8S-023, K8S-024 · Upstream: – · Deliverable: PG-36 · Status: Authored
- **Given** the common setup; an `UPDATE` request whose `oldObject` has label `owner: team-a` and whose `object` has `owner: team-b`; a `DELETE` request with `object: null` and `oldObject` labelled `protected: "true"`; the same `DELETE` without the label; the compliant `CREATE` and the privileged `CREATE` each with `request.dryRun: true`
- **When** each is evaluated
- **Then** the update yields exactly `label "owner" is immutable`; the protected delete yields exactly `Pod "web" is protected and cannot be deleted`; the unprotected delete is admitted and no evaluation error is raised by the null `object`
- **And** each dry-run request gets the same `deny` set and `response.allowed` as its non-dry-run twin

#### PAR-INT-08 Existing noncompliant resources are found from replicated data  `@PO-6 @in-process @gate`
Catalog: K8S-030 · Upstream: kube-mgmt data replication pattern (`data.kubernetes.<resource>.<namespace>.<name>`); Gatekeeper's audit controller itself is N/A · Deliverable: PG-36 · Status: Authored
- **Given** the common setup plus `AddData(<pods>, "kubernetes/pods")` holding three Pods: `prod/web` (compliant), `prod/batch` (container `worker` privileged) and `dev/tool` (compliant)
- **When** `data.k8s.audit.violations` is evaluated with no input
- **Then** the result is exactly `[{"namespace":"prod","name":"batch","message":"container \"worker\" must not be privileged"}]`
- **And** after rebuilding the engine with `prod/batch` fixed, the result is `[]`

#### PAR-INT-07 OpaNet.Server as an admission webhook: timeout, failure policy and rolling upgrade  `@PO-7 @container @ci-only @scope-gated`
Catalog: K8S-025, K8S-026, K8S-027, K8S-029 · Upstream: OPA admission-control deployment (kube-mgmt is a separate product and is not used) · Deliverable: PG-25, PG-26; PG-41), Kubernetes manifests and Windows service hosting (scope-gated with PG-25) · Status: Scope-gated
- **Given** a `kind` cluster from the `parity-containers` job; OpaNet.Server (2 replicas, PodDisruptionBudget `minAvailable: 1`) serving the PAR-INT-01 policy over HTTPS with a test-time CA; a `ValidatingWebhookConfiguration` for Pods in namespace `guarded` with `timeoutSeconds: 2`; a second policy variant whose `deny` calls `http.send` to a loopback stub that sleeps 5 s
- **When** (1) the slow variant is active and a compliant Pod is created with `failurePolicy: Ignore`, then with `failurePolicy: Fail`; (2) the normal policy is active and `kubectl rollout restart` runs while 100 Pod creations (half compliant) are submitted
- **Then** (1) with `Ignore` the Pod is admitted after about 2 s; with `Fail` it is rejected with the API server's webhook timeout error
- **And** (2) every compliant Pod is admitted and every privileged Pod is denied with `container "app" must not be privileged`; no request fails with a webhook-unavailable error
- **Cleanup** `kind delete cluster`; stop the stub; on failure keep server logs and `kubectl get events` as artifacts

## TS-28 Application and authorization integration

Common setup for every in-scope `NEW-AUTH-*` scenario: **Given** an engine built with `RegoEngineBuilder` (default v2)
from `testdata/integration/authz/app.rego` (`package app.authz`, `default allow := false`, a `reasons` set and
`decision := {"allow": allow, "reasons": reasons}`) and `data.json` added with `AddData`: users `alice` (tenant `t1`,
department `eng`, clearance 3), `bob` (`t1`, `eng`, 1), `carol` (`t1`), `dave` (`t2`), `erin` (`t1`); `user_roles`
`alice: [editor]`, `bob: [reader]`, `carol: [reader, billing]`, `erin: [editor]`; `groups.finance = [dave]` with
`group_roles.finance = [billing]`; `role_permissions` `reader: [docs:read]`, `editor: [docs:read, docs:write]`,
`billing: [invoices:read]`; `blocked = [erin]`. The input is app-shaped:
`{"user": ..., "action": ..., "resource": {"type", "id", "owner", "tenant", "department", "classification"}, "context": {...}}`.
This tests the engine contract an application authorization handler relies on; no ASP.NET Core handler is part of the
product. **Cleanup** none unless stated.

#### PAR-INT-09 Role, group, attribute and ownership decisions  `@PO-6 @in-process @gate`
Catalog: AUTH-001, AUTH-002, AUTH-004, AUTH-005, AUTH-007 · Upstream: OPA RBAC/ABAC policy patterns · Deliverable: PG-36 · Status: Authored
- **Given** the common setup and one shared `PreparedQuery` for `data.app.authz.allow`
- **When** it is evaluated for each request below
- **Then** RBAC: `alice write docs` is `true`; `bob write docs` is `false`; `bob read docs` is `true`. Multiple roles: `carol read invoices` and `carol read docs` are `true`, `carol write docs` is `false`. Groups: `dave read invoices` is `true` and `dave read docs` is `false`
- **And** ownership: `bob update` a doc with `owner: "bob"` is `true`; with `owner: "alice"` it is `false`
- **And** ABAC: `read` of a `classification: "confidential"` doc in department `eng` is `true` for `alice` (clearance 3) and `false` for `bob` (clearance 1); `alice` on the same doc in department `sales` is `false`
- **And** every `false` above is a defined `false` (`ResultSet.Allowed = false`, `IsUndefined = false`)

#### PAR-INT-10 Inherited roles and relationship-based access  `@PO-6 @in-process @gate`
Catalog: AUTH-003, AUTH-006 · Upstream: `graph.reachable` patterns · Deliverable: PG-07 (`graph.reachable`); PG-36 · Status: Authored
- **Given** the common setup plus `role_parents = {"admin": ["editor"], "editor": ["reader"], "reader": []}`, `user_roles.frank = ["admin"]`, a role cycle `{"a": ["b"], "b": ["a"]}` for `user_roles.gina = ["a"]`, `relations = {"doc:d1": {"parent": ["folder:f1"]}, "folder:f1": {"parent": []}}` and `viewers = {"folder:f1": ["hank"]}`
- **When** `data.app.authz.allow` is evaluated with `frank read docs`, `frank write docs`, `gina read docs`, `hank view doc:d1`, `hank view doc:d2`, `ivan view doc:d1`
- **Then** the results are `true`, `true`, `false` (the cycle terminates), `true` (viewer of the parent folder), `false`, `false`
- **And** until PG-07 registers `graph.reachable`, building the engine fails with OPA's undefined-function `rego_type_error`, and the scenario stays open

#### PAR-INT-11 Deny precedence, default deny and missing or unknown identity  `@PO-6 @in-process @gate`
Catalog: AUTH-008, AUTH-009, AUTH-010, AUTH-011 · Upstream: – · Deliverable: PG-36 · Status: Authored
- **Given** the common setup and a `PreparedQuery` for `data.app.authz.decision`
- **When** it is evaluated with `erin write docs` (editor, but blocked), `alice delete docs` (no rule grants it), an input with no `user` key, and `mallory read docs`
- **Then** the results are, in order: `{"allow": false, "reasons": ["user \"erin\" is blocked"]}`; `{"allow": false, "reasons": []}`; `{"allow": false, "reasons": ["missing identity"]}`; `{"allow": false, "reasons": ["unknown user \"mallory\""]}`
- **And** no evaluation throws, and each result set has exactly one result

#### PAR-INT-12 Tenant isolation for single requests and row selection  `@PO-6 @in-process @gate`
Catalog: AUTH-012, AUTH-027 · Upstream: – · Deliverable: PG-36 · Status: Authored
- **Given** the common setup plus `rows = [{"id":"r1","tenant":"t1"},{"id":"r2","tenant":"t1"},{"id":"r3","tenant":"t2"},{"id":"r4","tenant":"t2"}]`
- **When** `data.app.authz.decision` is evaluated for `alice read docs` with `resource.tenant` `t1` and `t2`; and `data.app.authz.visible_rows` for `alice`, `dave`, `mallory`, and for `alice` with a spoofed `input.tenant: "t2"`
- **Then** the `t1` request is allowed and the `t2` request is `{"allow": false, "reasons": ["cross-tenant access"]}`
- **And** `visible_rows` is `["r1","r2"]` for `alice`, `["r3","r4"]` for `dave`, `[]` for `mallory`, and still `["r1","r2"]` for the spoofed input (the tenant comes from `data.users`, not from input)

#### PAR-INT-13 Resource-level ACLs and field-level redaction  `@PO-6 @in-process @gate`
Catalog: AUTH-015, AUTH-016 · Upstream: – · Deliverable: PG-36 · Status: Authored
- **Given** the common setup plus `acl = {"d1": ["alice","bob"], "d2": ["alice"]}`, `records.e1 = {"name":"Eve","title":"Engineer","salary":100000}` and `user_roles.hana = ["hr"]`
- **When** `data.app.authz.allow` is evaluated for `bob read doc d1` and `bob read doc d2`, and `data.app.authz.visible_record` for `bob` and `hana` on record `e1`
- **Then** `bob` gets `true` for `d1` and `false` for `d2`
- **And** `visible_record` is `{"name":"Eve","title":"Engineer"}` for `bob` and the full record including `"salary": 100000` for `hana`

#### PAR-INT-14 Time windows, temporary grants and expiry use the injected clock  `@PO-6 @in-process @gate`
Catalog: AUTH-017, AUTH-023, AUTH-024 · Upstream: – · Deliverable: PG-08 (`time.*`); PG-36 · Status: Authored
- **Given** the common setup, a rule that allows `docs:write` only Monday to Friday 09:00 to 17:00 UTC (`time.weekday`, `time.clock`, `time.now_ns`), and `grants = [{"user":"gina","resource":"d9","not_before":"2026-03-09T09:00:00Z","expires":"2026-03-09T12:00:00Z"}]`
- **When** `alice write docs` is evaluated with `EvalOptions.Now` = `2026-03-09T10:00:00Z` (Monday), `2026-03-08T10:00:00Z` (Sunday) and `2026-03-09T17:00:00Z`; and `gina read doc d9` with Now = `08:59:59Z`, `10:00:00Z` and `12:00:00Z` on 2026-03-09
- **Then** `alice` gets `true`, `false`, `false`; `gina` gets `false` (not yet valid), `true`, `false` (expired; `expires` is exclusive)
- **And** the same query evaluated twice with the same `EvalOptions.Now` returns the same result, and the E2E-P9-02 scan for real-clock use stays green
- **And** until PG-08 registers the `time.*` builtins, building the engine fails with OPA's undefined-function `rego_type_error`, and the scenario stays open

#### PAR-INT-15 Location, device posture and service identity  `@PO-6 @in-process @gate`
Catalog: AUTH-018, AUTH-020, AUTH-022 · Upstream: – · Deliverable: PG-36 · Status: Authored
- **Given** the common setup plus `allowed_countries = ["NL","DE"]`, `min_patch_level = "2026-01"` and `services.payments.callers = {"spiffe://example.test/ns/prod/sa/orders": ["POST /charge"]}`
- **When** `data.app.authz.decision` is evaluated for `alice export docs` with `context.country` `NL`, `US` and missing; for `alice read docs` with device `{"managed":true,"disk_encrypted":true,"os_patch_level":"2026-02"}`, the same with `disk_encrypted: false`, and with `os_patch_level: "2025-11"`; and `data.app.authz.service_allow` for source `spiffe://example.test/ns/prod/sa/orders` calling `POST /charge`, the dev namespace id calling `POST /charge`, and the prod id calling `DELETE /charge`
- **Then** country: allowed, denied with reason `country "US" not allowed`, denied with reason `missing country`
- **And** device: allowed, denied with reason `device not compliant`, denied with reason `device not compliant`
- **And** service: `true`, `false`, `false`

#### PAR-INT-16 Source-address rules with CIDR ranges  `@PO-6 @in-process @gate`
Catalog: AUTH-019 · Upstream: – · Deliverable: PG-11 (`net.cidr_contains`); PG-36 · Status: Authored
- **Given** the common setup with `AddNetBuiltins()` and `trusted_cidrs = ["10.0.0.0/8","2001:db8::/32"]`, and a rule that allows `admin` actions only from a trusted source
- **When** `data.app.authz.allow` is evaluated for `alice admin docs` with `context.source_ip` `10.1.2.3`, `192.0.2.10`, `2001:db8::1` and `not-an-ip`, then the last again with `EvalOptions.StrictBuiltinErrors = true`
- **Then** the results are `true`, `false`, `true`, `false` (the invalid address makes the builtin call undefined, as upstream)
- **And** with strict builtin errors the last evaluation throws `RegoEvalException` with code `eval_builtin_error` naming `net.cidr_contains`
- **And** until PG-11 registers the builtin the engine build fails with OPA's undefined-function error and the scenario stays open

#### PAR-INT-17 Decisions from verified JWT claims  `@PO-6 @in-process @gate`
Catalog: AUTH-021 · Upstream: `io.jwt.decode_verify` usage patterns · Deliverable: PG-10 (`io.jwt.*`); PG-36 · Status: Authored
- **Given** `AddCryptoBuiltins()`, `EvalOptions.Now = 2026-03-09T10:00:00Z`, a 32-byte HMAC key generated at test time and added as `data.jwt.secret`, and HS256 tokens built at test time with `System.Security.Cryptography`: valid (`sub: alice`, `roles: ["editor"]`, `iss: https://issuer.example.test`, `exp` = Now + 300 s); expired (`exp` = Now - 1 s); the valid token with one signature byte changed; one with `iss: https://evil.example.test`; one signed with a different key
- **When** `data.app.authz.allow` is evaluated for `write docs` with each token as `input.token` (no `input.user`; identity comes from `sub`)
- **Then** the valid token gives `true`; the other four give `false`, and no evaluation throws
- **And** `data.app.authz.decision.reasons` for the expired token is `["invalid token"]`
- **And** until PG-10 registers `io.jwt.decode_verify` the engine build fails with OPA's undefined-function error and the scenario stays open

#### PAR-INT-18 Revoking a permission takes effect on the next engine build  `@PO-6 @in-process @gate`
Catalog: AUTH-025 · Upstream: – · Deliverable: PG-36 · Status: Authored
- **Given** engine A built from the common setup and `qa = A.Prepare("data.app.authz.allow")`
- **When** engine B is built from the same policy with `user_roles.alice = []`, and both `qa` and B's prepared query evaluate `alice write docs`
- **Then** B returns `false`; `qa` still returns `true` (A keeps its snapshot, E2E-P1-14)
- **And** a query prepared on B after the rebuild never returns `true` for `alice` across 100 evaluations

#### PAR-INT-19 Entitlements fetched from an external service  `@PO-6 @in-process @gate`
Catalog: AUTH-028 · Upstream: `http.send` usage patterns · Deliverable: PG-12 (`http.send`); PG-36 · Status: Authored
- **Given** `AddNetBuiltins(handler)` with a stub `HttpMessageHandler` that records requests and answers `GET https://entitlements.example.test/v1/users/alice` with `200 {"entitlements":["reports:export"]}`, `.../bob` with `404`, and throws `HttpRequestException` for `.../carol`; the policy calls `http.send` with `raise_error: false` and `timeout: "2s"`
- **When** `data.app.authz.allow` is evaluated for `alice`, `bob` and `carol` with action `export reports`
- **Then** the results are `true`, `false`, `false`, and no evaluation throws
- **And** the stub recorded exactly 3 requests, each `GET` to the user's URL, and no other transport was used
- **And** until PG-12 registers `http.send` the engine build fails with OPA's undefined-function error and the scenario stays open

#### PAR-INT-20 An API gateway enforces OpaNet.Server decisions  `@PO-7 @process @ci-only @scope-gated`
Catalog: AUTH-029 · Upstream: OPA HTTP API authorization pattern (`POST /v1/data/httpapi/authz/allow`) · Deliverable: PG-25 · Status: Scope-gated
- **Given** OpaNet.Server started as in the PAR-SRV common setup with a policy allowing `GET /finance/salary/<user>` only for that user; a loopback backend on `127.0.0.1:0` that counts hits and returns `{"salary":100}`; a loopback test gateway (YARP) that asks the server with `{"input":{"method","path","user"}}` before forwarding
- **When** the client calls the gateway as `alice` for `/finance/salary/alice`, as `bob` for `/finance/salary/alice`, then again as `alice` after the server is stopped
- **Then** the first returns 200 with the backend body; the second returns 403 and the backend hit count stays 1; the third returns 503 (fail closed) and the backend hit count stays 1
- **Cleanup** stop the gateway and backend; PAR-SRV common cleanup for the server

#### PAR-INT-21 Configuration-as-code checks for Terraform plans, deployments and cloud resources  `@PO-4 @local-fs @gate`
Catalog: AUTH-032, AUTH-033, AUTH-034 · Upstream: conftest-style usage of `opa eval --fail-defined` · Deliverable: PG-36 · Status: Authored
- **Given** `testdata/integration/{terraform,cicd,cloud}` copied into `TempDirFixture`: a `terraform show -json` plan whose `resource_changes` create `aws_s3_bucket.logs` with `acl: "public-read"` and `aws_s3_bucket.data` with `acl: "private"`; `deploy.json` `{"environment":"prod","approvals":[]}` and a copy with `approvals: ["lead"]`; `resources.json` with storage accounts `st1` (`supportsHttpsTrafficOnly: false`, `minimumTlsVersion: "TLS1_0"`) and `st2` (compliant)
- **When** the facade evaluates `data.terraform.deny` and `data.cloud.deny`; and `opanet eval --fail-defined -d cicd/ -i <deploy file> 'data.cicd.deny[_]'` runs in-process for both deploy files
- **Then** `data.terraform.deny` is exactly `{"aws_s3_bucket.logs must not be public"}`; `data.cloud.deny` is exactly `{"storage account \"st1\" must require HTTPS", "storage account \"st1\" must use TLS1_2"}`
- **And** the unapproved deploy exits 1 and stdout contains `deployment to prod requires 1 approval`; the approved deploy exits 0 with output `{}`
- **Cleanup** `TempDirFixture` deletes the directory

## TS-29 Extensibility and plugins

The scope-gated `NEW-PLG-*` scenarios assume the OpaNet.Server plugin manager of PG-28 hosted in-process (the .NET
equivalent of upstream's `plugins.Manager` with a registered factory; Go plugin loading itself is N/A). They use a
recording test plugin `recorder` that logs every lifecycle call with a sequence number. The in-scope scenarios
(`PAR-EXT-08`, `PAR-EXT-09`) use only today's facade: `IBuiltinImplementation`, `ConfigureBuiltins` and
capabilities files.

#### PAR-EXT-03 Custom plugins are registered, started in dependency order, stopped and disposed  `@PO-7 @in-process @gate @scope-gated`
Catalog: PLG-001, PLG-003, PLG-004, PLG-005, PLG-010, PLG-018 · Upstream: `v1/plugins` (`Manager.Register`, `Factory.Validate/New`, `Start`, `Stop`), `v1/runtime` plugin tests · Deliverable: PG-25, PG-28 · Status: Scope-gated
- **Given** an in-process OpaNet.Server host with factories `recorder` and `recorder2` registered, where `recorder2` declares a dependency on `recorder`, and config `plugins: {recorder: {x: 1}, recorder2: {}}`
- **When** the host starts, serves one decision, and is disposed
- **Then** the recorded calls are, in order: `Validate(recorder)`, `Validate(recorder2)`, `New(recorder)`, `New(recorder2)`, `Start(recorder)`, `Start(recorder2)`, `Stop(recorder2)`, `Stop(recorder)`, and each plugin's `Dispose` exactly once
- **And** `New(recorder)` received the validated config `{"x":1}`; the decision was served after both `Start` calls returned
- **And** after disposal both plugins report 0 active timers and 0 open handles
- **Cleanup** dispose the host (asserted above)

#### PAR-EXT-04 Plugin configuration errors and failures are surfaced and rolled back  `@PO-7 @in-process @gate @scope-gated`
Catalog: PLG-002, PLG-007, PLG-008 · Upstream: `v1/plugins` (validation errors, plugin status `ERROR`), `/health?plugins` · Deliverable: PG-25, PG-28 · Status: Scope-gated
- **Given** the PAR-EXT-03 host setup and three variants: (1) config `recorder: {x: "bad"}`; (2) `recorder2.Start` throws `InvalidOperationException("boom")`; (3) after start, `recorder2` reports status `ERROR` with message `lost connection`
- **When** the host starts with each variant; in (3) the test then requests a decision, `GET /health?plugins` and `GET /health`
- **Then** (1) startup fails with an error naming plugin `recorder` and field `x`, and no `New` or `Start` call is recorded
- **And** (2) startup fails with an error containing `recorder2` and `boom`; `Stop(recorder)` and both `Dispose` calls are recorded (the started plugin is rolled back)
- **And** (3) the decision is still served; `/health?plugins` is 500 naming `recorder2`; `/health` is 200; `recorder` stays `OK`
- **Cleanup** dispose the host; every created plugin is disposed exactly once

#### PAR-EXT-05 Custom decision logger and status listener receive events  `@PO-7 @in-process @gate @scope-gated`
Catalog: PLG-011, PLG-012 · Upstream: `v1/plugins/logs` (custom `Logger` plugin), `v1/plugins/status` (`RegisterListener`) · Deliverable: PG-28 · Status: Scope-gated
- **Given** an in-process OpaNet.Server host with a custom decision-logger plugin set as `decision_logs.plugin` and a status listener registered, and a bundle with revision `r1`
- **When** 3 decisions are requested on `POST /v1/data/x/allow`
- **Then** the logger received exactly 3 events, each with a `decision_id` equal to the one in its HTTP response, `path: "x/allow"`, the request `input` and `result`
- **And** the listener received a status report naming bundle `b` at revision `r1` and every plugin with state `OK`
- **And** a logger that throws on one event does not fail the decision request
- **Cleanup** dispose the host

#### PAR-EXT-06 A custom authentication plugin signs control-plane requests  `@PO-7 @loopback-http @gate @scope-gated`
Catalog: PLG-013 · Upstream: `v1/plugins/rest` (`HTTPAuthPlugin`, REST-custom credentials) · Deliverable: PG-29 · Status: Scope-gated
- **Given** a loopback bundle service on `127.0.0.1:0` that returns 401 unless header `X-Test-Auth: token-1` is present; an in-process OpaNet.Server host whose service `s` uses `credentials.plugin: testauth`, a registered plugin that adds that header
- **When** the host downloads bundle `b`; then the plugin is reconfigured to send `token-2`
- **Then** the first download activates the bundle and the service saw the header once; after reconfiguration the next poll gets 401, the bundle stays at the old revision and the status reports the download error with code 401
- **And** client logs never contain `token-1` or `token-2`
- **Cleanup** dispose the host; the fixture disposes the service

#### PAR-EXT-07 A custom store provider backs data reads and writes  `@PO-7 @in-process @gate @scope-gated`
Catalog: PLG-014 · Upstream: STO-custom (`storage.Store` implementations, transactions) · Deliverable: PG-31 · Status: Scope-gated
- **Given** an in-process OpaNet.Server host configured with a recording custom store that starts with `{"users":{"ann":{"role":"admin"}}}`
- **When** `GET /v1/data/users/ann`, then `PUT /v1/data/users/bob` with `{"role":"dev"}`, then a `PUT` that the store rejects in commit
- **Then** the read returns `{"result":{"role":"admin"}}` and the store recorded one read transaction; the write is committed once and visible to the next read
- **And** the rejected write returns upstream's error status, the store recorded an abort, and the data is unchanged
- **Cleanup** dispose the host

#### PAR-EXT-08 A new builtin is added through a plug-in package and a capabilities file  `@PO-6 @in-process @gate`
Catalog: PLG-015 · Upstream: `SDK-rego-builtins` (`rego.Function1`), custom capabilities files · Deliverable: PG-17 (declaration API; today's path needs no product change) · Status: Authored
- **Given** a test extension `AddAcmeBuiltins(this IBuiltinRegistryBuilder)` shaped like `OpaNet.Builtins.Crypto` that adds `acme.lookup` (an `IBuiltinImplementation` returning `"v"` for `"k"`), and a capabilities file = the supported profile plus `{"name":"acme.lookup","decl":{"type":"function","args":[{"type":"string"}],"result":{"type":"string"}}}`
- **When** engines are built with `ConfigureBuiltins(b => b.AddAcmeBuiltins())` and `WithCapabilities(Capabilities.Load(<file>))`, and `acme.lookup("k")` and `acme.lookup(1)` are compiled and evaluated
- **Then** `acme.lookup("k")` returns `"v"`; `acme.lookup(1)` fails to compile with `rego_type_error` naming `acme.lookup` with `have: (number)` and `want: (string)`
- **And** with the default profile (no capabilities file) the same call fails with OPA's undefined-function `rego_type_error` (C-12), and with the capabilities file but no implementation `Build()` throws `RegoConfigurationException` code `opanet_missing_builtins` listing `acme.lookup`
- **And** adding `acme.lookup` twice throws `ArgumentException`
- **And** when the implementation throws `BuiltinException("lookup failed")` or `InvalidOperationException("lookup failed")`, the call is undefined by default, and with `EvalOptions.StrictBuiltinErrors = true` evaluation throws `RegoEvalException` code `eval_builtin_error` with message `acme.lookup: lookup failed`
- **Cleanup** none

#### PAR-EXT-09 A custom builtin is called safely from concurrent evaluations  `@PO-6 @in-process @gate`
Catalog: PLG-016 · Upstream: `v1/rego` concurrent `PreparedEvalQuery.Eval` with custom functions · Deliverable: PG-17 · Status: Authored
- **Given** the PAR-EXT-08 setup with a second builtin `acme.echo(number) => number` that returns its argument and records each call's `BuiltinContext`, and one `PreparedQuery` for `x := acme.echo(input.n)`
- **When** 64 `EvaluateAsync` calls run in parallel with inputs `{"n": 0}` to `{"n": 63}`, one of them with an already-cancelled `CancellationToken`
- **Then** the 63 uncancelled calls each return `x` equal to their own `n`; the cancelled call throws `RegoEvalException` code `eval_cancel_error`
- **And** `acme.echo` was invoked at most 64 times, and no two evaluations observed the same `BuiltinContext.QueryCache` instance
- **Cleanup** none

## TS-30 Fuzz and regression testing

#### PAR-FUZZ-01 Parser fuzz: mutated modules never throw and stay lossless  `@PO-3 @in-process @gate`
Catalog: FUZ-001 · Upstream: `v1/ast` Go fuzz targets (OSS-Fuzz) for parsing · Deliverable: PG-35`tests/OpaNet.Fuzz`, committed seeds and regression inputs, gate budgets, ci-only extended job) · Status: Authored
- **Given** every embedded corpus module as the seed corpus, the committed seeds in `testdata/fuzz/parser/seeds.txt`, and mutators that delete, insert, duplicate or swap bytes and tokens, unbalance brackets, and insert `U+FEFF`, `U+0000`, lone-surrogate escapes and 4-byte UTF-8 characters; gate budget 2,000 mutants
- **When** each mutant is parsed by `OpaNet.Syntax` at V1 and at V2, with a 5-second per-input watchdog
- **Then** no exception escapes the parser and every parse finishes within the watchdog
- **And** printing the tree reproduces the mutant byte for byte (the lossless invariant of E2E-P2-01)
- **And** every diagnostic has code `rego_parse_error` and a location inside the text; a mutant with no diagnostics formats idempotently (format twice gives the same text, E2E-P2-12)
- **And** (harness rule for every `NEW-FUZ` target) randomness comes only from `System.Random(seed)` with seeds from the committed file, nothing reads the clock, DNS or network (C-40, C-43), and a failing input is written to `TestResults/fuzz/<target>/<seed>-<iteration>.*` with the seed and iteration printed; the ci-only job `fuzz-extended` runs the same targets with `OPANET_FUZZ_BUDGET` at 100 times the gate budget and never blocks the gate
- **Cleanup** `TestResults/fuzz/parser/` is overwritten by the next run; failing inputs are kept as test artifacts

#### PAR-FUZZ-02 Compiler fuzz: generated modules compile or fail only with OPA compile error codes  `@PO-3 @in-process @gate`
Catalog: FUZ-002 · Upstream: `v1/ast` Go fuzz target that parses and compiles modules · Deliverable: PG-35 · Status: Authored
- **Given** a grammar-based generator seeded from `testdata/fuzz/compiler/seeds.txt` that emits syntactically valid v1 and v2 modules with complete, partial and function rules, `else`, `default`, comprehensions, `every`, `with`, `and`/`or`, references to undefined rules, recursion and unsafe variables; gate budget 1,000 modules
- **When** each module is compiled with `RegoEngineBuilder.Build()` (default supported capabilities) and with `CompilerPipeline.StopAfter("CheckTypes")`, with a 10-second watchdog
- **Then** each either builds or throws `RegoCompileException` whose error codes are all in {`rego_parse_error`, `rego_compile_error`, `rego_type_error`, `rego_unsafe_var_error`, `rego_recursion_error`}; no other exception type escapes
- **And** compiling the same module twice gives the same error list in the same order
- **And** every error reported by `StopAfter("CheckTypes")` is also reported by the full compilation
- **Cleanup** as PAR-FUZZ-01, under `TestResults/fuzz/compiler/`

#### PAR-FUZZ-03 Evaluator fuzz: generated queries terminate, are deterministic and fail only with OPA evaluation codes  `@PO-1 @in-process @gate`
Catalog: FUZ-003 · Upstream: `v1/topdown` evaluation invariants · Deliverable: PG-35 · Status: Authored
- **Given** modules from PAR-FUZZ-02's generator that compile, seeded random JSON inputs (integers with 400 digits, `1e400`, deep objects, Unicode keys), `EvalOptions.Seed = 42`, `EvalOptions.Now` fixed at `2026-01-01T00:00:00Z`, `EvalOptions.Timeout = 2 s`; gate budget 500 evaluations
- **When** each prepared query is evaluated twice with the same input and options, once with `Trace = Off` and once with `Trace = Full`
- **Then** each evaluation returns a `ResultSet` or throws `RegoEvalException` with a code in {`eval_conflict_error`, `eval_type_error`, `eval_builtin_error`, `eval_cancel_error`}; no other exception type escapes
- **And** both evaluations give equal results or the same error code, and the full trace never holds more than 50,000 events
- **And** every result value serialises to JSON and reads back equal (`RegoJson` round trip)
- **Cleanup** as PAR-FUZZ-01, under `TestResults/fuzz/evaluator/`

#### PAR-FUZZ-04 JSON and YAML readers: malformed input gives a typed error, valid input stays exact  `@PO-1 @in-process @gate`
Catalog: FUZ-004, FUZ-005 · Upstream: `v1/util` JSON decoding (`UseNumber`), `v1/loader` YAML (YAML 1.2 core schema, CHG-1.21-yaml12) · Deliverable: PG-35 · Status: Authored
- **Given** seeds from corpus `input` and `data` documents and bundle YAML fixtures, mutated and extended with boundary values: 400-digit integers, `1e400`, `-0`, lone-surrogate escapes, a UTF-8 BOM, `NUL`, 10,000 levels of nesting; for YAML also a 10-level alias expansion bomb, `!!binary` tags, and multi-document streams; gate budget 2,000 inputs per reader
- **When** each input is read by the JSON path used for `PreparedQuery.EvaluateAsync(JsonDocument)` and `RegoEngineBuilder.AddData`, and by `YamlData` (bundle `data.yaml`)
- **Then** valid JSON round-trips through `RegoValue`: number text is unchanged (`1e400` stays `1e400`) and strings keep their code points
- **And** malformed input fails with a typed error (`JsonException` for input, `opanet_invalid_bundle` for bundle data) and never with `StackOverflowException`, `NullReferenceException` or `IndexOutOfRangeException`; 10,000-level nesting fails with a depth error
- **And** the alias bomb is rejected within 5 seconds with less than 64 MB allocated on the reading thread (`GC.GetAllocatedBytesForCurrentThread`)
- **And** a generated value written as JSON and as YAML reads back to equal `RegoValue`s
- **Cleanup** as PAR-FUZZ-01, under `TestResults/fuzz/readers/`

#### PAR-SEC-10 Designer host request-body fuzz never yields 500 and never escapes the workspace  `@PO-10 @designer-host @gate`
Catalog: FUZ-006 · Upstream: `v1/server` request decoding (mapped to the designer host; the OPA REST server is scope-gated, PG-25) · Deliverable: PG-35 · Status: Authored
- **Given** the designer host started in-process by `DesignerHostFactory` on loopback with a workspace in `TempDirFixture`, and a seeded body generator that mutates valid `POST /api/v1/eval` bodies (wrong types, missing `query`, `timeoutMs` of `-1` and `999999999`, `regoVersion: 0`, invalid UTF-8, 2 MiB bodies, `input` nested 10,000 deep) and `PUT /api/v1/workspaces/{id}/files/{path}` requests with paths `../x.rego`, `%2e%2e/x.rego`, `a/../../x.rego` and names containing `NUL`; gate budget 500 requests
- **When** the requests are sent through the host's `HttpClient`
- **Then** every response status is one of 200, 400, 408, 412, 413 and 422, never 500, and every non-200 body has the host's error shape
- **And** bodies over 1 MiB get 413 (C-63), `timeoutMs` above 30 s is clamped (E2E-P7-10), and no file is created outside the workspace directory (C-62)
- **And** after the run `GET /healthz` returns 200 and `POST /api/v1/eval` with `authz.rego` and input `{"user":{"admin":true}}` returns `true`
- **Cleanup** the host is disposed and `TempDirFixture` deletes the workspace; a failed delete fails the test and prints the path

#### PAR-FUZZ-05 Bundle archive and manifest fuzz: a typed error, never a crash or a path escape  `@PO-5 @in-process @gate`
Catalog: FUZ-007, FUZ-008 · Upstream: `v1/bundle` reader (`SizeLimitBytes`, path cleaning, manifest validation) · Deliverable: PG-21; PG-35 · Status: Authored
- **Given** seed archives from E2E-P5-02 and `opanet build`, mutated in memory: truncated gzip, corrupted tar headers, entries named `../evil.rego`, `/abs.rego` and `C:\x.rego`, symlink and hard-link entries, duplicate paths, entries declaring 2 GiB, and a gzip bomb; and seed manifests mutated to wrong types (`"roots": "a"`, `"revision": 1`, `"rego_version": "2"`), out-of-range versions (`0`, `3`), overlapping roots, invalid `file_rego_versions` globs, unknown fields and 10,000 roots; reader size limit set to 1 MiB; gate budget 1,000 archives
- **When** each archive is read with `TarGzBundleSource` and `BundleReader` from a `MemoryStream`
- **Then** each read succeeds or fails with `opanet_invalid_bundle` (or `opanet_invalid_rego_version` for version values, C-2); no other exception type escapes
- **And** no module or data path resolves outside the bundle root, and link entries are never followed
- **And** the gzip bomb and the 2 GiB entries fail before more than the 1 MiB limit is buffered, with an error naming the entry
- **And** unknown manifest fields are ignored as upstream ignores them, and every archive that reads successfully writes back through `BundleWriter` to byte-identical output twice
- **Cleanup** as PAR-FUZZ-01, under `TestResults/fuzz/bundles/`

#### PAR-FUZZ-06 Regex builtin fuzz: RE2 translation is total and linear-time  `@PO-2 @in-process @gate`
Catalog: FUZ-009 · Upstream: Go `regexp/syntax` (RE2) acceptance; C-13 · Deliverable: PG-06; PG-35 · Status: Authored
- **Given** the `regex.*` builtins of PG-06, seeded random RE2 patterns (classes, `\pL`, `(?i)`, `(?U)`, `{0,1000}` repetition, nested groups, `(?P<name>...)`), patterns using constructs RE2 rejects (look-behind, back-references, .NET `(?<name>...)` where RE2 differs), and random subjects of up to 10,000 code points; gate budget 1,000 calls
- **When** `regex.match`, `regex.find_n`, `regex.split` and `regex.replace` are evaluated
- **Then** each call returns a value or fails with `eval_builtin_error`; no `RegexMatchTimeoutException` or other exception escapes
- **And** every pattern with a construct RE2 rejects fails, and every call completes within 1 second (NonBacktracking)
- **And** 200 committed pattern/subject pairs give results equal to `opa eval` goldens produced off-gate with opa 1.23.0
- **Cleanup** as PAR-FUZZ-01, under `TestResults/fuzz/regex/`

#### PAR-FUZZ-07 JWT and crypto parser fuzz: malformed tokens, keys and certificates never verify and never crash  `@PO-2 @in-process @gate`
Catalog: FUZ-010, FUZ-011 · Upstream: `v1/topdown/tokens.go`, `crypto.go` · Deliverable: PG-09, PG-10; PG-35 · Status: Authored
- **Given** `AddCryptoBuiltins()`, `EvalOptions.Now` fixed, keys generated at test time, and seeds from the corpus tokens, PEM keys and certificates, mutated: base64url corruption, header JSON with wrong types (`"alg": 1`), `"alg": "none"`, 1 to 5 segments, a 1 MB `kid`, DER length overflows, PEM blocks with wrong labels, truncated certificates and 0-byte keys; gate budget 1,000 calls per builtin
- **When** `io.jwt.decode`, `io.jwt.decode_verify`, `io.jwt.verify_rs256`, `crypto.x509.parse_certificates`, `crypto.x509.parse_rsa_private_key` and `crypto.parse_private_keys` are evaluated
- **Then** each call returns a value or fails with `eval_builtin_error`; no exception escapes
- **And** `io.jwt.decode_verify` never returns `true` in its first element for a token whose header, payload or signature bytes were mutated, and `"alg": "none"` never verifies
- **And** each call completes within 1 second with less than 16 MB allocated on the evaluating thread
- **Cleanup** as PAR-FUZZ-01, under `TestResults/fuzz/crypto/`

#### PAR-FUZZ-08 JSON Patch fuzz: `json.patch` is total and consistent with upstream  `@PO-2 @in-process @gate`
Catalog: FUZ-012 · Upstream: `v1/topdown/json.go` (`json.patch`, RFC 6902) · Deliverable: PG-05; PG-35 · Status: Authored
- **Given** `json.patch` from PG-05, seeded generated documents and patch lists with `add`, `remove`, `replace`, `move`, `copy`, `test` and unknown ops, and paths such as `/a/~1b`, `/-`, out-of-range indexes and the invalid escape `~2`; gate budget 1,000 calls; 300 committed cases with `opa eval` goldens produced off-gate
- **When** `json.patch(doc, patch)` is evaluated
- **Then** each call returns a value, is undefined, or fails with `eval_builtin_error`, exactly as the golden records for the 300 committed cases; no other exception escapes
- **And** for generated cases `json.patch(d, [])` equals `d`, a `test` op on the current value at a valid path succeeds, and `add` of a new key followed by `remove` of it returns `d`
- **Cleanup** as PAR-FUZZ-01, under `TestResults/fuzz/jsonpatch/`

#### PAR-FUZZ-09 Schema fuzz: random JSON Schemas never crash type checking and never fetch remotely  `@PO-3 @in-process @gate`
Catalog: FUZ-013 · Upstream: `v1/ast/schema.go`, `gojsonschema` (`json.match_schema`, `json.verify_schema`), CHG-1.20-allow-net · Deliverable: PG-13; PG-35 · Status: Authored
- **Given** seeded generated schemas (draft-04 and draft-07 keywords, `$ref` chains including cycles `#/definitions/a` → `b` → `a`, `allOf` and `anyOf` with 50 members, invalid `type` values, remote `$ref`s to `https://schemas.example.test/x.json`), a recording stub `HttpMessageHandler`, and capabilities with an empty `allow_net`; gate budget 500 schemas
- **When** each schema is added with `RegoEngineBuilder.AddSchema("input", ...)` with `WithTypeCheckAnnotations(true)` and a module reading `input.a.b.c` is built; and, once PG-13 lands, `json.match_schema` and `json.verify_schema` are evaluated on generated documents
- **Then** each build succeeds or fails with `rego_type_error` (schema errors reported as upstream reports them); no other exception escapes and every build finishes within 5 seconds, cycles included
- **And** the stub handler records zero requests, because `allow_net` is empty
- **Cleanup** as PAR-FUZZ-01, under `TestResults/fuzz/schema/`

#### PAR-CMP-13 Malformed Wasm modules in bundles fail cleanly  `@PO-8 @in-process @gate @scope-gated`
Catalog: FUZ-014 · Upstream: `internal/wasm` module loading, bundle `policy.wasm` · Deliverable: PG-32 · Status: Scope-gated
- **Given** PD-3 has lifted Wasm (PD-4 recommends never lifting), seed `policy.wasm` files built from corpus policies, and mutations: truncation, wrong magic number, wrong ABI version globals, oversized memory imports and missing exports; gate budget 200 modules
- **When** each mutated module is placed in an in-memory bundle and loaded and evaluated
- **Then** each load fails with a typed bundle or Wasm error naming `policy.wasm`, or evaluates; the host process never crashes
- **And** memory use stays under the configured Wasm memory limit
- **Cleanup** as PAR-FUZZ-01, under `TestResults/fuzz/wasm/`

#### PAR-FUZZ-10 Data path fuzz: unusual keys mount and read back exactly  `@PO-1 @in-process @gate`
Catalog: FUZ-015 · Upstream: `v1/storage` path parsing (`ParsePath`, `ParsePathEscaped`), `v1/bundle` data mounting · Deliverable: PG-35 · Status: Authored
- **Given** seeded generated keys: the empty string, `.`, `/`, `%2F`, `~1`, keywords (`if`, `in`), emoji, `U+0000`, 1,000-character keys and number-like strings (`"01"`); data trees using them; `RegoEngineBuilder.AddData(doc, path)` paths containing such segments; and in-memory bundles whose directory names use them; gate budget 500 trees
- **When** each tree is added and every leaf is read with a query that addresses keys as string terms (for example `data["a/b"]["%2F"]`) and through `walk(data)`
- **Then** every leaf reads back equal to what was written, and a key containing `/` is never split into two path segments
- **And** a path that cannot be mounted fails with a typed error naming it (`ArgumentException` for `AddData`, `opanet_invalid_bundle` for bundles); no other exception escapes
- **And** an open read snapshot taken before a rebuild still reads the old values (snapshot isolation, E2E-P1-14)
- **Cleanup** as PAR-FUZZ-01, under `TestResults/fuzz/datapaths/`

#### PAR-FUZZ-11 Capabilities and designer options fuzz: invalid configuration fails with a named field  `@PO-3 @in-process @gate`
Catalog: FUZ-016 · Upstream: `v1/ast/capabilities.go` loading; OPA config parsing is scope-gated (PG-29, PAR-CP-09) · Deliverable: PG-35 · Status: Authored
- **Given** the vendored 1.23.0 `capabilities.json` mutated by seed: missing `builtins`, wrong `decl` types, duplicate builtin names, unknown `features`, `"allow_net": "x"`, truncated JSON; and generated `Designer:*` settings (negative `MaxEvalTimeoutMs`, `MaxRequestBodyBytes` of 0, non-boolean `AllowNetworkBuiltins`, `DefaultEvalTimeoutMs` above `MaxEvalTimeoutMs`); gate budget 500 files and 200 settings sets
- **When** each capabilities file goes through `Capabilities.Load(stream)` and `RegoEngineBuilder.WithCapabilities(...).Build()`, and each settings set configures `DesignerHostFactory`
- **Then** a valid file loads and builds; an invalid one fails with `RegoConfigurationException` or `JsonException` whose message names the offending field or builtin; no other exception escapes
- **And** an invalid settings set stops host startup with an options validation error naming the key, and the host never starts with a body limit of 0 or a negative timeout
- **Cleanup** as PAR-FUZZ-01, under `TestResults/fuzz/config/`

#### PAR-FUZZ-12 Every fuzz target replays its saved crash inputs on the gate  `@PO-1 @in-process @gate`
Catalog: FUZ-017 · Upstream: Go fuzzing's `testdata/fuzz/<Target>/` replay convention · Deliverable: PG-35 · Status: Authored
- **Given** `testdata/fuzz/<target>/regressions/` for every target of PAR-FUZZ-01 to PAR-FUZZ-11, each input with a `.meta.json` recording the fixing change and the expected outcome (result, or error code)
- **When** `FuzzRegressionTests` replays every saved input through its target with the target's watchdog
- **Then** each input gives its recorded outcome and no exception escapes
- **And** an input without a `.meta.json`, or with an outcome that does not match, fails the test naming the file
- **And** the documented fix procedure is: copy the failing input from `TestResults/fuzz/` or the `fuzz-extended` artifact into `regressions/` with its `.meta.json` in the same change as the fix
- **Cleanup** none (inputs are committed)

#### PAR-FUZZ-13 Generated programs agree with `opa` 1.23.0, and an upstream re-sync reports behavior changes  `@PO-1 @golden @off-gate`
Catalog: FUZ-019 · Upstream: the real `opa` binary at the pin; PD-1 re-sync procedure · Deliverable: PG-35; PG-01 (re-sync and parity map) · Status: Authored
- **Given** PAR-FUZZ-02's generator with the committed seed list, a machine with `opa` exactly 1.23.0 on PATH (the version guard of `scripts/regen-goldens.ps1`, E2E-P1-07) and the built `opanet` tool
- **When** `pwsh scripts/fuzz-differential.ps1 -Count 5000` writes each generated program and input to a temp directory and runs `opa eval --format json` and `opanet eval --format json` on it
- **Then** stdout and exit code are equal for every program, except programs where `opanet` exits 2 with `opanet_missing_builtins`, which are counted separately and not treated as mismatches
- **And** each mismatch is written as a candidate differential fixture (`testdata/opa-1.23.0/differential/fuzz-<seed>.rego` with its `opa` output) for review, and the script exits non-zero when any mismatch exists
- **And** during a re-sync (PD-1) the script runs with `-OldOpa <path> -NewOpa <path>` on the same seeds and lists every program whose `opa` output changed between the two versions; that list is attached to the re-sync change and every entry is either accepted as an upstream behavior change or mapped to a parity row (PAR-TRC-01)
- **Cleanup** the temp directory is deleted; candidate fixtures and the mismatch list are kept for review
