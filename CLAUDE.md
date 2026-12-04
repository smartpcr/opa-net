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
```

### Pack NuGet packages
```bash
# Pack a specific project (example for OpaNet)
dotnet pack src/OpaNet/OpaNet.csproj --configuration Release --output ./packages
```

## Project Structure

- **Solution**: `OpaNet.sln` - Main solution file
- **Source**: `src/` - Contains all project source code
  - `src/OpaNet/` - Main class library project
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
- **build.yml**: Runs on push to main and PRs. Builds on both Ubuntu and Windows in Debug and Release configurations. Auto-detects test projects and runs tests. Publishes NuGet packages from Release builds on Ubuntu.
- **release.yml**: Manual workflow for creating releases. Supports custom version input or uses nbgv-generated version. Creates GitHub releases and publishes to GitHub Packages.


## Test Projects

Mark test projects with:
```xml
<PropertyGroup>
  <IsTestProject>true</IsTestProject>
</PropertyGroup>
```

Test dependencies (MSTest, FluentAssertions, Moq, coverlet) are automatically added to test projects via Directory.Build.props.

## Common Package Dependencies

The project includes centralized versions for:
- **OpenTelemetry** (1.9.0) - Distributed tracing
- **Serilog** - Logging
- **Microsoft.Extensions.*** (9.0.0) - DI, Configuration, Hosting
- **MessagePack** - Binary serialization
- **Newtonsoft.Json** / **System.Text.Json** - JSON serialization
- **MSTest** / **FluentAssertions** / **Moq** - Testing

See `Directory.Packages.props` for the complete list.
