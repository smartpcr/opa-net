@story-harness:IMPLEMENT-E2E-USING- @phase-packed-tool-fuzz-and-repository-actions-h5 @stage-packed-tool-driver @setup-compose @e2e
Feature: packed_tool_fuzz_and_repository_actions_h5_packed_tool_driver
    Packed Tool Driver, Stage 6.2 of Phase "Packed Tool Fuzz and Repository Actions H5" (story
    harness:IMPLEMENT-E2E-USING-). ToolDriver (tests/bdd/bindings/dotnet/OpaNet.Acceptance/Drivers) backs tool.install,
    tool.run and tool.uninstall: tool.install writes an offline nuget.config whose only source is the packages folder
    (E2E-P9-10) and runs `dotnet tool install OpaNet.Cli --tool-path <path> --version <v> --add-source <packages>
    --configfile <generated>`; a missing packages folder or OpaNet.Cli package fails the step with ActionException.Failed
    before any process starts (ID-3, HC-9); an install is a case resource that case.end uninstalls.
    Gate provisioning: no docker, registry or service. The real handlers and ToolDriver run in-process from
    OpaNet.Acceptance.UnitTest's output folder (built in this configuration by the E2E project's build-order reference).
    Where a scenario must see every process the driver starts, the driver gets the real ToolProcessRunner behind a
    recording proxy, so every process still runs for real. "./packages packed in the same job" is a TempDirFixture into
    which this scenario packs src/OpaNet.Cli from this build's --no-build output, as the acceptance-process job packs
    ./packages from its own build; the ci-only ToolDriverIntegrationTests then runs in-process from the built
    OpaNet.Acceptance.UnitTest assembly over that folder. "On ubuntu-latest and windows-latest" is the OS matrix of the
    phase workflow that runs this feature. Nothing skips: a missing dotnet, package or build output fails.

    @gate @service-local-fs
    Scenario: Missing packages fail fast
        Given an AcceptanceRun whose PackagesDir is an empty TempDirFixture directory, with case "missing-packages" begun through "case.begin"
        When "tool.install" runs through its OpaNetActions handler
        And "tool.install" runs through a ToolDriver whose real process runner records every process it starts
        Then both fail with ActionException.Failed, not a skip, naming the PackagesDir directory and "OpaNet.Cli package is missing"
        And no dotnet process was started and the case has no workspace, nuget.config or tool folder
        And "case.end" reports no leaks

    @gate @service-local-fs
    Scenario: Offline config contains only the local source
        Given a packages directory holding the "OpaNet.Cli" package packed from this build's --no-build output
        And an AcceptanceRun whose PackagesDir is that directory, with case "offline-config" begun through "case.begin"
        When the driver generates "nuget.config" while "tool.install" runs through a ToolDriver whose real process runner records every process it starts
        Then the one recorded process is "dotnet tool install OpaNet.Cli" whose "--add-source" is that directory and whose "--configfile" is the generated file
        And the generated file's packageSources is a clear element followed by exactly one source whose value is that directory
        And "dotnet nuget list source --configfile" over the generated file lists exactly that one enabled source
        And next to a decoy parent nuget.config adding "decoy-feed", "dotnet nuget list source" lists only that directory, so the clear drops every other source
        And the "tool.install" capture has exitCode 0, installed from that source alone
        And "case.end" reports no leaks

    @gate @service-opanet-tool
    Scenario: Packed tool installs and runs offline
        Given a packages directory holding the "OpaNet.Cli" package packed from this build's --no-build output
        And an AcceptanceRun whose PackagesDir is that directory, with case "packed-tool" begun through "case.begin"
        When the ci-only ToolDriverIntegrationTests runs in-process from the built "OpaNet.Acceptance.UnitTest" assembly with BDD_SUITE_OPTION_PACKAGES_DIR at that directory
        And "tool.install" then "tool.run" with args "eval|1 + 1|--format|json" run through a ToolDriver whose real process runner records every process it starts
        Then ToolDriverIntegrationTests passed
        And the "tool.install" capture has exitCode 0 and the version of the "OpaNet.Cli.<version>.nupkg" in that directory
        And the "tool.run" capture has exitCode 0 and its json "result[0].expressions[0].value" is 2
        And "dotnet tool list --tool-path <toolPath>" lists "opanet.cli" with that version and the command "opanet"
        And no recorded process ran "opanet --version" or "opanet version"
        And "case.end" reports no leaks and the tool path no longer holds the "opanet" shim
