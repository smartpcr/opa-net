# opa-net

.NET library for [Open Policy Agent (OPA)](https://www.openpolicyagent.org/).

Scaffolded from the [smartpcr/csharp-template](https://github.com/smartpcr/csharp-template) repository template.

## Build

```bash
dotnet restore OpaNet.sln
dotnet build OpaNet.sln
dotnet test OpaNet.sln
```

## Pack

```bash
dotnet pack src/OpaNet/OpaNet.csproj --configuration Release --output ./packages
```

See [CLAUDE.md](CLAUDE.md) for repository layout, build conventions, versioning and CI details.
