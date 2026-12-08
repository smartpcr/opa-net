# Upstream-derived E2E scenarios

This page lists every end-to-end and CLI-level test suite in upstream
[Open Policy Agent v1.23.0](https://github.com/open-policy-agent/opa/tree/v1.23.0) and maps each one to the OpaNet
scenario that proves the same behavior. Where no OpaNet scenario exists yet, it defines one. It is the proof side
(part C) of [feature-parity.md](feature-parity.md); the deliverables (`PG-*`) and outcomes (`PO-*`) referenced here are
defined there.

| | |
| --- | --- |
| Upstream pin | Tag `v1.23.0`, commit `7c0ba9de299900febb624e46c8255fdf97847b12` |
| Document status | **Design.** Every `PAR-*` scenario below is *authored*, not implemented or run. `E2E-P*` scenarios are the existing story scenarios in [e2e-scenarios.md](../stories/harness-PORT-OPA-TO-.NET/e2e-scenarios.md); their last recorded result is the 2026-12-05 close-out (historical evidence). |
| Coverage decision | **Not every scenario will be built.** [Section 3](#3-coverage-vote) is the ballot: recommended 129 Cover, 44 Defer, 11 Merge, 150 Out (130 by area decision D6, 20 by NG-8). Only scenarios voted *Cover* are acceptance criteria. |
| Audience | Test authors implementing a `PG-*` deliverable, reviewers checking that a parity claim has proof, and CI owners who will run the new jobs |

**Contents:** [0. How to read](#0-how-to-read-this-page) ·
[1. Coverage matrix](#1-coverage-matrix-every-upstream-suite-mapped) ·
[2. Scenarios](#2-scenarios) ·
[3. Coverage vote](#3-coverage-vote) ·
[Appendix A: corpus by category](#appendix-a-conformance-corpus-coverage-by-category)

---

## 0. How to read this page

### 0.1 Why upstream tests are the reference

Upstream proves OPA's behavior with several kinds of test, and each kind needs a different OpaNet counterpart:

| Upstream test kind | What it proves | OpaNet counterpart |
| --- | --- | --- |
| **Conformance corpus** (`v1/test/cases`, 1,208 YAML files) | Evaluation results and error codes for Rego programs | The same files, vendored and run by `tests/OpaNet.Conformance` |
| **Server e2e** (`v1/test/e2e`, 15 suites) | An in-process `opa run --server` over real HTTP | `PAR-SRV`, `PAR-NET`, `PAR-OBS`, `PAR-CP` scenarios (scope-gated) |
| **Real-binary e2e** (root `e2e/` module, `v1/test/cli/script`) | The shipped `opa` binary, driven by shell scripts | `@process` scenarios against the packed `opanet` tool |
| **CLI command tests** (`cmd/*_test.go`) | Flags, output bytes and exit codes of each command | `PAR-CLI` scenarios, checked against goldens from real `opa` 1.23.0 |
| **Integration suites** (`v1/server`, `v1/sdk`, `v1/plugins/*`, `v1/download`, `v1/storage/disk`) | Server, SDK and agent components | Scope-gated scenarios |

Upstream unit tests (`v1/ast/*_test.go`, `v1/topdown/*_test.go` and so on) are not listed one by one. Each `PG-*`
deliverable ports the unit tests for the code it ports; their behavior is also covered by the corpus and differential
goldens through the scenarios here.

### 0.2 Environment tiers

No scenario on this page needs a lab, a cloud subscription or a shared environment. The most "real" tier is
`@process`: the packaged OpaNet binary started as its own OS process and driven over its real CLI or socket, the same
way upstream's root `e2e/` module drives the real `opa` binary.

| Tag | Where it runs | What is real | How the target is found | Cleanup |
| --- | --- | --- | --- | --- |
| `@in-process` | The gate (`dotnet test OpaNet.sln`) | OpaNet libraries; clock, random, DNS and HTTP are injected fakes (C-43) | n/a | Nothing to clean |
| `@golden` | The gate | Compares OpaNet output with committed output of real `opa` 1.23.0 | Goldens under `testdata/opa-1.23.0/goldens/` | Nothing to clean |
| `@local-fs` | The gate | Real file system under `TempDirFixture` | `TempDirFixture.Path` (or `OPANET_E2E_FS_ROOT`) | Fixture deletes its directory; a failed delete fails the test and the path is printed |
| `@loopback-http` | The gate | Real Kestrel server and real `HttpClient` on `127.0.0.1:0` (`LoopbackHttpFixture`, already allow-listed by E2E-P9-02) | Port read from the bound endpoint | Fixture disposes the server |
| `@process` | CI-only job `parity-process` on `ubuntu-latest` and `windows-latest` | The packed `opanet` tool installed offline from `./packages` (E2E-P9-10 procedure), or the published `OpaNet.Server` (scope-gated) started with `--addr 127.0.0.1:0` | Tool path from `--tool-path`; server address parsed from its "listening on" log line | Kill the process tree; delete the temp directory; on failure keep the directory and the process logs as CI artifacts |
| `@container` | CI-only job `parity-containers` on `ubuntu-latest` (has docker) | Third-party services the scenario talks to: OCI registry, OTLP collector, PostgreSQL, MySQL, SQL Server, Solr | Testcontainers for .NET; images pinned by digest; mapped ports read at run time | `docker rm -f` of every labelled container and `docker volume prune --filter label=opanet-parity` in a `finally` step |

Gating tags follow the story convention: `@gate` (blocks merge), `@ci-only` (runs in a named CI job, never blocks the
gate), `@off-gate` (manual). One new tag:

| Tag | Meaning |
| --- | --- |
| `@scope-gated` | The behavior is excluded by D6. The scenario defines the target so the scope decision ([feature-parity.md PD-3](feature-parity.md#41-design-decisions)) can be made with its cost visible. It is not implemented, linted or run until the area is lifted. |

**Credentials and secrets.** Scenarios never use real credentials. TLS certificates, JWT and bundle-signing keys are
generated at test time with `System.Security.Cryptography` into the test's temp directory. Public test vectors that
upstream commits in its corpus are used as-is. Cloud credential flows (AWS, GCP, Azure) run against loopback fakes of
the metadata and token endpoints.

**Goldens.** CLI scenarios marked `@golden` need new golden kinds (for example `test`, `inspect`, `deps`,
`capabilities`, pretty traces). They are produced off-gate by extending `scripts/regen-goldens.ps1 -Kind cli`
and `testdata/opa-1.23.0/cli/commands.json`, with `opa` exactly 1.23.0, and reviewed like code (architecture.md 9.3).

**Timeouts.** `@in-process` and `@golden`: the default MSTest timeout. `@loopback-http` and `@process`: 60 s per scenario,
with every wait being a poll on an observable condition (health endpoint, log line, file), never a fixed sleep.
`@container`: 5 minutes including image pull.

**Reports.** Each CI job uploads TRX results, the conformance report (`conformance-report.json`, PG-02), process logs and,
for `@container`, container logs.

### 0.3 Scenario shape and status

```
#### PAR-<TRACK>-<nn> <title>  `@<outcome> @<tier> @<gating>`
Upstream: <upstream path(s)> · Deliverable: <PG-id> · Status: <status>
- Given <target, starting state, fixture, inputs, identities>
- When <ordered actions and where each runs>
- Then <observable pass/fail assertions, including failure and cleanup behavior>
- Cleanup <how the baseline is restored, and what is kept if it is not>
- Relies on <unit or local assertions, when the scenario depends on them>
```

| Status | Meaning |
| --- | --- |
| Authored | Written on this page; no test code yet. |
| Implemented | Test code merged; has not yet passed in its required environment. |
| Passed (local) | Passed on a developer machine; not acceptance. |
| Accepted | Passed in its required environment (gate or named CI job) for a recorded commit. Only this status closes a row in feature-parity.md. |
| Scope-gated | Authored only; waits for PD-3. |
| Deferred | The [coverage vote](#3-coverage-vote) decided not to build it now; re-balloted at the next triage. |
| Out | The coverage vote ruled it out under a recorded decision (D6, PD-4, NG-8); changes only if that decision changes. |

Every `PAR-*` scenario starts as **Authored** or **Scope-gated**. A scenario that is missing, skipped, blocked or
failing is open, never a pass.

### 0.4 Tracks

| Track | Covers | Outcome |
| --- | --- | --- |
| `PAR-TRC` | The parity map itself | PO-9 |
| `PAR-ENG` | Conformance corpus and other engine-level upstream suites | PO-1 |
| `PAR-BI` | Builtin groups | PO-2 |
| `PAR-LANG` | Language and compiler features that are partial today | PO-3, PO-6 |
| `PAR-EMB` | Embedding API | PO-6, PO-7 |
| `PAR-CLI` | `opanet` commands and flags | PO-4 |
| `PAR-BND` | Bundle signing, verification, delta, build | PO-5 |
| `PAR-SRV` | Server REST API *(scope-gated)* | PO-7 |
| `PAR-NET` | Server transport and security *(scope-gated)* | PO-7 |
| `PAR-OBS` | Metrics, tracing, decision logs, status *(scope-gated)* | PO-7 |
| `PAR-CP` | Control plane: bundle download, discovery, credentials, config *(scope-gated)* | PO-7 |
| `PAR-CMP` | Partial-eval Compile API, data filters, IR, Wasm *(scope-gated)* | PO-7, PO-8 |
| `PAR-STO` | Disk store *(scope-gated)* | PO-7 |
| `PAR-TST`, `PAR-SEC`, `PAR-REL`, `PAR-CON`, `PAR-PERF`, `PAR-COMPAT`, `PAR-FUZZ`, `PAR-DES`, `PAR-INT`, `PAR-DEP`, `PAR-EXT` | Tracks added from the OPA test catalog; scenarios in [catalog-scenarios.md](../test-scenarios/catalog-scenarios.md). Existing tracks also continue there (for example `PAR-BI-17` onward). | PO-1 to PO-10 |

---

## 1. Coverage matrix: every upstream suite mapped

"In scope" uses the buckets of [feature-parity.md §1.2](feature-parity.md#12-vocabulary): **In scope**, **Deferred**
(tech-spec §4.1), **Excluded** (D6, scope-gated) or **N/A**. Every row has at least one scenario, or an N/A reason.

### 1.1 `v1/test/e2e` (in-process server suites)

| Upstream suite | Behavior it proves | Bucket | OpaNet scenario(s) |
| --- | --- | --- | --- |
| `v1/test/e2e/authz` | REST authz decisions over `/v1/data` (6 benchmarks, in-memory and disk store) | Excluded | PAR-SRV-12; engine-level twin PAR-ENG-05 (in scope) |
| `v1/test/e2e/certrefresh` | TLS certificate hot reload; an invalid replacement keeps the old certificate | Excluded | PAR-NET-01 |
| `v1/test/e2e/concurrency` | Parallel `/v1/data` and `/v1/compile` with no errors, in-memory then disk store | Excluded | PAR-SRV-10, PAR-STO-01, PAR-CMP-01; engine-level twin E2E-P4-05 |
| `v1/test/e2e/diagnostics` | Diagnostic listener serves `/health`; every API route returns 404 for all 9 methods | Excluded | PAR-NET-05 |
| `v1/test/e2e/distributedtracing` | Server spans, `http.send` client spans, trace ids in decision logs, spans on 401, control-plane spans | Excluded | PAR-OBS-04, PAR-OBS-05, PAR-OBS-11 |
| `v1/test/e2e/h2c` | HTTP/2 cleartext on TCP, diagnostic and unix listeners; h2c refused when disabled | Excluded | PAR-NET-06, PAR-NET-07 |
| `v1/test/e2e/http` | `http.send` `force_cache` serves the second call from the inter-query cache despite `no-store` headers | Deferred (engine) | **PAR-BI-12** |
| `v1/test/e2e/logs/console` | Console decision-log entry fields, logged even at level `error` | Excluded | PAR-OBS-06 |
| `v1/test/e2e/logs/remote` | Remote decision-log upload with mask policies (benchmarks) | Excluded | PAR-OBS-07 |
| `v1/test/e2e/metrics` | Prometheus `/metrics`; `?metrics&instrument` timers; compile timers only on a cold query | Excluded | PAR-OBS-01, PAR-OBS-02 |
| `v1/test/e2e/metricsexport` | OTLP metrics export over gRPC and HTTP | Excluded | PAR-OBS-03 |
| `v1/test/e2e/oci` | Bundle download from an OCI registry; ETag 304 on the next poll | Excluded | PAR-CP-03 |
| `v1/test/e2e/print` | `print()` output reaches the server log for file, pushed and bundle policies | In scope (engine) + Excluded (server) | **PAR-LANG-01** (engine and CLI), PAR-SRV-09 (server log) |
| `v1/test/e2e/shutdown` | Server keeps answering `/health` during `--shutdown-wait-period` | Excluded | PAR-NET-08 |
| `v1/test/e2e/tls` | Cipher suites, minimum TLS version, mTLS identity with `system.authz` | Excluded | PAR-NET-02, PAR-NET-03 |
| `v1/test/e2e/wasm/authz` | REST authz through a Wasm-compiled bundle (benchmarks) | Excluded (recommend permanent) | PAR-CMP-05 |

### 1.2 Real-binary suites (root `e2e/`, `v1/test/cli/script`, Wasm SDK)

| Upstream suite | Behavior it proves | Bucket | OpaNet scenario(s) |
| --- | --- | --- | --- |
| `e2e/cli/bundle_log.txtar` | Built bundle served over HTTP, downloaded, healthy, decisions correct, one activation log line | Excluded | PAR-CP-01 |
| `e2e/cli/file_logger.txtar` | `file_logger` plugin writes one decision-log line per decision | Excluded | PAR-OBS-08 |
| `e2e/cli/logical_keywords_bundle.txtar` | Bundle with `and`/`or`/`not` keywords downloaded and evaluated correctly | In scope (bundle eval) + Excluded (download) | **PAR-CLI-17** (bundle on disk), PAR-CP-08 |
| `e2e/cli/metadata.txtar` | Request metadata reaches the decision log, not the response | Excluded | PAR-SRV-13 |
| `e2e/cli/print_log.txtar` | `print` output in the JSON server log with `file:row` | Excluded | PAR-SRV-09 |
| `e2e/cli/rule_labels_disk.txtar`, `rule_labels_file_logger.txtar`, `rule_metadata_dl.txtar` | Rule `labels` annotations appear as `rule_labels` in decision logs | In scope (annotation) + Excluded (logs) | **PAR-LANG-04**, PAR-OBS-09 |
| `e2e/cli/main_test.go` | testscript runner with `retry`, `http_server`, `jq` helpers | N/A | Harness, not behavior. OpaNet's equivalent is the `@process` fixture (§0.2). |
| `e2e/api/compile/e2e_test.go` | Compile API SQL filters run on real PostgreSQL, MySQL, SQL Server; UCAST via Prisma; compile metrics | Excluded | PAR-CMP-02 |
| `e2e/api/compile/logs_test.go` | Compile API result in decision logs | Excluded | PAR-CMP-01 |
| `e2e/api/compile/solr_test.go` | Lucene filters on a real Solr core | Excluded | PAR-CMP-03 |
| `e2e/proto/manifest_test.go` | `manifest.proto` matches the Go manifest type; lossless round trip | N/A | OpaNet reads and writes the JSON `.manifest` only; the protobuf form is a control-plane wire format. Revisit with PG-29. |
| `e2e/proto/plan_test.go` | Plan (IR) protobuf round trip for every corpus case | Excluded | PAR-CMP-04 |
| `v1/test/cli/script/smoke.txtar` | `opa version` fields; `opa eval 'time.now_ns()'` works | Deferred | **PAR-CLI-14**, **PAR-CLI-17** |
| `v1/test/cli/script/bundle_files.txtar` | `opa build` tarball contains `/data.json`, nested `.rego`, `/.manifest` | In scope | **PAR-CLI-17**; existing E2E-P5-12 |
| `v1/test/cli/script/eval_bundle_input.txtar` | `eval --bundle` with `--input` or stdin, for unoptimised and `-O 1/2` builds | Deferred + Excluded (`-O`) | **PAR-CLI-17**, PAR-CLI-23 |
| `v1/test/cli/script/exec.txtar` | `opa exec` from files and stdin, `--fail-non-empty`, with a tarball | Deferred | **PAR-CLI-18** |
| `v1/test/cli/script/inspect_data.txtar` | `inspect` namespace table maps namespaces to files | Deferred | **PAR-CLI-16** |
| `v1/test/cli/script/load_absolute_path.txtar` | Absolute `--data`/`--bundle` paths, `prefix:` paths, `c:` not taken as a drive | Deferred | **PAR-CLI-17** |
| `internal/wasm/sdk/test/e2e` | Corpus through the Wasm SDK | Excluded (recommend permanent) | PAR-CMP-05 |

### 1.3 Other `v1/test` suites

| Upstream suite | Behavior it proves | Bucket | OpaNet scenario(s) |
| --- | --- | --- | --- |
| `v1/test/cases/testdata/v1` (148 categories, 1,208 files, 2,538 cases) | Evaluation and compile results | In scope | **PAR-ENG-01**, PAR-ENG-02, PAR-ENG-06; per category in [Appendix A](#appendix-a-conformance-corpus-coverage-by-category); existing E2E-P1-08, E2E-P4-16, E2E-P4-17 |
| `v1/test/cases/testdata/v0` (150 categories, 1,166 files) | The same in Rego v0 syntax | N/A | v0 is excluded by C-2; E2E-P4-04 proves v0 is rejected |
| `v1/test/compilecases` (7 YAML files) | Compile error texts for `rego.v2` imports, safety and print | In scope | **PAR-ENG-03** |
| `v1/test/scheduler` | Exact 20-digit decimal result | In scope | **PAR-ENG-04** |
| `v1/test/authz` | REST-authz workload evaluated in-process | In scope | **PAR-ENG-05** |
| `v1/test/wasm` (19 YAML assets) | Rego → Wasm compliance in Node | Excluded (recommend permanent) | PAR-CMP-05; the same language topics are covered for the OpaNet evaluator by PAR-ENG-01 |

### 1.4 `cmd/*_test.go` (CLI command tests)

The `*_jsonv2_test.go` copies are a Go encoding experiment and map to the same rows (N/A as separate items).

| Upstream test area | Behavior it proves | Bucket | OpaNet scenario(s) |
| --- | --- | --- | --- |
| eval: basics, exit codes, JSON output bytes | `--fail`, `--fail-defined`, errors, byte-exact JSON | In scope | E2E-P5-06, E2E-P5-07, **PAR-CLI-02** |
| eval: `--profile`, `--coverage`, `--instrument` | Profiler, coverage and `--coverage-runs` | Deferred | **PAR-CLI-04**, **PAR-CLI-10** |
| eval: `--partial`, `--unknowns` | Partial evaluation output | Excluded | PAR-CLI-22 |
| eval: `--optimize` with bundles | `-O` levels, entrypoints | Excluded | PAR-CLI-23 |
| eval: `--schema` | Schema files and dirs, remote `$ref`, entrypoint annotations | Deferred | **PAR-CLI-01**; existing E2E-P3-11, E2E-P3-12 |
| eval: bundle and data loading | `--ignore`, duplicate file names, store values | Deferred | **PAR-CLI-01**; existing E2E-P5-05 |
| eval: strict, builtin errors, capabilities | `--strict`, `--strict-builtin-errors`, `--show-builtin-errors`, `--capabilities` | Deferred | **PAR-CLI-05** |
| eval: explain and trace | `--explain full/notes/fails/debug`, `--var-values` | Deferred | **PAR-CLI-03** |
| eval: syntax and keywords | if/else forms, logical-keyword imports, template strings, `--import`, `--format discard` | In scope + Deferred | PAR-ENG-01, **PAR-CLI-01**, **PAR-CLI-02** |
| eval, build, check, fmt, parse, test, bench, deps, inspect, exec: rego-version matrix | Default version, compatibility flags, v1 capability, bundle `rego_version` | In scope (v1/v2) + N/A (v0) | **PAR-CLI-21**; existing E2E-P5-01, E2E-P5-08 |
| `cmd/eval_wasmtarget_test.go` | `eval -t wasm` | Excluded | PAR-CMP-05 |
| build: basics | Bundle produced, errors write nothing, `--ignore`, symlinks, sources above `.manifest`, merging bundles | Deferred | **PAR-BND-05**, **PAR-BND-06**; existing E2E-P5-12 |
| build: `--capabilities` | Rejects unsupported builtins and features | Deferred | **PAR-BND-07** |
| build: `-t plan`, `-t wasm` | Plan and Wasm builds | Excluded | PAR-CLI-23, PAR-CMP-04 |
| build: `--optimize` | `-O 2` | Excluded | PAR-CLI-23 |
| build: signing and verification config | Signing and verification flag errors | Deferred | **PAR-BND-02** |
| `cmd/verification_test.go` | `build -b --verification-key`; `run` verifies a signed bundle | Deferred + Excluded | **PAR-BND-02**, PAR-CP-05 |
| `cmd/sign_test.go` | `.signatures.json`, sign-then-verify, file naming, parameter validation | Deferred | **PAR-BND-01**, **PAR-BND-03** |
| `cmd/check_test.go` | Capabilities, ignore, bundle conflicts, `--strict` reports all, schema, JSON bytes | In scope + Deferred | E2E-P5-10, **PAR-CLI-08**, **PAR-LANG-02** |
| `cmd/fmt_test.go` | `-d`, `-l`, `-w`, `--fail`, stdin, keywords in refs, logical keywords | In scope + Deferred | E2E-P5-09, E2E-P5-11, **PAR-CLI-06** |
| `cmd/parse_test.go` | Exit codes, JSON with and without `--json-include`, locations | In scope + Deferred | E2E-P5-09, **PAR-CLI-07** |
| test: trace filtering and explain | `--explain`, `--var-values`, stack traces | Deferred | **PAR-CLI-09** |
| test: coverage and thresholds | `--threshold`, `--coverage-runs` | Deferred | **PAR-CLI-10** |
| test: `--watch` | Re-run on change, recover from a broken file | Deferred | **PAR-CLI-12** |
| test: loading, schemas, options | `--ignore`, schemas, exit codes, `--parallel`, `--fail-on-empty`, `--strict-builtin-errors`, JSON bytes | Deferred | **PAR-CLI-09** |
| `cmd/bench_test.go` | Bench run, `--count`, formats, `--benchmem`, inputs | Deferred | **PAR-CLI-11** |
| `cmd/bench_test.go` (`--e2e`, `--partial`) | Bench against a server; partial bench | Excluded | PAR-SRV-12, PAR-CLI-22 |
| `cmd/exec_test.go`, `cmd/internal/exec` | `--decision`, bundles, fail flags, stdin input | Deferred | **PAR-CLI-18** |
| `cmd/inspect_test.go`, `inspect_related_resources_test.go` | Manifest, namespaces, capabilities, annotations, labels, unknown refs | Deferred | **PAR-CLI-16** |
| `cmd/deps_test.go` | Dependencies output bytes | Deferred | **PAR-CLI-15** |
| `cmd/capabilities_test.go` | `--current`, `--version`, `--file`, JSON bytes | Deferred | **PAR-CLI-13** |
| `cmd/oracle_test.go` | find-definition at an offset | Deferred | **PAR-CLI-20** |
| `cmd/refactor_test.go` | Package move with `-p`, `-w` | Deferred | **PAR-CLI-20** |
| `cmd/run_test.go` | Server init, addresses, TLS ciphers, log formats, policy upload | Excluded | PAR-SRV-04, PAR-NET-02, PAR-NET-05, PAR-SRV-11 |
| `cmd/v2_compatible_test.go` | `--compatible` / `--v2-compatible` selection | Deferred | **PAR-CLI-21** |
| `cmd/version_test.go` | Version output, `--check` | Deferred | **PAR-CLI-14** |
| `cmd/internal/env/env_test.go` | `OPA_*` environment variables bind to flags | Deferred | **PAR-CLI-19** |

### 1.5 Integration suites

| Upstream suite | Behavior it proves | Bucket | OpaNet scenario(s) |
| --- | --- | --- | --- |
| `v1/server/server_test.go` (health) | `/health`, `?bundles`, `?plugins`, `system.health` | Excluded | PAR-SRV-06 |
| `v1/server/server_test.go` (data API) | v0/v1 data, writes, 405, YAML, `If-None-Match`, pretty, provenance, bundle scope, `POST /` | Excluded | PAR-SRV-01, PAR-SRV-02, PAR-SRV-03 |
| `v1/server/server_test.go` (explain, metrics) | `?explain`, `?metrics` | Excluded | PAR-SRV-07 |
| `v1/server/server_test.go` (compression) | gzip in and out, limits | Excluded | PAR-SRV-08 |
| `v1/server/server_test.go` (policies, query, compile) | Policies CRUD, query API, unsafe builtins, compile API | Excluded | PAR-SRV-04, PAR-SRV-05, PAR-CMP-01 |
| `v1/server/server_test.go` (decision logging, IDs, metadata, rule labels) | Decision IDs and log fields | Excluded | PAR-OBS-06, PAR-OBS-09, PAR-SRV-13 |
| `v1/server/server_test.go` (authn, authz) | `system.authz`, body reuse | Excluded | PAR-NET-03, PAR-NET-04 |
| `v1/server/server_test.go` (listeners, lifecycle, TLS, tracing, config) | Addresses, unix sockets, custom routes, cert reload, `/v1/config` | Excluded | PAR-NET-01, PAR-NET-05, PAR-NET-07, PAR-NET-08, PAR-SRV-11 |
| `v1/server/compile_handler*_test.go` | Data filters per target, masking, hints | Excluded | PAR-CMP-02, PAR-CMP-03 |
| `v1/server/{authorizer,identifier,handlers,types,failtracer}` | Server internals | Excluded | PAR-NET-03, PAR-NET-04, PAR-SRV-08 |
| `v1/runtime/*_test.go` | Watch reload, authz schema checks, hooks, store builder, logging | Excluded | PAR-SRV-14, PAR-CP-09, PAR-NET-04 |
| `v1/sdk/opa_test.go` | SDK decisions with plugins, logging, discovery, reconfigure | Excluded | PAR-EMB-02 |
| `v1/plugins/bundle` | Activation, persistence, delta, triggers, root overlap, superseded ETags | Excluded (download) + Deferred (delta format) | PAR-CP-01, PAR-CP-02, PAR-CP-04, PAR-CP-05, **PAR-BND-04** |
| `v1/plugins/discovery` | Discovery config, persistence, reconfigure | Excluded | PAR-CP-06 |
| `v1/plugins/logs` | Buffers, rate limits, masking, drop, immediate mode | Excluded | PAR-OBS-07 |
| `v1/plugins/status` | Status reports and Prometheus | Excluded | PAR-OBS-10 |
| `v1/plugins/rest` | Bearer, OAuth2, client TLS, AWS, Azure, GCP credentials | Excluded | PAR-CP-07 |
| `v1/plugins` manager, `logger/file`, `server/*` | Plugin lifecycle, file logger, server config | Excluded | PAR-CP-09, PAR-OBS-08 |
| `v1/download` | HTTP and OCI download, long polling, ETags | Excluded | PAR-CP-02, PAR-CP-03 |
| `v1/storage/disk` | Disk store partitions, truncate, transactions | Excluded | PAR-STO-01 |

### 1.6 Completeness

- 16 + 19 + 6 + 37 + 20 = **98 upstream rows** in §1.1 to §1.5. Every row names at least one scenario, except 3 rows
  that give an N/A reason instead: root `e2e/cli/main_test.go`, `e2e/proto/manifest_test.go` and the v0 corpus.
- Section 2 defines **112 scenarios**: 60 in scope or deferred (`PAR-TRC`, `PAR-ENG`, `PAR-BI`, `PAR-LANG-01` to
  `PAR-LANG-07`, `PAR-EMB-01`, `PAR-CLI-01` to `PAR-CLI-21`, `PAR-BND`) and 52 scope-gated.
- Every scenario named in the matrix is defined in [section 2](#2-scenarios), and every `PAR-*` scenario in section 2 is
  named by at least one matrix row or by a deliverable in [feature-parity.md §4.2](feature-parity.md#42-deliverables).
- PAR-TRC-01 turns these two statements into a gate test (PG-01), so the map cannot drift.

### 1.7 The imported OPA test catalog

A second, broader source of scenarios is the OPA test catalog imported into
[docs/test-scenarios/upstream/](../test-scenarios/upstream/README.md): 703 proposed acceptance scenarios in 30
categories (Rego language through fuzzing, including security, reliability, high availability, performance,
Kubernetes and application integration). Unlike the suites above it is not upstream's own test code.

- [coverage-map.md](../test-scenarios/coverage-map.md) maps every catalog id: 126 already proven by story scenarios,
  174 covered by scenarios on this page, 245 needing a new in-scope scenario, 146 needing a new scope-gated scenario,
  12 not applicable.
- [catalog-scenarios.md](../test-scenarios/catalog-scenarios.md) defines the **222 scenarios** added for it (144 in
  scope or deferred, 78 scope-gated). Their ids continue this page's track numbering, and new tracks are listed in
  §0.4.
- [docs/test-scenarios/opanet/](../test-scenarios/opanet/) holds one OpaNet feature file per catalog category, with
  every catalog id tagged by the scenario that proves it.

---

## 2. Scenarios

### 2.1 `PAR-TRC`: the parity map

#### PAR-TRC-01 Every upstream feature and suite is mapped  `@PO-9 @in-process @gate`
Upstream: this page and feature-parity.md · Deliverable: PG-01 · Status: Authored
- **Given** `testdata/opa-1.23.0/parity/upstream-features.json` and `upstream-tests.json`, the Markdown tables of both parity pages, and `docs/test-scenarios/` (catalog, coverage map, OpaNet feature files, catalog-scenarios.md)
- **When** `ParityMapTests` runs on the gate
- **Then** every upstream id has exactly one status from the legend, a deliverable or `–`, and at least one scenario id or an N/A reason
- **And** every `PAR-*` id referenced exists as a heading on this page or in catalog-scenarios.md, no id is defined twice or reused after retirement (PAR-EMB-09 is retired), and every `PAR-*` heading is referenced at least once
- **And** every scenario's status agrees with its Result in [section 3](#3-coverage-vote) (Cover → Authored or later; Defer → Deferred; Out → Out; Merge → retired), and every Merge target exists
- **And** every catalog id in `docs/test-scenarios/upstream/catalog` appears exactly once in the coverage map and once in the matching `opanet/*.feature`, with the same coverage status and scenario ids in both
- **And** a row with status Parity cites at least one scenario whose recorded status is Accepted, or an existing `E2E-P*` id
- **And** the JSON and the Markdown tables agree row by row; any difference fails with the id and both values
- **Cleanup** none

#### PAR-TRC-02 Existing story scenarios are traceable by id  `@PO-9 @in-process @gate`
Upstream: – · Deliverable: PG-03 · Status: Authored
- **Given** the 152 `E2E-P*` ids in the story's e2e-scenarios.md
- **When** `ParityMapTests` scans `tests/` and `web/designer` for each id
- **Then** each id referenced by either parity page appears literally in at least one test (Reqnroll tag or test comment)
- **And** the test lists every missing id in its failure message
- **Cleanup** none

### 2.2 `PAR-ENG`: engine and corpus

#### PAR-ENG-01 Every v1 conformance case passes  `@PO-1 @in-process @gate`
Upstream: `v1/test/cases/testdata/v1` (run upstream by `v1/topdown/exported_test.go`) · Deliverable: PG-04 to PG-14 · Status: Authored
- **Given** the vendored corpus (`cases.tar.gz`, SHA-256 checked by E2E-P1-04) and the full builtin profile
- **When** `ConformanceGateTests` runs every case through the facade
- **Then** `conformance.pass_count = 2538`, `fail_count = 0`, `excluded_count = 0`, `unsupported_count = 0`
- **And** `error_text_pass_count = error_text_case_count` (every case that asserts an error message gets OPA's message, C-9)
- **And** the per-category view in Appendix A shows every category as passing
- **Cleanup** none
- **Relies on** each `PAR-BI-*` group passing its own corpus directories first; E2E-P4-16 (zero unclassified failures) stays green throughout

#### PAR-ENG-02 The conformance report names every missing builtin per case  `@PO-1 @in-process @gate`
Upstream: – (measurement) · Deliverable: PG-02 · Status: Authored
- **Given** a case whose modules call two unregistered builtins, `glob.match` and `time.now_ns`, and the default profile
- **When** the conformance runner classifies it and writes `TestResults/conformance-report.json`
- **Then** the case's entry lists both builtins, sorted, and its outcome is `unsupported_builtin`
- **And** the per-builtin summary counts the case once under each builtin
- **And** the log line still reports the first missing builtin, so existing log parsing keeps working
- **Cleanup** the report is under `TestResults/` and is overwritten by the next run

#### PAR-ENG-03 Upstream compile-error cases give OPA's errors  `@PO-1 @in-process @gate`
Upstream: `v1/test/compilecases/testdata/v1/{imports,print,safety}` (5 files) · Deliverable: PG-01 (vendoring), PG-14 · Status: Authored
- **Given** the five v1 compile-case files vendored next to the corpus by `scripts/vendor-opa.ps1`
- **When** each case's modules are compiled with print statements enabled as the case requires
- **Then** each expected error's code, message and location (row and column) equals the case's expectation
- **And** an unsafe `:=` right-hand side is rejected as in OPA 1.19+ (CHG-1.19-assign-safety)
- **Cleanup** none

#### PAR-ENG-04 The scheduler policy keeps 20-digit decimal precision  `@PO-1 @in-process @gate`
Upstream: `v1/test/scheduler` (`TestScheduler`) · Deliverable: PG-01 (vendoring) · Status: Authored
- **Given** the vendored scheduler policy and `data_10nodes_30pods.json`
- **When** the facade evaluates the weights query
- **Then** it returns 10 weights, each exactly `5.0138888888888888886` (compared as a number string, not a double)
- **Cleanup** none

#### PAR-ENG-05 The REST-authz workload decides correctly in-process  `@PO-1 @in-process @gate`
Upstream: `v1/test/authz` (`TestAuthz` and the 6 workload profiles) · Deliverable: PG-01 · Status: Authored
- **Given** a C# port of upstream's workload generator producing the same policy, 1,000 tokens and 10/100/1,000 paths
- **When** each of the 6 profiles (forbid authn, forbid path, forbid method, allow 10/100/1,000 paths) is evaluated through a shared `PreparedQuery`
- **Then** forbid profiles return `false` and allow profiles return `true`
- **And** a BenchmarkDotNet benchmark for the same profiles exists in `tests/OpaNet.Benchmarks` with a smoke test (informational, NG-8)
- **Cleanup** none

#### PAR-ENG-06 The five engine follow-ups are fixed and exclusions are empty  `@PO-1 @in-process @gate`
Upstream: corpus cases in `refheads`, `comprehensions`, `baseandvirtualdocs` · Deliverable: PG-14 · Status: Authored
- **Given** the 5 cases listed in `exclusions.json` (4.6-FU-1 to 4.6-FU-5)
- **When** the conformance runner runs them without the exclusion
- **Then** each passes: rows appear in upstream rule order (FU-3); deep injection into another rule's object value raises `eval_conflict_error` (FU-4); the eager comprehension conflict is reported (FU-5); a virtual rule under a base-data path compiles (FU-1); enumerating `data` with erroring virtual documents gives upstream's error (FU-2)
- **And** `exclusions.json` is an empty array and `ExclusionsFileTests` still passes
- **Cleanup** none

### 2.3 `PAR-BI`: builtins

Every builtin group scenario has the same shape: the group's corpus directories pass (from Appendix A), the
differential goldens for the group match `opa eval`, and behavior that the corpus does not reach is checked
directly. The corpus directory lists come from Appendix A.

#### PAR-BI-01 The default profile is the full upstream profile  `@PO-2 @in-process @gate`
Upstream: `capabilities.json` · Deliverable: PG-04 to PG-13 · Status: Authored
- **Given** a `RegoEngineBuilder` with no capabilities set, and another with `WithCapabilities(Capabilities.Opa_1_23_0)`
- **When** both engines are built
- **Then** both builds succeed (today the explicit one throws listing the missing names, E2E-P4-03)
- **And** the supported profile contains all 196 non-deprecated builtins of `capabilities.json`
- **And** a v1 or v2 module calling a deprecated builtin (`any`, `re_match`, …) fails to compile with OPA's deprecated-builtin error
- **Cleanup** none

#### PAR-BI-02 Strings and encoding builtins  `@PO-2 @in-process @golden @gate`
Upstream: corpus `strings`, `replacen`, `trim*`, `base64*`, `hexbuiltins`, `urlbuiltins`, `jsonbuiltins`, `rendertemplate` · Deliverable: PG-04 · Status: Authored
- **Given** the full profile and differential policies for each new builtin under `testdata/opa-1.23.0/differential/`
- **When** the listed corpus directories and the differential set run
- **Then** every case passes and every differential output equals the `opa eval` golden byte for byte
- **And** `yaml.unmarshal("on: yes")` returns `{"on": "yes"}` (YAML 1.2 core schema, CHG-1.21-yaml12)
- **And** `json.marshal_with_options` reproduces Go's indentation and prefix behavior for nested objects
- **Cleanup** none

#### PAR-BI-03 Object, JSON, array, bits and number builtins  `@PO-2 @in-process @gate`
Upstream: corpus `json*`, `object*`, `array`, `bits*`, `numbersrangestep` · Deliverable: PG-05 · Status: Authored
- **Given** the full profile
- **When** the listed corpus directories run
- **Then** every case passes, including the `*idempotent` and `*nonstringkey` variants
- **And** `bits.lsh(1, 100)` returns the exact arbitrary-precision value, as Go `big.Int` does
- **Cleanup** none

#### PAR-BI-04 Regex and glob builtins follow RE2 and stay linear-time  `@PO-2 @in-process @gate`
Upstream: corpus `regex*`, `globmatch`, `globsmatch`, `globquotemeta` · Deliverable: PG-06 · Status: Authored
- **Given** the full profile
- **When** the listed corpus directories run
- **Then** every case passes
- **And** an RE2-only construct (`\pL`, `(?U)`) behaves as in Go, and a .NET-only construct (look-behind) is rejected as an invalid pattern, as RE2 rejects it
- **And** `regex.match("(a+)+$", <50 'a' then 'b'>)` returns within 1 second (C-13, `RegexOptions.NonBacktracking`)
- **Cleanup** none

#### PAR-BI-05 Glob, prefix and suffix rule indexing narrow candidates  `@PO-3 @in-process @gate`
Upstream: `v1/ast/index_affix.go` behavior (TD-indexing) · Deliverable: PG-06 · Status: Authored
- **Given** a module with 100 rules each guarded by `startswith(input.path, "/<n>/")`, and 100 rules guarded by `glob.match("/<n>/*", ["/"], input.path)`
- **When** the query runs with `Trace = Full` and `input.path = "/42/x"`
- **Then** the trace's `Index` event for each rule set reports exactly 1 candidate rule
- **And** the decision equals the decision with indexing disabled
- **Cleanup** none

#### PAR-BI-06 Semver, units, URI, UUID parse, graph and `rego.parse_module`  `@PO-2 @in-process @gate`
Upstream: corpus `semver*`, `units`, `uribuiltins`, `uuid`, `reachable`, `regoparsemodule` · Deliverable: PG-07 · Status: Authored
- **Given** the full profile
- **When** the listed corpus directories run
- **Then** every case passes
- **And** `rego.parse_module` returns the same AST JSON as `opa parse --format json` for the corpus modules (reusing the E2E-P2-10 goldens)
- **Cleanup** none

#### PAR-BI-07 Time builtins use the injected clock  `@PO-2 @in-process @gate`
Upstream: corpus `time` (31 files) · Deliverable: PG-08 · Status: Authored
- **Given** the full profile and `EvalOptions.Now = 2026-03-08T01:59:59Z`
- **When** the `time` corpus directory runs, then a query calls `time.now_ns()` twice in one evaluation
- **Then** every corpus case passes, and both calls return the same value derived from `EvalOptions.Now`
- **And** `time.date([ns, "America/New_York"])` across the 2026 DST change equals Go's result on both Linux and Windows (embedded tzdata fallback)
- **And** no code path reads `DateTime.UtcNow` (E2E-P9-02 scan stays green)
- **Cleanup** none

#### PAR-BI-08 Crypto builtins  `@PO-2 @in-process @gate`
Upstream: corpus `crypto*` (15 directories) · Deliverable: PG-09 · Status: Authored
- **Given** `AddCryptoBuiltins()` on the builder
- **When** the listed corpus directories run
- **Then** every case passes, including the X.509 JSON shapes and error texts
- **And** without `AddCryptoBuiltins()` the same cases are classified `unsupported_builtin` (the plug-in boundary is real)
- **Cleanup** none

#### PAR-BI-09 JWT verify, decode and sign  `@PO-2 @in-process @gate`
Upstream: corpus `jwt*` (11 directories, 128 files) · Deliverable: PG-10 · Status: Authored
- **Given** `AddCryptoBuiltins()`, and `EvalOptions.Now` set to the instant each corpus case expects
- **When** the listed corpus directories run
- **Then** every case passes, covering HS, RS, PS, ES and EdDSA algorithms, header and payload errors
- **And** `io.jwt.decode_verify` of a token whose `exp` is one second before `EvalOptions.Now` returns `[false, {}, {}]`
- **And** `io.jwt.encode_sign` output verifies with `io.jwt.verify_*` for each algorithm (round trip with test-time keys)
- **Cleanup** none

#### PAR-BI-10 Network builtins with a fake resolver  `@PO-2 @in-process @gate`
Upstream: corpus `netcidr*`, `netlookupipaddr` · Deliverable: PG-11 · Status: Authored
- **Given** `AddNetBuiltins()` and a fake `IDnsResolver` mapping `svc.example.test` to `10.0.0.1` and `fd00::1`
- **When** the listed corpus directories run, then `net.lookup_ip_addr("svc.example.test")` is evaluated
- **Then** every corpus case passes, and the lookup returns `{"10.0.0.1", "fd00::1"}`
- **And** a resolver failure makes the call undefined, or an error with strict builtin errors, as upstream does
- **Cleanup** none

#### PAR-BI-11 `http.send` with a stub handler  `@PO-2 @in-process @gate`
Upstream: `v1/topdown/http_test.go` behavior; area A9a · Deliverable: PG-12 · Status: Authored
- **Given** `AddNetBuiltins()` with a stub `HttpMessageHandler` that records requests and returns scripted responses
- **When** policies call `http.send` with headers, body, `raise_error: false`, `timeout`, `force_json_decode` and `enable_redirect`
- **Then** the recorded requests match upstream's request building (method, URL, headers, body encoding, User-Agent format `OpaNet/<ver>`)
- **And** a transport error with `raise_error: false` returns `{"status_code": 0, "error": {...}}` with upstream's error shape
- **And** responses with `Cache-Control: max-age=60` are served from the inter-query cache on the second evaluation when `cache: true`
- **Cleanup** none

#### PAR-BI-12 `http.send` over a real loopback server, including `force_cache`  `@PO-2 @loopback-http @gate`
Upstream: `v1/test/e2e/http` (`TestHttpSendInterQueryForceCache`, 7 cases); area A9b · Deliverable: PG-12 · Status: Authored
- **Given** `LoopbackHttpFixture` serving `GET /data` on `127.0.0.1:0` and counting hits, with response headers varied per case: `Date`, `Expires`, `Cache-Control: no-store`, `Cache-Control: max-age=0`
- **And** a prepared query calling `http.send({"method": "get", "url": <fixture>/data, "force_cache": true, "force_cache_duration_seconds": 60})`
- **When** the query is evaluated twice per case with a shared inter-query cache
- **Then** the fixture's hit count is 1 for every case (served from cache despite the headers)
- **And** with `force_cache` removed, the hit count is 2
- **Cleanup** the fixture disposes the server; the cache is per-engine and discarded with it

#### PAR-BI-13 GraphQL, JSON Schema and `opa.runtime`  `@PO-2 @in-process @gate`
Upstream: corpus `graphql`, `jsonschema`; CHG-1.20-allow-net · Deliverable: PG-13 · Status: Authored
- **Given** `AddGraphQLBuiltins()`, `AddJsonSchemaBuiltins()`
- **When** the listed corpus directories run
- **Then** every case passes
- **And** `json.match_schema` with a remote `$ref` fails with upstream's error when the host is not in capabilities `allow_net`, and succeeds against a stub handler when it is
- **And** `opa.runtime()` returns an object with upstream's keys (`env`, `version`, `commit`, `config` when present), with OpaNet's version
- **Cleanup** none

#### PAR-BI-14 Nondeterministic builtins are seeded and recorded  `@PO-2 @in-process @gate`
Upstream: `nondeterministic` builtins in `capabilities.json`; ND builtin cache · Deliverable: PG-12, PG-17 · Status: Authored
- **Given** `EvalOptions.Seed = 42` and an ND builtin cache enabled
- **When** a query calling `rand.intn("x", 100)`, `uuid.rfc4122("k")` and `time.now_ns()` is evaluated twice with the same seed and clock
- **Then** both evaluations return identical values, and the ND cache contains one entry per call
- **And** with a different seed `rand.intn` changes
- **Cleanup** none

#### PAR-BI-15 AWS request signing  `@PO-2 @in-process @gate`
Upstream: corpus `providers-aws` · Deliverable: PG-12 · Status: Authored
- **Given** `EvalOptions.Now` fixed and the AWS SigV4 test-suite credentials used by the corpus
- **When** the `providers-aws` corpus directory runs
- **Then** both cases pass and the `Authorization` header equals the expected signature
- **Cleanup** none

#### PAR-BI-16 The designer blocks network builtins unless allowed  `@PO-2 @designer-host @gate`
Upstream: – (OpaNet constraint C-61, made real by PG-12) · Deliverable: PG-12 · Status: Authored
- **Given** the designer host with default options (`Designer:AllowNetworkBuiltins=false`)
- **When** `POST /api/v1/eval` runs a policy calling `http.send`, then `net.lookup_ip_addr`, then `opa.runtime`
- **Then** each returns 422 with OPA's error for a builtin outside the capabilities, and no outbound request is made (stub handler records zero requests)
- **And** with `AllowNetworkBuiltins=true` the same `http.send` reaches the stub handler
- **Cleanup** `DesignerHostFactory` disposes the host

### 2.4 `PAR-LANG`: language and compiler

#### PAR-LANG-01 `print()` reaches the embedder, the CLI and the designer  `@PO-3 @in-process @local-fs @gate`
Upstream: `v1/test/e2e/print` (engine part), `v1/topdown/print` · Deliverable: PG-15 · Status: Authored
- **Given** a module with `allow if { print("hello", input.user, input.missing); true }`
- **When** (1) an embedder builds with `WithPrintStatements(true)` and a capturing `IPrintSink` and evaluates with `input.user = "ann"`; (2) `opanet eval` evaluates the same file from `TempDirFixture`; (3) the designer host evaluates it via `/api/v1/eval`
- **Then** (1) the sink receives `hello ann <undefined>` with the file and row; (2) the same line is written to stderr and stdout is still the JSON result; (3) the eval response contains the print output
- **And** with print statements disabled (the default for embedders, as upstream) the call is erased and the sink receives nothing
- **Cleanup** `TempDirFixture` deletes the file

#### PAR-LANG-02 Strict mode is a compiler option with upstream's errors  `@PO-3 @in-process @golden @gate`
Upstream: `LANG-strict`; `cmd/check_test.go` (strict reports all violations) · Deliverable: PG-16 · Status: Authored
- **Given** a module with an unused import, an unused local assignment, an unused function argument, a shadowed `input` and a deprecated builtin
- **When** it is compiled with `WithStrict(true)` and checked with `opanet check --strict --format json`
- **Then** both report all five errors, with the codes, messages and locations of the `opa check --strict` golden
- **And** without strict mode only the errors that v1 always enforces are reported, as upstream
- **Cleanup** none

#### PAR-LANG-03 `rego.metadata.rule()` and `rego.metadata.chain()`  `@PO-3 @in-process @gate`
Upstream: corpus `regometadatarule`, `regometadatachain` · Deliverable: PG-16 · Status: Authored
- **Given** the full profile and the annotated corpus modules
- **When** the two corpus directories run
- **Then** both pass, returning annotation objects with upstream's key order and scope chain
- **Cleanup** none

#### PAR-LANG-04 Rule `labels` annotations are parsed and exposed  `@PO-3 @in-process @gate`
Upstream: `e2e/cli/rule_labels_*.txtar` (annotation part), `cmd/inspect_test.go` (labels) · Deliverable: PG-16, PG-20 · Status: Authored
- **Given** a package-scope `labels: {team: a}` and a rule-scope `labels: {severity: high}` on rule `deny`
- **When** the module is compiled and the annotation set is queried for `deny`, and `opanet inspect -a --format json` runs on it
- **Then** the merged labels for `deny` are `{team: a, severity: high}`, and inspect lists them as `opa inspect -a` does (golden)
- **Cleanup** none

#### PAR-LANG-05 Inter-query caches survive across evaluations  `@PO-6 @in-process @gate`
Upstream: `TD-caches`, `CFG-caching` · Deliverable: PG-17 · Status: Authored
- **Given** an engine with an inter-query builtin cache of `max_size_bytes = 1024` and a stub HTTP handler
- **When** one prepared query calling `http.send` with `cache: true` is evaluated 3 times, then enough distinct URLs are fetched to exceed 1,024 bytes
- **Then** the handler sees 1 request for the first 3 evaluations, and the oldest entry is evicted once the size limit is reached (upstream's eviction order)
- **Cleanup** none

#### PAR-LANG-06 Custom builtins are declared without a capabilities file; unsafe builtins are rejected  `@PO-6 @in-process @gate`
Upstream: `SDK-rego-builtins`, `CheckUnsafeBuiltins` · Deliverable: PG-16, PG-17 · Status: Authored
- **Given** a builder that declares `acme.lookup(string) => string` with an implementation, and lists `http.send` as unsafe
- **When** a module calling `acme.lookup("k")` is evaluated, and another module calling `http.send` is compiled
- **Then** the first returns the implementation's value and type-checks the argument; the second fails with OPA's `unsafe built-in function calls in expression: http.send` error
- **Cleanup** none

#### PAR-LANG-07 Upstream language additions after the pin are tracked  `@PO-9 @in-process @gate`
Upstream: `CHANGELOG.md` · Deliverable: PG-01 · Status: Authored
- **Given** the pinned capabilities `features` list (`keywords_in_refs`, `rego_v1`, `rego_v2`, `rego_v2_import`, `template_strings`)
- **When** `ParityMapTests` compares it with the `LANG-*` rows of feature-parity.md
- **Then** every capability feature has a `LANG-*` row with a status
- **Cleanup** none

#### PAR-LANG-08 Partial evaluation matches `opa eval -p`  `@PO-7 @in-process @golden @scope-gated`
Upstream: `cmd/eval_test.go` partial tests, `v1/topdown` partial tests · Deliverable: PG-24 · Status: Scope-gated
- **Given** the partial-eval goldens (`opa eval -p -u input --format json`) for a fixed policy set
- **When** OpaNet partially evaluates the same queries with the same unknowns
- **Then** the residual queries and support modules equal the goldens after normalising generated variable names
- **Cleanup** none

### 2.5 `PAR-EMB`: embedding API

#### PAR-EMB-01 Every `v1/rego` option has a facade equivalent or a documented N/A  `@PO-6 @in-process @gate`
Upstream: `SDK-rego-*` option lists · Deliverable: PG-17 · Status: Authored
- **Given** the list of `v1/rego` and per-evaluation options in `upstream-features.json`, each mapped to a facade member or to N/A with a reason
- **When** `ParityMapTests` reflects over `RegoEngineBuilder`, `EvalOptions` and `PreparedQuery`
- **Then** every mapped facade member exists with the mapped name, and every unmapped upstream option has an N/A reason
- **Cleanup** none

#### PAR-EMB-02 An SDK-style decision API with decision logs  `@PO-7 @in-process @scope-gated`
Upstream: `v1/sdk/opa_test.go` · Deliverable: PG-25, PG-28 · Status: Scope-gated
- **Given** an OpaNet SDK object configured with a bundle on disk and console decision logging
- **When** `Decision(path, input)` is called with a custom decision-id factory
- **Then** the result, decision id, provenance and metrics match upstream's shape, and one decision-log event with the same id is emitted
- **Cleanup** the SDK object is stopped; the temp directory is deleted

### 2.6 `PAR-CLI`: command line

Unless stated otherwise, CLI scenarios run the command in-process through `CliApp` with captured stdout, stderr and
exit code, and compare against goldens produced by real `opa` 1.23.0 with the same arguments (`opa` → `opanet`).
PAR-CLI-17 re-checks a subset against the packed binary.

#### PAR-CLI-01 `eval` input flags  `@PO-4 @in-process @local-fs @golden @gate`
Upstream: `cmd/eval_test.go` (schema, bundle and data loading, `--import`) · Deliverable: PG-18 · Status: Authored
- **Given** policy, data and input files in `TempDirFixture`, a schema directory, and a `.ignored` file
- **When** `opanet eval` runs with, in turn: `--stdin` (query on stdin), `-I` (input on stdin), `--import data.lib`, `--package x`, `-s schemas/`, `--ignore '.*'`
- **Then** each stdout and exit code equals the `opa eval` golden for the same arguments
- **And** a schema mismatch fails with exit code 1 and OPA's type error
- **Cleanup** `TempDirFixture` deletes the directory

#### PAR-CLI-02 `eval` output formats  `@PO-4 @in-process @golden @gate`
Upstream: `cmd/eval_test.go` (JSON output bytes, discard), `cmd/formats` · Deliverable: PG-18 · Status: Authored
- **Given** queries returning a set, an object, bindings and an undefined result
- **When** `opanet eval` runs with `--format` `json`, `values`, `bindings`, `pretty`, `raw` and `discard`, and `--pretty-limit 10`
- **Then** each output equals the golden byte for byte
- **Cleanup** none

#### PAR-CLI-03 `eval --explain` traces  `@PO-4 @in-process @golden @gate`
Upstream: `cmd/eval_test.go` (`TestEvalPrettyTrace` [9], debug trace JSON) · Deliverable: PG-18 · Status: Authored
- **Given** a policy with a failing and a succeeding rule
- **When** `opanet eval` runs with `--explain` `full`, `notes`, `fails` and `debug`, with and without `--var-values`, in `pretty` and `json` formats
- **Then** each output equals the golden, after the documented normalisation of file paths
- **Cleanup** none

#### PAR-CLI-04 `eval --metrics`, `--instrument` and `--profile`  `@PO-4 @in-process @gate`
Upstream: `cmd/eval_test.go` (profiler) · Deliverable: PG-18 · Status: Authored
- **Given** a policy with 3 rules
- **When** `opanet eval` runs with `--metrics`, `--instrument`, and `--profile --profile-sort num_eval --profile-limit 2 --count 3`
- **Then** the JSON contains the metric and instrumentation keys of the golden (values are not compared; timings differ)
- **And** the profile has 2 rows sorted by `num_eval` with locations and counts equal to the golden (counts are deterministic)
- **And** a constant complete rule shows the early-exit effect in its `num_eval` count as upstream (TD-early-exit)
- **Cleanup** none

#### PAR-CLI-05 `eval` strictness, builtin errors, capabilities and timeout  `@PO-4 @in-process @golden @gate`
Upstream: `cmd/eval_test.go` (`TestPolicyWithStrictFlag`, `TestEvalWithStrictBuiltinErrors`, `TestEvalWithShowBuiltinErrors`, `TestBuiltinsCapabilities`) · Deliverable: PG-18 · Status: Authored
- **Given** a policy that divides by zero inside a rule, has an unused import, and calls `json.is_valid`
- **When** `opanet eval` runs with `--strict`, `--strict-builtin-errors`, `--show-builtin-errors`, `--capabilities caps-without-json.json`, and `--timeout 1ms` on a long loop
- **Then** outputs and exit codes equal the goldens: strict compile error; fatal builtin error; result plus listed builtin errors; type error for the missing builtin; `eval_cancel_error`
- **Cleanup** none

#### PAR-CLI-06 `fmt` flag parity  `@PO-4 @in-process @local-fs @golden @gate`
Upstream: `cmd/fmt_test.go` (21 tests) · Deliverable: PG-20 · Status: Authored
- **Given** one formatted and one unformatted file in `TempDirFixture`, and keywords-in-refs and logical-keyword samples
- **When** `opanet fmt` runs with `-d`, `-l`, `-w`, `--fail` and their combinations, and with source on stdin
- **Then** each stdout, file content and exit code equals the golden (`-d` prints a unified diff as `opa fmt -d`)
- **And** `-w` with `-d` rewrites the file and prints the diff, as upstream
- **Cleanup** `TempDirFixture` deletes the directory

#### PAR-CLI-07 `parse` formats and `--json-include`  `@PO-4 @in-process @golden @gate`
Upstream: `cmd/parse_test.go` (11 tests) · Deliverable: PG-20 · Status: Authored
- **Given** a module with comments and a `not` import
- **When** `opanet parse` runs with `--format pretty`, `--format json`, `--json-include locations,comments` and `--json-include -locations`
- **Then** each output equals the golden; a syntax error exits 1 with OPA's message
- **Cleanup** none

#### PAR-CLI-08 `check` remaining flags  `@PO-4 @in-process @local-fs @golden @gate`
Upstream: `cmd/check_test.go` · Deliverable: PG-20 · Status: Authored
- **Given** a directory with 12 errors, a bundle directory whose data conflicts with a package, and a non-Rego file
- **When** `opanet check` runs with `-m 5`, `-b`, `--ignore '*.txt'`, `--format json`
- **Then** `-m 5` reports 5 errors plus OPA's "too many errors" line; the bundle conflict is reported as upstream; ignored and non-Rego files are skipped; JSON equals the golden
- **Cleanup** `TempDirFixture` deletes the directory

#### PAR-CLI-09 `opanet test` runs Rego tests  `@PO-4 @in-process @local-fs @golden @gate`
Upstream: `cmd/test_test.go` (loading, options, trace filtering), `v1/tester` · Deliverable: PG-19 · Status: Authored
- **Given** a test file with a passing test, a failing test, a `todo_test_` rule, an erroring test and a parameterized test `test_x[name] if { ... }` with 2 cases
- **When** `opanet test` runs with defaults, `-v`, `-r 'test_p'`, `--format json`, `--fail-on-empty` on an empty directory, `-z`, `--parallel 1`, `--explain fails`, `--var-values`
- **Then** outputs equal the goldens: counts (1 pass, 1 fail, 1 skip, 1 error, 2 sub-cases), exit code 2 when any test fails or errors, 0 with `-z` when only skips remain, and `--fail-on-empty` exits non-zero
- **And** `print` output inside tests is captured per test as upstream
- **Cleanup** `TempDirFixture` deletes the directory

#### PAR-CLI-10 Coverage in `test` and `eval`  `@PO-4 @in-process @golden @gate`
Upstream: `cmd/test_test.go` (coverage, thresholds), `cmd/eval_test.go` (coverage, coverage-runs), `v1/cover` · Deliverable: PG-19 · Status: Authored
- **Given** a policy with an indexed-out rule and an early-exit rule, and tests covering 60% of lines
- **When** `opanet test --coverage --format json` runs, then with `--threshold 80`, then `--coverage-runs ''`; and `opanet eval --coverage`
- **Then** covered and not-covered ranges, and the `index_excluded` and `early_exit` reasons, equal the golden
- **And** `--threshold 80` exits non-zero with OPA's message; `--threshold 101` is a usage error
- **Cleanup** none

#### PAR-CLI-11 Benchmarks: `opanet bench` and `test --bench`  `@PO-4 @in-process @gate`
Upstream: `cmd/bench_test.go` (33 tests), `cmd/test_test.go` (bench) · Deliverable: PG-22 · Status: Authored
- **Given** a query, a data file, an input file in JSON and in YAML, and an invalid input file
- **When** `opanet bench` runs with `--count 2`, `--benchmem`, `--format json` and `--format pretty`, and with the invalid input; and `opanet test --bench` with a failing test
- **Then** the JSON output has upstream's keys (`N`, `ns_per_op`, `allocs_per_op`, `bytes_per_op`, metrics); the invalid input exits 1 with OPA's message; a failing test under `--bench` is reported as a failure
- **And** `--count -1` is a usage error
- **Cleanup** none

#### PAR-CLI-12 `test --watch` re-runs on change  `@PO-4 @local-fs @gate`
Upstream: `cmd/test_test.go` (`TestWatchMode*`, 5 tests) · Deliverable: PG-22 · Status: Authored
- **Given** `opanet test --watch` running in-process on a `TempDirFixture` directory with one passing test
- **When** the test file is edited to fail, then a data file is removed, then a syntax error is introduced and fixed
- **Then** the output shows a new run after each change (polled on output, at most 10 s each): fail; re-run after removal; a parse error; then pass again
- **Cleanup** cancel the watch; `TempDirFixture` deletes the directory; a watcher still running after 5 s fails the test

#### PAR-CLI-13 `opanet capabilities`  `@PO-4 @in-process @golden @gate`
Upstream: `cmd/capabilities_test.go` · Deliverable: PG-20 · Status: Authored
- **Given** no arguments, `--current`, `--version v1.23.0`, `--file caps.json`
- **When** each runs
- **Then** `--current` and `--version v1.23.0` print JSON equal to `testdata/opa-1.23.0/capabilities.json` restricted to OpaNet's supported profile, with the omitted builtins listed on stderr until PO-2 is met; no arguments is a usage error, as upstream
- **Cleanup** none

#### PAR-CLI-14 `opanet version`  `@PO-4 @in-process @gate`
Upstream: `cmd/version_test.go`, `v1/test/cli/script/smoke.txtar` · Deliverable: PG-20 · Status: Authored
- **Given** a build stamped by Nerdbank.GitVersioning
- **When** `opanet version` runs
- **Then** it prints `Version`, `Build Commit`, `Build Timestamp`, `Platform`, `Rego Version` and `OPA Capabilities: 1.23.0` lines; `.NET Runtime` replaces upstream's `Go Version`; there is no `WebAssembly` line (Wasm is excluded)
- **And** `--check` is accepted and reports that update checks are disabled (PLG-version-check is N/A)
- **Cleanup** none

#### PAR-CLI-15 `opanet deps`  `@PO-4 @in-process @golden @gate`
Upstream: `cmd/deps_test.go` · Deliverable: PG-20 · Status: Authored
- **Given** a policy whose rule depends on base data, another rule and an `else` body
- **When** `opanet deps 'data.x.allow' -d policy/ --format json` and `--format pretty` run
- **Then** each output equals the golden, including dependencies found through `else` (OPA 1.21+)
- **Cleanup** none

#### PAR-CLI-16 `opanet inspect`  `@PO-4 @local-fs @golden @gate`
Upstream: `cmd/inspect_test.go`, `v1/test/cli/script/inspect_data.txtar` · Deliverable: PG-20 · Status: Authored
- **Given** a bundle directory and its tarball with a manifest, two namespaces, annotations with labels, and a module importing `rego.v2`
- **When** `opanet inspect` runs on each with `--format pretty`, `--format json` and `-a`
- **Then** outputs equal the goldens: manifest, namespace-to-file table (with Windows path variant on Windows), required capabilities including `rego_v2_import`, annotations with labels
- **And** inspecting two bundles at once is a usage error, as upstream
- **Cleanup** `TempDirFixture` deletes the directory

#### PAR-CLI-17 Real-binary smoke with the packed tool  `@PO-4 @process @ci-only`
Upstream: `v1/test/cli/script/{smoke,bundle_files,eval_bundle_input,load_absolute_path}.txtar`, `e2e/cli/logical_keywords_bundle.txtar` (evaluation part) · Deliverable: PG-18, PG-20 · Status: Authored
- **Given** the CI job `parity-process`; `opanet` installed from `./packages` with the offline config of E2E-P9-10; a temp directory with a policy using `and`/`or`/`not`, data and input
- **When** the job runs, in order: `opanet version`; `opanet eval 'time.now_ns()'`; `opanet build -b bundle/ -o b.tar.gz`; `tar -tzf b.tar.gz`; `opanet eval -b b.tar.gz -i input.json 'data.x.allow'`; the same with `-I < input.json`; `opanet eval -d <absolute path> 'data'`; `opanet eval -d 'c:<relative dir>' 'data.c'` on Linux
- **Then** each command exits 0; the tarball lists `/data.json`, nested `.rego` files and `/.manifest`; both evals print `true`; absolute paths load at the data root; `c:` is treated as a prefix, not a drive, on Linux
- **Cleanup** delete the tool path and temp directory; on failure keep both as CI artifacts

#### PAR-CLI-18 `opanet exec` over input files  `@PO-4 @local-fs @golden @gate`
Upstream: `cmd/exec_test.go`, `v1/test/cli/script/exec.txtar` · Deliverable: PG-22 · Status: Authored
- **Given** a bundle and three input files, one producing an empty result
- **When** `opanet exec --decision x/allow -b bundle/ in1.json in2.json in3.json`, then with `--fail-non-empty`, then with `--stdin-input`, then with both `--fail` and `--fail-defined`
- **Then** the JSON report equals the golden; `--fail-non-empty` exits non-zero with OPA's message; stdin input works; conflicting fail flags are a usage error
- **Cleanup** `TempDirFixture` deletes the directory

#### PAR-CLI-19 `OPANET_*` environment variables set flags  `@PO-4 @in-process @gate`
Upstream: `cmd/internal/env/env_test.go`, CLI-env-flags · Deliverable: PG-20 · Status: Authored
- **Given** `OPANET_EVAL_FORMAT=pretty` and `OPANET_FMT_LIST=true` set for the in-process command (through an injected environment, not the process environment)
- **When** `opanet eval '1+1'` and `opanet fmt <file>` run, then `opanet eval '1+1' --format json`
- **Then** the first uses pretty output, the second lists files, and the explicit flag wins over the variable; an empty value counts as unset
- **Cleanup** none

#### PAR-CLI-20 Find-definition and package move  `@PO-4 @in-process @golden @gate`
Upstream: `cmd/oracle_test.go`, `cmd/refactor_test.go` · Deliverable: PG-23 · Status: Authored
- **Given** two modules where `b.rego` references `data.lib.helper` defined in `a.rego`
- **When** `opanet oracle find-definition b.rego:<offset>` runs, and `opanet refactor move -p data.lib:data.util -w .`
- **Then** find-definition prints the location in `a.rego` (golden); the move rewrites the package and every reference, and the moved policy still evaluates to the same decisions
- **And** the language server answers `textDocument/definition` and `textDocument/rename` with the same locations
- **Cleanup** `TempDirFixture` deletes the directory

#### PAR-CLI-21 Rego-version matrix across commands  `@PO-4 @in-process @local-fs @gate`
Upstream: the rego-version matrix tests in `cmd/{eval,build,check,fmt,parse,test,bench,deps,inspect,exec}_test.go`, `cmd/v2_compatible_test.go` · Deliverable: PG-20 · Status: Authored
- **Given** the same policy text that differs between v1 and v2 (`not` over a composite, `and`/`or` as names), a bundle whose manifest sets `rego_version: 1`, and one with `file_rego_versions`
- **When** each command runs with no version flag, `--rego-version 1`, `--rego-version 2`, `--compatible v1`, `--compatible v2`, `--compatible v0`, and on each bundle
- **Then** no flag and `v2` use v2 semantics (D1); `1`/`v1` use v1 semantics; bundle settings win over the flag (C-3); `--compatible v0` exits 2 with `opanet_invalid_rego_version`
- **Cleanup** `TempDirFixture` deletes the directory

#### PAR-CLI-22 `eval --partial`  `@PO-7 @in-process @golden @scope-gated`
Upstream: `cmd/eval_test.go` (partial, illegal unknowns), `cmd/bench_test.go` (partial) · Deliverable: PG-24 · Status: Scope-gated
- **Given** the partial-eval policy set of PAR-LANG-08
- **When** `opanet eval -p -u input --format pretty`, `--format source` and illegal `-u` arguments run
- **Then** outputs equal the goldens; illegal unknowns are usage errors with OPA's text
- **Cleanup** none

#### PAR-CLI-23 Optimised and non-Rego build targets  `@PO-7 @PO-8 @local-fs @golden @scope-gated`
Upstream: `cmd/build_test.go` (optimize, plan, wasm), `cmd/eval_test.go` (optimize), `v1/test/cli/script/eval_bundle_input.txtar` (`-O 1/2`) · Deliverable: PG-24, PG-32 · Status: Scope-gated
- **Given** a policy with entrypoint annotations
- **When** `opanet build -O 1`, `-O 2`, `-e x/allow`, `--prune-unused`, `-t plan`, `-t wasm` run, and `opanet eval -b` evaluates the optimised bundles
- **Then** optimised bundles give the same decisions as unoptimised ones; plan output equals the golden; `-t wasm` behavior follows the PD-4 decision
- **Cleanup** `TempDirFixture` deletes the directory

### 2.7 `PAR-BND`: bundles

#### PAR-BND-01 Sign, then verify  `@PO-5 @local-fs @golden @gate`
Upstream: `cmd/sign_test.go` (`TestDoSign`, `TestBundleSignVerification`), `v1/bundle/sign.go`, `verify.go` · Deliverable: PG-21 · Status: Authored
- **Given** a bundle directory and RSA and ECDSA key pairs generated at test time
- **When** `opanet sign bundle/ --signing-key priv.pem --signing-alg RS256 --bundle`, then `opanet build -b bundle/ --verification-key pub.pem -o b.tar.gz`, then `opanet eval -b b.tar.gz --verification-key pub.pem 'data.x.allow'`
- **Then** `.signatures.json` has upstream's JWS structure (files list with SHA-256 hashes, `keyid`, `scope`), verification succeeds and the eval decides
- **And** after changing one byte of a `.rego` file, verification fails with OPA's digest-mismatch error and no decision is printed
- **And** a signature produced by real `opa sign` (committed golden with a committed *test-only* public key) verifies in OpaNet, and an OpaNet signature verifies with that public key in the same fixed test (cross-implementation check, run off-gate with `opa` for regeneration)
- **Cleanup** `TempDirFixture` deletes keys and bundles

#### PAR-BND-02 Build-time signing and verification options  `@PO-5 @in-process @gate`
Upstream: `cmd/build_test.go` (signing and verification config errors), `cmd/verification_test.go` · Deliverable: PG-21 · Status: Authored
- **Given** invalid combinations: `--signing-alg` without `--signing-key`, an unknown algorithm, `--claims-file` that is not JSON, `--verification-key` on non-bundle input
- **When** `opanet build` runs with each
- **Then** each exits with OPA's error text and writes no output file
- **And** `opanet build -b signed/ --verification-key pub.pem` verifies the input bundle before building
- **Cleanup** none

#### PAR-BND-03 Signature file rules from OPA 1.21.3 and 1.22  `@PO-5 @in-process @gate`
Upstream: CHG-1.21.3-signing, CHG-1.22-sig-names · Deliverable: PG-21 · Status: Authored
- **Given** a bundle with `.signatures.json` and a second file named `my.signatures.json`, and a verification config with only a `signing` block
- **When** the bundle is read with verification, then an unsigned copy is read with the same config
- **Then** `my.signatures.json` is treated as signed content; the unsigned copy is rejected (a `signing` block alone requires signatures)
- **Cleanup** none

#### PAR-BND-04 Delta bundles  `@PO-5 @in-process @gate`
Upstream: PLG-bundle-delta; `v1/plugins/bundle` (delta tests) · Deliverable: PG-21 · Status: Authored
- **Given** a base bundle and a delta bundle with `patch.json` using the three operations upstream applies (`upsert` creating missing parent objects, `replace`, `remove`) under the roots; a delta whose operation is `add`; a delta that patches outside the roots
- **When** the delta is applied to the base, then the `add` delta, then the out-of-roots delta, then a delta with a signing config but no signature
- **Then** data reflects the three operations; the `add` delta fails with `bad patch operation: add` (upstream `v1/bundle/store.go`); the out-of-roots delta is rejected with OPA's error; the unsigned delta is rejected unless `allow_unsigned_delta_bundles` is set
- **And** a bundle containing an unknown top-level file is handled as upstream does (no more silent ignore)
- **Cleanup** none

#### PAR-BND-05 Bundle root and `generated` manifests (OPA 1.23)  `@PO-5 @local-fs @gate`
Upstream: CHG-1.23-bundle-root, PLG-bundle-generated, `cmd/build_test.go` (`TestBuildWarnsOnSourcesAboveManifest`) · Deliverable: PG-21 · Status: Authored
- **Given** a directory where `.manifest` sits in `sub/` and a `.rego` file sits above it, and a manifest with `generated: true`
- **When** `opanet build sub/..` and `opanet build -b sub/` run, and the generated bundle is loaded
- **Then** build warns about the file above `.manifest` as upstream; the tarball has `.manifest` at its root; the generated bundle's modules load without locations, as upstream
- **Cleanup** `TempDirFixture` deletes the directory

#### PAR-BND-06 `build` options  `@PO-5 @local-fs @golden @gate`
Upstream: `cmd/build_test.go` (basics, merge) · Deliverable: PG-21 · Status: Authored
- **Given** two bundles with disjoint roots, a symlinked directory, a `.tar.gz` file inside a source directory, and a policy with a compile error
- **When** `opanet build` runs with `-b a/ -b b/`, `--revision r1`, `--ignore '*.tmp'`, `--follow-symlinks`, on the directory containing the tarball, and on the broken policy
- **Then** the merged bundle contains both roots; the manifest revision is `r1`; ignored files and the embedded tarball are not included; symlinked files are included only with the flag; the broken policy writes no file and exits 1
- **Cleanup** `TempDirFixture` deletes the directory

#### PAR-BND-07 `build --capabilities` rejects unsupported features  `@PO-5 @in-process @golden @gate`
Upstream: `cmd/build_test.go` (`TestBuildRespectsCapabilities` [9], `TestBuildTemplateStringCapabilities` [8]) · Deliverable: PG-21 · Status: Authored
- **Given** capabilities files without `http.send`, without the `template_strings` feature, and without the `and` future keyword
- **When** `opanet build --capabilities <file>` runs on policies using each
- **Then** each build fails with OPA's error text (golden) and writes no file
- **Cleanup** none

### 2.8 `PAR-SRV`: server REST API *(scope-gated)*

Common setup for every server scenario (`PAR-SRV`, `PAR-NET`, `PAR-OBS`, `PAR-CP`, `PAR-CMP-01` to `PAR-CMP-03`,
`PAR-STO`): **Given** the published `OpaNet.Server` (PG-25) started as a child process with
`opanet run --server --addr 127.0.0.1:0 --log-format json` plus the scenario's flags, in a fresh temp directory; the
address is read from the "listening on" log line and readiness is polled on `GET /health` (60 s limit).
**Cleanup**: send the platform's interrupt, wait for exit (10 s), kill the process tree if still running, delete the
temp directory; on failure keep the server log and the directory as CI artifacts. Tier `@process @ci-only` unless
stated.

#### PAR-SRV-01 Data API reads  `@PO-7 @process @ci-only @scope-gated`
Upstream: `v1/server/server_test.go` (`TestDataV1`, pretty, provenance) · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common setup with a policy file and data file on the command line
- **When** the test sends `GET /v1/data/x/allow?input=...`, `POST /v1/data/x/allow` with `{"input": ...}`, `POST` without input, `GET /v1/data/missing`, and `?pretty&provenance`
- **Then** status codes and bodies equal upstream's: result values; an `api_usage_warning` when input is missing; `{}` (no `result`) for undefined; indented JSON; provenance with version and bundle revisions
- **Cleanup** common

#### PAR-SRV-02 Data API writes  `@PO-7 @process @ci-only @scope-gated`
Upstream: `TestDataV1` (PUT/PATCH/DELETE), `TestDataPutV1IfNoneMatch`, `TestDataYAML`, `TestBundleScope*` · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common setup and a bundle with roots `["app"]`
- **When** the test PUTs `/v1/data/cfg` (JSON, then YAML body), PATCHes it with JSON Patch, PUTs again with `If-None-Match: *`, DELETEs it, and PUTs under `/v1/data/app/x`
- **Then** writes are visible to the next read; `If-None-Match: *` on an existing document returns 304; the write under the bundle root returns 400 with upstream's error
- **Cleanup** common

#### PAR-SRV-03 v0 data API and default decision  `@PO-7 @process @ci-only @scope-gated`
Upstream: `TestDataV0`, `TestUnversionedPost` · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common setup with `data.system.main` defined
- **When** the test POSTs the bare input to `/v0/data/x/allow` and to `/`, and GETs `/`
- **Then** `/v0/data` returns the bare value; `POST /` evaluates `system.main`; an undefined v0 decision returns 404 as upstream; `GET /` returns the HTML query page
- **Cleanup** common

#### PAR-SRV-04 Policies API  `@PO-7 @process @ci-only @scope-gated`
Upstream: `TestPolicies*` (10), `cmd/run_test.go` (policy upload) · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common setup
- **When** the test PUTs a valid policy, a policy with a parse error, one with a compile error, the same policy again, an id with slashes and URL-encoding, then lists, gets and deletes
- **Then** responses equal upstream's (200 with empty body; 400 with OPA error lists; idempotent re-PUT), and the deleted policy no longer affects decisions
- **Cleanup** common

#### PAR-SRV-05 Query API  `@PO-7 @process @ci-only @scope-gated`
Upstream: `TestQueryV1`, `TestBadQueryV1`, `TestQueryV1UnsafeBuiltin`, `TestQueryPostBasic` · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common setup
- **When** the test sends `GET /v1/query?q=data.x[k]`, `POST /v1/query` with input, a malformed query, and a query calling `http.send`
- **Then** bindings equal upstream's; the malformed query is a 400 with OPA's error; `http.send` is rejected as an unsafe builtin
- **Cleanup** common

#### PAR-SRV-06 Health endpoints  `@PO-7 @process @ci-only @scope-gated`
Upstream: `TestUnversionedGetHealth*` (13), `TestBundlesReady` · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common setup with a bundle service that delays the first download, and a `system.health.live` policy
- **When** the test polls `/health`, `/health?bundles`, `/health?plugins&exclude-plugin=decision_logs`, `/health/live`
- **Then** `/health` is 200; `?bundles` is 500 naming the not-yet-activated bundle, then 200 after activation; plugin health respects the exclusion; `/health/live` follows the policy
- **Cleanup** common; stop the bundle service

#### PAR-SRV-07 Explain, metrics, instrument, strict and rule labels query parameters  `@PO-7 @process @ci-only @scope-gated`
Upstream: `TestDataGetExplainFull`, `TestDataPostExplain*`, `TestDataV1Metrics`, `TestData*RuleLabels` · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common setup with a labelled policy and a rule that divides by zero
- **When** the test calls `/v1/data` with `?explain=full`, `?explain=notes`, `?metrics`, `?instrument`, `?strict-builtin-errors`, `?rule_labels`
- **Then** each response carries the upstream-shaped `explanation`, `metrics`, error or `rule_labels` field
- **Cleanup** common

#### PAR-SRV-08 Compression and body limits  `@PO-7 @process @ci-only @scope-gated`
Upstream: `TestData*Compressed*`, `TestCompileV1Compressed*`, `v1/server/handlers` · Deliverable: PG-26 · Status: Scope-gated
- **Given** the common setup with `server.decoding.max_length` and `gzip.max_length` set low, and `server.encoding.gzip.min_length = 1024`
- **When** the test sends a gzip body under the limit, one over the limit, and requests a large result with `Accept-Encoding: gzip`
- **Then** the first succeeds; the second is rejected with upstream's error naming size and limit; the large response is gzip-encoded and a small one is not
- **Cleanup** common

#### PAR-SRV-09 `print` output reaches the server log  `@PO-7 @process @ci-only @scope-gated`
Upstream: `v1/test/e2e/print` (3 tests), `e2e/cli/print_log.txtar` · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common setup with `--log-level info`, a policy file on the command line, a policy pushed by `PUT /v1/policies`, and a policy from a bundle service
- **When** a decision is requested from each
- **Then** each `print("hello world")` appears in the JSON log with `line=<file>:<row>`
- **Cleanup** common

#### PAR-SRV-10 Concurrent requests  `@PO-7 @process @ci-only @scope-gated`
Upstream: `v1/test/e2e/concurrency` · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common setup, run once with the in-memory store
- **When** `Environment.ProcessorCount` tasks each send 1,000 `POST /v1/data/test/p`
- **Then** every response is 200 with `true`, and no error is logged
- **Cleanup** common

#### PAR-SRV-11 Configuration, status, logging and routes  `@PO-7 @process @ci-only @scope-gated`
Upstream: `TestConfigV1*`, `TestCustomRoute*`, `cmd/run_test.go` (log formats, timestamp format, max errors) · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common setup with a config file containing a bearer token, `--log-format json-pretty`, `--log-timestamp-format`, `--log-level-request info`
- **When** the test GETs `/v1/config` and `/v1/status`, and sends a request
- **Then** `/v1/config` omits the token; `/v1/status` returns 500 without the status plugin, as upstream; access-log lines use the requested level and timestamp format
- **Cleanup** common

#### PAR-SRV-12 REST-authz workload over HTTP (informational)  `@PO-7 @process @ci-only @scope-gated`
Upstream: `v1/test/e2e/authz`, `cmd/bench_test.go` (`--e2e`) · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common setup loaded with the PAR-ENG-05 workload through `PUT /v1/policies` and `PUT /v1/data`
- **When** each of the 6 profiles is requested 1,000 times, and `opanet bench --e2e` runs the same query
- **Then** every decision is correct; timings are recorded as an artifact and never compared to a threshold (NG-8)
- **Cleanup** common

#### PAR-SRV-13 Request metadata goes to logs, not responses  `@PO-7 @process @ci-only @scope-gated`
Upstream: `e2e/cli/metadata.txtar`, `TestDecisionLogRequestMetadata` · Deliverable: PG-25, PG-28 · Status: Scope-gated
- **Given** the common setup with `--set decision_logs.console=true`
- **When** a POST body includes `"com.example.opa/metadata": {"k": "v"}` beside `input`
- **Then** the decision log entry has `custom.request_metadata` with that object, and the API response does not contain it
- **Cleanup** common

#### PAR-SRV-14 Watch mode reloads policies  `@PO-7 @process @ci-only @scope-gated`
Upstream: CLI-run-watch, `v1/runtime` watch tests · Deliverable: PG-25 · Status: Scope-gated
- **Given** the common setup with `-w` and a policy file
- **When** the file is changed to a new decision, then to a syntax error, then fixed
- **Then** decisions follow the change; the syntax error is logged and the previous policy keeps serving; the fix is picked up
- **Cleanup** common

### 2.9 `PAR-NET`: transport and security *(scope-gated)*

TLS material for these scenarios is generated at test time: a CA, a server certificate for `127.0.0.1`, and client
certificates with `CN=my-client` and `CN=other`.

#### PAR-NET-01 Certificate hot reload  `@PO-7 @process @ci-only @scope-gated`
Upstream: `v1/test/e2e/certrefresh` (`TestCertificateRotation`) · Deliverable: PG-26 · Status: Scope-gated
- **Given** the common setup with `--addr https://127.0.0.1:0 --tls-cert-file --tls-private-key-file --tls-cert-refresh-period 100ms`
- **When** the certificate files are replaced with a new serial, then with an empty file, then with the original
- **Then** new connections see the new serial (polled, 10 s); the empty file keeps the previous certificate; the original returns
- **Cleanup** common

#### PAR-NET-02 Cipher suites and minimum TLS version  `@PO-7 @process @ci-only @scope-gated`
Upstream: `v1/test/e2e/tls` (`TestCipherSuites`, `TestMinTLSVersion`, `TestNotDefaultTLSVersion`) · Deliverable: PG-26 · Status: Scope-gated
- **Given** the common setup over HTTPS with `--tls-cipher-suites TLS_ECDHE_RSA_WITH_AES_256_CBC_SHA`, and separately `--min-tls-version 1.3`
- **When** clients connect with a matching cipher, an ECDSA-only cipher, TLS 1.0, 1.2 and 1.3
- **Then** results match upstream (matching cipher and allowed versions succeed; others fail the handshake)
- **And** the scenario runs on Linux only: .NET's `CipherSuitesPolicy` is not supported on Windows; on Windows the server refuses `--tls-cipher-suites` with a clear error, which this scenario also asserts
- **Cleanup** common

#### PAR-NET-03 mTLS identity with `system.authz`  `@PO-7 @process @ci-only @scope-gated`
Upstream: `v1/test/e2e/tls` (`TestAuthenticationTLS`) · Deliverable: PG-26 · Status: Scope-gated
- **Given** the common setup over HTTPS with `--authentication=tls --authorization=basic --tls-ca-cert-file`, and a `system.authz` policy allowing `CN=my-client`
- **When** clients call `/v1/data` with the `my-client` certificate, the `other` certificate, and no certificate
- **Then** 200, 401, and a transport error respectively
- **Cleanup** common

#### PAR-NET-04 Token identity with `system.authz`  `@PO-7 @process @ci-only @scope-gated`
Upstream: `TestAuthorization*`, `v1/server/identifier/token.go`, `v1/server/authorizer` · Deliverable: PG-26 · Status: Scope-gated
- **Given** the common setup with `--authentication=token --authorization=basic` and a policy allowing one token
- **When** clients call with the allowed token, another token, no token, and a path with encoded slashes
- **Then** 200, 401, 401, and upstream's handling of the encoded path; the authz input matches `v1/schemas/authorizationPolicy.json`
- **Cleanup** common

#### PAR-NET-05 Diagnostic listener exposes only health and metrics  `@PO-7 @process @ci-only @scope-gated`
Upstream: `v1/test/e2e/diagnostics` (81 sub-tests) · Deliverable: PG-26 · Status: Scope-gated
- **Given** the common setup with `--diagnostic-addr 127.0.0.1:0`
- **When** the test calls `/health` on both listeners, and every API route (`/`, `/v0/data`, `/v1/data`, `/v1/policies`, `/v1/query`, `/v1/compile`, with sub-paths) with all 9 HTTP methods on the diagnostic listener
- **Then** `/health` is 200 on both; every API call on the diagnostic listener is 404
- **Cleanup** common

#### PAR-NET-06 HTTP/2 cleartext  `@PO-7 @process @ci-only @scope-gated`
Upstream: `v1/test/e2e/h2c` (`TestH2CHTTPListeners`) · Deliverable: PG-26 · Status: Scope-gated
- **Given** the common setup with `--h2c` and a diagnostic listener
- **When** an HTTP/2 prior-knowledge client calls `/health` on both listeners
- **Then** both responses use HTTP/2
- **Cleanup** common

#### PAR-NET-07 Unix domain sockets  `@PO-7 @process @ci-only @scope-gated`
Upstream: `v1/test/e2e/h2c` (unix variants), `TestAbstractUnixSocketWithPermFlag` · Deliverable: PG-26 · Status: Scope-gated
- **Given** the common setup with `--addr unix://<temp>/opa.sock --unix-socket-perm 700`, once with `--h2c` and once without
- **When** HTTP/1.1 and HTTP/2 prior-knowledge clients call `/health` over the socket
- **Then** with h2c both work; without h2c HTTP/1.1 works and the HTTP/2-only client fails; the socket file mode is 700 (Linux)
- **Cleanup** common; delete the socket file

#### PAR-NET-08 Shutdown wait and grace periods  `@PO-7 @process @ci-only @scope-gated`
Upstream: `v1/test/e2e/shutdown` (`TestShutdownWaitPeriod`) · Deliverable: PG-26 · Status: Scope-gated
- **Given** the common setup with `--shutdown-wait-period 2 --shutdown-grace-period 1`
- **When** the test sends an interrupt and polls `/health` every 100 ms
- **Then** `/health` still answers at 1.5 s after the signal, and the process exits within 4 s
- **Cleanup** common (kill if still running)

### 2.10 `PAR-OBS`: observability *(scope-gated)*

#### PAR-OBS-01 Prometheus `/metrics`  `@PO-7 @process @ci-only @scope-gated`
Upstream: `v1/test/e2e/metrics` (`TestMetricsEndpoint`) · Deliverable: PG-27 · Status: Scope-gated
- **Given** the common setup
- **When** the test calls `PUT /v1/policies/x`, `POST /v1/data/x`, then `GET /metrics`
- **Then** `http_request_duration_seconds_count` has series with `handler="v1/policies"` and `handler="v1/data"`, `code` and `method` labels; configured buckets are used
- **Cleanup** common

#### PAR-OBS-02 Per-request metrics and instrumentation  `@PO-7 @process @ci-only @scope-gated`
Upstream: `TestRequestWithInstrumentationV1DataAPI`, `...V1CompileAPI` · Deliverable: PG-27 · Status: Scope-gated
- **Given** the common setup
- **When** the same `POST /v1/data/x?metrics&instrument` is sent twice
- **Then** both responses contain the evaluation timers and counters; the compile-stage timers appear only in the first (cold) response, and `counter_server_query_cache_hit` is 1 in the second
- **Cleanup** common

#### PAR-OBS-03 OTLP metrics export  `@PO-7 @container @ci-only @scope-gated`
Upstream: `v1/test/e2e/metricsexport` · Deliverable: PG-27 · Status: Scope-gated
- **Given** an OpenTelemetry Collector container with a file exporter, and the common setup with `metrics_export.type` `otlp/grpc` then `otlp/http`, `export_interval_ms=500`
- **When** the test sends 3 `GET /v1/data` requests
- **Then** the collector's file contains `http_request_duration_seconds` within 5 s, for each protocol
- **Cleanup** common; remove the collector container

#### PAR-OBS-04 Server and `http.send` client spans  `@PO-7 @process @ci-only @scope-gated`
Upstream: `v1/test/e2e/distributedtracing` (`TestServerSpan`, `TestClientSpan`) · Deliverable: PG-27 · Status: Scope-gated
- **Given** the common setup exporting spans over OTLP to an in-test collector on `127.0.0.1:0`, and a policy calling `http.send` to a loopback stub
- **When** the test calls `POST /v1/data`, `GET /v1/data`, `POST /v0/data` and `POST /`
- **Then** each request produces one `server` span named `<METHOD> <route>` with standard HTTP attributes, and the `http.send` call produces a `client` span whose parent is that server span
- **Cleanup** common; stop the collector and stub

#### PAR-OBS-05 Trace ids in decision logs; spans for denied requests  `@PO-7 @process @ci-only @scope-gated`
Upstream: `TestServerSpanWithDecisionLogging`, `TestServerSpanWithSystemAuthzPolicy` · Deliverable: PG-27, PG-28 · Status: Scope-gated
- **Given** PAR-OBS-04's setup plus console decision logs and a `system.authz` policy that denies one path
- **When** the test calls an allowed and a denied path
- **Then** the allowed decision's log entry has `trace_id` and `span_id` equal to the server span; the denied call still has a server span with status 401
- **Cleanup** as PAR-OBS-04

#### PAR-OBS-06 Console decision logs  `@PO-7 @process @ci-only @scope-gated`
Upstream: `v1/test/e2e/logs/console` (`TestConsoleDecisionLogWithInput`), `TestDecisionIDs` · Deliverable: PG-28 · Status: Scope-gated
- **Given** the common setup with `--set decision_logs.console=true --log-level error` and `labels.env=test`
- **When** the test sends one `POST /v1/data/x` with input
- **Then** the log has one entry of type `openpolicyagent.org/decision_logs` with `labels`, `decision_id` (also in the response), `path`, `input`, `result`, `timestamp` — logged even at level `error`
- **Cleanup** common

#### PAR-OBS-07 Remote decision logs with masking and drop  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Upstream: `v1/test/e2e/logs/remote`, `v1/plugins/logs` · Deliverable: PG-28 · Status: Scope-gated
- **Given** a loopback log service recording uploads, and the common setup with `decision_logs.service`, `reporting.trigger=manual` replaced by a short periodic delay, a `system.log.mask` policy removing `/input/password` and upserting `/input/ssn`, and a `system.log.drop` policy dropping one path
- **When** the test makes 10 decisions, 2 on the dropped path, and a compile request
- **Then** the service receives gzip-compressed batches with 8 decision events plus the compile event; masked fields are removed or replaced and listed under `erased` and `masked`
- **Cleanup** common; stop the service

#### PAR-OBS-08 File logger plugin  `@PO-7 @process @ci-only @scope-gated`
Upstream: `e2e/cli/file_logger.txtar`, `v1/plugins/logger/file` · Deliverable: PG-28 · Status: Scope-gated
- **Given** the common setup with a config enabling `file_logger` at `decisions.log`
- **When** the test makes one `true` and one `false` decision
- **Then** `decisions.log` has exactly 2 lines, one per decision
- **Cleanup** common

#### PAR-OBS-09 `rule_labels` in decision logs  `@PO-7 @process @ci-only @scope-gated`
Upstream: `e2e/cli/rule_labels_disk.txtar`, `rule_labels_file_logger.txtar`, `rule_metadata_dl.txtar` · Deliverable: PG-28 · Status: Scope-gated
- **Given** PAR-LANG-04's labelled policy, served from disk and from a bundle, with console and file logging
- **When** a request matches the labelled rule, and another hits only the default branch
- **Then** the first log entry has top-level `rule_labels` with merged package and rule labels; the second has none
- **Cleanup** common

#### PAR-OBS-10 Status reports  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Upstream: `v1/plugins/status` · Deliverable: PG-28 · Status: Scope-gated
- **Given** a loopback status service and the common setup with `status.service`, `status.console=true`, and a bundle
- **When** the bundle activates and a decision is made
- **Then** the service and console receive a status report with bundle name, revision and activation time, plugin states and metrics in upstream's shape; `GET /v1/status` returns the last report
- **Cleanup** common; stop the service

#### PAR-OBS-11 Control-plane client spans  `@PO-7 @process @ci-only @scope-gated`
Upstream: `TestControlPlaneSpans` · Deliverable: PG-27, PG-29 · Status: Scope-gated
- **Given** PAR-OBS-04's collector plus loopback discovery, bundle, status and log services with manual triggers
- **When** each plugin is triggered once
- **Then** each outbound call produces a `client` span with URL, method and status attributes
- **Cleanup** as PAR-OBS-04; stop the services

### 2.11 `PAR-CP`: control plane *(scope-gated)*

#### PAR-CP-01 Bundle download and activation  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Upstream: `e2e/cli/bundle_log.txtar`, `v1/plugins/bundle` · Deliverable: PG-29 · Status: Scope-gated
- **Given** a bundle built by `opanet build`, served by a loopback bundle service; the common setup with `services.s.url` and `bundles.b.resource`
- **When** the test polls `/health?bundles` and then requests decisions
- **Then** health becomes 200; decisions match the bundle; the JSON log has exactly one "Bundle loaded and activated successfully" entry
- **Cleanup** common; stop the service

#### PAR-CP-02 Polling, ETags and long polling  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Upstream: `v1/download` (ETag, long polling), `superseded_etag_ttl_seconds` · Deliverable: PG-29 · Status: Scope-gated
- **Given** PAR-CP-01's setup with `min_delay_seconds=1, max_delay_seconds=2`, then with `long_polling_timeout_seconds=10`
- **When** the service answers the second request with 304, then publishes a new revision
- **Then** the request carries `If-None-Match`; the 304 keeps the bundle and logs "not modified"; the new revision activates; long polling sends `Prefer: wait=10` and activates as soon as the service responds
- **Cleanup** common; stop the service

#### PAR-CP-03 OCI registry download  `@PO-7 @container @ci-only @scope-gated`
Upstream: `v1/test/e2e/oci` · Deliverable: PG-29 · Status: Scope-gated
- **Given** a `registry:2` container (pinned digest) holding a bundle pushed as an OCI artifact; the common setup with `services.r.type=oci`
- **When** the server polls twice
- **Then** the allow input returns true and the deny input false; the second poll logs the not-modified path
- **Cleanup** common; remove the registry container and its volume

#### PAR-CP-04 Bundle persistence across restarts  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Upstream: `v1/plugins/bundle` (persistence) · Deliverable: PG-29 · Status: Scope-gated
- **Given** PAR-CP-01's setup with `persist: true` and a `persistence_directory`
- **When** the bundle activates, the server stops, the bundle service is stopped, and the server starts again
- **Then** decisions are served from the persisted bundle immediately after restart
- **Cleanup** common; delete the persistence directory

#### PAR-CP-05 Downloaded bundle signature verification  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Upstream: `cmd/verification_test.go` (`TestInitRuntimeVerifiesBundleSignature`), `v1/plugins/bundle` (signing) · Deliverable: PG-29 · Status: Scope-gated
- **Given** PAR-CP-01's setup with `signing.keyid` and a public key; the service first serves a correctly signed bundle, then a tampered one
- **When** both are polled
- **Then** the first activates; the second is rejected with the digest error and the first stays active
- **Cleanup** common; stop the service

#### PAR-CP-06 Discovery  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Upstream: `v1/plugins/discovery` · Deliverable: PG-29 · Status: Scope-gated
- **Given** a loopback service serving a discovery bundle whose `decision` returns a config enabling a bundle and console decision logs
- **When** the server starts with only the discovery config, then the discovery bundle changes
- **Then** the configured bundle activates and decisions are logged; after the change the new config applies without restart
- **Cleanup** common; stop the service

#### PAR-CP-07 Service credentials  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Upstream: `v1/plugins/rest` (79 tests) · Deliverable: PG-29 · Status: Scope-gated
- **Given** a loopback bundle service that checks credentials, a loopback OAuth2 token endpoint, and loopback fakes of the AWS, GCP and Azure metadata endpoints
- **When** the server downloads the bundle with, in turn: bearer token (inline and `token_path` re-read), OAuth2 client credentials, OAuth2 JWT bearer with a test-time key, client TLS, `s3_signing` with environment credentials, `gcp_metadata`, `azure_managed_identity`
- **Then** each download succeeds with the credential presented as upstream does; client logs mask the `Authorization` header
- **Cleanup** common; stop the fakes

#### PAR-CP-08 A downloaded bundle with logical keywords  `@PO-7 @loopback-http @process @ci-only @scope-gated`
Upstream: `e2e/cli/logical_keywords_bundle.txtar` · Deliverable: PG-29 · Status: Scope-gated
- **Given** PAR-CP-01's setup serving a bundle that uses `and`, `or` and `not` with `rego_version: 1` and `import rego.v2`
- **When** the truth-table inputs are evaluated
- **Then** results equal the truth table and short-circuiting is observable through a counting `http.send` stub
- **Cleanup** common; stop the service

#### PAR-CP-09 Config file features  `@PO-7 @process @ci-only @scope-gated`
Upstream: `v1/config`, `internal/config`, `v1/runtime` config tests · Deliverable: PG-29 · Status: Scope-gated
- **Given** a config file with `${TOKEN}` substitution, an unknown key, and `--set` and `--set-file` overrides
- **When** the server starts with `TOKEN` set in its environment
- **Then** the token is substituted; the unknown key produces upstream's warning; overrides win over the file; `/v1/config` reflects the merged, redacted config
- **Cleanup** common

### 2.12 `PAR-CMP`: compile targets *(scope-gated)*

#### PAR-CMP-01 Compile API (partial evaluation over HTTP)  `@PO-7 @process @ci-only @scope-gated`
Upstream: `TestCompileV1*`, `v1/test/e2e/concurrency` (compile), `e2e/api/compile/logs_test.go` · Deliverable: PG-24, PG-30 · Status: Scope-gated
- **Given** the common setup with PAR-LANG-08's policy set and console decision logs
- **When** the test POSTs `/v1/compile` with `query`, `input`, `unknowns` and `options.disableInlining`, sequentially and from 8 concurrent tasks
- **Then** results equal the partial-eval goldens; no concurrent request errors; each compile is decision-logged with its result
- **Cleanup** common

#### PAR-CMP-02 Data filters run on real databases  `@PO-7 @container @ci-only @scope-gated`
Upstream: `e2e/api/compile/e2e_test.go` (~20 cases × 3 databases), `v1/server/compile_handler*_test.go` · Deliverable: PG-30 · Status: Scope-gated
- **Given** PostgreSQL 17, MySQL 9 and SQL Server containers seeded with the upstream fixture tables, and the common setup
- **When** `POST /v1/compile/filters/include` is sent with `Accept` for each SQL dialect and for UCAST, for each upstream case (equality, comparisons, null, exists, `startswith`/`endswith`/`contains` with escaping, `in`, `not`, conjunction, disjunction)
- **Then** the SQL runs on its database and returns exactly the expected rows; identifiers are quoted (CHG-1.19); MySQL rejects affix functions (CHG-1.23); compile metrics show cache hits on repeats
- **Cleanup** common; remove the containers and their volumes

#### PAR-CMP-03 Lucene filters on Solr  `@PO-7 @container @ci-only @scope-gated`
Upstream: `e2e/api/compile/solr_test.go` (~18 cases) · Deliverable: PG-30 · Status: Scope-gated
- **Given** a Solr container with the upstream core and documents
- **When** each case requests `application/vnd.opa.lucene.solr+json`
- **Then** the query returns exactly the expected documents, including negation with missing fields, multi-valued fields and escaping
- **Cleanup** common; remove the container

#### PAR-CMP-04 IR / plan output  `@PO-8 @in-process @golden @scope-gated`
Upstream: `cmd/build_test.go` (plan), `e2e/proto/plan_test.go` · Deliverable: PG-32 · Status: Scope-gated (PD-4 recommends never lifting)
- **Given** the corpus and the plan goldens
- **When** OpaNet plans each case
- **Then** the plan JSON equals the golden and round-trips through the protobuf form
- **Cleanup** none

#### PAR-CMP-05 Wasm target  `@PO-8 @process @ci-only @scope-gated`
Upstream: `internal/wasm/sdk/test/e2e`, `v1/test/wasm`, `v1/test/e2e/wasm/authz`, `cmd/eval_wasmtarget_test.go` · Deliverable: PG-32 · Status: Scope-gated (PD-4 recommends never lifting)
- **Given** a Wasm build of the corpus policies
- **When** they are evaluated through the Wasm target
- **Then** results equal the corpus expectations
- **Cleanup** delete build outputs

### 2.13 `PAR-STO`: storage *(scope-gated)*

#### PAR-STO-01 Disk store  `@PO-7 @process @ci-only @scope-gated`
Upstream: `v1/storage/disk`, `v1/test/e2e/concurrency` (disk variant), `bench_disk` variants · Deliverable: PG-31 · Status: Scope-gated
- **Given** the common setup with `--set storage.disk.directory=<temp>/store --set storage.disk.auto_create=true` and partitions `/users/*`
- **When** data is written, the server restarts, and PAR-SRV-10's concurrency load runs
- **Then** data survives the restart; partitioned reads and writes behave as upstream; the concurrency run has no errors
- **Cleanup** common; delete the store directory

## 3. Coverage vote

Not every scenario on this page and in [catalog-scenarios.md](../test-scenarios/catalog-scenarios.md) should be built.
This section is the ballot. Each scenario has a **recommendation** derived from decisions already recorded (D6, PD-3,
PD-4, NG-8, the tech-spec goals) and a place for votes. Only scenarios whose **Result** is *Cover* form the acceptance
set that deliverables must pass; everything else stays documented but unbuilt.

### 3.1 How to vote

| Verdict | Meaning |
| --- | --- |
| **Cover** | In the acceptance set. Its deliverable is not done until the scenario is Accepted. |
| **Defer** | Valid, but not in the next plan. Kept as written; re-balloted at the next triage. |
| **Merge** | Duplicate of another scenario. Its extra assertions move into the target; the id is retired. |
| **Out** | Excluded by a recorded decision. A per-scenario vote cannot bring it back; only changing the decision can (the area vote in §3.2 for D6, or a change to NG-8 / PD-4). |

1. **Who votes.** OpaNet maintainers and the owners named in `testdata/opa-1.23.0/exclusions.json` (one vote each).
2. **How.** In a pull request, add your handle to the **Votes** cell: `+handle` agrees with the recommendation,
   `-handle:Cover`, `-handle:Defer`, `-handle:Merge` or `-handle:Out` proposes another verdict. One PR per voter keeps
   the history readable.
3. **Counting.** When the vote closes, the owner of this page fills **Result** with the verdict that has the most
   votes; a tie keeps the recommendation. Rows nobody voted on take the recommendation.
4. **Effect.** A *Cover* result keeps the scenario's status (Authored); *Defer* and *Out* results set the scenario's
   status to `Deferred` or `Out` on its own page and its feature-file tag to `@deferred` or `@out`; *Merge* retires the
   id. PAR-TRC-01 checks that every scenario's status agrees with its Result here.
5. **Re-vote.** Deferred rows are re-balloted at each triage (at the latest when a stage in
   [feature-parity.md §4.3](feature-parity.md#43-stages-order-and-dependencies) exits).

Vote opens: ____ · Vote closes: ____ · Page owner: ____

### 3.2 Area ballot for the excluded areas (D6 / PD-3)

130 scenarios belong to areas that decision D6 excludes. They are decided **per area**, not per scenario: lifting an
area moves all its scenarios to *Cover* (subject to a normal per-scenario review afterwards); keeping it out leaves them
*Out*.

| Area | Scope | Deliverables | Scenarios | Recommendation | Votes | Result |
| --- | --- | --- | ---: | --- | --- | --- |
| A1 | Partial evaluation, Compile API and data filters | PG-24, PG-30 | 7 | Lift next (PD-4): unlocks `eval -p`, `build -O`, the Compile API; engine work that fits the library | | |
| A2 | OPA server: REST API, transport and security, server storage and SDK | PG-25, PG-26 | 36 | Keep out until an embedder needs a sidecar; the designer host is not a substitute | | |
| A3 | Observability, decision logs and status of the server | PG-27, PG-28 | 32 | Keep out; depends on A2 | | |
| A4 | Control plane: bundle download, discovery, credentials, config | PG-29 | 33 | Keep out; depends on A2 | | |
| A5 | Disk store | PG-31 | 6 | Keep out; depends on A2 | | |
| A6 | Wasm and IR/plan targets | PG-32 | 11 | Never (PD-4): OpaNet is itself the alternative evaluator | | |
| A7 | Server packaging and the REPL | PG-41, PG-42 | 5 | Keep out; depends on A2 | | |

Scenarios in each area:

- **A1** (7): PAR-CLI-22, PAR-CMP-01, PAR-CMP-02, PAR-CMP-03, PAR-CMP-06, PAR-CMP-07, PAR-LANG-08
- **A2** (36): PAR-INT-20, PAR-NET-01, PAR-NET-02, PAR-NET-03, PAR-NET-04, PAR-NET-05, PAR-NET-06, PAR-NET-07, PAR-NET-08, PAR-NET-09, PAR-NET-10, PAR-NET-11, PAR-NET-12, PAR-NET-13, PAR-SRV-01, PAR-SRV-02, PAR-SRV-03, PAR-SRV-04, PAR-SRV-05, PAR-SRV-06, PAR-SRV-07, PAR-SRV-08, PAR-SRV-09, PAR-SRV-10, PAR-SRV-11, PAR-SRV-12, PAR-SRV-14, PAR-SRV-15, PAR-SRV-16, PAR-SRV-17, PAR-SRV-18, PAR-SRV-19, PAR-SRV-20, PAR-SRV-21, PAR-SRV-22, PAR-STO-06
- **A3** (32): PAR-EMB-02, PAR-EXT-01, PAR-EXT-02, PAR-EXT-03, PAR-EXT-04, PAR-EXT-05, PAR-OBS-01, PAR-OBS-02, PAR-OBS-03, PAR-OBS-04, PAR-OBS-05, PAR-OBS-06, PAR-OBS-07, PAR-OBS-08, PAR-OBS-09, PAR-OBS-10, PAR-OBS-12, PAR-OBS-13, PAR-OBS-14, PAR-OBS-16, PAR-OBS-17, PAR-OBS-18, PAR-OBS-21, PAR-OBS-22, PAR-OBS-24, PAR-OBS-25, PAR-OBS-27, PAR-PERF-03, PAR-REL-01, PAR-REL-02, PAR-REL-03, PAR-SRV-13
- **A4** (33): PAR-CP-01, PAR-CP-02, PAR-CP-03, PAR-CP-04, PAR-CP-05, PAR-CP-06, PAR-CP-07, PAR-CP-08, PAR-CP-09, PAR-CP-10, PAR-CP-11, PAR-CP-12, PAR-CP-13, PAR-CP-14, PAR-CP-15, PAR-CP-16, PAR-CP-17, PAR-CP-18, PAR-CP-19, PAR-CP-20, PAR-CP-21, PAR-CP-22, PAR-CP-23, PAR-CP-24, PAR-EXT-06, PAR-OBS-11, PAR-OBS-15, PAR-OBS-19, PAR-OBS-20, PAR-OBS-23, PAR-PERF-23, PAR-SRV-23, PAR-STO-07
- **A5** (6): PAR-EXT-07, PAR-PERF-04, PAR-STO-01, PAR-STO-09, PAR-STO-10, PAR-STO-11
- **A6** (11): PAR-CLI-23, PAR-CMP-04, PAR-CMP-05, PAR-CMP-08, PAR-CMP-09, PAR-CMP-10, PAR-CMP-11, PAR-CMP-12, PAR-CMP-13, PAR-PERF-05, PAR-PERF-10
- **A7** (5): PAR-CLI-25, PAR-DEP-02, PAR-DEP-03, PAR-DEP-04, PAR-INT-07

### 3.3 Scenario ballot

The 204 scenarios outside the excluded areas. Recommended: **129 Cover**, 44 Defer,
11 Merge, 20 Out (NG-8). "Page" says where the scenario is defined: **U** this page, **C**
[catalog-scenarios.md](../test-scenarios/catalog-scenarios.md).

| Track | Cover | Defer | Merge | Out |
| --- | ---: | ---: | ---: | ---: |
| Traceability (`PAR-TRC`) | 2 | 0 | 0 | 0 |
| Engine and corpus (`PAR-ENG`) | 8 | 0 | 1 | 0 |
| Builtins (`PAR-BI`) | 20 | 0 | 0 | 0 |
| Language and compiler (`PAR-LANG`) | 15 | 0 | 1 | 0 |
| Embedding API (`PAR-EMB`) | 8 | 1 | 3 | 0 |
| Command line (`PAR-CLI`) | 18 | 5 | 1 | 0 |
| Policy test runner (`PAR-TST`) | 5 | 0 | 0 | 0 |
| Bundles (`PAR-BND`) | 12 | 0 | 1 | 0 |
| Security (`PAR-SEC`) | 10 | 0 | 0 | 0 |
| Concurrency (`PAR-CON`) | 3 | 0 | 4 | 0 |
| Storage (`PAR-STO`) | 3 | 2 | 0 | 0 |
| Reliability (`PAR-REL`) | 8 | 4 | 0 | 0 |
| Designer host (`PAR-DES`) | 4 | 3 | 0 | 0 |
| Engine telemetry (`PAR-OBS`) | 0 | 2 | 0 | 0 |
| Fuzz and regression (`PAR-FUZZ`) | 8 | 5 | 0 | 0 |
| Compatibility (`PAR-COMPAT`) | 2 | 2 | 0 | 0 |
| Extensibility (`PAR-EXT`) | 1 | 1 | 0 | 0 |
| Packaging and deployment (`PAR-DEP`) | 0 | 1 | 0 | 0 |
| Integration samples (`PAR-INT`) | 2 | 17 | 0 | 0 |
| Performance (informational) (`PAR-PERF`) | 0 | 1 | 0 | 20 |

#### Traceability (`PAR-TRC`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-TRC-01 | U | Every upstream feature and suite is mapped | **Cover** | PO-9 traceability | | |
| PAR-TRC-02 | U | Existing story scenarios are traceable by id | **Cover** | PO-9 traceability | | |

#### Engine and corpus (`PAR-ENG`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-ENG-01 | U | Every v1 conformance case passes | **Cover** | PO-1 conformance | | |
| PAR-ENG-02 | U | The conformance report names every missing builtin per case | **Cover** | PO-1 conformance | | |
| PAR-ENG-03 | U | Upstream compile-error cases give OPA's errors | **Cover** | PO-1 conformance | | |
| PAR-ENG-04 | U | The scheduler policy keeps 20-digit decimal precision | **Cover** | PO-1 conformance | | |
| PAR-ENG-05 | U | The REST-authz workload decides correctly in-process | **Cover** | PO-1 conformance | | |
| PAR-ENG-06 | U | The five engine follow-ups are fixed and exclusions are empty | **Cover** | PO-1 conformance | | |
| PAR-ENG-07 | C | Large and deeply nested input documents evaluate correctly | **Cover** | PO-1 conformance | | |
| PAR-ENG-08 | C | Indexing and early exit never change a decision | **Cover** | PO-1 conformance | | |
| PAR-ENG-09 | C | A failing builtin inside a rule leaves the rest of the decision intact | **Merge** | Duplicate of PAR-BI-20; fold its extra assertions there | | |

#### Builtins (`PAR-BI`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-BI-01 | U | The default profile is the full upstream profile | **Cover** | PO-2 builtins | | |
| PAR-BI-02 | U | Strings and encoding builtins | **Cover** | PO-2 builtins | | |
| PAR-BI-03 | U | Object, JSON, array, bits and number builtins | **Cover** | PO-2 builtins | | |
| PAR-BI-04 | U | Regex and glob builtins follow RE2 and stay linear-time | **Cover** | PO-2 builtins | | |
| PAR-BI-05 | U | Glob, prefix and suffix rule indexing narrow candidates | **Cover** | PO-2 builtins | | |
| PAR-BI-06 | U | Semver, units, URI, UUID parse, graph and `rego.parse_module` | **Cover** | PO-2 builtins | | |
| PAR-BI-07 | U | Time builtins use the injected clock | **Cover** | PO-2 builtins | | |
| PAR-BI-08 | U | Crypto builtins | **Cover** | PO-2 builtins | | |
| PAR-BI-09 | U | JWT verify, decode and sign | **Cover** | PO-2 builtins | | |
| PAR-BI-10 | U | Network builtins with a fake resolver | **Cover** | PO-2 builtins | | |
| PAR-BI-11 | U | `http.send` with a stub handler | **Cover** | PO-2 builtins | | |
| PAR-BI-12 | U | `http.send` over a real loopback server, including `force_cache` | **Cover** | PO-2 builtins | | |
| PAR-BI-13 | U | GraphQL, JSON Schema and `opa.runtime` | **Cover** | PO-2 builtins | | |
| PAR-BI-14 | U | Nondeterministic builtins are seeded and recorded | **Cover** | PO-2 builtins | | |
| PAR-BI-15 | U | AWS request signing | **Cover** | PO-2 builtins | | |
| PAR-BI-16 | U | The designer blocks network builtins unless allowed | **Cover** | PO-2 builtins | | |
| PAR-BI-17 | C | `http.send` returns the endpoint's status, body and headers | **Cover** | PO-2 builtins | | |
| PAR-BI-18 | C | `rand.intn` keeps its range contract | **Cover** | PO-2 builtins | | |
| PAR-BI-19 | C | `trace()` notes appear only when tracing is on | **Cover** | PO-2 builtins | | |
| PAR-BI-20 | C | A failing builtin is undefined by default and an error in strict mode | **Cover** | PO-2 builtins | | |

#### Language and compiler (`PAR-LANG`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-LANG-01 | U | `print()` reaches the embedder, the CLI and the designer | **Cover** | PO-3 language and compile-error parity (C-9) | | |
| PAR-LANG-02 | U | Strict mode is a compiler option with upstream's errors | **Cover** | PO-3 language and compile-error parity (C-9) | | |
| PAR-LANG-03 | U | `rego.metadata.rule()` and `rego.metadata.chain()` | **Cover** | PO-3 language and compile-error parity (C-9) | | |
| PAR-LANG-04 | U | Rule `labels` annotations are parsed and exposed | **Cover** | PO-3 language and compile-error parity (C-9) | | |
| PAR-LANG-05 | U | Inter-query caches survive across evaluations | **Cover** | PO-3 language and compile-error parity (C-9) | | |
| PAR-LANG-06 | U | Custom builtins are declared without a capabilities file; unsafe builtins are rejected | **Cover** | PO-3 language and compile-error parity (C-9) | | |
| PAR-LANG-07 | U | Upstream language additions after the pin are tracked | **Cover** | PO-3 language and compile-error parity (C-9) | | |
| PAR-LANG-09 | C | Precedence, non-string object keys and comprehension scoping match `opa eval` | **Cover** | PO-3 language and compile-error parity (C-9) | | |
| PAR-LANG-10 | C | Empty files, syntax errors and malformed metadata are reported exactly as `opa parse` reports them | **Cover** | PO-3 language and compile-error parity (C-9) | | |
| PAR-LANG-11 | C | Rego v1 grammar rules: bare keywords and v0-style rule bodies are rejected at both baselines | **Cover** | PO-3 language and compile-error parity (C-9) | | |
| PAR-LANG-12 | C | Dependency cycles through functions, packages, imports and general ref heads are rejected as upstream | **Cover** | PO-3 language and compile-error parity (C-9) | | |
| PAR-LANG-13 | C | Conflicting rule definitions are rejected at compile time | **Cover** | PO-3 language and compile-error parity (C-9) | | |
| PAR-LANG-14 | C | Builtin and function arguments are type- and arity-checked at compile time | **Cover** | PO-3 language and compile-error parity (C-9) | | |
| PAR-LANG-15 | C | Package paths that collide with rules are rejected | **Cover** | PO-3 language and compile-error parity (C-9) | | |
| PAR-LANG-16 | C | Comprehension indexes are built for the same comprehensions and keys as upstream | **Cover** | PO-3 language and compile-error parity (C-9) | | |
| PAR-LANG-17 | C | Indexing and early exit never change evaluation results | **Merge** | Duplicate of PAR-ENG-08; fold its extra assertions there | | |

#### Embedding API (`PAR-EMB`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-EMB-01 | U | Every `v1/rego` option has a facade equivalent or a documented N/A | **Cover** | PO-6 embedding contract | | |
| PAR-EMB-03 | C | Absent, null and empty input are three different documents | **Cover** | PO-6 embedding contract | | |
| PAR-EMB-04 | C | A cancellation token stops evaluation with `eval_cancel_error` | **Cover** | PO-6 embedding contract | | |
| PAR-EMB-05 | C | An expired cache entry is refetched and the new value is used | **Merge** | Duplicate of PAR-LANG-05; fold its extra assertions there | | |
| PAR-EMB-06 | C | A failed engine rebuild never replaces the engine that is serving | **Cover** | PO-6 embedding contract | | |
| PAR-EMB-07 | C | Updated data is used by the next engine, never by an existing one | **Cover** | PO-6 embedding contract | | |
| PAR-EMB-08 | C | `AddData` mounts, merges and rejects conflicting base documents | **Cover** | PO-6 embedding contract | | |
| PAR-EMB-10 | C | Separately configured engines are isolated; reconfiguring means building a new engine | **Merge** | Duplicate of PAR-SEC-08; fold its extra assertions there | | |
| PAR-EMB-11 | C | An engine leaves nothing running or reachable after use | **Cover** | PO-6 embedding contract | | |
| PAR-EMB-12 | C | Swapping engines under load is atomic, forward and back | **Cover** | PO-6 embedding contract | | |
| PAR-EMB-13 | C | The public .NET API stays backward compatible between releases | **Defer** | API baseline matters once packages are published (publishing is gated off) | | |
| PAR-EMB-14 | C | Policies are upgraded and rolled back by rebuilding the engine, without touching in-flight evaluations | **Merge** | Duplicate of PAR-EMB-12; fold its extra assertions there | | |

#### Command line (`PAR-CLI`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-CLI-01 | U | `eval` input flags | **Cover** | PO-4 CLI parity | | |
| PAR-CLI-02 | U | `eval` output formats | **Cover** | PO-4 CLI parity | | |
| PAR-CLI-03 | U | `eval --explain` traces | **Cover** | PO-4 CLI parity | | |
| PAR-CLI-04 | U | `eval --metrics`, `--instrument` and `--profile` | **Cover** | PO-4 CLI parity | | |
| PAR-CLI-05 | U | `eval` strictness, builtin errors, capabilities and timeout | **Cover** | PO-4 CLI parity | | |
| PAR-CLI-06 | U | `fmt` flag parity | **Cover** | PO-4 CLI parity | | |
| PAR-CLI-07 | U | `parse` formats and `--json-include` | **Cover** | PO-4 CLI parity | | |
| PAR-CLI-08 | U | `check` remaining flags | **Cover** | PO-4 CLI parity | | |
| PAR-CLI-09 | U | `opanet test` runs Rego tests | **Cover** | PO-4 CLI parity | | |
| PAR-CLI-10 | U | Coverage in `test` and `eval` | **Cover** | PO-4 CLI parity | | |
| PAR-CLI-11 | U | Benchmarks: `opanet bench` and `test --bench` | **Defer** | P3 convenience: `bench` is informational under NG-8 | | |
| PAR-CLI-12 | U | `test --watch` re-runs on change | **Defer** | P3 convenience (watch mode) | | |
| PAR-CLI-13 | U | `opanet capabilities` | **Cover** | PO-4 CLI parity | | |
| PAR-CLI-14 | U | `opanet version` | **Cover** | PO-4 CLI parity | | |
| PAR-CLI-15 | U | `opanet deps` | **Cover** | PO-4 CLI parity | | |
| PAR-CLI-16 | U | `opanet inspect` | **Cover** | PO-4 CLI parity | | |
| PAR-CLI-17 | U | Real-binary smoke with the packed tool | **Cover** | PO-4 CLI parity | | |
| PAR-CLI-18 | U | `opanet exec` over input files | **Defer** | P3: `exec` mainly serves agent workflows | | |
| PAR-CLI-19 | U | `OPANET_*` environment variables set flags | **Defer** | P3 convenience (env-var flags) | | |
| PAR-CLI-20 | U | Find-definition and package move | **Defer** | Waits for LSP definition/rename follow-on | | |
| PAR-CLI-21 | U | Rego-version matrix across commands | **Cover** | PO-4 CLI parity | | |
| PAR-CLI-24 | C | A malformed input file is rejected before evaluation | **Cover** | PO-4 CLI parity | | |
| PAR-CLI-26 | C | `eval -d` loads a nested directory of Rego, JSON and YAML | **Cover** | PO-4 CLI parity | | |
| PAR-CLI-27 | C | YAML and JSON data and input files are interchangeable on the CLI | **Merge** | Duplicate of PAR-CLI-26; fold its extra assertions there | | |

#### Policy test runner (`PAR-TST`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-TST-01 | C | A test whose body is undefined fails | **Cover** | PO-4 `opanet test` | | |
| PAR-TST-02 | C | Tests read fixture data files and run from bundles | **Cover** | PO-4 `opanet test` | | |
| PAR-TST-03 | C | Tests mock input, data, builtins and user functions with `with` | **Cover** | PO-4 `opanet test` | | |
| PAR-TST-04 | C | A test that runs past `--timeout` is reported as an error | **Cover** | PO-4 `opanet test` | | |
| PAR-TST-05 | C | Tests are isolated from each other | **Cover** | PO-4 `opanet test` | | |

#### Bundles (`PAR-BND`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-BND-01 | U | Sign, then verify | **Cover** | PO-5 bundles | | |
| PAR-BND-02 | U | Build-time signing and verification options | **Cover** | PO-5 bundles | | |
| PAR-BND-03 | U | Signature file rules from OPA 1.21.3 and 1.22 | **Cover** | PO-5 bundles | | |
| PAR-BND-04 | U | Delta bundles | **Cover** | PO-5 bundles | | |
| PAR-BND-05 | U | Bundle root and `generated` manifests (OPA 1.23) | **Cover** | PO-5 bundles | | |
| PAR-BND-06 | U | `build` options | **Cover** | PO-5 bundles | | |
| PAR-BND-07 | U | `build --capabilities` rejects unsupported features | **Cover** | PO-5 bundles | | |
| PAR-BND-08 | C | Independent bundles coexist; overlapping roots are rejected | **Cover** | PO-5 bundles | | |
| PAR-BND-09 | C | Malformed manifests, corrupt archives and invalid Rego are rejected without touching a built engine | **Cover** | PO-5 bundles | | |
| PAR-BND-10 | C | A rejected delta bundle leaves the base data unchanged | **Cover** | PO-5 bundles | | |
| PAR-BND-11 | C | Signing key rotation by key id | **Cover** | PO-5 bundles | | |
| PAR-BND-12 | C | A bundle archive cannot load or write files outside its root | **Merge** | Duplicate of PAR-SEC-01; fold its extra assertions there | | |
| PAR-BND-13 | C | Every engine that loads the same bundle makes the same decisions | **Cover** | PO-5 bundles | | |

#### Security (`PAR-SEC`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-SEC-01 | C | Archive entries cannot reach outside the bundle | **Cover** | Security of shipped surfaces (C-60 to C-63) | | |
| PAR-SEC-02 | C | The designer host accepts requests only from pages it served | **Cover** | Security of shipped surfaces (C-60 to C-63) | | |
| PAR-SEC-03 | C | `http.send` validates the server certificate | **Cover** | Security of shipped surfaces (C-60 to C-63) | | |
| PAR-SEC-04 | C | `http.send` honours the capabilities `allow_net` list | **Cover** | Security of shipped surfaces (C-60 to C-63) | | |
| PAR-SEC-05 | C | Untrusted input cannot change policy semantics | **Cover** | Security of shipped surfaces (C-60 to C-63) | | |
| PAR-SEC-06 | C | Deep JSON and CPU-bound evaluations are bounded | **Cover** | Security of shipped surfaces (C-60 to C-63) | | |
| PAR-SEC-07 | C | An embedding integration denies on every outcome except `true` | **Cover** | Security of shipped surfaces (C-60 to C-63) | | |
| PAR-SEC-08 | C | Engines and designer workspaces do not see each other's data | **Cover** | Security of shipped surfaces (C-60 to C-63) | | |
| PAR-SEC-09 | C | Dependencies are audited for known vulnerabilities in CI | **Cover** | Security of shipped surfaces (C-60 to C-63) | | |
| PAR-SEC-10 | C | Designer host request-body fuzz never yields 500 and never escapes the workspace | **Cover** | Security of shipped surfaces (C-60 to C-63) | | |

#### Concurrency (`PAR-CON`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-CON-01 | C | Swapping the engine under load never mixes two policy versions | **Merge** | Duplicate of PAR-EMB-12; fold its extra assertions there | | |
| PAR-CON-02 | C | A new bundle revision becomes visible atomically to concurrent queries | **Cover** | Thread safety of the shipped engine (E2E-P4-05) | | |
| PAR-CON-03 | C | Many queries prepared and evaluated in parallel never see another call's input | **Cover** | Thread safety of the shipped engine (E2E-P4-05) | | |
| PAR-CON-04 | C | Swapping engines during evaluation never mixes policy and data | **Merge** | Duplicate of PAR-EMB-12; fold its extra assertions there | | |
| PAR-CON-05 | C | The inter-query cache is safe under parallel evaluations | **Cover** | Thread safety of the shipped engine (E2E-P4-05) | | |
| PAR-CON-06 | C | Write-lock contention and a stuck writer surface as timeouts, never a hang | **Merge** | Duplicate of PAR-STO-05; fold its extra assertions there | | |
| PAR-CON-07 | C | Evaluations leave no threads or tasks behind | **Merge** | Duplicate of PAR-EMB-11; fold its extra assertions there | | |

#### Storage (`PAR-STO`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-STO-02 | C | A large data document loads and is queryable | **Cover** | Shipped `InMemoryStore` behavior | | |
| PAR-STO-03 | C | Aborted writes vanish and commits are all-or-nothing | **Cover** | Shipped `InMemoryStore` behavior | | |
| PAR-STO-04 | C | Many readers and serialized writers lose no update | **Defer** | Store write API has no product caller yet beyond the engine build | | |
| PAR-STO-05 | C | Waiting for the write lock can time out or be cancelled | **Cover** | Shipped `InMemoryStore` behavior | | |
| PAR-STO-08 | C | A large store keeps old snapshots intact and shares unchanged data | **Defer** | Same as STO-04 | | |

#### Reliability (`PAR-REL`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-REL-04 | C | A failed build or bundle read releases files and records the failure | **Cover** | Correct failure behavior of shipped code | | |
| PAR-REL-05 | C | The designer host survives a kill and a graceful restart without losing saved files | **Defer** | Host hardening beyond the current runbook (PG-38) | | |
| PAR-REL-06 | C | Transient DNS and network failures are reported and not remembered | **Cover** | Correct failure behavior of shipped code | | |
| PAR-REL-07 | C | Network-free decisions are untouched by a partition; network builtins fail as strictness says | **Cover** | Correct failure behavior of shipped code | | |
| PAR-REL-08 | C | Deadlines bound slow outbound calls | **Cover** | Correct failure behavior of shipped code | | |
| PAR-REL-09 | C | HTTP 429 and 5xx answers are values, are not cached, and only transport errors are retried | **Cover** | Correct failure behavior of shipped code | | |
| PAR-REL-10 | C | File-system write failures are explicit and leave existing files intact | **Defer** | Host hardening beyond the current runbook | | |
| PAR-REL-11 | C | Memory exhaustion fails closed | **Defer** | Needs a constrained CI runner; low value now | | |
| PAR-REL-12 | C | `http.send` rejects expired and not-yet-valid server certificates | **Cover** | Correct failure behavior of shipped code | | |
| PAR-REL-13 | C | Wall-clock jumps change time builtins but not deadlines | **Cover** | Correct failure behavior of shipped code | | |
| PAR-REL-14 | C | A cancellation storm leaves no work running | **Cover** | Correct failure behavior of shipped code | | |
| PAR-REL-15 | C | An unreachable OTLP collector does not affect the designer host | **Defer** | Only matters with PAR-DES-07 | | |

#### Designer host (`PAR-DES`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-DES-01 | C | Workspace policy lifecycle in the designer host drives the decision | **Cover** | Designer host contract (runbook, C-63) | | |
| PAR-DES-02 | C | The designer host cancels an evaluation when the client disconnects | **Cover** | Designer host contract (runbook, C-63) | | |
| PAR-DES-03 | C | The designer host's `/healthz` reports liveness while busy or degraded | **Cover** | Designer host contract (runbook, C-63) | | |
| PAR-DES-04 | C | Designer host configuration is validated at startup and on live reload | **Defer** | Product change (PG-38) not yet planned | | |
| PAR-DES-05 | C | The designer host writes structured JSON logs and honours log levels | **Defer** | Host hardening; logs are not a contract yet | | |
| PAR-DES-06 | C | `http.server` spans of `/api/v1/eval` carry route and status for the error-rate SLI | **Cover** | Designer host contract (runbook, C-63) | | |
| PAR-DES-07 | C | The designer host exports traces and metrics over OTLP | **Defer** | OTLP export from the host is optional today | | |

#### Engine telemetry (`PAR-OBS`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-OBS-26 | C | `http.send` propagates the evaluation's trace context | **Defer** | Trace propagation is a nice-to-have for `http.send` | | |
| PAR-OBS-28 | C | Telemetry tags stay bounded under many distinct requests | **Defer** | Revisit with PAR-DES-07 | | |

#### Fuzz and regression (`PAR-FUZZ`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-FUZZ-01 | C | Parser fuzz: mutated modules never throw and stay lossless | **Cover** | Hostile input to shipped parsers (G10-safe, seeded) | | |
| PAR-FUZZ-02 | C | Compiler fuzz: generated modules compile or fail only with OPA compile error codes | **Cover** | Hostile input to shipped parsers (G10-safe, seeded) | | |
| PAR-FUZZ-03 | C | Evaluator fuzz: generated queries terminate, are deterministic and fail only with OPA evaluation codes | **Cover** | Hostile input to shipped parsers (G10-safe, seeded) | | |
| PAR-FUZZ-04 | C | JSON and YAML readers: malformed input gives a typed error, valid input stays exact | **Cover** | Hostile input to shipped parsers (G10-safe, seeded) | | |
| PAR-FUZZ-05 | C | Bundle archive and manifest fuzz: a typed error, never a crash or a path escape | **Cover** | Hostile input to shipped parsers (G10-safe, seeded) | | |
| PAR-FUZZ-06 | C | Regex builtin fuzz: RE2 translation is total and linear-time | **Cover** | Hostile input to shipped parsers (G10-safe, seeded) | | |
| PAR-FUZZ-07 | C | JWT and crypto parser fuzz: malformed tokens, keys and certificates never verify and never crash | **Cover** | Hostile input to shipped parsers (G10-safe, seeded) | | |
| PAR-FUZZ-08 | C | JSON Patch fuzz: `json.patch` is total and consistent with upstream | **Defer** | Lower-risk fuzz target | | |
| PAR-FUZZ-09 | C | Schema fuzz: random JSON Schemas never crash type checking and never fetch remotely | **Defer** | Lower-risk fuzz target | | |
| PAR-FUZZ-10 | C | Data path fuzz: unusual keys mount and read back exactly | **Defer** | Lower-risk fuzz target | | |
| PAR-FUZZ-11 | C | Capabilities and designer options fuzz: invalid configuration fails with a named field | **Defer** | Lower-risk fuzz target | | |
| PAR-FUZZ-12 | C | Every fuzz target replays its saved crash inputs on the gate | **Cover** | Hostile input to shipped parsers (G10-safe, seeded) | | |
| PAR-FUZZ-13 | C | Generated programs agree with `opa` 1.23.0, and an upstream re-sync reports behavior changes | **Defer** | Needs `opa` binary off-gate; run at re-sync instead | | |

#### Compatibility (`PAR-COMPAT`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-COMPAT-01 | C | The gate and the corpus give the same results on linux-arm64 and macOS | **Defer** | Extra CI platforms cost runner time; no user has asked | | |
| PAR-COMPAT-02 | C | Bundles built by `opa build` 1.23.0 load and decide as `opa` decides; v0 bundles are refused | **Cover** | Upstream interoperability | | |
| PAR-COMPAT-03 | C | Capabilities files from earlier OPA versions constrain compilation as `opa` does | **Defer** | Older capabilities files: low demand | | |
| PAR-COMPAT-04 | C | Paths behave the same on Windows and Linux | **Cover** | Upstream interoperability | | |

#### Extensibility (`PAR-EXT`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-EXT-08 | C | A new builtin is added through a plug-in package and a capabilities file | **Cover** | Builtin plug-in contract (E2E-P4-15) | | |
| PAR-EXT-09 | C | A custom builtin is called safely from concurrent evaluations | **Defer** | Covered in spirit by PAR-CON-03 once custom builtins land | | |

#### Packaging and deployment (`PAR-DEP`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-DEP-01 | C | The `opanet` tool installs, upgrades, rolls back and uninstalls from a local feed | **Defer** | E2E-P9-10 already proves offline install; lifecycle matters after publication | | |

#### Integration samples (`PAR-INT`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-INT-01 | C | Compliant Pods are admitted and noncompliant Pods are denied with an AdmissionReview response | **Cover** | Representative integration sample | | |
| PAR-INT-02 | C | Pod security rules | **Defer** | Sample fixtures, not product behavior; two representatives are kept | | |
| PAR-INT-03 | C | Image rules | **Defer** | Sample fixtures, not product behavior; two representatives are kept | | |
| PAR-INT-04 | C | Metadata, namespace and service-account rules | **Defer** | Sample fixtures, not product behavior; two representatives are kept | | |
| PAR-INT-05 | C | Rules for RBAC, networking, storage, workloads and custom resources | **Defer** | Sample fixtures, not product behavior; two representatives are kept | | |
| PAR-INT-06 | C | Updates, deletions and dry-run requests | **Defer** | Sample fixtures, not product behavior; two representatives are kept | | |
| PAR-INT-08 | C | Existing noncompliant resources are found from replicated data | **Defer** | Sample fixtures, not product behavior; two representatives are kept | | |
| PAR-INT-09 | C | Role, group, attribute and ownership decisions | **Cover** | Representative integration sample | | |
| PAR-INT-10 | C | Inherited roles and relationship-based access | **Defer** | Sample fixtures, not product behavior; two representatives are kept | | |
| PAR-INT-11 | C | Deny precedence, default deny and missing or unknown identity | **Defer** | Sample fixtures, not product behavior; two representatives are kept | | |
| PAR-INT-12 | C | Tenant isolation for single requests and row selection | **Defer** | Sample fixtures, not product behavior; two representatives are kept | | |
| PAR-INT-13 | C | Resource-level ACLs and field-level redaction | **Defer** | Sample fixtures, not product behavior; two representatives are kept | | |
| PAR-INT-14 | C | Time windows, temporary grants and expiry use the injected clock | **Defer** | Sample fixtures, not product behavior; two representatives are kept | | |
| PAR-INT-15 | C | Location, device posture and service identity | **Defer** | Sample fixtures, not product behavior; two representatives are kept | | |
| PAR-INT-16 | C | Source-address rules with CIDR ranges | **Defer** | Sample fixtures, not product behavior; two representatives are kept | | |
| PAR-INT-17 | C | Decisions from verified JWT claims | **Defer** | Sample fixtures, not product behavior; two representatives are kept | | |
| PAR-INT-18 | C | Revoking a permission takes effect on the next engine build | **Defer** | Sample fixtures, not product behavior; two representatives are kept | | |
| PAR-INT-19 | C | Entitlements fetched from an external service | **Defer** | Sample fixtures, not product behavior; two representatives are kept | | |
| PAR-INT-21 | C | Configuration-as-code checks for Terraform plans, deployments and cloud resources | **Defer** | Sample fixtures, not product behavior; two representatives are kept | | |

#### Performance (informational) (`PAR-PERF`)

| Id | Page | Scenario | Recommendation | Basis | Votes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PAR-PERF-01 | C | Very large modules parse, lower and round-trip correctly; parse time is measured only | **Defer** | Correctness of huge modules is covered by fuzz; timing is NG-8 | | |
| PAR-PERF-02 | C | Reading and building a large bundle (informational) | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-06 | C | Under CPU saturation decisions stay correct; latency is recorded, not judged | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-07 | C | Seven-day designer host soak | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-08 | C | Baseline benchmarks report percentiles, throughput and allocations | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-09 | C | Engine benchmark matrix: complex policy, prepared versus unprepared, indexed versus unindexed | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-11 | C | Cold start and first query | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-12 | C | Bundle activation and large data loading | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-13 | C | Cost of frequent policy and data updates | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-14 | C | Throughput under concurrent queries | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-15 | C | Telemetry listener overhead | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-16 | C | `http.send` cost, cache hit and cache miss | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-17 | C | Allocation profile, GC modes and a constrained runtime | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-18 | C | Long-running engine memory stability | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-19 | C | Policy size and update-rate sweep | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-20 | C | Data and input size sweep | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-21 | C | Concurrent clients and request-rate sweep | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-22 | C | Bundle size and bundles-per-engine sweep | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-24 | C | CPU-core and memory-limit sweep | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-25 | C | Continuous-load duration sweep | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |
| PAR-PERF-26 | C | Telemetry overhead is measured (informational) | **Out** | NG-8: performance is measured, never accepted; keep as benchmarks (PG-39) | | |


---

## Appendix A: conformance corpus coverage by category

One row per directory of `v1/test/cases/testdata/v1` (148 directories, 1,208 files, 2,538 cases). This is a **static
estimate** from scanning the YAML text for calls to builtins OpaNet does not register; it is not a test result. A
"runnable" category can still contain excluded cases (named in the Owner column) or cases that fail error-text parity.
PG-02 replaces this table with the exact report.

- **blocked**: every file calls at least one missing builtin (80 directories).
- **partly blocked**: some files do (7 directories).
- **runnable**: no file calls a missing builtin (61 directories).

| Directory | Files | Cases | Files calling a missing builtin | State | Missing builtins called (most frequent first) | Owner |
| --- | ---: | ---: | ---: | --- | --- | --- |
| `aggregates` | 34 | 85 | 0 | runnable | – | – |
| `arithmetic` | 21 | 38 | 0 | runnable | – | – |
| `array` | 13 | 20 | 2 | partly blocked | `array.flatten`, `array.reverse` | PG-05 |
| `assignments` | 1 | 5 | 0 | runnable | – | – |
| `base64builtins` | 8 | 9 | 2 | partly blocked | `base64.is_valid` | PG-04 |
| `base64urlbuiltins` | 3 | 6 | 3 | blocked | `base64url.encode`, `base64url.decode`, `base64url.encode_no_pad` | PG-04 |
| `baseandvirtualdocs` | 12 | 15 | 0 | runnable | – | PG-14 (2 excluded) |
| `bitsand` | 3 | 3 | 3 | blocked | `bits.and` | PG-05 |
| `bitsnegate` | 2 | 2 | 2 | blocked | `bits.negate` | PG-05 |
| `bitsor` | 3 | 3 | 3 | blocked | `bits.or` | PG-05 |
| `bitsshiftleft` | 5 | 5 | 5 | blocked | `bits.lsh` | PG-05 |
| `bitsshiftright` | 3 | 3 | 3 | blocked | `bits.rsh` | PG-05 |
| `bitsxor` | 3 | 3 | 3 | blocked | `bits.xor` | PG-05 |
| `casts` | 5 | 12 | 0 | runnable | – | – |
| `comparisonexpr` | 15 | 33 | 0 | runnable | – | – |
| `completedoc` | 16 | 16 | 0 | runnable | – | – |
| `compositebasedereference` | 3 | 3 | 0 | runnable | – | – |
| `compositereferences` | 15 | 15 | 0 | runnable | – | – |
| `comprehensions` | 25 | 26 | 0 | runnable | – | PG-14 (1 excluded) |
| `containskeyword` | 1 | 5 | 0 | runnable | – | – |
| `cryptohmacequal` | 1 | 5 | 1 | blocked | `crypto.hmac.equal` | PG-09 |
| `cryptohmacmd5` | 1 | 2 | 1 | blocked | `crypto.hmac.md5` | PG-09 |
| `cryptohmacsha1` | 1 | 2 | 1 | blocked | `crypto.hmac.sha1` | PG-09 |
| `cryptohmacsha256` | 1 | 2 | 1 | blocked | `crypto.hmac.sha256` | PG-09 |
| `cryptohmacsha512` | 1 | 2 | 1 | blocked | `crypto.hmac.sha512` | PG-09 |
| `cryptomd5` | 1 | 1 | 1 | blocked | `crypto.md5` | PG-09 |
| `cryptoparsersaprivatekeys` | 1 | 3 | 1 | blocked | `crypto.parse_private_keys` | PG-09 |
| `cryptosha1` | 1 | 1 | 1 | blocked | `crypto.sha1` | PG-09 |
| `cryptosha256` | 1 | 1 | 1 | blocked | `crypto.sha256` | PG-09 |
| `cryptox509parseandverifycertificates` | 1 | 2 | 1 | blocked | `crypto.x509.parse_and_verify_certificates` | PG-09 |
| `cryptox509parsecertificaterequest` | 5 | 5 | 5 | blocked | `crypto.x509.parse_certificate_request` | PG-09 |
| `cryptox509parsecertificates` | 9 | 10 | 9 | blocked | `crypto.x509.parse_certificates` | PG-09 |
| `cryptox509parsekeypair` | 2 | 2 | 2 | blocked | `crypto.x509.parse_keypair` | PG-09 |
| `cryptox509parsersaprivatekey` | 1 | 2 | 1 | blocked | `crypto.x509.parse_rsa_private_key` | PG-09 |
| `dataderef` | 1 | 3 | 0 | runnable | – | – |
| `defaultkeyword` | 7 | 9 | 0 | runnable | – | – |
| `disjunction` | 14 | 25 | 0 | runnable | – | – |
| `elsekeyword` | 14 | 14 | 0 | runnable | – | – |
| `embeddedvirtualdoc` | 1 | 1 | 0 | runnable | – | – |
| `eqexpr` | 55 | 56 | 0 | runnable | – | – |
| `evaltermexpr` | 20 | 20 | 0 | runnable | – | – |
| `every` | 3 | 35 | 0 | runnable | – | – |
| `example` | 3 | 3 | 0 | runnable | – | – |
| `fix1863` | 3 | 3 | 0 | runnable | – | – |
| `functionerrors` | 5 | 7 | 1 | partly blocked | `units.parse_bytes` | PG-07 |
| `functions` | 25 | 33 | 0 | runnable | – | – |
| `globmatch` | 30 | 45 | 30 | blocked | `glob.match` | PG-06 |
| `globquotemeta` | 1 | 1 | 1 | blocked | `glob.quote_meta` | PG-06 |
| `globsmatch` | 6 | 6 | 6 | blocked | `regex.globs_match` | PG-06 |
| `graphql` | 7 | 144 | 7 | blocked | `graphql.parse_query`, `graphql.parse_schema`, `graphql.is_valid` … | PG-13 |
| `helloworld` | 1 | 2 | 0 | runnable | – | – |
| `hexbuiltins` | 3 | 3 | 3 | blocked | `hex.decode`, `hex.encode` | PG-04 |
| `indexing` | 6 | 27 | 0 | runnable | – | – |
| `indirectreferences` | 5 | 5 | 0 | runnable | – | – |
| `inputvalues` | 7 | 7 | 0 | runnable | – | – |
| `intersection` | 5 | 5 | 0 | runnable | – | – |
| `invalidkeyerror` | 2 | 2 | 2 | blocked | `http.send` | PG-12 |
| `jsonbuiltins` | 11 | 30 | 5 | partly blocked | `json.is_valid`, `yaml.unmarshal`, `yaml.is_valid` … | PG-04, PG-05 |
| `jsonfilter` | 11 | 11 | 11 | blocked | `json.filter` | PG-05 |
| `jsonfilteridempotent` | 1 | 1 | 1 | blocked | `json.filter` | PG-05 |
| `jsonpatch` | 3 | 7 | 3 | blocked | `json.patch` | PG-05 |
| `jsonpointerescape` | 1 | 9 | 1 | blocked | `json.patch`, `json.pointer_escape` | PG-05 |
| `jsonremove` | 25 | 25 | 25 | blocked | `json.remove` | PG-05 |
| `jsonremoveidempotent` | 1 | 1 | 1 | blocked | `json.remove` | PG-05 |
| `jsonschema` | 2 | 9 | 2 | blocked | `json.match_schema`, `json.verify_schema` | PG-13 |
| `jwtbuiltins` | 12 | 12 | 12 | blocked | `io.jwt.decode` | PG-10 |
| `jwtdecodeverify` | 47 | 46 | 47 | blocked | `io.jwt.decode_verify`, `base64url.encode_no_pad`, `io.jwt.encode_sign` … | PG-04, PG-08, PG-10 |
| `jwtencodesign` | 6 | 5 | 6 | blocked | `io.jwt.encode_sign` | PG-10 |
| `jwtencodesignheadererrors` | 5 | 5 | 5 | blocked | `io.jwt.encode_sign_raw` | PG-10 |
| `jwtencodesignpayloaderrors` | 3 | 3 | 3 | blocked | `io.jwt.encode_sign_raw` | PG-10 |
| `jwtencodesignraw` | 6 | 6 | 1 | partly blocked | `io.jwt.encode_sign_raw` | PG-10 |
| `jwtverifyeddsa` | 1 | 1 | 1 | blocked | `io.jwt.verify_eddsa` | PG-10 |
| `jwtverifyhs256` | 3 | 3 | 3 | blocked | `io.jwt.verify_hs256` | PG-10 |
| `jwtverifyhs384` | 3 | 3 | 3 | blocked | `io.jwt.verify_hs384` | PG-10 |
| `jwtverifyhs512` | 3 | 3 | 3 | blocked | `io.jwt.verify_hs512` | PG-10 |
| `jwtverifyrsa` | 39 | 39 | 39 | blocked | `io.jwt.verify_rs256`, `io.jwt.verify_ps256`, `io.jwt.verify_rs384` … | PG-10 |
| `keywordrefs` | 15 | 105 | 0 | runnable | – | – |
| `logic_operators` | 21 | 148 | 0 | runnable | – | – |
| `negation` | 7 | 27 | 0 | runnable | – | – |
| `nestedreferences` | 17 | 17 | 0 | runnable | – | – |
| `netcidrcontains` | 14 | 33 | 14 | blocked | `net.cidr_contains` | PG-11 |
| `netcidrcontainsmatches` | 10 | 11 | 10 | blocked | `net.cidr_contains_matches` | PG-11 |
| `netcidrexpand` | 4 | 4 | 4 | blocked | `net.cidr_expand` | PG-11 |
| `netcidrintersects` | 10 | 14 | 10 | blocked | `net.cidr_intersects`, `net.cidr_contains` | PG-11 |
| `netcidrisvalid` | 1 | 5 | 1 | blocked | `net.cidr_is_valid` | PG-11 |
| `netcidrmerge` | 3 | 25 | 3 | blocked | `net.cidr_merge` | PG-11 |
| `netlookupipaddr` | 1 | 3 | 1 | blocked | `net.lookup_ip_addr` | PG-11 |
| `numbersrange` | 7 | 8 | 0 | runnable | – | – |
| `numbersrangestep` | 1 | 8 | 1 | blocked | `numbers.range_step` | PG-05 |
| `objectfilter` | 18 | 18 | 0 | runnable | – | – |
| `objectfilteridempotent` | 1 | 1 | 0 | runnable | – | – |
| `objectfilternonstringkey` | 1 | 1 | 0 | runnable | – | – |
| `objectget` | 7 | 17 | 0 | runnable | – | – |
| `objectkeys` | 1 | 7 | 0 | runnable | – | – |
| `objectremove` | 19 | 19 | 0 | runnable | – | – |
| `objectremoveidempotent` | 1 | 1 | 0 | runnable | – | – |
| `objectremovenonstringkey` | 1 | 1 | 0 | runnable | – | – |
| `objectunion` | 11 | 11 | 0 | runnable | – | – |
| `objectunionn` | 1 | 6 | 1 | blocked | `object.union_n` | PG-05 |
| `partialdocconstants` | 6 | 6 | 0 | runnable | – | – |
| `partialiter` | 1 | 3 | 0 | runnable | – | – |
| `partialobjectdoc` | 8 | 15 | 0 | runnable | – | – |
| `partialsetdoc` | 11 | 11 | 0 | runnable | – | – |
| `planner-ir` | 2 | 14 | 0 | runnable | – | – |
| `providers-aws` | 2 | 18 | 2 | blocked | `providers.aws.sign_req` | PG-12 |
| `rand` | 1 | 1 | 1 | blocked | `rand.intn` | PG-12 |
| `reachable` | 9 | 20 | 9 | blocked | `graph.reachable`, `graph.reachable_paths` | PG-07 |
| `refheads` | 3 | 48 | 0 | runnable | – | PG-14 (2 excluded) |
| `regexfind` | 4 | 9 | 4 | blocked | `regex.find_n` | PG-06 |
| `regexfindallstringsubmatch` | 9 | 9 | 9 | blocked | `regex.find_all_string_submatch_n` | PG-06 |
| `regexisvalid` | 3 | 3 | 3 | blocked | `regex.is_valid` | PG-06 |
| `regexmatch` | 1 | 6 | 1 | blocked | `regex.match` | PG-06 |
| `regexmatchtemplate` | 2 | 2 | 2 | blocked | `regex.template_match` | PG-06 |
| `regexreplace` | 1 | 11 | 1 | blocked | `regex.replace` | PG-06 |
| `regexsplit` | 3 | 7 | 3 | blocked | `regex.split` | PG-06 |
| `regometadatachain` | 1 | 3 | 1 | blocked | `rego.metadata.chain` | PG-16 |
| `regometadatarule` | 1 | 2 | 1 | blocked | `rego.metadata.rule` | PG-16 |
| `regoparsemodule` | 2 | 2 | 2 | blocked | `rego.parse_module` | PG-07 |
| `rendertemplate` | 1 | 5 | 1 | blocked | `strings.render_template` | PG-04 |
| `replacen` | 4 | 17 | 4 | blocked | `strings.replace_n` | PG-04 |
| `semvercompare` | 6 | 10 | 6 | blocked | `semver.compare` | PG-07 |
| `semverisvalid` | 4 | 14 | 4 | blocked | `semver.is_valid` | PG-07 |
| `sets` | 6 | 6 | 0 | runnable | – | – |
| `sprintf` | 2 | 6 | 0 | runnable | – | – |
| `stringinterpolation` | 3 | 57 | 0 | runnable | – | – |
| `strings` | 58 | 186 | 5 | partly blocked | `strings.any_prefix_match`, `strings.any_suffix_match`, `strings.split_n` … | PG-04 |
| `subset` | 1 | 16 | 1 | blocked | `object.subset` | PG-05 |
| `time` | 31 | 53 | 31 | blocked | `time.weekday`, `time.date`, `time.clock` … | PG-08 |
| `topdowndynamicdispatch` | 1 | 1 | 0 | runnable | – | – |
| `trim` | 2 | 2 | 0 | runnable | – | – |
| `trimleft` | 2 | 2 | 2 | blocked | `trim_left` | PG-04 |
| `trimprefix` | 2 | 2 | 2 | blocked | `trim_prefix` | PG-04 |
| `trimright` | 2 | 2 | 2 | blocked | `trim_right` | PG-04 |
| `trimspace` | 2 | 2 | 0 | runnable | – | – |
| `trimsuffix` | 2 | 2 | 2 | blocked | `trim_suffix` | PG-04 |
| `type` | 1 | 3 | 0 | runnable | – | – |
| `typebuiltin` | 20 | 20 | 0 | runnable | – | – |
| `typenamebuiltin` | 7 | 7 | 0 | runnable | – | – |
| `undos` | 9 | 9 | 0 | runnable | – | – |
| `union` | 5 | 5 | 0 | runnable | – | – |
| `units` | 8 | 154 | 8 | blocked | `units.parse`, `units.parse_bytes` | PG-07 |
| `uribuiltins` | 3 | 25 | 3 | blocked | `uri.parse`, `uri.is_valid` | PG-07 |
| `urlbuiltins` | 9 | 11 | 9 | blocked | `urlquery.encode_object`, `urlquery.encode`, `urlquery.decode` … | PG-04 |
| `uuid` | 4 | 11 | 4 | blocked | `uuid.parse`, `uuid.rfc4122` | PG-07, PG-12 |
| `varreferences` | 17 | 17 | 0 | runnable | – | – |
| `virtualdocs` | 76 | 79 | 0 | runnable | – | – |
| `walkbuiltin` | 8 | 12 | 0 | runnable | – | – |
| `withkeyword` | 45 | 98 | 4 | partly blocked | `time.now_ns`, `array.reverse`, `object.union_n` … | PG-05, PG-08, PG-10, PG-12 |
