# Implementation

How the design in [design.md](design.md) was built and how to work on it. The authoritative plan is the story's
[implementation plan](stories/harness-PORT-OPA-TO-.NET/implementation-plan.md); scenario ids (`E2E-P<phase>-<n>`)
refer to [e2e-scenarios.md](stories/harness-PORT-OPA-TO-.NET/e2e-scenarios.md).

## Phases

| Phase | Delivers |
| --- | --- |
| 1. Foundations and Harness | Solution layout, `net10.0`-only projects (tech-spec C-20), workflow publish guard, vendored OPA 1.23.0 corpus and goldens, conformance runner, value model and store |
| 2. Syntax | Lossless lexer/parser, AST lowering, formatter, AST JSON writer (`OpaNet.Syntax`) |
| 3. Compiler | Compiler stages, type checker, rule index, capabilities, builtin catalog (`OpaNet.Compiler`) |
| 4. Runtime and Facade | Evaluator, logical operators and tracing, builtins, builtin plug-in packages, public facade, conformance burn-down (`OpaNet.Runtime`, `OpaNet.Builtins.*`, `OpaNet`) |
| 5. Bundles and CLI | Bundle reader/writer (`OpaNet.Bundles`), `opanet` tool (`OpaNet.Cli`) |
| 6. Language Server | LSP features and the block model / block edits (`OpaNet.LanguageServer`) |
| 7. Designer Host | Kestrel host, `/lsp`, `/api/v1/*`, observability and kill switches (`OpaNet.Designer.Host`) |
| 8. Web Designer | Monaco editor, canvas, palette, run panel and trace overlay (`web/designer`) |
| 9. Release Hardening | Playwright browser suite (CI-only), packaging, benchmarks, docs and close-out |

## Packaging (Stage 9.2)

- Packable projects (architecture.md 1.2): `OpaNet.Syntax`, `OpaNet.Compiler`, `OpaNet.Runtime`,
  `OpaNet.Builtins.Crypto`, `OpaNet.Builtins.Net`, `OpaNet.Builtins.GraphQL`, `OpaNet.Builtins.JsonSchema`,
  `OpaNet.Bundles`, `OpaNet`, `OpaNet.LanguageServer`, plus the `OpaNet.Cli` .NET tool (command `opanet`).
- Each packable csproj sets `<IncludeBuildOutput>true</IncludeBuildOutput>` to override the root
  `Directory.Build.props` default for packable projects.
- `build.yml` (Release / ubuntu leg) packs all of them into `./packages`, runs `scripts/verify-packages.ps1` (one
  package per project, `lib/net10.0/<PackageId>.dll` or, for the tool, `tools/net10.0/any/OpaNet.Cli.dll` plus a
  `DotnetToolSettings.xml` command `opanet`), then installs the tool from `./packages` alone and runs
  `opanet eval "1 + 1" --format json`. Packages are artifact-only: every `dotnet nuget push` step is gated on
  `vars.OPANET_PUBLISH_ENABLED == 'true'` (`WorkflowGuardTests`).

## Benchmarks (Stage 9.2, A19)

- `tests/OpaNet.Benchmarks` (BenchmarkDotNet 0.15.8, R-12) measures compile and evaluation over the fixed policy set
  in `PolicySet.cs`. There is no performance target (NG-8); the optional `benchmarks` job in `build.yml` is
  informational (`continue-on-error`).
- Run locally: `dotnet run -c Release --project tests/OpaNet.Benchmarks -- --filter "*"`.
- The gate only compiles the project and runs `tests/OpaNet.Runtime.Tests/BenchmarkSmokeTests.cs`, which invokes each
  `[Benchmark]` method once and asserts its decision.

## Conformance and goldens

- `tests/OpaNet.Conformance` runs the vendored OPA YAML cases against the committed `opa` 1.23.0 goldens. A case
  that cannot pass yet is listed in `testdata/opa-1.23.0/exclusions.json` with a `reason` (citing a `4.6-FU-<n>`
  follow-up) and an `owner`; `ExclusionsFileTests` enforces this.
- Goldens are regenerated off-gate with `pwsh scripts/regen-goldens.ps1` against `opa` 1.23.0 (architecture.md 9.3);
  review the diff like code. Hand-editing a golden is not allowed.

## Operations

See the [designer host runbook](runbooks/designer-host.md).

## Acceptance suites

The YAML acceptance suites (`tests/bdd`) and the plan to make them run, stage by stage with every test passing
before a stage closes: [test-scenarios/implementation.md](test-scenarios/implementation.md).
