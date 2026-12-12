@story-harness:IMPLEMENT-E2E-USING- @phase-packed-tool-fuzz-and-repository-actions-h5 @stage-acceptance-process-ci-job @setup-compose @e2e
Feature: packed_tool_fuzz_and_repository_actions_h5_acceptance_process_ci_job
    Acceptance Process CI Job, Stage 6.8 of Phase "Packed Tool Fuzz and Repository Actions H5" (story
    harness:IMPLEMENT-E2E-USING-). The `acceptance-process` job of .github/workflows/build.yml runs on ubuntu-latest and
    windows-latest, Release only, with job-level OPANET_ACCEPTANCE_PROCESS: '1' (no other job sets it). It packs the
    Release/ubuntu leg's project list into ./packages, verifies it with scripts/verify-packages.ps1, installs the packed
    opanet tool offline and checks `opanet eval "1 + 1" --format json` returns 2 (D-43 (b)), publishes the designer host,
    runs `pwsh scripts/run-acceptance-selection.ps1 -Selection ci-only -Configuration Release` (never a direct
    `dotnet test` of OpaNet.Acceptance.MsTest) and then the OpaNet.Acceptance.UnitTest ci-only tests with the filter
    exactly "TestCategory=ci-only". WorkflowGuard (tests/OpaNet.TestFixtures) holds the rules; WorkflowGuardTests
    (tests/OpaNet.Syntax.Tests) checks them over the build.yml embedded in that assembly.
    Gate provisioning: no docker and no service. The rules run in this process over the checked-out build.yml, and the
    WorkflowGuardTests methods run in-process from the built OpaNet.Syntax.Tests.dll of this configuration. The job's
    committed pack, verify and install steps run as child processes in a TempDirFixture workspace (GITHUB_WORKSPACE,
    RUNNER_TEMP and NUGET_PACKAGES all inside it): the pack step's projects are packed with this configuration's
    --no-build output, and the verify and install step scripts run verbatim under pwsh. The job's ci-only selection step
    runs in a scratch `git clone --shared` of the checked-out commit inside a TempDirFixture, so the checkout is never
    touched. Before Stage 6.9 every committed ci-only case was pending, so the committed selection was empty; since then it
    holds CPT-001 and DEP-009, and the scenario still gives the clone one scenario-owned probe suite whose single `active` `ci-only` case checks the
    job's freshly packed ./packages and its published designer host, and the step then runs the real wrapper with the
    job's env (OPANET_ACCEPTANCE_PROCESS, BDD_SUITE_OPTION_PACKAGES_DIR, OPANET_DESIGNER_HOST_DIR, BDD_SUITE_RECORD_PATH)
    and a pull_request event whose head sha differs from GITHUB_SHA, set on the child's environment only, in this build's
    configuration. A second run with ./packages emptied must fail that case, so the probe is not a no-op. "On both OSes"
    is the OS matrix of the phase workflow that runs this feature. Nothing skips: a missing pwsh, git, dotnet or build
    output fails.

    @gate @in-process
    Scenario: Workflow rule rejects a direct MsTest run
        Given the checked-out ".github/workflows/build.yml" text in memory
        And the "acceptance-process" job's "Run ci-only acceptance selection" step runs "pwsh scripts/run-acceptance-selection.ps1 -Selection ci-only -Configuration Release"
        When that step's run line is replaced in memory by 'dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest -c Release --filter "TestCategory=active&TestCategory=ci-only&TestCategory=process"'
        And the WorkflowGuard acceptance-process rule evaluates the original and the mutated text
        Then the original text has no finding
        And the mutated text has exactly 2 findings, each naming "run-acceptance-selection.ps1 -Selection ci-only" and "(rule: ci-only selection)"
        And one finding says the step "Run ci-only acceptance selection" runs "'dotnet test' of OpaNet.Acceptance.MsTest directly"
        And the other finding says the job must run the wrapper "in exactly one step, found 0"
        And the WorkflowGuardTests method "AcceptanceProcessRule_RejectsADirectMsTestRun_NamingTheWrapper" passes in-process from the built "OpaNet.Syntax.Tests" assembly

    @gate @service-repo-tree
    Scenario: Committed workflow keeps the job in sync
        Given the checked-out ".github/workflows/build.yml" text in memory
        And the "workflows/build.yml" text embedded in the built "OpaNet.Syntax.Tests" assembly equals it
        When WorkflowGuardTests runs in-process from that assembly:
            | method                                                                    |
            | AcceptanceProcessJob_RunsTheCiOnlySelectionOnBothOses_WithTheGatePackList |
            | AcceptanceProcessRule_ReportsExactlyTheBrokenRule_ForEachMutationOfBuildYml |
            | PackSetRule_ChecksEveryPackingJob_AndNamesTheJob                          |
            | PackStep_PacksEveryPackableProject_AndVerifiesEachPackage                 |
        Then every listed method passes, each data row included
        And the checked-out "acceptance-process" job has the matrix os "ubuntu-latest, windows-latest"
        And its steps run "pwsh scripts/run-acceptance-selection.ps1 -Selection ci-only -Configuration Release" exactly once and never "dotnet test" of "OpaNet.Acceptance.MsTest"
        And its pack step packs the same project list, in the same order, as the "build-and-test" job's Release/ubuntu pack step
        And the WorkflowGuard acceptance-process and pack-set rules report no finding on the checked-out text
        And the checkout's tracked files are unchanged

    @gate @service-opanet-tool
    Scenario: Job packs and installs the tool offline
        Given a fresh GITHUB_WORKSPACE with its own RUNNER_TEMP and NuGet cache
        And the "acceptance-process" job's "Pack NuGet packages", "Verify packages" and "Install packed opanet tool offline" steps from the checked-out build.yml
        When the pack step's projects are packed with this build's --no-build output into the workspace's "./packages"
        And the "Verify packages" step's command runs verbatim under pwsh in the workspace
        And the "Install packed opanet tool offline" step's script runs verbatim under pwsh in the workspace
        Then the verify step exits 0 and reports 11 package(s) verified
        And the install step exits 0 after installing "OpaNet.Cli" from the workspace's packages alone
        And the installed opanet's eval "1 + 1" --format json output has ".result[0].expressions[0].value" equal to 2
        And the install step's log "artifacts/acceptance-process-logs/opanet-tool.log" holds that output and its RUNNER_TEMP tool folder is removed

    @gate @service-repo-tree
    Scenario: Committed workflow sets the UnitTest filter and override
        Given the checked-out ".github/workflows/build.yml" text in memory
        And the "workflows/build.yml" text embedded in the built "OpaNet.Syntax.Tests" assembly equals it
        When WorkflowGuardTests runs in-process from that assembly:
            | method                                                                  |
            | AcceptanceProcessJob_SetsTheOverride_AndFiltersTheUnitTestsByCiOnlyExactly |
            | NoWorkflow_SetsTheProcessOverrideOutsideTheAcceptanceProcessJob          |
            | ProcessOverrideRule_FlagsAnEnvEntryAndAnAssignment_AndIgnoresAComment    |
        Then every listed method passes, each data row included
        And the checked-out "acceptance-process" job's UnitTest step filter is exactly "TestCategory=ci-only"
        And the checked-out "acceptance-process" job sets "OPANET_ACCEPTANCE_PROCESS: '1'" in its job-level env
        And no other job of any checked-out workflow under ".github/workflows" sets "OPANET_ACCEPTANCE_PROCESS"
        And the checkout's tracked files are unchanged

    @gate @service-vstest-trx
    Scenario: CI job verifies the ci-only selection on its PR head
        Given the "acceptance-process" job's env, its "Pack NuGet packages" step and its "Run ci-only acceptance selection" step from the checked-out build.yml
        And a scratch clone of the checked-out commit that shares the checkout's git objects
        And a pull_request event whose "pull_request.head.sha" differs from the clone's merge commit GITHUB_SHA
        And the clone's "tests/bdd/suites" gains the probe suite "99-acceptance-process-probe.yml" whose one active ci-only case "APC-001" checks the job's packages and designer host
        And the pack step's projects are packed with this build's --no-build output into the clone's "./packages"
        And "src/OpaNet.Designer.Host" is published in this build's configuration into the job's OPANET_DESIGNER_HOST_DIR
        When that step's command runs in the clone in this build's configuration with the job's env and that event
        Then the wrapper exits 0 and reports "verified"
        And "TestResults/ci-only/acceptance-expected.json" has selection "ci-only" and headSha equal to the event's "pull_request.head.sha", not GITHUB_SHA
        And the manifest expects the probe case "APC-001" among its case rows, one TRX test per row
        And "TestResults/ci-only" holds exactly one TRX, of "OpaNet.Acceptance.MsTest.dll", with one result per expected TRX test, every result passed
        And the journal "TestResults/ci-only/acceptance-executed.jsonl" exists and its entries equal the manifest's expected case rows
        And "verify-acceptance-run.ps1 -Selection ci-only -ResultsDirectory TestResults/ci-only" with that event exits 0 with passed true and no violations
        And the same verifier without the event exits non-zero naming both the manifest headSha and GITHUB_SHA
        When the same step runs again after the clone's "packages" folder is emptied
        Then the wrapper exits non-zero, the TRX result of the probe case failed and the verifier counts it as failed
        And this process's GITHUB_* variables are unchanged
