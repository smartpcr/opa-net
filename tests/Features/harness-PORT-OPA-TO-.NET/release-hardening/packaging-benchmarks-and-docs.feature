@story-harness:PORT-OPA-TO-.NET @phase-release-hardening @stage-packaging-benchmarks-and-docs @e2e
Feature: Packaging, benchmarks and docs (A5, A19, M5)
    Stage 9.2 of Phase "Release Hardening". The benchmark, workflow-guard and exclusions scenarios run in-process
    against the compiled tests/OpaNet.Benchmarks bodies and the resources embedded in the test assembly (build.yml,
    release.yml, exclusions.json). The @local-fs packaging scenarios really run `dotnet pack` for every project of the
    committed build.yml pack step (the configuration this test assembly was built in, --no-build) into a fresh
    TempDirFixture `packages` directory, run scripts/verify-packages.ps1 over it, and install the packed OpaNet.Cli tool
    from that directory alone (`<clear />` plus one local source, and an empty NUGET_PACKAGES cache) before executing
    `opanet eval`. The fixtures live under the OS temp dir. These scenarios run only on the gate (dotnet test); the
    release-hardening compose runner executes only the Playwright suite. No package is ever pushed. "The build.yml pack step"
    is the build-and-test job's; since #188 the acceptance-process job packs the same list too, so the workflow checks run
    per packing job.

    @E2E-P9-12 @A19 @in-process @gate
    Scenario: benchmark bodies are correct
        Given the PolicyBenchmarks class with its GlobalSetup run once
        When each [Benchmark] method is invoked once without the BenchmarkDotNet harness
        Then the invoked [Benchmark] methods are exactly:
            | method                  |
            | CompilePolicySet        |
            | AuthzAdminAllowed       |
            | AuthzSuspendedUndefined |
            | RbacGrantAllowed        |
            | InventoryPackage        |
        And benchmark "CompilePolicySet" returns a V2 engine whose "data.authz.allow" is true for the admin input
        And benchmark "AuthzAdminAllowed" returns allow == true
        And benchmark "AuthzSuspendedUndefined" returns an undefined decision with allow == false
        And benchmark "RbacGrantAllowed" returns allow == true
        And benchmark "InventoryPackage" returns the single value {"expensive":["chair","desk"],"total":466}

    @E2E-P9-09 @local-fs @ci-only
    Scenario: every packable project packs
        Given the packable projects under src are the projects marked IsPackable true
        And the pack step of the committed build.yml
        When dotnet pack runs for each project of the build.yml pack step into a fresh packages directory
        Then the build.yml pack step packs exactly the packable projects under src
        And the packages directory holds exactly one .nupkg per packable project and nothing else
        And the build.yml verify step expects exactly the packed package ids
        And the release.yml pack step packs the same projects as the build.yml pack step

    @E2E-P9-09 @local-fs @ci-only
    Scenario: packages carry binaries
        Given the packages directory packed from the build.yml pack step
        When scripts/verify-packages.ps1 runs over it with the build.yml expected package ids
        Then verify-packages exits 0 and reports every package as verified
        And every library package contains "lib/net10.0/<PackageId>.dll"
        And the "OpaNet.Cli" package contains "tools/net10.0/any/OpaNet.Cli.dll"
        And the "OpaNet.Cli" package's DotnetToolSettings.xml has one Command with Name "opanet", EntryPoint "OpaNet.Cli.dll" and Runner "dotnet"
        When scripts/verify-packages.ps1 runs over a library package "Forge.NoAssembly" that has no assembly
        Then verify-packages exits 1 naming "lib/net10.0/Forge.NoAssembly.dll" as missing
        When scripts/verify-packages.ps1 runs over a tool package whose Command attributes are reordered
        Then verify-packages exits 0 and reports every package as verified

    @E2E-P9-10 @local-fs @ci-only
    Scenario: packed tool is consumable offline
        Given the packages directory packed from the build.yml pack step
        And a nuget.config whose only package source is that packages directory
        When dotnet tool install OpaNet.Cli runs into a fresh tool path with that nuget.config and an empty package cache
        And the installed "opanet" command runs with arguments: eval "1 + 1" --format json
        Then the tool install exits 0 and installed the packed OpaNet.Cli version
        And the opanet command exits 0
        And the opanet stdout is opa eval JSON whose result[0].expressions[0].value is 2

    @E2E-P9-11 @in-process @gate
    Scenario: new packages stay unpublished
        Given the committed workflows "workflows/build.yml" and "workflows/release.yml" embedded in the test assembly
        When each workflow is split into "- name:" step blocks
        Then at least one step runs "dotnet nuget push"
        And every step that runs "dotnet nuget push" has an if: containing "vars.OPANET_PUBLISH_ENABLED == 'true'"
        And each job that packs, in each workflow, has exactly one pack step and it packs more than one project
        And each such job's pack step packs exactly these projects:
            | project                    |
            | OpaNet.Syntax              |
            | OpaNet.Compiler            |
            | OpaNet.Runtime             |
            | OpaNet.Builtins.Crypto     |
            | OpaNet.Builtins.Net        |
            | OpaNet.Builtins.GraphQL    |
            | OpaNet.Builtins.JsonSchema |
            | OpaNet.Bundles             |
            | OpaNet                     |
            | OpaNet.LanguageServer      |
            | OpaNet.Cli                 |
        And the same publish guard flags an ungated "dotnet nuget push" step in a synthetic workflow

    @A5 @in-process @gate
    Scenario: exclusions audited
        Given the final exclusions.json embedded in the conformance assembly
        And the ids of every embedded conformance case
        When the exclusions are audited by ExclusionsFile
        Then the exclusions file has at least one entry
        And the audit reports no problem
        And every exclusion has a non-blank reason and owner and names an existing case
        And every exclusion reason cites a "4.6-FU-<n>" follow-up
        And the audit flags a synthetic entry with a blank reason, a blank owner and an unknown case
