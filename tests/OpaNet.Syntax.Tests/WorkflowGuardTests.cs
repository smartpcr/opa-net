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

    // Story harness:IMPLEMENT-E2E-USING- Stage 5.7 (D-28 (3)): OpaNet.E2E.Tests runs, opted in, only in the e2e job.
    private const string E2EJob = "e2e";
    private const string E2EProject = "tests/OpaNet.E2E.Tests/OpaNet.E2E.Tests.csproj";
    private const string E2EOptIn = "-p:OpaNetRunE2E=true";
    private const string E2EProperty = "OpaNetRunE2E";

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

    // Stage 5.7 (D-28 (3)): the e2e job gates and runs the opted-in E2E suite in one test step; the gate job never opts in.
    private static IReadOnlyList<string> E2EJobFindings(string yaml)
    {
        var findings = new List<string>();
        var gate = JobBlock(yaml, GateJob);
        if (gate is not null)
        {
            findings.AddRange(SplitSteps(string.Join('\n', gate))
                .Where(s => s.Code.Contains(E2EProperty, StringComparison.Ordinal))
                .Select(s => $"the '{GateJob}' job's step '{s.Name}' passes {E2EProperty} (rule: gate job runs no E2E)"));
        }

        var job = JobBlock(yaml, E2EJob);
        if (job is null)
        {
            findings.Insert(0, $"no '{E2EJob}' job (rule: e2e job exists)");
            return findings;
        }

        var header = job.TakeWhile(l => l.Trim() != "steps:").Select(l => l.Trim());
        if (header.Any(l => l.StartsWith("continue-on-error:", StringComparison.Ordinal)))
        {
            findings.Add($"the '{E2EJob}' job sets continue-on-error (rule: e2e gates)");
        }

        var tests = SplitSteps(string.Join('\n', job)).Where(s => s.Code.Contains("dotnet test", StringComparison.Ordinal)).ToList();
        if (tests.Count != 1)
        {
            findings.Add($"the '{E2EJob}' job must run exactly one 'dotnet test' step, found {tests.Count} (rule: e2e test step)");
            return findings;
        }

        foreach (var (required, rule) in new[] { (E2EProject, "e2e test step"), (E2EOptIn, "e2e test opts in"), ("--logger trx", "e2e test step") })
        {
            if (!tests[0].Code.Contains(required, StringComparison.Ordinal))
            {
                findings.Add($"the '{E2EJob}' job's step '{tests[0].Name}' lacks {required} (rule: {rule})");
            }
        }

        // A step-level continue-on-error or if: would let the job conclude success while the suite fails or never runs.
        foreach (var key in new[] { "continue-on-error:", "if:" })
        {
            if (tests[0].Lines.Select(l => l.Trim()).Where(l => !l.StartsWith('#')).Any(l => l.StartsWith(key, StringComparison.Ordinal)))
            {
                findings.Add($"the '{E2EJob}' job's step '{tests[0].Name}' sets {key.TrimEnd(':')} (rule: e2e gates)");
            }
        }

        return findings;
    }

    // Stage 5.7 step 7: every direct 'dotnet test' of the E2E project (the e2e-*.yml phase workflows included) passes
    // -p:OpaNetRunE2E=true on its command line; the opt-in target would otherwise skip the run and the step pass green.
    private static (int Runs, IReadOnlyList<string> Findings) DirectE2ERunFindings(string yaml)
    {
        var runs = 0;
        var findings = new List<string>();
        var lines = Normalize(yaml).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith('#'))
            {
                continue;
            }

            if (Regex.IsMatch(trimmed, "^" + E2EProperty + @"\s*:"))
            {
                findings.Add($"line {i + 1}: sets {E2EProperty} as an environment variable; pass {E2EOptIn} instead (rule: direct e2e run opts in)");
            }

            if (trimmed.Contains("dotnet test", StringComparison.Ordinal) && trimmed.Contains(E2EProject, StringComparison.Ordinal))
            {
                runs++;
                if (!trimmed.Contains(E2EOptIn, StringComparison.Ordinal))
                {
                    findings.Add($"line {i + 1}: lacks {E2EOptIn} (rule: direct e2e run opts in)");
                }
            }
        }

        return (runs, findings);
    }

    private static string Normalize(string yaml) => yaml.Replace("\r\n", "\n", StringComparison.Ordinal);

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
