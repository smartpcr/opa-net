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

/// <summary>
/// Every workflow step that pushes NuGet packages is gated on <c>vars.OPANET_PUBLISH_ENABLED == 'true'</c>,
/// because the <c>OpaNet</c> package depends on not-yet-published engine packages. The workflows are read
/// as plain text from embedded resources; no YAML parser is referenced at this stage.
/// </summary>
[TestClass]
public sealed class WorkflowGuardTests
{
    private const string PushCommand = "dotnet nuget push";
    private const string PublishGate = "vars.OPANET_PUBLISH_ENABLED == 'true'";

    // Story harness:IMPLEMENT-E2E-USING- Stage 1.6 (architecture 2.13, HC-6): the gate's execution identity check.
    private const string GateJob = "build-and-test";
    private const string JournalEnvironment = "OPANET_ACCEPTANCE_JOURNAL: TestResults/acceptance-executed.jsonl";
    private const string VerifyCommand = "pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults";

    // Baselines are captured on a workstation only (architecture 9.5); no workflow may switch capture on.
    private const string CaptureBaselinesVariable = "OPANET_CAPTURE_BASELINES";

    // architecture.md 1.2: every packable library plus the OpaNet.Cli tool package (command opanet).
    private static readonly string[] PackageIds =
    [
        "OpaNet.Syntax",
        "OpaNet.Compiler",
        "OpaNet.Runtime",
        "OpaNet.Builtins.Crypto",
        "OpaNet.Builtins.Net",
        "OpaNet.Builtins.GraphQL",
        "OpaNet.Builtins.JsonSchema",
        "OpaNet.Bundles",
        "OpaNet",
        "OpaNet.LanguageServer",
        "OpaNet.Cli",
    ];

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
    }

    [TestMethod]
    [DynamicData(nameof(WorkflowResources))]
    public void PackStep_PacksEveryPackableProject_AndVerifiesEachPackage(string resourceName)
    {
        var steps = SplitSteps(EmbeddedResources.ReadText(Assembly.GetExecutingAssembly(), resourceName)).ToList();

        var packSteps = steps.Where(s => s.Body.Contains("dotnet pack", StringComparison.Ordinal)).ToList();
        packSteps.Should().ContainSingle($"{resourceName} packs in one step");
        var packed = Regex.Matches(packSteps[0].Body, @"src/(?<id>[A-Za-z.]+)/\k<id>\.csproj")
            .Select(m => m.Groups["id"].Value)
            .ToList();
        packed.Should().HaveCountGreaterThan(1, "the pack step must pack more than one project");
        packed.Should().BeEquivalentTo(PackageIds, $"{resourceName} packs each packable project of architecture.md 1.2 plus OpaNet.Cli");

        var verify = steps.Where(s => s.Body.Contains("scripts/verify-packages.ps1", StringComparison.Ordinal)).ToList();
        verify.Should().ContainSingle($"{resourceName} verifies the packed set with scripts/verify-packages.ps1");
        var expected = Regex.Match(verify[0].Body, @"-ExpectedPackageId\s+(?<ids>[A-Za-z.,]+)").Groups["ids"].Value;
        expected.Split(',').Should().BeEquivalentTo(PackageIds, "verify-packages.ps1 must expect exactly the packed set");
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

    private static IReadOnlyList<string> GateIdentityFindings(string yaml)
    {
        var job = JobBlock(yaml, GateJob);
        if (job is null)
        {
            return [$"no '{GateJob}' job"];
        }

        var findings = new List<string>();
        var header = job.TakeWhile(l => l.Trim() != "steps:").Select(l => l.Trim());
        if (header.Any(l => l.StartsWith("continue-on-error:", StringComparison.Ordinal)))
        {
            findings.Add($"the '{GateJob}' job sets continue-on-error (HC-6)");
        }

        var steps = SplitSteps(string.Join('\n', job)).ToList();
        var tests = steps.Select((s, i) => (Step: s, Index: i)).Where(s => s.Step.Code.Contains("dotnet test", StringComparison.Ordinal)).ToList();
        if (tests.Count != 1)
        {
            findings.Add($"the '{GateJob}' job must run exactly one 'dotnet test' step, found {tests.Count}");
            return findings;
        }

        var (test, index) = tests[0];
        foreach (var required in new[] { "--logger trx", "--results-directory TestResults" })
        {
            if (!test.Code.Contains(required, StringComparison.Ordinal))
            {
                findings.Add($"the gate 'dotnet test' step '{test.Name}' lacks {required}");
            }
        }

        if (!test.Lines.Any(l => l.Trim() == JournalEnvironment))
        {
            findings.Add($"the gate 'dotnet test' step '{test.Name}' lacks the env entry '{JournalEnvironment}'");
        }

        var next = index + 1 < steps.Count ? steps[index + 1] : null;
        if (next is null || !next.Code.Contains(VerifyCommand, StringComparison.Ordinal))
        {
            findings.Add($"the step after '{test.Name}' is '{next?.Name ?? "(none)"}'; it must run '{VerifyCommand}'");
        }

        foreach (var step in new[] { test, next }.OfType<WorkflowStep>())
        {
            if (step.Lines.Any(l => l.Trim().StartsWith("continue-on-error:", StringComparison.Ordinal)))
            {
                findings.Add($"step '{step.Name}' sets continue-on-error (HC-6)");
            }
        }

        return findings;
    }

    private static IReadOnlyList<string> CaptureBaselinesFindings(string yaml) =>
        yaml.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')
            .Select((line, i) => (Line: line, Number: i + 1))
            .Where(l => !l.Line.TrimStart().StartsWith('#'))
            .Where(l => Regex.IsMatch(l.Line, CaptureBaselinesVariable + @"\s*[:=]"))
            .Select(l => $"line {l.Number}: {l.Line.Trim()}")
            .ToList();

    // The lines of job <paramref name="name"/>: its key line up to the next line indented no deeper than that key.
    private static List<string>? JobBlock(string yaml, string name)
    {
        var lines = yaml.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var start = Array.FindIndex(lines, l => l.Trim() == name + ":");
        if (start < 0)
        {
            return null;
        }

        var indent = lines[start].Length - lines[start].TrimStart().Length;
        var block = new List<string>();
        for (var i = start + 1; i < lines.Length; i++)
        {
            var trimmed = lines[i].TrimStart();
            if (trimmed.Length > 0 && !trimmed.StartsWith('#') && lines[i].Length - trimmed.Length <= indent)
            {
                break;
            }

            block.Add(lines[i]);
        }

        return block;
    }

    private static IEnumerable<WorkflowStep> SplitSteps(string yaml)
    {
        var lines = yaml.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        WorkflowStep? current = null;
        foreach (var line in lines)
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("- name:", StringComparison.Ordinal))
            {
                if (current is not null)
                {
                    yield return current;
                }

                current = new WorkflowStep(trimmed["- name:".Length..].Trim());
            }

            current?.Lines.Add(line);
        }

        if (current is not null)
        {
            yield return current;
        }
    }

    private sealed class WorkflowStep(string name)
    {
        public string Name { get; } = name;

        public List<string> Lines { get; } = [];

        public string Body => string.Join('\n', this.Lines);

        // The step without its comment lines, so a comment that mentions a command does not count as running it.
        public string Code => string.Join('\n', this.Lines.Where(l => !l.TrimStart().StartsWith('#')));
    }
}
