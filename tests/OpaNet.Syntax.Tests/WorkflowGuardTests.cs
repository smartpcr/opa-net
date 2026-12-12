// -----------------------------------------------------------------------
// <copyright file="WorkflowGuardTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests;

using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;
using static OpaNet.TestFixtures.WorkflowGuard;

/// <summary>
/// Every workflow step that pushes NuGet packages is gated on <c>vars.OPANET_PUBLISH_ENABLED == 'true'</c>,
/// because the <c>OpaNet</c> package depends on not-yet-published engine packages. The workflows are read
/// as plain text from embedded resources; no YAML parser is referenced at this stage.
/// </summary>
[TestClass]
public sealed class WorkflowGuardTests
{
    public static IEnumerable<object[]> WorkflowResources =>
    [
        ["workflows/build.yml"],
        ["workflows/release.yml"],
    ];

    public static IEnumerable<object[]> AllWorkflowResources =>
        Assembly.GetExecutingAssembly().GetManifestResourceNames()
            .Where(n => n.StartsWith("workflows/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(n => new object[] { n });

    [TestMethod]
    public void GateTestStep_LogsTrxAndJournals_AndIsFollowedByTheIdentityCheck()
    {
        var text = EmbeddedResources.ReadText(Assembly.GetExecutingAssembly(), "workflows/build.yml");

        GateIdentityFindings(text).Should().BeEmpty();
    }

    [TestMethod]
    public void GateIdentityRules_NameAMissingTrxLogger()
    {
        const string yaml = """
            jobs:
              build-and-test:
                runs-on: ubuntu-latest
                steps:
                  - name: Test
                    env:
                      OPANET_ACCEPTANCE_JOURNAL: TestResults/acceptance-executed.jsonl
                    run: dotnet test OpaNet.sln --results-directory TestResults
                  - name: Verify acceptance run identity
                    shell: pwsh
                    run: pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults
            """;

        GateIdentityFindings(yaml).Should().ContainSingle().Which.Should().Contain("lacks --logger trx");
    }

    [TestMethod]
    public void GateIdentityRules_NameAMissingJournal_AMisplacedCheck_AndContinueOnError()
    {
        const string yaml = """
            jobs:
              build-and-test:
                runs-on: ubuntu-latest
                continue-on-error: true
                steps:
                  # dotnet test in a comment is not a step
                  - name: Test
                    run: dotnet test OpaNet.sln --logger trx --results-directory TestResults
                  - name: Upload
                    run: echo upload
                  - name: Verify acceptance run identity
                    continue-on-error: true
                    run: pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults
              other:
                steps:
                  - name: Other test
                    run: dotnet test other.sln
            """;

        var findings = GateIdentityFindings(yaml);

        findings.Should().HaveCount(3);
        findings.Should().Contain(f => f.Contains("OPANET_ACCEPTANCE_JOURNAL", StringComparison.Ordinal));
        findings.Should().Contain(f => f.Contains("the step after 'Test' is 'Upload'", StringComparison.Ordinal));
        findings.Should().Contain(f => f.Contains("continue-on-error", StringComparison.Ordinal));
    }

    [TestMethod]
    public void E2EJob_RunsTheOptedInSuite_AndTheGateJobRunsNoE2E()
    {
        var text = EmbeddedResources.ReadText(Assembly.GetExecutingAssembly(), "workflows/build.yml");

        E2EJobFindings(text).Should().BeEmpty();
        GateIdentityFindings(text).Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("drop-opt-in", "lacks -p:OpaNetRunE2E=true (rule: e2e test opts in)")]
    [DataRow("continue-on-error", "the 'e2e' job sets continue-on-error (rule: e2e gates)")]
    [DataRow("step-continue-on-error", "the 'e2e' job's step 'Test E2E suite' sets continue-on-error (rule: e2e gates)")]
    [DataRow("step-if", "the 'e2e' job's step 'Test E2E suite' sets if (rule: e2e gates)")]
    [DataRow("delete-job", "no 'e2e' job (rule: e2e job exists)")]
    [DataRow("gate-opt-in", "the 'build-and-test' job's step 'Test' passes OpaNetRunE2E (rule: gate job runs no E2E)")]
    public void E2EJobRule_ReportsExactlyTheBrokenRule_ForEachMutationOfBuildYml(string mutation, string finding)
    {
        var text = Normalize(EmbeddedResources.ReadText(Assembly.GetExecutingAssembly(), "workflows/build.yml"));
        var mutated = mutation switch
        {
            "drop-opt-in" => ReplaceOnce(text, " " + E2EOptIn, string.Empty),
            "continue-on-error" => ReplaceOnce(text, $"\n  {E2EJob}:\n", $"\n  {E2EJob}:\n    continue-on-error: true\n"),
            "step-continue-on-error" => ReplaceOnce(text, "        run: dotnet test " + E2EProject, "        continue-on-error: true\n        run: dotnet test " + E2EProject),
            "step-if" => ReplaceOnce(text, "        run: dotnet test " + E2EProject, "        if: false\n        run: dotnet test " + E2EProject),
            "delete-job" => DeleteJob(text, E2EJob),
            "gate-opt-in" => ReplaceOnce(text, "run: dotnet test ${{ env.SOLUTION_FILE }}", "run: dotnet test ${{ env.SOLUTION_FILE }} " + E2EOptIn),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation), mutation, null),
        };

        mutated.Should().NotBe(text);
        E2EJobFindings(mutated).Concat(GateIdentityFindings(mutated)).Should().ContainSingle().Which.Should().Contain(finding);
    }

