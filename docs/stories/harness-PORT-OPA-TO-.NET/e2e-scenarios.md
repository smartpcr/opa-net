---
title: "port opa to .net -- E2E scenarios"
storyId: "harness:PORT-OPA-TO-.NET"
---

# E2E Scenarios: Port OPA (Rego v2) to .NET with a web UI policy editor

Story: `harness:PORT-OPA-TO-.NET` -- "port opa to .net and support web ui editor" (13 points).

This document is the QA script for the story. It turns the operator's two asks -- **(1) a .NET port of OPA's Rego engine** and **(2) a web UI editor for policies** -- into Gherkin-style scenarios that QA (and the Forge gate) run, grouped by the nine phases of `implementation-plan.md`.

What this document owns, and what it borrows:

| Owned here | Borrowed by name (not redefined) |
| --- | --- |
| Feature / Scenario / Given-When-Then scripts, scenario ids `E2E-Pn-nn`, per-phase Setup blocks, tag legend, traceability from scenarios to acceptance areas and sequence flows | Project names, decisions D1-D12, acceptance areas A1-A19, sequence flows S1-S8, proof strategies and fixtures (`architecture.md` sections 0.1, 1.2, 5, 9); error codes and `BlockEdit` payloads (`tech-spec.md` 7.1, 7.2); phase / stage breakdown (`implementation-plan.md`) |

Scope is the **vertical walking skeleton** of `architecture.md` section 7 (decision D9). Scenarios use only builtins in the supported profile (`architecture.md` 2.3.1); a policy that calls anything else (for example `crypto.sha256`) is used only to prove the *rejection* path.

---

## 0. Conventions

### 0.1 Gate and environment facts (restated from `architecture.md` section 9)

- **Gate command**: `dotnet test OpaNet.sln` plus `npm ci && npm test` in `web/designer`. Both run on GitHub-hosted `ubuntu-latest` and `windows-latest`, Debug and Release (`.github/workflows/build.yml`, job `build-and-test`).
- The gate host has **no docker, no pre-provisioned services, no `opa` binary**. Node.js is present.
- **Setup Type follows the proof strategy of `architecture.md` 9.1/9.2, not the transport.** Rule 9.2.1 says a criterion proven by any `service:*` strategy is never `inline`. Even when a fixture is self-provisioned and in-memory, it does not change the label.

| Phase | Proof strategies used by its scenarios | Setup Type | Compose file (env-var-set path) |
| --- | --- | --- | --- |
| 1 Foundations and Harness | `in-process`, `golden`, `service:local-fs` (E2E-P1-03) | `compose` | `tests/e2e/foundations-and-harness/docker-compose.yml` |
| 2 Syntax | `in-process`, `golden` | `inline` | -- |
| 3 Compiler | `in-process` | `inline` | -- |
| 4 Runtime and Facade | `in-process`, `golden` | `inline` | -- |
| 5 Bundles and CLI | `in-process`, `golden`, `service:local-fs` (A11b, A12b) | `compose` | `tests/e2e/bundles-and-cli/docker-compose.yml` |
| 6 Language Server | `in-process`, `golden` | `inline` | -- |
| 7 Designer Host | `service:designer-host`, `service:local-fs` (A15a, A15b) | `compose` | `tests/e2e/designer-host/docker-compose.yml` |
| 8 Web Designer | `in-process` (Vitest + jsdom, A16) | `inline` | -- |
| 9 Release Hardening | `in-process`, `service:local-fs`, `service:designer-host-process` + `service:chromium` (A17) | `compose` | `tests/e2e/release-hardening/docker-compose.yml` |

