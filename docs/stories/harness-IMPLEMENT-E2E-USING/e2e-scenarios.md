# E2E Scenarios: Implement E2E Using the YAML Suite (harness:IMPLEMENT-E2E-USING-)

| Field | Value |
| --- | --- |
| Story | `harness:IMPLEMENT-E2E-USING-`, "implement e2e using yaml suite", 21 points |
| Operator prompt | "follow docs\test-scenarios\implementation.md" (the **source plan**) |
| This document | The QA scenario catalogue. It lists the Feature / Scenario / Given-When-Then checks that QA runs to accept each stage of the story, grouped by the phases of `implementation-plan.md`. |
| Sibling documents | `architecture.md` (components, AD-1..AD-13, the Test and Environment Contract in section 9 with proof labels C1a..C17b), `tech-spec.md` (S-1..S-13, PF-* proof rows, HC-1..HC-26, rollback in section 9), `implementation-plan.md` (Phase 1..8, Stage n.m checklists) |
| Scope | Harness stages H0..H6 plus HD-10 and HD-12 of the source plan. The story owes **206** cases: 190 base-ledger harness cases (H1 29, H2 58, H3 39, H4 40, H5 14, H6 10, after the four H0 reconciliation moves recorded under source plan 7.1) plus 16 provisional split remainders (tech-spec 3.3), giving H1 33, H2 58, H3 42, H4 48, H5 15, H6 10. The Stage 1.4 split landed **205** (H1 33, H2 58, H3 43, H4 47, H5 14, H6 10): WASM-013 had nothing in scope left, so it was not split and went back to the vote as one `out` case, and BND-010 derives H3 rather than H4 once its server steps are gone (ES-1.10). |
| Out of scope | Every `PG-*` product stage, H7, `Defer` and `Out` cases, and the `server.*` (4), `container.*` (2) and `load.run` handlers, which stay `NotImplementedException` stubs. |

The scenarios in this document check **behaviour that the harness must have**. They do not repeat the
per-stage checklists of `implementation-plan.md`. Where a checklist scenario exists, the scenario here is the QA acceptance
view of it and cites the stage (`Stage n.m`). It does not restate the build steps.

---

## 1. Conventions

### 1.1 Scenario format

Every scenario is one bullet:

```
- **Scenario:** ES-<phase>.<nn> <title>
  - Given ...
  - When ...
  - Then ...
  - Proof: <one label> [<provider>]; Runner: <one runner>; Checks: <the Then clause this row proves>
  - Proof: <one label> [<provider>]; Runner: <one runner>; Checks: <...>   (one row per proof strategy)
  - Refs: <AC/S/PF/HC/Stage>
```