    [TestMethod]
    public void E2EJobRule_NamesASecondTestStep_AndAMissingProjectAndTrxLogger()
    {
        const string yaml = """
            jobs:
              e2e:
                runs-on: ubuntu-latest
                steps:
                  # dotnet test tests/OpaNet.E2E.Tests/OpaNet.E2E.Tests.csproj in a comment is not a step
                  - name: Test
                    run: dotnet test tests/Other/Other.csproj -p:OpaNetRunE2E=true
              build-and-test:
                steps:
                  - name: Test
                    run: dotnet test OpaNet.sln
            """;

        var findings = E2EJobFindings(yaml);
        findings.Should().HaveCount(2);
        findings.Should().Contain(f => f.Contains($"lacks {E2EProject}", StringComparison.Ordinal));
        findings.Should().Contain(f => f.Contains("lacks --logger trx", StringComparison.Ordinal));

        E2EJobFindings(yaml.Replace("run: dotnet test OpaNet.sln", "run: dotnet test OpaNet.sln -p:OpaNetRunE2E=true", StringComparison.Ordinal))
            .Should().HaveCount(3);
        E2EJobFindings(yaml.Replace("        run: dotnet test tests/Other", "        run: dotnet test tests/Other\n      - name: Second\n        run: dotnet test y.csproj", StringComparison.Ordinal))
            .Should().ContainSingle().Which.Should().Contain("exactly one 'dotnet test' step, found 2");
    }

    [TestMethod]
    [DynamicData(nameof(AllWorkflowResources))]
    public void EveryDirectE2ERun_OptsIn_OnTheCommandLine(string resourceName)
    {
        var (runs, findings) = DirectE2ERunFindings(EmbeddedResources.ReadText(Assembly.GetExecutingAssembly(), resourceName));

        findings.Should().BeEmpty();
        if (resourceName.StartsWith("workflows/e2e-", StringComparison.Ordinal))
        {
            runs.Should().BePositive("the phase workflow {0} runs {1} directly", resourceName, E2EProject);
        }
    }

    [TestMethod]
    public void DirectE2ERunRule_NamesAMissingOptIn_AndAnEnvironmentOptIn()
    {
        var text = Normalize(EmbeddedResources.ReadText(Assembly.GetExecutingAssembly(), "workflows/e2e-network-host-telemetry-and-store-actions-h4.yml"));
        var mutated = ReplaceOnce(text, " " + E2EOptIn, string.Empty);

        DirectE2ERunFindings(mutated).Findings.Should().ContainSingle().Which.Should().Contain($"lacks {E2EOptIn} (rule: direct e2e run opts in)");

        const string yaml = """
            jobs:
              phase:
                env:
                  OpaNetRunE2E: true
                steps:
                  # dotnet test tests/OpaNet.E2E.Tests/OpaNet.E2E.Tests.csproj in a comment is not a run
                  - name: Run
                    run: |
                      dotnet test tests/OpaNet.E2E.Tests/OpaNet.E2E.Tests.csproj --filter "TestCategory=x"
            """;

        var (runs, findings) = DirectE2ERunFindings(yaml);
        runs.Should().Be(1);
        findings.Should().HaveCount(2);
        findings.Should().Contain(f => f.Contains("line 4: sets OpaNetRunE2E as an environment variable", StringComparison.Ordinal));
        findings.Should().Contain(f => f.Contains($"line 9: lacks {E2EOptIn}", StringComparison.Ordinal));
    }

