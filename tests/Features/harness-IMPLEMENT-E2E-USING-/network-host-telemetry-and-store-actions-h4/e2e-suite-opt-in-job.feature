@story-harness:IMPLEMENT-E2E-USING- @phase-network-host-telemetry-and-store-actions-h4 @stage-e2e-suite-opt-in-job @setup-compose @e2e
Feature: network_host_telemetry_and_store_actions_h4_e2e_suite_opt_in_job
    E2E Suite Opt In Job, Stage 5.7 of Phase "Network Host Telemetry and Store Actions H4" (story
    harness:IMPLEMENT-E2E-USING-, D-28). OpaNet.E2E.Tests is opt-in: tests/OpaNet.E2E.Tests/E2EOptIn.targets runs before
    VSTest unless -p:OpaNetRunE2E=true and sets IsTestProject to false, so "dotnet test OpaNet.sln" skips the project and
    the gating e2e job of build.yml runs it on the four build-and-test legs. finalize-closing-pr.ps1 -Phase PreMerge
    requires the four green e2e legs and records them as e2eRuns[].
    D-28 (8) (d): these scenarios start no child test run, since OpaNet.E2E.Tests compiles every feature and a child run
    could start the suite again. They read the committed target, workflow, scripts and steps; run the opt-in target
    through "dotnet msbuild" on a canary and on the real project, never VSTest; call WorkflowGuardTests' pure rules
    in-process from the built OpaNet.Syntax.Tests; and run finalize-closing-pr.ps1 under pwsh against gh, git and
    suiterun shims in a TempDirFixture. The Pester canary (scripts/tests/e2e-opt-in.Tests.ps1, build.yml's Invoke-Pester
    step) runs "dotnet test" on the canary itself; Forge's gate log and the TRX of the PR's e2e legs (whole-suite counts,
    the 1,800 s gate limit) are evidence read by the evaluator and the PR creator, not by this feature.
    Gate provisioning: no docker, no service, no secret, no environment variable; nothing skips. A missing dotnet, pwsh
    or git fails the scenario.

    @service-local-fs @gate
    Scenario: The opt-in canary is skipped by default and runs when opted in
        Given an "OptInCanary" project in a fresh TempDirFixture that imports the committed "tests/OpaNet.E2E.Tests/E2EOptIn.targets"
        And its "VSTest" target reaches the test run only through a CallTarget whose target requires IsTestProject "true", as the SDK's does
        When "dotnet msbuild -t:VSTest" runs on the canary without "OpaNetRunE2E" and then with "-p:OpaNetRunE2E=true"
        Then the first run exits 0, prints "OptInCanary skipped: pass -p:OpaNetRunE2E=true to run it" and writes no TRX
        And the second run exits 0, prints no skip line and writes exactly one TRX with total 1, passed 1 and failed 0
        And the committed Pester canary "scripts/tests/e2e-opt-in.Tests.ps1" imports the same targets file and asserts the same skip line
        And the "Invoke-Pester" step of ".github/workflows/build.yml" runs "scripts/tests/e2e-opt-in.Tests.ps1" with "-CI"

    @service-vstest-trx @gate
    Scenario: Forge's gate command skips the E2E project and fits in its limit
        Given the checked-out "OpaNet.sln" with its 12 test projects, "OpaNet.E2E.Tests" and eleven others
        When the opt-in target "OpaNetSkipE2EUnlessOptedIn" of "tests/OpaNet.E2E.Tests/OpaNet.E2E.Tests.csproj" runs through "dotnet msbuild", as the gate's "dotnet test OpaNet.sln" runs it before VSTest
        Then it prints "OpaNet.E2E.Tests skipped: pass -p:OpaNetRunE2E=true to run it" and leaves IsTestProject "false" for VSTest
        And with "-p:OpaNetRunE2E=true" it prints no skip line and IsTestProject stays "true"
        And the evaluated IsTestProject is "true", so "dotnet build OpaNet.sln" still builds the project as before
        And only "OpaNet.E2E.Tests" imports "E2EOptIn.targets", so the eleven other test projects still run and report in the gate
        And the "build-and-test" test step runs "dotnet test ${{ env.SOLUTION_FILE }}" without "OpaNetRunE2E"

    @service-vstest-trx @gate
    Scenario: The e2e legs run the whole E2E suite
        Given the committed ".github/workflows/build.yml"
        When its "e2e" and "build-and-test" jobs are read
        Then the "e2e" job runs on "ubuntu-latest, windows-latest" by "Debug, Release" with no continue-on-error and timeout-minutes 90
        And its one test step runs "dotnet test tests/OpaNet.E2E.Tests/OpaNet.E2E.Tests.csproj" with "--no-build", "-p:OpaNetRunE2E=true" and "--logger trx" and no "--filter"
        And it uploads "TestResults/*.trx" always as "e2e-results-${{ matrix.os }}-${{ matrix.configuration }}"
        And this assembly, which that step runs, holds at least 351 tests
        And the "build-and-test" test step does not opt in, so its "test-results-${{ matrix.os }}-${{ matrix.configuration }}" artifact gets no TRX naming "OpaNet.E2E.Tests.dll"

    @service-in-process @gate
    Scenario: The e2e job rule gates, and the gate job runs no E2E
        Given the "workflows/build.yml" text embedded in the built "OpaNet.Syntax.Tests" assembly
        When WorkflowGuardTests runs its "E2EJobFindings" and "GateIdentityFindings" rules on it in-process
        Then neither rule reports a finding
        And each in-memory mutation of that text makes the two rules report exactly the one finding:
            | mutation                                         | finding                                                                                   |
            | drop the e2e opt-in                              | the 'e2e' job's step 'Test E2E suite' lacks -p:OpaNetRunE2E=true (rule: e2e test opts in) |
            | set continue-on-error on the e2e job             | the 'e2e' job sets continue-on-error (rule: e2e gates)                                    |
            | delete the e2e job                               | no 'e2e' job (rule: e2e job exists)                                                       |
            | add the opt-in to the build-and-test test step   | the 'build-and-test' job's step 'Test' passes OpaNetRunE2E (rule: gate job runs no E2E)   |
        And every WorkflowGuardTests test method named "E2EJob*" passes in-process, each data row included

    @service-local-fs @gate
    Scenario: PreMerge records four green e2e legs
        Given a fresh finalize-closing-pr shim directory with "gh", "git" and "suiterun" shims first on PATH
        And an "OPEN" PR 97 on head "hhh111" whose stages.yaml closes "stage-h0" with closedIn "pr-97"
        And the shimmed pull_request run on "hhh111" has four green "build-and-test" legs and four green "e2e (<os>, <configuration>)" jobs
        And each "e2e-results-<os>-<configuration>" artifact holds one "OpaNet.E2E.Tests.dll" TRX with total 351, passed 348 and failed 0
        When finalize-closing-pr.ps1 runs with "-PullRequest 97 -Phase PreMerge"
        And finalize-closing-pr.ps1 runs again with "-PullRequest 97 -Phase PreMerge"
        Then both runs exit 0 and each passed 1 body to "gh pr edit"
        And the gate-evidence block of the first body lists "e2eRuns[]" in this order:
            | os             | configuration | job | total | passed | failed |
            | ubuntu-latest  | Debug         | 11  | 351   | 348    | 0      |
            | ubuntu-latest  | Release       | 12  | 351   | 348    | 0      |
            | windows-latest | Debug         | 13  | 351   | 348    | 0      |
            | windows-latest | Release       | 14  | 351   | 348    | 0      |
        And no body has a "budgetOverrun" line
        And the body passed to "gh pr edit" by the second run is byte-identical to the first

    @service-local-fs @gate
    Scenario Outline: A red, missing or empty e2e leg edits nothing
        Given a fresh finalize-closing-pr shim directory with "gh", "git" and "suiterun" shims first on PATH
        And an "OPEN" PR 97 on head "hhh111" whose stages.yaml closes "stage-h0" with closedIn "pr-97"
        And the shimmed pull_request run on "hhh111" has four green "build-and-test" legs and four green "e2e (<os>, <configuration>)" jobs
        And each "e2e-results-<os>-<configuration>" artifact holds one "OpaNet.E2E.Tests.dll" TRX with total 351, passed 348 and failed 0
        And the e2e fault "<fault>"
        When finalize-closing-pr.ps1 runs with "-PullRequest 97 -Phase PreMerge"
        Then the run exits 1 and its output names "<named>"
        And the run made no "pr edit" call

        Examples:
            | fault                                                       | named                                                                             |
            | e2e (windows-latest, Release) concluded failure             | job 'e2e (windows-latest, Release)' concluded 'failure'                           |
            | e2e (ubuntu-latest, Debug) concluded cancelled              | job 'e2e (ubuntu-latest, Debug)' concluded 'cancelled'                            |
            | the run has no e2e jobs                                     | job 'e2e (ubuntu-latest, Debug)' appears 0 time(s)                                |
            | e2e-results-ubuntu-latest-Release holds no E2E TRX          | e2e-results-ubuntu-latest-Release: expected one OpaNet.E2E.Tests.dll TRX, found 0 |
            | e2e-results-ubuntu-latest-Release TRX has failed 2          | e2e-results-ubuntu-latest-Release: runner_e2e.trx has failed 2, expected 0        |

    @service-vstest-trx @gate
    Scenario: The filtered H0 child run opts in and stays filtered
        Given the Stage 2.4 scenario "H0 scenarios follow the closed stages" and the five H0 features of D-19 compiled into this assembly
        When the child command line of "WhenTheH0FeaturesRun" is built from "tests/Steps/harness-IMPLEMENT-E2E-USING-/engine-and-fixture-actions-h1/h1-case-switch-onSteps.cs"
        Then the child passes "-p:OpaNetRunE2E=true" and an unchanged "--filter" on the five H0 feature classes
        And that filter, applied to every test of this assembly, selects only tests of those five classes and not the calling scenario
        And no step file bound to those five features starts a child "dotnet test"
        And "TestStartInfo" removes an "OpaNetRunE2E" environment variable from every child
        And the "e2e" job's unfiltered test step runs the Stage 2.4 scenario on all four legs

    @service-repo-tree @gate
    Scenario: Every direct run of the E2E project opts in, and only by property
        Given the committed files under "tests/", "scripts/" and ".github/workflows/" listed by "git ls-files"
        When every "tests/e2e/**" script and every "tests/Steps/**/*.cs" file is scanned for a "dotnet test" of "tests/OpaNet.E2E.Tests/OpaNet.E2E.Tests.csproj"
        Then the scan finds 13 commands under "tests/e2e/" and 1 child in each of "h1-case-switch-onSteps.cs, h2-gate-recoverySteps.cs"
        And each of them passes "-p:OpaNetRunE2E=true" with a "--filter"
        And no file under "tests/", "scripts/" or ".github/workflows/" sets "OpaNetRunE2E" as an environment variable
        And the scan started no child process other than "git"
