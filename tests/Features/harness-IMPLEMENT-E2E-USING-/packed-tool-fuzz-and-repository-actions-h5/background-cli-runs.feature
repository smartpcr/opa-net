@story-harness:IMPLEMENT-E2E-USING- @phase-packed-tool-fuzz-and-repository-actions-h5 @stage-background-cli-runs @setup-compose @e2e
Feature: packed_tool_fuzz_and_repository_actions_h5_background_cli_runs
    Background CLI Runs, Stage 6.1 of Phase "Packed Tool Fuzz and Repository Actions H5" (story
    harness:IMPLEMENT-E2E-USING-). cli.start runs CliApp.Run(args, CliRunContext) on a task with its own
    CancellationTokenSource, a SynchronizedConsole readable while the command runs and the case's FakeTimeProvider;
    cli.output returns the output so far, waiting on each write for a match, never on a sleep; cli.stop cancels the
    command and captures stopped, exitCode and elapsedMs. A cancelled command exits with ExitCodes.Cancelled, 130,
    and writes "error: cancelled" (architecture 2.9). Each run is registered on the case's ResourceStack as
    "cli <name>", so case.end cancels a run nobody stopped and fails listing it in leaks.
    Gate provisioning: no docker and no service. The built OpaNet.Acceptance binding and its Smartpcr.BddSuite runtime
    are loaded from OpaNet.Acceptance.UnitTest's output folder; the real case.*, fixture.* and cli.* handlers run
    in-process against the real opanet product, loaded through ProductLoadContext. A long-running command is
    "opanet eval test.block()" with a customBuiltins test builtin whose behavior is block: it waits inside evaluation
    until the run's token is cancelled. The product prints nothing until a command ends, and test --watch is a later
    stage, so the readiness scenario starts BackgroundCliDriver on a decorator of the real product host that writes
    the readiness line to the run's console and then runs that same real command. The workspace is a TempDirFixture
    under the OS temp folder, or under OPANET_E2E_FS_ROOT when set. Nothing skips.

    @gate @in-process
    Scenario: cli.stop cancels a running command
        Given an AcceptanceRun with case "cli-stop" begun through "case.begin"
        And "cli.start" of a run named "blocked" evaluating "test.block()" whose custom builtin blocks, with services timeProvider "fake"
        And the command of "blocked" has entered the blocking builtin and is still running
        And "blocked" reads a FakeTimeProvider at the default instant that "cli.output" advances by 1500 ms while the run goes on
        When "cli.stop" runs for "blocked"
        Then the capture has stopped true and the documented cancellation exit code 130
        And the standard error of "blocked" reads "error: cancelled"
        And "cli blocked" is no longer registered on the case's resources
        And "case.end" reports no leaks

    @gate @in-process
    Scenario: Output is readable while running
        Given an AcceptanceRun with case "cli-output" begun through "case.begin"
        And a background run named "ready" that prints the readiness line "opanet: ready" and then evaluates "test.block()" on the real product
        When "cli.output" waits for "^opanet: ready$" on "ready"
        Then the capture's stdout is "opanet: ready" with 1 match, an empty stderr and runs 0
        And "ready" has not ended, and its real command goes on into the blocking builtin
        And "cli.stop" for "ready" captures stopped true and exit code 130
        And "case.end" reports no leaks

    @gate @in-process
    Scenario: A forgotten run is a leak
        Given an AcceptanceRun with case "cli-leak" begun through "case.begin"
        And "cli.start" of a run named "forgotten" evaluating "test.block()" whose custom builtin blocks
        And the command of "forgotten" has entered the blocking builtin and is still running
        When "case.end" runs without a "cli.stop"
        Then "case.end" fails listing "cli forgotten" as its only leak, run "without cli.stop"
        And "forgotten" was cancelled by case.end and ended with exit code 130 and standard error "error: cancelled"
        And the run holds no live case

    @gate @service-local-fs
    Scenario: Background run reads workspace files
        Given an AcceptanceRun with case "cli-workspace" begun through "case.begin"
        And a TempDirFixture workspace from "fixture.workspace" under the OS temp folder, or the file-system root when set
        And "fixture.writeFiles" writes "policy.rego" with package "p" and answer "from the workspace file"
        And "cli.start" of a run named "reader" with args "eval --format pretty -d policy.rego data.p.answer"
        When "cli.output" waits for "from the workspace file" on "reader"
        Then the capture's stdout is the pretty JSON string "from the workspace file" and stderr is empty
        And "cli.stop" for "reader" captures stopped true and exit code 0
        And after "fixture.writeFiles" rewrites the answer to "edited on disk", a run named "rereader" with the same args outputs "edited on disk"
        And "case.end" reports no leaks and deletes the workspace