- Each compose path is named after the `implementation-plan.md` phase id with the `phase-` prefix dropped (`phase-designer-host` becomes `tests/e2e/designer-host/`).
- **Two paths for every `compose` phase**, selected by a connection env-var:
  - *Env-var unset* (the Forge gate, a developer's `dotnet test`, and both `build-and-test` legs): the suite stands its dependency up **in-process**, with no docker and no pre-provisioned service.
    - `TempDirFixture` creates and deletes its own directory under the OS temp dir.
    - `DesignerHostFactory` runs the host on `TestServer`, which opens no socket.
    - Playwright `globalSetup` spawns the published host on `127.0.0.1:0`. This applies to the CI-only browser scenarios only.
    - Every gate-required scenario runs on this path. None skips for a missing dependency.
  - *Env-var set* (the CI job `e2e-compose`): the phase's `docker-compose.yml` starts the services below, and the same test code targets them. This path adds coverage on a real Linux container file system and a real Kestrel socket. It is never needed for the gate to pass.
- **Connection env-vars introduced by this document.** Values are always paths or loopback URLs written at run time, never committed hostnames or credentials.
  - `OPANET_E2E_FS_ROOT`
    - Used by Phases 1, 5, 7 and 9.
    - When set, `TempDirFixture` creates its per-test `<guid>` directory under this root instead of `Path.GetTempPath()/opanet-tests/`.
    - The root must exist and be writable, otherwise the fixture **fails** the test (it does not skip it).
- **Writable build copy in every compose `tests` service** (Phases 1, 5, 7, 9). The repo is bind-mounted **read-only** at `/src` and is never built in place. The service:
  - runs as `user: "1000:1000"`
  - gets a `tmpfs` at `/work` (`uid=1000,gid=1000,mode=0700,size=6g`)
  - sets `HOME=/work/home`, `DOTNET_CLI_HOME=/work/home`, `NUGET_PACKAGES=/work/nuget`, `DOTNET_NOLOGO=1`, `DOTNET_CLI_TELEMETRY_OPTOUT=1`

  Its entry script `tests/e2e/<phase-slug>/run-tests.sh` then:
  1. Runs `git config --global --add safe.directory /src`, then `git clone --no-local /src /work/repo`. This is a full clone, so Nerdbank.GitVersioning has history; the CI checkout already uses `fetch-depth: 0`.
  2. Runs `cd /work/repo && dotnet restore OpaNet.sln`.
  3. Runs `dotnet test OpaNet.sln -c Release --no-restore --filter <phase filter>`.

  Every restore, `obj/`, `bin/` and `TestResults/` write therefore lands in `/work`, which the uid-1000 user owns. Only the **committed** `HEAD` of `/src` is tested on this path, so uncommitted edits need the env-var-unset path.
- **Shared volumes between compose containers** (Phases 7, 9). `tmpfs` is per container, so the host and the tests share named volumes instead: `workspaces` mounted at `/workspaces`, and `hosturl` mounted at `/run/opanet`.
  - A one-shot `volume-init` service (the host's runtime image, `user: "0:0"`, command `chown 1000:1000 /workspaces /run/opanet`) prepares the volumes. It carries `profiles: ["init"]`, so a plain `docker compose up` never starts it. It is run **only** by step 2 of the orchestration script below, never inside the monitored `up`.
  - `designer-host` and `tests` both run as `user: "1000:1000"` and have **no** `depends_on` on `volume-init`. Ordering comes from the script, not from compose. Either side can create and delete the other's files.
- **Compose orchestration script `tests/e2e/run-compose.ps1 -Phase <phase-slug>`** (PowerShell 7, available on `ubuntu-latest`, `windows-latest` and developer machines). This is the **only** supported way to run a compose file, locally and in CI. Raw `docker compose up --abort-on-container-exit` is not used, because Docker stops the whole project as soon as **any** container exits, including a one-shot initializer that succeeded. With `$f = tests/e2e/<phase-slug>/docker-compose.yml`, the script runs:
  1. `docker compose -f $f build`. A non-zero exit jumps to step 5 and becomes the result.
  2. Only for files that declare `volume-init` (Phases 7, 9): `docker compose -f $f --profile init run --rm volume-init`. This is a separate, unmonitored invocation that blocks until the `chown` finishes. A non-zero exit jumps to step 5 and becomes the result.
  3. `docker compose -f $f up --no-deps --abort-on-container-exit --exit-code-from tests <long-running services>`:
     - The service list is `designer-host tests` for Phases 7 and 9, and `tests` for Phases 1 and 5.
     - `volume-init` is neither listed nor started (`--no-deps`, plus its profile), so it cannot trigger the abort.
     - The only expected container exit is `tests`. Its code is propagated. If `designer-host` crashes first, the abort stops `tests` and the run fails with a non-zero code instead of hanging.
  4. Saves `$LASTEXITCODE` from step 3.
  5. In a `finally` block, always runs `docker compose -f $f --profile init down -v --remove-orphans`. This removes containers and the named volumes, so every run starts cold (step 2 runs again).
  6. Exits with the saved code.
- **Per-test workspace mapping** (Phase 7 `@local-fs` / host-contract scenarios, defined once here). The host never changes its configured `Workspace:Root`. `FileSystemWorkspaceStore` resolves workspace `{id}` to `<Workspace:Root>/{id}`, where `{id}` matches `[A-Za-z0-9_-]{1,64}`.
  - The test helper `HostWorkspace` (in `tests/OpaNet.Designer.Host.Tests`) gives each test `(WorkspaceId, DiskPath, HttpClient)`. Requests, disk assertions and cleanup all use these values:

| | `OPANET_DESIGNER_HOST_URL` unset (gate) | `OPANET_DESIGNER_HOST_URL` set (compose) |
| --- | --- | --- |
| Host | New `DesignerHostFactory` per test, `Workspace:Root` = `TempDirFixture.Path` | The compose `designer-host`, `Workspace:Root` fixed at `/workspaces` by its command line |
| `WorkspaceId` | `ws-<guid>`; the helper creates `TempDirFixture.Path/ws-<guid>` | The leaf name of the `TempDirFixture` directory, which `OPANET_E2E_FS_ROOT=/workspaces` places at `/workspaces/<guid>` |
| `DiskPath` | `TempDirFixture.Path/ws-<guid>` | `TempDirFixture.Path` (= `/workspaces/<guid>` = `<Workspace:Root>/<WorkspaceId>`) |
| Pre-check (fails, never skips) | -- | `Path.GetDirectoryName(DiskPath)` equals `OPANET_E2E_FS_ROOT`, and `GET /api/v1/workspaces/{WorkspaceId}/files` returns 200 `[]` (proves the host sees this exact directory) |
| Cleanup | `TempDirFixture.Dispose` deletes the root and the workspace | `TempDirFixture.Dispose` deletes `/workspaces/<guid>`, including files the host wrote (same uid) |
| Isolation | One host and one root per test | One directory per test under the shared root; tests never write to `/workspaces` itself, and file names that could escape (E2E-P7-12) carry a per-test `<guid>` suffix |
  - `OPANET_DESIGNER_HOST_URL`
    - Used by Phases 7 and 9.
    - When set, the host-contract scenarios (Phase 7) and the Playwright suite (Phase 9) target that already-running host instead of standing one up.
    - Compose never writes a literal value. An entry script reads the `Now listening on:` address that the host logged on `127.0.0.1:0` and exports it.
- **CI job `e2e-compose`** (new, in `.github/workflows/build.yml`):
  - Runs on GitHub-hosted `ubuntu-latest`, which has docker.
  - Matrix `phase: [foundations-and-harness, bundles-and-cli, designer-host, release-hardening]`.
  - Command: `pwsh tests/e2e/run-compose.ps1 -Phase ${{ matrix.phase }}` (the orchestration script above). The job result is the script's exit code, which is the `tests` container's exit code.
  - It runs on pull requests and `main`, and the Forge gate never depends on it.
- No phase needs `lab-*`, so no agent pool, Key Vault or GitHub environment is introduced.
- The browser scenarios (A17, Phase 9) are CI-only and never gate-blocking (decision D10). Every behavior they cover has a gate-blocking twin listed next to it.

### 0.2 Tag legend

Every scenario carries one tag line in backticks: `` `@<area> @<proof> @<gating>` ``.

| Tag | Meaning |
| --- | --- |
| `@A1` ... `@A19`, `@S1` ... `@S8` | Acceptance area / sequence flow from `architecture.md` 9.1 / 5 |
| `@in-process` | Pure in-memory test; no file system, socket, clock, DNS or child process (injected `IClock`, `TimeProvider`, `IRandom`, `IFileSystemView`, `IBundleSource`) |
| `@golden` | Compares against committed snapshots generated off-gate by `scripts/regen-goldens.ps1` with `opa` 1.23.0 (`architecture.md` 9.3) |
| `@local-fs` | `service:local-fs` via `TempDirFixture` (`Path.GetTempPath()/opanet-tests/<guid>`, deleted on dispose) |
| `@designer-host` | `service:designer-host` via `DesignerHostFactory : WebApplicationFactory<Program>` on `TestServer` (in-memory, **no socket**) |
| `@browser` | `service:designer-host-process` + `service:chromium` (Playwright) |
| `@gate` | Runs in the Forge gate; a failure blocks the story |
| `@ci-only` | Runs in a CI job outside the gate (Playwright job, packaging step); never blocks the gate |
| `@off-gate` | Manual / optional developer procedure; documented for completeness |

### 0.3 Scenario shape

```
- **Scenario:** E2E-Pn-nn <title>  `@tags`
  - **Given** <state>
  - **And** <more state>
  - **When** <single action>
  - **Then** <observable outcome>
  - **And** <more outcomes>
```

A `Scenario Outline` is followed by an `Examples` table. Scenario ids are stable across iterations; retired ids are not reused.

### 0.4 Shared fixture policies

The phases reuse these fixture modules. They are embedded resources under `tests/OpaNet.TestFixtures/Policies/` and are quoted here so each scenario is self-contained.

`authz.rego` (the design brief's v2 sample, used by S1, S6, S7):

```rego
package authz

import rego.v2

allow if input.user.admin or not (input.user.suspended or input.user.locked)
```

`negation.rego` (used by S2; identical text loaded once at V2 and once at V1):

```rego
package neg

deny if not count(input.user.roles) > 0
```

`roles.rego` (used by the canvas scenarios; one fresh rule, one rule that later gets broken):

```rego
package roles

import rego.v2

allow if {
    input.user.role == "admin"
    input.method == "GET" or input.method == "HEAD"
}

audit if not { input.user.internal }
```

`stale-matrix.rego` (used by the stale-address matrices E2E-P6-29 and E2E-P6-30; `roles.rego` plus a third rule `review`):

```rego
package roles

import rego.v2

allow if {
    input.user.role == "admin"
    input.method == "GET" or input.method == "HEAD"
}

audit if not { input.user.internal }

review if {
    input.user.role == "auditor"
    input.method == "GET" or input.method == "POST"
}
```

Schema `user.schema.json` (used for completion, type checking and the schema tree): `input.user.role: string`, `input.user.admin: boolean`, `input.user.suspended: boolean`, `input.user.locked: boolean`, `input.user.age: integer`, `input.user.roles: array<string>`, `input.method: string`, `input.items: array<object>`.

---

# Phase 1: Foundations and Harness

### Setup
- **Type**: compose
- **Local**: run all three suites in one call with `dotnet test OpaNet.sln -c Debug`, or run each project separately (`dotnet test` takes one project per call):
  - `dotnet test tests/OpaNet.Syntax.Tests -c Debug`
  - `dotnet test tests/OpaNet.Runtime.Tests -c Debug`
  - `dotnet test tests/OpaNet.Conformance -c Debug`

  These need no Node, docker or `opa`. The optional compose path is `pwsh tests/e2e/run-compose.ps1 -Phase foundations-and-harness` (section 0.1 orchestration script).
- **CI runner**:
  - Env-var-unset path: GitHub-hosted `ubuntu-latest` and `windows-latest` (matrix Debug / Release) in `.github/workflows/build.yml`, job `build-and-test`, step `Test` (`dotnet test OpaNet.sln`).
  - Compose path: job `e2e-compose` on `ubuntu-latest`, matrix entry `foundations-and-harness`.
- **Secrets**: none.
- **Pre-test bootstrap**:
  - Env-var-unset path: none at test time. `dotnet restore OpaNet.sln` is a build step.
  - Compose path: `docker compose ... up --build`. The compose file `tests/e2e/foundations-and-harness/docker-compose.yml` starts one service:
    - `tests`: image `mcr.microsoft.com/dotnet/sdk:10.0`, `user: "1000:1000"`. The repo is bind-mounted read-only at `/src`.
    - Writable locations, all `tmpfs` owned by uid 1000:
      - `/work`: the git working copy plus every restore, `obj/`, `bin/` and `TestResults/` output; also `HOME`, `DOTNET_CLI_HOME` and `NUGET_PACKAGES` (section 0.1).
      - `/e2e-fs`: `uid=1000,gid=1000,mode=0700,size=1g`, with `OPANET_E2E_FS_ROOT=/e2e-fs`.
    - Its entry script `tests/e2e/foundations-and-harness/run-tests.sh` clones `/src` to `/work/repo`, restores, then runs `dotnet test OpaNet.sln -c Release --no-restore --filter "FullyQualifiedName~OpaNet.Syntax.Tests|FullyQualifiedName~OpaNet.Runtime.Tests|FullyQualifiedName~OpaNet.Conformance"` from `/work/repo`. Nothing is written under `/src`.
  - Regenerating goldens (`scripts/regen-goldens.ps1`, which needs `opa` 1.23.0 on PATH) and re-vendoring (`scripts/vendor-opa.ps1`) are off-gate developer procedures.
- **Gate provisioning**:
  - The connection env-var is `OPANET_E2E_FS_ROOT`. When it is unset (the gate), `TempDirFixture` provisions in-process: it creates `Path.GetTempPath()/opanet-tests/<guid>` and deletes it on dispose. This is the only `service:local-fs` dependency (E2E-P1-03).
  - The corpus (`testdata/opa-1.23.0/cases.tar.gz`), `capabilities.json`, `exclusions.json` and the golden archives are compiled into each test assembly as `EmbeddedResource`. `EmbeddedCorpus` reads them in memory (`System.Formats.Tar` + `GZipStream`) on both paths.
  - No scenario needs docker on the gate, and nothing is skipped for a missing dependency.

### Scenarios

Covers: solution scaffolding (`net10.0`-only, D2), vendored OPA 1.23.0 corpus and goldens (D3), the conformance runner reporting a pass count from week one (S8, brief milestone M0), and the value model / in-memory store.

#### Feature: Solution shape

- **Scenario:** E2E-P1-01 Every engine assembly targets net10.0 only  `@D2 @in-process @gate`
  - **Given** the solution built in Release
  - **When** each `OpaNet.*` engine assembly (`OpaNet`, `OpaNet.Syntax`, `OpaNet.Compiler`, `OpaNet.Runtime`, `OpaNet.Bundles`, `OpaNet.LanguageServer`) is loaded and its `TargetFrameworkAttribute` read
  - **Then** every value is `.NETCoreApp,Version=v10.0`
  - **And** no `net462` output folder exists for any test project on the windows leg

- **Scenario:** E2E-P1-02 The language server never depends on the evaluator  `@A1 @in-process @gate`
  - **Given** the built `OpaNet.LanguageServer` assembly
  - **When** `GetReferencedAssemblies()` is enumerated
  - **Then** no reference named `OpaNet.Runtime` is present
  - **And** `OpaNet.Syntax`, `OpaNet.Compiler`, `OpaNet.Runtime` and `OpaNet` reference no `OpenTelemetry*` or `Microsoft.AspNetCore*` assembly

- **Scenario:** E2E-P1-03 TempDirFixture cleans up after itself  `@local-fs @gate`
  - **Given** a new `TempDirFixture`
  - **When** a test writes `a.rego` into it and disposes the fixture
  - **Then** the file existed under `Path.GetTempPath()/opanet-tests/` while the test ran
  - **And** the directory no longer exists after dispose, even when the test body threw

#### Feature: Vendored OPA 1.23.0 corpus

- **Scenario:** E2E-P1-04 Corpus integrity is checked from embedded bytes  `@D3 @in-process @gate`
  - **Given** the embedded `cases.tar.gz` and `SOURCE.txt`
  - **When** `EmbeddedCorpus.Load()` runs
  - **Then** it yields 1,208 `.yaml` entries
  - **And** the archive SHA-256 equals the value recorded in `SOURCE.txt` together with tag `v1.23.0` and commit `7c0ba9d`
  - **And** the entry count is written to the test log

- **Scenario:** E2E-P1-05 Pinned capabilities match OPA 1.23.0  `@D3 @in-process @gate`
  - **Given** the embedded `capabilities.json`
  - **When** it is deserialized
  - **Then** it lists 207 builtins
  - **And** its features are exactly `keywords_in_refs`, `rego_v1`, `rego_v2`, `rego_v2_import`, `template_strings`

- **Scenario:** E2E-P1-06 Stale golden is detected before it can mask a regression  `@A2 @golden @gate`
  - **Given** a parse golden whose `*.meta.json` sidecar SHA-256 no longer matches its corpus input
  - **When** `StaleGoldenTests` runs
  - **Then** the test fails and names the offending input path
  - **And** with matching hashes the same test passes

- **Scenario:** E2E-P1-07 Golden regeneration refuses the wrong opa version  `@off-gate`
  - **Given** a developer workstation with `opa` 1.22.0 on PATH
  - **When** `pwsh scripts/regen-goldens.ps1` runs
  - **Then** it exits non-zero with a message naming the required version `1.23.0`
  - **And** no file under `testdata/opa-1.23.0/goldens/` is modified

#### Feature: Conformance runner reports progress from week one (S8)

- **Scenario:** E2E-P1-08 M0 harness enumerates every case and reports zero passing without failing the gate  `@S8 @A5 @in-process @gate`
  - **Given** the conformance target is `NotReadyTarget`
  - **When** `dotnet test tests/OpaNet.Conformance` runs
  - **Then** one data row exists per YAML case with display name `<file>#<note>`
  - **And** every row is `Inconclusive("engine_not_ready")`
  - **And** the log contains `conformance.pass_count=0` and the total case count

- **Scenario:** E2E-P1-09 v2 files are discovered, not hard-coded  `@A3 @in-process @gate`
  - **Given** the embedded corpus
  - **When** `ConformanceSummary` scans for modules containing `import rego.v2`
  - **Then** the discovered set is non-empty and includes files under `logic_operators` and `negation`
  - **And** the discovered count is logged (the design brief expects 24; a different count is logged, not failed)

- **Scenario Outline:** E2E-P1-10 Result comparison honours YAML flags  `@S8 @in-process @gate`
  - **Given** a case with `<field>` set to `<want>`
  - **And** the engine produced `<actual>`
  - **When** `ResultComparer` compares them with `<flag>`
  - **Then** the verdict is `<verdict>`

| field | want | actual | flag | verdict |
| --- | --- | --- | --- | --- |
| `want_result` | `[{x:1},{x:2}]` | `[{x:2},{x:1}]` | `sort_bindings: true` | pass |
| `want_result` | `[{x:1},{x:2}]` | `[{x:2},{x:1}]` | `sort_bindings` unset | fail |
| `want_error` | `var x is unsafe` | `1 error occurred: a.rego:3: rego_unsafe_var_error: var x is unsafe` | `strict_error: false` | pass |
| `want_error` | `var x is unsafe` | `1 error occurred: a.rego:3: rego_unsafe_var_error: var x is unsafe` | `strict_error: true` | pass |
| `want_error` | `var y is unsafe` | `1 error occurred: a.rego:3: rego_unsafe_var_error: var x is unsafe` | `strict_error: true` | fail |
| `want_error_code` | `rego_type_error` | `rego_compile_error` | none | fail |

- **Scenario Outline:** E2E-P1-11 Exclusions must be accountable  `@A5 @in-process @gate`
  - **Given** `exclusions.json` contains the entry `<entry>`
  - **When** `ExclusionsFileTests` runs
  - **Then** the result is `<result>`

| entry | result |
| --- | --- |
| `{ case, reason: "go fmt %g rounding", owner: "engine-1" }` naming an existing case | pass |
| entry with empty `reason` | fail, message names the case |
| entry with missing `owner` | fail, message names the case |
| entry naming a case id that is not in the corpus | fail, message names the unknown id |

#### Feature: Value model and in-memory store

- **Scenario:** E2E-P1-12 OPA total order across value kinds  `@A5 @in-process @gate`
  - **Given** the values `set()`, `{}`, `[]`, `"a"`, `0`, `true`, `false`, `null`
  - **When** they are sorted with `RegoValue.CompareTo`
  - **Then** the order is `null, false, true, 0, "a", [], {}, set()`

- **Scenario Outline:** E2E-P1-13 Numbers and strings keep OPA's exactness  `@A5 @in-process @gate`
  - **Given** the JSON input `<input>`
  - **When** `<operation>` is applied through `RegoJson` / `RegoValue`
  - **Then** the outcome is `<outcome>`

| input | operation | outcome |
| --- | --- | --- |
| `12345678901234567890` and `12345678901234567891` | equality | not equal (no `double` rounding) |
| `1.0` and `1` | equality and hash | equal, same hash |
| `{"n": 1e400}` | read then write | output text contains `1e400` unchanged |
| JSON string `"\ud83d\ude00a"` (U+1F600 then `a`) | `CodePointLength`, `Substring(1,1)` | `2`, `"a"` |

- **Scenario:** E2E-P1-14 Store reads are snapshot-isolated  `@in-process @gate`
  - **Given** an open read transaction on `InMemoryStore` that has read `/a = 1`
  - **When** a write transaction commits `/a = 2`
  - **Then** the open read transaction still reads `1`
  - **And** a new read transaction reads `2`

---

# Phase 2: Syntax

### Setup
- **Type**: inline
- **Local**: `dotnet test tests/OpaNet.Syntax.Tests -c Debug`.
- **CI runner**: GitHub-hosted `ubuntu-latest` and `windows-latest`, Debug / Release, `build.yml` job `build-and-test`.
- **Secrets**: none.
- **Pre-test bootstrap**: none. Golden archives `goldens/parse.tar.gz` and `goldens/fmt.tar.gz` are committed (generated off-gate, `architecture.md` 9.3).
- **Gate provisioning**: no connection env-var exists for this phase. All inputs are embedded resources (corpus + goldens) read in memory; there is no file, socket or process dependency to provision.

### Scenarios

Covers: the lossless parser that both the engine and the web editor share (D4), v1 and v2 baselines with v2 default (D1), AST parity with `opa parse`, and formatter parity with `opa fmt`.

#### Feature: Lossless parse

- **Scenario:** E2E-P2-01 Every corpus module round-trips byte for byte  `@A1 @in-process @gate`
  - **Given** every module of the embedded corpus parsed at its baseline (V2 if it imports `rego.v2`, else V1)
  - **When** the syntax tree is printed back from its tokens and trivia
  - **Then** the output bytes equal the input bytes for every module
  - **And** the number of modules checked is logged

- **Scenario Outline:** E2E-P2-02 Broken input still yields a tree and never throws  `@A1 @in-process @gate`
  - **Given** the source `<source>`
  - **When** it is parsed at V2
  - **Then** no exception escapes the parser
  - **And** the tree contains an `ErrorNode`
  - **And** a `rego_parse_error` diagnostic is reported at row `<row>`
  - **And** printing the tree reproduces `<source>` exactly

| source | row |
| --- | --- |
| `package p` + newline + `allow if {` | 2 |
| `package p` + newline + `allow if input.a ==` | 2 |
| `package p` + newline + `allow if input.a or` | 2 |
| `package` | 1 |
| `package p` + newline + `x := [1, 2` | 2 |

- **Scenario:** E2E-P2-03 The brief's v2 sample parses with v2 precedence  `@A3 @in-process @gate`
  - **Given** `authz.rego` (section 0.4)
  - **When** it is parsed with default options
  - **Then** `SyntaxTree.EffectiveVersion` is `V2`
  - **And** the rule body is one `or` expression whose left operand is the ref `input.user.admin` and whose right operand is a negated parenthesised `or` of `input.user.suspended` and `input.user.locked`

- **Scenario:** E2E-P2-04 Precedence is "other, not, and, or" tightest first  `@A3 @in-process @gate`
  - **Given** `allow if input.a or not input.b and input.c` at V2
  - **When** parsed
  - **Then** the root is `or`, its right operand is `and`, and that `and`'s left operand is the negated `input.b`

- **Scenario:** E2E-P2-05 Explicit bodies are accepted as operands  `@A3 @in-process @gate`
  - **Given** `allow if { x := input.n; x > 1 } or not { input.blocked }` at V2
  - **When** parsed and lowered
  - **Then** the `LogicalOr` has two operands, both with `ExplicitBodies[i] = true`
  - **And** the second operand is negated

- **Scenario Outline:** E2E-P2-06 Reserved words depend on the baseline  `@A3 @in-process @gate`
  - **Given** a module with header `<header>` and the rule `<rule>`
  - **When** parsed with parser baseline `<baseline>`
  - **Then** the outcome is `<outcome>`

| header | rule | baseline | outcome |
| --- | --- | --- | --- |
| `import rego.v2` | `or := 1` | V1 | `rego_parse_error`, message equal to upstream text |
| none | `and := 1` | V2 (default) | `rego_parse_error` |
| none | `and := 1` | V1 | parses; `and` is an identifier |
| `import future.keywords.and` | `p if input.a and input.b` | V1 | parses; `and` is the logical keyword |

- **Scenario:** E2E-P2-07 v2 template strings parse  `@A3 @in-process @gate`
  - **Given** `msg := $"user {input.user.name} denied"` at V2
  - **When** parsed and lowered
  - **Then** the term is a `TemplateString` with three parts: text, the ref `input.user.name`, text

- **Scenario:** E2E-P2-08 Deep nesting is a diagnostic, not a crash  `@A1 @in-process @gate`
  - **Given** an expression wrapped in 1,001 levels of parentheses
  - **When** parsed
  - **Then** a parse diagnostic is returned
  - **And** the test process is still alive (no `StackOverflowException`)

- **Scenario:** E2E-P2-09 Locations convert between OPA code-point columns and LSP UTF-16  `@A13 @in-process @gate`
  - **Given** the line `x := "\u00e9" + y` where the escape denotes one U+00E9 character (two UTF-8 bytes)
  - **When** the LSP position of `y` (line 0, character 11) is converted to an OPA `Location`
  - **Then** the column is code-point column 12 (1-based)
  - **And** converting back yields line 0, character 11

#### Feature: Parity with OPA (golden)

- **Scenario:** E2E-P2-10 AST JSON equals `opa parse --format json`  `@A2 @golden @gate`
  - **Given** every corpus module and its committed parse golden
  - **When** lowered and written with `AstJsonWriter`
  - **Then** the JSON is semantically equal to the golden for every module
  - **And** a mismatch report names the module and the first differing JSON path

- **Scenario:** E2E-P2-11 Formatter equals `opa fmt` byte for byte  `@A7 @golden @gate`
  - **Given** every corpus module and its committed fmt golden
  - **When** `Formatter.Format` runs
  - **Then** the output bytes equal the golden

- **Scenario:** E2E-P2-12 Formatting is idempotent  `@A7 @in-process @gate`
  - **Given** any corpus module
  - **When** formatted twice
  - **Then** the second output equals the first

- **Scenario:** E2E-P2-13 Range formatting leaves every byte outside the range alone  `@A14 @in-process @gate`
  - **Given** `roles.rego` with deliberately odd spacing in both rules
  - **When** `Formatter.FormatRange` is applied to the span of rule `audit` only
  - **Then** the text before the span start is byte-identical to the input (prefix comparison)
  - **And** the text after the span end is byte-identical to the input (suffix comparison)

- **Scenario:** E2E-P2-14 Rules with errors are dropped, siblings still lower  `@A1 @in-process @gate`
  - **Given** a module with three rules where rule 2 has a syntax error
  - **When** lowered
  - **Then** the `Module` contains rules 1 and 3
  - **And** exactly one diagnostic points into rule 2

---

# Phase 3: Compiler

### Setup
- **Type**: inline
- **Local**: `dotnet test tests/OpaNet.Compiler.Tests -c Debug`.
- **CI runner**: GitHub-hosted `ubuntu-latest` and `windows-latest`, Debug / Release, `build.yml` job `build-and-test`.
- **Secrets**: none.
- **Pre-test bootstrap**: none.
- **Gate provisioning**: no connection env-var exists for this phase. Corpus, `capabilities.json`, `builtin_metadata.json` and schema fixtures are embedded resources; the compiler is pure, so nothing else is stood up.

### Scenarios

Covers: ported compiler stages in upstream order, the v2 `not` rewrite as a per-module behavior switch, `and`/`or` scoping, type checking with JSON Schema, capabilities (supported profile, D12), and rule indexing.

#### Feature: Capabilities and the supported profile

- **Scenario:** E2E-P3-01 Supported profile is computed, never hand-maintained  `@A8 @D12 @in-process @gate`
  - **Given** implemented builtin names `{count, plus, not_a_builtin}`
  - **When** `Capabilities.CreateSupported` runs
  - **Then** the profile contains exactly `count` and `plus`
  - **And** it carries all five OPA 1.23.0 features

- **Scenario:** E2E-P3-02 A builtin outside the profile is an OPA type error  `@A8 @D12 @in-process @gate`
  - **Given** the default (supported) capabilities and the rule `h := crypto.sha256("x")`
  - **When** compiled
  - **Then** a `rego_type_error` is raised with upstream's undefined-function message for `crypto.sha256`
  - **And** no `RegoConfigurationException` is thrown

#### Feature: Ported stages and verbatim errors

- **Scenario:** E2E-P3-03 Stage order mirrors `compile.go` at the pin  `@A4 @in-process @gate`
  - **Given** the constructed `CompilerPipeline`
  - **When** its stage names are listed
  - **Then** they equal the committed list transcribed from `compile.go` at commit `7c0ba9d`, including `RewriteNegationV2` at its documented position

- **Scenario Outline:** E2E-P3-04 Compile errors carry OPA codes and text  `@A4 @in-process @gate`
  - **Given** the module body `<module>`
  - **When** compiled
  - **Then** exactly one error with code `<code>` is raised
  - **And** its message is `<message>`

| module | code | message |
| --- | --- | --- |
| `p if { x > 1 }` | `rego_unsafe_var_error` | `var x is unsafe` |
| `p if q` and `q if p` | `rego_recursion_error` | upstream recursion message naming `p` and `q` |
| `p if foo(1)` (no `foo` defined) | `rego_type_error` | `undefined function foo` |

- **Scenario:** E2E-P3-05 Every compile-time corpus case is accounted for  `@A4 @in-process @gate`
  - **Given** every corpus case asserting `want_error_code` with a compile-time code
  - **When** compiled directly through `CompilerPipeline`
  - **Then** each case passes, is in `exclusions.json` with reason and owner, or is classified `unsupported_builtin`
  - **And** `conformance.error_text_pass_count` is logged separately from code-only passes

- **Scenario:** E2E-P3-06 StopAfter(CheckTypes) is what the language server uses  `@A13 @in-process @gate`
  - **Given** a pipeline with `StopAfter("CheckTypes")`
  - **When** it runs on a valid module
  - **Then** type diagnostics are produced
  - **And** `BuildRuleIndices` did not execute

#### Feature: Rego v2 compiler semantics

- **Scenario:** E2E-P3-07 The `not` rewrite is per module, in one compilation  `@A3 @S2 @in-process @gate`
  - **Given** `negation.rego` loaded as module A with `import rego.v2` added
  - **And** the same text loaded as module B in package `neg_v1` with module baseline V1
  - **When** both are compiled together
  - **Then** A's compiled body contains the implicit-body wrapper produced by `RewriteNegationV2`
  - **And** B's compiled body does not

- **Scenario:** E2E-P3-08 Variables bound in an `or` operand do not leak  `@A3 @in-process @gate`
  - **Given** `p if { { x := 1 } or true; x > 0 }` at V2
  - **When** compiled
  - **Then** `rego_unsafe_var_error` for `x` is raised
  - **And** the brace-less `p if { x := 1 or true; x > 0 }` is rejected earlier with `rego_compile_error` "cannot assign vars inside implicit or operand", matching upstream

- **Scenario:** E2E-P3-09 Variables bound in an explicit body stay inside it  `@A3 @in-process @gate`
  - **Given** `p if { x := input.n; x > 1 } or input.force` at V2
  - **When** compiled
  - **Then** compilation succeeds (the binding is used only inside its explicit body)

- **Scenario:** E2E-P3-10 Every v2 compile-error case passes  `@A3 @in-process @gate`
  - **Given** every discovered `import rego.v2` corpus case that asserts a compile error
  - **When** compiled
  - **Then** each matches `want_error_code` and `want_error`; none may be excluded

#### Feature: Types and schemas

- **Scenario:** E2E-P3-11 Schema annotations catch a type mismatch  `@A4 @in-process @gate`
  - **Given** `user.schema.json` bound to `input` via a `# METADATA` `schemas:` annotation
  - **And** the rule `p if input.user.age == "x"`
  - **When** compiled
  - **Then** a `rego_type_error` reports the number/string mismatch at the rule's location
  - **And** without the annotation the same module compiles

- **Scenario:** E2E-P3-12 `$ref` in schemas is resolved  `@A4 @in-process @gate`
  - **Given** a schema whose `user` property is `{"$ref": "#/definitions/user"}`
  - **When** it is added to `SchemaSet` and `input.user.role` is type-checked
  - **Then** the inferred type is `string`

#### Feature: Rule indexing

- **Scenario:** E2E-P3-13 `or` operands are indexed (OPA 1.23.0 behavior)  `@A5 @in-process @gate`
  - **Given** `allow if input.method == "GET" or input.method == "HEAD"` and a second rule `allow if input.method == "POST"`, both at V2
  - **When** the rule index is queried with `input.method = "HEAD"`
  - **Then** only the first rule is a candidate

- **Scenario:** E2E-P3-14 Equality indexing selects one of many rules  `@A5 @in-process @gate`
  - **Given** 100 rules `allow if input.method == "<M_i>"` with distinct methods
  - **When** queried with `input.method = "GET"`
  - **Then** exactly one candidate rule is returned

---

# Phase 4: Runtime and Facade

### Setup
- **Type**: inline
- **Local**: `dotnet test` takes one project per call, so run two invocations: `dotnet test tests/OpaNet.Runtime.Tests -c Debug` then `dotnet test tests/OpaNet.Conformance -c Debug` (or `dotnet test OpaNet.sln -c Debug` for both at once). To see the progress number locally: `dotnet test tests/OpaNet.Conformance -c Debug --logger "console;verbosity=detailed"` and look for `conformance.pass_count`.
- **CI runner**: GitHub-hosted `ubuntu-latest` and `windows-latest`, Debug / Release, `build.yml` job `build-and-test`.
- **Secrets**: none.
- **Pre-test bootstrap**: none. `goldens/eval.tar.gz` for the differential set is committed (generated off-gate).
- **Gate provisioning**: no connection env-var exists for this phase. Time and randomness are injected (`NodaTime.Testing.FakeClock`, `SeededRandom`, `TimeProvider`), cancellation is driven by test-owned `CancellationTokenSource`s, and the four builtin plug-in packages take `HttpMessageHandler` / `IDnsResolver` by injection, so no network, clock or DNS is touched. The corpus and `exclusions.json` are embedded.

### Scenarios

Covers: the evaluator (`evalNot`, `evalLogicalAnd`, `evalLogicalOr`), tracing for the editor's run panel, the skeleton builtin set, the public `RegoEngineBuilder -> RegoEngine -> PreparedQuery -> ResultSet` API (S1), and the conformance gate (S8, A5).

#### Feature: Embedder evaluates a v2 policy (S1)

- **Scenario Outline:** E2E-P4-01 The brief's public-API sample decides correctly  `@S1 @A5 @in-process @gate`
  - **Given** a `RegoEngineBuilder` with default options (Rego v2, `Capabilities.Supported`)
  - **And** `authz.rego` added with `AddModule("authz.rego", text)`
  - **When** `Build()`, then `Prepare("data.authz.allow")`, then `EvaluateAsync(<input>)` run
  - **Then** `ResultSet.Allowed` is `<allowed>`
  - **And** `ResultSet.IsUndefined` is `<undefined>`

| input | allowed | undefined |
| --- | --- | --- |
| `{"user":{"admin":true}}` | true | false |
| `{"user":{"admin":false}}` | true | false |
| `{"user":{"admin":false,"suspended":true}}` | false | true |
| `{"user":{"locked":true}}` | false | true |
| `{}` | true | false |

Note on rows 2 and 5: at v2, `not (input.user.suspended or input.user.locked)` succeeds when both refs are undefined, so a user who is neither admin nor suspended nor locked is allowed. This is the v2 `not` behavior the story ports; QA must not "fix" it.

- **Scenario:** E2E-P4-02 Compile failures surface OPA diagnostics through the facade  `@S1 @A4 @in-process @gate`
  - **Given** a builder with the module `package x` + `p if { x > 1 }`
  - **When** `Build()` is called
  - **Then** `RegoCompileException` is thrown
  - **And** its single `Errors[0]` has code `rego_unsafe_var_error`, message `var x is unsafe`, row 2

- **Scenario:** E2E-P4-03 Asking for the full OPA builtin set fails fast and says what is missing  `@A8 @D12 @in-process @gate`
  - **Given** `WithCapabilities(Capabilities.Opa_1_23_0)`
  - **When** `Build()` is called
  - **Then** `RegoConfigurationException` with code `opanet_missing_builtins` is thrown
  - **And** `MissingBuiltins` is sorted, contains `crypto.sha256`, and does not contain `count`

- **Scenario:** E2E-P4-04 v0 cannot be requested  `@D1 @in-process @gate`
  - **Given** a builder
  - **When** `WithRegoVersion((RegoVersion)0)` is called
  - **Then** `ArgumentOutOfRangeException` is thrown whose message contains `opanet_invalid_rego_version`

- **Scenario:** E2E-P4-05 One prepared query is safe to share across threads  `@S1 @in-process @gate`
  - **Given** one `PreparedQuery` for `data.authz.allow`
  - **When** 64 `EvaluateAsync` calls run in parallel, alternating inputs `{"user":{"admin":true}}` and `{"user":{"suspended":true}}`
  - **Then** every admin call returns `Allowed = true` and every suspended call returns undefined
  - **And** no call throws

#### Feature: v2 `not` is a per-module behavior switch (S2)

- **Scenario Outline:** E2E-P4-06 Identical text evaluates differently at v1 and v2  `@S2 @A3 @in-process @gate`
  - **Given** `negation.rego` built with `WithRegoVersion(<baseline>)`
  - **When** `data.neg.deny` is evaluated with input `<input>`
  - **Then** the result is `<result>`

| baseline | input | result |
| --- | --- | --- |
| V2 | `{"user":{}}` | `true` (undefined intermediate makes `not` succeed) |
| V1 | `{"user":{}}` | undefined (rule fails) |
| V2 | `{"user":{"roles":[]}}` | `true` |
| V1 | `{"user":{"roles":[]}}` | `true` |
| V2 | `{"user":{"roles":["dev"]}}` | undefined |

- **Scenario:** E2E-P4-07 Every discovered v2 corpus file passes end to end  `@A3 @in-process @gate`
  - **Given** every corpus file containing `import rego.v2`
  - **When** run through the facade with the skeleton builtins
  - **Then** every case passes
  - **And** none is excluded or classified `unsupported_builtin` (v2 coverage rule, `architecture.md` 2.3.1)

#### Feature: Logical operators

- **Scenario:** E2E-P4-08 `or` short-circuits  `@A3 @in-process @gate`
  - **Given** a counting test builtin `t.count()` registered through `ConfigureBuiltins`
  - **And** `p if true or t.count()` at V2
  - **When** `data.x.p` is evaluated
  - **Then** the result is `true`
  - **And** `t.count` was invoked 0 times

- **Scenario:** E2E-P4-09 `or` never branches evaluation  `@A3 @in-process @gate`
  - **Given** `s contains 1 if input.a or input.b` at V2 and input `{"a":true,"b":true}`
  - **When** `data.x.s` is evaluated with `Trace = Full`
  - **Then** the result is the set `{1}`
  - **And** the trace shows exactly one `Exit` for the rule body

#### Feature: Evaluation errors, limits and tracing

- **Scenario Outline:** E2E-P4-10 Eval-time errors carry OPA codes  `@A5 @in-process @gate`
  - **Given** the module `<module>`
  - **When** `<query>` is evaluated
  - **Then** `RegoEvalException` with code `<code>` is thrown and its message equals upstream text

| module | query | code |
| --- | --- | --- |
| `p := 1 if true` and `p := 2 if true` | `data.x.p` | `eval_conflict_error` |
| `p := count(input.n)` with input `{"n":1}` (type known only at runtime) | `data.x.p` | `eval_type_error` |
| `p := input.a / input.b` with input `{"a":1,"b":0}` | `data.x.p` | `eval_builtin_error` (divide by zero) |

- **Scenario:** E2E-P4-11 Deadlines cancel evaluation  `@A5 @in-process @gate`
  - **Given** a test-only builtin that waits on `BuiltinContext.CancellationToken`
  - **And** `EvalOptions.Timeout = 100 ms` driven by a fake `TimeProvider`
  - **When** evaluation enters the builtin and the fake time advances 100 ms
  - **Then** `RegoEvalException` with code `eval_cancel_error` is thrown
  - **And** `opanet.eval.duration` records one measurement tagged `outcome=cancelled`

- **Scenario:** E2E-P4-12 Trace feeds the run panel and is capped  `@S6 @A5 @in-process @gate`
  - **Given** a policy whose evaluation emits more than 50,000 trace events and `EvalOptions.Trace = Full`
  - **When** evaluated
  - **Then** `ResultSet.Trace` holds exactly 50,000 events and `ResultSet.TraceTruncated` is `true`
  - **And** with `Trace = Off` the same evaluation returns `Trace = null`

- **Scenario:** E2E-P4-13 Trace events carry locations the canvas can map  `@S6 @in-process @gate`
  - **Given** `authz.rego` and input `{"user":{"admin":true}}` with `Trace = Full`
  - **When** evaluated
  - **Then** at least one `Exit` event has a `Location` whose row and column fall on `input.user.admin`
  - **And** no event has a `Location` on `input.user.suspended` (short-circuit)

#### Feature: Skeleton builtins (supported profile)

- **Scenario Outline:** E2E-P4-14 Builtins match Go behavior  `@A8 @in-process @gate`
  - **Given** an empty policy
  - **When** the query `<query>` is evaluated
  - **Then** the single result value is `<value>`

| query | value |
| --- | --- |
| `sprintf("%v\|%d\|%.2f\|%q", [[1,"a"], 42, 3.14159, "x"])` | `"[1, \"a\"]\|42\|3.14\|\"x\""` |
| `json.unmarshal("12345678901234567890") + 1` | `12345678901234567891` |
| `substring("\ud83d\ude00abc", 1, 2)` | `"ab"` |
| `count("\ud83d\ude00a")` | `2` |
| `format_int(255, 16)` | `"ff"` |
| `object.union({"a":1}, {"a":2,"b":3})` | `{"a":2,"b":3}` |
| `sort([3, "a", null, 1])` | `[null, 1, 3, "a"]` |

(`\|` above is a markdown escape for the `|` character inside the format string.)

- **Scenario:** E2E-P4-15 Plug-in packages add nothing to the profile in this story  `@A8 @in-process @gate`
  - **Given** two registries, one with and one without `AddCryptoBuiltins`, `AddNetBuiltins`, `AddGraphQLBuiltins`, `AddJsonSchemaBuiltins`
  - **When** `Capabilities.CreateSupported` is computed for both
  - **Then** the two profiles are equal

#### Feature: Conformance gate (S8) and differential parity

- **Scenario:** E2E-P4-16 Zero unclassified conformance failures  `@S8 @A5 @in-process @gate`
  - **Given** the full embedded corpus and `FacadeConformanceTarget`
  - **When** `dotnet test tests/OpaNet.Conformance` runs
  - **Then** every case is Passed, Inconclusive with an `exclusions.json` reason, or Inconclusive `unsupported_builtin: <name>`
  - **And** zero cases fail
  - **And** `conformance.pass_count`, `conformance.excluded_count` and `conformance.unsupported_count` are logged and sum to the total case count

- **Scenario:** E2E-P4-17 Unsupported builtins are classified, not excluded  `@S8 @A5 @in-process @gate`
  - **Given** a corpus case whose module calls `crypto.sha256`
  - **When** it runs
  - **Then** it is reported `Inconclusive("unsupported_builtin: crypto.sha256")`
  - **And** it is counted in `unsupported_count`, not in `excluded_count`

- **Scenario:** E2E-P4-18 Differential set equals `opa eval` output  `@A6 @golden @gate`
  - **Given** every policy in `testdata/opa-1.23.0/differential/` and its committed `goldens/eval` entry
  - **When** evaluated through the facade and serialized in the `opa eval --format json` shape
  - **Then** each output equals its golden (v2 `and`/`or`/`not` cases, numbers beyond float64, code-point string indexing)

#### Feature: Engine telemetry

- **Scenario:** E2E-P4-19 Spans and metrics use the contracted names  `@A18 @in-process @gate`
  - **Given** an `ActivityListener` and a `MeterListener` subscribed to `OpaNet.Rego`
  - **When** one engine is built and one query evaluated successfully
  - **Then** activities `rego.compile` and `rego.eval` are observed
  - **And** `opanet.compile.duration` (tags `outcome=ok`, `rego_version=2`) and `opanet.eval.duration` (tag `outcome=ok`) each record one measurement

---

# Phase 5: Bundles and CLI

### Setup
- **Type**: compose
- **Local**: bundle tests live in `tests/OpaNet.Runtime.Tests` (there is no separate bundle test project) and CLI tests in `tests/OpaNet.Cli.Tests`, so run two invocations:
  - `dotnet test tests/OpaNet.Cli.Tests -c Debug`
  - `dotnet test tests/OpaNet.Runtime.Tests -c Debug --filter "FullyQualifiedName~OpaNet.Runtime.Tests.Bundles"`

  `dotnet test OpaNet.sln -c Debug` also covers both. To try the CLI by hand, run `dotnet run --project src/OpaNet.Cli -- eval -d <dir> -i <file> data.authz.allow`. The optional compose path is `pwsh tests/e2e/run-compose.ps1 -Phase bundles-and-cli` (section 0.1 orchestration script).
- **CI runner**:
  - Env-var-unset path: GitHub-hosted `ubuntu-latest` and `windows-latest`, Debug / Release, `build.yml` job `build-and-test`.
  - Compose path: job `e2e-compose` on `ubuntu-latest`, matrix entry `bundles-and-cli`.
- **Secrets**: none.
- **Pre-test bootstrap**:
  - Env-var-unset path: none. `goldens/cli/**` is committed (generated off-gate).
  - Compose path: `tests/e2e/bundles-and-cli/docker-compose.yml` starts one service:
    - `tests`: image `mcr.microsoft.com/dotnet/sdk:10.0`, `user: "1000:1000"`. The repo is bind-mounted read-only at `/src`.
    - Writable locations, all `tmpfs` owned by uid 1000:
      - `/work`: the git working copy plus every restore, `obj/`, `bin/` and `TestResults/` output; also `HOME`, `DOTNET_CLI_HOME` and `NUGET_PACKAGES` (section 0.1).
      - `/e2e-fs`: `uid=1000,gid=1000,mode=0700,size=1g`, with `OPANET_E2E_FS_ROOT=/e2e-fs`.
    - Its entry script `tests/e2e/bundles-and-cli/run-tests.sh` clones `/src` to `/work/repo`, restores, then runs `dotnet test OpaNet.sln -c Release --no-restore --filter "FullyQualifiedName~OpaNet.Cli.Tests|FullyQualifiedName~OpaNet.Runtime.Tests.Bundles"` from `/work/repo`. Nothing is written under `/src`.
    - This puts the `@local-fs` scenarios (E2E-P5-05, P5-11, P5-12) on a case-sensitive Linux file system as a non-root user.
- **Gate provisioning**:
  - The connection env-var is `OPANET_E2E_FS_ROOT`. When it is unset (the gate), the real-disk scenarios (`@local-fs`, A11b / A12b) provision in-process: `TempDirFixture` creates its own directory under the OS temp dir and deletes it on dispose. No pre-existing path and no docker are assumed.
  - Logic scenarios run through `CliApp.Run(args, IConsole, IFileSystemView)` with `InMemoryFileSystemView`, and through `InMemoryBundleSource` / `TarGzBundleSource(MemoryStream)`, on both paths.

### Scenarios

Covers: bundle read/write with per-file `rego_version` (directory and `.tar.gz`), and the `opanet` CLI commands `eval`, `fmt`, `check`, `parse`, `build` (S7). `opanet test` is follow-on (`architecture.md` 7).

#### Feature: Bundles

- **Scenario Outline:** E2E-P5-01 Effective Rego version follows the documented precedence  `@A11a @in-process @gate`
  - **Given** an in-memory bundle with manifest `<manifest>` and module `<path>` whose text `<import>`
  - **When** the bundle is read
  - **Then** the module's `EffectiveVersion` is `<version>`

| manifest | path | import | version |
| --- | --- | --- | --- |
| `{"rego_version":1,"file_rego_versions":{"v2/*.rego":2}}` | `v2/a.rego` | has none | V2 (file glob wins) |
| `{"rego_version":1,"file_rego_versions":{"v2/*.rego":2}}` | `b.rego` | has none | V1 (manifest) |
| `{}` | `c.rego` | contains `import rego.v2` | V2 |
| `{}` | `d.rego` | has none | V2 (engine default, D1) |
| `{"rego_version":1}` | `e.rego` | contains `import rego.v2` | V2 (in-module import upgrades V1) |

- **Scenario:** E2E-P5-02 tar.gz bundle round-trips in memory  `@A11a @in-process @gate`
  - **Given** a bundle with `authz.rego`, `data.json` `{"admins":["alice"]}` at `/authz`, and manifest `{"revision":"r1","roots":["authz"],"rego_version":2}`
  - **When** written with `BundleWriter` to a `MemoryStream` and read back via `TarGzBundleSource`
  - **Then** modules, data and manifest equal the originals
  - **And** writing the same bundle twice produces byte-identical archives (deterministic writer)

- **Scenario:** E2E-P5-03 Data outside the bundle roots is rejected  `@A11a @in-process @gate`
  - **Given** a manifest with `roots: ["authz"]` and a `data.json` placed at `/other`
  - **When** the bundle is read
  - **Then** reading fails with an error naming `/other` and the declared roots

- **Scenario:** E2E-P5-04 `data.yaml` merges like `data.json`  `@A11a @in-process @gate`
  - **Given** `authz/data.yaml` containing `admins: [alice]`
  - **When** the bundle is added to a builder and `data.authz.admins` is evaluated
  - **Then** the result is `["alice"]`

- **Scenario:** E2E-P5-05 Directory and archive on disk give the same decision  `@A11b @S7 @local-fs @gate`
  - **Given** a `TempDirFixture` containing a bundle directory `policy/` and the same bundle written as `bundle.tar.gz`
  - **When** each is loaded (`DirectoryBundleSource`, `TarGzBundleSource(File.OpenRead(...))`) and `data.authz.allow` is evaluated with `{"user":{"admin":true}}`
  - **Then** both return `true`

#### Feature: `opanet` CLI

- **Scenario:** E2E-P5-06 `eval` prints the `opa eval --format json` shape  `@A12a @S7 @golden @gate`
  - **Given** an in-memory file view with `policy/authz.rego` and `input.json` = `{"user":{"admin":true}}`
  - **When** `CliApp.Run(["eval","-d","policy/","-i","input.json","data.authz.allow","--format","json"])` runs
  - **Then** stdout equals the committed `goldens/cli/eval-authz.json`
  - **And** the exit code is 0

- **Scenario Outline:** E2E-P5-07 Exit codes follow `opa` conventions  `@A12a @in-process @gate`
  - **Given** an in-memory file view with `policy/authz.rego`
  - **When** `opanet <args>` runs
  - **Then** the exit code is `<exit>` and `<stream>` contains `<text>`

| args | exit | stream | text |
| --- | --- | --- | --- |
| `eval -d policy/ -i suspended.json data.authz.allow --fail` (`suspended.json` = `{"user":{"suspended":true}}`) | 1 | stdout | `{}` (undefined result shape) |
| `eval -d policy/ -i admin.json data.authz.allow --fail-defined` (`admin.json` = `{"user":{"admin":true}}`) | 1 | stdout | `"value": true` |
| `eval -d policy/ data.authz.allow --rego-version 0` | 2 | stderr | `opanet_invalid_rego_version` |
| `eval -d policy/ --no-such-flag data.authz.allow` | 2 | stderr | `no-such-flag` |
| `check policy/` with an added file `bad.rego` = `package b` + `p if { x > 1 }` | 1 | stdout | `rego_unsafe_var_error` |
| `eval -d policy/ data.authz.allow --capabilities caps/opa-1.23.0.json` (the vendored full `capabilities.json` placed in the view) | 2 | stderr | `opanet_missing_builtins` |

- **Scenario:** E2E-P5-08 v2 is the CLI default; `--rego-version 1` switches `not` semantics  `@S2 @A12a @in-process @gate`
  - **Given** `negation.rego` in `policy/` and input `{"user":{}}`
  - **When** `opanet eval -d policy/ -i input.json data.neg.deny --format json` runs, and again with `--rego-version 1`
  - **Then** the first run's value is `true`
  - **And** the second run's result is undefined

- **Scenario:** E2E-P5-09 `parse` and `fmt` match `opa` byte for byte  `@A12a @A2 @A7 @golden @gate`
  - **Given** `authz.rego` in an in-memory file view
  - **When** `opanet parse --format json authz.rego` and `opanet fmt authz.rego` run
  - **Then** stdout of `parse` equals `goldens/cli/parse-authz.json`
  - **And** stdout of `fmt` equals `goldens/cli/fmt-authz.rego`

- **Scenario:** E2E-P5-10 `check --strict -s` enforces a schema  `@A12a @A4 @in-process @gate`
  - **Given** `policy/age.rego` = `package age` + `p if input.user.age == "x"` and `schema/input.json` = `user.schema.json`
  - **When** `opanet check --strict -s schema/ policy/ --format json` runs
  - **Then** the exit code is 1 and the JSON lists one `rego_type_error` at `policy/age.rego` row 2

- **Scenario:** E2E-P5-11 `fmt -w` rewrites a real file in place and is idempotent  `@A12b @local-fs @gate`
  - **Given** an unformatted `a.rego` in a `TempDirFixture`
  - **When** `opanet fmt -w a.rego` runs with `PhysicalFileSystemView`, then runs again
  - **Then** after the first run the file equals the formatter output
  - **And** after the second run the file is byte-identical to the first result and its last-write time is unchanged

- **Scenario:** E2E-P5-12 `build` writes a bundle that `eval -b` reads (S7)  `@A12b @S7 @local-fs @gate`
  - **Given** a `TempDirFixture` with `policy/authz.rego` and `input.json`
  - **When** `opanet build -b policy/ -o bundle.tar.gz` runs, then `opanet eval -b bundle.tar.gz -i input.json data.authz.allow --format json`
  - **Then** `bundle.tar.gz` exists and its `.manifest` has `rego_version: 2`
  - **And** the eval output equals the output of `opanet eval -d policy/ -i input.json data.authz.allow --format json`

---

# Phase 6: Language Server

### Setup
- **Type**: inline
- **Local**: `dotnet test tests/OpaNet.LanguageServer.Tests -c Debug`. Property tests replay the committed seeds; to explore new seeds locally set the MSTest run parameter `BlockEditSeedCount` (default = committed seed list only).
- **CI runner**: GitHub-hosted `ubuntu-latest` and `windows-latest`, Debug / Release, `build.yml` job `build-and-test`.
- **Secrets**: none.
- **Pre-test bootstrap**: none. Fixture workspaces (`Fixtures/**`) and LSP response snapshots (`Snapshots/**`) are committed and embedded.
- **Gate provisioning**: no connection env-var exists for this phase. Each test opens a `LanguageServerSession` over an in-memory duplex `System.IO.Pipelines.Pipe` (no socket) and drives the 250 ms compile debounce through a fake `IDebounceScheduler`, so no real clock or transport is required.

### Scenarios

Covers: the C# LSP server behind the web editor's IntelliSense (diagnostics, completion, hover, signature help, formatting, document symbols) and the two canvas methods `rego/blockModel` and `rego/applyBlockEdit` plus `rego/schemaTree`. Definition, references, rename, semantic tokens and code actions are follow-on (`architecture.md` 7) and must **not** be advertised.

#### Feature: Session and diagnostics (S3)

- **Scenario:** E2E-P6-01 `initialize` advertises only committed features  `@A13 @in-process @gate`
  - **Given** a client sending `initialize` with `initializationOptions { workspaceId: "w1", defaultRegoVersion: 2 }`
  - **When** the server replies
  - **Then** capabilities include completion, hover, signatureHelp, documentFormatting, documentRangeFormatting, documentSymbol and incremental text sync
  - **And** capabilities do not include definition, references, rename, semanticTokens or codeAction

- **Scenario:** E2E-P6-02 Syntax diagnostics are immediate; compile diagnostics follow the debounce  `@S3 @A13 @in-process @gate`
  - **Given** `roles.rego` open at version 1 with no diagnostics
  - **When** `didChange` (version 2) replaces `input.user.role == "admin"` with `input.user.role ==`
  - **Then** a `publishDiagnostics` for version 2 with one `rego_parse_error` arrives before the fake scheduler is advanced
  - **And** after changing the text back (version 3) and advancing the scheduler past 250 ms, a `publishDiagnostics` for version 3 with zero diagnostics arrives

- **Scenario:** E2E-P6-03 Newer versions cancel older compile work  `@S3 @in-process @gate`
  - **Given** two `didChange` notifications (versions 2 and 3) inside one debounce window
  - **When** the fake scheduler is advanced past 250 ms
  - **Then** the compiler ran once, for version 3 only
  - **And** `opanet.lsp.diagnostics.lag` recorded one measurement

- **Scenario:** E2E-P6-04 Empty canvas slots read as a friendly diagnostic  `@A13 @A14 @in-process @gate`
  - **Given** a document containing `allow if input.user.role == __slot_3__`
  - **When** compile diagnostics are published
  - **Then** the diagnostic has code `rego_unsafe_var_error` and message `Empty slot: choose a value`
  - **And** its range covers exactly `__slot_3__`

#### Feature: IntelliSense

- **Scenario Outline:** E2E-P6-05 Completion is driven by baseline, profile, workspace and schema  `@A13 @in-process @gate`
  - **Given** `roles.rego` plus `user.schema.json` bound to `input` in workspace `w1`
  - **When** completion is requested at `<position>`
  - **Then** the items include `<included>` and exclude `<excluded>`

| position | included | excluded |
| --- | --- | --- |
| after `x := co` in a new rule | `count`, `concat`, `contains` | -- |
| after `x := cry` in a new rule | -- | any label starting `crypto.` |
| after `input.us` | `user` | -- |
| after `input.user.` | `role` (detail `string`), `admin` (detail `boolean`) | -- |
| start of a body line in a V2 module | `not`, `some`, `every` | -- |
| after `allow if input.a ` in a V2 module | `and`, `or` | -- |
| after `allow if input.a ` in a V1 module without `import rego.v2` | -- | `and`, `or` |
| after `data.roles.` | `allow`, `audit` | -- |

- **Scenario:** E2E-P6-06 IntelliSense survives a broken neighbor  `@A13 @in-process @gate`
  - **Given** a module whose rule 1 is syntactically broken
  - **When** completion is requested inside rule 2 after `co`
  - **Then** `count` is returned
  - **And** hover on a ref in rule 2 still returns its inferred type

- **Scenario:** E2E-P6-07 Hover and signature help come from the type checker and builtin table  `@A13 @in-process @gate`
  - **Given** `roles.rego` with `user.schema.json`
  - **When** hover is requested on `role` in `input.user.role`, and signature help inside `sprintf(|`
  - **Then** hover shows type `string`
  - **And** signature help shows `sprintf` with parameters `format` (string) and `values` (array), result `string`, and the first parameter active

- **Scenario:** E2E-P6-08 Formatting and outline  `@A13 @A7 @in-process @gate`
  - **Given** a badly indented copy of `roles.rego`
  - **When** `textDocument/formatting` and `textDocument/documentSymbol` are requested
  - **Then** applying the returned edits yields the bytes `opanet fmt` produces for the same text
  - **And** documentSymbol returns package `roles` with children `allow` and `audit`

- **Scenario:** E2E-P6-09 LSP responses match committed snapshots  `@A13 @golden @gate`
  - **Given** the `broken-and-valid` fixture workspace
  - **When** every file is opened, the scheduler drained, and completion, hover, signatureHelp, formatting and documentSymbol requested at the fixture positions
  - **Then** every response equals its committed `Snapshots/**` file

- **Scenario:** E2E-P6-10 Schema tree for the palette  `@A13 @in-process @gate`
  - **Given** workspace `w1` with `user.schema.json` bound to `input`
  - **When** `rego/schemaTree { workspaceId: "w1" }` is requested
  - **Then** the tree contains `input.user.role` with type `string` and `input.items` with type `array`

#### Feature: Block projection (text -> canvas)

- **Scenario:** E2E-P6-11 The brief's v2 sample projects to a condition tree  `@A14 @in-process @gate`
  - **Given** `authz.rego` open
  - **When** `rego/blockModel` is requested
  - **Then** `regoVersion` is 2, `package` is `authz`, and rule `allow` has kind `boolean`
  - **And** its body is an `all` group (not explicit) with one child: an `any` group whose children are a `code` block with text `input.user.admin` (bare refs have no dedicated block, `architecture.md` 3.6.1) and a `none` group whose child is an `any` group of two `code` blocks (`input.user.suspended`, `input.user.locked`)
  - **And** every `code` block's `text` equals the source slice at its `range`

- **Scenario:** E2E-P6-12 Mixed constructs project with a Code fallback, never a rejection  `@A14 @in-process @gate`
  - **Given** `roles.rego` with an added rule `ids := [u.id | some u in input.users]`
  - **When** projected
  - **Then** `allow`'s body is an `all` group with a `compare` (`==`) and an `any` group of two `compare` blocks
  - **And** `audit`'s body contains a `none` group with `explicitBody: true`
  - **And** the comprehension rule appears as a rule whose body is a single `code` block with the exact source text

- **Scenario:** E2E-P6-13 Every v2 corpus module projects  `@A14 @in-process @gate`
  - **Given** every discovered v2 corpus module
  - **When** projected
  - **Then** no exception occurs and every `code` block's `text` equals the source slice at its `range`

- **Scenario:** E2E-P6-14 Block ids are stable across unrelated edits  `@A14 @in-process @gate`
  - **Given** `roles.rego` projected at version 1
  - **When** the text of rule `audit` changes (version 2) and the module is re-projected
  - **Then** every block id inside rule `allow` is unchanged

- **Scenario:** E2E-P6-15 A broken rule goes stale, its neighbor stays live  `@A14 @S3 @in-process @gate`
  - **Given** `roles.rego` projected at version 1
  - **When** rule `audit` gets a syntax error at version 2 and `rego/blockModel` is requested
  - **Then** `staleScope` is `rules` and `staleRuleIds` lists only `audit`'s id
  - **And** `audit` is `readOnly` and equals its version-1 projection
  - **And** `allow` is fresh and editable

- **Scenario:** E2E-P6-16 A broken package line makes the whole model stale  `@A14 @in-process @gate`
  - **Given** `roles.rego` projected at version 1
  - **When** the `package` line is broken at version 2
  - **Then** `staleScope` is `module` and every rule id is in `staleRuleIds`

- **Scenario:** E2E-P6-17 A broken rule with no history projects as a read-only Code rule  `@A14 @in-process @gate`
  - **Given** a new document whose second rule is broken from the first `didOpen`
  - **When** projected
  - **Then** that rule is `RuleBlock { kind: "code", body: null, readOnly: true }` and `text` equals the current source slice

- **Scenario:** E2E-P6-18 Unknown document  `@A14 @in-process @gate`
  - **Given** a session with no document `file:///nope.rego`
  - **When** `rego/blockModel` is requested for it
  - **Then** the JSON-RPC error code is `-32602`

#### Feature: Block edits (canvas -> text)

- **Scenario:** E2E-P6-19 Dropping a schema field onto a group (S4)  `@S4 @A14 @in-process @gate`
  - **Given** `roles.rego` at version 7 and the id `b12` of `allow`'s top-level `all` group
  - **When** `rego/applyBlockEdit { uri, version: 7, op: "insert", parent: "b12", index: 2, payload: compare(input.user.role == empty) }` is sent
  - **Then** the reply is `{ kind: "applied", version: 7 }` with one `TextEdit` inserting `input.user.role == __slot_<n>__`
  - **And** the bytes before and after the edited range are unchanged (prefix/suffix comparison)
  - **And** after applying the edit via `didChange` (version 8), `rego/blockModel` shows a new `compare` whose right operand is `{ kind: "empty", expectedType: "string" }`

- **Scenario:** E2E-P6-20 `applyBlockEdit` is pure  `@A14 @in-process @gate`
  - **Given** `roles.rego` at version 7
  - **When** an applicable `applyBlockEdit` is sent but no `didChange` follows
  - **Then** `rego/blockModel` still reports version 7 with the original rules

- **Scenario:** E2E-P6-21 Filling the slot replaces the placeholder  `@S4 @A14 @in-process @gate`
  - **Given** the module after E2E-P6-19 at version 8
  - **When** `setOperand` targets the empty operand with `{ kind: "literal", text: "\"auditor\"" }`
  - **Then** the edit replaces `__slot_<n>__` with `"auditor"` only
  - **And** after `didChange` the "Empty slot" diagnostic is gone

- **Scenario Outline:** E2E-P6-22 Planner rejections are typed and leave text untouched  `@S5 @A14 @in-process @gate`
  - **Given** `<state>`
  - **When** `<edit>` is sent
  - **Then** the reply is `{ kind: "rejected", code: "<code>" }` with a non-empty `reason` and no edits

| state | edit | code |
| --- | --- | --- |
| `allow` body contains a non-explicit `any` group `b20` | `insert` iterate `some x in input.items` into `b20` | `scope_binding_in_operand` |
| same | `insert` assign `x := 1` into `b20` | `scope_binding_in_operand` |
| a `code` condition block | `setOperand` targeting it | `unmodelled_target` |
| any | `delete` with `target: "b999"` | `unknown_block` |
| any | `insert` with both `target` and `parent` set | `invalid_payload` |
| any | `setOperand` whose `text` parses as a term on its own but creates a new error node at the target position (fixture `would-break.json`) | `would_break_syntax` |

Stale-address rejections (`stale_target`, `stale_model`) have their own outlines, E2E-P6-29 and E2E-P6-30. Every op and every addressing slot is covered there, so a planner that checks only `move` or only `insertRule` fails.

- **Scenario Outline:** E2E-P6-29 Every id that lands in a stale rule is rejected with `stale_target`, while fresh rules stay editable  `@S3 @A14 @in-process @gate`
  - **Given** fixture `stale-matrix.rego` (section 0.4), projected at version 1. Ids from the version-1 projection:
      - `review` rule: `r3`.
      - Its top `all` group: `g3`.
      - First compare: `c31`.
      - Nested `any` group: `a32`.
      - Compares inside `a32`: `c33`, `c34`.
      - `allow`'s top group: `g1`; its first compare: `c11`; its `any` group (`input.method == "GET" or input.method == "HEAD"`): `a12`, holding compares `c13` and `c14`.
  - **And** at version 2 `review` alone has a syntax error (a dangling `==` appended to its last line). `rego/blockModel` reports `staleScope: "rules"` and `staleRuleIds: ["r3"]`, and `allow` stays fresh with the same ids.
  - **When** `applyBlockEdit` is sent at version 2 with `<op>`, addressed as `<addressing>`
  - **Then** the reply is `{ kind: "rejected", code: "stale_target" }`, its `reason` names the stale id `<stale id>`, and `edits` is empty
  - **And** the version-2 text is byte-identical before and after the request

| op | addressing | stale slot exercised | stale id |
| --- | --- | --- | --- |
| `insert` | `parent: "g3"`, `index: 0`, payload compare | parent = stale top-level group | `g3` |
| `insert` | `parent: "a32"`, `index: 1`, payload compare | parent = nested group inside a stale rule | `a32` |
| `move` | `target: "c31"`, `parent: "g1"`, `index: 0` | source in a stale rule, destination fresh | `c31` |
| `move` | `target: "c11"`, `parent: "a32"`, `index: 0` | source fresh, destination in a stale rule | `a32` |
| `move` | `target: "c33"`, `parent: "a32"`, `index: 1` | source and destination both stale (reorder inside the stale rule) | `c33` |
| `delete` | `target: "c34"` | target = nested child of a stale group | `c34` |
| `delete` | `target: "r3"` | target = the stale rule itself | `r3` |
| `setGroupKind` | `target: "a32"`, payload `{ kind: "all" }` | target = stale group | `a32` |
| `setOperator` | `target: "c31"`, payload `{ op: "!=" }` | target = stale compare | `c31` |
| `setOperand` | `target: "c33"`, payload `{ slot: "right", operand: { kind: "literal", text: "\"PUT\"" } }` | target = nested compare in a stale rule | `c33` |
| `wrapInGroup` | `target: "c31"`, payload `{ ids: ["c31","a32"], groupKind: "any", explicitBody: false }` | target and `payload.ids` stale | `c31` |
| `wrapInGroup` | `target: "c11"`, payload `{ ids: ["c11","c33"], groupKind: "any", explicitBody: false }` | target fresh, an id **inside `payload`** stale | `c33` |

  - **And** (same test, after all rows) `setOperator` `target: "c13"` payload `{ op: "!=" }` at version 2 replies `applied`. Its single edit changes only the `==` bytes of `c13` (prefix/suffix comparison, `architecture.md` 9.2 rule 3). This proves a stale neighbor never blocks a fresh rule in the same version.
  - **And** a stale id never yields `unknown_block`: `r3`, `g3`, `c31`, `a32`, `c33` and `c34` are known through the last-good projection. They are rejected as `stale_target`, while `b999` in E2E-P6-22 stays `unknown_block`.

- **Scenario Outline:** E2E-P6-30 A module-level error rejects every op with `stale_model` before any other check  `@S3 @A14 @in-process @gate`
  - **Given** `stale-matrix.rego` projected at version 1 (ids as in E2E-P6-29, all fresh)
  - **And** at version 2 `<module error>`, so `rego/blockModel` reports `staleScope: "module"` with every rule id in `staleRuleIds`
  - **When** `applyBlockEdit` is sent at version 2 with `<op>` and `<addressing>`, each of which would be **applicable** against the version-1 projection
  - **Then** the reply is `{ kind: "rejected", code: "stale_model" }` with no edits
  - **And** the text is byte-identical before and after

| module error | op | addressing |
| --- | --- | --- |
| the `package` line is broken (E2E-P6-16) | `insert` | `parent: "g1"`, `index: 0`, payload compare |
| same | `move` | `target: "c13"`, `parent: "g1"`, `index: 0` |
| same | `delete` | `target: "c11"` |
| same | `setGroupKind` | `target: "a32"`, payload `{ kind: "all" }` |
| same | `setOperator` | `target: "c11"`, payload `{ op: "!=" }` |
| same | `setOperand` | `target: "c11"`, payload `{ slot: "right", operand: { kind: "literal", text: "\"root\"" } }` |
| same | `wrapInGroup` | `target: "c11"`, payload `{ ids: ["c11","a12"], groupKind: "all", explicitBody: true }` |
| same | `insertRule` | no `target` / `parent`, payload `NewRule` `deny if { }` |
| the `import rego.v2` line is broken to `import rego.` | `insertRule` | no `target` / `parent`, payload `NewRule` `deny if { }` |
| same | `insert` | `parent: "g1"`, `index: 0`, payload compare |
| the `package` line is broken | `delete` | `target: "b999"` (an unknown id) -- `stale_model` still wins because it is checked first (`tech-spec.md` 7.2.4 order) |

- **Scenario:** E2E-P6-23 The same Iterate block is accepted inside an explicit body  `@S5 @A14 @in-process @gate`
  - **Given** a `any` group whose first operand is an explicit body `{ ... }` with id `b30`
  - **When** `insert` iterate `some x in input.items` into `b30`
  - **Then** the reply is `applied`

- **Scenario:** E2E-P6-24 Version mismatch is ContentModified  `@A14 @in-process @gate`
  - **Given** the server at version 9
  - **When** `applyBlockEdit` names `version: 8`
  - **Then** the JSON-RPC error code is `-32801`

- **Scenario:** E2E-P6-25 Stale rule does not block edits to a fresh rule  `@A14 @in-process @gate`
  - **Given** `audit` stale and `allow` fresh at version 4
  - **When** `setOperator` changes `allow`'s first compare from `==` to `!=`
  - **Then** the reply is `applied` and only that operator's bytes change

- **Scenario Outline:** E2E-P6-26 Inspector group-kind changes rewrite operators  `@A14 @in-process @gate`
  - **Given** the group `<group>`
  - **When** `setGroupKind` sets it to `<kind>`
  - **Then** the source of that group becomes `<after>`

| group | kind | after |
| --- | --- | --- |
| `input.method == "GET" or input.method == "HEAD"` | `all` | `input.method == "GET" and input.method == "HEAD"` |
| `input.a and input.b` (as an operand) | `none` | `not { input.a and input.b }` |
| `not { input.user.internal }` | `all` | `input.user.internal` |

- **Scenario:** E2E-P6-27 No-op and random edits round-trip (property)  `@A14 @in-process @gate`
  - **Given** every v2 corpus module and the committed seeds
  - **When** a no-op `setOperator` (same operator) is applied, and separately a random valid `BlockEdit` per seed
  - **Then** the no-op returns edits that leave the text byte-identical
  - **And** each random edit changes the re-projected `ModuleModel` by exactly that edit and preserves all bytes outside the edited range
  - **And** a failing seed is printed so it can be added to the committed list

- **Scenario:** E2E-P6-28 Generated wire types are current  `@A14 @A16 @golden @gate`
  - **Given** the C# wire records
  - **When** `ProtocolGen` runs in memory
  - **Then** its output equals the committed `web/designer/src/lsp/protocol.ts`

---

# Phase 7: Designer Host

### Setup
- **Type**: compose
- **Local**: `dotnet test tests/OpaNet.Designer.Host.Tests -c Debug`.
  - To poke the host by hand: `dotnet run --project src/OpaNet.Designer.Host -- --urls http://127.0.0.1:0 --Workspace:Root <any empty dir>`, then read the port from the `Now listening on:` line.
  - Optional compose path: `pwsh tests/e2e/run-compose.ps1 -Phase designer-host` (section 0.1 orchestration script: build, then `volume-init` as a separate `run --rm`, then the monitored `up` of `designer-host` and `tests`, then `down -v`).
- **CI runner**:
  - Env-var-unset path: GitHub-hosted `ubuntu-latest` and `windows-latest`, Debug / Release, `build.yml` job `build-and-test`.
  - Compose path: job `e2e-compose` on `ubuntu-latest`, matrix entry `designer-host`.
- **Secrets**: none (no authentication by design, D11).
- **Pre-test bootstrap**: none on the env-var-unset path. On the compose path, `tests/e2e/designer-host/docker-compose.yml` builds `tests/e2e/designer-host/Dockerfile.host` and starts three services. All three share the named volumes `workspaces` (`/workspaces`) and `hosturl` (`/run/opanet`):
  - `volume-init` (one-shot, `profiles: ["init"]`): the host's runtime image as `user: "0:0"`, running `chown 1000:1000 /workspaces /run/opanet`, then exiting 0. It runs only in step 2 of `run-compose.ps1`, before and outside the monitored `up`.
  - `designer-host` (multi-stage build, `user: "1000:1000"`, no `depends_on`):
    - The `node` stage runs `npm ci && npm run build` in `web/designer`.
    - The `mcr.microsoft.com/dotnet/sdk:10.0` stage runs `dotnet publish src/OpaNet.Designer.Host -c Release` with those assets. This happens inside the image build, so nothing is written to the repo.
    - It runs on `mcr.microsoft.com/dotnet/aspnet:10.0` with `--urls http://127.0.0.1:0 --Workspace:Root /workspaces`. That root is fixed for the container's lifetime; tests never reconfigure it.
    - Its entry script `host-entry.sh` writes the logged `Now listening on:` address to `/run/opanet/host-url`.
    - Loopback binding is kept (D11) and there is no fixed port.
  - `tests` (`user: "1000:1000"`, no `depends_on`; ordering comes from `run-compose.ps1`):
    - Image `mcr.microsoft.com/dotnet/sdk:10.0` with `network_mode: "service:designer-host"`, so `127.0.0.1` is the host's own loopback.
    - Writable `/work` `tmpfs` copy of the repo (section 0.1), plus `OPANET_E2E_FS_ROOT=/workspaces`.
    - Entry script `tests/e2e/designer-host/run-tests.sh`:
      1. Clones `/src` to `/work/repo` and restores.
      2. Waits for `/run/opanet/host-url` and exports it as `OPANET_DESIGNER_HOST_URL`.
      3. Runs `dotnet test tests/OpaNet.Designer.Host.Tests -c Release --no-restore --filter "TestCategory=HostContract"` from `/work/repo`.
- **Gate provisioning**:
  - The connection env-var is `OPANET_DESIGNER_HOST_URL` (plus `OPANET_E2E_FS_ROOT` for `@local-fs`).
  - When it is unset (the gate), **every** scenario provisions in-process. It creates `DesignerHostFactory : WebApplicationFactory<Program>` (`Microsoft.AspNetCore.Mvc.Testing`), which runs the real ASP.NET Core pipeline on `TestServer` with an in-memory transport and **no socket**. `/lsp` is reached via `TestServer.CreateWebSocketClient()`.
  - Workspaces come from `HostWorkspace` (section 0.1 per-test workspace mapping): `FileSystemWorkspaceStore` rooted at a per-test `TempDirFixture` for `@local-fs` scenarios, otherwise `InMemoryWorkspaceStore`.
  - Time is a `FakeTimeProvider` registered through `ConfigureTestServices`, and configuration switches are in-memory overrides.
  - **Routing rule:** a scenario, or a single outline row, is tagged `TestCategory=HostContract` only when it needs **no** injected service, no configuration override and no host-global state. The published container runs default configuration and exposes no injection hook.
    - Host-contract set: E2E-P7-01, P7-04, P7-08, P7-09 (all rows are default-config by construction), P7-11, P7-12, P7-13. These go over real HTTP/WebSocket to `OPANET_DESIGNER_HOST_URL` when it is set, and to `DesignerHostFactory` when it is unset. All workspace ids, disk paths and cleanup come from `HostWorkspace`.
    - Always `DesignerHostFactory`, whether or not the env-var is set:
      - E2E-P7-02: binding options.
      - E2E-P7-03: web root fixture.
      - E2E-P7-05 and P7-06: throwing handler / session fault hook.
      - E2E-P7-07: the 16-session limit is host-global, and parallel contract tests on a shared host would perturb it.
      - E2E-P7-10 and P7-16: `FakeTimeProvider`, a test blocking builtin, `Designer:EvalEnabled=false`.
      - E2E-P7-14: `Designer:CanvasEnabled=false`.
      - E2E-P7-15: `ActivityListener` / `MeterListener`.

### Scenarios

Covers: `OpaNet.Designer.Host`, the ASP.NET Core process that serves the web editor: `/lsp` WebSocket bridge, `/api/v1/eval` for the run panel (S6), workspace file CRUD with etags, static designer assets, health, limits, kill switches and failure isolation (`architecture.md` 1.1.1). Local single-user, loopback only (D11).

#### Feature: Host basics

- **Scenario:** E2E-P7-01 Health reports the pinned OPA capabilities  `@A15a @designer-host @gate`
  - **Given** a host from `DesignerHostFactory`
  - **When** `GET /healthz`
  - **Then** the response is 200 with `status`, `version` and `opaCapabilities: "1.23.0"`

- **Scenario:** E2E-P7-02 The host binds loopback unless told otherwise  `@D11 @designer-host @gate`
  - **Given** the host's default configuration (no `Urls` override)
  - **When** the effective Kestrel endpoint configuration is read from the built `IConfiguration` / `KestrelServerOptions`
  - **Then** every configured endpoint address is `127.0.0.1`

- **Scenario:** E2E-P7-03 The SPA and its assets are served  `@A15a @designer-host @local-fs @gate`
  - **Given** `WebRootPath` set to a `TempDirFixture` directory holding `index.html` (`<div id="root"></div>`) and `assets/app.js`
  - **When** `GET /`, `GET /assets/app.js` and `GET /workspaces/w1` are requested
  - **Then** all return 200
  - **And** `/` and `/workspaces/w1` return the `index.html` body, and `/assets/app.js` has content type `text/javascript`

#### Feature: LSP over WebSocket

- **Scenario:** E2E-P7-04 Full canvas edit exchange over `/lsp` (S4 end to end)  `@S4 @A15a @designer-host @gate`
  - **Given** a `HostWorkspace` `{ws}` whose `DiskPath` holds `roles.rego`, and a WebSocket client connected to `/lsp`
  - **When** the client sends `initialize`, `didOpen`, `rego/blockModel`, then `rego/applyBlockEdit` inserting `compare(input.user.role == empty)` into `allow`'s top group, applies the returned edits locally and sends `didChange`
  - **Then** the next `rego/blockModel` (version + 1) contains the inserted `compare` with an `empty` right operand
  - **And** a `publishDiagnostics` for that version contains `Empty slot: choose a value`

- **Scenario:** E2E-P7-05 One failing request does not kill the session  `@A15a @designer-host @gate`
  - **Given** a session where a test-only handler registered via `ConfigureTestServices` throws
  - **When** that request is sent, followed by `textDocument/hover`
  - **Then** the first request receives a JSON-RPC error
  - **And** the hover succeeds on the same session
  - **And** `opanet.lsp.request.duration` recorded one measurement with `outcome=error`

- **Scenario:** E2E-P7-06 A faulted session is closed with 1011; others continue  `@A15a @designer-host @gate`
  - **Given** two open `/lsp` sessions A and B
  - **When** session A is driven into a session fault (test hook: a `ConfigureTestServices` extension method reports a corrupt `DocumentState` by throwing `SessionFaultException`, which calls `LanguageServerSession.Fault`; a second row sends a non-JSON-RPC frame)
  - **Then** A's socket closes with status 1011
  - **And** B still answers `textDocument/hover`, and `POST /api/v1/eval` still returns 200
  - **And** a client that drops without a close frame is logged as a disconnect, not a session fault, and no 1011 close is attempted

- **Scenario:** E2E-P7-07 Session limit  `@A15a @designer-host @gate`
  - **Given** 16 open `/lsp` sessions
  - **When** a 17th WebSocket upgrade is attempted
  - **Then** it receives 503 with code `opanet_session_limit` before the upgrade

#### Feature: Evaluation API for the run panel (S6)

- **Scenario:** E2E-P7-08 Evaluate unsaved buffers with a full trace  `@S6 @A15a @designer-host @gate`
  - **Given** a `HostWorkspace` `{ws}` whose saved `DiskPath/authz.rego` has `allow := false`
  - **When** `POST /api/v1/eval { workspaceId: "{ws}", modules: [<unsaved authz.rego from section 0.4>], input: {"user":{"admin":true}}, query: "data.authz.allow", trace: "full", timeoutMs: 5000 }`
  - **Then** the response is 200 with `results[0]` = `true` (the unsaved buffer wins), a non-empty `trace`, `metrics` and `durationMs`

- **Scenario Outline:** E2E-P7-09 Eval outcomes map to the contracted status codes (default configuration, host-contract)  `@S6 @A15a @designer-host @gate`
  - **Given** a host with **default** configuration: `DesignerHostFactory` when `OPANET_DESIGNER_HOST_URL` is unset, the compose `designer-host` when it is set. No injected service and no override is used.
  - **When** `POST /api/v1/eval` is sent with `<request>`
  - **Then** the status is `<status>` and the body carries `<code>`

| request | status | code |
| --- | --- | --- |
| module `p if { x > 1 }` | 422 | `errors[0].code = rego_unsafe_var_error` |
| module containing `__slot_3__` | 422 | `errors[0].code = rego_unsafe_var_error` |
| module calling `crypto.sha256` | 422 | `errors[0].code = rego_type_error` |
| two conflicting complete rules | 200 | `results: []`, `error.code = eval_conflict_error` |
| body `{ not json` | 400 | `opanet_invalid_request` |
| body without `query` | 400 | `opanet_invalid_request` |
| `regoVersion: 0` | 400 | `opanet_invalid_rego_version` |
| body of 1 MiB + 1 byte | 413 | `opanet_body_too_large` |

- **Scenario Outline:** E2E-P7-16 Eval outcomes that need an injected clock, builtin or switch (always `DesignerHostFactory`)  `@S6 @A15a @designer-host @gate`
  - **Given** `DesignerHostFactory` configured through `ConfigureTestServices` / in-memory configuration with `<injection>`. This holds even when `OPANET_DESIGNER_HOST_URL` is set, because the published container cannot accept these injections.
  - **When** `POST /api/v1/eval` is sent with `<request>`
  - **Then** the status is `<status>` and the body carries `<code>`

| injection | request | status | code |
| --- | --- | --- | --- |
| `FakeTimeProvider` + test blocking builtin `test.block()` registered via `ConfigureBuiltins` | module calling `test.block()`, `timeoutMs: 100`, fake time advanced 100 ms | 408 | `eval_cancel_error` |
| `Designer:EvalEnabled=false` (in-memory configuration) | a request that returns 200 in E2E-P7-08 | 503 | `opanet_eval_disabled` |

- **Scenario:** E2E-P7-10 `timeoutMs` is clamped to the 30 s maximum  `@A15a @designer-host @gate`
  - **Given** a `FakeTimeProvider` and a test blocking builtin
  - **When** eval is posted with `timeoutMs: 600000` and fake time advances 30 s
  - **Then** the response is 408 `eval_cancel_error`

#### Feature: Workspaces on the local file system

- **Scenario:** E2E-P7-11 Optimistic concurrency with etags on real files  `@A15b @designer-host @local-fs @gate`
  - **Given** a `HostWorkspace` `{ws}` with an empty `DiskPath` (section 0.1 per-test workspace mapping)
  - **When** `PUT /api/v1/workspaces/{ws}/files/authz.rego` is sent (201, etag E1), then again with `If-Match: E1` (200, etag E2), then a third time with `If-Match: E1`
  - **Then** the third PUT returns 412 `opanet_etag_mismatch`
  - **And** `DiskPath/authz.rego` on disk holds the second write's content
  - **And** `GET /api/v1/workspaces/{ws}/files` lists exactly `authz.rego` with etag E2
  - **And** after `HostWorkspace` disposal `DiskPath` no longer exists

- **Scenario Outline:** E2E-P7-12 Paths cannot escape the workspace directory  `@A15b @designer-host @local-fs @gate`
  - **Given** a `HostWorkspace` `{ws}` and a per-test suffix `<g>` (a fresh guid)
  - **When** `PUT /api/v1/workspaces/{ws}/files/<path>` is sent
  - **Then** the response is 400 `opanet_invalid_path`
  - **And** `<escape target>` does not exist, and `DiskPath` contains no new entry other than any `link` the test itself created

| path | escape target checked on disk |
| --- | --- |
| `..%2Fescape-<g>.rego` | `<parent of DiskPath>/escape-<g>.rego` |
| `sub%2F..%2F..%2Fescape-<g>.rego` | `<parent of DiskPath>/escape-<g>.rego` |
| an absolute path (`%2Ftmp%2Fescape-<g>.rego` on Linux, `C%3A%5Cescape-<g>.rego` on Windows) | that absolute path |
| `link%2Fescape-<g>.rego`, where the test created `DiskPath/link` pointing at a directory `O` = `<parent of DiskPath>/outside-<g>`, a sibling on the same filesystem that host and test both see (the shared `workspaces` volume on the compose path), which the test deletes in teardown (a symlink on Linux; a directory junction on Windows, which needs no elevation) | `O/escape-<g>.rego` |

- **Scenario:** E2E-P7-13 Delete then read  `@A15b @designer-host @local-fs @gate`
  - **Given** a `HostWorkspace` `{ws}` with `authz.rego` saved through `PUT /api/v1/workspaces/{ws}/files/authz.rego` (etag E1)
  - **When** `DELETE /api/v1/workspaces/{ws}/files/authz.rego` with `If-Match: E1`, then `GET` the same path
  - **Then** DELETE returns 200 and GET returns 404
  - **And** `DiskPath/authz.rego` does not exist

#### Feature: Kill switches and telemetry

- **Scenario:** E2E-P7-14 Canvas kill switch is advertised to the editor  `@A15a @designer-host @gate`
  - **Given** `Designer:CanvasEnabled=false`
  - **When** `initialize` is sent over `/lsp`
  - **Then** the result's experimental capabilities report `canvasEnabled: false`

- **Scenario:** E2E-P7-15 Session gauge and trace propagation  `@A18 @designer-host @gate`
  - **Given** a `MeterListener` and an `ActivityListener`
  - **When** a `/lsp` session opens and closes, and one `/api/v1/eval` request with a `traceparent` header is served
  - **Then** `opanet.lsp.sessions.active` records +1 then -1
  - **And** the `rego.eval` activity's parent trace id equals the `traceparent` trace id

---

# Phase 8: Web Designer

### Setup
- **Type**: inline
- **Local**: `cd web/designer && npm ci && npm test` (Vitest + jsdom). Node LTS as pinned by `web/designer/package.json` `engines`.
- **CI runner**: GitHub-hosted `ubuntu-latest` and `windows-latest` in `build.yml` job `build-and-test`, Node setup step running `npm ci && npm test && npm run build` in `web/designer` before `dotnet build`.
- **Secrets**: none.
- **Pre-test bootstrap**: `npm ci` from the committed `package-lock.json` (a build-time restore, not a test-time service).
- **Gate provisioning**: no connection env-var exists for this phase; the Vitest suite never contacts a host. The LSP connection is a mocked `MessageConnection` (or a mocked `WebSocket`), `fetch` is mocked for `/api/v1/*`, the Monaco text model is a real `monaco-editor` model or a mock implementing `pushEditOperations` / undo, and DOM rendering is jsdom inside the Node test process.

### Scenarios

Covers: the TypeScript single-page web editor (`web/designer`): Monaco text editor with IntelliSense over `/lsp`, block canvas rendering every block kind, the six drag-and-drop interactions, the mandatory version guard, inspector, schema tree, and the run panel with trace overlay. The gate's proof of designer behavior is this phase (A16) together with A14 and A15 (D10).

#### Feature: Editor shell and IntelliSense wiring

- **Scenario:** E2E-P8-01 The editor opens v2 by default  `@A16 @D1 @in-process @gate`
  - **Given** a mocked WebSocket and workspace `w1`
  - **When** the editor adapter starts
  - **Then** the first JSON-RPC message is `initialize` with `initializationOptions { workspaceId: "w1", defaultRegoVersion: 2 }`

- **Scenario:** E2E-P8-02 Reconnect after a host restart keeps unsaved text  `@A16 @in-process @gate`
  - **Given** two open Monaco models, one with unsaved edits
  - **When** the mocked socket closes with code 1011 (or drops entirely)
  - **Then** the client reconnects and sends `didOpen` for both models with their current (unsaved) text
  - **And** no buffer content is lost

- **Scenario:** E2E-P8-03 Save conflict is surfaced, not overwritten  `@A16 @in-process @gate`
  - **Given** a mocked `PUT` returning 412
  - **When** the user saves
  - **Then** the file list shows a conflict state and the buffer is kept

- **Scenario:** E2E-P8-04 Canvas kill switch falls back to text-only  `@A16 @in-process @gate`
  - **Given** an `initialize` result with `canvasEnabled: false`
  - **When** the layout renders
  - **Then** no canvas region exists and the Monaco editor fills the centre
  - **Status:** delivered by Stage 8.2 (`implementation-plan.md`, "canvas kill switch" scenario): `web/designer/src/canvas/blockModelSource.test.tsx`, "canvas kill switch (E2E-P8-04)", drives a real `LspConnection` over a mocked socket whose `initialize` result reports `canvasEnabled: false`.

- **Scenario:** E2E-P8-21 The published host contains the designer  `@A15a @A16 @local-fs @gate`
  - **Given** `dotnet publish src/OpaNet.Designer.Host -c Release -p:BuildDesigner=true -o artifacts/designer-host` has run from the repository root (the Release-ubuntu CI leg runs the same command followed by an assertion step)
  - **When** the assertion step inspects `artifacts/designer-host`
  - **Then** `wwwroot/index.html` exists and hosts the designer root element (`<div id="root">`)
  - **And** `index.html` references at least one `assets/*.js` file
  - **And** every `assets/*.js` and `assets/*.css` file it references exists in `wwwroot/assets`
  - Source: `implementation-plan.md` Stage 8.1, "published host contains the designer". This is the publish output that Phase 9 browser scenarios (E2E-P9-04..08) start the host from.

#### Feature: Read-only canvas

- **Scenario:** E2E-P8-05 Every block kind renders  `@A16 @in-process @gate`
  - **Given** a fixture `ModuleModel` containing every rule kind (incl. `code`), every condition kind (`all`, `any`, `none`, `compare`, `call`, `iterate`, `assign`, `code`) and every operand kind (incl. `empty`)
  - **When** rendered in jsdom
  - **Then** each block has a DOM node with its `data-block-id`
  - **And** the `code` card shows the exact `text` and an "Edit in text editor" action that reveals its `range` in Monaco
  - **Status:** gate: `tests/Features/harness-PORT-OPA-TO-.NET/web-designer/read-only-canvas.feature`, "renders every kind" (QA `roles.rego` fixture, `vitest/canvas-render.e2e.test.tsx`). It asserts the action is the card's only one, then clicks it on both `code` cards through the production wiring (`EditorBridge` -> `useCanvasSelection` -> `BlockCanvas`, `vitest/designer-wiring.tsx`) over a mocked Monaco editor: each click sets Monaco's selection to exactly the card's `range`, reveals it once, focuses Monaco and selects no canvas block.

- **Scenario:** E2E-P8-06 Stale rules are visibly stale and inert  `@A16 @S3 @in-process @gate`
  - **Given** a `ModuleModel` with `staleScope: "rules"` and `audit` in `staleRuleIds`
  - **When** rendered
  - **Then** `audit` is greyed with the badge "stale -- fix syntax errors" and has no drop targets or drag handles
  - **And** `allow` remains interactive
  - **Status:** gate: `read-only-canvas.feature`, "stale rendering" (`r-audit` stale; every other modelled rule keeps its drag handle and top-group drop target).

- **Scenario:** E2E-P8-20 A fresh Code rule is read-only to every gesture and emits no edit  `@A16 @in-process @gate`
  - **Given** a `ModuleModel` with `staleScope: "none"` and empty `staleRuleIds`, where:
    - Rule `allow` is a normal fresh rule.
    - Rule `legacy` is a `code` rule: `kind: "code"`, `readOnly: true`, `body: null`, `text` equal to its source slice. It is code because its head is one the projector does not model (`architecture.md` 3.6.3). It has no syntax error and is **not** in `staleRuleIds`, so nothing marks it stale.
  - **And** the same test is repeated with the projection of E2E-P6-17 (a broken rule with no last-good projection, served as `code`)
  - **And** the canvas is rendered in jsdom with a spy on the mocked LSP connection's `sendRequest`
  - **When** the user tries, in turn:
    1. Dragging a Comparison from the palette onto the `legacy` card.
    2. Dragging a schema field `input.user.role` onto the `legacy` card.
    3. Starting a drag on the `legacy` card itself.
    4. Dragging `allow`'s first compare onto the `legacy` card.
    5. Selecting `legacy` and pressing `Delete`.
    6. Opening the inspector on `legacy`.
  - **Then** the `legacy` card and every descendant node have no element matching `[data-drag-handle]` and no element matching `[data-drop-target]`
  - **And** the card's root has `draggable` absent or `"false"` and `aria-readonly="true"`
  - **And** during gestures 1, 2 and 4 the drag-and-drop layer reports no drop zone under the pointer, so no drop indicator is rendered over `legacy`
  - **And** gesture 3 does not start a drag (no drag overlay node is created)
  - **And** gesture 5 removes nothing and the inspector (gesture 6) shows `text` read-only, with "Edit in text editor" as its only action
  - **And** across all six gestures the spy records **zero** `rego/applyBlockEdit` requests, and the Monaco model's text and version are unchanged
  - **And** by contrast `allow`'s card exposes a `[data-drag-handle]` and `[data-drop-target]` for its top group, so the assertion is not vacuous

- **Scenario:** E2E-P8-07 Module-level staleness locks the canvas  `@A16 @in-process @gate`
  - **Given** `staleScope: "module"`
  - **When** rendered
  - **Then** a read-only banner is shown and no element has a drag handle
  - **Status:** gate: `read-only-canvas.feature`, "module read-only".

- **Scenario:** E2E-P8-08 Selection syncs both ways, but not through Code or stale rules  `@A16 @in-process @gate`
  - **Given** the rendered `roles.rego` model and a Monaco model
  - **When** the cursor moves into `allow`'s first compare, then into a `code` rule's range, then a canvas block is clicked
  - **Then** the matching compare block is selected first, nothing is selected for the `code` rule, and the click reveals the block's range in Monaco
  - **Status:** gate: `read-only-canvas.feature`, "selection syncs both ways, but not through code or stale rules" (`vitest/selection-sync.e2e.test.tsx` over the real `EditorBridge` and a mocked Monaco editor). Cursor to canvas: fresh compare, `code` rule, nested compare and `code` condition, with no Monaco call from any move. Canvas to Monaco: clicking `b-allow-any` selects only it and sets Monaco's selection to exactly its range and reveals it once, without focus; the reveal's own cursor move does not re-select the inner `b-allow-action`. Stale: after a refresh makes `r-audit` stale (the click selection survives), a cursor move onto `b-audit-msg` selects nothing.

#### Feature: Drag and drop editing

- **Scenario Outline:** E2E-P8-09 Each gesture sends exactly one block edit  `@A16 @S4 @in-process @gate`
  - **Given** the rendered `roles.rego` model and a mocked LSP connection
  - **When** the user performs `<gesture>`
  - **Then** exactly one `rego/applyBlockEdit` request is sent with `op = <op>` and the addressing in `<addressing>`

| gesture | op | addressing |
| --- | --- | --- |
| 1. drag a Comparison block from the palette into `allow`'s top group at index 1 | `insert` | `parent` = group id, `index` = 1, no `target` |
| 2. drag schema field `input.user.role` onto an `empty` operand slot | `setOperand` | `target` = operand's block, payload `{ kind: "ref", text: "input.user.role" }` |
| 3. drag schema field `input.user.role` onto a group | `insert` | payload compare `==` with left ref and right `empty` |
| 4. drag a compare from one group into another (or reorder) | `move` | `target` = moved block, `parent` + `index` = destination |
| 5. drag rule `audit` from the outline onto an operand slot | `setOperand` | payload `{ kind: "ref", text: "audit" }` |
| 6. change a group's kind from "Any of" to "All of" in the inspector | `setGroupKind` | `target` = group id, payload `{ kind: "all" }` |

  - **Status:** gate: `canvas-editing-interactions.feature`, "interaction mapping" (`vitest/canvas-editing.e2e.test.tsx` over the real `LspConnection`, `useBlockEdits`, headless `CanvasDndProvider`, `Palette`, `SchemaTree`, `BlockCanvas` and `Inspector` with a mocked LSP server). Each of the six gestures sends exactly one request at version 7, after the editor's version 7 reached the server, with the exact `op`/`parent`/`target`/`index`/payload and no text change.
- **Scenario:** E2E-P8-10 Applied edits form one undo stop  `@A16 @in-process @gate`
  - **Given** an `applied` reply with three `TextEdit`s for the current version
  - **When** the edits are applied and Monaco undo is invoked once
  - **Then** the model text equals the pre-edit text
  - **And** redo restores the post-edit text
  - **Status:** gate: `canvas-editing-interactions.feature`, "one undo stop" (Monaco text-model mock with Monaco's undo-stop grouping). Three replace edits land as one stop: a single undo restores the pre-reply text (keeping the user's earlier keystroke), and redo restores the edited text.

- **Scenario:** E2E-P8-11 A stale reply is never applied to shifted text  `@A16 @in-process @gate`
  - **Given** a pending edit sent at version 7
  - **When** the user types (model now at version 8) before the reply `{ kind: "applied", version: 7 }` arrives
  - **Then** the edits are discarded, `rego/blockModel` is refetched, target ids are re-resolved and the edit is retried once
  - **And** if the retry is also stale, the gesture is dropped with the message "Document changed -- drop again" and the text is unchanged
  - **Status:** gate: `canvas-editing-interactions.feature`, "stale reply discarded". A version-7 reply after typing to version 8 is not applied; one `rego/blockModel` fetch sits between request 1 and request 2, which repeats request 1 at version 8; a second stale reply drops the gesture with that message on the target group, no third request, busy cleared.

- **Scenario:** E2E-P8-12 ContentModified triggers the same single retry  `@A16 @in-process @gate`
  - **Given** a pending edit
  - **When** the server answers with JSON-RPC error `-32801`
  - **Then** the client refetches `rego/blockModel` and retries exactly once
  - **Status:** gate: `canvas-editing-interactions.feature`, "ContentModified". A `-32801` error on request 1 is followed by one `rego/blockModel` fetch between request 1 and request 2, which repeats request 1 at version 7 while the canvas stays busy; a second `-32801` drops the gesture with "Document changed -- drop again" on the target group, no third request, text and version unchanged, busy cleared.

- **Scenario:** E2E-P8-13 Only one edit in flight  `@A16 @in-process @gate`
  - **Given** an edit awaiting its reply
  - **When** a second drop occurs
  - **Then** no second request is sent and the canvas shows the busy cursor
  - **Status:** gate: `canvas-editing-interactions.feature`, "one edit in flight". A second drop while request 1 waits sends nothing; the canvas carries `data-busy`, `aria-busy="true"` and `canvas-busy`; the reply clears the busy state and applies.

- **Scenario:** E2E-P8-14 Scope rejection is explained, not retried (S5)  `@A16 @S5 @in-process @gate`
  - **Given** an Iterate block hovering over a non-explicit "Any of" group
  - **When** the hover pre-validation runs, and the drop still reaches the server which replies `{ kind: "rejected", code: "scope_binding_in_operand", reason }`
  - **Then** the hover shows the not-allowed cursor using the generated scope-rule table
  - **And** the reason is displayed on the drop target, no text changes and no retry request is sent
  - **Status:** gate: `canvas-editing-interactions.feature`, "rejection shown not retried". Hovering palette `some` over `b-allow-any`'s group marks the zone `blocked` with the scope reason; the released drop sends one `insert`; the `rejected` reply shows the reason with `data-edit-feedback="scope_binding_in_operand"` on `b-allow-any`, text and version unchanged, and no retry after 500 ms.

- **Scenario:** E2E-P8-15 Clicking an "Empty slot" diagnostic focuses the slot  `@A16 @in-process @gate`
  - **Given** a Problems entry "Empty slot: choose a value" whose range matches an `empty` operand
  - **When** the entry is clicked
  - **Then** the inspector opens with that operand slot focused

#### Feature: Run panel and trace overlay (S6)

- **Scenario:** E2E-P8-16 Run sends what the user sees  `@A16 @S6 @in-process @gate`
  - **Given** an unsaved Monaco buffer for `authz.rego`, input `{"user":{"admin":true}}` and query `data.authz.allow`
  - **When** Run is clicked
  - **Then** the mocked `POST /api/v1/eval` receives the unsaved text in `modules`, `trace: "full"` and the input
  - **And** the result panel shows `true`

- **Scenario:** E2E-P8-17 Trace overlay marks fired, failed and not reached  `@A16 @S6 @in-process @gate`
  - **Given** a mocked eval response whose trace has `Exit` on block `b3`'s range and `Fail` on `b4`'s range, and nothing on `b5`
  - **When** the overlay renders
  - **Then** `b3` shows fired, `b4` shows failed and `b5` shows not reached

- **Scenario:** E2E-P8-18 No overlay on stale or Code rules  `@A16 @in-process @gate`
  - **Given** a trace event located inside a stale rule and another inside a `code` rule
  - **When** the overlay renders
  - **Then** neither rule shows an overlay state

- **Scenario Outline:** E2E-P8-19 Run panel error states  `@A16 @in-process @gate`
  - **Given** a mocked eval response `<response>`
  - **When** the run completes
  - **Then** the UI shows `<ui>`

| response | ui |
| --- | --- |
| 422 with one `rego_unsafe_var_error` | the error in the Problems panel; no result |
| 200 with `error.code = eval_conflict_error` | the error next to the trace; empty results |
| 408 `eval_cancel_error` | "Evaluation timed out" with the timeout used |
| 503 `opanet_eval_disabled` | "Evaluation is disabled on this host"; Run button disabled |

---

# Phase 9: Release Hardening

### Setup
- **Type**: compose
- **Local**:
  - Gate equivalent: `dotnet test OpaNet.sln -c Release`, then `cd web/designer && npm ci && npm test`.
  - Browser suite (optional):
    1. `dotnet publish src/OpaNet.Designer.Host -c Release -p:BuildDesigner=true -o artifacts/designer-host`.
    2. `cd web/designer && npx playwright install chromium && npx playwright test -c e2e`.
  - Optional compose path: `pwsh tests/e2e/run-compose.ps1 -Phase release-hardening` (section 0.1 orchestration script: build, then `volume-init` as a separate `run --rm`, then the monitored `up` of `designer-host` and `tests`, then `down -v`).
- **CI runner**:
  - Gate scenarios: GitHub-hosted `ubuntu-latest` and `windows-latest`, `build.yml` job `build-and-test`.
  - Packaging scenarios: the Release / `ubuntu-latest` leg of the same job.
  - Browser scenarios run in two places, neither a required check (D10):
    - Separate CI-only job `playwright` on `ubuntu-latest`, on the env-var-unset path.
    - Job `e2e-compose`, matrix entry `release-hardening`, on the env-var-set path.
- **Secrets**: none.
  - Publishing stays disabled: every `dotnet nuget push` step is guarded by the repository variable `vars.OPANET_PUBLISH_ENABLED == 'true'`. That is a non-secret GitHub Actions variable and is unset in this story.
  - The existing `secrets.NUGET_API_KEY` is therefore never read by any scenario here.
- **Pre-test bootstrap**:
  - Gate: none beyond `dotnet restore` / `npm ci`.
  - Playwright job: `dotnet publish ... -o artifacts/designer-host` and `npx playwright install chromium`. This downloads over the network at CI setup, which is why the job is CI-only.
  - Compose path: `tests/e2e/release-hardening/docker-compose.yml` starts three services. They share the named volumes `workspaces` (`/workspaces`) and `hosturl` (`/run/opanet`), set up as in section 0.1:
    - `volume-init` (one-shot, `user: "0:0"`, `profiles: ["init"]`): runs `chown 1000:1000 /workspaces /run/opanet`. It runs only in step 2 of `run-compose.ps1`, outside the monitored `up`.
    - `designer-host`: the same image and `host-entry.sh` as `tests/e2e/designer-host/Dockerfile.host` (`build.dockerfile` points there). It runs as `user: "1000:1000"`, binds `127.0.0.1:0` with `--Workspace:Root /workspaces`, and writes its address to `/run/opanet/host-url`.
    - `tests`:
      - Image `mcr.microsoft.com/playwright`, tagged with the `@playwright/test` version locked in `web/designer/package-lock.json` (passed as build arg `PLAYWRIGHT_VERSION`).
      - Settings: `user: "1000:1000"`, `network_mode: "service:designer-host"`, no `depends_on` (ordering comes from `run-compose.ps1`), and the writable `/work` `tmpfs` with `HOME=/work/home` (section 0.1).
      - Entry script `tests/e2e/release-hardening/run-playwright.sh`:
        1. Clones `/src` to `/work/repo`.
        2. Runs `npm ci` in `/work/repo/web/designer`, so `node_modules` lands in `/work`.
        3. Waits for `/run/opanet/host-url` and exports it as `OPANET_DESIGNER_HOST_URL`.
        4. Runs `npx playwright test -c e2e --output /out/test-results` with `PLAYWRIGHT_HTML_OUTPUT_DIR=/out/playwright-report`.
      - Evidence: `/out` is a bind mount of `artifacts/e2e/release-hardening` (`OPANET_E2E_OUT`, created by `run-compose.ps1`), so traces, screenshots and the HTML report survive `down -v`. `run-compose.ps1` also writes `compose.log` (the `designer-host` and `tests` container logs) there before `down -v`. Both CI twins upload that directory even when the run fails.
  - **Browser workspace isolation (both paths):** each Playwright test seeds its own workspace id `pw-<workerIndex>-<guid>` through `PUT /api/v1/workspaces/{id}/files/...`. On the host this maps to `<Workspace:Root>/<id>` (section 0.1). In a fixture teardown it deletes every file it wrote via `DELETE`, so tests never share or clean up each other's workspaces on a shared host.
- **Gate provisioning**:
  - Connection env-vars: `OPANET_DESIGNER_HOST_URL` (browser scenarios) and `OPANET_E2E_FS_ROOT` (packaging scenarios).
  - The gate scenarios (E2E-P9-01 to P9-03, P9-11, P9-12) need no service. They run in-process with the env-vars unset.
  - The `@local-fs` packaging scenarios (E2E-P9-09, P9-10) use `TempDirFixture` under the OS temp dir when `OPANET_E2E_FS_ROOT` is unset.
  - When `OPANET_DESIGNER_HOST_URL` is **unset** (the `playwright` job), Playwright `globalSetup` stands the host up itself:
    1. It spawns `dotnet <publishDir>/OpaNet.Designer.Host.dll --contentRoot <publishDir> --urls http://127.0.0.1:0 --Workspace:Root <fresh temp dir>`.
    2. It parses `Now listening on:` for the port.
    3. It verifies `GET /` returns the designer HTML.
    4. `globalTeardown` kills the PID.

    No docker and no pre-provisioned service is involved.
  - When it is set, the suite targets that host and skips spawning.
  - Browser scenarios are never part of the gate, and each lists its gate-blocking twin.

### Scenarios

Covers: the whole-story gate on a clean machine, the CI-only Playwright browser suite (A17, D10), packaging of every packable project plus the `opanet` tool, publication staying gated, benchmark smoke, and the conformance close-out.

#### Feature: The gate on a clean machine

- **Scenario:** E2E-P9-01 Whole-story gate passes with no external dependency  `@gate`
  - **Given** a fresh clone on a machine with the .NET 10 SDK and Node, but no docker, no `opa` on PATH, no network after restore, and both `OPANET_DESIGNER_HOST_URL` and `OPANET_E2E_FS_ROOT` unset
  - **When** `dotnet test OpaNet.sln -c Release` and `npm ci && npm test` in `web/designer` run
  - **Then** both exit 0
  - **And** no test is skipped or Inconclusive for a missing dependency (the only Inconclusive rows are conformance cases classified by `exclusions.json` or `unsupported_builtin`)
  - **And** the test log contains the final `conformance.pass_count`, `excluded_count` and `unsupported_count`

- **Scenario:** E2E-P9-02 No test touches a fixed port, real clock or non-loopback address  `@in-process @gate`
  - **Given** the test source tree
  - **When** `TestHygieneTests` scans test projects for hard-coded `localhost:<digits>` / `127.0.0.1:<digits>` (other than `:0`), `DateTime.Now`, `DateTimeOffset.UtcNow` and `Dns.` calls
  - **Then** no match is found outside the allow-listed fixtures `TempDirFixture`, `LoopbackHttpFixture` and the Playwright `globalSetup`

- **Scenario:** E2E-P9-03 Exclusions are audited at close-out  `@A5 @in-process @gate`
  - **Given** the final `exclusions.json`
  - **When** `ExclusionsFileTests` runs
  - **Then** every entry has a non-empty `reason` and `owner` and names an existing case

#### Feature: Browser end-to-end (CI-only, non-gating)

- **Scenario:** E2E-P9-04 Drag a schema field onto a group in a real browser  `@A17 @S4 @browser @ci-only`
  - **Given** the Designer host (spawned by `globalSetup`, or `OPANET_DESIGNER_HOST_URL` when set) with a per-test workspace `pw-<workerIndex>-<guid>` seeded with `roles.rego` and `user.schema.json`, and Chromium on that workspace's designer page
  - **When** `input.user.role` is dragged from the schema tree onto `allow`'s top group
  - **Then** Monaco shows `input.user.role == __slot_<n>__` inside `allow` and the canvas shows the new compare with an empty right slot
  - **And** the Problems panel lists "Empty slot: choose a value"
  - Gate twin: E2E-P6-19, E2E-P7-04, E2E-P8-09 (row 3)

- **Scenario:** E2E-P9-05 All six interactions in a real browser  `@A17 @browser @ci-only`
  - **Given** the same host and page
  - **When** each gesture of E2E-P8-09 is performed with the mouse
  - **Then** after each gesture Monaco text and canvas agree, and text outside the edited expression is unchanged
  - Gate twin: E2E-P8-09, E2E-P6-27

- **Scenario:** E2E-P9-06 Undo and redo cover both views  `@A17 @browser @ci-only`
  - **Given** a completed canvas drop
  - **When** Ctrl+Z is pressed in Monaco, then Ctrl+Y (Cmd+Shift+Z on macOS)
  - **Then** after undo both text and canvas return to the pre-drop state; after redo both show the drop again
  - Gate twin: E2E-P8-10

- **Scenario:** E2E-P9-07 Rejected drop explains itself  `@A17 @S5 @browser @ci-only`
  - **Given** an "Any of" group that is not an explicit body
  - **When** an Iterate block is dragged onto it
  - **Then** the drop is refused with the message about variables in `or` operands, and Monaco text is unchanged
  - Gate twin: E2E-P6-22 (row 1), E2E-P8-14

- **Scenario:** E2E-P9-08 Run panel shows the decision and the trace on the canvas  `@A17 @S6 @browser @ci-only`
  - **Given** `authz.rego` open and input `{"user":{"admin":true}}`
  - **When** Run is clicked
  - **Then** the result shows `true` and the `or` group's first operand is marked fired
  - **And** editing the input to `{"user":{"suspended":true}}` and running again shows an undefined result with the `none` group marked failed
  - Gate twin: E2E-P7-08, E2E-P8-16, E2E-P8-17

#### Feature: Packaging (CI-only steps on the Release / ubuntu leg)

- **Scenario:** E2E-P9-09 Every packable project produces a package with binaries  `@local-fs @ci-only`
  - **Given** the Release / `ubuntu-latest` leg after `dotnet pack` into `./packages`
  - **When** `scripts/verify-packages.ps1` runs
  - **Then** one `.nupkg` exists per packable project of `architecture.md` 1.2 plus `OpaNet.Cli`
  - **And** each library package contains `lib/net10.0/<PackageId>.dll`, and the tool package contains `tools/net10.0/any/OpaNet.Cli.dll` with a `DotnetToolSettings.xml` command `Name="opanet"`

- **Scenario:** E2E-P9-10 The `opanet` tool installs offline and evaluates  `@local-fs @ci-only`
  - **Given** a `nuget.config` whose only source is `./packages`
  - **When** `dotnet tool install OpaNet.Cli --tool-path <runner temp>/tools --configfile <that nuget.config>` runs, then `<runner temp>/tools/opanet eval "1 + 1" --format json`
  - **Then** install succeeds without a remote source, exit code is 0, and `result[0].expressions[0].value` is `2`

- **Scenario:** E2E-P9-11 New packages stay unpublished  `@in-process @gate`
  - **Given** the committed `build.yml` and `release.yml` embedded into the test assembly
  - **When** `WorkflowGuardTests` splits each file into step blocks
  - **Then** every step whose `run` contains `dotnet nuget push` has an `if:` containing `vars.OPANET_PUBLISH_ENABLED == 'true'`
  - **And** the pack step packs more than one project

#### Feature: Performance smoke

- **Scenario:** E2E-P9-12 Benchmark bodies compute the right decision  `@A19 @in-process @gate`
  - **Given** `BenchmarkSmokeTests`
  - **When** each `[Benchmark]` method of `tests/OpaNet.Benchmarks` is invoked once directly
  - **Then** each returns its expected decision (for example `allow == true`); no timing threshold is asserted (no performance target is set, A19)

---

## 10. Traceability

### 10.1 Story ask -> scenarios

| Operator ask | Proven by |
| --- | --- |
| "port opa to .net" -- Rego language (v2 default, v1 supported) | Phases 2-4: E2E-P2-01..14, E2E-P3-01..14, E2E-P4-01..19 |
| "port opa to .net" -- parity with OPA | Goldens: E2E-P2-10, E2E-P2-11, E2E-P4-18, E2E-P5-06, E2E-P5-09; conformance: E2E-P1-08, E2E-P4-16 |
| "port opa to .net" -- usable outside the editor | Facade E2E-P4-01..05; bundles and CLI E2E-P5-01..12; packaging E2E-P9-09..11 |
| "support web ui editor" -- text editor with IntelliSense | E2E-P6-01..10, E2E-P8-01..03, E2E-P8-04, E2E-P8-21 |
| "support web ui editor" -- drag-and-drop canvas on the same source | E2E-P6-11..30, E2E-P7-04, E2E-P8-05..15, E2E-P8-20, E2E-P9-04..07 (CI-only) |
| "support web ui editor" -- run a policy and see why | E2E-P7-08..10, E2E-P7-16, E2E-P8-16..19, E2E-P9-08 (CI-only) |

### 10.2 Acceptance areas and sequence flows -> scenarios

| Area / flow | Gate-blocking scenarios | CI-only |
| --- | --- | --- |
| A1 lossless parse | P2-01, P2-02, P2-08, P2-14 | -- |
| A2 AST parity | P1-06, P2-10, P5-09 | -- |
| A3 v2 semantics | P1-09, P2-03..07, P3-07..10, P4-06..09 | -- |
| A4 compiler / types | P3-03..06, P3-11, P3-12, P4-02, P5-10 | -- |
| A5 evaluator / conformance | P1-08, P1-10..13, P4-01, P4-10..12, P4-16, P4-17, P9-03 | -- |
| A6 differential | P4-18 | -- |
| A7 formatter | P2-11, P2-12, P5-09, P6-08 | -- |
| A8 builtins / profile | P3-01, P3-02, P4-03, P4-14, P4-15 | -- |
| A9a, A9b, A10 | follow-on (`architecture.md` 9.1); no scenario in this story | -- |
| A11a / A11b bundles | P5-01..04 / P5-05 | -- |
| A12a / A12b CLI | P5-06..10 / P5-11, P5-12 | -- |
| A13 LSP features | P2-09, P6-01..10 | -- |
| A14 block round trip | P2-13, P6-11..30 (stale matrices: P6-29 `stale_target` per op and slot, P6-30 `stale_model` per op) | -- |
| A15a / A15b host | P7-01..10, P7-14, P7-16 / P7-11..13 | -- |
| A16 designer logic | P8-01..21 (P8-04: canvas kill switch, delivered by Stage 8.2; P8-20: fresh `code` rule has no drag handle / drop target and emits no edit; P8-21: published host contains the designer) | -- |
| A17 browser | gate twins listed per scenario | P9-04..08 |
| A18 observability | P4-19, P7-15 | -- |
| A19 performance | P9-12 (smoke only) | optional benchmark job |
| S1 / S2 / S3 / S4 | P4-01..05 / P3-07, P4-06, P5-08 / P6-02, P6-03, P6-15 / P6-19, P7-04, P8-09 | P9-04 |
| S5 / S6 / S7 / S8 | P6-22, P6-23, P8-14 / P4-12, P4-13, P7-08, P8-16..17 / P5-05, P5-06, P5-12 / P1-08, P4-16 | P9-07 / P9-08 |

## 11. Quarantine and rollback rules for scenarios

- A gate-blocking scenario is never skipped to get green. The only sanctioned ways out are: (1) a conformance case added to `exclusions.json` with reason and owner (reviewed like code, audited by E2E-P1-11 and E2E-P9-03); (2) reverting the PR that broke it.
- A golden mismatch is fixed by fixing the code, or by regenerating goldens off-gate with `scripts/regen-goldens.ps1` against `opa` 1.23.0 and reviewing the diff. Hand-editing a golden is not allowed; E2E-P1-06 catches a golden whose input changed.
- A flaky property-test seed (E2E-P6-27) is added to the committed seed list as a regression case after the fix; seeds are never removed.
- Browser scenarios (E2E-P9-04..08) may be marked `test.fixme` in Playwright with a linked issue; this never affects the gate because their gate twins carry the requirement.
- If the canvas misbehaves in production use, the operator sets `Designer:CanvasEnabled=false` (E2E-P7-14, E2E-P8-04) and the editor falls back to text-only (host half E2E-P7-14, designer half E2E-P8-04); if evaluation misbehaves, `Designer:EvalEnabled=false` (E2E-P7-16 row 2). Both are config-only rollbacks with no redeploy of the engine.
