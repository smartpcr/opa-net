@story-harness:IMPLEMENT-E2E-USING- @phase-cli-bundle-and-key-actions-h3 @stage-cli-run-context-product-seam @setup-compose @e2e
Feature: cli_bundle_and_key_actions_h3_cli_run_context_product_seam
    CLI Run Context Product Seam, Stage 4.1 of Phase "CLI, Bundle and Key Actions H3" (story
    harness:IMPLEMENT-E2E-USING-). The additive CliApp.Run(args, CliRunContext) overload is the whole program; the
    three-argument CliApp.Run(args, IConsole, IFileSystemView) delegates to it with a snapshot of the process
    environment and is otherwise unchanged (S-12, HC-19). A run reads its environment only from
    CliRunContext.Environment (empty when omitted) and its clock only from the context (HC-8, D-21 (a)). No opanet
    command reads an environment variable yet, so the observable read is BLT-038's at PG-13 (D-21 (c)). Nothing at run
    time can observe the environment a command holds, so the ES-4.02 proof is the source scan of src/OpaNet.Cli; the
    in-process ES-4.02 scenario proves only that each run fires its own context's builtin hook and that an omitted
    environment is CliRunContext.EmptyEnvironment.
    Gate provisioning: no docker and no service. CliApp.Run runs in the test process with StringConsole and
    InMemoryFileSystemView; the source scan reads the checkout read-only; the package check packs src/OpaNet.Cli into a
    TempDirFixture (under OPANET_E2E_FS_ROOT when set, else the OS temp directory) and runs scripts/verify-packages.ps1
    over it, both as child processes. Nothing skips.

    @in-process @gate @ES-4.01
    Scenario Outline: Old overload delegates with identical output
        Given an in-memory file view holding "policy.rego" and "broken.rego"
        And the command line "<command>"
        When it runs through the three-argument overload and through CliRunContext
        Then exit code, stdout and stderr are identical
        And the run exits <exit> and writes output
        And the public surface of OpaNet.Cli differs only by CliRunContext and its overload

        Examples:
            | command                                    | exit |
            | eval -d policy.rego data.p                 | 0    |
            | eval -d policy.rego --format pretty data.p | 0    |
            | eval -d broken.rego data.b                 | 1    |
            | eval --no-such-flag data.p                 | 2    |
            | check broken.rego                          | 1    |
            | fmt policy.rego                            | 0    |

    @in-process @gate @ES-4.02
    Scenario: Each run fires its context's builtin hook and an omitted environment is empty
        Given the process environment variable "OPANET_PROBE" is "process"
        And a CliRunContext whose Environment is "OPANET_PROBE" = "ctx"
        And a second CliRunContext with Environment omitted
        When CliApp.Run(args, CliRunContext) runs "eval -d policy.rego data.p" with each context
        Then each context's ConfigureBuiltins hook fires once for its own run
        And the omitted Environment is CliRunContext.EmptyEnvironment and holds no "OPANET_PROBE"
        And CliApp.ProcessEnvironment() still reads "OPANET_PROBE" = "process"
        And both runs exit 0 with identical stdout

    @service-repo-tree @gate @ES-4.02
    Scenario: Only the three-argument overload reads the process environment
        Given the src/OpaNet.Cli sources of the checkout
        When the CliRunContextTests source scan runs over them
        Then the only process-environment read is the single call in "CliApp.cs"
        And "ProcessEnvironment(" appears only in "CliApp.cs", in its declaration and the three-argument overload
        And no real-clock read exists in the sources
        And "TimeProvider.System" appears only in "CliRunContext.cs"

    @service-local-fs @gate @ES-4.01
    Scenario: Packages keep their binaries
        Given dotnet pack src/OpaNet.Cli -c Release -o a temp directory
        When verify-packages.ps1 -PackagesDirectory runs over the temp directory
        Then it passes for "OpaNet.Cli"