    [TestMethod]
    [DynamicData(nameof(AllWorkflowResources))]
    public void NoWorkflow_SetsCaptureBaselines(string resourceName)
    {
        var text = EmbeddedResources.ReadText(Assembly.GetExecutingAssembly(), resourceName);

        CaptureBaselinesFindings(text).Should().BeEmpty($"{resourceName} must not set {CaptureBaselinesVariable}");
    }

    [TestMethod]
    public void CaptureBaselinesRule_FlagsAnEnvEntry_AndIgnoresAComment()
    {
        const string yaml = """
            jobs:
              build:
                env:
                  OPANET_CAPTURE_BASELINES: "1"
                steps:
                  # OPANET_CAPTURE_BASELINES: never set on CI
                  - name: Capture
                    run: echo "OPANET_CAPTURE_BASELINES=1" >> "$GITHUB_ENV"
            """;

        CaptureBaselinesFindings(yaml).Should().HaveCount(2);
    }

    [TestMethod]
    [DynamicData(nameof(WorkflowResources))]
    public void EveryNuGetPushStep_IsGatedOnPublishVariable(string resourceName)
    {
        var text = EmbeddedResources.ReadText(Assembly.GetExecutingAssembly(), resourceName);

        var pushSteps = SplitSteps(text).Where(s => s.Body.Contains(PushCommand, StringComparison.Ordinal)).ToList();

        pushSteps.Should().NotBeEmpty($"{resourceName} is expected to contain a step that runs '{PushCommand}'");
        foreach (var step in pushSteps)
        {
            var condition = step.Lines
                .Select(l => l.Trim())
                .FirstOrDefault(l => l.StartsWith("if:", StringComparison.Ordinal));

            condition.Should().NotBeNull($"step '{step.Name}' in {resourceName} pushes packages and must have an 'if:'");
            condition.Should().Contain(PublishGate, $"step '{step.Name}' in {resourceName} must be gated on publication approval");
        }

        PublishGateFindings(text).Should().BeEmpty();
    }

    [TestMethod]
    public void PublishAndPackRules_NameAnUngatedPush_AndAPackSetThatDiffers()
    {
        const string yaml = """
            jobs:
              release:
                steps:
                  - name: Pack
                    run: dotnet pack src/OpaNet/OpaNet.csproj
                  - name: Verify
                    run: pwsh scripts/verify-packages.ps1 -ExpectedPackageId OpaNet
                  - name: Push
                    run: dotnet nuget push x.nupkg
            """;

        PublishGateFindings(yaml).Should().ContainSingle().Which.Should().Contain("step 'Push' pushes packages without");
        var pack = PackSetFindings(yaml);
        pack.Should().HaveCount(2);
        pack.Should().OnlyContain(f => f.Contains("(rule: pack set)", StringComparison.Ordinal));
    }

