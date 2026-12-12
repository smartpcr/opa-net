@story-harness:IMPLEMENT-E2E-USING- @phase-packed-tool-fuzz-and-repository-actions-h5 @stage-differential-fuzz-script @setup-compose @e2e
Feature: packed_tool_fuzz_and_repository_actions_h5_differential_fuzz_script
    Differential Fuzz Script, Stage 6.5 of Phase "Packed Tool Fuzz and Repository Actions H5" (story
    harness:IMPLEMENT-E2E-USING-). scripts/fuzz-differential.ps1 (FUZ-019) runs `opa eval --format json` and
    `opanet eval --format json` on every *.rego under -ProgramsDir, compares exit codes and JSON-normalised stdout,
    counts `opanet_missing_builtins` exits apart, saves each mismatch as a candidate fixture folder under -OutDir,
    prints the JSON summary iterations/crashes/findings/missingBuiltins and exits 1 on any finding; it refuses with
    exit 2 unless `opa version` is exactly 1.23.0. The `differential` target of fuzz.run (FuzzDriver) runs it and fails
    before starting any process when pwsh, opa or the installed tool is absent (HC-9).
    Gate provisioning: no docker, no service and no real opa (service:local-fs). The script scenarios run the committed
    script under pwsh over fake `opa` and `opanet` shims and three programs in a TempDirFixture (under the OS temp
    folder, or OPANET_E2E_FS_ROOT when set), then run the matching Pester test of
    scripts/tests/fuzz-differential.Tests.ps1, whose shims live under Pester's TestDrive:. The FuzzDriver scenario
    builds the real driver in-process over a case of the real binding, with an empty TempDirFixture as its only
    executable search path and recording proxies as its process runner and product host. Nothing skips: a missing
    pwsh, Pester 5 or build output fails.

    @gate @service-local-fs
    Scenario: A mismatch is saved and fails the run
        Given a TempDirFixture holding the programs "p1", "p2" and "p3", with "p1.input.json" beside "p1.rego"
        And an "opa" shim reporting version "1.23.0" that prints '{"result":true}' for every program
        And an "opanet" shim reporting version "1.23.0" that prints '{"result":true}' for every program
        And the "opanet" shim prints '{"result":false}' for "p2" instead
        When "scripts/fuzz-differential.ps1" runs under pwsh over those programs and shims with a fresh -OutDir
        Then the script exits non-zero, with exit code 1
        And the summary is the only stdout line and reports iterations 3, crashes 0 and missingBuiltins 0
        And the summary's findings has length 1: "p2.rego" with reason "stdout", pointing at its candidate fixture
        And -OutDir holds exactly one candidate fixture "p2" with "p2.rego", whose "opa.json" and "opanet.json" record stdout '{"result":true}' and '{"result":false}'
        And both shims evaluated every program once, in name order, "p1" with its input
        And the Pester test "saves a mismatch as a candidate fixture and fails the run" of "scripts/tests/fuzz-differential.Tests.ps1" passes

    @gate @service-local-fs
    Scenario: Missing builtins are counted separately
        Given a TempDirFixture holding the programs "p1", "p2" and "p3", with "p1.input.json" beside "p1.rego"
        And an "opa" shim reporting version "1.23.0" that prints '{"result":true}' for every program
        And an "opanet" shim reporting version "1.23.0" that prints '{"result":true}' for every program
        And the "opanet" shim exits 2 for "p3" with no stdout and stderr "error: opanet_missing_builtins: http.send"
        When "scripts/fuzz-differential.ps1" runs under pwsh over those programs and shims with a fresh -OutDir
        Then the script exits 0
        And the summary is the only stdout line and reports iterations 3, crashes 0 and missingBuiltins 1
        And the summary's findings is empty
        And -OutDir exists and holds no candidate fixture
        And both shims evaluated every program once, in name order, "p1" with its input
        And the Pester test "counts a missing-builtin exit separately and passes" of "scripts/tests/fuzz-differential.Tests.ps1" passes

    @gate @service-local-fs
    Scenario: Wrong opa version is refused
        Given a TempDirFixture holding the programs "p1", "p2" and "p3", with "p1.input.json" beside "p1.rego"
        And an "opa" shim reporting version "1.22.0" that prints '{"result":true}' for every program
        And an "opanet" shim reporting version "1.23.0" that prints '{"result":true}' for every program
        When "scripts/fuzz-differential.ps1" runs under pwsh over those programs and shims with a fresh -OutDir
        Then the script exits non-zero, with exit code 2
        And stderr says it requires opa "1.23.0" but the shim reports version "1.22.0", and that no program was run
        And stdout is empty, so no summary was printed
        And neither shim evaluated any program
        And -OutDir was not created
        And the Pester test "refuses opa <version> before running any program" of "scripts/tests/fuzz-differential.Tests.ps1" passes for version "1.22.0"

    @gate @in-process @service-local-fs
    Scenario: differential target fails fast without opa
        Given an AcceptanceRun with case "fuzz-differential-no-opa" begun through "case.begin"
        And a TempDirFixture workspace from "fixture.workspace"
        And a fake "fuzz.run" step with "target: differential", seed 42 and budget 5000
        And a FuzzDriver over that step whose executable search path is only an empty TempDirFixture directory, and whose process runner and product host record every call
        When FuzzDriver runs the step
        Then it fails with ActionException.Failed, not a skip, naming "opa 1.23.0" as not on that search path
        And the failure also names the missing "pwsh" and the case's missing tool install
        And the process runner was never called, so no process was started
        And the product host was never called and the workspace has no "programs" folder
        And "case.end" reports no leaks and deletes the workspace
