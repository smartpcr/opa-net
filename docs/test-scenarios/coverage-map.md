# OPA test catalog: OpaNet coverage map

This page maps every scenario in the imported OPA test catalog ([upstream/](upstream/README.md), 703 scenarios in 30
categories) to the OpaNet scenario that proves it, or records why it does not apply. The OpaNet Gherkin for each
category is in [opanet/](opanet/), and the scenarios that had to be added are in
[catalog-scenarios.md](catalog-scenarios.md).

| | |
| --- | --- |
| Document status | **Design.** The mapping and the new scenarios are authored; no new test code exists and nothing was run. "Existing" means a story scenario (`E2E-P*`) last recorded as passing at the 2026-12-05 close-out (historical evidence). |
| Audience | Test authors, reviewers checking that a catalog item is really covered, and whoever decides scope (PD-3) |

> **Which of these get built is decided by the [coverage vote](../parity/upstream-e2e-scenarios.md#3-coverage-vote).**
> The recommendation keeps 74 of the 222 catalog-derived scenarios (plus the upstream-derived ones they map to); the rest
> are deferred, merged as duplicates, or out under D6 and NG-8.

## How to read the coverage column

| Coverage | Meaning |
| --- | --- |
| existing | Proven today by an existing story scenario `E2E-Pn-nn` (its assertions would fail if the behavior broke). |
| planned | Covered by a `PAR-*` scenario already authored in [upstream-e2e-scenarios.md](../parity/upstream-e2e-scenarios.md). |
| new | Applies to OpaNet (in scope or deferred); a new `PAR-*` scenario was added in [catalog-scenarios.md](catalog-scenarios.md). |
| new-gated | Applies only to an area excluded by D6 (OPA server, plugins, Wasm, ...); a new scenario was added and tagged `@scope-gated`. |
| na | No meaning for OpaNet; the note gives the reason and any .NET equivalent. |

A catalog item that is only partly covered by an existing or planned scenario is marked **new**, and its row lists
both the partial scenario and the new one.

## Summary

| Category | Catalog | OpaNet feature | Scenarios | Existing | Planned | New | New (scope-gated) | N/A |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| TS-01 Rego language | [catalog](upstream/catalog/01-rego-language.md) | [feature](opanet/01-rego-language.feature) | 40 | 36 | 1 | 3 | 0 | 0 |
| TS-02 Parser | [catalog](upstream/catalog/02-parser.md) | [feature](opanet/02-parser.feature) | 15 | 8 | 0 | 6 | 0 | 1 |
| TS-03 Compiler | [catalog](upstream/catalog/03-compiler.md) | [feature](opanet/03-compiler.feature) | 24 | 10 | 7 | 6 | 1 | 0 |
| TS-04 Built-in functions | [catalog](upstream/catalog/04-built-in-functions.md) | [feature](opanet/04-built-in-functions.feature) | 43 | 13 | 26 | 4 | 0 | 0 |
| TS-05 Policy evaluation engine | [catalog](upstream/catalog/05-policy-evaluation-engine.md) | [feature](opanet/05-policy-evaluation-engine.feature) | 30 | 14 | 4 | 11 | 1 | 0 |
| TS-06 Policy management | [catalog](upstream/catalog/06-policy-management.md) | [feature](opanet/06-policy-management.feature) | 15 | 3 | 0 | 11 | 1 | 0 |
| TS-07 Data management | [catalog](upstream/catalog/07-data-management.md) | [feature](opanet/07-data-management.feature) | 18 | 0 | 6 | 2 | 10 | 0 |
| TS-08 REST API | [catalog](upstream/catalog/08-rest-api.md) | [feature](opanet/08-rest-api.feature) | 33 | 0 | 23 | 1 | 9 | 0 |
| TS-09 Bundle management | [catalog](upstream/catalog/09-bundle-management.md) | [feature](opanet/09-bundle-management.feature) | 35 | 5 | 13 | 11 | 6 | 0 |
| TS-10 Discovery | [catalog](upstream/catalog/10-discovery.md) | [feature](opanet/10-discovery.feature) | 15 | 0 | 4 | 0 | 11 | 0 |
| TS-11 Decision logging | [catalog](upstream/catalog/11-decision-logging.md) | [feature](opanet/11-decision-logging.feature) | 22 | 0 | 10 | 0 | 12 | 0 |
| TS-12 Status reporting and health | [catalog](upstream/catalog/12-status-reporting-and-health.md) | [feature](opanet/12-status-reporting-and-health.feature) | 14 | 0 | 8 | 1 | 5 | 0 |
| TS-13 Storage and transactions | [catalog](upstream/catalog/13-storage-and-transactions.md) | [feature](opanet/13-storage-and-transactions.feature) | 20 | 5 | 2 | 6 | 7 | 0 |
| TS-14 Go SDK | [catalog](upstream/catalog/14-go-sdk.md) | [feature](opanet/14-go-sdk.feature) | 20 | 9 | 2 | 7 | 2 | 0 |
| TS-15 WebAssembly | [catalog](upstream/catalog/15-webassembly.md) | [feature](opanet/15-webassembly.feature) | 22 | 0 | 9 | 0 | 11 | 2 |
| TS-16 Command-line interface | [catalog](upstream/catalog/16-command-line-interface.md) | [feature](opanet/16-command-line-interface.feature) | 26 | 9 | 14 | 2 | 1 | 0 |
| TS-17 Policy testing framework | [catalog](upstream/catalog/17-policy-testing-framework.md) | [feature](opanet/17-policy-testing-framework.feature) | 22 | 0 | 13 | 9 | 0 | 0 |
| TS-18 Security | [catalog](upstream/catalog/18-security.md) | [feature](opanet/18-security.feature) | 30 | 1 | 13 | 9 | 6 | 1 |
| TS-19 Concurrency | [catalog](upstream/catalog/19-concurrency.md) | [feature](opanet/19-concurrency.feature) | 15 | 1 | 0 | 8 | 5 | 1 |
| TS-20 Reliability and fault injection | [catalog](upstream/catalog/20-reliability-and-fault-injection.md) | [feature](opanet/20-reliability-and-fault-injection.feature) | 25 | 0 | 1 | 19 | 5 | 0 |
| TS-21 High availability | [catalog](upstream/catalog/21-high-availability.md) | [feature](opanet/21-high-availability.feature) | 16 | 0 | 0 | 4 | 10 | 2 |
| TS-22 Performance | [catalog](upstream/catalog/22-performance.md) | [feature](opanet/22-performance.feature) | 25 | 0 | 0 | 19 | 6 | 0 |
| TS-23 Scalability | [catalog](upstream/catalog/23-scalability.md) | [feature](opanet/23-scalability.feature) | 15 | 0 | 0 | 12 | 3 | 0 |
| TS-24 Observability | [catalog](upstream/catalog/24-observability.md) | [feature](opanet/24-observability.feature) | 22 | 3 | 5 | 8 | 5 | 1 |
| TS-25 Compatibility | [catalog](upstream/catalog/25-compatibility.md) | [feature](opanet/25-compatibility.feature) | 18 | 5 | 1 | 8 | 2 | 2 |
| TS-26 Deployment lifecycle | [catalog](upstream/catalog/26-deployment-lifecycle.md) | [feature](opanet/26-deployment-lifecycle.feature) | 20 | 2 | 4 | 6 | 8 | 0 |
| TS-27 Kubernetes integration | [catalog](upstream/catalog/27-kubernetes-integration.md) | [feature](opanet/27-kubernetes-integration.feature) | 30 | 0 | 1 | 25 | 4 | 0 |
| TS-28 Application and authorization integration | [catalog](upstream/catalog/28-application-and-authorization-integration.md) | [feature](opanet/28-application-and-authorization-integration.feature) | 35 | 0 | 4 | 28 | 1 | 2 |
| TS-29 Extensibility and plugins | [catalog](upstream/catalog/29-extensibility-and-plugins.md) | [feature](opanet/29-extensibility-and-plugins.feature) | 18 | 1 | 2 | 2 | 13 | 0 |
| TS-30 Fuzz and regression testing | [catalog](upstream/catalog/30-fuzz-and-regression-testing.md) | [feature](opanet/30-fuzz-and-regression-testing.feature) | 20 | 1 | 1 | 17 | 1 | 0 |
| **Total** | | | **703** | **126** | **174** | **245** | **146** | **12** |

New scenarios added: **222** (144 in scope or deferred, 78 scope-gated), in tracks
`BI` 4, `BND` 6, `CLI` 4, `CMP` 8, `COMPAT` 4, `CON` 7, `CP` 15, `DEP` 4, `DES` 7, `EMB` 11, `ENG` 3, `EXT` 9, `FUZZ` 13, `INT` 21, `LANG` 9, `NET` 5, `OBS` 17, `PERF` 26, `REL` 15, `SEC` 10, `SRV` 9, `STO` 10, `TST` 5. One new scenario often covers several catalog items.

## What the catalog adds beyond the upstream-derived scenarios

- **Behavior OpaNet already has but no scenario proves** (deliverable PG-33): `trace()` notes, absent and null
  input, `CancellationToken` cancellation, write transactions and abort in `InMemoryStore`, tar path traversal in
  bundles, the designer host's Host/Origin guard and cancel-on-disconnect, engine swap without dropping requests.
- **Compile-time error parity** (PG-34): the vendored v1 corpus asserts only `eval_*` error codes (135
  `eval_builtin_error`, 84 `eval_type_error`, 37 `eval_conflict_error`), so `rego_*` compile errors are proven only
  by a handful of scenarios; new goldens from `opa parse`/`check`/`build` close this.
- **Seeded fuzzing** (PG-35), **integration fixtures** for Kubernetes admission and application authorization run
  through the engine (PG-36), **designer-host observability, health and lifecycle** (PG-37, PG-38),
  **informational performance and scalability runs** (PG-39, never gated, NG-8), and **release engineering** checks
  (PG-40: package lifecycle, public API baseline, more CI platforms, dependency scanning).
- **Scope-gated additions** for the OPA server and agent (data API details, discovery, decision-log buffering, HA,
  deployment packaging PG-41, REPL PG-42) so the cost of lifting D6 is fully visible.

## Notes on the imported catalog

- It is a *proposed* acceptance catalog, not a copy of upstream's tests; its README says so. Most categories use one
  generic Given/When/Then for every row, so items were mapped by title and the OpaNet scenarios state concrete
  assertions.
- A few catalog items were judged misleading and are interpreted in the row note (for example CMP-012 "validate input
  against JSON Schema" is compile-time type checking in OPA; REGO-014 "true AND false" is not Rego syntax).
- Performance and scalability items that ask for regression budgets or SLO breaches conflict with NG-8; the OpaNet
  scenarios report those numbers as information and never fail on them.
- PAR-EMB-09 was retired during the merge (duplicate of PAR-EMB-04); its id is not reused.

## Catalog item detail

### TS-01 Rego language

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| REGO-001 | P0 | Boolean values and expressions | existing | E2E-P4-16, E2E-P1-12, PAR-ENG-01 | in-process / gate | Runnable corpus dirs eqexpr, evaltermexpr, comparisonexpr return true/false and distinguish false from undefined; E2E-P1-12 orders false < true. |
| REGO-002 | P0 | Integer and floating-point values | existing | E2E-P4-16, E2E-P1-13, E2E-P4-18, PAR-ENG-01 | in-process / gate | Corpus arithmetic/test-arithmetic-bignum asserts mixed_add sprintf("%v",[1 + 2.5]) = "3.5"; differential numbers.rego covers big ints and 1e400. |
| REGO-003 | P0 | String and Unicode values | existing | E2E-P4-16, E2E-P1-13, E2E-P4-14, E2E-P4-18, PAR-ENG-01 | in-process / gate | Corpus strings (substring of "aåäö" etc.), aggregates count-runes ("日本語"), differential strings.rego golden. |
| REGO-004 | P0 | Null values | existing | E2E-P4-16, E2E-P1-12, PAR-ENG-01 | in-process / gate | Corpus completedoc/virtualdocs/undos return null values distinct from undefined (completedoc/undefined has want_result [] for p := null if false). |
| REGO-005 | P0 | Array declaration and manipulation | existing | E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus compositereferences/array, indirectreferences/array, nestedreferences. |
| REGO-006 | P0 | Object declaration and manipulation | existing | E2E-P4-16, E2E-P4-14, PAR-ENG-01 | in-process / gate | Corpus compositereferences, objectget, objectunion (runnable); E2E-P4-14 object.union. |
| REGO-007 | P0 | Set declaration and manipulation | existing | E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus sets (set_diff {1,2,3,4} - {1,3} = {2,4}), aggregates count, union, intersection. |
| REGO-008 | P0 | Nested data structures | existing | E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus nestedreferences (data.a[data.h[0][0]]), compositebasedereference, dataderef. |
| REGO-009 | P0 | Variable assignment using := | existing | E2E-P4-16, PAR-ENG-01, PAR-ENG-03 | in-process / gate | Corpus assignments (test-file-level-assignments), logic_operators; PAR-ENG-03 adds the 1.19 unsafe := right-hand side error. |
| REGO-010 | P0 | Unification using = | existing | E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus eqexpr (55 files), inputvalues/loopback composite unification. |
| REGO-011 | P0 | Equality using == | existing | E2E-P4-16, E2E-P1-13, PAR-ENG-01 | in-process / gate | Corpus comparisonexpr (incl. decimals, type-order); E2E-P1-13 1.0 == 1. |
| REGO-012 | P0 | Arithmetic expressions | new | E2E-P4-16, E2E-P4-18, PAR-ENG-01, PAR-LANG-09 | golden / gate | Corpus covers single operators; no corpus case or golden mixes + and * in one expression, so operator precedence and associativity are unasserted. |
| REGO-013 | P0 | Comparison operators | existing | E2E-P4-16, E2E-P1-12, PAR-ENG-01 | in-process / gate | Corpus comparisonexpr 0608-0620, decimals, type-order. |
| REGO-014 | P0 | Logical AND and OR semantics | existing | E2E-P4-08, E2E-P4-09, E2E-P2-04, E2E-P4-07, E2E-P4-16, PAR-ENG-01 | in-process / gate | Body conjunction and multi-definition OR via corpus disjunction; v2 infix and/or via logic_operators (148 cases) and E2E-P4-08/09. |
| REGO-015 | P0 | Negation using not | existing | E2E-P4-06, E2E-P3-07, E2E-P5-08, E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus negation (27 cases incl. test-not-body-rego-v2); v1 vs v2 not semantics proven by E2E-P4-06. |
| REGO-016 | P0 | Membership using in | existing | E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus aggregates, keywordrefs/test-keyword-in, indexing/membership-var-member (in lowered to internal.member_2/3). |
| REGO-017 | P0 | Iteration using some | existing | E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus comparisonexpr, logic_operators/iteration, refheads, indexing use some x in. |
| REGO-018 | P0 | Universal quantification using every | existing | E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus every (35 cases: textbook, empty domain, undefined domain, non_iterable_domain). |
| REGO-019 | P0 | Default rules | existing | E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus defaultkeyword (defaultkeyword/undefined returns 0), test-default-functions. |
| REGO-020 | P0 | Complete rules | existing | E2E-P4-16, E2E-P4-01, PAR-ENG-01 | in-process / gate | Corpus completedoc (16 files). |
| REGO-021 | P0 | Partial set rules | existing | E2E-P4-16, E2E-P4-09, PAR-ENG-01 | in-process / gate | Corpus partialsetdoc, containskeyword. |
| REGO-022 | P0 | Partial object rules | existing | E2E-P4-16, PAR-ENG-01, PAR-ENG-06 | in-process / gate | Corpus partialobjectdoc (identity p[k] := v); ref-head object conflicts 4.6-FU-3/4 are owned by PAR-ENG-06. |
| REGO-023 | P0 | Multiple rule definitions | existing | E2E-P4-16, E2E-P3-14, PAR-ENG-01 | in-process / gate | Corpus disjunction (incremental definitions), partialsetdoc, defaultkeyword (two p := rules plus default). |
| REGO-024 | P0 | Rule evaluation using else | existing | E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus elsekeyword (14 files), logic_operators/default_and_else. |
| REGO-025 | P0 | User-defined functions | existing | E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus functions (25 files incl. default and nested), functionerrors conflicts. |
| REGO-026 | P0 | Function arguments and return values | existing | E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus functions/basic call (output argument form data.test.foo(x, y)), functionerrors/function output conflict. |
| REGO-027 | P0 | Array comprehension | existing | E2E-P4-16, PAR-ENG-01, PAR-ENG-06 | in-process / gate | Corpus comprehensions (array closure, nested); one excluded case (4.6-FU-5) owned by PAR-ENG-06. |
| REGO-028 | P0 | Object comprehension | new | E2E-P4-16, PAR-ENG-01, PAR-LANG-09 | golden / gate | Corpus asserts object comprehension values in YAML; no golden asserts that number keys serialise as JSON string keys in opa eval --format json output. |
| REGO-029 | P0 | Set comprehension | existing | E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus comprehensions/set closure, test-comprehensions-0798 ({z \| z = data.a[_]}). |
| REGO-030 | P1 | Nested comprehensions | existing | E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus comprehensions 0782, 0787, 0790, 0795, 0796, 0798, 0803 nest array/set/object comprehensions. |
| REGO-031 | P0 | Package declaration | existing | E2E-P4-01, E2E-P4-16, E2E-P2-10, PAR-ENG-01 | in-process / gate | Every corpus case queries rules at data.<package>; helloworld; AST JSON of package paths equals opa parse. |
| REGO-032 | P0 | Cross-package imports | existing | E2E-P4-16, PAR-ENG-01, PAR-ENG-03 | in-process / gate | Corpus keywordrefs (15 files) import data.foo.<kw> from package foo and resolve the imported rule; PAR-ENG-03 adds compilecases/imports errors. |
| REGO-033 | P1 | Import aliases | existing | E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus keywordrefs: import data.foo.as as my_if; my_if.bar == 42. |
| REGO-034 | P0 | Input document references | existing | E2E-P4-01, E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus inputvalues (7 files); E2E-P4-01 input.user.admin. |
| REGO-035 | P0 | Base and virtual data references | existing | E2E-P4-16, PAR-ENG-01, PAR-ENG-06 | in-process / gate | Corpus virtualdocs (76 files), baseandvirtualdocs (2 excluded cases, 4.6-FU-1/2, owned by PAR-ENG-06). |
| REGO-036 | P0 | Dynamic references | existing | E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus nestedreferences (data.a[data.h[0][0]]), varreferences, indirectreferences, topdowndynamicdispatch. |
| REGO-037 | P0 | Undefined values | existing | E2E-P4-01, E2E-P4-16, PAR-ENG-01 | in-process / gate | E2E-P4-01 asserts ResultSet.IsUndefined; corpus completedoc/undefined, eqexpr and comparisonexpr undefined cases expect []. |
| REGO-038 | P0 | Variable scoping and shadowing | new | E2E-P3-08, E2E-P3-09, E2E-P4-16, PAR-LANG-09 | golden / gate | Corpus covers comprehension closures and E2E-P3-08/09 cover and/or scoping; no case asserts that a comprehension-local declaration leaves an outer binding of the same name unchanged. |
| REGO-039 | P0 | Data and function replacement using with | existing | E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus withkeyword (45 files, 98 cases; the 21 cases in 4 files that call missing builtins are classified unsupported): input, data, builtin and function mocks. |
| REGO-040 | P1 | Rule metadata and annotations | planned | E2E-P3-11, PAR-LANG-03, PAR-LANG-04 | in-process / gate | rego.metadata.rule/chain are unregistered today (PG-16); PAR-LANG-03 runs corpus regometadatarule/chain and PAR-LANG-04 exposes labels. E2E-P3-11 proves only schemas annotations. |

### TS-02 Parser

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-001 | P0 | Parse valid Rego modules | existing | E2E-P2-01, E2E-P2-10, E2E-P5-09 | golden / gate | Every corpus module round-trips byte for byte and its AST JSON equals opa parse --format json. |
| PAR-002 | P0 | Reject invalid syntax | existing | E2E-P2-02, E2E-P2-14, E2E-P2-06, PAR-CLI-07 | in-process / gate | E2E-P2-02 asserts rego_parse_error and row for 5 broken inputs; column and message parity is PAR-LANG-10 (PAR-011). |
| PAR-003 | P1 | Parse empty policy | new | PAR-LANG-10 | golden / gate | No scenario parses an empty, comment-only or package-only file. |
| PAR-004 | P1 | Parse comments and whitespace | existing | E2E-P2-01, E2E-P2-10, E2E-P2-11, PAR-CLI-07 | golden / gate | Comments are trivia in the lossless tree (byte round trip) and appear in the AST JSON golden; fmt keeps them byte-equal to opa fmt. |
| PAR-005 | P0 | Parse multiline expressions | existing | E2E-P2-01, E2E-P2-10 | golden / gate | Corpus modules contain multi-line arrays, objects, comprehensions and stringinterpolation multi-line templates. |
| PAR-006 | P1 | Parse escaped characters | existing | E2E-P2-10, E2E-P2-09, E2E-P1-13 | golden / gate | Corpus has escapes such as $"\t\n\"" (stringinterpolation) and "\"\\ud800\"" (jsonbuiltins); AST JSON golden asserts decoded values. |
| PAR-007 | P1 | Parse Unicode strings | existing | E2E-P2-10, E2E-P2-09, E2E-P1-13 | golden / gate | Corpus strings/aggregates contain non-ASCII literals; E2E-P2-09 maps code-point columns to UTF-16. |
| PAR-008 | P1 | Parse raw strings | existing | E2E-P2-01, E2E-P2-10 | golden / gate | Backtick raw strings occur in corpus logic_operators, jsonbuiltins, jwt* and graphql modules, all parsed and golden-compared regardless of builtin support. |
| PAR-009 | P0 | Parse reserved keywords | new | E2E-P2-06, E2E-P2-10, PAR-LANG-11 | golden / gate | E2E-P2-06 covers and/or reservation and keywordrefs corpus covers keywords inside refs; bare v1 keywords as rule names or variables are not asserted. |
| PAR-010 | P1 | Parse deeply nested expressions | existing | E2E-P2-08 | in-process / gate | 1,001 nested parentheses give a parse diagnostic and no StackOverflowException. |
| PAR-011 | P1 | Report accurate error location | new | E2E-P2-02, E2E-P2-09, PAR-CLI-07, PAR-LANG-10 | golden / gate | E2E-P2-02 asserts only the row; column and message are not compared with opa (check-broken.txt golden is only stale-checked). |
| PAR-012 | P1 | Reject malformed metadata annotations | new | PAR-LANG-10 | golden / gate | Only 2 corpus files carry METADATA, both valid; no malformed-annotation case exists. |
| PAR-013 | P1 | Parse Rego v0 syntax | na | – |  | Rego v0 is excluded (C-2, D6). Equivalent: a v0 request is rejected with opanet_invalid_rego_version (E2E-P4-04, E2E-P5-07; --compatible v0 in PAR-CLI-21); v0-only syntax at V1/V2 is PAR-LANG-11. |
| PAR-014 | P0 | Parse Rego v1 syntax | new | E2E-P2-01, E2E-P2-06, E2E-P4-06, PAR-LANG-11 | golden / gate | Corpus modules parse at V1; the v1 requirement of if/contains (v0-style bodies rejected) is not asserted. |
| PAR-015 | P2 | Parse extremely large policy files | new | PAR-PERF-01 | in-process / gate | Correctness on very large inputs is gated; parse time is a benchmark only (NG-8). |

### TS-03 Compiler

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| CMP-001 | P0 | Compile valid policy | existing | E2E-P4-01, E2E-P3-09, E2E-P3-03, E2E-P4-16 | in-process / gate | Builder Build() succeeds and decides; stage order mirrors compile.go. |
| CMP-002 | P0 | Detect unsafe variables | existing | E2E-P3-04, E2E-P4-02, E2E-P3-08, E2E-P5-07, PAR-ENG-03 | in-process / gate | rego_unsafe_var_error 'var x is unsafe' at row 2 via pipeline, facade and CLI; PAR-ENG-03 adds compilecases/safety and the 1.19 := rule. |
| CMP-003 | P0 | Detect recursive rules | existing | E2E-P3-04 | in-process / gate | p if q / q if p gives rego_recursion_error naming p and q. Recursion through functions, packages and general ref heads is PAR-LANG-12. |
| CMP-004 | P0 | Detect circular dependencies | new | E2E-P3-04, PAR-LANG-12 | golden / gate | Only same-package rule recursion is asserted; cycles through functions, other packages, import aliases, comprehensions and 1.21 general ref heads are not (LANG-recursion-check is Unverified). |
| CMP-005 | P0 | Detect conflicting rules | new | E2E-P4-10, PAR-ENG-06, PAR-LANG-13 | golden / gate | Eval-time eval_conflict_error is asserted (E2E-P4-10; corpus functionerrors); compile-time conflicts (rule kinds, multiple defaults, function arity) are not. |
| CMP-006 | P0 | Detect invalid function arguments | new | E2E-P3-04, E2E-P3-02, E2E-P4-10, PAR-LANG-14 | golden / gate | Undefined functions are asserted; compile-time argument type and arity errors for builtins and user functions are not. |
| CMP-007 | P0 | Detect type mismatches | existing | E2E-P3-11, E2E-P3-12, E2E-P5-10, E2E-P4-10 | in-process / gate | Schema-typed number/string mismatch is rego_type_error at the rule; runtime-only type errors are eval_type_error. |
| CMP-008 | P0 | Resolve cross-module dependencies | existing | E2E-P3-07, E2E-P4-16, E2E-P5-05 | in-process / gate | Corpus cases with several modules (functions/basic call: 4 modules; keywordrefs) and two-module compilation in E2E-P3-07. |
| CMP-009 | P0 | Resolve imported packages | existing | E2E-P4-16, E2E-P2-06, PAR-ENG-03 | in-process / gate | Corpus keywordrefs resolve import data.foo.<kw> [as alias]; E2E-P2-06 resolves future.keywords imports; PAR-ENG-03 owns compilecases/imports errors. |
| CMP-010 | P0 | Compile multiple modules | existing | E2E-P3-07, E2E-P5-12, E2E-P4-16 | in-process / gate | One compilation of v1 and v2 modules; CLI -d dir and bundles compile every module together. |
| CMP-011 | P0 | Reject conflicting package paths | new | PAR-ENG-06, PAR-CLI-08, PAR-LANG-15 | golden / gate | PAR-ENG-06 (4.6-FU-1) covers a rule under a base-data path and PAR-CLI-08 a bundle data/package conflict; package-versus-rule path conflicts between modules are not asserted. |
| CMP-012 | P1 | Validate input against JSON Schema | existing | E2E-P3-11, E2E-P3-12, E2E-P5-10, PAR-CLI-01, PAR-BI-13 | in-process / gate | Schema annotations and check -s type-check input at compile time; runtime json.match_schema is PAR-BI-13; eval -s is PAR-CLI-01. |
| CMP-013 | P1 | Strict compilation mode | planned | PAR-LANG-02, PAR-CLI-05 | golden / gate | Strict is CLI-only today (StrictChecker) and CheckUnusedImports is a placeholder; PAR-LANG-02 makes it a compiler option with opa check --strict goldens. |
| CMP-014 | P1 | Rule indexing | existing | E2E-P3-13, E2E-P3-14, PAR-BI-05 | in-process / gate | Equality and or-operand indexing are proven; glob/prefix/suffix tries are not ported (PAR-BI-05, PG-06). |
| CMP-015 | P1 | Comprehension indexing | new | E2E-P4-16, PAR-ENG-06, PAR-LANG-16 | in-process / gate | Corpus results stay correct and 4.6-FU-5 is owned by PAR-ENG-06, but no scenario asserts which comprehensions get an index or with which keys. |
| CMP-016 | P0 | Partial evaluation | planned | PAR-LANG-08 | golden / gate | Excluded by D6; PAR-LANG-08 (scope-gated) compares residuals with opa eval -p goldens. |
| CMP-017 | P0 | Unknown input handling | planned | PAR-LANG-08, PAR-CLI-22 | golden / gate | Excluded by D6; unknowns (-u input) and illegal unknowns are asserted by the scope-gated PAR-LANG-08 and PAR-CLI-22. |
| CMP-018 | P0 | Residual policy generation | planned | PAR-LANG-08, PAR-CLI-22 | golden / gate | Excluded by D6; residual queries and support modules equal goldens (scope-gated). |
| CMP-019 | P1 | Dead-code elimination and optimization | new-gated | PAR-CLI-23, PAR-CMP-06 | local-fs / gate | PAR-CLI-23 asserts optimised bundles decide the same; it does not compare the pruned module contents with opa build -O output. |
| CMP-020 | P1 | Capability-constrained compilation | existing | E2E-P3-02, E2E-P3-01, E2E-P4-03, E2E-P5-07, PAR-BND-07, PAR-CLI-05 | in-process / gate | Builtins outside the profile are OPA type errors and a full-profile request fails with opanet_missing_builtins; feature-level constraints (template_strings, future keywords) are PAR-BND-07. |
| CMP-021 | P0 | Compile policy to WebAssembly | planned | PAR-CMP-05, PAR-CLI-23 | process / ci-only | Excluded by D6; PD-4 recommends never lifting. PAR-CMP-05 (scope-gated). |
| CMP-022 | P1 | Compile policy to intermediate representation | planned | PAR-CMP-04, PAR-CLI-23 | golden / gate | Excluded by D6; plan JSON equals goldens (scope-gated). |
| CMP-023 | P1 | Data filtering compilation | planned | PAR-CMP-02, PAR-CMP-03 | container / ci-only | Excluded by D6; UCAST/SQL/Lucene filters run against real databases (scope-gated). |
| CMP-024 | P0 | Evaluation equivalence before and after optimization | new | PAR-CLI-23, PAR-BI-05, PAR-LANG-17 | in-process / gate | PAR-CLI-23 (scope-gated) covers -O bundles and PAR-BI-05 one affix-index policy; no scenario proves the in-scope optimisations (rule index, comprehension index, early exit) never change corpus results. Split in H0 (ID-10): the in-scope remainder keeps CMP-024 (H3) as case `cmp-024-evaluation-equivalence-before-and-after-optimization`; the PAR-CLI-23 Wasm and -O build steps moved to the `out` case `cmp-024-evaluation-equivalence-before-and-after-optimization-scope-gated`, which keeps catalog id CMP-024 and differs only by the `-scope-gated` name suffix. |

### TS-04 Built-in functions

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| BLT-001 | P0 | Arithmetic | existing | E2E-P4-16, PAR-ENG-01 | in-process / gate | Corpus directory `arithmetic` (runnable) asserts abs(-10)=10, abs(-4), abs(-5) and edge values; E2E-P4-16 fails on any corpus failure. |
| BLT-002 | P0 | Aggregation | existing | E2E-P4-16 | in-process / gate | Corpus directory `aggregates` (runnable) asserts sum([1,2,3,4]) and sum over sets. |
| BLT-003 | P0 | Array operations | existing | E2E-P4-16, PAR-BI-03 | in-process / gate | Corpus directory `array` (partly blocked): array.concat cases test-array-0041..0043 run and pass; array.flatten/array.reverse (PG-05) are planned in PAR-BI-03. |
| BLT-004 | P0 | Set operations | existing | E2E-P4-16 | in-process / gate | Corpus directories `intersection`, `union`, `sets` (runnable) assert intersection() of sets of sets. |
| BLT-005 | P0 | Object operations | existing | E2E-P4-16, E2E-P4-14 | in-process / gate | Corpus directory `objectget` (runnable) asserts object.get with present and default keys; E2E-P4-14 asserts object.union. |
| BLT-006 | P0 | String concatenation | existing | E2E-P4-16 | in-process / gate | Corpus directory `strings` (partly blocked): concat cases test-strings-0882..0886 call no missing builtin and pass. |
| BLT-007 | P0 | String matching | existing | E2E-P4-16 | in-process / gate | Corpus directory `strings`: startswith cases test-strings-0897/0898 (true and false) pass. |
| BLT-008 | P0 | String transformation | existing | E2E-P4-16 | in-process / gate | Corpus directory `strings`: upper("AbCdEf") test-strings-0902 passes. |
| BLT-009 | P0 | String splitting | existing | E2E-P4-16 | in-process / gate | Corpus directory `strings`: split cases test-strings-0903..0905 pass (strings.split_n is PG-04, planned PAR-BI-02). |
| BLT-010 | P0 | Regular expressions | planned | PAR-BI-04 | in-process / gate | regex.* not registered (PG-06); corpus `regexmatch` and RE2 checks in PAR-BI-04. |
| BLT-011 | P0 | Glob matching | planned | PAR-BI-04 | in-process / gate | glob.match not registered (PG-06); corpus `globmatch` (30 files) in PAR-BI-04. |
| BLT-012 | P0 | Type checking | existing | E2E-P4-16 | in-process / gate | Corpus directory `typebuiltin` (runnable) asserts is_number and the other is_* builtins. |
| BLT-013 | P0 | Type conversion | existing | E2E-P4-16 | in-process / gate | Corpus directory `casts` (runnable) asserts to_number("3"), to_number("-42.0"), booleans and null. |
| BLT-014 | P0 | JSON encoding and decoding | existing | E2E-P4-14, E2E-P4-16, PAR-BI-02 | in-process / gate | E2E-P4-14 asserts json.unmarshal of a 20-digit number; corpus `jsonbuiltins` json.unmarshal cases (0925, 0926, number-range, lone-surrogates) run; json.is_valid/marshal_with_options are PG-04. |
| BLT-015 | P0 | YAML encoding and decoding | planned | PAR-BI-02 | in-process / gate | yaml.* not registered (PG-04); PAR-BI-02 asserts yaml.unmarshal with YAML 1.2 core schema and the corpus. |
| BLT-016 | P0 | Base64 encoding | existing | E2E-P4-16, PAR-BI-02 | in-process / gate | Corpus directory `base64builtins` (partly blocked): base64.decode cases 0931..0935 pass; base64.is_valid and base64url.* are PG-04. |
| BLT-017 | P0 | URL encoding | planned | PAR-BI-02 | in-process / gate | urlquery.* not registered (PG-04); corpus `urlbuiltins` in PAR-BI-02. |
| BLT-018 | P0 | Hashing | planned | PAR-BI-08 | in-process / gate | crypto.sha256 etc. in OpaNet.Builtins.Crypto (PG-09); corpus `cryptosha256`, `cryptomd5`, `cryptosha1`. |
| BLT-019 | P0 | HMAC validation | planned | PAR-BI-08 | in-process / gate | Corpus `cryptohmacsha256`, `cryptohmacequal` (PG-09). |
| BLT-020 | P0 | X.509 certificate parsing | planned | PAR-BI-08 | in-process / gate | Corpus `cryptox509parsecertificates` asserts subject and validity JSON shapes (PG-09). |
| BLT-021 | P0 | JWT decoding | planned | PAR-BI-09 | in-process / gate | Corpus `jwtbuiltins` (io.jwt.decode on fixed tokens, no verification) in PAR-BI-09 (PG-10). |
| BLT-022 | P0 | JWT signature verification | planned | PAR-BI-09 | in-process / gate | Corpus `jwtverifyrsa`, `jwtverifyhs*`, `jwtverifyeddsa` include valid and invalid signatures (PG-10). |
| BLT-023 | P0 | JWT verification constraints | planned | PAR-BI-09 | in-process / gate | PAR-BI-09 asserts exp against EvalOptions.Now and corpus `jwtdecodeverify` (iss, aud, nbf, alg constraints). |
| BLT-024 | P0 | Timestamp parsing | planned | PAR-BI-07 | in-process / gate | time.parse_rfc3339_ns in corpus `time` (PG-08). |
| BLT-025 | P0 | Time calculations | planned | PAR-BI-07 | in-process / gate | time.add_date/time.diff in corpus `time` (PG-08). |
| BLT-026 | P0 | Time zones | planned | PAR-BI-07 | in-process / gate | PAR-BI-07 asserts time.date across a DST change in America/New_York on Linux and Windows, plus corpus `time` (time.clock). |
| BLT-027 | P0 | Network CIDR containment | planned | PAR-BI-10 | in-process / gate | Corpus `netcidrcontains` (PG-11). |
| BLT-028 | P0 | Network CIDR overlap | planned | PAR-BI-10 | in-process / gate | Corpus `netcidrintersects` (PG-11). |
| BLT-029 | P0 | DNS resolution | planned | PAR-BI-10 | in-process / gate | PAR-BI-10 asserts net.lookup_ip_addr against a fake IDnsResolver returning the configured set. |
| BLT-030 | P0 | External HTTP calls | new | PAR-BI-11, PAR-BI-12, PAR-BI-17 | loopback-http / gate | Partial: PAR-BI-11 asserts request building and error shape, PAR-BI-12 asserts cache hit counts; neither asserts the returned status_code/body/raw_body of a successful call. |
| BLT-031 | P0 | Graph reachability | planned | PAR-BI-06 | in-process / gate | Corpus `reachable` (PG-07). graph.reachable is missing; walk is implemented. |
| BLT-032 | P0 | Semantic version comparison | planned | PAR-BI-06 | in-process / gate | Corpus `semvercompare` (PG-07). |
| BLT-033 | P0 | Units parsing | planned | PAR-BI-06 | in-process / gate | Corpus `units` (154 cases incl. KiB) (PG-07). |
| BLT-034 | P0 | JSON filtering and removal | planned | PAR-BI-03 | in-process / gate | Corpus `jsonremove`, `jsonfilter` (PG-05). |
| BLT-035 | P0 | JSON patch operations | planned | PAR-BI-03 | in-process / gate | Corpus `jsonpatch` (PG-05). |
| BLT-036 | P0 | Bitwise operations | planned | PAR-BI-03 | in-process / gate | Corpus `bitsand` and the other bits* directories (PG-05). |
| BLT-037 | P0 | Random and nondeterministic functions | new | PAR-BI-14, PAR-ENG-01, PAR-BI-18 | in-process / gate | Partial: PAR-BI-14 asserts seeding and the ND cache, corpus `rand` asserts same-args consistency; no scenario asserts the [0,n) range contract. |
| BLT-038 | P0 | Runtime information | planned | PAR-BI-13 | in-process / gate | PAR-BI-13 asserts opa.runtime() keys with OpaNet's version (PG-13). |
| BLT-039 | P0 | Debugging | new | PAR-BI-19 | in-process / gate | trace() is implemented and unit-tested (SkeletonBuiltinsTests, LogicalOperatorsAndTraceTests) but no E2E-P* or PAR scenario asserts the note; the corpus never calls trace(). |
| BLT-040 | P0 | JSON Schema matching | planned | PAR-BI-13 | in-process / gate | Corpus `jsonschema` (json.match_schema, json.verify_schema) (PG-13). |
| BLT-041 | P0 | Built-in error handling | new | E2E-P4-16, PAR-CLI-05, PAR-BI-20 | in-process / gate | Partial: corpus `casts` test-casts-0827 asserts the strict-mode eval_builtin_error for to_number("broken"); the default undefined half is not asserted by any scenario. PAR-CLI-05 covers the CLI flags only. |
| BLT-042 | P0 | Built-in caching | planned | PAR-BI-11, PAR-BI-12, PAR-LANG-05 | in-process / gate | PAR-BI-11 (max-age served from cache on second evaluation), PAR-BI-12 (force_cache hit count 1 vs 2), PAR-LANG-05 (size limit and eviction). |
| BLT-043 | P0 | Custom built-in functions | planned | E2E-P4-08, PAR-LANG-06 | in-process / gate | PAR-LANG-06 asserts a declared custom builtin returns its implementation's value without a capabilities file (PG-17). E2E-P4-08 registers a test builtin via ConfigureBuiltins but asserts only call counts. |

### TS-05 Policy evaluation engine

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| EVA-001 | P0 | Evaluate policy returning true | existing | E2E-P4-01 | in-process / gate | E2E-P4-01 asserts ResultSet.Allowed = true for admin input through the facade. |
| EVA-002 | P0 | Evaluate policy returning false | existing | E2E-P4-16 | in-process / gate | Corpus directories `completedoc` (test-completedoc-0498 want x: false) and `comparisonexpr` assert a defined false result; E2E-P4-16 fails on any mismatch. |
| EVA-003 | P0 | Evaluate undefined decision | existing | E2E-P4-01 | in-process / gate | E2E-P4-01 rows 3-4 assert IsUndefined = true (not false or null) for a suspended/locked user. |
| EVA-004 | P0 | Evaluate scalar result | existing | E2E-P4-14, E2E-P4-16 | in-process / gate | E2E-P4-14 asserts scalar results (format_int -> "ff", count -> 2); corpus `helloworld` asserts p = 7. |
| EVA-005 | P0 | Evaluate structured JSON result | existing | E2E-P4-14, E2E-P4-18, E2E-P5-06 | in-process / gate | E2E-P4-14 object.union result object; E2E-P4-18 compares serialized structured output with opa eval goldens; E2E-P5-06 the CLI JSON shape. |
| EVA-006 | P0 | Evaluate multiple matching rules | existing | E2E-P4-16 | in-process / gate | Corpus directories `partialsetdoc`, `partialobjectdoc` and `example` (runnable) assert every matching contains/partial rule contributes to the result. |
| EVA-007 | P0 | Evaluate conflicting rule results | existing | E2E-P4-10 | in-process / gate | E2E-P4-10 row 1 asserts eval_conflict_error with upstream text for two complete rules with different values. |
| EVA-008 | P0 | Evaluate missing input | new | PAR-EMB-03 | in-process / gate | PreparedQuery.EvaluateAsync(null) leaves input undefined (documented) but no scenario asserts absent vs null vs {} input. |
| EVA-009 | P0 | Evaluate null input | new | PAR-EMB-03 | in-process / gate | Same scenario as EVA-008: JsonDocument "null" input is a defined null value. |
| EVA-010 | P0 | Evaluate malformed input | new | E2E-P7-09, PAR-CLI-24 | local-fs / gate | The facade takes a parsed JsonDocument/RegoValue, so decoding errors surface in the CLI (-i) and host. E2E-P7-09 covers a malformed host request body (400 opanet_invalid_request) only; the CLI input-file case is unasserted. |
| EVA-011 | P1 | Evaluate large input document | new | E2E-P7-09, PAR-ENG-07 | in-process / gate | E2E-P7-09 asserts the designer host's 1 MiB body limit (413); no scenario evaluates a large input correctly. |
| EVA-012 | P1 | Evaluate deeply nested input | new | PAR-ENG-07 | in-process / gate | RegoJson.DefaultMaxDepth = 512; E2E-P2-08 is about parser nesting of Rego text, not input documents. |
| EVA-013 | P0 | Evaluate cross-package dependencies | existing | E2E-P4-16 | in-process / gate | Corpus directory `keywordrefs` (runnable, e.g. test-keyword-import: package foo imports data.foo.import.bar and asserts true) and `virtualdocs`. |
| EVA-014 | P0 | Evaluate with overridden data | existing | E2E-P4-16 | in-process / gate | Corpus directory `withkeyword` (partly blocked): `with data.*` cases test-withkeyword-1022/1023/1025/1030/1031 call no missing builtin and pass. |
| EVA-015 | P0 | Evaluate with mocked functions | planned | E2E-P4-16, PAR-ENG-01 | in-process / gate | withkeyword/test-with-builtin-mock count-mock cases run today (E2E-P4-16); its `http.send example` case (mock replaces a real call) runs once http.send exists and must pass under PAR-ENG-01. |
| EVA-016 | P1 | Evaluate indexed rules | new | E2E-P3-13, E2E-P3-14, PAR-BI-05, PAR-ENG-08 | in-process / gate | E2E-P3-13/14 assert candidate selection only; PAR-BI-05 compares indexed vs unindexed for affix rules only. No equality-index/corpus equivalence check and no index toggle exists (PG-17). |
| EVA-017 | P1 | Evaluate unindexed rules | new | PAR-BI-05, PAR-ENG-08 | in-process / gate | Same scenario as EVA-016. |
| EVA-018 | P1 | Early-exit optimization | new | PAR-CLI-04, PAR-ENG-08 | in-process / gate | PAR-CLI-04 shows the early-exit effect on num_eval but does not compare decisions with early exit disabled (TD-early-exit, PG-17 toggle). |
| EVA-019 | P0 | Query cancellation | new | E2E-P4-11, PAR-EMB-04 | in-process / gate | E2E-P4-11 proves EvalOptions.Timeout only; cancellation through the CancellationToken argument (and a pre-cancelled token) is unasserted. |
| EVA-020 | P0 | Query timeout | existing | E2E-P4-11, E2E-P7-10, E2E-P7-16 | in-process / gate | E2E-P4-11 asserts eval_cancel_error after EvalOptions.Timeout with a fake TimeProvider; P7-10/P7-16 the host mapping to 408. |
| EVA-021 | P0 | Built-in execution failure | new | E2E-P4-10, E2E-P4-16, PAR-CLI-05, PAR-ENG-09 | in-process / gate | E2E-P4-10 and corpus `casts`/`helloworld` assert the strict error; the default (non-strict) behavior where only the failing expression is undefined and the rest of the decision is evaluated is unasserted. |
| EVA-022 | P0 | Reuse prepared query | existing | E2E-P4-05, E2E-P4-01 | in-process / gate | E2E-P4-01 evaluates one prepared query with 5 inputs; E2E-P4-05 64 calls with alternating inputs, each correct. |
| EVA-023 | P1 | Inter-query caching | planned | PAR-LANG-05 | in-process / gate | No inter-query cache today (PG-17). |
| EVA-024 | P0 | Cache invalidation | new | PAR-BI-11, PAR-LANG-05, PAR-EMB-05 | in-process / gate | PAR-BI-11 asserts a cache hit and PAR-LANG-05 size eviction; neither asserts that an expired entry is refetched and the updated value appears. |
| EVA-025 | P1 | Nondeterministic built-in evaluation | planned | PAR-BI-14 | in-process / gate | PAR-BI-14 asserts seeded, repeatable rand.intn/uuid.rfc4122/time.now_ns and ND cache entries. |
| EVA-026 | P0 | Partial evaluation equivalence | new-gated | PAR-LANG-08, PAR-CMP-07 | in-process / gate | Partial evaluation is excluded (D6, PG-24). PAR-LANG-08 compares residuals with goldens, not residual decisions with direct evaluation. |
| EVA-027 | P1 | Evaluation tracing | existing | E2E-P4-09, E2E-P4-12, E2E-P4-13, PAR-CLI-03 | in-process / gate | E2E-P4-09 asserts exactly one Exit for the rule body, E2E-P4-13 Exit locations, E2E-P4-12 the cap; the OPA pretty format is planned in PAR-CLI-03. |
| EVA-028 | P1 | Evaluation profiling | planned | PAR-CLI-04 | in-process / gate | No profiler today (TOOL-profiler, PG-18). Timings are not comparable; PAR-CLI-04 asserts rows, locations and counts. |
| EVA-029 | P0 | Input isolation between concurrent queries | existing | E2E-P4-05 | in-process / gate | E2E-P4-05 alternates admin and suspended inputs across 64 parallel calls; any cross-over flips a result and fails. A per-call echo check is added under TS-19 CON-001. |
| EVA-030 | P0 | Deterministic results for deterministic policies | existing | E2E-P4-05, E2E-P4-18, E2E-P1-12 | in-process / gate | E2E-P4-05 repeats one decision 64 times; E2E-P4-18 compares serialized output byte for byte with goldens; E2E-P1-12 fixes OPA's total order for sets/objects. |

### TS-06 Policy management

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| POL-001 | P0 | Create new policy | new | E2E-P7-11, PAR-SRV-04, PAR-DES-01 | designer-host / gate | E2E-P7-11 proves create (201) and listing; evaluating the saved file through workspaceId is not asserted anywhere. Designer workspace CRUD is OpaNet's policy-management surface; the REST policies API is scope-gated (PAR-SRV-04). Split in H0 (ID-10): the in-scope remainder keeps POL-001 (H4) as case `pol-001-create-new-policy`; the PAR-SRV-04 policies-API steps moved to the `out` case `pol-001-create-new-policy-scope-gated`, which keeps catalog id POL-001 and differs only by the `-scope-gated` name suffix. |
| POL-002 | P0 | Retrieve policy by ID | new | PAR-SRV-04, PAR-DES-01 | designer-host / gate | No scenario GETs a saved file and compares its body with the stored source. Designer workspace CRUD is OpaNet's policy-management surface; the REST policies API is scope-gated (PAR-SRV-04). Split in H0 (ID-10): the in-scope remainder keeps POL-002 (H4) as case `pol-002-retrieve-policy-by-id`; the PAR-SRV-04 policies-API steps moved to the `out` case `pol-002-retrieve-policy-by-id-scope-gated`, which keeps catalog id POL-002 and differs only by the `-scope-gated` name suffix. |
| POL-003 | P0 | List all policies | existing | E2E-P7-11, PAR-SRV-04 | designer-host / gate | E2E-P7-11 asserts the listing holds exactly the one saved file with its current etag; PAR-DES-01 re-checks with two files. |
| POL-004 | P0 | Update existing policy | new | E2E-P7-11, PAR-SRV-04, PAR-DES-01 | designer-host / gate | E2E-P7-11 proves the If-Match update reaches disk; the decision after the update is not asserted. Split in H0 (ID-10): the in-scope remainder keeps POL-004 (H4) as case `pol-004-update-existing-policy`; the PAR-SRV-04 policies-API steps moved to the `out` case `pol-004-update-existing-policy-scope-gated`, which keeps catalog id POL-004 and differs only by the `-scope-gated` name suffix. |
| POL-005 | P0 | Delete policy | new | E2E-P7-13, PAR-SRV-04, PAR-DES-01 | designer-host / gate | E2E-P7-13 proves DELETE then GET 404; that the decision becomes undefined is not asserted. Split in H0 (ID-10): the in-scope remainder keeps POL-005 (H4) as case `pol-005-delete-policy`; the PAR-SRV-04 policies-API steps moved to the `out` case `pol-005-delete-policy-scope-gated`, which keeps catalog id POL-005 and differs only by the `-scope-gated` name suffix. |
| POL-006 | P0 | Reject syntactically invalid policy | new | E2E-P4-02, PAR-SRV-04, PAR-EMB-06 | in-process / gate | Embedding equivalent of a policy update is rebuilding the engine; E2E-P4-02 proves the compile error but not that the previous engine keeps serving. Server variant: PAR-SRV-04 (scope-gated). Split in H0 (ID-10): the in-scope remainder keeps POL-006 (H1) as case `pol-006-reject-syntactically-invalid-policy`; the PAR-SRV-04 policies-API steps moved to the `out` case `pol-006-reject-syntactically-invalid-policy-scope-gated`, which keeps catalog id POL-006 and differs only by the `-scope-gated` name suffix. |
| POL-007 | P0 | Reject policy with compilation errors | new | E2E-P4-02, PAR-SRV-04, PAR-EMB-06 | in-process / gate | As POL-006, for a compile (not parse) error. Split in H0 (ID-10): the in-scope remainder keeps POL-007 (H1) as case `pol-007-reject-policy-with-compilation-errors`; the PAR-SRV-04 policies-API steps moved to the `out` case `pol-007-reject-policy-with-compilation-errors-scope-gated`, which keeps catalog id POL-007 and differs only by the `-scope-gated` name suffix. |
| POL-008 | P0 | Reject conflicting policy | new | E2E-P4-10, PAR-EMB-06 | in-process / gate | E2E-P4-10 covers the eval-time conflict only; the compile-time conflicting-rules error and duplicate module ids are not asserted. |
| POL-009 | P1 | Retrieve nonexistent policy | existing | E2E-P7-13, PAR-SRV-04 | designer-host / gate | E2E-P7-13 GETs a path that no longer exists and asserts 404. |
| POL-010 | P1 | Delete nonexistent policy | new | PAR-SRV-04, PAR-DES-01 | designer-host / gate | DELETE of a missing workspace file (404) is not asserted by any scenario; PAR-SRV-04 does not delete a missing id. Split in H0 (ID-10): the in-scope remainder keeps POL-010 (H4) as case `pol-010-delete-nonexistent-policy`; the PAR-SRV-04 policies-API steps moved to the `out` case `pol-010-delete-nonexistent-policy-scope-gated`, which keeps catalog id POL-010 and differs only by the `-scope-gated` name suffix. |
| POL-011 | P0 | Update policy while queries are running | new | E2E-P4-05, PAR-CON-01 | in-process / gate | E2E-P4-05 shares one prepared query across threads but never swaps policy under load. Split in H0 (ID-10): the in-scope remainder keeps POL-011 (H4) as case `pol-011-update-policy-while-queries-are-running`; the concurrent `load.run` steps moved to the `out` case `pol-011-update-policy-while-queries-are-running-scope-gated`, which keeps catalog id POL-011 and differs only by the `-scope-gated` name suffix. |
| POL-012 | P0 | Preserve previous policy after failed update | new | PAR-SRV-04, PAR-EMB-06 | in-process / gate | No scenario asserts that a failed rebuild leaves the previous engine and source unchanged. Split in H0 (ID-10): the in-scope remainder keeps POL-012 (H1) as case `pol-012-preserve-previous-policy-after-failed-update`; the PAR-SRV-04 policies-API steps moved to the `out` case `pol-012-preserve-previous-policy-after-failed-update-scope-gated`, which keeps catalog id POL-012 and differs only by the `-scope-gated` name suffix. |
| POL-013 | P0 | Delete policy with dependent rules | new | PAR-EMB-06 | in-process / gate | Removing a module that another module calls as a function must fail compilation; a plain rule reference must not. Not asserted anywhere. |
| POL-014 | P0 | Load multiple policy modules | existing | E2E-P4-16, E2E-P4-07, PAR-ENG-01 | in-process / gate | Multi-module corpus cases with cross-package references run through the facade; any resolution failure would be an unclassified failure. |
| POL-015 | P0 | Enforce bundle-managed policy ownership | new-gated | PAR-SRV-02, PAR-SRV-15 | process / ci-only | Bundle ownership of policies exists only in the REST server (D6). PAR-SRV-02 covers data writes under a bundle root, not policies. |

### TS-07 Data management

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| DAT-001 | P0 | Create data document | planned | PAR-SRV-02 | process / ci-only | Data API writes are server-only (D6, PG-25). PAR-SRV-02 PUTs /v1/data/cfg and asserts the write is visible to the next read. |
| DAT-002 | P0 | Retrieve data document | planned | PAR-SRV-01 | process / ci-only | PAR-SRV-01 asserts GET/POST /v1/data bodies equal upstream's. In-process reads of AddData documents are E2E-P4-01/E2E-P5-04. |
| DAT-003 | P0 | Replace data document | new-gated | PAR-SRV-02, PAR-SRV-16 | process / ci-only | PAR-SRV-02 PUTs twice but does not assert that obsolete fields disappear. |
| DAT-004 | P0 | Delete data document | planned | PAR-SRV-02 | process / ci-only | PAR-SRV-02 DELETEs /v1/data/cfg and asserts the next read reflects it. |
| DAT-005 | P0 | Patch data using JSON Patch | planned | PAR-SRV-02 | process / ci-only | PAR-SRV-02 PATCHes with JSON Patch and asserts the result is visible. |
| DAT-006 | P0 | Add nested object | new-gated | PAR-SRV-16 | process / ci-only | Server data API (D6). |
| DAT-007 | P0 | Update nested array | new-gated | PAR-SRV-16 | process / ci-only | Server data API (D6). InMemoryStore already replaces/appends array elements by index; the observable contract is the HTTP API. |
| DAT-008 | P0 | Remove nested value | new-gated | PAR-SRV-16 | process / ci-only | Server data API (D6); InMemoryStore has no remove operation today. |
| DAT-009 | P0 | Handle nonexistent data path | planned | PAR-SRV-01 | process / ci-only | PAR-SRV-01 asserts GET /v1/data/missing returns {} with no result key. |
| DAT-010 | P0 | Reject invalid JSON | new-gated | PAR-SRV-17 | process / ci-only | Server data API (D6). |
| DAT-011 | P0 | Reject invalid patch operation | new-gated | PAR-SRV-17 | process / ci-only | Server data API (D6). |
| DAT-012 | P0 | Atomic multi-operation patch | new-gated | PAR-SRV-17 | process / ci-only | Server data API (D6); store-level atomicity is covered under TS-13 STO-007. |
| DAT-013 | P0 | Roll back failed update | new-gated | PAR-SRV-17 | process / ci-only | Server data API (D6). |
| DAT-014 | P0 | Prevent conflicts with virtual documents | new-gated | PAR-SRV-18 | process / ci-only | Server data API (D6). Build-time data/rule conflicts in the facade are a separate engine follow-up (4.6-FU-1, PAR-ENG-06). |
| DAT-015 | P0 | Prevent modification of bundle-owned data | planned | E2E-P5-03, PAR-SRV-02 | process / ci-only | PAR-SRV-02 asserts a PUT under a bundle root returns 400 with upstream's error. E2E-P5-03 covers the offline counterpart (data outside bundle roots rejected at load). |
| DAT-016 | P1 | Load large data document | new | PAR-STO-02 | local-fs / gate | In scope: AddData, opanet eval -d and bundle data.json load into the in-memory store; no scenario loads a large document. |
| DAT-017 | P0 | Evaluate updated data immediately | new | PAR-SRV-02, PAR-EMB-07 | local-fs / gate | OpaNet updates data by building a new engine (STO-iface, Differs); no scenario asserts the new engine/next CLI run sees the update while an existing engine keeps its snapshot. The server variant is PAR-SRV-02. Split in H0 (ID-10): the in-scope remainder keeps DAT-017 (H3) as case `dat-017-evaluate-updated-data-immediately`; the PAR-SRV-02 data-API steps moved to the `out` case `dat-017-evaluate-updated-data-immediately-scope-gated`, which keeps catalog id DAT-017 and differs only by the `-scope-gated` name suffix. |
| DAT-018 | P0 | Read consistency during data update | new-gated | E2E-P1-14, PAR-SRV-19 | process / ci-only | E2E-P1-14 proves store snapshot isolation for one path; whole-document consistency of concurrent server reads during PUTs is server-only (D6). |

### TS-08 REST API

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| API-001 | P0 | GET /v1/policies | planned | PAR-SRV-04 | process / ci-only |  |
| API-002 | P0 | GET /v1/policies/{id} | planned | PAR-SRV-04 | process / ci-only |  |
| API-003 | P0 | PUT /v1/policies/{id} | planned | PAR-SRV-04 | process / ci-only |  |
| API-004 | P0 | DELETE /v1/policies/{id} | planned | PAR-SRV-04 | process / ci-only |  |
| API-005 | P0 | GET /v1/data/{path} | planned | PAR-SRV-01 | process / ci-only |  |
| API-006 | P0 | POST /v1/data/{path} | planned | PAR-SRV-01 | process / ci-only |  |
| API-007 | P0 | PUT /v1/data/{path} | planned | PAR-SRV-02 | process / ci-only |  |
| API-008 | P0 | PATCH /v1/data/{path} | planned | PAR-SRV-02 | process / ci-only |  |
| API-009 | P0 | DELETE /v1/data/{path} | planned | PAR-SRV-02 | process / ci-only |  |
| API-010 | P0 | GET/POST /v1/query | planned | PAR-SRV-05 | process / ci-only |  |
| API-011 | P0 | POST /v1/compile | planned | PAR-CMP-01 | process / ci-only | Needs partial evaluation (PG-24) and the server (PG-25); both scope-gated. |
| API-012 | P0 | GET /health | planned | PAR-SRV-06 | process / ci-only | The designer host's GET /healthz (E2E-P7-01) is an OpaNet-only analog with a different body; it does not prove OPA's /health. |
| API-013 | P0 | GET /health?bundles | planned | PAR-SRV-06, PAR-CP-01 | process / ci-only |  |
| API-014 | P0 | GET /health?plugins | planned | PAR-SRV-06 | process / ci-only |  |
| API-015 | P1 | GET /v1/config | planned | PAR-SRV-11, PAR-CP-09 | process / ci-only |  |
| API-016 | P1 | GET /v1/status | planned | PAR-SRV-11, PAR-OBS-10 | process / ci-only |  |
| API-017 | P1 | GET /metrics | planned | PAR-OBS-01 | process / ci-only |  |
| API-018 | P0 | Default decision endpoint | planned | PAR-SRV-03 | process / ci-only |  |
| API-019 | P0 | Unsupported HTTP method | new-gated | PAR-SRV-20 | process / ci-only | No PAR scenario sends an unsupported method to the main listener (PAR-NET-05 covers the diagnostic listener only). |
| API-020 | P1 | Invalid content type | new-gated | PAR-SRV-20 | process / ci-only |  |
| API-021 | P0 | Malformed request body | new-gated | PAR-SRV-20 | process / ci-only | Designer-host analog already proven: E2E-P7-09 ({ not json -> 400 opanet_invalid_request); OPA's /v1/data body error is not. |
| API-022 | P0 | Missing request parameters | new-gated | PAR-SRV-01, PAR-SRV-20 | process / ci-only | Partial: PAR-SRV-01 asserts the api_usage_warning for missing input; missing q on /v1/query is new. |
| API-023 | P0 | HTTP status code correctness | planned | PAR-SRV-01, PAR-SRV-02, PAR-SRV-03, PAR-SRV-04, PAR-SRV-05, PAR-SRV-11 | process / ci-only | Cross-cutting; the union of these scenarios asserts upstream's status per endpoint (200, 304, 400, 404, 500). |
| API-024 | P0 | Error response schema | planned | PAR-SRV-02, PAR-SRV-04, PAR-SRV-05 | process / ci-only |  |
| API-025 | P1 | Large request body | new-gated | PAR-SRV-08, PAR-NET-09 | process / ci-only | Partial: PAR-SRV-08 covers gzip bodies only; plain bodies at and over server.decoding.max_length are new. |
| API-026 | P1 | Compressed request and response handling | planned | PAR-SRV-08 | process / ci-only |  |
| API-027 | P1 | HTTP keep-alive | new-gated | PAR-NET-10 | process / ci-only |  |
| API-028 | P0 | Concurrent API requests | planned | PAR-SRV-10 | process / ci-only | Engine-level concurrency is already proven by E2E-P4-05 (one PreparedQuery shared by 64 parallel calls). |
| API-029 | P1 | Decision ID generation | new-gated | PAR-OBS-06, PAR-OBS-12 | process / ci-only | Partial: PAR-OBS-06 checks one id in response and log; format and uniqueness across requests are new. |
| API-030 | P1 | Metrics and explanation parameters | planned | PAR-SRV-07, PAR-OBS-02 | process / ci-only |  |
| API-031 | P1 | Client disconnect during evaluation | new | PAR-DES-02 | designer-host / gate | In scope for the designer host: /api/v1/eval links HttpContext.RequestAborted into the eval token (EvalEndpoints.cs:97,171) but no scenario proves it. The OPA-server half follows PG-25 when lifted. |
| API-032 | P0 | Request size limits | new-gated | E2E-P7-09, PAR-SRV-08, PAR-NET-09 | process / ci-only | Partial: E2E-P7-09 proves the designer host's 1 MiB limit (413 opanet_body_too_large); PAR-SRV-08 the gzip limit; the plain-body server limit is new. |
| API-033 | P1 | URL encoding and special characters | new-gated | PAR-SRV-04, PAR-NET-04, PAR-SRV-21 | process / ci-only | Partial: policy ids (PAR-SRV-04) and authz paths (PAR-NET-04) are covered; encoded data paths are new. |

### TS-09 Bundle management

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| BND-001 | P0 | Load local bundle | existing | E2E-P5-05, E2E-P5-12 | local-fs / gate |  |
| BND-002 | P0 | Download remote bundle | planned | PAR-CP-01 | process / ci-only | Bundle download is scope-gated (D6). |
| BND-003 | P0 | Load policy-only bundle | existing | E2E-P5-12 | local-fs / gate | The bundle built from policy/ holds only authz.rego. |
| BND-004 | P0 | Load data-only bundle | existing | E2E-P5-04 | in-process / gate |  |
| BND-005 | P0 | Load combined policy and data bundle | existing | E2E-P5-02, E2E-P5-05 | in-process / gate |  |
| BND-006 | P0 | Load multiple independent bundles | new | PAR-BND-06, PAR-BND-08 | local-fs / gate | feature-parity.md cites E2E-P5-12 for multiple bundles, but E2E-P5-12 loads one bundle. PAR-BND-06 checks only the merged build output. |
| BND-007 | P0 | Validate bundle manifest | new | E2E-P5-01, PAR-BND-09 | in-process / gate | E2E-P5-01 reads valid manifests; malformed manifests are only unit-tested (BundleTests.Read_ManifestDuplicateKeys_AreRejected). |
| BND-008 | P0 | Validate bundle roots | existing | E2E-P5-03 | in-process / gate |  |
| BND-009 | P0 | Reject overlapping bundle roots | new | PAR-BND-08 | local-fs / gate | Only unit-tested (BundleTests.Read_OverlappingRoots_AreRejected, CliExitCodeTests.Build_TwoBundlesWithOverlappingRoots...). eval -b and AddBundle do not check overlap across bundles today. |
| BND-010 | P0 | Validate bundle revision | planned | E2E-P5-02, PAR-CP-02, PAR-OBS-10, PAR-BND-06 | local-fs / gate | Active revision is an agent concept (scope-gated). Locally, E2E-P5-02 round-trips the revision and PAR-BND-06 sets it. Split in H0 (ID-10): the in-scope remainder keeps BND-010 (H3) as case `bnd-010-validate-bundle-revision`; the PAR-CP-02/PAR-OBS-10 server polling, published-revision and status steps moved to the `out` case `bnd-010-validate-bundle-revision-scope-gated`, which keeps catalog id BND-010 and differs only by the `-scope-gated` name suffix. |
| BND-011 | P0 | Activate updated bundle atomically | new | PAR-CON-02 | in-process / gate | Embedders activate a revision by building a new engine; the server bundle plugin variant is scope-gated (PG-29) with no PAR scenario. |
| BND-012 | P0 | Reject corrupt archive | new | PAR-BND-09 | in-process / gate | Only unit-tested (CliExitCodeTests.Eval_MalformedBundle...). |
| BND-013 | P0 | Reject invalid Rego in bundle | new | PAR-BND-06, PAR-BND-09 | in-process / gate | PAR-BND-06 covers opanet build on a broken policy; reading and evaluating a bundle with invalid Rego is not asserted. |
| BND-014 | P0 | Preserve last valid bundle after failure | planned | PAR-CP-05 | loopback-http / ci-only | Activation and last-valid retention are agent behavior (scope-gated); PAR-CP-05 asserts the first bundle stays active after a rejected one. |
| BND-015 | P1 | Download timeout | new-gated | PAR-CP-10 | loopback-http / ci-only | Download timeouts are scope-gated (D6) and no PAR-CP scenario asserts them. |
| BND-016 | P1 | Retry failed download | new-gated | PAR-CP-10 | loopback-http / ci-only | Download retry is scope-gated (D6). |
| BND-017 | P0 | Bundle server unavailable | new-gated | PAR-CP-10 | loopback-http / ci-only | Service outage handling is scope-gated (D6). |
| BND-018 | P1 | Handle HTTP 304 and ETag | planned | PAR-CP-02 | loopback-http / ci-only |  |
| BND-019 | P1 | Polling interval correctness | new-gated | PAR-CP-02, PAR-CP-10 | loopback-http / ci-only | PAR-CP-02 sets min/max delay but does not assert the request intervals. |
| BND-020 | P1 | Long-polling behavior | planned | PAR-CP-02 | loopback-http / ci-only |  |
| BND-021 | P0 | Snapshot bundle activation | new-gated | PAR-CP-01, PAR-CP-11 | loopback-http / ci-only | Snapshot replacement of owned roots in a live store is agent behavior (D6); PAR-CP-01 only activates one revision. |
| BND-022 | P0 | Delta bundle activation | planned | PAR-BND-04 | in-process / gate |  |
| BND-023 | P0 | Reject invalid delta bundle | new | PAR-BND-04, PAR-BND-10 | in-process / gate | PAR-BND-04 rejects out-of-roots and unsigned deltas but does not assert that base data is unchanged or that a failed delta is atomic. |
| BND-024 | P0 | Bundle signature verification | planned | PAR-BND-01 | local-fs / gate |  |
| BND-025 | P0 | Reject unsigned bundle when signing required | planned | PAR-BND-03 | in-process / gate |  |
| BND-026 | P0 | Reject tampered signed bundle | planned | PAR-BND-01, PAR-CP-05 | local-fs / gate | Split in H0 (ID-10): the in-scope remainder keeps BND-026 (PG-21) as case `bnd-026-reject-tampered-signed-bundle`; the PAR-CP-05 control-plane verification moved to the `out` case `bnd-026-reject-tampered-signed-bundle-scope-gated`, which keeps catalog id BND-026 and differs only by the `-scope-gated` name suffix. |
| BND-027 | P1 | Bundle signing key rotation | new | PAR-BND-01, PAR-BND-11 | local-fs / gate | PAR-BND-01 uses one key; key ids and rotation are not asserted. |
| BND-028 | P0 | Persist downloaded bundle to disk | planned | PAR-CP-04 | loopback-http / ci-only |  |
| BND-029 | P0 | Restore persisted bundle after restart | planned | PAR-CP-04 | loopback-http / ci-only |  |
| BND-030 | P0 | Activate previous revision for rollback | new-gated | PAR-CP-11 | loopback-http / ci-only | Re-activation of a republished revision is agent behavior (D6). |
| BND-031 | P1 | Large bundle download and activation | new | PAR-CP-01, PAR-PERF-02 | local-fs / ci-only | Local read-and-build of a large bundle is measured (informational, NG-8); the download half belongs to PAR-CP-01 (scope-gated). |
| BND-032 | P0 | Bundle activation during continuous queries | new | PAR-CON-02 | in-process / gate | See BND-011. |
| BND-033 | P0 | Malicious archive paths | new | PAR-SEC-01 | local-fs / gate | Only unit-tested (BundleTests.Read_PathEscapingTheBundleRoot_IsRejected and the link tests); no E2E scenario. |
| BND-034 | P0 | WebAssembly bundle activation | planned | PAR-CMP-05 | process / ci-only | Wasm is scope-gated and PD-4 recommends never lifting it. |
| BND-035 | P1 | Mixed Rego version bundle compatibility | planned | E2E-P5-01, PAR-CLI-21 | local-fs / gate | E2E-P5-01 asserts the effective version per file; PAR-CLI-21 asserts the compiled semantics follow the bundle settings. |

### TS-10 Discovery

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| DSC-001 | P0 | Download discovery configuration | planned | PAR-CP-06 | process / ci-only |  |
| DSC-002 | P0 | Discover static configuration | new-gated | PAR-CP-12 | process / ci-only | PAR-CP-06 uses a computed decision; a discovery bundle holding only static data is new. |
| DSC-003 | P0 | Generate dynamic configuration using Rego | planned | PAR-CP-06 | process / ci-only |  |
| DSC-004 | P0 | Discover bundle services | planned | PAR-CP-06 | process / ci-only |  |
| DSC-005 | P1 | Discover decision-log services | new-gated | PAR-CP-06, PAR-CP-13 | process / ci-only | Partial: PAR-CP-06 enables console decision logs only; a discovered remote log service is new. |
| DSC-006 | P1 | Discover status services | new-gated | PAR-CP-13 | process / ci-only |  |
| DSC-007 | P0 | Update discovery configuration dynamically | planned | PAR-CP-06 | process / ci-only |  |
| DSC-008 | P0 | Reject invalid configuration | new-gated | PAR-CP-14 | process / ci-only |  |
| DSC-009 | P0 | Discovery service unavailable | new-gated | PAR-CP-15 | process / ci-only |  |
| DSC-010 | P1 | Recover from discovery failure | new-gated | PAR-CP-15 | process / ci-only |  |
| DSC-011 | P0 | Validate discovery bundle signature | new-gated | PAR-CP-05, PAR-CP-16 | process / ci-only | Partial: PAR-CP-05 verifies ordinary downloaded bundles, not the discovery bundle. |
| DSC-012 | P0 | Preserve bootstrap configuration constraints | new-gated | PAR-CP-17 | process / ci-only |  |
| DSC-013 | P1 | Environment-specific configuration | new-gated | PAR-CP-18 | process / ci-only | Also relies on opa.runtime() (PG-13, in scope). |
| DSC-014 | P1 | Region-specific policy selection | new-gated | PAR-CP-18 | process / ci-only |  |
| DSC-015 | P1 | Restore persisted discovery bundle | new-gated | PAR-CP-04, PAR-CP-19 | process / ci-only | Partial: PAR-CP-04 persists ordinary bundles, not the discovery bundle. |

### TS-11 Decision logging

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| LOG-001 | P0 | Log successful policy decision | planned | PAR-OBS-06, PAR-OBS-08 | process / ci-only | Embedder variant (SDK-style decision API) is PAR-EMB-02, also scope-gated. |
| LOG-002 | P0 | Log denied policy decision | planned | PAR-OBS-08 | process / ci-only |  |
| LOG-003 | P0 | Log undefined decision | new-gated | PAR-OBS-13 | process / ci-only |  |
| LOG-004 | P1 | Log evaluation error | new-gated | PAR-OBS-13 | process / ci-only |  |
| LOG-005 | P0 | Generate unique decision ID | new-gated | PAR-OBS-06, PAR-OBS-14 | process / ci-only | Partial: PAR-OBS-06 checks one id; uniqueness and format across many events are new. PAR-OBS-12 checks the response side. |
| LOG-006 | P1 | Include input and output data | planned | PAR-OBS-06 | process / ci-only |  |
| LOG-007 | P0 | Include policy bundle revision | new-gated | PAR-OBS-15 | process / ci-only |  |
| LOG-008 | P1 | Include instance labels | planned | PAR-OBS-06 | process / ci-only |  |
| LOG-009 | P0 | Upload decision logs to remote service | planned | PAR-OBS-07 | process / ci-only |  |
| LOG-010 | P1 | Batch log events | planned | PAR-OBS-07 | process / ci-only |  |
| LOG-011 | P1 | Compress log batches | planned | PAR-OBS-07 | process / ci-only |  |
| LOG-012 | P0 | Handle failed log delivery | new-gated | PAR-REL-01 | process / ci-only |  |
| LOG-013 | P1 | Retry log delivery | new-gated | PAR-REL-01 | process / ci-only |  |
| LOG-014 | P0 | Enforce maximum buffer size | new-gated | PAR-OBS-16 | process / ci-only |  |
| LOG-015 | P1 | Report dropped events | new-gated | PAR-OBS-16 | process / ci-only |  |
| LOG-016 | P0 | Mask sensitive input fields | planned | PAR-OBS-07 | process / ci-only |  |
| LOG-017 | P0 | Mask sensitive output fields | new-gated | PAR-OBS-07, PAR-OBS-17 | process / ci-only | Partial: PAR-OBS-07 masks /input paths only. |
| LOG-018 | P0 | Drop events using filtering policy | planned | PAR-OBS-07 | process / ci-only |  |
| LOG-019 | P1 | Console decision logging | planned | PAR-OBS-06 | process / ci-only |  |
| LOG-020 | P1 | Custom decision-log plugin | new-gated | PAR-EXT-01 | in-process / gate | Go plugin registration maps to a DI-registered IDecisionLogSink in the scope-gated OpaNet.Server. |
| LOG-021 | P1 | Oversized decision event | new-gated | PAR-OBS-18 | process / ci-only |  |
| LOG-022 | P1 | High-volume decision logging | new-gated | PAR-PERF-03 | process / ci-only | Informational: throughput and memory are recorded, never gated (NG-8). |

### TS-12 Status reporting and health

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| STS-001 | P0 | Report instance status | planned | PAR-OBS-10 | process / ci-only |  |
| STS-002 | P0 | Report successful bundle activation | planned | PAR-OBS-10 | process / ci-only |  |
| STS-003 | P0 | Report failed bundle activation | new-gated | PAR-CP-05, PAR-OBS-19 | process / ci-only | Partial: PAR-CP-05 asserts a rejected bundle keeps the old one active, not what the status report says. |
| STS-004 | P0 | Report active policy revision | planned | PAR-OBS-10 | process / ci-only |  |
| STS-005 | P1 | Report plugin state | planned | PAR-OBS-10 | process / ci-only |  |
| STS-006 | P1 | Report discovery failure | new-gated | PAR-OBS-20 | process / ci-only |  |
| STS-007 | P1 | Report decision-log delivery failure | new-gated | PAR-OBS-20 | process / ci-only |  |
| STS-008 | P1 | Status server unavailable | new-gated | PAR-REL-02 | process / ci-only |  |
| STS-009 | P0 | Startup readiness before bundle activation | planned | PAR-SRV-06, PAR-CP-01 | process / ci-only |  |
| STS-010 | P0 | Readiness after bundle activation | planned | PAR-SRV-06, PAR-CP-01 | process / ci-only |  |
| STS-011 | P0 | Liveness during normal operation | new | E2E-P7-01, PAR-SRV-06, PAR-DES-03 | designer-host / gate | Partial: E2E-P7-01 checks /healthz on an idle host; PAR-SRV-06 covers OPA's /health. Liveness while busy or degraded is new. |
| STS-012 | P1 | Health check using custom Rego policy | planned | PAR-SRV-06 | process / ci-only |  |
| STS-013 | P1 | Exclude selected plugins from health check | planned | PAR-SRV-06 | process / ci-only |  |
| STS-014 | P1 | Recover from unhealthy plugin state | new-gated | PAR-REL-03 | in-process / gate |  |

### TS-13 Storage and transactions

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| STO-001 | P0 | In-memory storage initialization | existing | E2E-P1-14 | in-process / gate | E2E-P1-14 starts an InMemoryStore with /a = 1, reads it, and commits /a = 2 visible to a new read. Abort and multi-path atomicity are STO-006/STO-007. |
| STO-002 | P0 | Disk-backed storage initialization | planned | PAR-STO-01 | process / ci-only | Disk store excluded (D6, PG-31); PAR-STO-01 starts with storage.disk.auto_create=true and partitions. |
| STO-003 | P0 | Read transaction | existing | E2E-P1-14 | in-process / gate | E2E-P1-14 asserts an open read transaction keeps reading 1 after another transaction commits 2. |
| STO-004 | P0 | Write transaction | existing | E2E-P1-14 | in-process / gate | E2E-P1-14 writes /a = 2 in a write transaction. The facade never writes; InMemoryStore.BeginWrite/Write/Commit are public in OpaNet.Runtime. |
| STO-005 | P0 | Commit transaction | existing | E2E-P1-14 | in-process / gate | E2E-P1-14 asserts a new read transaction sees the committed 2. |
| STO-006 | P0 | Abort transaction | new | PAR-STO-03 | in-process / gate | Disposing an uncommitted write aborts it (InMemoryStoreTests.DisposedWrite_WithoutCommit_IsAborted_AndReleasesWriter) but no E2E-P* or PAR scenario asserts it. |
| STO-007 | P0 | Atomic multi-document update | new | PAR-STO-03 | in-process / gate | Commit publishes one new root atomically; no scenario checks that concurrent readers never see a mix of /a and /b. |
| STO-008 | P0 | Concurrent readers | new | PAR-STO-04 | in-process / gate | Readers are lock-free by design; not asserted under concurrency. |
| STO-009 | P0 | Concurrent writers | new | PAR-STO-04 | in-process / gate | Writers are serialized by a SemaphoreSlim; no scenario proves there are no lost updates. |
| STO-010 | P0 | Reader/writer isolation | existing | E2E-P1-14 | in-process / gate | E2E-P1-14 is exactly this: an open reader is isolated from a later commit. |
| STO-011 | P0 | Transaction cancellation | new | PAR-STO-05 | in-process / gate | BeginWrite(timeout, token)/BeginWriteAsync surface TimeoutException/OperationCanceledException without starting a transaction; unasserted by any scenario. |
| STO-012 | P1 | Storage change triggers | new-gated | PAR-STO-06 | in-process / gate | OpaNet's store has no triggers (STO-iface, Differs); triggers are needed only by the excluded server and plugins (D6, PG-25). |
| STO-013 | P0 | Policy and data consistency | new-gated | PAR-STO-07 | process / ci-only | OpaNet binds policy and data into one immutable engine (see TS-07 DAT-017); upstream's policy storage in the same transaction as data is server-only (D6). |
| STO-014 | P1 | Large data storage | new | PAR-STO-08 | in-process / gate | No scenario stores a large tree or checks structural sharing between snapshots. |
| STO-015 | P0 | Disk space exhaustion | new-gated | PAR-STO-09 | container / ci-only | Disk store excluded (D6, PG-31); PAR-STO-01 has no failure modes. |
| STO-016 | P0 | Storage permission denied | new-gated | PAR-STO-09 | container / ci-only | Disk store excluded (D6, PG-31). |
| STO-017 | P0 | Recover disk-backed data after restart | planned | PAR-STO-01 | process / ci-only | PAR-STO-01 asserts data survives a server restart. |
| STO-018 | P0 | Detect corrupted persistent storage | new-gated | PAR-STO-10 | process / ci-only | Disk store excluded (D6, PG-31). |
| STO-019 | P1 | Storage schema compatibility | new-gated | PAR-STO-10 | process / ci-only | Disk store format versions and partition changes (D6, PG-31). |
| STO-020 | P1 | Disk-backed storage performance | new-gated | PAR-PERF-04 | process / off-gate | Informational only (NG-8); disk store excluded (D6, PG-31). |

### TS-14 Go SDK

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| SDK-001 | P0 | Initialize embedded OPA instance | existing | E2E-P4-01 | in-process / gate | RegoEngineBuilder.Build() is the .NET equivalent; the engine has no shutdown step (see PAR-EMB-11). |
| SDK-002 | P0 | Load policy programmatically | existing | E2E-P4-01 | in-process / gate | AddModule. |
| SDK-003 | P0 | Load data programmatically | new | E2E-P4-07, PAR-EMB-08 | in-process / gate | Corpus data reaches the engine through the facade, but AddData mount paths, merge and conflict errors are not asserted. |
| SDK-004 | P0 | Evaluate policy through rego package | existing | E2E-P4-01 | in-process / gate | v1/rego maps to RegoEngine + PreparedQuery. |
| SDK-005 | P0 | Evaluate decision through SDK | planned | PAR-EMB-02 | in-process / gate | The v1/sdk decision API with plugins is scope-gated (SDK-sdk, D6). |
| SDK-006 | P0 | Prepare query | existing | E2E-P4-01, E2E-P4-02 | in-process / gate | RegoEngine.Prepare. |
| SDK-007 | P0 | Reuse prepared query with different inputs | existing | E2E-P4-05 | in-process / gate | One PreparedQuery with alternating inputs. |
| SDK-008 | P0 | Execute prepared query concurrently | existing | E2E-P4-05 | in-process / gate |  |
| SDK-009 | P0 | Cancel evaluation using Go context | new | E2E-P4-11, PAR-EMB-04 | in-process / gate | E2E-P4-11 proves EvalOptions.Timeout only; caller cancellation through the CancellationToken is not asserted although feature-parity cites E2E-P4-11 for TD-cancel. |
| SDK-010 | P0 | Configure evaluation timeout | existing | E2E-P4-11 | in-process / gate |  |
| SDK-011 | P1 | Register custom built-in function | planned | E2E-P4-08, PAR-LANG-06 | in-process / gate | E2E-P4-08 registers a test builtin through ConfigureBuiltins; declaring a new builtin without a capabilities file is PAR-LANG-06. |
| SDK-012 | P1 | Supply custom storage implementation | new-gated | PAR-STO-11 | in-process / gate | STO-custom is Excluded (D6); PAR-STO-01 covers the disk store, not a caller-supplied store. |
| SDK-013 | P1 | Supply custom plugin | new-gated | PAR-EXT-02 | in-process / gate | PLG-custom is Excluded (D6); no PAR scenario registers a custom plugin. |
| SDK-014 | P0 | Reconfigure embedded instance | new | PAR-EMB-02, PAR-EMB-10 | in-process / gate | .NET reconfiguration is building a new engine with changed options; v1/sdk Configure with plugin config stays scope-gated. Split in H0 (ID-10): the in-scope remainder keeps SDK-014 (H1) as case `sdk-014-reconfigure-embedded-instance`; v1/sdk plugin reconfiguration moved to the `out` case `sdk-014-reconfigure-embedded-instance-scope-gated`, which keeps catalog id SDK-014 and differs only by the `-scope-gated` name suffix. |
| SDK-015 | P0 | Initialize multiple isolated instances | new | PAR-EMB-10 | in-process / gate | No scenario builds two differently configured engines side by side. |
| SDK-016 | P0 | Shut down embedded instance | new | PAR-EMB-11 | in-process / gate | The facade has no Stop/Dispose; the equivalent contract is that nothing keeps running or referenced after use. |
| SDK-017 | P1 | Verify goroutine cleanup | new | PAR-EMB-11 | in-process / gate | Goroutine leak check maps to "no running task, open activity or reachable engine after use". |
| SDK-018 | P1 | Verify resource cleanup after initialization failure | new | PAR-REL-04 | local-fs / gate | No scenario checks handles and telemetry after a failed build or bundle read. |
| SDK-019 | P1 | Propagate metrics and tracing | existing | E2E-P4-19, E2E-P7-15, E2E-P7-08 | in-process / gate | ActivitySource/Meter names, host trace propagation, ResultSet.Metrics through the eval API. |
| SDK-020 | P0 | Handle evaluation errors programmatically | existing | E2E-P4-02, E2E-P4-10 | in-process / gate | RegoCompileException.Errors and RegoEvalException codes. |

### TS-15 WebAssembly

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| WASM-001 | P0 | Compile Rego policy to Wasm | planned | PAR-CMP-05, PAR-CLI-23 | process / ci-only | Scope-gated (D6; PD-4 recommends Wasm stays excluded). PAR-CMP-05 runs the corpus through the Wasm target and asserts corpus results. |
| WASM-002 | P0 | Load compiled module | planned | PAR-CMP-05 | process / ci-only | Scope-gated (D6; PD-4 recommends Wasm stays excluded). PAR-CMP-05 runs the corpus through the Wasm target and asserts corpus results. |
| WASM-003 | P0 | Initialize Wasm runtime | planned | PAR-CMP-05 | process / ci-only | Scope-gated (D6; PD-4 recommends Wasm stays excluded). PAR-CMP-05 runs the corpus through the Wasm target and asserts corpus results. |
| WASM-004 | P0 | Evaluate boolean decision | planned | PAR-CMP-05 | process / ci-only | Scope-gated (D6; PD-4 recommends Wasm stays excluded). PAR-CMP-05 runs the corpus through the Wasm target and asserts corpus results. |
| WASM-005 | P0 | Evaluate structured decision | planned | PAR-CMP-05 | process / ci-only | Scope-gated (D6; PD-4 recommends Wasm stays excluded). PAR-CMP-05 runs the corpus through the Wasm target and asserts corpus results. |
| WASM-006 | P0 | Evaluate undefined decision | planned | PAR-CMP-05 | process / ci-only | Scope-gated (D6; PD-4 recommends Wasm stays excluded). PAR-CMP-05 runs the corpus through the Wasm target and asserts corpus results. |
| WASM-007 | P0 | Load input and data documents | planned | PAR-CMP-05 | process / ci-only | Scope-gated (D6; PD-4 recommends Wasm stays excluded). PAR-CMP-05 runs the corpus through the Wasm target and asserts corpus results. |
| WASM-008 | P0 | Update data in running Wasm instance | new-gated | PAR-CMP-08 | in-process / gate | Scope-gated (PG-32, PD-4). No PAR scenario asserts instance data updates, concurrency, isolation or memory reuse. |
| WASM-009 | P0 | Execute supported built-in functions | planned | PAR-CMP-05 | process / ci-only | Scope-gated (D6; PD-4 recommends Wasm stays excluded). PAR-CMP-05 runs the corpus through the Wasm target and asserts corpus results. |
| WASM-010 | P0 | Execute host-provided built-in functions | new-gated | PAR-CMP-09 | in-process / gate | Scope-gated (PG-32). Host-supplied builtins and missing-builtin handling are not asserted by PAR-CMP-05. |
| WASM-011 | P0 | Handle unsupported built-in functions | new-gated | PAR-CMP-09 | in-process / gate | Scope-gated (PG-32). Host-supplied builtins and missing-builtin handling are not asserted by PAR-CMP-05. |
| WASM-012 | P0 | Evaluate multiple entry points | new-gated | PAR-CMP-10 | local-fs / gate | Scope-gated (PG-32). PAR-CLI-23 builds -t wasm but does not assert multiple entrypoints. |
| WASM-013 | P0 | Compare Wasm and native evaluation results | planned | PAR-CMP-05, PAR-ENG-01 | process / ci-only | Scope-gated. Wasm and native both asserted against the same corpus expectations (PAR-CMP-05, PAR-ENG-01), so a divergence fails one of them. Not split in H0 (ID-10): without the PAR-CMP-05 Wasm target run there is no Wasm result to compare, and the native corpus run alone is PAR-ENG-01, already proven by other cases, so nothing in scope remains; the case went back to the vote and is `out` with no stage. |
| WASM-014 | P0 | Handle invalid Wasm module | new-gated | PAR-CMP-11 | in-process / gate | Scope-gated (PG-32). Capabilities wasm_abi_versions is ignored today (CMP-capabilities). |
| WASM-015 | P0 | Handle Wasm ABI incompatibility | new-gated | PAR-CMP-11 | in-process / gate | Scope-gated (PG-32). Capabilities wasm_abi_versions is ignored today (CMP-capabilities). |
| WASM-016 | P1 | Handle runtime memory exhaustion | new-gated | PAR-CMP-11 | in-process / gate | Scope-gated (PG-32). Capabilities wasm_abi_versions is ignored today (CMP-capabilities). |
| WASM-017 | P0 | Concurrent Wasm instances | new-gated | PAR-CMP-08 | in-process / gate | Scope-gated (PG-32, PD-4). No PAR scenario asserts instance data updates, concurrency, isolation or memory reuse. |
| WASM-018 | P0 | Wasm instance isolation | new-gated | PAR-CMP-08 | in-process / gate | Scope-gated (PG-32, PD-4). No PAR scenario asserts instance data updates, concurrency, isolation or memory reuse. |
| WASM-019 | P1 | Wasm memory lifecycle | new-gated | PAR-CMP-08 | in-process / gate | Scope-gated (PG-32, PD-4). No PAR scenario asserts instance data updates, concurrency, isolation or memory reuse. |
| WASM-020 | P1 | Wasm evaluation performance | new-gated | PAR-PERF-05 | in-process / off-gate | Scope-gated; informational benchmark only (NG-8), no threshold. |
| WASM-021 | P1 | JavaScript host integration | na | – |  | The JavaScript host is the separate npm-opa-wasm SDK, not part of OPA or OpaNet. .NET equivalent: the in-process engine, or the .NET Wasm host of PAR-CMP-05 if PD-4 is ever lifted. |
| WASM-022 | P1 | Go host integration | na | – |  | The Go Wasm SDK (internal/wasm/sdk) is Go-only. .NET equivalent: RegoEngineBuilder/PreparedQuery in-process; a .NET Wasm host would be PAR-CMP-05 (scope-gated). |

### TS-16 Command-line interface

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| CLI-001 | P0 | opa run interactive mode | new-gated | PAR-CLI-25 | process / ci-only | CLI-repl is Excluded (part of opa run, D6) with no deliverable; the designer run panel covers interactive use today. |
| CLI-002 | P0 | opa run --server | planned | PAR-SRV-01, PAR-SRV-06 | process / ci-only | opa run --server is scope-gated (PG-25). |
| CLI-003 | P0 | opa eval | existing | E2E-P5-06, E2E-P5-07, E2E-P5-08, PAR-CLI-01, PAR-CLI-02, PAR-CLI-03, PAR-CLI-04, PAR-CLI-05 | in-process / gate | Core eval contract is proven; remaining flags are planned. |
| CLI-004 | P0 | opa test | planned | PAR-CLI-09 | local-fs / gate |  |
| CLI-005 | P0 | opa check | existing | E2E-P5-10, E2E-P5-07, PAR-CLI-08 | in-process / gate |  |
| CLI-006 | P1 | opa fmt | existing | E2E-P5-09, E2E-P5-11, PAR-CLI-06 | local-fs / gate |  |
| CLI-007 | P0 | opa build | existing | E2E-P5-12, PAR-BND-06 | local-fs / gate |  |
| CLI-008 | P1 | opa bench | planned | PAR-CLI-11 | in-process / gate |  |
| CLI-009 | P1 | opa inspect | planned | PAR-CLI-16 | local-fs / gate |  |
| CLI-010 | P1 | opa parse | existing | E2E-P5-09, PAR-CLI-07 | golden / gate |  |
| CLI-011 | P1 | opa deps | planned | PAR-CLI-15 | golden / gate |  |
| CLI-012 | P1 | opa capabilities | planned | PAR-CLI-13 | golden / gate |  |
| CLI-013 | P1 | opa version | planned | PAR-CLI-14 | in-process / gate |  |
| CLI-014 | P0 | Load input from file | existing | E2E-P5-06 | golden / gate |  |
| CLI-015 | P0 | Load input from standard input | planned | PAR-CLI-01, PAR-CLI-17 | in-process / gate |  |
| CLI-016 | P0 | Recursively load policy directories | new | PAR-CLI-17, PAR-CLI-26 | local-fs / gate | PAR-CLI-17 lists nested files in a built tarball (ci-only); eval -d over a nested directory is not asserted. |
| CLI-017 | P0 | Load JSON and YAML data | new | PAR-CLI-26 | local-fs / gate | opanet eval -d loads .json but ignores .yaml/.yml today (Commands.AddPolicyPath); feature-parity lists -d as Parity. |
| CLI-018 | P0 | Output JSON format | existing | E2E-P5-06 | golden / gate |  |
| CLI-019 | P1 | Output human-readable format | planned | PAR-CLI-02 | golden / gate | --format pretty exists today but only a unit test (Eval_PrettyUndefined) checks it. |
| CLI-020 | P1 | Output raw values | planned | PAR-CLI-02 | golden / gate |  |
| CLI-021 | P0 | Exit code correctness | existing | E2E-P5-07 | in-process / gate |  |
| CLI-022 | P1 | Invalid command-line arguments | existing | E2E-P5-07, PAR-CLI-11, PAR-CLI-10 | in-process / gate | Unknown flag and invalid --rego-version exit 2; planned scenarios add --count -1 and --threshold 101. |
| CLI-023 | P0 | Configuration overrides | planned | PAR-CP-09 | process / ci-only | Config file overrides (--set, --set-file) belong to opa run (scope-gated). |
| CLI-024 | P0 | Environment variable substitution | planned | PAR-CP-09, PAR-CLI-19 | process / ci-only | Config ${ENV} substitution is scope-gated (PAR-CP-09); the in-scope OPANET_* flag variables are PAR-CLI-19. |
| CLI-025 | P1 | Watch mode and policy reload | planned | PAR-SRV-14, PAR-CLI-12 | process / ci-only | opa run -w is scope-gated (PAR-SRV-14); the in-scope watch mode is test --watch (PAR-CLI-12). |
| CLI-026 | P0 | Graceful shutdown | planned | PAR-NET-08 | process / ci-only | Server shutdown is scope-gated. |

### TS-17 Policy testing framework

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| TST-001 | P0 | Discover test rules with test_ prefix | planned | PAR-CLI-09 | local-fs / gate |  |
| TST-002 | P0 | Passing test | planned | PAR-CLI-09 | local-fs / gate |  |
| TST-003 | P0 | Failing test | planned | PAR-CLI-09 | local-fs / gate |  |
| TST-004 | P0 | Test returning undefined | new | PAR-CLI-09, PAR-TST-01 | local-fs / gate | PAR-CLI-09 has a failing test but no test whose body is undefined. |
| TST-005 | P0 | Test producing runtime error | planned | PAR-CLI-09 | local-fs / gate |  |
| TST-006 | P1 | Skip test using todo_ | planned | PAR-CLI-09 | local-fs / gate |  |
| TST-007 | P1 | Filter tests using name patterns | planned | PAR-CLI-09 | local-fs / gate |  |
| TST-008 | P0 | Run parameterized tests | planned | PAR-CLI-09 | local-fs / gate |  |
| TST-009 | P0 | Run data-driven tests | new | PAR-TST-02 | local-fs / gate | No scenario loads fixture data files for tests. |
| TST-010 | P0 | Mock input | new | PAR-ENG-01, PAR-TST-03 | local-fs / gate | `with` semantics are corpus-proven (withkeyword, PAR-ENG-01); mocking inside opanet test is not asserted. |
| TST-011 | P0 | Mock data | new | PAR-ENG-01, PAR-TST-03 | local-fs / gate | `with` semantics are corpus-proven (withkeyword, PAR-ENG-01); mocking inside opanet test is not asserted. |
| TST-012 | P0 | Mock built-in functions | new | PAR-ENG-01, PAR-TST-03 | local-fs / gate | `with` semantics are corpus-proven (withkeyword, PAR-ENG-01); mocking inside opanet test is not asserted. |
| TST-013 | P0 | Mock user-defined functions | new | PAR-ENG-01, PAR-TST-03 | local-fs / gate | `with` semantics are corpus-proven (withkeyword, PAR-ENG-01); mocking inside opanet test is not asserted. |
| TST-014 | P1 | Generate coverage report | planned | PAR-CLI-10 | golden / gate |  |
| TST-015 | P1 | Enforce coverage threshold | planned | PAR-CLI-10 | golden / gate |  |
| TST-016 | P1 | Generate JSON test report | planned | PAR-CLI-09 | local-fs / gate |  |
| TST-017 | P1 | Generate failure diagnostics | planned | PAR-CLI-09 | local-fs / gate | Failure diagnostics are the --explain fails and --var-values goldens of PAR-CLI-09. |
| TST-018 | P0 | Test timeout | new | PAR-CLI-09, PAR-TST-04 | in-process / gate | feature-parity lists --timeout under CLI-test-select, but PAR-CLI-09 never runs it. |
| TST-019 | P0 | Test execution with bundles | new | PAR-TST-02 | local-fs / gate | opanet test -b is not asserted. |
| TST-020 | P1 | Test execution in watch mode | planned | PAR-CLI-12 | local-fs / gate |  |
| TST-021 | P1 | Benchmark individual policies | planned | PAR-CLI-11 | in-process / gate |  |
| TST-022 | P0 | Test isolation | new | PAR-TST-05 | local-fs / gate | No scenario checks that mocks and parallelism do not leak between tests. |

### TS-18 Security

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| SEC-001 | P0 | Bearer token authentication | planned | PAR-NET-04 | process / ci-only | Server token authn is scope-gated (D6, PG-26). PAR-NET-04 asserts the allowed token gets 200. The designer host has no authn by design (C-60). |
| SEC-002 | P0 | Reject invalid bearer token | planned | PAR-NET-04 | process / ci-only | PAR-NET-04: another token gets 401. |
| SEC-003 | P0 | Reject missing credentials | planned | PAR-NET-04, PAR-NET-03 | process / ci-only | PAR-NET-04: no token gets 401; PAR-NET-03: no client certificate fails the handshake. |
| SEC-004 | P0 | TLS server authentication | new-gated | PAR-NET-01, PAR-NET-02, PAR-NET-11 | process / ci-only | PAR-NET-01/02 run over HTTPS but never assert that a client without the CA is refused or that the certificate matches 127.0.0.1. |
| SEC-005 | P0 | Mutual TLS authentication | planned | PAR-NET-03 | process / ci-only | PAR-NET-03: my-client 200, other 401, none transport error. |
| SEC-006 | P0 | Reject expired certificate | new-gated | PAR-NET-11 | process / ci-only | Server side (expired client certificate under mTLS) is scope-gated. The in-scope outbound case (http.send to an expired server certificate) is PAR-REL-12 in TS-20. |
| SEC-007 | P0 | Reject untrusted certificate | new-gated | PAR-NET-03, PAR-NET-11 | process / ci-only | PAR-NET-03's 'other' certificate is trusted but unauthorized; a certificate from a foreign CA is not asserted. |
| SEC-008 | P0 | Certificate rotation | planned | PAR-NET-01 | process / ci-only | PAR-NET-01: hot reload, empty file keeps the previous certificate. |
| SEC-009 | P0 | REST API authorization | new | E2E-P7-02, PAR-NET-03, PAR-NET-04, PAR-SEC-02 | designer-host / gate | Server system.authz is planned (scope-gated). OpaNet's only in-scope HTTP API is the designer host: loopback bind is E2E-P7-02; the Host/Origin request guard (LocalRequestGuard) has unit tests but no scenario. |
| SEC-010 | P0 | Prevent unauthorized policy modification | new-gated | PAR-NET-04, PAR-NET-12 | process / ci-only | PAR-NET-04 only calls /v1/data. Designer-host analog (foreign Origin cannot PUT a workspace file) is PAR-SEC-02. |
| SEC-011 | P0 | Prevent unauthorized data modification | new-gated | PAR-NET-12 | process / ci-only | OpaNet has no writable store outside the excluded server (STO-iface Differs). |
| SEC-012 | P0 | Prevent unauthorized policy inspection | new-gated | PAR-NET-12 | process / ci-only | GET /v1/policies under system.authz is not asserted by any PAR scenario. |
| SEC-013 | P0 | Management service authentication | planned | PAR-CP-07 | process / ci-only | Bundle-service credentials (bearer, OAuth2, client TLS, cloud) are scope-gated (PG-29). |
| SEC-014 | P0 | Outbound service TLS validation | new | PAR-BI-11, PAR-BI-12, PAR-SEC-03 | loopback-http / gate | In scope through http.send (PG-12); PAR-BI-11/12 never use HTTPS. Management-service TLS is scope-gated (PAR-CP-07). |
| SEC-015 | P0 | Bundle integrity verification | planned | PAR-BND-01, PAR-BND-03, PAR-CP-05 | local-fs / gate | PAR-BND-01: one changed byte fails verification with OPA's digest error and no decision is printed. Split in H0 (ID-10): the in-scope remainder keeps SEC-015 (PG-21) as case `sec-015-bundle-integrity-verification`; the PAR-CP-05 control-plane verification moved to the `out` case `sec-015-bundle-integrity-verification-scope-gated`, which keeps catalog id SEC-015 and differs only by the `-scope-gated` name suffix. |
| SEC-016 | P0 | JWT expiration validation | planned | PAR-BI-09 | in-process / gate | PAR-BI-09: exp one second before EvalOptions.Now gives [false, {}, {}]. |
| SEC-017 | P0 | JWT issuer and audience validation | planned | PAR-BI-09 | in-process / gate | The vendored jwtdecodeverify corpus has iss and aud constraint cases; PAR-BI-09 requires all of them to pass. |
| SEC-018 | P0 | JWT invalid signature rejection | planned | PAR-BI-09 | in-process / gate | Corpus io.jwt.verify_* and decode_verify cases with wrong keys must pass. |
| SEC-019 | P0 | Sensitive data masking | planned | PAR-OBS-07 | process / ci-only | Decision-log masking is scope-gated (PG-28). OpaNet in scope logs no decision payloads. |
| SEC-020 | P0 | Restrict outbound HTTP destinations | new | PAR-BI-13, PAR-BI-16, PAR-SEC-04 | in-process / gate | PAR-BI-13 covers allow_net for schema $ref only; PAR-BI-16 covers the designer kill switch. http.send against capabilities allow_net is not asserted. |
| SEC-021 | P0 | Restrict unavailable built-ins | existing | E2E-P3-02, E2E-P7-09, PAR-LANG-06, PAR-CLI-05, PAR-BND-07, PAR-BI-16 | in-process / gate | A builtin outside the supported profile is rego_type_error (E2E-P3-02) and 422 in the designer (E2E-P7-09). Unsafe-builtin lists and capabilities files are planned. |
| SEC-022 | P0 | Archive path traversal prevention | new | PAR-BND-12 | local-fs / gate | BundlePaths.Normalize rejects '..' and drive segments and has a unit test (BundleTests.Read_PathEscapingTheBundleRoot_IsRejected), but no scenario drives a crafted .tar.gz through the CLI and writer. |
| SEC-023 | P0 | Untrusted input cannot change policy semantics | new | PAR-SEC-05 | in-process / gate | No scenario feeds hostile input (Rego text, data-shaped keys) to a fixed policy. |
| SEC-024 | P0 | Request resource exhaustion protection | new | E2E-P4-11, E2E-P2-08, E2E-P4-12, E2E-P7-07, E2E-P7-09, E2E-P7-10, PAR-BI-04, PAR-SRV-08, PAR-SEC-06 | designer-host / gate | Existing: deadlines with a cooperative builtin, parser nesting, trace cap, session limit, 1 MiB body, timeout clamp. Missing: JSON nesting limits on input and a CPU-bound evaluation (no cooperative builtin) cancelled by the deadline. |
| SEC-025 | P0 | Configuration secret redaction | planned | PAR-SRV-11, PAR-CP-09 | process / ci-only | /v1/config redaction is scope-gated. The designer host configuration holds no secrets. |
| SEC-026 | P0 | Management credential rotation | planned | PAR-CP-07 | process / ci-only | PAR-CP-07 re-reads token_path between downloads (rotation); scope-gated. |
| SEC-027 | P0 | Default-deny enforcement integration | new | E2E-P4-01, E2E-P4-05, PAR-SEC-07 | in-process / gate | Existing scenarios check true/undefined decisions; none asserts that ResultSet.Allowed is false for every non-true shape and that errors and timeouts reach the embedder as exceptions to deny on. |
| SEC-028 | P0 | Tenant data isolation in hosting architecture | new | E2E-P7-12, E2E-P4-05, PAR-SEC-08 | designer-host / gate | Path confinement and thread safety exist; isolation between engines and between designer workspaces is not asserted. |
| SEC-029 | P1 | Dependency vulnerability scanning | new | PAR-SEC-09 | local-fs / ci-only | build.yml has no vulnerability audit step and the repo has no dependabot config. |
| SEC-030 | P1 | Container image security scanning | na | – |  | OpaNet ships NuGet packages and a dotnet tool, no container image; tests/e2e/*/Dockerfile.* are test fixtures and are not published. The .NET equivalent is package scanning (SEC-029). |

### TS-19 Concurrency

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| CON-001 | P0 | Parallel policy evaluation | new | E2E-P4-05, PAR-SRV-10, PAR-CON-03 | in-process / gate | E2E-P4-05 shares one prepared query with two inputs; no scenario prepares and evaluates many queries from one engine in parallel with per-call distinct inputs. PAR-SRV-10 is the scope-gated HTTP variant. |
| CON-002 | P0 | Parallel prepared-query evaluation | existing | E2E-P4-05 | in-process / gate | E2E-P4-05: 64 parallel EvaluateAsync calls on one PreparedQuery, each correct, none throws. |
| CON-003 | P0 | Simultaneous policy updates | new-gated | PAR-SRV-22 | process / ci-only | Policy writes exist only in the excluded server (D6, PG-25); OpaNet engines are immutable. |
| CON-004 | P0 | Simultaneous data updates | new-gated | PAR-SRV-22 | process / ci-only | Server data API (D6). Concurrent writers on InMemoryStore itself are covered under TS-13 STO-009. |
| CON-005 | P0 | Policy update during evaluation | new | PAR-CON-04 | in-process / gate | In OpaNet an update is a new RegoEngine; no scenario proves in-flight evaluations keep their engine's policy/data pair while a new engine is swapped in. |
| CON-006 | P0 | Data update during evaluation | new | E2E-P1-14, PAR-CON-04 | in-process / gate | E2E-P1-14 is store-level snapshot isolation; the engine-level swap is unasserted. |
| CON-007 | P0 | Bundle activation during evaluation | new | PAR-CON-04 | in-process / gate | Activating a bundle in OpaNet = building an engine with AddBundle; server-side activation is TS-13 STO-013 (scope-gated). |
| CON-008 | P0 | Configuration reload during evaluation | new-gated | PAR-CP-20 | loopback-http / ci-only | Discovery and runtime reconfiguration are excluded (D6, PG-29). |
| CON-009 | P0 | Concurrent cache access | new | PAR-LANG-05, PAR-CON-05 | in-process / gate | The inter-query cache (PG-17) is shared across evaluations; PAR-LANG-05 tests it single-threaded only. |
| CON-010 | P1 | Concurrent log delivery and evaluation | new-gated | PAR-CP-20 | loopback-http / ci-only | Decision logs are excluded (D6, PG-28). |
| CON-011 | P0 | Transaction lock contention | new | PAR-CON-06 | in-process / gate | InMemoryStore's single write lock (SemaphoreSlim) under contention is unasserted. |
| CON-012 | P0 | Deadlock detection | new | PAR-CON-06 | in-process / gate | .NET has no runtime deadlock detector; OpaNet's one documented hazard (non-reentrant write lock) must surface as TimeoutException, and the MSTest timeout turns any hang into a failure. |
| CON-013 | P0 | Data race detection | na | – |  | Go `-race` detector has no .NET counterpart on the gate. .NET equivalent: immutable RegoValue/engine design plus the parallel stress scenarios for CON-001, CON-002 (E2E-P4-05), CON-005 and STO-007/009 (TS-13). |
| CON-014 | P1 | Goroutine leak detection | new | PAR-CON-07 | in-process / gate | .NET equivalent of a goroutine leak is a leaked thread or task: PreparedQuery runs each evaluation on a dedicated LongRunning thread, which must end after completion or cancellation. |
| CON-015 | P0 | Shutdown with in-flight requests | new-gated | PAR-NET-08, PAR-NET-13 | process / ci-only | Server shutdown (D6, PG-26). PAR-NET-08 asserts the wait/grace periods but not that in-flight requests complete. |

### TS-20 Reliability and fault injection

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| REL-001 | P0 | Unexpected process termination | new | E2E-P8-02, PAR-CP-04, PAR-REL-05 | process / ci-only | E2E-P8-02 covers the browser side (unsaved buffers replayed after a drop); PAR-CP-04 covers server bundle persistence (scope-gated). No scenario kills the designer host and checks saved workspace files after restart. |
| REL-002 | P0 | Graceful service restart | new | E2E-P8-02, PAR-NET-08, PAR-REL-05 | process / ci-only | Server shutdown periods are PAR-NET-08 (scope-gated). The designer host has no stated shutdown contract today; PAR-REL-05 defines one (drain eval, close /lsp with 1001). |
| REL-003 | P0 | Host reboot | planned | PAR-CP-04 | process / ci-only | The catalog's assertion is bundle persistence across a restart, which PAR-CP-04 asserts (scope-gated). A machine reboot adds nothing a process restart does not; designer files after restart are PAR-REL-05. |
| REL-004 | P0 | Bundle server unavailable | new-gated | PAR-CP-02, PAR-CP-05, PAR-CP-21 | process / ci-only | PAR-CP-02 covers 304 and PAR-CP-05 a tampered bundle; neither asserts an unreachable or failing service. |
| REL-005 | P0 | Discovery server unavailable | new-gated | PAR-CP-06, PAR-CP-22 | process / ci-only | PAR-CP-06 only covers a healthy discovery service. |
| REL-006 | P0 | Decision-log server unavailable | new-gated | PAR-OBS-07, PAR-OBS-21 | process / ci-only | PAR-OBS-07 only covers a healthy log service; buffer limits and drops are not asserted. |
| REL-007 | P0 | Status server unavailable | new-gated | PAR-OBS-10, PAR-OBS-21 | process / ci-only | PAR-OBS-10 only covers a healthy status service. |
| REL-008 | P0 | DNS failure | new | PAR-BI-10, PAR-REL-06 | in-process / gate | PAR-BI-10 asserts a resolver failure is undefined or a strict error; recovery (failure not remembered) and http.send name-resolution failure are not asserted. Server-side DNS for bundle downloads is scope-gated. |
| REL-009 | P0 | Network partition | new | E2E-P9-01, E2E-P9-02, PAR-REL-07 | in-process / gate | The gate runs without network (E2E-P9-01/02) but never asserts that network-free decisions are untouched while network builtins fail. |
| REL-010 | P0 | High network latency | new | E2E-P4-11, E2E-P7-10, PAR-BI-11, PAR-REL-08 | in-process / gate | Deadlines are proven with a cooperative test builtin; PAR-BI-11 lists the http.send timeout option but asserts nothing about it. |
| REL-011 | P0 | Intermittent network failure | new | PAR-BI-11, PAR-REL-06 | in-process / gate | In scope through http.send and net.lookup_ip_addr; the bundle-download part is scope-gated (PAR-CP-21). |
| REL-012 | P0 | HTTP 429 response | new | PAR-BI-11, PAR-REL-09 | in-process / gate | http.send returns 429 as a value and only retries transport errors (max_retry_attempts). Downloader backoff on 429 is scope-gated (PAR-CP-21). |
| REL-013 | P0 | HTTP 500/503 response | new | PAR-BI-11, PAR-REL-09 | in-process / gate | As REL-012 for 500 and 503. |
| REL-014 | P0 | Management endpoint returns invalid content | new-gated | PAR-CP-05, PAR-SRV-14, PAR-CP-21 | process / ci-only | PAR-CP-05 covers a bad signature and PAR-SRV-14 a bad local file; corrupt archives and wrong content types from the service are not asserted. |
| REL-015 | P0 | Disk full | new | PAR-REL-10 | local-fs / gate | In scope for CLI writes (fmt -w, build -o) and designer workspace saves. ENOSPC is produced with /dev/full on the Linux leg only. |
| REL-016 | P0 | Disk permission failure | new | PAR-REL-10 | local-fs / gate | No scenario writes to a read-only target. |
| REL-017 | P0 | Memory pressure | new | PAR-REL-11 | process / ci-only | Needs a real process with DOTNET_GCHeapHardLimit, so it cannot run in the gate's test host. |
| REL-018 | P0 | CPU saturation | new | E2E-P4-05, PAR-PERF-06 | in-process / off-gate | E2E-P4-05 proves correctness with 64 parallel calls. OpaNet has no latency SLO (NG-8), so latency under saturation is recorded, never compared. |
| REL-019 | P0 | Invalid configuration at startup | new | E2E-P4-04, E2E-P5-07, PAR-DES-04 | designer-host / gate | Engine and CLI configuration errors exist (E2E-P4-04, E2E-P5-07). DesignerOptions are bound without validation today, so bad values fail late, at first use. |
| REL-020 | P0 | Invalid configuration update | new | PAR-DES-04 | designer-host / gate | The designer host reloads appsettings.json live (runbook section 3). An invalid discovery config is the scope-gated part (PAR-CP-22). |
| REL-021 | P0 | Certificate expiration | new | PAR-REL-12 | loopback-http / gate | In scope through http.send server-certificate checks. Expired client certificates on the server are scope-gated (PAR-NET-11, TS-18). |
| REL-022 | P0 | System clock changes | new | PAR-BI-07, PAR-BI-09, PAR-REL-13 | in-process / gate | PAR-BI-07 fixes the clock within one evaluation; a wall-clock jump between evaluations and its independence from deadlines is not asserted. |
| REL-023 | P0 | External built-in service failure | new | PAR-BI-10, PAR-BI-11, PAR-REL-07 | in-process / gate | PAR-BI-10 covers the strictness matrix for net.lookup_ip_addr and PAR-BI-11 raise_error false; http.send under strict and non-strict builtin errors is not asserted. |
| REL-024 | P0 | Evaluation cancellation storm | new | E2E-P4-11, E2E-P6-03, PAR-REL-14 | in-process / gate | Existing scenarios cancel one evaluation or one compile; mass cancellation and return to baseline are not asserted. |
| REL-025 | P0 | Continuous operation for seven days | new | PAR-PERF-07 | process / off-gate | Informational soak (NG-8): the resource trend is recorded and reviewed, not compared with a growth budget. |

### TS-21 High availability

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| HA-001 | P0 | Deploy multiple OPA replicas | new-gated | PAR-SRV-23 | process / ci-only | Replicas of a decision server only exist if the server is lifted (D6, PG-25). An embedder scales by running more application instances, each with its own engine; their consistency is PAR-BND-13. |
| HA-002 | P0 | Distribute traffic across replicas | new-gated | PAR-SRV-10, PAR-SRV-23 | process / ci-only | PAR-SRV-10 loads one server; traffic spread over several is not asserted. |
| HA-003 | P0 | Terminate one replica | new-gated | PAR-SRV-23 | process / ci-only | Server-only; the designer host is single-user and loopback (D11), so it has no replicas. |
| HA-004 | P0 | Recover terminated replica | new-gated | PAR-SRV-23 | process / ci-only | Server-only. |
| HA-005 | P1 | Scale replicas horizontally | new-gated | PAR-SRV-23 | process / ci-only | Server-only. |
| HA-006 | P1 | Remove replicas while traffic is active | new-gated | PAR-NET-08, PAR-SRV-23 | process / ci-only | PAR-NET-08 covers one server's shutdown periods; removal behind a balancer under load is not asserted. |
| HA-007 | P0 | Distribute identical bundles to replicas | new | E2E-P5-02, E2E-P5-05, PAR-BND-13 | in-process / gate | E2E-P5-02 proves the writer is deterministic and E2E-P5-05 that directory and archive agree; identical decisions from independent engines and processes loading one bundle are not asserted. |
| HA-008 | P0 | Measure policy revision convergence | new-gated | PAR-CP-02, PAR-OBS-10, PAR-CP-23 | process / ci-only | Convergence needs bundle polling (scope-gated). PAR-CP-02 and PAR-OBS-10 cover one server. |
| HA-009 | P0 | Detect inconsistent policy revisions | new-gated | PAR-SRV-01, PAR-OBS-10, PAR-CP-23 | process / ci-only | PAR-SRV-01 (provenance) and PAR-OBS-10 (status) expose a revision per server but never compare servers. |
| HA-010 | P0 | Compare decisions across replicas | new | E2E-P4-05, PAR-BND-13 | in-process / gate | In scope as decision equality across independent engines and OS processes on Linux and Windows. |
| HA-011 | P0 | Rolling upgrade under load | new | PAR-EMB-12 | in-process / gate | For an embedder, an upgrade means building a new engine and swapping it in while evaluations run; engines are immutable, so the swap must be atomic. Fleet-level rolling of server replicas is scope-gated (PAR-SRV-23). |
| HA-012 | P0 | Rollback under load | new | PAR-EMB-12 | in-process / gate | Rollback is the same swap back to the previous engine; the designer's config-only rollbacks (kill switches) are covered by E2E-P7-14/E2E-P7-16. |
| HA-013 | P1 | Availability-zone failure | na | – |  | Infrastructure topology, not product behavior: no lab or cloud environment exists, and replicas share no state, so a zone loss is the loss of several replicas (PAR-SRV-23, scope-gated). |
| HA-014 | P0 | Management-plane outage | new-gated | PAR-CP-04, PAR-CP-23 | process / ci-only | PAR-CP-04 covers restart with persistence; a fleet continuing through a control-plane outage is not asserted. Single-server outage detail is PAR-CP-21 (TS-20). |
| HA-015 | P1 | Network partition between agents | na | – |  | OPA (and OpaNet) instances never talk to each other, so a partition between them has no observable effect; partition from the control plane is HA-014. |
| HA-016 | P0 | Restore service after complete deployment outage | new-gated | PAR-CP-04, PAR-SRV-23 | process / ci-only | Cold start of all replicas, with and without the bundle service, is not asserted beyond PAR-CP-04's single server. |

### TS-22 Performance

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| PERF-001 | P1 | Single simple policy evaluation | new | E2E-P9-12, PAR-PERF-08 | in-process / ci-only | AuthzAdminAllowed exists and E2E-P9-12 checks its decision; the benchmarks job reports mean and allocations but not P95/P99 or throughput. Never gated (NG-8), so there is no regression budget. |
| PERF-002 | P1 | Complex policy evaluation | new | E2E-P9-12, PAR-PERF-09 | in-process / ci-only | RbacGrantAllowed and InventoryPackage are small; a realistic multi-rule workload (the PAR-ENG-05 REST-authz policy) is not benchmarked. |
| PERF-003 | P1 | Prepared versus unprepared query | new | PAR-PERF-09 | in-process / ci-only | No benchmark prepares per operation. |
| PERF-004 | P1 | Indexed versus unindexed rules | new | E2E-P3-14, PAR-BI-05, PAR-PERF-09 | in-process / ci-only | E2E-P3-14 and PAR-BI-05 prove candidate narrowing, not its cost. |
| PERF-005 | P1 | Native versus Wasm evaluation | new-gated | PAR-PERF-10 | process / ci-only | Wasm is excluded (D6) and PD-4 recommends keeping it excluded permanently. |
| PERF-006 | P1 | REST versus embedded Go SDK | new-gated | PAR-SRV-12, PAR-ENG-05, PAR-PERF-10 | process / ci-only | The embedded side maps to RegoEngineBuilder/PreparedQuery. PAR-SRV-12 records REST timings and PAR-ENG-05 in-process correctness, but nothing compares the two; the REST server is scope-gated. |
| PERF-007 | P1 | Cold startup | new | PAR-PERF-11 | process / ci-only | Startup of the opanet tool and the designer host is not measured. |
| PERF-008 | P1 | First query after startup | new | PAR-PERF-11 | process / ci-only | All current benchmarks warm up first. |
| PERF-009 | P1 | Warm query execution | new | E2E-P9-12, PAR-PERF-08 | in-process / ci-only | The warm benchmarks exist; percentile and throughput reporting is the missing part. |
| PERF-010 | P1 | Policy compilation | new | E2E-P9-12, PAR-PERF-08 | in-process / ci-only | CompilePolicySet exists; percentile reporting is the missing part. |
| PERF-011 | P1 | Partial evaluation | new-gated | PAR-PERF-10 | process / ci-only | Partial evaluation is excluded (D6, PG-24). |
| PERF-012 | P1 | Bundle download | new-gated | PAR-PERF-10 | process / ci-only | Bundle download is excluded (D6, PG-29). Local bundle activation is in scope (PAR-PERF-12). |
| PERF-013 | P1 | Bundle activation | new | PAR-PERF-12 | in-process / ci-only | Activation maps to TarGzBundleSource + AddBundle + Build; not measured today. |
| PERF-014 | P1 | Large data loading | new | PAR-PERF-12 | in-process / ci-only | Not measured today. |
| PERF-015 | P1 | High-frequency policy updates | new | E2E-P6-03, PAR-PERF-13 | in-process / ci-only | OpaNet updates by rebuilding the engine (STO-iface Differs); server policy writes are scope-gated. E2E-P6-03 proves the LSP cancels stale compiles, not their cost. |
| PERF-016 | P1 | High-frequency data updates | new | PAR-PERF-13 | in-process / ci-only | Data updates are rebuild-and-swap in OpaNet; /v1/data writes are scope-gated. |
| PERF-017 | P1 | Concurrent query load | new | E2E-P4-05, PAR-SRV-10, PAR-PERF-14 | in-process / ci-only | E2E-P4-05 and PAR-SRV-10 assert correctness under concurrency, not throughput. |
| PERF-018 | P1 | Decision logging overhead | new-gated | PAR-PERF-10 | process / ci-only | Decision logs are excluded (D6, PG-28). |
| PERF-019 | P1 | OpenTelemetry overhead | new | E2E-P4-19, PAR-PERF-15 | in-process / ci-only | The engine emits ActivitySource/Meter telemetry (A18, E2E-P4-19); the cost of a listening exporter is not measured. Server OTLP export is scope-gated. |
| PERF-020 | P1 | Prometheus metrics overhead | new-gated | PAR-PERF-10 | process / ci-only | Prometheus /metrics is a server feature (D6, PG-27). |
| PERF-021 | P1 | External HTTP built-in calls | new | PAR-BI-11, PAR-BI-12, PAR-PERF-16 | loopback-http / ci-only | Depends on http.send (PG-12); PAR-BI-11/12 prove behavior, not cost. |
| PERF-022 | P1 | Cache hit versus cache miss | new | PAR-LANG-05, PAR-BI-12, PAR-PERF-16 | loopback-http / ci-only | Depends on the inter-query cache (PG-17). |
| PERF-023 | P1 | Garbage collection pressure | new | E2E-P9-12, PAR-PERF-17 | in-process / ci-only | PolicyBenchmarks already has [MemoryDiagnoser]; GC-mode comparison and per-generation counts are not reported, and nothing fails if the diagnoser is removed. |
| PERF-024 | P1 | CPU and memory constrained runtime | new | PAR-PERF-17 | in-process / ci-only | No benchmark job limits heap or processor count. |
| PERF-025 | P1 | Long-running memory stability | new | PAR-PERF-18 | in-process / off-gate | Engine-level soak; the designer-host soak is PAR-PERF-07 (TS-20). |

### TS-23 Scalability

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| SCL-001 | P1 | Policy rules | new | E2E-P3-14, PAR-PERF-19 | in-process / off-gate | E2E-P3-14 checks that indexing picks one of many rules; cost as rule count grows is not measured. OpaNet has no SLO (NG-8), so the 'first breached SLO' becomes a reported knee, never a failure. |
| SCL-002 | P1 | Policy modules | new | PAR-PERF-19 | in-process / off-gate | Not measured today. |
| SCL-003 | P1 | Data document size | new | PAR-PERF-20 | in-process / off-gate | Not measured today. |
| SCL-004 | P1 | Input size | new | E2E-P7-09, PAR-PERF-20 | in-process / off-gate | E2E-P7-09 proves the designer's 1 MiB body limit; embedder input size scaling is not measured. |
| SCL-005 | P1 | Concurrent clients | new | E2E-P4-05, E2E-P7-07, PAR-PERF-21 | in-process / off-gate | Correctness at 64 parallel calls and the 16-session limit exist; a client-count sweep does not. |
| SCL-006 | P1 | Target request rate | new | PAR-PERF-21 | in-process / off-gate | Not measured today. |
| SCL-007 | P1 | Bundle size | new | PAR-PERF-22 | local-fs / off-gate | Not measured today. |
| SCL-008 | P1 | Bundles per instance | new | E2E-P5-12, PAR-PERF-22 | local-fs / off-gate | Multiple bundles in one engine work (repeated -b, AddBundle); how cost grows with their number is not measured. |
| SCL-009 | P1 | OPA replicas | new-gated | PAR-SRV-10, PAR-PERF-23 | process / off-gate | Replicas of a decision server exist only if the server is lifted (D6). Embedders scale with their own application instances. |
| SCL-010 | P1 | Managed OPA agents | new-gated | PAR-PERF-23 | process / off-gate | Management (bundle polling, status) is scope-gated (PG-28, PG-29). |
| SCL-011 | P1 | Policy update frequency | new | E2E-P6-03, PAR-PERF-19 | in-process / off-gate | Updates are rebuild-and-swap in OpaNet; server policy writes are scope-gated. |
| SCL-012 | P1 | Decision-log event rate | new-gated | PAR-PERF-23 | process / off-gate | Decision logs are scope-gated (PG-28). |
| SCL-013 | P1 | Available CPU cores | new | PAR-PERF-24 | process / off-gate | Needs a child process per DOTNET_PROCESSOR_COUNT value. |
| SCL-014 | P1 | Available memory | new | PAR-PERF-24 | process / off-gate | Needs a child process per DOTNET_GCHeapHardLimit value. |
| SCL-015 | P1 | Continuous load duration | new | PAR-PERF-25 | process / off-gate | Reuses the soak harnesses of PAR-PERF-18 (TS-22) and PAR-PERF-07 (TS-20) at fixed durations. |

### TS-24 Observability

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| OBS-001 | P1 | Structured JSON logging | new | PAR-SRV-11, PAR-DES-05 | process / ci-only | Partial: PAR-SRV-11 covers the scope-gated server's --log-format; the designer host's structured logs are in scope and unproven. |
| OBS-002 | P1 | Log severity filtering | new | PAR-SRV-09, PAR-SRV-11, PAR-DES-05 | process / ci-only | Partial: server log levels are in PAR-SRV-09/11; the designer host's per-category level filter is new. |
| OBS-003 | P1 | Prometheus metrics endpoint | planned | PAR-OBS-01 | process / ci-only | The designer host has no /metrics by design; it exports OTLP (runbook section 1). |
| OBS-004 | P1 | HTTP request counter | new | PAR-OBS-01, PAR-DES-06 | designer-host / gate | Partial: PAR-OBS-01 covers the server counter. The host's eval error-rate SLI (runbook section 2) is computed from http.server spans; no scenario proves the spans carry route and status. |
| OBS-005 | P1 | HTTP request latency histogram | planned | PAR-OBS-01 | process / ci-only | The host has no HTTP latency histogram (span durations only); engine latency is opanet.eval.duration (E2E-P4-19). |
| OBS-006 | P1 | Go runtime metrics | na | – |  | Go runtime (go_* series) has no .NET meaning. Equivalent: the System.Runtime meter and dotnet-counters. |
| OBS-007 | P1 | Process CPU and memory metrics | new-gated | PAR-OBS-22 | process / ci-only |  |
| OBS-008 | P1 | Policy evaluation timing | existing | E2E-P4-19, E2E-P4-11, E2E-P7-08, PAR-CLI-04, PAR-OBS-02 | in-process / gate | opanet.eval.duration (ok, cancelled), ResultSet.Metrics and durationMs in /api/v1/eval are proven; CLI --metrics and server ?metrics are planned. |
| OBS-009 | P1 | Policy compilation timing | existing | E2E-P4-19, PAR-OBS-02 | in-process / gate | opanet.compile.duration with outcome and rego_version tags; server compile-stage timers are planned. |
| OBS-010 | P1 | Bundle download and activation metrics | new-gated | PAR-OBS-10, PAR-OBS-23 | process / ci-only | Partial: PAR-OBS-10 says only 'metrics in upstream's shape'. |
| OBS-011 | P1 | Decision-log delivery metrics | new-gated | PAR-OBS-24 | process / ci-only |  |
| OBS-012 | P1 | Decision-log dropped-event metrics | new-gated | PAR-OBS-25 | process / ci-only |  |
| OBS-013 | P1 | OpenTelemetry trace export | new | E2E-P7-15, PAR-OBS-03, PAR-OBS-04, PAR-DES-07 | loopback-http / gate | Partial: E2E-P7-15 proves in-process spans; OTLP export from the designer host (Telemetry:OtlpEndpoint) is only unit-tested (HostTelemetryEndpointTests). |
| OBS-014 | P1 | Incoming trace-context propagation | existing | E2E-P7-15, PAR-OBS-04 | designer-host / gate |  |
| OBS-015 | P1 | Outgoing HTTP trace propagation | new | PAR-OBS-04, PAR-OBS-26 | loopback-http / gate | Engine-level http.send arrives with PG-12; PAR-OBS-04 checks the client span on the gated server, not the outgoing traceparent header. |
| OBS-016 | P1 | Correlate traces with decision ID | planned | PAR-OBS-05 | process / ci-only |  |
| OBS-017 | P1 | OTLP collector unavailable | new | PAR-REL-15 | loopback-http / gate |  |
| OBS-018 | P1 | Trace sampling configuration | new-gated | PAR-OBS-27 | process / ci-only | The designer host has no sampling setting (always on); only the gated server's distributed_tracing.sample_percentage applies. |
| OBS-019 | P1 | Query explanation output | planned | PAR-CLI-03, PAR-SRV-07 | golden / gate | In-process trace and the designer trace overlay are already proven (E2E-P4-12, E2E-P4-13, E2E-P7-08, E2E-P8-17); OPA's --explain/?explain formats are planned. Split in H0 (ID-10): the in-scope remainder keeps OBS-019 (H3) as case `obs-019-query-explanation-output`; the PAR-SRV-07 server explain steps moved to the `out` case `obs-019-query-explanation-output-scope-gated`, which keeps catalog id OBS-019 and differs only by the `-scope-gated` name suffix. |
| OBS-020 | P1 | Evaluation profiling | planned | PAR-CLI-04 | in-process / gate |  |
| OBS-021 | P1 | Metric cardinality under load | new | PAR-OBS-28 | in-process / gate |  |
| OBS-022 | P1 | Telemetry resource consumption | new | PAR-PERF-26 | in-process / ci-only | Informational benchmark; gate runs only the smoke invocation (NG-8). |

### TS-25 Compatibility

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| CPT-001 | P0 | Linux AMD64 | existing | E2E-P9-01, E2E-P4-16, E2E-P9-10, PAR-CLI-17 | in-process / ci-only | build.yml runs the whole gate, including the corpus, on ubuntu-latest (x64); the packed tool is installed and run in `acceptance-process` (E2E-P9-10), which packs `./packages`, so the case is `ci-only` (H5, ES-6.03). |
| CPT-002 | P0 | Linux ARM64 | new | PAR-COMPAT-01 | in-process / ci-only | No CI leg runs on arm64. |
| CPT-003 | P0 | Windows AMD64 | existing | E2E-P9-01, E2E-P1-01, E2E-P4-16 | in-process / gate | build.yml runs the gate on windows-latest (x64) in Debug and Release; E2E-P1-01 checks no net462 output on that leg. |
| CPT-004 | P1 | macOS AMD64 | new | PAR-COMPAT-01 | in-process / ci-only | No CI leg runs on macOS. |
| CPT-005 | P1 | macOS ARM64 | new | PAR-COMPAT-01 | in-process / ci-only | No CI leg runs on macOS. |
| CPT-006 | P0 | Supported Go compiler versions | na | – |  | OpaNet is not built with Go. Equivalent: the .NET SDK is pinned by global.json (10.0.100, C-21) and every assembly targets net10.0 only (E2E-P1-01). |
| CPT-007 | P1 | Rego v0 compatibility mode | na | – |  | Rego v0 and the v0/v1 compatibility mode are excluded (C-2, D6). Equivalent: v0 requests fail with opanet_invalid_rego_version (E2E-P4-04, E2E-P5-07; --compatible v0 in PAR-CLI-21). |
| CPT-008 | P0 | Rego v1 policies | existing | E2E-P4-06, E2E-P5-08, E2E-P5-01, E2E-P4-16, PAR-CLI-21, PAR-ENG-01 | in-process / gate | OpaNet defaults to v2 (D1); v1 semantics via WithRegoVersion(V1), --rego-version 1 and manifest rego_version 1 are asserted; non-v2 corpus files run at V1. |
| CPT-009 | P1 | Mixed-version policy modules | existing | E2E-P3-07, E2E-P5-01, PAR-CLI-21 | in-process / gate | v1 and v2 modules compile together with per-module not semantics; file_rego_versions > manifest > import rego.v2 > default precedence (C-3). |
| CPT-010 | P0 | Previous-version policy bundles | new | E2E-P5-01, E2E-P5-02, PAR-BND-05, PAR-COMPAT-02 | local-fs / gate | Bundles are only round-tripped through OpaNet's own writer; no bundle produced by opa build is loaded, and v0 manifests are not asserted. |
| CPT-011 | P0 | REST API backward compatibility | planned | PAR-SRV-01, PAR-SRV-03 | process / ci-only | OPA REST server is excluded (D6); scope-gated PAR-SRV-01 compares v1 data API responses with upstream and PAR-SRV-03 keeps the legacy v0 data API and POST / default decision. |
| CPT-012 | P0 | Go SDK backward compatibility | new | PAR-EMB-01, PAR-EMB-13 | in-process / gate | Mapped to the .NET embedding facade; PAR-EMB-01 maps upstream options to members but nothing prevents a breaking change to the public API between OpaNet releases. |
| CPT-013 | P0 | Wasm ABI compatibility | new-gated | PAR-CMP-05, PAR-CMP-12 | process / ci-only | Wasm is excluded (D6, PD-4); PAR-CMP-05 checks results but not the ABI version against capabilities wasm_abi_versions (which OpaNet ignores today). |
| CPT-014 | P1 | Built-in capability compatibility | new | E2E-P1-05, E2E-P3-02, E2E-P4-03, E2E-P5-07, PAR-BI-01, PAR-BND-07, PAR-CLI-13, PAR-COMPAT-03 | golden / gate | Only the 1.23.0 capabilities are exercised; capabilities files of earlier OPA versions (missing template_strings, rego_v2_import) and --capabilities <older version> are not. |
| CPT-015 | P0 | Configuration compatibility across upgrades | new-gated | PAR-CP-09, PAR-CP-24 | process / ci-only | OPA config files belong to the excluded server/agent (D6); PAR-CP-09 checks substitution and overrides, not legacy keys from earlier 1.x configs. |
| CPT-016 | P0 | JSON and YAML interoperability | new | E2E-P5-04, E2E-P1-13, PAR-BI-02, PAR-CLI-11, PAR-CLI-27 | local-fs / gate | Bundle data.yaml and JSON number exactness are asserted; opanet eval -d loads only .rego and .json and -i only JSON, so YAML data and input files on the CLI are a gap. |
| CPT-017 | P1 | Cross-platform path handling | new | E2E-P5-05, E2E-P7-12, PAR-CLI-17, PAR-CLI-16, PAR-COMPAT-04 | local-fs / gate | PAR-CLI-17 (ci-only) checks absolute paths and the c: prefix on Linux; no gate test checks Windows separators in bundle entries, data mount paths and file_rego_versions globs. |
| CPT-018 | P1 | UTF-8 and Unicode interoperability | existing | E2E-P1-13, E2E-P2-09, E2E-P4-14, E2E-P4-18, E2E-P2-10 | in-process / gate | Code-point string semantics, UTF-16 LSP columns, emoji substring/count and the strings.rego differential golden. |

### TS-26 Deployment lifecycle

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| DEP-001 | P0 | Install standalone binary | new | E2E-P9-09, E2E-P9-10, E2E-P8-21, PAR-CLI-14, PAR-CLI-17, PAR-DEP-01 | process / ci-only | Partial: E2E-P9-09/10 pack and install offline, E2E-P8-21 checks the published host, PAR-CLI-14/17 print the version. Nothing asserts the installed version, update, downgrade or uninstall. |
| DEP-002 | P0 | Deploy container image | new-gated | PAR-DEP-02 | container / ci-only | OpaNet ships no server or container image; OpaNet.Server is excluded (D6, PG-25). |
| DEP-003 | P0 | Deploy non-root container | new-gated | PAR-DEP-02 | container / ci-only | OpaNet ships no server or container image; OpaNet.Server is excluded (D6, PG-25). |
| DEP-004 | P1 | Deploy with read-only filesystem | new-gated | PAR-DEP-02 | container / ci-only | OpaNet ships no server or container image; OpaNet.Server is excluded (D6, PG-25). |
| DEP-005 | P0 | Deploy as sidecar | new-gated | PAR-SRV-01, PAR-DEP-03 | container / ci-only | Server deployment topology (D6). PAR-SRV-01 covers the server on loopback only, not pod packaging. |
| DEP-006 | P0 | Deploy as independent service | planned | PAR-SRV-01, PAR-SRV-06 | process / ci-only | Scope-gated. Server started as its own process; health polled; decisions and provenance version asserted. |
| DEP-007 | P0 | Deploy on Kubernetes | new-gated | PAR-SRV-01, PAR-DEP-03 | container / ci-only | Server deployment topology (D6). PAR-SRV-01 covers the server on loopback only, not pod packaging. |
| DEP-008 | P1 | Deploy as Windows service using service wrapper | new-gated | PAR-DEP-04 | process / ci-only | Server as a Windows service (D6). .NET equivalent: Microsoft.Extensions.Hosting.WindowsServices. |
| DEP-009 | P1 | Deploy without internet access | existing | E2E-P9-10, E2E-P9-02 | local-fs / ci-only | E2E-P9-10 installs from a feed whose only source is ./packages and evaluates; E2E-P9-02 keeps the gate free of non-loopback network. |
| DEP-010 | P0 | Bootstrap using local policy | existing | E2E-P5-05, E2E-P5-12, E2E-P4-01 | local-fs / gate | Local policy bootstrap = opanet eval -d/-b from disk and AddModule/AddBundle in the facade. |
| DEP-011 | P0 | Bootstrap using remote bundle | planned | PAR-CP-01 | loopback-http / ci-only | Scope-gated (bundle download, D6). |
| DEP-012 | P0 | Configure persistent bundle storage | planned | PAR-CP-04 | loopback-http / ci-only | Scope-gated (bundle persistence, D6). |
| DEP-013 | P0 | Upgrade OPA binary | new | E2E-P9-09, E2E-P9-10, E2E-P8-21, PAR-CLI-14, PAR-CLI-17, PAR-DEP-01 | process / ci-only | Partial: E2E-P9-09/10 pack and install offline, E2E-P8-21 checks the published host, PAR-CLI-14/17 print the version. Nothing asserts the installed version, update, downgrade or uninstall. |
| DEP-014 | P0 | Upgrade container image | new-gated | PAR-DEP-02 | container / ci-only | OpaNet ships no server or container image; OpaNet.Server is excluded (D6, PG-25). |
| DEP-015 | P0 | Roll back OPA version | new | E2E-P9-09, E2E-P9-10, E2E-P8-21, PAR-CLI-14, PAR-CLI-17, PAR-DEP-01 | process / ci-only | Partial: E2E-P9-09/10 pack and install offline, E2E-P8-21 checks the published host, PAR-CLI-14/17 print the version. Nothing asserts the installed version, update, downgrade or uninstall. |
| DEP-016 | P0 | Upgrade policy independently of OPA | new | PAR-CP-02, PAR-EMB-14 | local-fs / gate | In scope: policy changes by rebuilding the engine from a new bundle (STO-iface Differs). PAR-CP-02 covers only the scope-gated server path. Split in H0 (ID-10): the in-scope remainder keeps DEP-016 (H4) as case `dep-016-upgrade-policy-independently-of-opa`; the PAR-CP-02 plugin activation moved to the `out` case `dep-016-upgrade-policy-independently-of-opa-scope-gated`, which keeps catalog id DEP-016 and differs only by the `-scope-gated` name suffix. |
| DEP-017 | P0 | Roll back policy independently of OPA | new | PAR-CP-02, PAR-EMB-14 | local-fs / gate | In scope: policy changes by rebuilding the engine from a new bundle (STO-iface Differs). PAR-CP-02 covers only the scope-gated server path. |
| DEP-018 | P0 | Rotate configuration and secrets | planned | PAR-CP-07, PAR-NET-01 | process / ci-only | Scope-gated. token_path re-read (PAR-CP-07) and certificate hot reload (PAR-NET-01). |
| DEP-019 | P1 | Configure CPU and memory limits | new-gated | PAR-DEP-02 | container / ci-only | OpaNet ships no server or container image; OpaNet.Server is excluded (D6, PG-25). |
| DEP-020 | P1 | Uninstall and clean up resources | new | E2E-P9-09, E2E-P9-10, E2E-P8-21, PAR-CLI-14, PAR-CLI-17, PAR-DEP-01 | process / ci-only | Partial: E2E-P9-09/10 pack and install offline, E2E-P8-21 checks the published host, PAR-CLI-14/17 print the version. Nothing asserts the installed version, update, downgrade or uninstall. |

### TS-27 Kubernetes integration

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| K8S-001 | P0 | Allow compliant Pod creation | new | PAR-INT-01 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-002 | P0 | Deny noncompliant Pod creation | new | PAR-INT-01 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-003 | P0 | Reject privileged containers | new | PAR-INT-02 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-004 | P0 | Require non-root container user | new | PAR-INT-02 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-005 | P0 | Reject unauthorized host networking | new | PAR-INT-02 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-006 | P0 | Reject unauthorized hostPath mounts | new | PAR-INT-02 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-007 | P0 | Require CPU and memory limits | new | PAR-INT-02 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-008 | P0 | Require approved container registries | new | PAR-INT-03 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-009 | P0 | Reject latest image tags | new | PAR-INT-03 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-010 | P0 | Require image digest | new | PAR-INT-03 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-011 | P0 | Require mandatory resource labels | new | PAR-INT-04 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-012 | P0 | Require mandatory annotations | new | PAR-INT-04 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-013 | P0 | Validate namespace restrictions | new | PAR-INT-04 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-014 | P0 | Validate service account restrictions | new | PAR-INT-04 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-015 | P0 | Validate RBAC resource definitions | new | PAR-INT-05 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-016 | P0 | Validate ingress configuration | new | PAR-INT-05 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-017 | P0 | Validate network policy configuration | new | PAR-INT-05 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-018 | P0 | Validate persistent volume requirements | new | PAR-INT-05 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-019 | P0 | Validate storage class restrictions | new | PAR-INT-05 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-020 | P0 | Validate deployment replica requirements | new | PAR-INT-05 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-021 | P0 | Validate custom resources | new | PAR-INT-05 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-022 | P0 | Validate resource updates | new | PAR-INT-06 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-023 | P0 | Validate resource deletion | new | PAR-INT-06 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-024 | P0 | Validate dry-run admission | new | PAR-INT-06 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. |
| K8S-025 | P0 | Admission webhook timeout | new-gated | E2E-P4-11, PAR-INT-07 | container / ci-only | Webhook timeout, failurePolicy and rollout need OpaNet.Server as an admission webhook (D6) and a kind cluster. E2E-P4-11 covers only the engine deadline. |
| K8S-026 | P0 | Fail-open configuration | new-gated | E2E-P4-11, PAR-INT-07 | container / ci-only | Webhook timeout, failurePolicy and rollout need OpaNet.Server as an admission webhook (D6) and a kind cluster. E2E-P4-11 covers only the engine deadline. |
| K8S-027 | P0 | Fail-closed configuration | new-gated | E2E-P4-11, PAR-INT-07 | container / ci-only | Webhook timeout, failurePolicy and rollout need OpaNet.Server as an admission webhook (D6) and a kind cluster. E2E-P4-11 covers only the engine deadline. |
| K8S-028 | P0 | Webhook certificate rotation | planned | PAR-NET-01 | process / ci-only | Scope-gated. The OPA-side part of webhook certificate rotation is server certificate hot reload. |
| K8S-029 | P0 | Admission availability during rolling upgrade | new-gated | E2E-P4-11, PAR-INT-07 | container / ci-only | Webhook timeout, failurePolicy and rollout need OpaNet.Server as an admission webhook (D6) and a kind cluster. E2E-P4-11 covers only the engine deadline. |
| K8S-030 | P0 | Detect existing noncompliant resources | new | PAR-INT-08 | in-process / gate | Kubernetes-style policy evaluated by the .NET engine on AdmissionReview JSON fixtures; the cluster and webhook are not involved. Gatekeeper audit controller itself is N/A; this is the replicated-data audit query. |

### TS-28 Application and authorization integration

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| AUTH-001 | P0 | Role-based access control (RBAC) | new | PAR-INT-09 | in-process / gate | App-shaped input through the facade. AUTH-002 partially proven by E2E-P4-01 (subject attributes only). |
| AUTH-002 | P0 | Attribute-based access control (ABAC) | new | E2E-P4-01, PAR-INT-09 | in-process / gate | App-shaped input through the facade. AUTH-002 partially proven by E2E-P4-01 (subject attributes only). |
| AUTH-003 | P0 | Relationship-based access control (ReBAC) | new | PAR-INT-10 | in-process / gate | Needs graph.reachable (PG-07, deferred). |
| AUTH-004 | P0 | Resource ownership validation | new | PAR-INT-09 | in-process / gate | App-shaped input through the facade. AUTH-002 partially proven by E2E-P4-01 (subject attributes only). |
| AUTH-005 | P0 | User-group membership | new | PAR-INT-09 | in-process / gate | App-shaped input through the facade. AUTH-002 partially proven by E2E-P4-01 (subject attributes only). |
| AUTH-006 | P0 | Role inheritance | new | PAR-INT-10 | in-process / gate | Needs graph.reachable (PG-07, deferred). |
| AUTH-007 | P0 | Multiple assigned roles | new | PAR-INT-09 | in-process / gate | App-shaped input through the facade. AUTH-002 partially proven by E2E-P4-01 (subject attributes only). |
| AUTH-008 | P0 | Explicit deny precedence | new | PAR-INT-11 | in-process / gate | Decision structure: deny overrides, default false, missing and unknown identity. |
| AUTH-009 | P0 | Default-deny policy | new | PAR-INT-11 | in-process / gate | Decision structure: deny overrides, default false, missing and unknown identity. |
| AUTH-010 | P0 | Missing user identity | new | PAR-INT-11 | in-process / gate | Decision structure: deny overrides, default false, missing and unknown identity. |
| AUTH-011 | P0 | Unknown user identity | new | PAR-ENG-05, PAR-INT-11 | in-process / gate | Decision structure: deny overrides, default false, missing and unknown identity. PAR-ENG-05 forbid-authn profile is a partial check. |
| AUTH-012 | P0 | Tenant isolation | new | PAR-INT-12 | in-process / gate | Tenant check on single requests and tenant-scoped row selection by full evaluation over data. |
| AUTH-013 | P0 | API route authorization | planned | PAR-ENG-05 | in-process / gate | Upstream v1/test/authz workload: forbid-path and forbid-method profiles must return false, allow profiles true. |
| AUTH-014 | P0 | HTTP method authorization | planned | PAR-ENG-05 | in-process / gate | Upstream v1/test/authz workload: forbid-path and forbid-method profiles must return false, allow profiles true. |
| AUTH-015 | P0 | Resource-level authorization | new | PAR-INT-13 | in-process / gate | Per-resource ACL and response field redaction. |
| AUTH-016 | P0 | Field-level authorization | new | PAR-INT-13 | in-process / gate | Per-resource ACL and response field redaction. |
| AUTH-017 | P0 | Time-based authorization | new | PAR-BI-07, PAR-INT-14 | in-process / gate | Needs time builtins (PG-08) with EvalOptions.Now; PAR-BI-07 proves the builtins, not the authorization contract. |
| AUTH-018 | P0 | Location-based authorization | new | PAR-INT-15 | in-process / gate | Context attributes (country, device posture, SPIFFE id) supplied in input. |
| AUTH-019 | P0 | IP/CIDR-based authorization | new | PAR-BI-10, PAR-INT-16 | in-process / gate | Needs net.cidr_contains (PG-11); PAR-BI-10 proves the builtin only. |
| AUTH-020 | P0 | Device compliance authorization | new | PAR-INT-15 | in-process / gate | Context attributes (country, device posture, SPIFFE id) supplied in input. |
| AUTH-021 | P0 | JWT claims authorization | new | PAR-BI-09, PAR-INT-17 | in-process / gate | Needs io.jwt.decode_verify (PG-10); PAR-BI-09 proves the builtin only. |
| AUTH-022 | P0 | Service-to-service authorization | new | PAR-INT-15 | in-process / gate | Context attributes (country, device posture, SPIFFE id) supplied in input. |
| AUTH-023 | P0 | Temporary access permissions | new | PAR-BI-07, PAR-INT-14 | in-process / gate | Needs time builtins (PG-08) with EvalOptions.Now; PAR-BI-07 proves the builtins, not the authorization contract. |
| AUTH-024 | P0 | Access expiration | new | PAR-BI-07, PAR-INT-14 | in-process / gate | Needs time builtins (PG-08) with EvalOptions.Now; PAR-BI-07 proves the builtins, not the authorization contract. |
| AUTH-025 | P0 | User permission revocation | new | PAR-INT-18 | in-process / gate | Revocation = rebuild the engine with new data; old prepared queries keep their snapshot. |
| AUTH-026 | P0 | Data filtering for authorized rows | planned | PAR-CMP-01, PAR-CMP-02 | container / ci-only | Scope-gated (partial evaluation and data filters, D6). Full-evaluation row selection is in PAR-INT-12. |
| AUTH-027 | P0 | Prevent cross-tenant data access | new | PAR-INT-12 | in-process / gate | Tenant check on single requests and tenant-scoped row selection by full evaluation over data. |
| AUTH-028 | P0 | External entitlement lookup | new | PAR-BI-11, PAR-INT-19 | in-process / gate | Needs http.send (PG-12) with a stub HttpMessageHandler; PAR-BI-11 proves request building only. |
| AUTH-029 | P0 | API gateway integration | new-gated | PAR-SRV-01, PAR-INT-20 | process / ci-only | A gateway calls the OPA REST API (D6). PAR-SRV-01 covers the API, not enforcement by the gateway. |
| AUTH-030 | P0 | Envoy external authorization integration | na | – |  | Envoy ext_authz is served by opa-envoy-plugin, a separate Go product (gRPC server plugin, D6). .NET equivalent: an embedder hosts the facade behind its own ext_authz service; the policy contract is PAR-INT-09/015. |
| AUTH-031 | P0 | Service mesh integration | na | – |  | Service-mesh integration (Istio/Envoy) depends on opa-envoy-plugin, a separate Go product. No OpaNet component; policy contract covered by PAR-INT-15 (service-to-service). |
| AUTH-032 | P0 | Terraform configuration validation | new | PAR-INT-21 | local-fs / gate | Configuration-as-code checks through opanet eval and the facade. AUTH-033 partially proven by E2E-P5-07 (exit codes). |
| AUTH-033 | P0 | CI/CD deployment policy validation | new | E2E-P5-07, PAR-INT-21 | local-fs / gate | Configuration-as-code checks through opanet eval and the facade. AUTH-033 partially proven by E2E-P5-07 (exit codes). |
| AUTH-034 | P0 | Cloud resource compliance validation | new | PAR-INT-21 | local-fs / gate | Configuration-as-code checks through opanet eval and the facade. AUTH-033 partially proven by E2E-P5-07 (exit codes). |
| AUTH-035 | P0 | Authorization decision audit trail | planned | PAR-OBS-06, PAR-OBS-07 | process / ci-only | Scope-gated (decision logs, D6). |

### TS-29 Extensibility and plugins

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| PLG-001 | P0 | Register custom plugin | new-gated | PAR-EXT-03 | in-process / gate | Plugin manager lifecycle (D6, PG-28). Go plugin registration itself is N/A; this is the .NET plugin-factory equivalent. |
| PLG-002 | P0 | Validate plugin configuration | new-gated | PAR-EXT-04 | in-process / gate | Plugin config validation and failure handling (D6, PG-28). In-scope builtin failure handling is in PAR-EXT-08. |
| PLG-003 | P0 | Initialize plugin | new-gated | PAR-EXT-03 | in-process / gate | Plugin manager lifecycle (D6, PG-28). Go plugin registration itself is N/A; this is the .NET plugin-factory equivalent. |
| PLG-004 | P0 | Start plugin | new-gated | PAR-EXT-03 | in-process / gate | Plugin manager lifecycle (D6, PG-28). Go plugin registration itself is N/A; this is the .NET plugin-factory equivalent. |
| PLG-005 | P0 | Stop plugin | new-gated | PAR-EXT-03 | in-process / gate | Plugin manager lifecycle (D6, PG-28). Go plugin registration itself is N/A; this is the .NET plugin-factory equivalent. |
| PLG-006 | P0 | Reconfigure plugin | planned | PAR-CP-06 | loopback-http / ci-only | Scope-gated. Discovery-driven reconfiguration applies without restart. |
| PLG-007 | P0 | Handle plugin initialization failure | new-gated | PAR-EXT-04 | in-process / gate | Plugin config validation and failure handling (D6, PG-28). In-scope builtin failure handling is in PAR-EXT-08. |
| PLG-008 | P0 | Handle plugin runtime failure | new-gated | PAR-EXT-04 | in-process / gate | Plugin config validation and failure handling (D6, PG-28). In-scope builtin failure handling is in PAR-EXT-08. |
| PLG-009 | P1 | Report plugin state | planned | PAR-OBS-10, PAR-SRV-06 | loopback-http / ci-only | Scope-gated. Plugin states in status reports and /health?plugins. |
| PLG-010 | P1 | Plugin lifecycle dependency ordering | new-gated | PAR-EXT-03 | in-process / gate | Plugin manager lifecycle (D6, PG-28). Go plugin registration itself is N/A; this is the .NET plugin-factory equivalent. |
| PLG-011 | P1 | Custom decision logging | new-gated | PAR-EXT-05 | in-process / gate | Custom decision logger and status listener (D6, PG-28). PAR-OBS-06/08/10 cover built-in sinks only. |
| PLG-012 | P1 | Custom status reporting | new-gated | PAR-EXT-05 | in-process / gate | Custom decision logger and status listener (D6, PG-28). PAR-OBS-06/08/10 cover built-in sinks only. |
| PLG-013 | P0 | Custom authentication plugin | new-gated | PAR-EXT-06 | loopback-http / gate | Custom REST client authentication plugin (REST-custom, D6, PG-29). PAR-CP-07 covers built-in credential types only. |
| PLG-014 | P1 | Custom storage provider | new-gated | PAR-EXT-07 | in-process / gate | Custom store (STO-custom, D6, PG-31). PAR-STO-01 covers the disk store only. In-scope data extension point today is IBundleSource. |
| PLG-015 | P1 | Custom built-in function | new | PAR-LANG-06, PAR-EXT-08 | in-process / gate | Today a new builtin needs a custom capabilities file plus ConfigureBuiltins; PAR-LANG-06 covers the PG-17 declaration API only. |
| PLG-016 | P0 | Custom built-in concurrency | new | E2E-P4-05, PAR-EXT-09 | in-process / gate | E2E-P4-05 shares a PreparedQuery across threads without a custom builtin. |
| PLG-017 | P0 | Custom built-in cancellation | existing | E2E-P4-11 | in-process / gate | E2E-P4-11 uses a test-only builtin waiting on BuiltinContext.CancellationToken and asserts eval_cancel_error. |
| PLG-018 | P1 | Plugin resource cleanup | new-gated | PAR-EXT-03 | in-process / gate | Plugin manager lifecycle (D6, PG-28). Go plugin registration itself is N/A; this is the .NET plugin-factory equivalent. |

### TS-30 Fuzz and regression testing

| Catalog id | Priority | Scenario | Coverage | OpaNet scenario(s) | Tier / gating | Note |
| --- | --- | --- | --- | --- | --- | --- |
| FUZ-001 | P1 | Fuzz Rego parser | new | E2E-P2-02, E2E-P2-08, PAR-FUZZ-01 | in-process / gate | E2E-P2-02 and E2E-P2-08 use fixed broken inputs; no seeded mutation run exists. |
| FUZ-002 | P1 | Fuzz policy compiler | new | PAR-FUZZ-02 | in-process / gate | No generated-module compile run exists. |
| FUZ-003 | P1 | Fuzz policy evaluator | new | E2E-P4-11, E2E-P4-12, PAR-FUZZ-03 | in-process / gate | Deadline and trace cap are asserted for fixed policies only. |
| FUZ-004 | P1 | Fuzz JSON input | new | E2E-P1-13, PAR-FUZZ-04 | in-process / gate | Number and string exactness are asserted for 4 fixed values only. |
| FUZ-005 | P1 | Fuzz YAML input | new | E2E-P5-04, PAR-FUZZ-04 | in-process / gate | One valid data.yaml is asserted; malformed YAML and alias bombs are not. |
| FUZ-006 | P1 | Fuzz REST API request bodies | new | E2E-P7-05, E2E-P7-09, E2E-P7-12, PAR-SEC-10 | designer-host / gate | Mapped to the designer host's HTTP API (/api/v1/eval, workspace files), the only REST surface OpaNet ships; the OPA REST server variant is scope-gated with PG-25 and belongs in PAR-SRV when PD-3 lifts it. |
| FUZ-007 | P1 | Fuzz bundle archive parsing | new | E2E-P5-02, E2E-P5-03, PAR-FUZZ-05 | in-process / gate | Only well-formed archives and one roots violation are asserted. |
| FUZ-008 | P1 | Fuzz bundle manifest parsing | new | E2E-P5-01, PAR-FUZZ-05 | in-process / gate | Only valid manifests are asserted. |
| FUZ-009 | P1 | Fuzz regular expression functions | new | PAR-BI-04, PAR-FUZZ-06 | in-process / gate | regex.* are not implemented yet (PG-06); PAR-BI-04 checks the corpus, two RE2 constructs and one catastrophic pattern. |
| FUZ-010 | P1 | Fuzz JWT parsing | new | PAR-BI-09, PAR-FUZZ-07 | in-process / gate | io.jwt.* are not implemented yet (PG-10); PAR-BI-09 checks corpus tokens and round trips, not mutated tokens. |
| FUZ-011 | P1 | Fuzz cryptographic functions | new | PAR-BI-08, PAR-FUZZ-07 | in-process / gate | crypto.* are not implemented yet (PG-09); PAR-BI-08 checks corpus inputs only. |
| FUZ-012 | P1 | Fuzz JSON Patch operations | new | PAR-BI-03, PAR-FUZZ-08 | in-process / gate | json.patch is not implemented yet (PG-05); PAR-BI-03 runs corpus jsonpatch (3 files) only. |
| FUZ-013 | P1 | Fuzz schema validation | new | E2E-P3-12, PAR-BI-13, PAR-FUZZ-09 | in-process / gate | The schema type checker exists today (SchemaSet, $ref) and is asserted for fixed schemas; json.match_schema/verify_schema arrive with PG-13. |
| FUZ-014 | P1 | Fuzz Wasm module input | new-gated | PAR-CMP-13 | in-process / gate | Wasm is excluded (D6, PD-4); no PAR scenario feeds malformed policy.wasm. |
| FUZ-015 | P1 | Fuzz storage paths | new | E2E-P1-14, E2E-P5-03, PAR-FUZZ-10 | in-process / gate | Mapped to the in-memory store and data mount paths (AddData, bundle directories); the disk store is excluded (D6, PG-31). |
| FUZ-016 | P1 | Fuzz configuration parsing | new | E2E-P1-05, PAR-CP-09, PAR-FUZZ-11 | in-process / gate | Mapped to the configuration OpaNet parses today: capabilities JSON and Designer:* host options; OPA config files are scope-gated (PG-29, PAR-CP-09). |
| FUZ-017 | P1 | Replay historical crash inputs | new | E2E-P6-27, PAR-FUZZ-12 | in-process / gate | E2E-P6-27 prints failing block-edit seeds for a committed list; no replay of saved crash inputs exists for parser, compiler, evaluator, readers or builtins. |
| FUZ-018 | P1 | Regression test previously fixed defects | existing | E2E-P4-16, E2E-P9-03, E2E-P1-06, E2E-P4-18, PAR-ENG-06 | in-process / gate | Upstream's fixed-defect cases (fix1863, partialsetdoc test-issue-3369/3376/3819, withkeyword issue-5299, objectremoveidempotent) run in the corpus gate; known OpaNet defects are tracked in exclusions.json with owner (E2E-P9-03) and closed by PAR-ENG-06; stale goldens are caught by E2E-P1-06. |
| FUZ-019 | P1 | Differential testing across OPA versions | new | E2E-P4-18, E2E-P1-07, E2E-P1-06, PAR-TRC-01, PAR-LANG-07, PAR-FUZZ-13 | golden / off-gate | OpaNet is differential-tested against opa 1.23.0 on 5 hand-written policies only; no generated-program differential exists, and the PD-1 re-sync has no step that diffs behavior between the old and new upstream versions. |
| FUZ-020 | P1 | Differential testing between native and Wasm execution | planned | PAR-CMP-05 | process / ci-only | Wasm is excluded (D6, PD-4); scope-gated PAR-CMP-05 requires Wasm results to equal the corpus expectations the native engine meets. |