    [TestMethod]
    [DynamicData(nameof(WorkflowResources))]
    public void PackStep_PacksEveryPackableProject_AndVerifiesEachPackage(string resourceName)
    {
        var text = EmbeddedResources.ReadText(Assembly.GetExecutingAssembly(), resourceName);
        var packing = JobNames(text)
            .Select(job => (Job: job, Steps: SplitSteps(string.Join('\n', JobBlock(text, job)!)).ToList()))
            .Where(job => job.Steps.Any(s => s.Code.Contains("dotnet pack", StringComparison.Ordinal)))
            .ToList();
        packing.Should().NotBeEmpty($"{resourceName} packs the packable set");

        foreach (var (job, steps) in packing)
        {
            var packSteps = steps.Where(s => s.Code.Contains("dotnet pack", StringComparison.Ordinal)).ToList();
            packSteps.Should().ContainSingle($"the '{job}' job of {resourceName} packs in one step");
            var packed = Regex.Matches(packSteps[0].Code, @"src/(?<id>[A-Za-z.]+)/\k<id>\.csproj")
                .Select(m => m.Groups["id"].Value)
                .ToList();
            packed.Should().HaveCountGreaterThan(1, "the pack step must pack more than one project");
            packed.Should().BeEquivalentTo(PackageIds, $"the '{job}' job of {resourceName} packs each packable project of architecture.md 1.2 plus OpaNet.Cli");

            var verify = steps.Where(s => s.Code.Contains("scripts/verify-packages.ps1", StringComparison.Ordinal)).ToList();
            verify.Should().ContainSingle($"the '{job}' job of {resourceName} verifies the packed set with scripts/verify-packages.ps1");
            var expected = Regex.Match(verify[0].Code, @"-ExpectedPackageId\s+(?<ids>[A-Za-z.,]+)").Groups["ids"].Value;
            expected.Split(',').Should().BeEquivalentTo(PackageIds, "verify-packages.ps1 must expect exactly the packed set");
        }

        PackSetFindings(text).Should().BeEmpty();
    }

    [TestMethod]
    public void PackSetRule_ChecksEveryPackingJob_AndNamesTheJob()
    {
        var text = Normalize(EmbeddedResources.ReadText(Assembly.GetExecutingAssembly(), "workflows/build.yml"));
        var mutated = ReplaceInJob(text, AcceptanceProcessJob, "            src/OpaNet.Bundles/OpaNet.Bundles.csproj \\\n", string.Empty);

        PackSetFindings(mutated).Should().ContainSingle()
            .Which.Should().StartWith($"the '{AcceptanceProcessJob}' job: the pack step packs").And.EndWith("(rule: pack set)");
        AcceptanceProcessFindings(mutated).Should().ContainSingle()
            .Which.Should().Contain($"the '{GateJob}' pack step packs").And.EndWith("(rule: acceptance-process pack set)");
    }

    [TestMethod]
    public void AcceptanceProcessJob_RunsTheCiOnlySelectionOnBothOses_WithTheGatePackList()
    {
        var text = EmbeddedResources.ReadText(Assembly.GetExecutingAssembly(), "workflows/build.yml");

        JobNames(text).Should().Contain([GateJob, E2EJob, AcceptanceProcessJob]);
        var job = JobBlock(text, AcceptanceProcessJob)!;
        job.Select(l => l.Trim()).Should().Contain("os: [ubuntu-latest, windows-latest]");
        var steps = SplitSteps(string.Join('\n', job)).ToList();
        steps.Should().ContainSingle(s => s.Code.Contains("run: pwsh " + CiOnlySelectionCommand + " " + CiOnlySelectionConfiguration, StringComparison.Ordinal));
        steps.Should().NotContain(s => s.Code.Contains(AcceptanceMsTestProject, StringComparison.Ordinal), "the ci-only cases run only through the wrapper");

        var gatePack = SplitSteps(string.Join('\n', JobBlock(text, GateJob)!)).Single(s => s.Code.Contains("dotnet pack", StringComparison.Ordinal));
        var pack = steps.Single(s => s.Code.Contains("dotnet pack", StringComparison.Ordinal));
        PackedIds(pack.Code).Should().Equal(PackedIds(gatePack.Code), "acceptance-process packs ./packages exactly as the Release/ubuntu leg does");

        AcceptanceProcessFindings(text).Should().BeEmpty();
    }

    [TestMethod]
    public void AcceptanceProcessJob_SetsTheOverride_AndFiltersTheUnitTestsByCiOnlyExactly()
    {
        var text = EmbeddedResources.ReadText(Assembly.GetExecutingAssembly(), "workflows/build.yml");

        var job = JobBlock(text, AcceptanceProcessJob)!.Select(l => l.Trim()).ToList();
        job.TakeWhile(l => l != "steps:").Should().Contain($"{AcceptanceProcessVariable}: '1'", "the override is job-level");
        job.Should().ContainSingle(l => l.Contains("dotnet test", StringComparison.Ordinal) && l.Contains(AcceptanceUnitTestProject, StringComparison.Ordinal))
            .Which.Should().Contain($"--filter \"{CiOnlyUnitFilter}\" ");
        AcceptanceProcessVariableFindings(text).Should().BeEmpty($"only the '{AcceptanceProcessJob}' job sets {AcceptanceProcessVariable}");
    }

