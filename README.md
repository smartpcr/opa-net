# opa-net

A managed .NET 10 port of the [Open Policy Agent (OPA)](https://www.openpolicyagent.org/) Rego engine (Rego v2 by
default, v1 supported), an `opanet` command line, and a web policy designer that edits the same policy as text
(Monaco) and as a drag-and-drop canvas.

Scaffolded from the [smartpcr/csharp-template](https://github.com/smartpcr/csharp-template) repository template.
Design and implementation notes: [docs/design.md](docs/design.md), [docs/implementation.md](docs/implementation.md).

## Projects

| Project | Kind | Package |
| --- | --- | --- |
| `src/OpaNet.Syntax` | Lexer, lossless parser, AST, formatter | `OpaNet.Syntax` |
| `src/OpaNet.Compiler` | Compiler stages, type checker, rule index, capabilities | `OpaNet.Compiler` |
| `src/OpaNet.Runtime` | Values, evaluator, core builtins, tracing | `OpaNet.Runtime` |
| `src/OpaNet.Builtins.Crypto`, `.Net`, `.GraphQL`, `.JsonSchema` | Builtin plug-in packages | one package each |
| `src/OpaNet.Bundles` | Bundle reader and writer | `OpaNet.Bundles` |
| `src/OpaNet` | Public facade (`RegoEngineBuilder`, `RegoEngine`, `PreparedQuery`) | `OpaNet` |
| `src/OpaNet.LanguageServer` | LSP server and the designer's block model | `OpaNet.LanguageServer` |
| `src/OpaNet.Cli` | `opanet` .NET tool: `eval`, `fmt`, `check`, `parse`, `build` | `OpaNet.Cli` (tool) |
| `src/OpaNet.Designer.Host` | Kestrel host for the designer (`/lsp`, `/api/v1/*`, static files) | not packed |
| `web/designer` | Designer SPA (React, Monaco, canvas) | bundled into the host's `wwwroot` |
| `tests/*` | MSTest suites, `OpaNet.Conformance` (OPA 1.23.0 corpus), `OpaNet.Benchmarks` (BenchmarkDotNet) | not packed |

## Build and test

```bash
dotnet restore OpaNet.sln
dotnet build OpaNet.sln
dotnet test OpaNet.sln
```

## Web designer

```bash
cd web/designer
npm ci
npm run dev          # Vite dev server
npm test             # Vitest unit tests
npm run typecheck    # TypeScript check
npm run build        # production bundle
npm run test:e2e     # Playwright suite (CI-only; needs the published host, see below)
```

Publish the host with the compiled designer in its `wwwroot`:

```bash
dotnet publish src/OpaNet.Designer.Host -c Release -p:BuildDesigner=true -o artifacts/designer-host
```

## Pack

```bash
dotnet pack src/OpaNet/OpaNet.csproj --configuration Release --output ./packages           # a library package
dotnet pack src/OpaNet.Cli/OpaNet.Cli.csproj --configuration Release --output ./packages   # the opanet tool package
pwsh scripts/verify-packages.ps1 -PackagesDirectory ./packages                             # check each package has its binaries

# Offline install: a config that clears every other source so nuget.org is never consulted.
cat > ./packages/nuget.offline.config <<'EOF'
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="." />
  </packageSources>
</configuration>
EOF
dotnet tool install OpaNet.Cli --tool-path ./tools --configfile ./packages/nuget.offline.config --prerelease
./tools/opanet eval "1 + 1" --format json
```

The tool package bundles its dependencies, so only `OpaNet.Cli.*.nupkg` is required for the install. CI packs every
packable project with the loop in `.github/workflows/build.yml` (step "Pack NuGet packages"); publishing stays gated on
`vars.OPANET_PUBLISH_ENABLED`.

## Benchmarks

```bash
dotnet run -c Release --project tests/OpaNet.Benchmarks -- --filter "*"
```

Informational only; no performance target is set.

## Regenerating OPA goldens

Goldens under `testdata/opa-1.23.0/goldens/` are generated off-gate with the real `opa` 1.23.0 binary and never edited
by hand:

```bash
pwsh scripts/regen-goldens.ps1                                  # all kinds: parse, fmt, eval, cli
pwsh scripts/regen-goldens.ps1 -Opa ~/bin/opa-1.23.0 -Kind eval,cli
```

Review the resulting diff like code; `StaleGoldenTests` fails when a golden's input changed without regeneration.

See [CLAUDE.md](CLAUDE.md) for repository layout, build conventions, versioning and CI details.
