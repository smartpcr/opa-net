@story-harness:PORT-OPA-TO-.NET @phase-foundations-and-harness @stage-solution-scaffolding @setup-compose @e2e
Feature: Solution Scaffolding
    Stage 1.1 of Phase "Foundations and Harness": the OpaNet solution is net10.0-only,
    the language server never depends on the evaluator, the local-fs test fixture cleans
    up after itself, and NuGet publication is gated behind an explicit repository variable.

    @D2 @in-process @gate @E2E-P1-01
    Scenario: net10-only outputs
        Given the built OpaNet engine assemblies
            | Assembly              |
            | OpaNet                |
            | OpaNet.Syntax         |
            | OpaNet.Compiler       |
            | OpaNet.Runtime        |
            | OpaNet.Bundles        |
            | OpaNet.LanguageServer |
        When each engine assembly is loaded and its TargetFrameworkAttribute is read
        Then every FrameworkName equals ".NETCoreApp,Version=v10.0"
        And no FrameworkName starts with ".NETFramework"

    @A1 @in-process @gate @E2E-P1-02
    Scenario: LSP layering boundary
        Given the built "OpaNet.LanguageServer" assembly
        When its referenced assemblies and declared dependencies are enumerated
        Then the language server declares a dependency on "OpaNet.Syntax" and "OpaNet.Compiler"
        And no reference or declared dependency named "OpaNet.Runtime" exists
        And none of these engine libraries references an OpenTelemetry or ASP.NET Core assembly
            | Assembly        |
            | OpaNet.Syntax   |
            | OpaNet.Compiler |
            | OpaNet.Runtime  |
            | OpaNet          |

    @local-fs @gate @E2E-P1-03
    Scenario: temp dir fixture lifecycle
        Given a new TempDirFixture
        When a test writes "a.rego" into it and disposes the fixture
        Then the file existed under the OS temp directory "opanet-tests" root during the test
        And the fixture directory no longer exists after dispose

    @in-process @gate @plan-stage-1.1-publication-gated
    Scenario Outline: publication gated
        Given the committed workflow "<workflow>" embedded in the test assembly
        When the workflow is split into "- name:" step blocks as plain text
        Then the workflow has at least one step whose run contains "dotnet nuget push"
        And every step whose run contains "dotnet nuget push" has an if: containing "vars.OPANET_PUBLISH_ENABLED == 'true'"

        Examples:
            | workflow                    |
            | .github/workflows/build.yml |
            | .github/workflows/release.yml |

    @in-process @gate @plan-stage-1.1-publication-gated
    Scenario: publication guard rejects an ungated push step
        Given a workflow text with a "dotnet nuget push" step that has no publication if:
        When the workflow is split into "- name:" step blocks as plain text
        Then the guard reports the step "Push" as ungated