    [TestMethod]
    public void AcceptanceProcessRule_RejectsADirectMsTestRun_NamingTheWrapper()
    {
        var text = Normalize(EmbeddedResources.ReadText(Assembly.GetExecutingAssembly(), "workflows/build.yml"));
        var mutated = ReplaceOnce(
            text,
            "run: pwsh " + CiOnlySelectionCommand + " " + CiOnlySelectionConfiguration,
            "run: dotnet test tests/bdd/bindings/dotnet/OpaNet.Acceptance.MsTest -c Release --filter \"TestCategory=active&TestCategory=ci-only&TestCategory=process\"");

        var findings = AcceptanceProcessFindings(mutated);

        findings.Should().HaveCount(2).And.OnlyContain(f => f.Contains("run-acceptance-selection.ps1 -Selection ci-only", StringComparison.Ordinal));
        findings.Should().ContainSingle(f => f.Contains($"runs 'dotnet test' of {AcceptanceMsTestProject} directly", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow("drop-windows", "the 'acceptance-process' matrix has no os 'windows-latest' (rule: acceptance-process legs)")]
    [DataRow("drop-override", "does not set OPANET_ACCEPTANCE_PROCESS: '1' in its env (rule: process override)")]
    [DataRow("gate-override", "sets OPANET_ACCEPTANCE_PROCESS outside the 'acceptance-process' job")]
    [DataRow("continue-on-error", "the 'acceptance-process' job sets continue-on-error (rule: acceptance-process gates)")]
    [DataRow("drop-configuration", "runs scripts/run-acceptance-selection.ps1 -Selection ci-only without -Configuration Release (rule: ci-only selection)")]
    [DataRow("widen-unit-filter", "the filter must be exactly \"TestCategory=ci-only\" (rule: ci-only unit tests)")]
    [DataRow("drop-tool-install", "does not install the packed OpaNet.Cli offline")]
    [DataRow("drop-eval-check", "does not run the installed opanet eval \"1 + 1\" --format json and check .result[0].expressions[0].value is 2 (rule: acceptance-process tool smoke, D-43 (b))")]
    [DataRow("version-smoke", "runs opanet's version, which the CLI does not support: & $opanet --version (rule: acceptance-process tool smoke, D-43 (b))")]
    [DataRow("delete-job", "no 'acceptance-process' job (rule: acceptance-process job exists)")]
    public void AcceptanceProcessRule_ReportsExactlyTheBrokenRule_ForEachMutationOfBuildYml(string mutation, string finding)
    {
        var text = Normalize(EmbeddedResources.ReadText(Assembly.GetExecutingAssembly(), "workflows/build.yml"));
        var mutated = mutation switch
        {
            "drop-windows" => ReplaceInJob(text, AcceptanceProcessJob, "os: [ubuntu-latest, windows-latest]", "os: [ubuntu-latest]"),
            "drop-override" => ReplaceInJob(text, AcceptanceProcessJob, $"      {AcceptanceProcessVariable}: '1'\n", string.Empty),
            "gate-override" => ReplaceInJob(text, GateJob, "      SOLUTION_FILE: OpaNet.sln\n", $"      SOLUTION_FILE: OpaNet.sln\n      {AcceptanceProcessVariable}: '1'\n"),
            "continue-on-error" => ReplaceOnce(text, $"\n  {AcceptanceProcessJob}:\n", $"\n  {AcceptanceProcessJob}:\n    continue-on-error: true\n"),
            "drop-configuration" => ReplaceOnce(text, CiOnlySelectionCommand + " " + CiOnlySelectionConfiguration, CiOnlySelectionCommand),
            "widen-unit-filter" => ReplaceInJob(text, AcceptanceProcessJob, $"--filter \"{CiOnlyUnitFilter}\"", $"--filter \"{CiOnlyUnitFilter}&TestCategory=process\""),
            "drop-tool-install" => ReplaceInJob(text, AcceptanceProcessJob, "dotnet tool install OpaNet.Cli --tool-path", "dotnet tool list --tool-path"),
            "drop-eval-check" => ReplaceInJob(text, AcceptanceProcessJob, "if (($out | ConvertFrom-Json).result[0].expressions[0].value -ne 2) { throw 'opanet eval \"1 + 1\" did not return 2' }\n", string.Empty),
            "version-smoke" => ReplaceInJob(text, AcceptanceProcessJob, "            $out = (& $opanet eval", "            & $opanet --version\n            $out = (& $opanet eval"),
            "delete-job" => DeleteJob(text, AcceptanceProcessJob),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation), mutation, null),
        };

        mutated.Should().NotBe(text);
        AcceptanceProcessFindings(mutated).Should().ContainSingle().Which.Should().Contain(finding);
    }