- **Proof** rows follow architecture 9.3 rule 1. Each row carries **exactly one** label from the closed set of
  architecture 9.1 (`in-process`, `golden`, `service:local-fs`, `service:loopback-http`, `service:designer-host`,
  `service:opanet-tool`, `service:designer-host-process`, `service:repo-tree`, `service:vstest-trx`, `review`).
  The provider that supplies the dependency is named in brackets (for example `TempDirFixture`, `LoopbackHttpFixture`,
  `DesignerHostFactory` on `TestServer`, the `actions/checkout` working tree, or the run's own TRX and journal).
  Each row also has **exactly one** runner. A scenario that mixes pure logic with file, checkout, runner-artifact
  or review evidence has one row per strategy, and `Checks:` says which Then clause each row proves. A scenario
  with a single row omits `Checks:`.
- **Runner** names where QA observes the result:
  - `gate` is the `build-and-test` job of `.github/workflows/build.yml` on ubuntu-latest and windows-latest, Debug and Release. It is also the Forge gate (a plain `dotnet test OpaNet.sln`).
  - `acceptance-process` is the Release-only job that packs `./packages` and runs the `ci-only` selection.
  - `off-gate` is a manual run by the stage owner. Its TRX is attached to the stage evidence record.
  - `review` is a PR-review check against the PR template and the evidence record.
- **Required** means the scenario must pass before its stage can be set to `status: closed` in `tests/bdd/stages.yaml`.
  Every scenario in this document is required unless it says `Runner: off-gate`. An off-gate scenario is still required
  for closing its stage, but its proof is the attached TRX and not the gate.
- A case id such as `STO-001` names a case in `tests/bdd/suites/*.yml`. When it is run as a generated test, its
  fully qualified name is `OpaNet.Acceptance.Suites.Suite_<suite-id>.<case-name>[ (<examples row>)]`.

### 1.2 Terms used throughout

| Term | Meaning (owner) |
| --- | --- |
| switch tag | `pending` or `active` on each case; only `active` cases are generated into running tests (AD-6). |
| stage tag | `stage-h1`..`stage-h6` or `stage-pg-<nn>`, the stage that owes the case (`stages.yaml`, `owes`). Split-out halves of the 18 scope-gated cases carry **no** stage tag (they are `out`, IS-H0-5). |
| runner tag | `gate`, `ci-only` or `off-gate` (architecture 9.3). |
| vote tag | The existing Cover / Merge / Defer / Out coverage vote; a case has exactly one (AD-6). |
| `suiterun ledger` | The verb in `OpaNet.Acceptance.Cli` with the `apply` (including `--activate <stage>`), `check` and `report` sub-verbs; it is the only writer of tags. |
| `suiterun expected` | The **top-level** verb in `OpaNet.Acceptance.Cli` (implementation-plan Stage 6.7): `suiterun expected --selection gate\|ci-only\|off-gate --assembly <OpaNet.Acceptance.MsTest.dll> --out <file>`. It calls `AcceptanceExpected.Build(selection)`. It is not a `ledger` sub-verb. |
| `acceptance-expected.json` | Schema `opanet-acceptance-expected/v1` with `selection`, `headSha`, `ledgerCases`, `expectedCaseRows` and `expectedTrxTests`. On the gate, `AcceptanceGuardTests` builds it with selection `gate` and attaches it. For `ci-only` and `off-gate`, `run-acceptance-selection.ps1` writes it with `suiterun expected`. |
| journal | `ExecutionJournal`, one JSON line per `case.begin`, written to the path in `OPANET_ACCEPTANCE_JOURNAL`. |
| stub | A handler that still throws `NotImplementedException`; `OpaNetActions.Implemented` lists the ones that do not. |
| provider stage | The stage whose PR made an action's handler real (`provides:` in `stages.yaml`, HC-26). |

### 1.3 Environment variables and options (names only)

No scenario uses a literal hostname, port, connection string or credential. Every external location is passed by one of
these names. Loopback services always bind `127.0.0.1:0` and report the OS-assigned port back as a capture.

| Name | Set by | Read by | Unset behaviour |
| --- | --- | --- | --- |
| `OPANET_ACCEPTANCE_JOURNAL` | `build-and-test` and `acceptance-process` test steps | `AcceptanceRun` / `ExecutionJournal` | No journal is written; `verify-acceptance-run.ps1` is not run. |
| `OPANET_ACCEPTANCE_PROCESS` | `acceptance-process` job only (`=1`) | `CiOnlyFilterCanaryTests` | The canary fails if it ever runs, which proves the `ci-only` filter leaked. |
| `OPANET_E2E_FS_ROOT` | Developer (optional); the compose stacks' `acceptance-gate` and `acceptance-process` services (`/fsroot` on `tmpfs`) | `TempDirFixture` optional root via `fixture.workspace` | Roots under `Path.GetTempPath()/opanet-tests` (F-11). |
| `OPANET_CAPTURE_BASELINES` | Developer only, never a workflow | `HarnessBaselineTests` (H2, H4 moves) | Baselines are compared, not captured. `WorkflowGuardTests` fails if any workflow sets it. |
| `--packages-dir` (extension option) | `run-acceptance-selection.ps1` | `AcceptanceRun.PackagesDir` -> `ToolDriver` | Defaults to `<repo>/packages`; when that is absent, `tool.*` fails fast (ID-3, HC-9). |
| `OPANET_ACCEPTANCE_HOST_PATH` | `acceptance-process` job | `HostDriver` `mode: process` | `host.start mode: process` fails fast and names the missing path. Name proposed here; see the Iteration Summary alignment note. |
| `BDD_SUITE_RECORD_PATH`, `BDD_SUITE_DRY_RUN` | Developer (optional, BddSuite runtime) | `Smartpcr.BddSuite` 0.8.1 | Normal run. |
| `BDD_SUITE_ALLOW_GUARDED` | Never set | `Smartpcr.BddSuite` 0.8.1 | Guarded actions stay blocked. |

### 1.4 Environment shape for the whole story

- **Every phase is `Type: compose`.** Every phase has at least one `service:*` proof row (`service:repo-tree`,
  `service:local-fs`, `service:vstest-trx`, `service:loopback-http`, `service:designer-host`, `service:opanet-tool`
  or `service:designer-host-process`). Architecture 9.3 rule 2 says a criterion proven by any `service:*` is never
  `inline`, and areas C8, C9 and C12 of architecture 9.2 forbid `inline` explicitly. No phase is `lab-*`, because
  no OpaNet lab exists. So no phase needs a Key Vault or a GitHub environment, and no scenario may skip.
- **The compose stack is the env-var-set path. It is never a gate dependency.** Each phase names
  `tests/e2e/<phase-slug>/docker-compose.yml` (slugs `h0-foundation`, `h1-engine-fixture`, `h2-corpus-golden`,
  `h3-cli-bundle-keys`, `h4-network-host-store`, `h5-tool-fuzz-repo`, `h6-integration-fixtures`, `close-out`). The
  services are runner containers built from `mcr.microsoft.com/dotnet/sdk:10.0`. They bind-mount the checkout at
  `/src`, set the provider variables of 1.3, and run the same commands as a CI leg. The **base stack** used by every
  phase has three services:
  - `restore`: the only service with network. It runs `dotnet restore OpaNet.sln` and saves Pester into shared volumes.
  - `acceptance-gate`: runs with `network_mode: none`. It is the plain `dotnet test OpaNet.sln` with the TRX logger,
    `OPANET_E2E_FS_ROOT` and `OPANET_ACCEPTANCE_JOURNAL` set.
  - `acceptance-verify`: runs with `network_mode: none`. It runs `verify-acceptance-run.ps1` and Pester.

  H5 and close-out add `pack`, `publish-host` and `acceptance-process`, which set `OPANET_ACCEPTANCE_PROCESS` and
  `OPANET_ACCEPTANCE_HOST_PATH` and mount `./packages`. **No compose service is a database, broker, stub server,
  cluster or system under test, and no case talks to a container.** Architecture 9.0 still holds inside the
  containers: providers run in the test process, and ports are `127.0.0.1:0`. No CI job and no Forge gate runs
  docker. The compose files are a Linux reproduction of a CI leg for developers.
- **Compose orchestration is sequential, one-shot and fail-fast.** Every service is a one-shot container that runs
  one command and exits. The compose files declare **no `depends_on`**, and the stack is **never** started with
  `docker compose up`: `up --abort-on-container-exit` stops every container as soon as any one exits, so a successful
  `restore` would abort `acceptance-gate`, and a successful `acceptance-gate` would stop the stack before
  `acceptance-verify` runs. Adding `--exit-code-from` does not change that. Instead, each service runs on its own with
  `docker compose -f tests/e2e/<phase-slug>/docker-compose.yml run --rm --no-deps <service>`, and the steps are
  chained with `&&` in this order:
  1. `restore`
  2. `acceptance-gate`
  3. `acceptance-verify`
  4. H5 and close-out only: `pack`
  5. H5 and close-out only: `publish-host`
  6. H5 and close-out only: `acceptance-process`

  `docker compose run` returns the container's exit code. So the chain reaches verification only when the earlier
  steps exited 0, stops at the first failure, and exits with that step's non-zero code. The TRX, journal and
  package volumes persist between steps, because `--rm` removes only the container. The bind-mounted
  `/src/TestResults` that `acceptance-gate` writes is exactly what `acceptance-verify` reads.
- **Gate provisioning (variables unset).** The Forge gate and the `build-and-test` legs run a plain
  `dotnet test OpaNet.sln` without docker. Every dependency self-provisions in-test:
  - temp directories: `TempDirFixture` under `Path.GetTempPath()`;
  - the checkout: `service:repo-tree`, which is always present once `actions/checkout` or a local clone exists;
  - the loopback HTTP stub: `LoopbackHttpFixture` on `127.0.0.1:0`;
  - the Designer host: `DesignerHostFactory` over ASP.NET Core `TestServer`;
  - the store: `InMemoryStore`;
  - the CLI: `CliApp.Run(args, CliRunContext)`;
  - corpus, goldens and baselines: embedded resources.

  Nothing is skipped when a variable is unset; an unset variable selects the in-process default.
- **Out-of-process providers.** The only ones are the packed `opanet` tool (`service:opanet-tool`) and the
  published Designer host (`service:designer-host-process`). Cases that need them carry the `ci-only` runner tag
  and run in the `acceptance-process` job, which builds both from source inside the job. That job needs no
  pre-provisioned service and no registry. On the plain gate, those cases are **filtered out by category, not
  skipped**: the gate TRX has no row for them, and `verify-acceptance-run.ps1` proves it.
- **"Same as OPA".** These claims are proven only by the committed goldens under
  `testdata/opa-1.23.0/goldens/`, never by calling `opa` on the gate (architecture 9.3 rule 3).

### 1.5 Phase map

| Phase | Stage | Name | Owes (cases) | `needs` |
| --- | --- | --- | --- | --- |
| 1 | H0 | Harness Foundation | 0 (activates nothing) | - |
| 2 | H1 | Engine and Fixture Actions | 33 | H0 |
| 3 | H2 | Corpus and Golden Actions | 58 | H1 |
| 4 | H3 | CLI, Bundle and Key Actions | 43 (provisional 42) | H1 |
| 5 | H4 | Network, Host, Telemetry and Store Actions | 47 (provisional 48) | H1 |
| 6 | H5 | Packed Tool, Fuzz and Repository Actions | 14 (provisional 15) | H3 |
| 7 | H6 | Integration Fixtures | 10 | H1 |
| 8 | - | Story Close-Out | 205 total (provisional 206) | H0..H6 |

### 1.6 Traceability to the source plan

| Source plan item | Scenarios |
| --- | --- |
| AC-01 (MSTest project builds, one test per case, plain `dotnet test` runs exactly the active + gate cases, 0 skipped) | ES-1.01..ES-1.03, ES-1.17..ES-1.21, ES-1.23, ES-2.02, ES-2.14, ES-3.13, ES-4.12, ES-5.14, ES-6.15, ES-6.17, ES-7.06, ES-8.02 |
| AC-02 (existing gate stays green through the refactors: conformance runner move, `DesignerHostFactory` move, new fixtures) | ES-2.12, ES-3.01..ES-3.03, ES-3.13, ES-4.01, ES-5.01, ES-5.02 |
| AC-03 (each handler has unit tests for parameters, error results, capture shape and cleanup) | ES-1.04..ES-1.07, ES-2.03..ES-2.06, ES-2.08, ES-2.09, ES-3.06, ES-3.08, ES-4.04, ES-4.06, ES-4.07, ES-4.09, ES-4.10, ES-5.03, ES-5.05, ES-5.12, ES-6.01, ES-6.06, ES-6.08 |
| AC-04 (every harness-owed case is active and passes) | ES-2.01, ES-2.02, ES-2.09, ES-2.14, ES-3.04, ES-3.05, ES-3.13, ES-4.03, ES-4.05, ES-4.12, ES-5.06, ES-5.07, ES-5.09, ES-5.11, ES-5.12, ES-6.03, ES-6.07, ES-6.09, ES-6.10, ES-6.12, ES-6.13, ES-7.01, ES-7.02, ES-7.06, ES-8.01, ES-8.05 |
| AC-05 (product stages switch on their own cases, HD-10) | ES-1.22, ES-8.06 |
| AC-06 (`AcceptanceGuardTests`: catalog = registrations = schema, no stub reached, stage closed, tags well formed, lint clean) | ES-1.08, ES-1.09, ES-1.11..ES-1.13, ES-1.24, ES-2.13, ES-2.15, ES-4.08, ES-7.04, ES-8.01, ES-8.04, ES-8.06 |
| AC-07 (`acceptance-process` passes on both OSes for the process-tier and ci-only cases) | ES-6.03..ES-6.05, ES-6.16, ES-6.17, ES-8.03 |
| AC-08 (an evidence record per stage) | ES-2.17, ES-3.03, ES-3.11, ES-4.12, ES-5.02, ES-5.14, ES-6.17, ES-8.07, ES-8.10 |
| S-1 / S-2 (gate filter, execution identity) | ES-1.01..ES-1.03, ES-1.17..ES-1.21, ES-8.02 |
| S-4 (205 owed after the split, 206 provisional; split remainders) | ES-1.10, ES-2.11, ES-4.08, ES-4.11, ES-5.13, ES-6.16, ES-8.01, ES-8.05 |
| S-5 (49 real handlers: 47 catalog actions plus `case.begin` / `case.end`; `server.*`, `container.*`, `load.run` stay stubs) | ES-2.06, ES-8.04 |
| S-7 (`acceptance-process`) | ES-6.03..ES-6.05, ES-6.14, ES-8.03 |
| S-8 (the two moves keep every existing test and the preservation baselines) | ES-3.01, ES-3.02, ES-5.01 |
| S-9 (`TestHygieneTests` over every test project, including the acceptance projects) | ES-1.15 |
| S-10 (HD-10 switch-on rule in the PR template and `CLAUDE.md`; `tests/bdd/README.md` describes the running harness) | ES-1.22, ES-8.05 |
| S-11 (one evidence record per stage, with `gateDurations[]`) | ES-2.17, ES-8.10 |
| S-12 (additive `CliApp.Run(args, CliRunContext)` overload; the three-argument overload delegates) | ES-4.01, ES-6.06 |
| S-13 / HC-25 (soft 10-minute gate budget) | ES-1.23, ES-5.14, ES-8.09 |
| HC-8 (deterministic by construction: no real clock, DNS, random source or non-loopback bind) | ES-1.15, ES-2.07, ES-4.02, ES-5.04 |
| HC-23 (at most 10% product-defect moves, 20 of 205) | ES-8.07 |
| HC-26 (provider stage closed for every active action) | ES-1.13, ES-2.16, ES-4.11, ES-5.13, ES-6.17, ES-7.06 |
| Split remainders (IS-H0-5) | ES-1.10, ES-2.11, ES-4.11, ES-5.13, ES-6.16 |
| Tech-spec 9 (rollback cascade) | ES-8.08 |

---

# Phase 1: Harness Foundation H0

H0 makes the YAML suites executable without activating any case. It adds the generated MSTest project, the unit-test
project, the run and case model (`AcceptanceRun`, `AcceptanceCase`, `CaseKey`, `ResourceStack`), `case.begin` /
`case.end`, the ledger verb, `stages.yaml`, the guards, the journal, the verification script, `HygieneScanner` and the
split of the 18 scope-gated cases (implementation-plan Phase 1, Stages 1.1..1.4).

### Setup
- **Type**: compose
- **Local**: `dotnet test OpaNet.sln -c Debug` runs the guard, ledger, lifecycle and hygiene tests with no docker. `dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.UnitTest` runs only the harness unit tests; it passes no `--filter`, so the project's `TestCategory!=ci-only` filter applies. `Invoke-Pester scripts/tests/verify-acceptance-run.Tests.ps1` covers the verification script, and `dotnet run --project tests/bdd/bindings/dotnet/OpaNet.Acceptance.Cli -- ledger check` covers the ledger. Optional Linux reproduction of one CI leg, using the sequential orchestration of 1.4 (never `docker compose up`): run `restore`, `acceptance-gate`, `acceptance-verify` in that order, each as `docker compose -f tests/e2e/h0-foundation/docker-compose.yml run --rm --no-deps <service>`, chained with `&&` so the first non-zero exit stops the chain and becomes the exit code.
- **CI runner**: GitHub-hosted `ubuntu-latest` and `windows-latest`, `build-and-test` job of `.github/workflows/build.yml`, Debug and Release matrix legs. The job runs the commands natively and sets `OPANET_ACCEPTANCE_JOURNAL` at step level; no CI job runs docker or the compose file.
- **Secrets**: none.
- **Pre-test bootstrap**: none. `dotnet restore OpaNet.sln` restores `Smartpcr.BddSuite` 0.8.1 and `Smartpcr.BddSuite.Testing` 0.8.1 from nuget.org through `NuGet.config`.
- **Gate provisioning**: with `OPANET_E2E_FS_ROOT` and `OPANET_ACCEPTANCE_JOURNAL` unset, as on the Forge gate (a plain `dotnet test OpaNet.sln`), every dependency self-provisions in the test process. Ledger and guard tests read the checked-out tree (`service:repo-tree`). Journal and lifecycle tests write under a `TempDirFixture` in the OS temp directory. The Pester tests build synthetic TRX and journal files in `TestDrive:`. No scenario needs docker or a pre-provisioned service, and none skips. Setting the variables, either through the compose stack or on a CI leg, only moves the workspace root and turns the journal on.
- **Compose file**: `tests/e2e/h0-foundation/docker-compose.yml` defines the one-shot services of the base stack of 1.4, run in the sequence of 1.4: `restore` (restores `OpaNet.sln` into a shared `nuget` volume and saves Pester into a `modules` volume; the only service with network), `acceptance-gate` (`network_mode: none`; runs `dotnet test OpaNet.sln -c Release --no-restore --logger trx --results-directory TestResults` with `OPANET_E2E_FS_ROOT=/fsroot` on a `tmpfs` and `OPANET_ACCEPTANCE_JOURNAL=/src/TestResults/acceptance-executed.jsonl`) and `acceptance-verify` (`network_mode: none`; run as the third step, only after `acceptance-gate` has exited 0, and runs `pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults` and `Invoke-Pester scripts/tests`).

### Scenarios

**Feature:** The plain solution gate builds and filters the acceptance suites without running any of them.

- **Scenario:** ES-1.01 Generated tests compile against the pinned MSTest
  - Given `OpaNet.Acceptance.MsTest` references `Smartpcr.BddSuite.Testing` 0.8.1 and MSTest 3.6.4 through `Directory.Packages.props`
  - When `dotnet build OpaNet.sln -c Release` runs
  - Then one generated class `OpaNet.Acceptance.Suites.Suite_<id>` exists per suite file, the build has 0 errors, and no project pins a package version in its `.csproj`
  - Proof: in-process [reflection over the loaded `OpaNet.Acceptance.Suites` assembly]; Runner: gate; Checks: one generated class per suite, 0 build errors
  - Proof: service:repo-tree [`actions/checkout` working tree, read-only]; Runner: gate; Checks: no `.csproj` pins a package version
  - Refs: S-1, Stage 1.1
- **Scenario:** ES-1.02 Plain gate with zero active cases runs zero acceptance tests and skips none
  - Given every case in `tests/bdd/suites/*.yml` carries the `pending` switch tag
  - When `dotnet test OpaNet.sln --logger trx --results-directory TestResults` runs on both OS legs
  - Then the `OpaNet.Acceptance.MsTest` TRX has 0 executed, 0 skipped and 0 inconclusive results, and the step still exits 0
  - Proof: service:vstest-trx [the run's own TRX and `OPANET_ACCEPTANCE_JOURNAL` journal, read by `verify-acceptance-run.ps1`]; Runner: gate
  - Refs: AC-01, S-2, HC-7, Stage 1.1
- **Scenario:** ES-1.03 The project filter cannot be widened by accident
  - Given `<VSTestTestCaseFilter>TestCategory=active&TestCategory=gate</VSTestTestCaseFilter>` in `OpaNet.Acceptance.MsTest.csproj`, `acceptance.runsettings` as the fallback, and `TestCategory!=ci-only` in `OpaNet.Acceptance.UnitTest.csproj`
  - When `CiOnlyFilterCanaryTests` (class tagged `ci-only`, fails unless `OPANET_ACCEPTANCE_PROCESS=1`) is built and the plain gate runs
  - Then the UnitTest TRX has no row for the canary, and a temporary local edit that removes the filter makes the canary fail. A broken filter turns the gate red instead of silently running integration tests.
  - Proof: service:vstest-trx [the run's own TRX and `OPANET_ACCEPTANCE_JOURNAL` journal, read by `verify-acceptance-run.ps1`]; Runner: gate
  - Refs: S-1, HC-9, Stage 1.1

**Feature:** Every case runs in an isolated `AcceptanceCase` with deterministic cleanup.

- **Scenario:** ES-1.04 Resources are disposed in LIFO order on `case.end`
  - Given a unit-test case that registers three disposables A, B and C on its `ResourceStack`
  - When `case.end` runs
  - Then disposal order is C, B, A, the capture `disposed` is `3`, and `leaks` is `[]`
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-03, Stage 1.2
- **Scenario:** ES-1.05 A resource that fails to dispose is reported as a leak and fails the case
  - Given a registered resource whose `DisposeAsync` throws
  - When `case.end` runs
  - Then the remaining resources are still disposed, `leaks` names the failing resource, and the step fails with that name in the message
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-03, Stage 1.2
- **Scenario:** ES-1.06 `afterEach` cleanup runs after a failed step
  - Given a deliberately failing case whose second step throws and whose `afterEach` calls `case.end`
  - When the generated test runs in the UnitTest project
  - Then the test fails on the second step, `case.end` still ran, and the temp workspace no longer exists (assumption A-3 proven before any case activates)
  - Proof: service:local-fs [`TempDirFixture`]; Runner: gate
  - Refs: AC-03, A-3, Stage 1.2
- **Scenario:** ES-1.07 Examples rows are distinct cases and a double begin is rejected
  - Given a scenario outline with two examples rows
  - When each row calls `case.begin`, and then one row calls `case.begin` a second time
  - Then `AcceptanceRun.Cases` holds two distinct keys `CaseKey(Suite, Case, ExamplesRow)`, one per row: the runtime expands each row's case name with its examples values (for example `outline [n=0]` and `outline [n=1]`), so each key pairs that row-specific name with its own `ExamplesRow`, and the second begin fails with "case already begun". A handler called without `case.begin` fails with "no active case" instead of creating one implicitly.
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-03, Stage 1.2

**Feature:** The ledger is the single, byte-preserving source of stage ownership.

- **Scenario:** ES-1.08 `ledger apply` rewrites only tag spans
  - Given the committed suites 01..30 before H0
  - When `suiterun ledger apply` runs over a copy of those suites in a `TempDirFixture` and the copy is diffed against the originals
  - Then every changed line is a `tags:` line, the five wrapped flow-tag suites (API-023, BND-010, CLI-003, SEC-024, CPT-014) keep their wrapping byte for byte, and a second `apply` produces no diff (idempotent)
  - Proof: service:local-fs [`TempDirFixture` holding a copy of the committed suites]; Runner: gate
  - Refs: AC-06, AD-6, Stage 1.3
- **Scenario:** ES-1.09 Every case carries well-formed ledger tags
  - Given the checked-out suites and `tests/bdd/stages.yaml`
  - When `LedgerTests` runs
  - Then each case has exactly one vote tag and exactly one switch tag, every Cover/Merge case has exactly one stage tag, every stage tag names a stage in `stages.yaml`, and each stage's `owes` equals the set of cases carrying its tag
  - Proof: service:repo-tree [`actions/checkout` working tree, read-only]; Runner: gate
  - Refs: AC-06, S-4, Stage 1.3
- **Scenario:** ES-1.10 The H0 split produces 708 cases with 205 owed by the harness
  - Given the 18 scope-gated cases listed in tech-spec 3.3, with the stage tech-spec 3.3 provisionally gave each remainder
  - When the split is applied and `ledger check` and `ledger report` run
  - Then 17 ids are split: each keeps its id and in-scope steps as a remainder with a Cover or Merge vote, switch `pending` and exactly one stage tag, the stage `LedgerRules` derives from its remaining actions, and no remainder uses `server.*`, `container.*` or `load.run`. WASM-013 had nothing in scope left, so it is not split: it goes back to the vote as one `out` case with no stage tag and a first step `core.skip` ("a remainder with nothing in scope goes back to the vote and counts drop accordingly", implementation-plan Stage 1.4). BND-010 derives `stage-h3` rather than the provisional `stage-h4` once its server steps are gone. The ledger therefore totals 708 cases (205 harness, 126 product, 72 Defer, 305 Out) instead of the provisional 709 and 206, the harness `owes` are H1 33, H2 58, H3 43, H4 47, H5 14, H6 10 (provisional 33/58/42/48/15/10), each stage's `owes` equals its tag count, and BND-026 and SEC-015, in-scope remainders that still need bundle signing, stay owed by `stage-pg-21`. Every split-out half is a separate case named `<case>-scope-gated`, directly after its remainder, with vote `out`, switch `pending`, a first step `core.skip` citing ID-10 and no stage tag, so no harness or `PG-*` stage owes it. `stage-pg-25`, `stage-pg-28`, `stage-pg-29` and `stage-pg-32` stay in `stages.yaml` with `owes: 0`.
  - Proof: service:repo-tree [`actions/checkout` working tree, read-only]; Runner: gate
  - Refs: S-4, split-case-ownership, Stage 1.4
- **Scenario:** ES-1.24 Lint stays clean after the split
  - Given the checked-out suites and schema, and `suiterun` built from `OpaNet.Acceptance.Cli` in the same gate run and configuration
  - When `suiterun lint --path suites/*.yml --schema-root schema --binding-check --binding csharp --strict` runs in `tests/bdd`, and the same lint runs over a `TempDirFixture` copy whose SEC-015 `-scope-gated` case calls `no.such.action` instead of `core.skip`
  - Then the checked-out lint exits 0 with 0 errors and 0 warnings ("Lint clean: 30 suite file(s), 0 finding(s)."), and the edited copy exits 2 with one `E104` error naming the unknown action (negative control)
  - Proof: service:repo-tree [`actions/checkout` working tree, read-only; `suiterun` child process]; Runner: gate; Checks: checked-out lint is clean
  - Proof: service:local-fs [`TempDirFixture` holding the edited copy]; Runner: gate; Checks: the edited copy fails with `E104`
  - Refs: AC-06, Stage 1.4
- **Scenario:** ES-1.11 A hand-edited tag is caught
  - Given an in-memory suite document in which one case's `pending` is hand-changed to `active` while its stage is still `open`, and the same edit applied to a copy of the suites in a `TempDirFixture`
  - When `GuardRules` evaluates the document and `suiterun ledger check` runs over the copy
  - Then both fail, naming the case and "active case owned by an open stage"
  - Proof: in-process [`GuardRules` over the in-memory document]; Runner: gate; Checks: the document fails with the rule
  - Proof: service:local-fs [`TempDirFixture` holding the edited copy]; Runner: gate; Checks: `ledger check` fails with the rule
  - Refs: AC-06, HC-24

**Feature:** Guards keep the catalog, handlers and stages consistent.

- **Scenario:** ES-1.12 An active case that reaches a stub fails the guard
  - Given a fixture tree (in memory) where one `active` case uses an action that is not in `OpaNetActions.Implemented`
  - When `AcceptanceGuardTests` evaluates it
  - Then the guard fails, naming the case and the action. Over the committed tree, the catalog, the registrations and `suite.schema.json` list the same 56 actions (54 catalog actions plus `case.begin` and `case.end`).
  - Proof: in-process [`GuardRules` over in-memory documents]; Runner: gate; Checks: the guard fails naming the case and the action
  - Proof: service:repo-tree [`actions/checkout` working tree, read-only]; Runner: gate; Checks: committed catalog, registrations and schema list the same 56 actions
  - Refs: AC-06, Stage 1.5
- **Scenario:** ES-1.13 Closed-stage invariants
  - Given in-memory `stages.yaml` variants: a closed stage with an `open` stage in `needs`; a closed stage with `closedIn` missing or not `pr-<n>`; an active case using an action whose provider stage is open
  - When `AcceptanceGuardTests` runs over each variant
  - Then each variant fails with a message naming the rule (HC-24, the `closedIn` format rule, HC-26)
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: HC-24, HC-26, Stage 1.5
- **Scenario:** ES-1.14 Forbidden suite and assembly shapes are rejected
  - Given in-memory fixture suites that declare a suite-level `teardown`, a case with two vote tags, and an in-memory attribute list containing `[Parallelize]` for the generated project
  - When `GuardRules` evaluates them, and `AcceptanceGuardTests` runs over the checkout
  - Then each fixture fails with its rule name, and the committed tree has none of these shapes
  - Proof: in-process [`GuardRules` over in-memory fixtures]; Runner: gate; Checks: each fixture fails with its rule name
  - Proof: service:repo-tree [`actions/checkout` working tree, read-only]; Runner: gate; Checks: the committed tree has none of these shapes
  - Refs: HC-3, HC-10, HC-16, Stage 1.5
- **Scenario:** ES-1.15 `HygieneScanner` blocks unseeded randomness and real waits in acceptance code
  - Given an in-memory source string, attributed to a path under `tests/bdd/bindings/dotnet`, containing `new Random()`, `Thread.Sleep(` and `DateTime.Now`
  - When `HygieneScanner.ScanSources` scans it, and `TestHygieneTests` (in `tests/OpaNet.Syntax.Tests`) scans the checkout
  - Then each in-memory hit is reported with file and line, and the committed tree scans clean
  - Proof: in-process [`HygieneScanner.ScanSources` over in-memory strings]; Runner: gate; Checks: each in-memory hit reported with file and line
  - Proof: service:repo-tree [`HygieneScanner.Scan` over the `actions/checkout` working tree]; Runner: gate; Checks: the committed tree scans clean
  - Refs: S-9, HC-8, Stage 1.5
- **Scenario:** ES-1.16 The journal records exactly one line per `case.begin`
  - Given `OPANET_ACCEPTANCE_JOURNAL` pointing at a file under a `TempDirFixture`
  - When two cases (one of them an examples row) begin concurrently
  - Then the file holds exactly two complete JSON lines `{ "suite", "case", "row" }` with no interleaving
  - Proof: service:local-fs [`TempDirFixture`]; Runner: gate
  - Refs: AC-01, Stage 1.2

**Feature:** The gate is verified by execution identity, not by counts.

- **Scenario:** ES-1.17 Matching run passes
  - Given a synthetic `acceptance-expected.json` listing PAR-002 (5 examples rows, 5 TRX tests) and STO-001, a journal with the same 6 rows and a TRX with the same 6 passed tests
  - When `pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory <dir>` runs
  - Then it exits 0 and prints the matched counts per suite
  - Proof: service:local-fs [Pester `TestDrive:`]; Runner: gate (Pester step)
  - Refs: AC-01, PF-2c, Stage 1.6
- **Scenario:** ES-1.18 Equal count, wrong subset fails
  - Given the same expected file, and a TRX and journal holding 6 rows where one PAR-002 row is replaced by an unexpected `STO-003`
  - When the script runs
  - Then it exits non-zero and reports `missing:` with the replaced PAR-002 row and `unexpected:` with `STO-003`. A count match alone never passes.
  - Proof: service:local-fs [Pester `TestDrive:`]; Runner: gate (Pester step)
  - Refs: AC-01, architecture 8 item 14, Stage 1.6
- **Scenario:** ES-1.19 Duplicate, missing and not-executed rows each fail
  - Given three variants: a duplicated TRX row; a journal missing one expected row; a TRX with `notExecuted="1"`
  - When the script runs on each
  - Then each exits non-zero with the specific reason (`duplicates`, `missing`, `notExecuted`)
  - Proof: service:local-fs [Pester `TestDrive:`]; Runner: gate (Pester step)
  - Refs: AC-01, S-2, Stage 1.6
- **Scenario:** ES-1.20 A failed acceptance test fails verification even when identities match
  - Given matching identities and one test with `outcome="Failed"`
  - When the script runs
  - Then it exits non-zero and names the failed test
  - Proof: service:local-fs [Pester `TestDrive:`]; Runner: gate (Pester step)
  - Refs: AC-01, Stage 1.6
- **Scenario:** ES-1.21 The wired gate verifies its own run
  - Given the `build-and-test` job with `--logger trx --results-directory TestResults`, `OPANET_ACCEPTANCE_JOURNAL: TestResults/acceptance-executed.jsonl`, and the verification step after it with no `continue-on-error`
  - When the H0 PR runs CI
  - Then the verification step passes on all four legs with 0 expected and 0 executed, and `WorkflowGuardTests` fails if the step is removed or made non-blocking
  - Proof: service:vstest-trx [gate TRX and journal, read by `verify-acceptance-run.ps1`]; Runner: gate; Checks: verification passes on all four legs with 0 expected and 0 executed
  - Proof: in-process [`WorkflowGuard` rules over in-memory `build.yml` variants]; Runner: gate; Checks: a removed or non-blocking verification step fails
  - Refs: AC-01, HC-6, Stage 1.6
- **Scenario:** ES-1.22 The switch-on rule cannot silently disappear
  - Given the checked-out `.github/PULL_REQUEST_TEMPLATE.md` and `CLAUDE.md` after H0
  - When `ProcessTextGuardTests` (a rule in `AcceptanceGuardTests`) runs, and is then re-run against an in-memory copy of the template with the rule paragraph deleted
  - Then the committed files pass because both contain the `stage-pg-NN` switch-on rule: a PR completing a stage flips every case of that stage to `active` with `suiterun ledger`, closes the stage in the same PR and merges only with the gate green. The edited copy fails, naming the file.
  - Proof: service:repo-tree [`actions/checkout` working tree, read-only]; Runner: gate; Checks: the committed template and `CLAUDE.md` pass
  - Proof: in-process [in-memory copy of the template with the paragraph deleted]; Runner: gate; Checks: the edited copy fails naming the file
  - Refs: HD-10, AC-05, Stage 1.7
- **Scenario:** ES-1.23 H0 closes with nothing activated
  - Given the H0 closing-candidate PR that sets `stage-h0` to `status: closed`, `closedIn: pr-<n>` and attaches the H0 evidence record
  - When `build-and-test` runs on all four legs on that PR's head commit
  - Then 0 tests fail, the acceptance TRX reports 0 executed and 0 not-executed, `verify-acceptance-run.ps1` prints `ledgerCases: 0` with empty `missing`, `unexpected`, `duplicates` and `failed`, and the evidence record names the filter path taken per project (project property or `.runsettings`) and the `gateDurations[]` per leg. A variant `stages.yaml` with `stage-h0: open` but `closedIn: pr-12` fails the guard.
  - Proof: service:vstest-trx [gate TRX and journal, read by `verify-acceptance-run.ps1`]; Runner: gate; Checks: 0 failed, 0 executed, `ledgerCases: 0`, empty lists
  - Proof: in-process [`GuardRules` over an in-memory `stages.yaml` variant]; Runner: gate; Checks: `stage-h0: open` with `closedIn: pr-12` fails
  - Proof: review [H0 evidence record]; Runner: review; Checks: filter path per project and `gateDurations[]` recorded
  - Refs: AC-01, HC-25, Stage 1.7

---

# Phase 2: Engine and Fixture Actions H1

H1 makes 14 catalog handlers real through drivers in `OpaNet.Acceptance.Drivers`. These are `fixture.workspace/writeFiles/copy/generate`,
`fs.read/list/mutate`, `engine.build/eval/inspect/dispose`, `compile.check` and `syntax.parse/format`, plus `StepReader`,
`CaptureBuilder` and `ServiceSeams`. It then switches on the 33 owed cases: 29 from the base ledger plus the split remainders
POL-006, POL-007, POL-012 and SDK-014 (implementation-plan Stages 2.1..2.4).

### Setup
- **Type**: compose
- **Local**: `dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.UnitTest` for the driver unit tests. A command-line `--filter` replaces the project's `VSTestTestCaseFilter` (implementation-plan Stage 1.1), so every ad-hoc filter must repeat the switch or stage category and the runner category. To run one suite as the gate runs it: `dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest --filter "FullyQualifiedName~OpaNet.Acceptance.Suites.Suite_13.&TestCategory=active&TestCategory=gate"`. To rehearse one suite before activation: `--filter "FullyQualifiedName~OpaNet.Acceptance.Suites.Suite_13.&TestCategory=stage-h1&TestCategory=gate"`. To rehearse the whole stage: `--filter "TestCategory=stage-h1&TestCategory=gate"`. A bare `FullyQualifiedName~OpaNet.Acceptance.Suites.Suite_13.` filter is wrong, because it also runs pending and `out` cases such as STO-002, whose first step is `core.skip`. Optionally set `OPANET_E2E_FS_ROOT` to keep workspaces on a chosen drive. Optional Linux reproduction of one CI leg, using the sequential orchestration of 1.4 (never `docker compose up`): run `restore`, `acceptance-gate`, `acceptance-verify` in that order, each as `docker compose -f tests/e2e/h1-engine-fixture/docker-compose.yml run --rm --no-deps <service>`, chained with `&&` so the first non-zero exit stops the chain and becomes the exit code.
- **CI runner**: GitHub-hosted `ubuntu-latest` and `windows-latest`, `build-and-test` job of `.github/workflows/build.yml`, Debug and Release matrix legs. The job runs the commands natively and sets `OPANET_ACCEPTANCE_JOURNAL` at step level; no CI job runs docker or the compose file.
- **Secrets**: none.
- **Pre-test bootstrap**: none.
- **Gate provisioning**: every H1 case self-provisions in the test process. `engine.*`, `compile.check` and `syntax.*` call `RegoEngineBuilder`, `CompilerPipeline`, `Parser`, `AstLowerer` and `Formatter` directly. `fixture.*` and `fs.*` create a `TempDirFixture` workspace registered on the case's `ResourceStack`. With `OPANET_E2E_FS_ROOT` unset, as on the Forge gate, that workspace is under the OS temp directory; when the variable is set, it is under that root. `corpus:` copies read `EmbeddedCorpus` from a loaded assembly. `services` map to `ServiceSeams` (fixed clock, seed 42, no network), so no case touches the real clock, DNS or network. None needs docker or skips.
- **Compose file**: `tests/e2e/h1-engine-fixture/docker-compose.yml` defines the one-shot services of the base stack of 1.4, run in the sequence of 1.4: `restore` (restores `OpaNet.sln` into a shared `nuget` volume and saves Pester into a `modules` volume; the only service with network), `acceptance-gate` (`network_mode: none`; runs `dotnet test OpaNet.sln -c Release --no-restore --logger trx --results-directory TestResults` with `OPANET_E2E_FS_ROOT=/fsroot` on a `tmpfs` and `OPANET_ACCEPTANCE_JOURNAL=/src/TestResults/acceptance-executed.jsonl`) and `acceptance-verify` (`network_mode: none`; run as the third step, only after `acceptance-gate` has exited 0, and runs `pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults` and `Invoke-Pester scripts/tests`). Its `/fsroot` root exercises the H1 file actions on a non-default root.

### Scenarios

**Feature:** Engine, compile and syntax actions drive the real product API and report product errors as data.

- **Scenario:** ES-2.01 STO-001 builds, evaluates and rebuilds a named engine
  - Given suite `13-storage-and-transactions.yml` case STO-001 tagged `active` and `stage-h1`
  - When the generated test runs `engine.build` with data, `engine.eval` and a rebuild under the same name
  - Then the evaluation sees the committed data, `engine.inspect` reports the version incremented by the rebuild, and `case.end` reports `leaks: []`
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-04, S-4, Stage 2.3
- **Scenario:** ES-2.02 PAR-002 rejects invalid syntax on all five examples rows
  - Given suite `02-parser.yml` case PAR-002 with 5 examples rows tagged `active`
  - When the gate runs
  - Then the TRX holds 5 passed tests, one per row, each `syntax.parse` capture has `ok: false` with a parse error and location, no exception escapes the handler, and the journal holds 5 lines for PAR-002
  - Proof: in-process [generated `Suite_02` tests calling `Parser` in memory]; Runner: gate; Checks: each capture has `ok: false` with error and location, and no exception escapes
  - Proof: service:vstest-trx [gate TRX and journal, read by `verify-acceptance-run.ps1`]; Runner: gate; Checks: 5 passed TRX tests, one per row, and 5 journal lines for PAR-002
  - Refs: AC-01, AC-04, Stage 2.4
- **Scenario:** ES-2.03 A compile error is captured, not thrown
  - Given `compile.check` of a module calling an undefined function
  - When the step runs
  - Then the capture has `ok: false` and one error with code `rego_type_error`, and the step itself succeeds so later `core.assert` steps can inspect the error
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-03, HC-17, Stage 2.3
- **Scenario:** ES-2.04 An option the facade cannot honour fails the step instead of being ignored
  - Given `engine.build` with `interQueryCache: true` (or `printStatements`, `strict`, `unsafeBuiltins`; F-13)
  - When the step runs
  - Then `ActionException.Failed` names the option, and any case that needs it stays `pending` with its product stage instead of being weakened
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-03, HC-17, HC-18, Stage 2.1
- **Scenario:** ES-2.05 A misspelt parameter fails the step
  - Given an `engine.eval` step with `qeury:` instead of `query:`
  - When `StepReader` validates it
  - Then `ActionException.Failed` names `qeury` and the catalog's allowed keys
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-03, HC-17
- **Scenario:** ES-2.06 Capture shape equals the catalog exactly
  - Given every H1 handler's `CaptureBuilder` output for a minimal valid step
  - When `CatalogShape.AssertMatches` compares it to the embedded catalog copy
  - Then each capture has exactly the catalog keys. A builder missing `traceCounts` for `engine.eval` fails, naming the key.
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-03, HC-17, S-5
- **Scenario:** ES-2.07 Services are deterministic and never real
  - Given `engine.build` with `services: { seed: 7, clock: "2024-01-01T00:00:00Z" }` and a query calling `time.now_ns()`, and a second build with no `services`
  - When each is evaluated twice, one second of wall time apart
  - Then the first returns `1704067200000000000` both times, the second returns the same fixed default instant both times, and `HygieneScanner` finds no `DateTime.Now`, `new Random()` or `Dns.` call in the drivers
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate; Checks: fixed and default instants are stable across wall time
  - Proof: service:repo-tree [`HygieneScanner.Scan` over the `actions/checkout` working tree]; Runner: gate; Checks: no `DateTime.Now`, `new Random()` or `Dns.` in the drivers
  - Refs: HC-8, Stage 2.1
- **Scenario:** ES-2.08 Format is idempotent
  - Given `syntax.format` of an unformatted module
  - When it is formatted twice
  - Then the second output is byte-equal to the first
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-03, Stage 2.3

**Feature:** Fixture and file actions are isolated per case and identical on both operating systems.

- **Scenario:** ES-2.09 POL-008 writes files into a per-case workspace that `case.end` removes
  - Given case POL-008 using `fixture.workspace` and `fixture.writeFiles`
  - When the gate runs it and then `case.end` runs
  - Then the files were readable through `fs.read`, the workspace directory no longer exists afterwards, and `leaks` is `[]`
  - Proof: service:local-fs [`TempDirFixture`]; Runner: gate
  - Refs: AC-03, AC-04, HC-11, Stage 2.2
- **Scenario:** ES-2.10 Listing and generation are OS-stable
  - Given a workspace with files `beta/x.rego`, `alpha/y.rego` and `Zeta/z.rego`, and `fixture.generate` with `seed: 42` run twice. The three directory names are physically distinct, so no two siblings differ only by case, and the tree is valid on case-insensitive NTFS and on case-sensitive ext4.
  - When `fs.list` runs and both generated trees are hashed
  - Then the list is `Zeta/z.rego`, `alpha/y.rego`, `beta/x.rego` on both OS legs. Ordinal order puts upper-case `Z` (0x5A) before lower-case `a` (0x61), whereas a culture-aware sort would put `Zeta` last. Separators are `/` on both legs, and the SHA-256 values of the two generated trees are equal on both legs.
  - Proof: service:local-fs [`TempDirFixture`]; Runner: gate
  - Refs: HC-8, HC-13, Stage 2.2
- **Scenario:** ES-2.11 Split remainders POL-006, POL-007, POL-012 and SDK-014 run their in-scope half
  - Given the split remainder cases owed by `stage-h1` (POL-006 "Reject syntactically invalid policy", SDK-014 "Reconfigure embedded instance")
  - When the gate runs them
  - Then each passes using only H0/H1 actions. Each split-out half (the `server.*` steps) is a separate case with vote `out`, switch `pending`, a first step `core.skip` and **no stage tag**, so neither H1 nor any `PG-*` stage owes it.
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate; Checks: each remainder passes with H0/H1 actions
  - Proof: service:repo-tree [`LedgerTests` over the `actions/checkout` working tree]; Runner: gate; Checks: split-out halves are `out`, `core.skip` first, no stage tag
  - Refs: S-4, split-case-ownership
- **Scenario:** ES-2.12 Workspace root honours OPANET_E2E_FS_ROOT and works without it
  - Given one run with `OPANET_E2E_FS_ROOT` set to a fresh directory and one with it unset
  - When a case creates a workspace in each run
  - Then the first workspace is under that root, the second is under `Path.GetTempPath()/opanet-tests`, and both are deleted on dispose. Existing `TempDirFixture()` callers are unchanged.
  - Proof: service:local-fs [`TempDirFixture`]; Runner: gate
  - Refs: AC-02, F-11, Stage 2.1

**Feature:** H1 closes in a single PR with its 33 owed cases active and nothing else.

- **Scenario:** ES-2.13 No active H1 case reaches a stub
  - Given the H1 closing candidate with `stage-h1` cases `active`
  - When `AcceptanceGuardTests` runs
  - Then every action those cases use is in `OpaNetActions.Implemented`, `stage-h0` and `stage-h1` are closed, and a case of another stage that uses `cli.run` is still `pending`
  - Proof: service:repo-tree [`actions/checkout` working tree, read-only]; Runner: gate
  - Refs: AC-06, HC-26, Stage 2.4
- **Scenario:** ES-2.14 The gate executed exactly the H1 set
  - Given the H1 closing candidate's head commit
  - When `verify-acceptance-run.ps1` reads its TRX and journal on all four legs
  - Then `ledgerCases` equals the `stage-h1` `owes` (33 provisional, minus any HC-23 moves listed in `movedCases[]`), and `missing`, `unexpected`, `duplicates` and `failed` are empty
  - Proof: service:vstest-trx [the run's own TRX and `OPANET_ACCEPTANCE_JOURNAL` journal, read by `verify-acceptance-run.ps1`]; Runner: gate
  - Refs: AC-01, AC-04, S-2, Stage 2.4
- **Scenario:** ES-2.15 Activation is one ledger command in the closing PR
  - Given the rehearsal runs of suites 01..06, 13, 14 and 18 with `--filter "TestCategory=stage-h1&TestCategory=gate"`, all passing while the cases are still `pending`
  - When `suiterun ledger apply --activate stage-h1` runs in the closing PR
  - Then the diff changes only `pending` to `active` on `stage-h1` cases, `stages.yaml` sets `stage-h1` closed with `closedIn: pr-<n>` in the same commit, and no case of another stage changes
  - Proof: service:repo-tree [`AcceptanceGuardTests` and `LedgerTests` over the `actions/checkout` working tree]; Runner: gate; Checks: `stage-h1` closed with `closedIn: pr-<n>` and its cases active, guards green
  - Proof: review [the closing PR diff]; Runner: review; Checks: the diff changes only `stage-h1` switch tags and `stages.yaml`, in one commit
  - Refs: AC-06, HC-16, HC-24
- **Scenario:** ES-2.16 Preflight refuses activation when a provider is open
  - Given a copy of the suites and `stages.yaml` in a `TempDirFixture` where an owed case uses an action whose provider stage is not closed and not the stage itself
  - When `suiterun ledger report --stage stage-h1 --assume-closed` runs over that copy
  - Then it exits non-zero, naming the case, the action and the open provider stage
  - Proof: service:local-fs [`TempDirFixture` holding the edited copy]; Runner: gate
  - Refs: HC-26, Stage 2.4
- **Scenario:** ES-2.17 The H1 evidence record is complete
  - Given the merged H1 PR
  - When the reviewer checks its description
  - Then it holds `casesActivated[]` with results, `pendingByStage{}`, `movedCases[]` and `productDefects[]` (each with reason), `gateDurations[]` for four legs, `mergeCommit` and `mainGateRun`
  - Proof: review [PR description and evidence record]; Runner: review
  - Refs: AC-08, S-11, S-13

---

# Phase 3: Corpus and Golden Actions H2

H2 moves the conformance runner into `OpaNet.Conformance.Core` behind preservation baselines. It adds `conformance.run` and
`golden.compare`, vendors `compilecases` and `scheduler`, commits the missing goldens and switches on the 58 owed cases
(implementation-plan Stages 3.1..3.5).

### Setup
- **Type**: compose
- **Local**: `dotnet test tests/OpaNet.Conformance` for the moved runner and baselines. `dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest --filter "TestCategory=stage-h2&TestCategory=gate"` for the rehearsal. Golden regeneration is off-gate: `pwsh scripts/regen-goldens.ps1 -Kind <kinds>` with `opa` 1.23.0 on PATH. Baseline capture: set `OPANET_CAPTURE_BASELINES` to an output directory and run `CaptureConformanceBaselines` at the capture commit `C`. Optional Linux reproduction of one CI leg, using the sequential orchestration of 1.4 (never `docker compose up`): run `restore`, `acceptance-gate`, `acceptance-verify` in that order, each as `docker compose -f tests/e2e/h2-corpus-golden/docker-compose.yml run --rm --no-deps <service>`, chained with `&&` so the first non-zero exit stops the chain and becomes the exit code.
- **CI runner**: GitHub-hosted `ubuntu-latest` and `windows-latest`, `build-and-test` job of `.github/workflows/build.yml`, Debug and Release matrix legs. The job runs the commands natively and sets `OPANET_ACCEPTANCE_JOURNAL` at step level; no CI job runs docker or the compose file. The existing Pester step runs `scripts/tests/*.Tests.ps1`.
- **Secrets**: none.
- **Pre-test bootstrap**: none on the gate. Off-gate, once per H2 (assumption A-4): a developer with `opa` 1.23.0 runs `regen-goldens.ps1`, and a second reviewer runs `scripts/replay-baseline-capture.ps1 -Directory testdata/harness-baselines/conformance`.
- **Gate provisioning**: the corpus, `compilecases`, `scheduler`, goldens and harness baselines are embedded resources (`Embedded.props`), so the gate needs no `opa` binary, no network and no checkout-relative path for them. `OPANET_CAPTURE_BASELINES` is never set on the gate, in CI or in compose. The capture test writes into a `TempDirFixture` and proves determinism there. Nothing needs docker or skips.
- **Compose file**: `tests/e2e/h2-corpus-golden/docker-compose.yml` defines the one-shot services of the base stack of 1.4, run in the sequence of 1.4: `restore` (restores `OpaNet.sln` into a shared `nuget` volume and saves Pester into a `modules` volume; the only service with network), `acceptance-gate` (`network_mode: none`; runs `dotnet test OpaNet.sln -c Release --no-restore --logger trx --results-directory TestResults` with `OPANET_E2E_FS_ROOT=/fsroot` on a `tmpfs` and `OPANET_ACCEPTANCE_JOURNAL=/src/TestResults/acceptance-executed.jsonl`) and `acceptance-verify` (`network_mode: none`; run as the third step, only after `acceptance-gate` has exited 0, and runs `pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults` and `Invoke-Pester scripts/tests`). The `mcr.microsoft.com/dotnet/sdk:10.0` image has no `opa` binary, so a green stack also shows that the goldens alone carry every "same as OPA" claim. Regeneration and baseline capture stay outside compose.

### Scenarios

**Feature:** The conformance runner move preserves behaviour exactly.

- **Scenario:** ES-3.01 Outcomes are byte-identical after the move
  - Given `conformance-outcomes.v1.txt` captured at the merged capture-tooling commit `C` and embedded
  - When `HarnessBaselineTests.CompareOutcomes` reruns the moved runner over the embedded corpus
  - Then `GoldenComparer` returns `match: true` with no normalizer on all four legs
  - Proof: golden [committed goldens embedded via `Embedded.props`, compared by `GoldenComparer`]; Runner: gate
  - Refs: AC-02, S-8, HC-20, Stage 3.2
- **Scenario:** ES-3.02 Surface and inventory change only by declared additions
  - Given `conformance-api.v1.txt`, `conformance-api.additions.txt` (only `ConformanceCorpus.Load(ConformanceSource)` and the `ConformanceSource` enum) and `moved-test-inventory.v1.txt`
  - When `CompareApi` and `InventoryContainsBaseline` run
  - Then the surface equals baseline plus exactly the declared lines, every baseline test name is present, and a renamed test in a scratch copy is reported missing
  - Proof: golden [committed goldens embedded via `Embedded.props`, compared by `GoldenComparer`]; Runner: gate
  - Refs: AC-02, S-8, Stage 3.2
- **Scenario:** ES-3.03 Baselines are reproducible by someone else
  - Given the move PR's committed baselines and `baselines.meta.json` with `capturedAtCommit = C`
  - When a reviewer other than the author runs `scripts/replay-baseline-capture.ps1`
  - Then the JSON verdict is `pass` (C is an ancestor of `main`, the capture test executed and passed, the files are byte-equal with matching SHA-256), and it is recorded as `baselineCapture[].reproducedBy`. A sample TRX with 0 executed tests gives `fail` with `testsExecuted: 0`.
  - Proof: review [reviewer's run of `replay-baseline-capture.ps1` on the move PR]; Runner: review; Checks: verdict `pass` recorded as `baselineCapture[].reproducedBy`
  - Proof: service:local-fs [Pester `TestDrive:`]; Runner: gate (Pester step); Checks: a sample TRX with 0 executed tests gives `fail`
  - Refs: AC-02, AC-08, HC-20

**Feature:** "Same as OPA" is proven only by committed goldens.

- **Scenario:** ES-3.04 REGO-001 runs its corpus category through `conformance.run`
  - Given case REGO-001 "Boolean values and expressions" tagged `active`
  - When the gate runs it
  - Then the `conformance.run` counts equal `ConformanceRunner` run directly with the same `exclusions.json`, and the test passes
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-04, Stage 3.3
- **Scenario:** ES-3.05 PAR-004 formatter output matches the OPA 1.23.0 golden
  - Given case PAR-004 formatting a tab-indented module with a line comment and blank lines, and a space-indented module
  - When `syntax.format` output is passed to `golden.compare` against `opa-1.23.0/goldens/fmt`
  - Then `match: true` on all four legs without an `eol` normalizer, because `testdata/** -text` keeps bytes as committed
  - Proof: golden [committed goldens embedded via `Embedded.props`, compared by `GoldenComparer`]; Runner: gate
  - Refs: AC-04, HC-12, HC-13
- **Scenario:** ES-3.06 A golden mismatch is data, not an exception
  - Given `golden.compare` of an existing golden against deliberately different bytes
  - When it runs
  - Then the capture is `match: false` with a non-empty `diff`, the step succeeds, and the case fails only at its `core.assert` on `match`
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-03, Stage 3.3
- **Scenario:** ES-3.07 Line endings are compared raw unless normalisation is asked for
  - Given expected `a\nb\n` and actual `a\r\nb\n`
  - When `golden.compare` runs without `normalize`, and again with `normalize: [eol]`
  - Then the first returns `match: false` with a diff naming line 1, and the second returns `match: true`
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: HC-13, architecture 8 item 11
- **Scenario:** ES-3.08 A missing golden or unvendored source fails the step
  - Given `golden.compare` naming a golden that does not exist, and `conformance.run` with `source: scheduler` on a build without the scheduler testdata
  - When each runs
  - Then `ActionException.Failed` names the missing golden or source. Neither is reported as `match: false` or as a skipped test.
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-03, HC-7, HC-12
- **Scenario:** ES-3.09 New goldens are fresh and every golden an H2 case names exists
  - Given the committed `cli/parse-errors`, `cli/compile-errors` and new eval goldens with SHA-256 sidecars
  - When `StaleGoldenTests` and the `LedgerTests` golden-name rule run
  - Then 0 goldens are stale and every `golden.compare` name in a `stage-h2` case resolves through `GoldenSet.Load`
  - Proof: golden [embedded goldens and SHA-256 sidecars, checked by `StaleGoldenTests`]; Runner: gate; Checks: 0 stale goldens
  - Proof: service:repo-tree [`LedgerTests` over the `actions/checkout` working tree]; Runner: gate; Checks: every `stage-h2` golden name resolves through `GoldenSet.Load`
  - Refs: HC-12, Stage 3.4
- **Scenario:** ES-3.10 Regeneration refuses any `opa` other than 1.23.0
  - Given a fake `opa` script under `TestDrive:` that prints version 1.22.0
  - When `regen-goldens.ps1 -Opa <fake> -Kind cli` runs in Pester
  - Then it exits non-zero and writes no file
  - Proof: service:local-fs [`TempDirFixture`]; Runner: gate (Pester step)
  - Refs: HC-12, Stage 3.4
- **Scenario:** ES-3.11 Golden regeneration is evidenced
  - Given the off-gate regeneration for the new kinds
  - When the reviewer checks the H2 PR
  - Then the evidence record carries `goldenRegenLog` showing `opa version` 1.23.0, and the golden diff was reviewed like code
  - Proof: review [H2 evidence record `goldenRegenLog` and the golden diff]; Runner: review
  - Refs: AC-08, HC-12

**Feature:** H2 closes with exactly its 58 owed cases added to the active set.

- **Scenario:** ES-3.12 Vendored sources load
  - Given `ConformanceCorpus.Load(ConformanceSource.Scheduler)` and `Load(ConformanceSource.CompileCases)`
  - When enumerated
  - Then each returns at least one case, and the Apache-2.0 attribution sits beside the vendored files
  - Proof: in-process [embedded `ConformanceCorpus`]; Runner: gate; Checks: each source loads at least one case
  - Proof: service:repo-tree [`actions/checkout` working tree, read-only]; Runner: gate; Checks: Apache-2.0 attribution sits beside the vendored files
  - Refs: HC-13, HC-14, Stage 3.4
- **Scenario:** ES-3.13 Cumulative identity after H2
  - Given H1 and H2 closed in the H2 closing candidate
  - When `verify-acceptance-run.ps1` runs on all four legs
  - Then `ledgerCases` equals the H1 plus H2 `owes` and every list is empty. The existing `tests/OpaNet.Conformance` run has 0 failures, and its skips are only the rows classified by `exclusions.json` or `unsupported_builtin`.
  - Proof: service:vstest-trx [the run's own TRX and `OPANET_ACCEPTANCE_JOURNAL` journal, read by `verify-acceptance-run.ps1`]; Runner: gate
  - Refs: AC-01, AC-02, AC-04, S-1, Stage 3.5

---

# Phase 4: CLI Bundle and Key Actions H3

H3 adds the only planned product change: the additive `CliApp.Run(args, CliRunContext)` overload in `OpaNet.Rego.Cli`.
It adds `cli.run` over that overload, `bundle.write/read/sign/applyDelta` over `OpaNet.Bundles`, and
`fixture.keys/certificates/jwt/patchJson`. It then switches on the 42 owed cases, which include the split remainders DAT-017, OBS-019 and CMP-024
(implementation-plan Stages 4.1..4.4).

### Setup
- **Type**: compose
- **Local**: `dotnet test tests/OpaNet.Cli.Tests --filter "FullyQualifiedName~CliRunContextTests"` for the seam. `dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.UnitTest` for `CliDriverTests`, `BundleDriverTests` and `KeyMaterialDriverTests`. `dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest --filter "TestCategory=stage-h3&TestCategory=gate"` for the rehearsal. Package check: `dotnet pack src/OpaNet.Cli -c Release -o <temp>` and then `pwsh scripts/verify-packages.ps1 -PackagesDirectory <temp>`. Optional Linux reproduction of one CI leg, using the sequential orchestration of 1.4 (never `docker compose up`): run `restore`, `acceptance-gate`, `acceptance-verify` in that order, each as `docker compose -f tests/e2e/h3-cli-bundle-keys/docker-compose.yml run --rm --no-deps <service>`, chained with `&&` so the first non-zero exit stops the chain and becomes the exit code.
- **CI runner**: GitHub-hosted `ubuntu-latest` and `windows-latest`, `build-and-test` job of `.github/workflows/build.yml`, Debug and Release matrix legs. The job runs the commands natively and sets `OPANET_ACCEPTANCE_JOURNAL` at step level; no CI job runs docker or the compose file. The existing Release/ubuntu pack and verify steps cover the unchanged package set.
- **Secrets**: none. Keys, certificates and JWTs are generated per case into the case workspace and never committed (HC-11).
- **Pre-test bootstrap**: none.
- **Gate provisioning**: `cli.run` calls `CliApp.Run(args, CliRunContext)` in the test process with `StringConsole` and either `InMemoryFileSystemView` or `PhysicalFileSystemView(workspace)`. The environment comes only from `CliRunContext.Environment`, and time comes from the injected `TimeProvider`. Bundles are written to and read from a `TempDirFixture` workspace, which is under the OS temp directory when `OPANET_E2E_FS_ROOT` is unset. Key material comes from `System.Security.Cryptography` in-process. There is no child process, no network, no `opa` binary and no docker, and nothing skips. CLI "same as OPA" checks use the committed `testdata/opa-1.23.0/cli/**` goldens.
- **Compose file**: `tests/e2e/h3-cli-bundle-keys/docker-compose.yml` defines the one-shot services of the base stack of 1.4, run in the sequence of 1.4: `restore` (restores `OpaNet.sln` into a shared `nuget` volume and saves Pester into a `modules` volume; the only service with network), `acceptance-gate` (`network_mode: none`; runs `dotnet test OpaNet.sln -c Release --no-restore --logger trx --results-directory TestResults` with `OPANET_E2E_FS_ROOT=/fsroot` on a `tmpfs` and `OPANET_ACCEPTANCE_JOURNAL=/src/TestResults/acceptance-executed.jsonl`) and `acceptance-verify` (`network_mode: none`; run as the third step, only after `acceptance-gate` has exited 0, and runs `pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults` and `Invoke-Pester scripts/tests`). `acceptance-verify` also runs `dotnet pack src/OpaNet.Cli -c Release --no-restore -o /tmp/packages` and `pwsh scripts/verify-packages.ps1 -PackagesDirectory /tmp/packages` for ES-4.01. `acceptance-gate` runs with `network_mode: none`, which shows that `cli.run` needs no child process or network.

### Scenarios

**Feature:** The CLI seam is additive and isolates every run.

- **Scenario:** ES-4.01 The three-argument overload delegates with identical output
  - Given `opanet eval -d policy.rego data.p` over an `InMemoryFileSystemView`
  - When it runs through `CliApp.Run(args, IConsole, IFileSystemView)` and through `CliApp.Run(args, CliRunContext)`
  - Then exit code, stdout and stderr are identical, `verify-packages.ps1` still passes for `OpaNet.Cli`, and the public surface differs only by `CliRunContext` and the new overload
  - Proof: in-process [test assembly, `InMemoryFileSystemView`, reflection over `OpaNet.Cli`]; Runner: gate; Checks: identical exit code, stdout and stderr; surface differs only by the overload
  - Proof: service:local-fs [`./packages` written by the Release/ubuntu `dotnet pack` step]; Runner: gate (Release/ubuntu pack-and-verify step); Checks: `verify-packages.ps1` passes for `OpaNet.Cli`
  - Refs: AC-02, S-12, HC-19, Stage 4.1
- **Scenario:** ES-4.02 `cli.run` never reads the process environment
  - Given the process environment variable `OPANET_PROBE=process` and a `cli.run` step with `env: { OPANET_PROBE: ctx }`
  - When a command that reads that variable runs
  - Then it observes `ctx`. With `env` omitted, it observes the variable as unset, not `process`.
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: HC-8, Stage 4.1
- **Scenario:** ES-4.03 CLI-010 `opa parse` output equals the OPA 1.23.0 golden
  - Given case CLI-010 copying the committed golden input `authz.rego` with `fixture.copy` into a workspace
  - When `cli.run parse` runs and its stdout goes to `golden.compare`
  - Then `match: true` on all four legs, with no normaliser beyond those the case lists
  - Proof: golden [committed goldens embedded via `Embedded.props`, compared by `GoldenComparer`]; Runner: gate
  - Refs: AC-04, HC-12, Stage 4.4
- **Scenario:** ES-4.04 A failing command is evidence, not a harness error
  - Given a workspace with a syntactically invalid `policy.rego` and `cli.run check policy.rego`
  - When the step runs
  - Then the capture has a non-zero `exitCode` and a non-empty `stderr`, the step succeeds, and the case's own `core.assert` decides the outcome
  - Proof: service:local-fs [`TempDirFixture`]; Runner: gate
  - Refs: AC-03, HC-17, Stage 4.2

**Feature:** Bundles round-trip on disk; unsupported bundle features fail loudly.

- **Scenario:** ES-4.05 BND-001 loads a local bundle written by the harness
  - Given case BND-001 "Load local bundle" with `bundle.write` of two modules and data into the workspace
  - When `bundle.read` and `engine.build` with that bundle run
  - Then the read capture lists the same module paths and data, evaluation sees the bundle data, and the workspace is deleted at `case.end`
  - Proof: service:local-fs [`TempDirFixture`]; Runner: gate
  - Refs: AC-04, Stage 4.2
- **Scenario:** ES-4.06 A malformed archive is product evidence
  - Given `bundle.write` with `rawEntries` producing a manifest that is not valid JSON
  - When `bundle.read` runs
  - Then the error raised by `OpaNet.Bundles` is in the capture's error field and the step succeeds
  - Proof: service:local-fs [`TempDirFixture`]; Runner: gate
  - Refs: AC-03, Stage 4.2
- **Scenario:** ES-4.07 Signing, delta and verification fail with the PG-21 message
  - Given `bundle.sign`, `bundle.applyDelta`, and `bundle.read` with `verificationKey` and `skipVerify: false`
  - When each runs
  - Then each throws `ActionException.Failed("<action>: not supported by OpaNet yet (PG-21)")` and produces no capture. No `{ ok: false }` is fabricated (R-12).
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-03, R-12, Stage 4.2
- **Scenario:** ES-4.08 Cases that need PG-21 stay pending and are not owed by H3
  - Given the H3 closing candidate
  - When `AcceptanceGuardTests` and `ledger report` run
  - Then no `active` case uses `bundle.sign`, `bundle.applyDelta` or `bundle.read` with `verificationKey`, and BND-006, BND-026 and SEC-015 remain `pending` owed by `stage-pg-21`
  - Proof: service:repo-tree [`actions/checkout` working tree, read-only]; Runner: gate
  - Refs: AC-06, S-4, Stage 4.4

**Feature:** Key material is generated per case from the injected clock.

- **Scenario:** ES-4.09 Keys, JWTs and certificates live only in the case workspace
  - Given `fixture.keys` ES256 and RSA 2048, `fixture.jwt` with `sub: alice` at clock `2024-01-01T00:00:00Z`, and `fixture.certificates` with a 1-day leaf at clock `2030-06-01T00:00:00Z`
  - When the JWT is verified with the public key read back from the workspace and the leaf PEM is loaded
  - Then the signature is valid with `iat` 1704067200, the leaf has `NotBefore` 2030-06-01 and `NotAfter` 2030-06-02, and after `case.end` the workspace with every PEM and JWK no longer exists. No PEM, JWK or JWT path in any capture lies outside the workspace root.
  - Proof: service:local-fs [`TempDirFixture`]; Runner: gate
  - Refs: AC-03, HC-8, HC-11, Stage 4.3
- **Scenario:** ES-4.10 JSON patch applies in order and a failing test op fails the step
  - Given `{ "a": 1 }` with operations add `/b` 2, replace `/a` 3, remove `/b`, and a second step with a failing `test` operation
  - When `fixture.patchJson` runs
  - Then the first result is `{ "a": 3 }`, and the second step fails with `ActionException.Failed` naming the operation index
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-03, Stage 4.3

**Feature:** H3 closes with its remainders and provider edges satisfied.

- **Scenario:** ES-4.11 Split remainders DAT-017, OBS-019 and CMP-024 pass using H2 providers
  - Given DAT-017 "Evaluate updated data immediately", OBS-019 and CMP-024 owed by `stage-h3`, where OBS-019 and CMP-024 also call H2's `conformance.run` / `golden.compare`
  - When `ledger report --stage stage-h3 --assume-closed` runs and then the gate runs
  - Then the preflight lists H0, H1 and H2 as closed providers, the three split-out halves are `out` cases with no stage tag, and each remainder passes. CMP-024 compares against the corpus expectations, because `conformance.run` cannot yet disable optimisations.
  - Proof: service:repo-tree [`ledger report` and `LedgerTests` over the `actions/checkout` working tree]; Runner: gate; Checks: preflight lists H0..H2 closed; split-out halves have no stage tag
  - Proof: service:local-fs [`TempDirFixture`]; Runner: gate; Checks: DAT-017 passes
  - Proof: golden [committed goldens embedded via `Embedded.props`, compared by `GoldenComparer`]; Runner: gate; Checks: OBS-019 passes
  - Proof: in-process [embedded corpus through `conformance.run`]; Runner: gate; Checks: CMP-024 passes
  - Refs: S-4, HC-26, split-case-ownership
- **Scenario:** ES-4.12 Cumulative identity after H3
  - Given H1, H2 and H3 closed in the H3 closing candidate
  - When `verify-acceptance-run.ps1` runs on all four legs
  - Then `ledgerCases` equals the H1 + H2 + H3 `owes` minus recorded moves, every list is empty, and the evidence record lists `casesActivated[]` (42 provisional) and `gateDurations[]`
  - Proof: service:vstest-trx [gate TRX and journal, read by `verify-acceptance-run.ps1`]; Runner: gate; Checks: `ledgerCases` equals the H1..H3 `owes` minus moves, lists empty
  - Proof: review [H3 evidence record]; Runner: review; Checks: `casesActivated[]` and `gateDurations[]` present
  - Refs: AC-01, AC-04, AC-08, Stage 4.4

---

# Phase 5: Network Host Telemetry and Store Actions H4

H4 adds `LoopbackHttpFixture` and `httpstub.*`. It moves `DesignerHostFactory` into `OpaNet.TestFixtures` behind
preservation baselines and adds `host.start/stop/request/lsp`, `telemetry.listen/collect`, `engine.evalMany` and
`store.create/transact/contend`. It then switches on the 48 owed cases, which include the remainders POL-001, POL-002, POL-004, POL-005, POL-010,
POL-011, DEP-016 and BND-010 (implementation-plan Stages 5.1..5.6).

### Setup
- **Type**: compose
- **Local**: `dotnet test tests/OpaNet.Designer.Host.Tests` for the move and baselines. `dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.UnitTest` for the stub, host, telemetry and store drivers. `dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest --filter "TestCategory=stage-h4&TestCategory=gate"` for the rehearsal. Baseline capture at the merged commit `C`: set `OPANET_CAPTURE_BASELINES` and run `CaptureDesignerHostFactoryBaselines`. Optional Linux reproduction of one CI leg, using the sequential orchestration of 1.4 (never `docker compose up`): run `restore`, `acceptance-gate`, `acceptance-verify` in that order, each as `docker compose -f tests/e2e/h4-network-host-store/docker-compose.yml run --rm --no-deps <service>`, chained with `&&` so the first non-zero exit stops the chain and becomes the exit code.
- **CI runner**: GitHub-hosted `ubuntu-latest` and `windows-latest`, `build-and-test` job of `.github/workflows/build.yml`, Debug and Release matrix legs. The job runs the commands natively and sets `OPANET_ACCEPTANCE_JOURNAL` at step level; no CI job runs docker or the compose file. `HostDriverProcessIntegrationTests` (`ci-only`) runs only in `acceptance-process` (Phase 6).
- **Secrets**: none. Optional TLS on the stub uses a certificate generated in the test process.
- **Pre-test bootstrap**: none on the gate. For the move PR, a reviewer other than the author runs `scripts/replay-baseline-capture.ps1 -Directory testdata/harness-baselines/designer-host` once.
- **Gate provisioning**: `LoopbackHttpFixture` starts Kestrel inside the test process on `127.0.0.1:0` and reads the assigned port back. It is the only allow-listed socket bind in `HygieneScanner`. The OTLP receiver is a route on that fixture. `host.start mode: testServer` uses `DesignerHostFactory` over ASP.NET Core `TestServer`, so there is no socket and no published host. Stores use `InMemoryStore`. Telemetry uses per-case `ActivityListener` and `MeterListener`. Delays use `FakeTimeProvider`, never a wall-clock wait. None of these has a connection variable. They are always created in-test, so the Forge gate runs every H4 scenario with no docker and no skip.
- **Compose file**: `tests/e2e/h4-network-host-store/docker-compose.yml` defines the one-shot services of the base stack of 1.4, run in the sequence of 1.4: `restore` (restores `OpaNet.sln` into a shared `nuget` volume and saves Pester into a `modules` volume; the only service with network), `acceptance-gate` (`network_mode: none`; runs `dotnet test OpaNet.sln -c Release --no-restore --logger trx --results-directory TestResults` with `OPANET_E2E_FS_ROOT=/fsroot` on a `tmpfs` and `OPANET_ACCEPTANCE_JOURNAL=/src/TestResults/acceptance-executed.jsonl`) and `acceptance-verify` (`network_mode: none`; run as the third step, only after `acceptance-gate` has exited 0, and runs `pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults` and `Invoke-Pester scripts/tests`). `acceptance-gate` runs with `network_mode: none`, which keeps only the loopback interface. `LoopbackHttpFixture` still binds `127.0.0.1:0` inside the test process, and the green run shows that no case needs a non-loopback network. The stack starts no HTTP stub, OTLP collector or host container.

### Scenarios

**Feature:** The `DesignerHostFactory` move preserves behaviour exactly.

- **Scenario:** ES-5.01 Factory behaviour and source are unchanged by the move
  - Given the embedded `designer-host-factory-behavior.v1.txt` and `designer-host-factory.premove.cs.txt` captured at `C`
  - When `HarnessBaselineTests` reruns `DesignerHostBehaviorProbe` against the moved factory and reads the moved `tests/OpaNet.TestFixtures/DesignerHostFactory.cs`
  - Then `GoldenComparer` returns `match: true` for behaviour (all nine keys, including `lsp.connect Open Closed /lsp`), and the source equals the baseline after replacing only the `namespace` line
  - Proof: golden [embedded `designer-host-factory-behavior.v1.txt`; probe text produced on `TestServer` with a `TempDirFixture` web root]; Runner: gate; Checks: behaviour matches on all nine keys
  - Proof: service:repo-tree [moved `.cs` read from the `actions/checkout` working tree, compared with the embedded pre-move source baseline]; Runner: gate; Checks: source equals the baseline apart from the `namespace` line
  - Refs: AC-02, S-8, HC-20, Stage 5.3
- **Scenario:** ES-5.02 Existing designer tests survive the move
  - Given the moved factory
  - When `tests/OpaNet.Designer.Host.Tests` runs and `InventoryContainsBaseline` checks it
  - Then 0 tests fail, every original test name is present, and the reviewer's replay verdict is recorded as `baselineCapture[].reproducedBy`
  - Proof: service:designer-host [`DesignerHostFactory` on `TestServer`]; Runner: gate; Checks: 0 failures, every original test name present
  - Proof: review [move PR evidence record]; Runner: review; Checks: replay verdict recorded as `baselineCapture[].reproducedBy`
  - Refs: AC-02, AC-08, Stage 5.3

**Feature:** HTTP stubs are loopback-only, journaled and released per case.

- **Scenario:** ES-5.03 Stub binds loopback on an OS-assigned port and releases it
  - Given `httpstub.start` with route `GET /v1/x` and two requests from an `HttpClient`
  - When `httpstub.requests` runs, followed by `case.end`
  - Then `baseUrl` host is `127.0.0.1` with a non-zero port that no step configured, both requests are returned in order with method, path and headers, and after `case.end` a new connection to the port is refused
  - Proof: service:loopback-http [`LoopbackHttpFixture`, in-process Kestrel on `127.0.0.1:0`]; Runner: gate
  - Refs: AC-03, HC-8, HC-11, Stage 5.1
- **Scenario:** ES-5.04 Faults and delays are deterministic
  - Given routes with status 503, a connection reset, a truncated body, and a 30 s delay driven by `FakeTimeProvider`, with `services.advanceTimeMs` set
  - When the engine under test calls each route
  - Then each fault is observed by the product as configured, the delayed route completes after the fake time advances without 30 s of wall time, and `HygieneScanner` finds no `Thread.Sleep` or `Task.Delay` with a literal in the drivers
  - Proof: service:loopback-http [`LoopbackHttpFixture`, in-process Kestrel on `127.0.0.1:0`]; Runner: gate; Checks: faults observed, delay completes on fake time
  - Proof: service:repo-tree [`HygieneScanner.Scan` over the `actions/checkout` working tree]; Runner: gate; Checks: no `Thread.Sleep` or literal `Task.Delay` in the drivers
  - Refs: HC-8, Stage 5.1
- **Scenario:** ES-5.05 Anything still running at `case.end` is a leak
  - Given a case whose stub has an in-flight request held by an un-advanced fake delay
  - When `case.end` runs
  - Then the request is cancelled, the stub is stopped, `leaks` names it, and the case fails (HC-11)
  - Proof: service:loopback-http [`LoopbackHttpFixture`, in-process Kestrel on `127.0.0.1:0`]; Runner: gate
  - Refs: AC-03, HC-11

**Feature:** Designer host and LSP actions run in-memory on the gate.

- **Scenario:** ES-5.06 SEC-009 REST API authorization through the in-memory host
  - Given case SEC-009 with `host.start mode: testServer` and settings from the case
  - When `host.request` sends the case's unauthorised and authorised requests
  - Then the statuses and bodies match the case's assertions, and `GET /healthz` returns 200 with `json.status: ok`
  - Proof: service:designer-host [`DesignerHostFactory` on `TestServer`]; Runner: gate
  - Refs: AC-04, Stage 5.4
- **Scenario:** ES-5.07 PAR-007 parses Unicode strings through `host.lsp`
  - Given case PAR-007 opening `package p` with a Unicode string literal on row 1 through `host.lsp`
  - When `initialize`, `didOpen` and the diagnostics exchange run and the session closes
  - Then diagnostics match the case's positions, and `case.end` reports `leaks: []`
  - Proof: service:designer-host [`DesignerHostFactory` on `TestServer`]; Runner: gate
  - Refs: AC-04, Stage 5.4
- **Scenario:** ES-5.08 Process mode fails fast on the gate
  - Given `host.start mode: process` with `OPANET_ACCEPTANCE_HOST_PATH` unset
  - When it runs
  - Then `ActionException.Failed` names the missing published host path, no child process is started, and `case.end` reports `leaks: []`
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: HC-9, ID-3, Stage 5.4

**Feature:** Telemetry, concurrency and store actions are per-case and deterministic.

- **Scenario:** ES-5.09 SDK-019 telemetry keeps only the case's own spans
  - Given case SDK-019 "Propagate metrics and tracing" and a second case evaluating concurrently in the same process
  - When `telemetry.collect` runs in SDK-019
  - Then every returned span has a `TraceId` that SDK-019 started, the expected metrics are present, and no span from the other case appears
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-04, HC-10, AD-12, R-13
- **Scenario:** ES-5.10 OTLP export reaches the in-test receiver
  - Given an engine configured to export to the `POST /v1/traces` route of a `LoopbackHttpFixture`
  - When a query is evaluated and `telemetry.collect` runs
  - Then the receiver journal holds exactly one `POST /v1/traces` with a non-empty body
  - Proof: service:loopback-http [`LoopbackHttpFixture`, in-process Kestrel on `127.0.0.1:0`]; Runner: gate
  - Refs: Stage 5.5
- **Scenario:** ES-5.11 EVA-022 reuses a prepared query under seeded concurrency
  - Given case EVA-022 "Reuse prepared query" with `engine.evalMany` of 200 evaluations, `seed: 3` and an engine swap at iteration 100
  - When the case runs twice
  - Then both runs return the same result multiset and the same cancellation points, and the seed is recorded in the trace
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-04, HC-8, Stage 5.5
- **Scenario:** ES-5.12 CON-011 serialises writers and times out a zero-wait probe
  - Given case CON-011 "Transaction lock contention" (`tests/bdd/suites/19-concurrency.yml`, `con-011-transaction-lock-contention`). It runs `store.create` with `{"counter": 0}`, then opens a write transaction W with `store.transact op: beginWrite` and holds it.
  - When a probe runs `store.transact op: beginWrite timeoutMs: 0` while W is open
  - And `store.contend` runs on `/counter` with `readers: 32`, `writers: 16`, `incrementsPerWriter: 1` and `whileHeld: W`, after which W commits
  - Then `w.started` is true, and `probe.error.type` is `TimeoutException`, because `InMemoryStore.BeginWrite(TimeSpan.Zero)` times out while another writer is open
  - And `run.readsCompletedWhileHeld` is 32, so readers are never blocked by W
  - And after W commits, `run.writersCompleted` is 16, `run.maxOpenWriters` is 1, `run.exceptions` is 0 and `run.final` is 16. The writers queue on `BeginWriteAsync` and get a transaction one at a time. None is rejected and none sees a `StoreException`.
  - Note: implementation-plan Stage 5.5 has a checklist scenario "Write conflict is captured as data" (two writers, exactly one commit succeeds, the other carries a `StoreException` code). It contradicts this executable contract and `InMemoryStore`, which serialises writers rather than rejecting a second commit. That conflict is **unresolved upstream**. QA accepts CON-011 against the committed suite, and does not accept a `StoreDriver` that fabricates a conflict.
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-03, AC-04, Stage 5.5

**Feature:** H4 closes with its remainders and provider edges satisfied.

- **Scenario:** ES-5.13 Remainders POL-001..POL-011, DEP-016 and BND-010 run their in-scope half
  - Given POL-001 "Create new policy" and the other POL remainders through `host.*` `mode: testServer`, DEP-016 through `engine.evalMany` and H3's `cli.run`, and BND-010 serving the archive through an `httpstub` route
  - When `ledger report --stage stage-h4 --assume-closed` runs and then the gate runs
  - Then the preflight shows H3 closed as provider for `cli.run` and `bundle.*`, and each remainder passes. Each split-out half (the `server.start` and plugin steps) is a separate case with vote `out`, a first step `core.skip` and **no stage tag**, so no `PG-*` stage owes it.
  - Proof: service:repo-tree [`ledger report` and `LedgerTests` over the `actions/checkout` working tree]; Runner: gate; Checks: H3 shown as provider; split-out halves have no stage tag
  - Proof: service:designer-host [`DesignerHostFactory` on `TestServer`]; Runner: gate; Checks: POL remainders pass
  - Proof: service:local-fs [`TempDirFixture`]; Runner: gate; Checks: DEP-016 passes
  - Proof: service:loopback-http [`LoopbackHttpFixture`, in-process Kestrel on `127.0.0.1:0`]; Runner: gate; Checks: BND-010 passes
  - Refs: S-4, HC-26, split-case-ownership, Stage 5.6
- **Scenario:** ES-5.14 Cumulative identity and gate budget after H4
  - Given H1..H4 closed in the H4 closing candidate
  - When `verify-acceptance-run.ps1` runs on all four legs and the reviewer reads the record
  - Then `ledgerCases` equals the H1..H4 `owes` minus moves with every list empty, `gateDurations[]` holds four legs, and any leg over 10 minutes carries a reviewed `budgetOverrun` note with a remedy. An overrun is never a test failure.
  - Proof: service:vstest-trx [gate TRX and journal, read by `verify-acceptance-run.ps1`]; Runner: gate; Checks: `ledgerCases` equals the H1..H4 `owes` minus moves, lists empty
  - Proof: review [H4 evidence record]; Runner: review; Checks: `gateDurations[]` for four legs and any `budgetOverrun` note
  - Refs: AC-01, AC-08, HC-25, S-13

---

# Phase 6: Packed Tool Fuzz and Repository Actions H5

H5 completes the background CLI (`cli.start/output/stop` with `CliRunContext.Cancellation`). It adds `tool.install/run/uninstall`
over `./packages`, `fuzz.run` over `tests/OpaNet.Fuzz` with committed seeds and regressions, `repo.check` and `bench.run`,
the selection-scoped verification (`run-acceptance-selection.ps1`), and the `acceptance-process` CI job. It then switches on the
15 owed cases, which include WASM-013 (implementation-plan Stages 6.1..6.9).

### Setup
- **Type**: compose
- **Local**: gate part: `dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest --filter "TestCategory=stage-h5&TestCategory=gate"`. ci-only part: from the same commit, run `dotnet pack` of the packable set into `./packages` and publish the host with `dotnet publish src/OpaNet.Designer.Host -c Release -o artifacts/designer-host`. Then set `OPANET_ACCEPTANCE_PROCESS=1` and `OPANET_ACCEPTANCE_HOST_PATH`, and run `pwsh scripts/run-acceptance-selection.ps1 -Selection ci-only -Configuration Release`. Off-gate: with `opa` 1.23.0 on PATH, run `pwsh scripts/run-acceptance-selection.ps1 -Selection off-gate -Configuration Release`. Optional Linux reproduction of one CI leg, using the sequential orchestration of 1.4 (never `docker compose up`): run `restore`, `acceptance-gate`, `acceptance-verify`, `pack`, `publish-host`, `acceptance-process` in that order, each as `docker compose -f tests/e2e/h5-tool-fuzz-repo/docker-compose.yml run --rm --no-deps <service>`, chained with `&&` so the first non-zero exit stops the chain and becomes the exit code.
- **CI runner**: the gate is `build-and-test` on GitHub-hosted `ubuntu-latest` and `windows-latest`, Debug and Release. `acceptance-process` runs on GitHub-hosted `ubuntu-latest` and `windows-latest`, Release only, with job-level `OPANET_ACCEPTANCE_PROCESS: '1'`. Both jobs run natively, and neither runs docker. The off-gate selection runs on the stage owner's workstation, not on a CI runner.
- **Secrets**: none. `acceptance-process` never pushes packages, and `vars.OPANET_PUBLISH_ENABLED` gates only the existing publish steps.
- **Pre-test bootstrap**: none on the gate. Before `run-acceptance-selection.ps1 -Selection ci-only`, the `acceptance-process` job itself runs `dotnet pack` into `./packages`, `scripts/verify-packages.ps1`, an offline tool-install smoke check and `dotnet publish` of the Designer host. Off-gate: `opa` 1.23.0 must be on PATH; `fuzz-differential.ps1` checks the version and refuses any other.
- **Gate provisioning**: gate cases (`cli.start/output/stop`, `fuzz.run`, `repo.check`, `bench.run`) run in the test process over the checkout and a `TempDirFixture`. The `hostApi` fuzz target uses the in-memory `TestServer` host. The gate's `TestCategory=active&TestCategory=gate` filter excludes `ci-only` cases (`tool.*`, `host.start mode: process`, DEP-009, WASM-013, and CPT-001 after its ES-6.03 tag move), so they never run on the gate and are never skipped there. When `OPANET_ACCEPTANCE_HOST_PATH` is unset or `./packages` is absent, `HostDriver` and `ToolDriver` fail the step and never skip it. `acceptance-process` builds both prerequisites from source in the same job, with no registry, docker or pre-provisioned service.
- **Compose file**: `tests/e2e/h5-tool-fuzz-repo/docker-compose.yml` defines the one-shot services of the base stack of 1.4, run in the sequence of 1.4: `restore` (restores `OpaNet.sln` into a shared `nuget` volume and saves Pester into a `modules` volume; the only service with network), `acceptance-gate` (`network_mode: none`; runs `dotnet test OpaNet.sln -c Release --no-restore --logger trx --results-directory TestResults` with `OPANET_E2E_FS_ROOT=/fsroot` on a `tmpfs` and `OPANET_ACCEPTANCE_JOURNAL=/src/TestResults/acceptance-executed.jsonl`) and `acceptance-verify` (`network_mode: none`; run as the third step, only after `acceptance-gate` has exited 0, and runs `pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults` and `Invoke-Pester scripts/tests`). It adds three services:
  - `pack`: `network_mode: none`; runs `dotnet pack` of the packable set with `--no-restore` into a `packages` volume mounted at `/src/packages`, the default `--packages-dir`, then `pwsh scripts/verify-packages.ps1 -PackagesDirectory /src/packages`.
  - `publish-host`: `network_mode: none`; runs `dotnet publish src/OpaNet.Designer.Host -c Release --no-restore -o /designer-host` into a `designer-host` volume.
  - `acceptance-process`: `network_mode: none`; run as the last step, only after `pack` and `publish-host` have exited 0, with `OPANET_ACCEPTANCE_PROCESS=1`, `OPANET_ACCEPTANCE_HOST_PATH=/designer-host` and `OPANET_E2E_FS_ROOT=/fsroot`; runs `pwsh scripts/run-acceptance-selection.ps1 -Selection ci-only -Configuration Release`.
    - The off-gate selection is not in compose, because it needs `opa` 1.23.0.

### Scenarios

**Feature:** The packed tool is installed offline and missing prerequisites fail loudly.

- **Scenario:** ES-6.01 Missing packages fail fast and are never skipped
  - Given `AcceptanceRun.PackagesDir` (`--packages-dir`) pointing at an empty `TempDirFixture` directory
  - When `tool.install` runs
  - Then `ActionException.Failed` names the directory and the missing `OpaNet.Cli` package, no `dotnet` process is started, and the TRX outcome is `Failed`, not `NotExecuted` or `Inconclusive`
  - Proof: service:local-fs [`TempDirFixture`]; Runner: gate
  - Refs: AC-03, HC-7, HC-9, ID-3, Stage 6.2
- **Scenario:** ES-6.02 The generated offline `nuget.config` lists only the local source
  - Given a packages directory
  - When `ToolDriver` generates the workspace `nuget.config`
  - Then it clears all sources and lists exactly one, equal to that directory
  - Proof: service:local-fs [`TempDirFixture`]; Runner: gate
  - Refs: Stage 6.2
- **Scenario:** ES-6.03 CPT-001 installs and runs the packed tool offline on both OSes
  - Given case CPT-001 "Linux AMD64". It is committed today with tags `in-process, gate`, but its last two steps are `tool.install` and `tool.run [eval, 1 + 1, --format, json]` (E2E-P9-10, which the step text itself marks ci-only), and its cleanup is `tool.uninstall`.
  - And H5 records one ledger move for it: the runner tag changes from `gate` to `ci-only`, with the reason "needs ./packages". Without the move, a gate leg would fail it through ES-6.01. This is the recommended answer to open question `ci-only-gate-provisioning`.
  - And `./packages` was packed earlier in the same `acceptance-process` job
  - When `run-acceptance-selection.ps1 -Selection ci-only` runs on `ubuntu-latest` and `windows-latest`
  - Then `leg.ok` and `hygiene.ok` are true, `hygiene.findingCount` is 0, and `conf.fail` is 0 with `conf.pass` greater than 0
  - And `tool.exitCode` is 0, and `eval.json.result.0.expressions.0.value` equals 2
  - And `tool.uninstall` removes the tool path, and the case is `Passed` with `notExecuted` 0
  - And the gate TRX has no `Suite_25.CPT-001` row
  - Proof: service:repo-tree [`actions/checkout` working tree in the `acceptance-process` job, read by `repo.check`]; Runner: acceptance-process; Checks: `leg.ok`, `hygiene.ok`, `hygiene.findingCount` 0
  - Proof: in-process [embedded corpus through `conformance.run`]; Runner: acceptance-process; Checks: `conf.fail` 0 and `conf.pass` greater than 0
  - Proof: service:opanet-tool [`./packages` packed in the same `acceptance-process` job]; Runner: acceptance-process; Checks: `tool.exitCode` 0, eval result 2, tool path removed
  - Proof: service:vstest-trx [gate TRX and journal, read by `verify-acceptance-run.ps1`]; Runner: gate; Checks: no `Suite_25.CPT-001` row in the gate TRX
  - Refs: AC-07, S-7, HC-21, Stage 6.9
- **Scenario:** ES-6.04 DEP-009, a non-process ci-only case, runs only in the CI job
  - Given DEP-009 "Deploy without internet access" tagged `active`, `ci-only`, proof `service:local-fs`
  - When the gate and `acceptance-process` run on the H5 candidate
  - Then DEP-009 is `Passed` in the `acceptance-process` TRX and journal on both OSes, and has no row at all in the gate TRX or the gate journal
  - Proof: service:local-fs [`TempDirFixture` in the `acceptance-process` job]; Runner: acceptance-process; Checks: DEP-009 steps pass
  - Proof: service:vstest-trx [`acceptance-process` TRX and journal, read by `verify-acceptance-run.ps1 -Selection ci-only`]; Runner: acceptance-process; Checks: `Passed` in TRX and journal on both OSes
  - Proof: service:vstest-trx [gate TRX and journal, read by `verify-acceptance-run.ps1`]; Runner: gate; Checks: no row in the gate TRX or journal
  - Refs: AC-07, architecture 8 item 2
- **Scenario:** ES-6.05 The CI job selects the ci-only unit tests
  - Given the candidate's `acceptance-process` run
  - When the `OpaNet.Acceptance.UnitTest` step runs with `--filter "TestCategory=ci-only"`
  - Then its TRX contains `CiOnlyFilterCanaryTests`, `ToolDriverIntegrationTests` and `HostDriverProcessIntegrationTests`, all `Passed`. The process-mode host is served on `127.0.0.1` with an OS-assigned port and `GET /healthz` returns `json.status: ok`.
  - Proof: service:vstest-trx [`acceptance-process` UnitTest TRX]; Runner: acceptance-process; Checks: the three classes are present and `Passed`
  - Proof: service:designer-host-process [host published in the same `acceptance-process` job]; Runner: acceptance-process; Checks: host on `127.0.0.1` with an OS-assigned port, `/healthz` ok
  - Refs: AC-07, S-7, Stage 6.8

**Feature:** Background CLI runs are cancellable and never outlive their case.

- **Scenario:** ES-6.06 `cli.stop` cancels, output is readable mid-run, and a forgotten run is a leak
  - Given `cli.start` of a long-running command with `FakeTimeProvider`, which prints a readiness line
  - When `cli.output` waits for that line, `cli.stop` runs, and in a second case `case.end` runs without `cli.stop`
  - Then `cli.output` returns the line before the run ends. `cli.stop` captures `stopped: true` with the documented cancellation exit code. In the second case, the run is cancelled, `leaks` lists it, and the case fails.
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-03, HC-11, S-12, Stage 6.1

**Feature:** Fuzzing is seeded, reproducible and backed by committed regressions.

- **Scenario:** ES-6.07 FUZ-001 runs over the committed parser seeds
  - Given case FUZ-001 "Fuzz Rego parser" copying `testdata/fuzz/parser/seeds.txt` with `fixture.copy`
  - When `fuzz.run target: parser budget: 1000 seed: 1` runs on both OSes
  - Then it reports `iterations: 1000`, `crashes: 0` and empty `findings`. A second run with the same seed produces the same generated-input SHA-256.
  - Proof: service:repo-tree [`actions/checkout` working tree, read-only]; Runner: gate
  - Refs: AC-04, HC-8, Stage 6.3
- **Scenario:** ES-6.08 A planted crash and an unknown target are reported, never passed
  - Given a test-only `IFuzzTarget` that throws for input `boom` at iteration 3, and a `fuzz.run` with `target: nosuch`
  - When each runs
  - Then the first reports `crashes: 1` with iteration 3, input `boom` and the exception type. The second fails with `ActionException.Failed` naming `nosuch` and produces no capture.
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-03, Stage 6.3
- **Scenario:** ES-6.09 FUZ-017 replays every regression with its meta
  - Given `testdata/fuzz/*/regressions/` for the 15 registered targets, each input with a sibling `.meta.json`
  - When FUZ-017 runs `fuzz.run replay: true` per target and `repo.check testHygiene` with `requireMeta`
  - Then all 15 captures report `crashes: 0`. A scratch tree with an input lacking `.meta.json`, or with a different outcome, fails naming the file. The `FuzzDriver` registry equals the catalog `target` enum apart from `differential`.
  - Proof: service:repo-tree [`testdata/fuzz/**` in the `actions/checkout` working tree]; Runner: gate; Checks: 15 replays report `crashes: 0`
  - Proof: service:local-fs [`TempDirFixture` holding a scratch regression tree]; Runner: gate; Checks: missing `.meta.json` or a changed outcome fails, naming the file
  - Proof: in-process [reflection over the `FuzzDriver` registry and the embedded catalog]; Runner: gate; Checks: registry equals the `target` enum apart from `differential`
  - Refs: AC-04, Stage 6.4
- **Scenario:** ES-6.10 FUZ-006 fuzzes the host API in memory
  - Given `host.start mode: testServer` and `fuzz.run target: hostApi budget: 50 seed: 42`
  - When it runs
  - Then `iterations` is 50 and `findings` is empty. A 5xx response or an unhandled host exception would be a finding.
  - Proof: service:designer-host [`DesignerHostFactory` on `TestServer`]; Runner: gate
  - Refs: AC-04, Stage 6.3
- **Scenario:** ES-6.11 FUZ-019 differential run is off-gate and evidenced on the candidate commit
  - Given the H5 candidate `headSha` with FUZ-019 `active` and runner tag `off-gate`, `opa` 1.23.0 on PATH, and `./packages` packed from that commit
  - When the stage owner runs `run-acceptance-selection.ps1 -Selection off-gate`
  - Then `verify-acceptance-run.ps1 -Selection off-gate` reports `Suite_30.FUZ-019` `Passed` in both TRX and journal, total at least 1, notExecuted 0, and manifest `headSha` equal to the candidate. In Pester, an `opa` shim reporting 1.22.0 makes `fuzz-differential.ps1` exit non-zero before running any program, and one mismatching program is saved under `-OutDir` as a candidate fixture.
  - Proof: golden [`opa` 1.23.0 on the stage owner's workstation; TRX attached to the evidence record]; Runner: off-gate; Checks: FUZ-019 `Passed` in TRX and journal, manifest `headSha` equals the candidate
  - Proof: service:local-fs [Pester `TestDrive:` with an `opa` shim]; Runner: gate (Pester step); Checks: a 1.22.0 shim exits non-zero; a mismatch is saved under `-OutDir`
  - Refs: HC-22, AD-8, Stage 6.5, Stage 6.9

**Feature:** Repository checks and benchmarks report without flakiness.

- **Scenario:** ES-6.12 SDK-016 `repo.check apiBaseline` and the checkout-wide checks
  - Given case SDK-016 "Shut down embedded instance" with `types: [OpaNet.Rego.RegoEngine, OpaNet.Rego.PreparedQuery]`, and the checkout checked with `testHygiene`, `workflowGuard`, `exclusions` and `parityMap`
  - When `repo.check` runs
  - Then SDK-016 reports `findingCount: 0`, each checkout check returns 0 findings, and the snapshot mode fails with `ActionException.Failed` naming PG-40
  - Proof: service:repo-tree [`actions/checkout` working tree, read-only]; Runner: gate
  - Refs: AC-04, Stage 6.6
- **Scenario:** ES-6.13 DAT-016 `bench.run` reports numbers and never fails on time
  - Given case DAT-016 with `bench.run` of one benchmark in dry mode
  - When it runs on all four legs
  - Then the capture has a numeric `meanNs` and the step succeeds whatever the value (NG-8)
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-04, Stage 6.6

**Feature:** Non-gate selections are verified by identity, and the CI job cannot drift.

- **Scenario:** ES-6.14 The workflow guard pins `acceptance-process`
  - Given in-memory `build.yml` variants: the job runs `dotnet test ... --filter "TestCategory=active&TestCategory=ci-only&TestCategory=process"` directly; a second job also sets `OPANET_ACCEPTANCE_PROCESS`; a workflow sets `OPANET_CAPTURE_BASELINES`; the pack list differs from the Release/ubuntu leg
  - When the `WorkflowGuard` rules evaluate each, and `WorkflowGuardTests` runs over the committed workflow
  - Then each variant fails, naming the rule (the first names `run-acceptance-selection.ps1 -Selection ci-only`), and the committed workflow passes
  - Proof: in-process [`WorkflowGuard` rules over in-memory `build.yml` variants]; Runner: gate; Checks: each variant fails, naming the rule
  - Proof: service:repo-tree [`WorkflowGuardTests` over the committed `.github/workflows/build.yml`]; Runner: gate; Checks: the committed workflow passes
  - Refs: S-7, HC-21, Stage 6.8
- **Scenario:** ES-6.15 Selection verification rejects empty, stale and foreign results
  - Given Pester fixtures: a manifest listing `Suite_30.FUZ-019` with a 0-result TRX; a manifest with `selection: gate` checked as `-Selection off-gate`; a manifest with `headSha: aaa111` checked with `-HeadSha bbb222`; a matching TRX with no journal; a stale journal line before a wrapper run
  - When `verify-acceptance-run.ps1` and `run-acceptance-selection.ps1` (with a `dotnet` shim) run
  - Then the first four exit non-zero, naming `missing: [Suite_30.FUZ-019]`, the two selections, the two commits and the missing journal respectively. The wrapper deletes the stale line before `test` and calls `build`, `expected`, then `test` in that order.
  - Proof: service:local-fs [`TempDirFixture`]; Runner: gate (Pester step)
  - Refs: AC-01, AD-8, Stage 6.7
- **Scenario:** ES-6.16 WASM-013 in-scope half runs through the packed tool
  - Given the WASM-013 remainder owed by `stage-h5` with runner tag `ci-only`
  - When `acceptance-process` runs it on both OSes
  - Then it runs one corpus directory through the packed tool and passes. The split-out Wasm-build half is a separate case with vote `out`, a first step `core.skip` and **no stage tag**, so `stage-pg-32` does not owe it.
  - Proof: service:opanet-tool [`./packages` packed in the same `acceptance-process` job]; Runner: acceptance-process; Checks: the remainder passes through the packed tool
  - Proof: service:repo-tree [`LedgerTests` over the `actions/checkout` working tree]; Runner: gate; Checks: the Wasm-build half is `out` with no stage tag
  - Refs: S-4, AC-07, split-case-ownership
- **Scenario:** ES-6.17 H5 closes only when all three runners agree on the same commit
  - Given the single H5 closing candidate with every `stage-h5` case `active` and `stage-h5` closed
  - When the gate (four legs), `acceptance-process` (two OSes) and the off-gate selection all run on that `headSha`
  - Then the gate verification lists only gate-tagged cases, the ci-only verification lists DEP-009, CPT-001 and WASM-013, and the off-gate verification lists FUZ-019. All three have empty `missing`, `unexpected`, `duplicates` and `failed`. `AcceptanceGuardTests` reports 0 HC-26 violations, and the evidence record has `acceptanceProcessRun`, `offGateTrx` and `gateDurations[]`.
  - Proof: service:vstest-trx [gate TRX and journal, read by `verify-acceptance-run.ps1`]; Runner: gate; Checks: gate verification lists only gate-tagged cases, lists empty
  - Proof: service:vstest-trx [`acceptance-process` TRX and journal, read by `verify-acceptance-run.ps1 -Selection ci-only`]; Runner: acceptance-process; Checks: ci-only verification lists DEP-009, CPT-001 and WASM-013, lists empty
  - Proof: service:vstest-trx [off-gate TRX and journal from `run-acceptance-selection.ps1 -Selection off-gate` on the stage owner's workstation]; Runner: off-gate; Checks: off-gate verification lists FUZ-019, lists empty
  - Proof: service:repo-tree [`AcceptanceGuardTests` over the `actions/checkout` working tree]; Runner: gate; Checks: 0 HC-26 violations
  - Proof: review [H5 evidence record]; Runner: review; Checks: `acceptanceProcessRun`, `offGateTrx` and `gateDurations[]` present
  - Refs: AC-01, AC-07, AC-08, HC-26, Stage 6.9

---

# Phase 7: Integration Fixtures H6

H6 adds `testdata/integration/{k8s,authz,terraform,cicd,cloud}` with the policies, data and inputs that the 10 owed cases
name. They use only builtins that OpaNet registers. H6 then switches the cases on (implementation-plan Stages 7.1..7.4).
H6 adds no handler. Its cases use actions from H1..H5.

### Setup
- **Type**: compose
- **Local**: `dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.UnitTest --filter "FullyQualifiedName~IntegrationFixtureTests&TestCategory!=ci-only"` for the fixtures. The command-line filter replaces the project filter, so it repeats `TestCategory!=ci-only`. `dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest --filter "TestCategory=stage-h6&TestCategory=gate"` for the rehearsal. Optional Linux reproduction of one CI leg, using the sequential orchestration of 1.4 (never `docker compose up`): run `restore`, `acceptance-gate`, `acceptance-verify` in that order, each as `docker compose -f tests/e2e/h6-integration-fixtures/docker-compose.yml run --rm --no-deps <service>`, chained with `&&` so the first non-zero exit stops the chain and becomes the exit code.
- **CI runner**: GitHub-hosted `ubuntu-latest` and `windows-latest`, `build-and-test` job of `.github/workflows/build.yml`, Debug and Release matrix legs. The job runs the commands natively and sets `OPANET_ACCEPTANCE_JOURNAL` at step level; no CI job runs docker or the compose file.
- **Secrets**: none.
- **Pre-test bootstrap**: none.
- **Gate provisioning**: fixtures are committed files that cases copy into a `TempDirFixture` workspace with `fixture.copy`; the workspace is under the OS temp directory when `OPANET_E2E_FS_ROOT` is unset. Policies compile and evaluate in-process through `RegoEngineBuilder`. Suite 28 cases that also use `httpstub.*` get a `LoopbackHttpFixture` on `127.0.0.1:0`. Suite 28 cases that use `fixture.keys` generate keys per case. No Kubernetes cluster, identity provider, cloud account, Terraform binary or docker is involved, and nothing skips.
- **Compose file**: `tests/e2e/h6-integration-fixtures/docker-compose.yml` defines the one-shot services of the base stack of 1.4, run in the sequence of 1.4: `restore` (restores `OpaNet.sln` into a shared `nuget` volume and saves Pester into a `modules` volume; the only service with network), `acceptance-gate` (`network_mode: none`; runs `dotnet test OpaNet.sln -c Release --no-restore --logger trx --results-directory TestResults` with `OPANET_E2E_FS_ROOT=/fsroot` on a `tmpfs` and `OPANET_ACCEPTANCE_JOURNAL=/src/TestResults/acceptance-executed.jsonl`) and `acceptance-verify` (`network_mode: none`; run as the third step, only after `acceptance-gate` has exited 0, and runs `pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults` and `Invoke-Pester scripts/tests`). The stack starts no cluster, identity-provider or cloud-emulator container.

### Scenarios

**Feature:** Integration fixtures model real admission and authorization policies with OpaNet builtins only.

- **Scenario:** ES-7.01 K8S-001 allows a compliant Pod and K8S-002 denies a non-compliant one
  - Given cases K8S-001 "Allow compliant Pod creation" and K8S-002, copying AdmissionReview inputs and policies from `testdata/integration/k8s/`
  - When the gate runs them
  - Then K8S-001's response has `allowed: true`, K8S-002's has `allowed: false` with the case's denial message, and both workspaces are removed
  - Proof: service:repo-tree [`testdata/integration/k8s` in the `actions/checkout` working tree, read by `fixture.copy`]; Runner: gate; Checks: committed inputs and policies copied without error
  - Proof: service:local-fs [`TempDirFixture` workspace per case]; Runner: gate; Checks: `allowed` true and false as expected, both workspaces removed
  - Refs: AC-04, Stage 7.4
- **Scenario:** ES-7.02 AUTH-001 role-based access control allows and denies as the case expects
  - Given case AUTH-001 "Role-based access control (RBAC)" with the policy, role data and one allow and one deny input from `testdata/integration/authz/`
  - When `engine.build` and `engine.eval` run
  - Then the results are `true` and `false` respectively. AUTH-002, AUTH-004, AUTH-005, AUTH-007 and AUTH-011 pass the same way.
  - Proof: service:repo-tree [`testdata/integration/authz` in the `actions/checkout` working tree, read by `fixture.copy`]; Runner: gate; Checks: committed policy, roles and inputs copied without error
  - Proof: service:local-fs [`TempDirFixture` workspace per case]; Runner: gate; Checks: allow and deny results as expected for the six AUTH cases
  - Refs: AC-04, Stage 7.2
- **Scenario:** ES-7.03 A fixture that needs an unregistered builtin is rejected
  - Given the committed `testdata/integration/**` and a scratch copy with a policy calling a builtin OpaNet does not register
  - When `IntegrationFixtureTests` compiles every `.rego`
  - Then the committed tree compiles with 0 errors and 0 missing builtins, and the scratch copy fails, naming the file and the builtin
  - Proof: service:repo-tree [`IntegrationFixtureTests` over the `actions/checkout` working tree]; Runner: gate; Checks: the committed tree compiles with 0 errors and 0 missing builtins
  - Proof: service:local-fs [`TempDirFixture` holding the scratch copy]; Runner: gate; Checks: the scratch copy fails, naming the file and the builtin
  - Refs: HC-14, Stage 7.1
- **Scenario:** ES-7.04 Every fixture path a case names exists, and a missing one is named
  - Given suites 26, 27 and 28 and an in-memory variant whose `fixture.copy` `from` is `testdata/integration/k8s/nosuch.json`
  - When `IntegrationFixtureTests` and `AcceptanceGuardTests` collect the `stage-h6` `fixture.copy` sources
  - Then every committed source is under `testdata/integration/` and exists, and the variant fails, naming the case id, step index and path
  - Proof: service:repo-tree [`IntegrationFixtureTests` and `AcceptanceGuardTests` over the `actions/checkout` working tree]; Runner: gate; Checks: every committed source exists under `testdata/integration/`
  - Proof: in-process [`GuardRules` over the in-memory variant]; Runner: gate; Checks: the variant fails, naming case id, step index and path
  - Refs: AC-06, Stage 7.1
- **Scenario:** ES-7.05 Copied content keeps its attribution and raw bytes
  - Given fixture directories containing content copied from Apache-2.0 sources
  - When `IntegrationFixtureTests` checks attribution and runs `git check-attr text` on a file under `testdata/integration/`
  - Then each such directory has a `NOTICE` or `LICENSE` file, and the `text` attribute is `unset` (`testdata/** -text`)
  - Proof: service:repo-tree [`actions/checkout` working tree, read-only]; Runner: gate
  - Refs: HC-13, HC-14, Stage 7.3
- **Scenario:** ES-7.06 Cumulative identity and provider closure after H6
  - Given H0..H6 closed in the H6 closing candidate, where suite 28 cases also use `cli.run`, `conformance.run`, `fixture.keys` and `httpstub.*`
  - When `AcceptanceGuardTests` and `verify-acceptance-run.ps1` run on all four legs
  - Then 0 HC-26 violations are reported, `ledgerCases` equals the gate-tagged part of the H1..H6 `owes` minus moves, and every list is empty
  - Proof: service:vstest-trx [gate TRX and journal, read by `verify-acceptance-run.ps1`]; Runner: gate; Checks: `ledgerCases` equals the gate-tagged H1..H6 `owes` minus moves, lists empty
  - Proof: service:repo-tree [`AcceptanceGuardTests` over the `actions/checkout` working tree]; Runner: gate; Checks: 0 HC-26 violations
  - Refs: AC-01, AC-04, HC-26, Stage 7.4

---

# Phase 8: Story Close Out

Close-out adds no handler. It proves on `main` that the story's outcome holds as a whole. It also proves that the
rules left behind for product stages and rollback work (implementation-plan Stage 8.1, tech-spec 9).

### Setup
- **Type**: compose
- **Local**: `dotnet run --project tests/bdd/bindings/dotnet/OpaNet.Acceptance.Cli -- ledger report` on an up-to-date `main`. Then run `dotnet test OpaNet.sln -c Release --logger trx --results-directory TestResults` with `OPANET_ACCEPTANCE_JOURNAL=TestResults/acceptance-executed.jsonl`, followed by `pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults`. Optional Linux reproduction of one CI leg, using the sequential orchestration of 1.4 (never `docker compose up`): run `restore`, `acceptance-gate`, `acceptance-verify`, `pack`, `publish-host`, `acceptance-process` in that order, each as `docker compose -f tests/e2e/close-out/docker-compose.yml run --rm --no-deps <service>`, chained with `&&` so the first non-zero exit stops the chain and becomes the exit code.
- **CI runner**: the post-merge push run on `main`: `build-and-test` on GitHub-hosted `ubuntu-latest` and `windows-latest`, Debug and Release, plus `acceptance-process` on both OSes, Release. Both run natively, without docker.
- **Secrets**: none.
- **Pre-test bootstrap**: none on the gate. `acceptance-process` packs and publishes in its own job, as in Phase 6.
- **Gate provisioning**: same as Phases 1 to 7. With the provider variables unset, every gate case self-provisions in-process (`TempDirFixture`, `LoopbackHttpFixture`, `TestServer`, `InMemoryStore`, the embedded corpus and goldens). `ci-only` cases are filtered out of the gate and run in `acceptance-process` from builds made in that job. The rollback and HC-23 checks run over in-memory `stages.yaml` and suite variants. Nothing needs docker or skips.
- **Compose file**: `tests/e2e/close-out/docker-compose.yml` defines the one-shot services of the base stack of 1.4, run in the sequence of 1.4: `restore` (restores `OpaNet.sln` into a shared `nuget` volume and saves Pester into a `modules` volume; the only service with network), `acceptance-gate` (`network_mode: none`; runs `dotnet test OpaNet.sln -c Release --no-restore --logger trx --results-directory TestResults` with `OPANET_E2E_FS_ROOT=/fsroot` on a `tmpfs` and `OPANET_ACCEPTANCE_JOURNAL=/src/TestResults/acceptance-executed.jsonl`) and `acceptance-verify` (`network_mode: none`; run as the third step, only after `acceptance-gate` has exited 0, and runs `pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults` and `Invoke-Pester scripts/tests`), plus `pack`, `publish-host` and `acceptance-process`, defined exactly as in Phase 6.

### Scenarios

**Feature:** The story's owed cases are all active and pass on `main`.

- **Scenario:** ES-8.01 Every harness stage is closed and fully active
  - Given the checked-out suites and `stages.yaml` on `main`
  - When `ledger report` and `AcceptanceGuardTests` run
  - Then `stage-h0`..`stage-h6` are `closed` with `closedIn: pr-<n>`, no `stage-h1`..`stage-h6` case is `pending`, and the active owed total is 205 minus the recorded `movedCases[]`
  - Proof: service:repo-tree [`actions/checkout` working tree, read-only]; Runner: gate
  - Refs: AC-04, AC-06, S-3, S-4, Stage 8.1
- **Scenario:** ES-8.02 The `main` gate executes exactly the owed gate set
  - Given the post-merge `main` commit
  - When `build-and-test` runs on all four legs
  - Then `verify-acceptance-run.ps1` reports `ledgerCases` equal to the gate-tagged harness cases, with empty `missing`, `unexpected`, `duplicates` and `failed` and notExecuted 0. The acceptance TRX has 0 skipped.
  - Proof: service:vstest-trx [the run's own TRX and `OPANET_ACCEPTANCE_JOURNAL` journal, read by `verify-acceptance-run.ps1`]; Runner: gate
  - Refs: AC-01, S-1, S-2, HC-7
- **Scenario:** ES-8.03 ci-only harness cases pass on `main`
  - Given the post-merge `main` commit
  - When `acceptance-process` runs on both OSes
  - Then every active `ci-only` case is `Passed` with notExecuted 0 and the ci-only verification lists exactly them
  - Proof: service:vstest-trx [`acceptance-process` TRX and journal, read by `verify-acceptance-run.ps1 -Selection ci-only`]; Runner: acceptance-process; Checks: every active `ci-only` case `Passed`, list equals the selection
  - Proof: service:opanet-tool [`./packages` packed in the same `acceptance-process` job]; Runner: acceptance-process; Checks: tool-backed cases ran against packages from the `main` commit
  - Refs: AC-07, S-7
- **Scenario:** ES-8.04 Out-of-scope handlers remain stubs and unused
  - Given the loaded `OpaNet.Acceptance` assembly and the committed suites
  - When the `server.start`, `server.request`, `server.signal`, `server.logs`, `container.start`, `container.exec` and `load.run` handlers are invoked with a fake request
  - Then each throws `NotImplementedException`, none is in `OpaNetActions.Implemented`, no `active` case uses any of them, and `OpaNetActions.Implemented` lists 49 actions
  - Proof: in-process [reflection over the loaded `OpaNet.Acceptance` assembly]; Runner: gate; Checks: each throws `NotImplementedException`; 49 implemented
  - Proof: service:repo-tree [`AcceptanceGuardTests` over the `actions/checkout` working tree]; Runner: gate; Checks: no `active` case uses any of the seven
  - Refs: AC-06, S-5, HC-26

**Feature:** What remains pending is owned, and the rules for later stages hold.

- **Scenario:** ES-8.05 Pending cases exist only in product, Defer or Out stages
  - Given `ledger report` on `main`
  - When pending counts are listed per stage
  - Then every pending case carries a `stage-pg-*` tag or a Defer or Out vote, the counts appear in the `tests/bdd/README.md` status section and the `Document status` row of `docs/test-scenarios/implementation.md`, and the ledger total is still 708
  - Proof: service:repo-tree [`ledger report` and `LedgerTests` over the `actions/checkout` working tree]; Runner: gate; Checks: every pending case is `stage-pg-*`, Defer or Out; total 708
  - Proof: review [close-out PR]; Runner: review; Checks: counts appear in `tests/bdd/README.md` and the `Document status` row
  - Refs: AC-04, S-4, S-10
- **Scenario:** ES-8.06 A product stage cannot close while owing a pending case
  - Given an in-memory `stages.yaml` closing `stage-pg-21` while BND-006 is still `pending`, and a second variant that activates BND-006 while `stage-pg-21` is `open`
  - When `AcceptanceGuardTests` evaluates each
  - Then both fail, naming BND-006 and the rule. This is the HD-10 switch-on rule that `ProcessTextGuardTests` keeps in the PR template and `CLAUDE.md`.
  - Proof: in-process [test assembly alone, `ServiceSeams`]; Runner: gate
  - Refs: AC-05, AC-06, HD-10, HC-24
- **Scenario:** ES-8.07 Product-defect moves stay within the 10% cap
  - Given the `movedCases[]` of all seven evidence records
  - When the close-out PR sums them
  - Then at most 20 of the 205 owed cases moved to a `PG-*` stage, each with its reason and the tag and both `owes` updated together. A 21st move stops the story and returns it to the operator instead of merging.
  - Proof: review [PR description and evidence record]; Runner: review
  - Refs: HC-23, AC-08, Stage 8.1
- **Scenario:** ES-8.08 Reopening a stage reopens its whole dependent closure
  - Given in-memory `stages.yaml` and suite documents with H0 to H6 closed and their owed cases `active`. In them, H5 `needs` H3, and H4 owes DEP-016 and BND-010, which use H3's `cli.run` and `bundle.*`. H6 owes suite 27 and 28 cases that use H3's `cli.run` (for example K8S-001) and `fixture.keys`, and H4's `httpstub.*` (ES-7.06).
  - When the tech-spec 9 fixpoint is applied to "reopen H3":
    - `needs` edges add H5;
    - provider edges add H4 (through DEP-016 and BND-010) and H6 (through `cli.run` and `fixture.keys`);
    - a second pass adds nothing, because the provider of H6's `httpstub.*` is H4, which is already in the set, and no closed `PG-*` stage needs or uses H3 to H6.
  - And `GuardRules` evaluates four recovery variants:
    - (a) only H3 reopened;
    - (b) H3, H4 and H5 reopened, with their cases returned to `pending`;
    - (c) the closure {H3, H4, H5, H6} set to `status: open`, but with `closedIn` still set or some of its cases still `active`;
    - (d) the closure {H3, H4, H5, H6} set to `status: open` and `closedIn: null`, with every `active` case of those four stages returned to `pending`.
  - Then (a) fails with HC-24 for H5 and HC-26 for the active H4 and H6 cases
  - And (b) fails with HC-26, naming the active H6 cases that use `cli.run` or `fixture.keys`, such as K8S-001
  - And (c) fails with the `closedIn` rule or "active case owned by an open stage"
  - And only (d) passes, with H0, H1 and H2 still closed and their cases still active
  - And the recovery PR description lists the four reopened stages, the edge that pulled each one in, and every case returned to `pending`. The edges are: H5 by `needs` H3; H4 by provider, through DEP-016 and BND-010; H6 by provider, through `cli.run` and `fixture.keys`.
  - Proof: in-process [`GuardRules` over in-memory documents]; Runner: gate; Checks: variants (a) to (d)
  - Proof: review [recovery PR description]; Runner: review; Checks: reopened stages, edges and returned cases listed
  - Refs: HC-24, HC-26, tech-spec 9
- **Scenario:** ES-8.09 Gate time stays within the soft budget or is explained
  - Given `gateDurations[]` from the seven evidence records and the `main` run
  - When the close-out PR summarises them per leg
  - Then each leg's acceptance duration is listed. Any leg over 10 minutes has an approved `budgetOverrun` note with a remedy. No test asserts a duration.
  - Proof: review [PR description and evidence record]; Runner: review
  - Refs: S-13, HC-25, R-7
- **Scenario:** ES-8.10 Every evidence record is complete
  - Given the seven stage PRs (H0..H6) and the two move PRs
  - When the reviewer checks them
  - Then each record has commit SHA and nbgv version, gate run URLs, `casesActivated[]` with results, `pendingByStage{}`, `movedCases[]`, `mergeCommit` and `mainGateRun`, plus `goldenRegenLog` (H2), `baselineCapture[].reproducedBy` (H2, H4) and `offGateTrx` and `acceptanceProcessRun` (H5)
  - Proof: review [PR description and evidence record]; Runner: review
  - Refs: AC-08, S-11
