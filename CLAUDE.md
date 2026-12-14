# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

This is a .NET class library solution (OpaNet, a Rego/OPA engine port) that targets .NET 10.0 only (`net10.0`). Do not add .NET Framework (`net462`) targets or code paths. The project uses centralized package management and Nerdbank.GitVersioning for versioning.

## Build Commands

### Restore dependencies
```bash
dotnet restore OpaNet.sln
```

### Build
```bash
# Build in Debug mode (default)
dotnet build OpaNet.sln

# Build in Release mode
dotnet build OpaNet.sln --configuration Release
```

### Clean
```bash
dotnet clean OpaNet.sln
```

### Test
```bash
# Run all tests
dotnet test OpaNet.sln --configuration Debug --verbosity normal

# Run tests without rebuilding
dotnet test OpaNet.sln --no-build --verbosity normal

# OpaNet.E2E.Tests is opt-in (tests/OpaNet.E2E.Tests/E2EOptIn.targets): `dotnet test OpaNet.sln` builds it but skips
# it with "OpaNet.E2E.Tests skipped: pass -p:OpaNetRunE2E=true to run it". Run it on its own, opted in:
dotnet test tests/OpaNet.E2E.Tests/OpaNet.E2E.Tests.csproj -p:OpaNetRunE2E=true
```
Pass `-p:OpaNetRunE2E=true` on the command line only, never as an environment variable.
The E2E assembly's module initializer (`AmbientTelemetryIsolation`) runs `AmbientRunnerFileCommands.IsolateProcess()`
(`tests/OpaNet.TestFixtures`), which points `GITHUB_ENV`, `GITHUB_OUTPUT`, `GITHUB_PATH`, `GITHUB_STATE` and
`GITHUB_STEP_SUMMARY` at empty per-process files under the OS temp dir, so no child process the suite starts (such as a
nested build's Nerdbank.GitVersioning) writes the runner's file commands.

### Pack NuGet packages
```bash
# Pack a specific project (example for OpaNet)
dotnet pack src/OpaNet/OpaNet.csproj --configuration Release --output ./packages

# Check every packed .nupkg carries its binaries (lib/net10.0/<PackageId>.dll; tool: tools/net10.0/any + DotnetToolSettings.xml)
pwsh scripts/verify-packages.ps1 -PackagesDirectory ./packages
```

CI (`build.yml`, Release / ubuntu leg) packs every packable project listed under Project Structure, verifies them with
`scripts/verify-packages.ps1 -ExpectedPackageId ...`, and installs the `opanet` tool offline from `./packages`.
`WorkflowGuardTests` keeps the pack step's project list, the verify step's expected ids, and the
`vars.OPANET_PUBLISH_ENABLED` gate on every `dotnet nuget push` in sync; update them together when adding a packable project.

### Web designer (`web/designer`)
```bash
cd web/designer
npm ci
npm run dev           # Vite dev server
npm test              # Vitest unit tests (gate)
npm run typecheck     # tsc --noEmit
npm run build         # typecheck + vite build
npm run test:e2e      # Playwright (CI-only, non-gating); needs artifacts/designer-host from the publish below

# Publish the host with the compiled designer in wwwroot
dotnet publish src/OpaNet.Designer.Host -c Release -p:BuildDesigner=true -o artifacts/designer-host
```

### Benchmarks
```bash
dotnet run -c Release --project tests/OpaNet.Benchmarks -- --filter "*"
```
Informational only (no threshold). `tests/OpaNet.Runtime.Tests/BenchmarkSmokeTests.cs` invokes each `[Benchmark]` once on the gate; add a smoke test of the same name for every new benchmark.

### Regenerating OPA goldens (off-gate)
Goldens under `testdata/opa-1.23.0/goldens/` come from the real `opa` 1.23.0 binary; never edit them by hand.
```bash
pwsh scripts/regen-goldens.ps1                                   # parse, fmt, eval, cli
pwsh scripts/regen-goldens.ps1 -Opa ~/bin/opa-1.23.0 -Kind eval,cli
```
The script refuses to run unless `opa version` is exactly 1.23.0. Review the diff like code; `StaleGoldenTests` fails when an input changed without regeneration. A conformance case that cannot pass yet goes into `testdata/opa-1.23.0/exclusions.json` with a `reason` (citing a `4.6-FU-<n>` follow-up) and an `owner`.

### Acceptance ledger (`tests/bdd`)
```bash
suiterun=tests/bdd/bindings/dotnet/OpaNet.Acceptance.Cli/bin/Debug/net10.0/suiterun   # after dotnet build
$suiterun ledger check                                                  # tags, stages, active => closed, owes
$suiterun ledger report --stage stage-h1 --assume-closed                # HC-26 preflight of a closing candidate
$suiterun ledger apply --activate stage-h1 --closed-in pr-123 --dry-run # preview the switch-on, writes nothing
$suiterun ledger apply --activate stage-h1 --closed-in pr-123           # pending -> active for the stage, close it
$suiterun ledger apply --reopen stage-h1                                # inverse (tech-spec 9): active -> pending, stage open; refused while a closed stage depends on it
```
`ledger apply --activate <stage-id> --closed-in pr-<number>` is the only way a closing candidate flips its cases from `pending` to `active` (harness and `stage-pg-NN` stages alike); it refuses, writing nothing, when the preflight or `ledger check` of the result fails. See `tests/bdd/README.md`.

### Acceptance tests (`tests/bdd/bindings/dotnet`)
```bash
ms=tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest/OpaNet.Acceptance.MsTest.csproj
ut=tests/bdd/bindings/dotnet/OpaNet.Acceptance.UnitTest/OpaNet.Acceptance.UnitTest.csproj
dotnet test $ms                                                          # gate default: TestCategory=active&TestCategory=gate
dotnet test $ut                                                          # gate default: TestCategory!=ci-only (guard, ledger, harness tests)
dotnet test $ms --filter "TestCategory=stage-h1&TestCategory=gate"       # rehearse a stage's cases while still pending
dotnet test $ms --filter "TestCategory=active&TestCategory=ci-only"      # acceptance-process job (needs ./packages)
OPANET_ACCEPTANCE_PROCESS=1 dotnet test $ut --filter "TestCategory=ci-only"
dotnet test $ms --filter "TestCategory=active&TestCategory=off-gate"     # manual off-gate evidence run
pwsh scripts/run-acceptance-selection.ps1 -Selection ci-only             # the only supported ci-only verification (manifest, journal, identity)
pwsh scripts/run-acceptance-selection.ps1 -Selection off-gate            # the only supported off-gate verification (-Configuration Debug|Release, default Release, D-40)
```
A `--filter` with a positive `TestCategory` predicate replaces the project's default filter; any other filter is ANDed with it (`tests/bdd/README.md`). The raw `ci-only`/`off-gate` `dotnet test` runs above are not verified: their manifest comes only from `suiterun expected --selection <selection> --assembly <OpaNet.Acceptance.MsTest.dll> --out <file>`, which `run-acceptance-selection.ps1` runs for you.

### Stage switch-on rule (HD-10)
A PR completing `PG-NN` is a single closing candidate that flips every `stage-pg-NN` case to `active` with `suiterun ledger apply --activate stage-pg-NN --closed-in pr-<number>`, implements any stub those cases reach, closes `stage-pg-NN` in `tests/bdd/stages.yaml` in the same PR (the same command writes it), and merges only with the gate (and `acceptance-process` when a `ci-only` case is activated) green on the PR's head commit, as recorded in the PR body by `scripts/finalize-closing-pr.ps1 -Phase PreMerge` (D-13), with `closedIn` checked against the PR number (D-14). The same rule applies to the harness switch-on stages (`stage-hN`). Never edit a `pending`/`active` tag by hand, and never activate a stage's cases in one PR and close it in another. Before the PR exists, the closing candidate's evidence record goes to `.forge/pr-description.md` with the CI fields left as the `gate-evidence` placeholder block; the PR creator and merger fills them in with `finalize-closing-pr.ps1 -Phase PreMerge` before merge and `-Phase PostMerge` after it. The PR template carries the matching checklist; `AcceptanceGuardTests` (`ProcessTextGuardTests`) fails if this rule disappears from either file.

## Project Structure

- **Solution**: `OpaNet.sln` - Main solution file
- **Source**: `src/` - Contains all project source code (packable unless noted)
  - `src/OpaNet.Syntax/` - Lexer, lossless parser, AST, formatter
  - `src/OpaNet.Compiler/` - Compiler stages, type checker, rule index, capabilities
  - `src/OpaNet.Runtime/` - Values, evaluator, core builtins, tracing
  - `src/OpaNet.Builtins.Crypto/`, `.Net/`, `.GraphQL/`, `.JsonSchema/` - Builtin plug-in packages
  - `src/OpaNet.Bundles/` - Bundle reader and writer
  - `src/OpaNet/` - Public facade (`RegoEngineBuilder`, `RegoEngine`, `PreparedQuery`)
  - `src/OpaNet.LanguageServer/` - LSP server and block model
  - `src/OpaNet.Cli/` - `opanet` .NET tool (package `OpaNet.Cli`)
  - `src/OpaNet.Designer.Host/` - Designer web host (not packable)
- **Web**: `web/designer/` - Designer SPA, compiled into the host's `wwwroot`
- **Tests**: `tests/` - MSTest projects, `OpaNet.Conformance` (vendored OPA 1.23.0 corpus tests), `OpaNet.Conformance.Core` (non-test library holding the conformance runner, targets and embedded corpus; namespace `OpaNet.Conformance`, reached by the acceptance harness only through `OpaNet.Acceptance.ProductBridge`), `OpaNet.TestFixtures.Designer` (non-test, non-packable library holding `DesignerHostFactory`, the designer host on TestServer; product-side, so never referenced from `OpaNet.TestFixtures` or a harness project), `OpaNet.Benchmarks` (BenchmarkDotNet console)
- **Test data**: `testdata/opa-1.23.0/` - Vendored corpus, capabilities, goldens, `exclusions.json`
- **Acceptance suites**: `tests/bdd/` - YAML suites for the Suite Authoring extension (`schema/actions.catalog.yaml`, `suites/*.yml`), the stage ledger `stages.yaml`, and the C# action binding (`bindings/dotnet/OpaNet.Acceptance`, `OpaNet.Acceptance.Cli` = `suiterun` with the `ledger` and `expected` verbs); a handler throws `NotImplementedException` until its stage implements it and adds it to `OpaNetActions.Implemented` (`tests/bdd/README.md`). `OpaNet.Acceptance.MsTest` generates MSTest tests from the suites (gate filter `TestCategory=active&TestCategory=gate`; a build target rewrites two MSTest 4-only generated constructs for MSTest 3.6.4) and `OpaNet.Acceptance.UnitTest` holds harness unit tests, including `AcceptanceGuardTests` (`ci-only` classes are filtered off the gate)
- **Scripts**: `scripts/` - `regen-goldens.ps1`, `vendor-opa.ps1`, `verify-packages.ps1`, `verify-acceptance-run.ps1` (`-Selection gate|ci-only|off-gate`, default `gate`; `-HeadSha`, default the D-12 PR head), `run-acceptance-selection.ps1` (`-Selection ci-only|off-gate [-Configuration Debug|Release]`, `-Configuration` default `Release` (D-40), passed to every `dotnet` call: the only supported `ci-only` and off-gate verification command; it recreates `TestResults/<selection>`, builds `OpaNet.Acceptance.MsTest`, writes the manifest with `suiterun expected`, runs the selection's `dotnet test` with a fresh journal and runs `verify-acceptance-run.ps1 -Selection <selection>`; `tests/bdd/README.md`), `finalize-closing-pr.ps1` (D-13/D-14 closing-PR evidence and `closedIn` check, run by the PR creator and merger; it also requires the four green `e2e` legs of the PR's `build.yml` run and their `OpaNet.E2E.Tests` TRX, recorded as `e2eRuns[]`; `tests/bdd/README.md`), `replay-baseline-capture.ps1` (off-gate replay of a preservation-baseline capture at its recorded commit, architecture 9.5), `verify-gate-legs.ps1` (read-only, HEAD-bound post-run check of a completed `build.yml` run: all eight `build-and-test`/`e2e` legs `success` and each `e2e-results-*` TRX green with the required scenarios `Passed`; exit 0 verified, 1 violation, 2 pending, 3 gh unavailable; never waits on a run; `-RecordDirectory <dir>` writes the verified run's record, with `-PullRequest <n>` for a `pull_request` run or with `-Event push` for a push to `main`, and `-FromRecord <dir>` replays one offline with no `gh`; Stage 8.1 commits the verified record of the `push` run on Stage 8.2's merge commit (`eeceee9`, run 49263806213) under `tests/e2e/corpus-and-golden-actions-h2/evidence/h2-gate-recovery`, with the sibling `h2-gate-recovery-acceptance-process.json`; it is replayed offline with `-FromRecord`, and no gating scenario reads it; Pester tests in `scripts/tests/verify-gate-legs.Tests.ps1`), `fuzz-differential.ps1` (`-ProgramsDir <dir> -Opanet <path> [-Opa opa] -OutDir <dir>`, FUZ-019: refuses with exit 2 unless `opa version` is exactly 1.23.0, the `regen-goldens.ps1` guard; runs `opa eval --format json` and `opanet eval --format json` on every `*.rego` under `-ProgramsDir`, compares exit codes and JSON-normalised stdout, counts `opanet_missing_builtins` exits separately, saves each mismatch as a candidate fixture folder under `-OutDir`, prints the JSON summary `iterations`/`crashes`/`findings`/`missingBuiltins` and exits 1 on any finding; run by the `fuzz.run target: differential` handler (`FuzzDriver`); `tests/bdd/README.md`) (Pester tests in `scripts/tests/`)
- **Docs**: `docs/design.md`, `docs/implementation.md`, story documents under `docs/stories/`
- **Configuration Files**:
  - `Directory.Build.props` - Centralized build properties for all projects
  - `Directory.Build.targets` - Build targets (currently handles Linux test project framework targeting)
  - `Directory.Packages.props` - Central Package Management (CPM) for all NuGet package versions
  - `NuGet.config` - NuGet sources (nuget.org and GitHub packages)
  - `version.json` - Nerdbank.GitVersioning configuration
  - `global.json` - SDK version pinning (.NET 10.0)

## Key Architecture Details

### Target Framework
- All engine library and test projects target `net10.0` only
- `Directory.Build.props` still defaults `TargetFrameworks` to `net462;net10.0`, so every project must override it explicitly with `<TargetFrameworks>net10.0</TargetFrameworks>` in its .csproj (C-20); a new project that omits the override will wrongly multi-target
- Test projects on Linux automatically target only `net10.0` (see Directory.Build.targets)
- Set `<IsTestProject>true</IsTestProject>` in test project .csproj files

### Package Management
- Uses Central Package Management (CPM) via `Directory.Packages.props`
- Package versions are centralized - do not specify versions in individual .csproj files
- To add a package: add version to `Directory.Packages.props`, then reference without version in .csproj

### Versioning
- Uses Nerdbank.GitVersioning (nbgv) for automatic semantic versioning
- Version is driven by `version.json` in the repository root
- Packable projects automatically include the Nerdbank.GitVersioning package
- Set `<IsPackable>true</IsPackable>` in .csproj for projects that should produce NuGet packages

### Code Style
- Uses `.editorconfig` for consistent formatting
- Indent: 4 spaces for C# and PowerShell, 2 spaces for other files
- C# specific:
  - Enforce `this.` qualifier for instance members (warning level)
  - Private instance fields use camelCase without underscore prefix
  - Static and const fields use PascalCase
  - Using directives inside namespace (warning level)
  - File headers required (Microsoft copyright template)

### GitHub Actions
- **build.yml**: Runs on push to main and PRs. Builds on both Ubuntu and Windows in Debug and Release configurations. Auto-detects test projects and runs tests. The Release/Ubuntu leg packs every packable project, runs `scripts/verify-packages.ps1`, installs the `opanet` tool offline, and uploads the packages as an artifact; pushing them is gated on `vars.OPANET_PUBLISH_ENABLED == 'true'`. A gating `e2e` job (same four legs, no `continue-on-error`) runs `dotnet test tests/OpaNet.E2E.Tests/OpaNet.E2E.Tests.csproj -p:OpaNetRunE2E=true` and uploads `e2e-results-<os>-<configuration>`; `WorkflowGuardTests` keeps it gating, keeps `OpaNetRunE2E` out of `build-and-test`, and requires `-p:OpaNetRunE2E=true` on every direct `dotnet test` of the E2E project in any workflow (the `e2e-*.yml` phase workflows included). Separate non-gating `playwright` and `benchmarks` jobs use `continue-on-error`.
- **acceptance-process** (`build.yml`, Stage 6.8): Release on `ubuntu-latest` and `windows-latest`, no `continue-on-error`, job-level `OPANET_ACCEPTANCE_PROCESS: '1'` (no other job sets it). It packs the same project list as the Release/ubuntu leg into `./packages`, runs `scripts/verify-packages.ps1` and the offline `opanet` install smoke check, sets up Node 22 and publishes `src/OpaNet.Designer.Host -p:BuildDesigner=true` to `artifacts/designer-host` (API plus the designer SPA, the same host the Release/ubuntu leg publishes; the step fails unless `wwwroot/index.html` and every `assets/*` it references exist), hands both to `AcceptanceRun` (`BDD_SUITE_OPTION_PACKAGES_DIR`, `OPANET_DESIGNER_HOST_DIR`), runs `pwsh scripts/run-acceptance-selection.ps1 -Selection ci-only -Configuration Release` (never a direct `dotnet test` of `OpaNet.Acceptance.MsTest`) and then `dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.UnitTest -c Release --filter "TestCategory=ci-only"`, and uploads `acceptance-process-results-<os>` (`TestResults/ci-only/` with the TRX, journal, manifest and `results.xml`, `TestResults/ci-only-unit/`, tool and host logs). It is required for a PR that activates a `ci-only` case (PR template checklist); `WorkflowGuardTests` keeps these rules.
- **release.yml**: Manual workflow for creating releases. Supports custom version input or uses nbgv-generated version. Packs and verifies the same package set, creates GitHub releases and (when `vars.OPANET_PUBLISH_ENABLED == 'true'`) publishes to GitHub Packages.


## Test Projects

Mark test projects with:
```xml
<PropertyGroup>
  <IsTestProject>true</IsTestProject>
</PropertyGroup>
```

Test dependencies (MSTest, FluentAssertions, Moq, coverlet) are automatically added to test projects via Directory.Build.props.

`TestHygieneTests` (`tests/OpaNet.Syntax.Tests`) runs `HygieneScanner` (`tests/OpaNet.TestFixtures`) over every project under
`tests/`: no `DateTime.Now`/`UtcNow`, `DateTimeOffset.Now`/`UtcNow`, `Environment.TickCount`, unseeded `new Random()`,
`Dns.*`, `Thread.Sleep`, non-loopback binds or fixed loopback ports, and no socket bind at all (`socket-bind`; the
recognized bind and Kestrel-host APIs are listed on `HygieneRules.SocketBind`) outside `LoopbackHttpFixture.cs`, the
in-process Kestrel on `127.0.0.1:0` behind `httpstub.*`. Fix a finding, or add it with a reason to
`tests/OpaNet.TestFixtures/hygiene-allowlist.json`; an entry that no longer matches anything fails the test too.

## Common Package Dependencies

The project includes centralized versions for:
- **OpenTelemetry** (1.9.0) - Distributed tracing
- **Serilog** - Logging
- **Microsoft.Extensions.*** (9.0.0) - DI, Configuration, Hosting
- **MessagePack** - Binary serialization
- **Newtonsoft.Json** / **System.Text.Json** - JSON serialization
- **MSTest** / **FluentAssertions** / **Moq** - Testing

See `Directory.Packages.props` for the complete list.