    [TestMethod]
    [DynamicData(nameof(AllWorkflowResources))]
    public void NoWorkflow_SetsTheProcessOverrideOutsideTheAcceptanceProcessJob(string resourceName)
    {
        var text = EmbeddedResources.ReadText(Assembly.GetExecutingAssembly(), resourceName);

        AcceptanceProcessVariableFindings(text).Should().BeEmpty($"{resourceName} must not set {AcceptanceProcessVariable} outside the '{AcceptanceProcessJob}' job");
    }

    [TestMethod]
    public void ProcessOverrideRule_FlagsAnEnvEntryAndAnAssignment_AndIgnoresAComment()
    {
        const string yaml = """
            jobs:
              build-and-test:
                env:
                  OPANET_ACCEPTANCE_PROCESS: '1'
                steps:
                  # OPANET_ACCEPTANCE_PROCESS: never set here
                  - name: Unit
                    run: $env:OPANET_ACCEPTANCE_PROCESS = '1'; dotnet test x.csproj
              acceptance-process:
                env:
                  OPANET_ACCEPTANCE_PROCESS: '1'
            """;

        var findings = AcceptanceProcessVariableFindings(yaml);

        findings.Should().HaveCount(2);
        findings.Should().Contain(f => f.StartsWith("line 4:", StringComparison.Ordinal));
        findings.Should().Contain(f => f.StartsWith("line 8:", StringComparison.Ordinal));
    }

    [TestMethod]
    public void SplitSteps_SeparatesBlocksAtEachNameEntry()
    {
        const string yaml = """
            jobs:
              build:
                steps:
                  - name: First
                    run: echo one
                  - name: Push
                    if: vars.OPANET_PUBLISH_ENABLED == 'true'
                    run: dotnet nuget push x.nupkg
            """;

        var steps = SplitSteps(yaml).ToList();

        steps.Select(s => s.Name).Should().Equal("First", "Push");
        steps[0].Body.Should().NotContain(PushCommand);
        steps[1].Body.Should().Contain(PushCommand).And.Contain(PublishGate);
    }

    private static string ReplaceOnce(string text, string oldValue, string newValue)
    {
        var at = text.IndexOf(oldValue, StringComparison.Ordinal);
        at.Should().BeGreaterThanOrEqualTo(0, $"the mutation needs '{oldValue}'");
        text.IndexOf(oldValue, at + oldValue.Length, StringComparison.Ordinal).Should().Be(-1, $"the mutation needs exactly one '{oldValue}'");
        return string.Concat(text.AsSpan(0, at), newValue, text.AsSpan(at + oldValue.Length));
    }

    private static string DeleteJob(string yaml, string name)
    {
        var block = JobBlock(yaml, name);
        block.Should().NotBeNull();
        var key = $"\n  {name}:\n";
        return ReplaceOnce(yaml, key + string.Join('\n', block!) + "\n", "\n");
    }

    private static string ReplaceInJob(string yaml, string name, string oldValue, string newValue)
    {
        var block = JobBlock(yaml, name);
        block.Should().NotBeNull();
        var body = $"\n  {name}:\n" + string.Join('\n', block!);
        return ReplaceOnce(yaml, body, ReplaceOnce(body, oldValue, newValue));
    }
}
