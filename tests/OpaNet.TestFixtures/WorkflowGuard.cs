// -----------------------------------------------------------------------
// <copyright file="WorkflowGuard.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures;

using System.Text.RegularExpressions;

/// <summary>
/// The workflow rules <c>WorkflowGuardTests</c> asserts and <c>repo.check check: workflowGuard</c> reports (story
/// harness:IMPLEMENT-E2E-USING- Stage 6.6): pure functions over workflow text, read as plain lines (no YAML parser).
/// Each returns one message per violation; empty means the workflow keeps the rule.
/// </summary>
public static class WorkflowGuard
{
    /// <summary>The command that pushes NuGet packages.</summary>
    public const string PushCommand = "dotnet nuget push";

    /// <summary>The condition every push step must carry.</summary>
    public const string PublishGate = "vars.OPANET_PUBLISH_ENABLED == 'true'";

    /// <summary>The gate job (Stage 1.6, architecture 2.13, HC-6).</summary>
    public const string GateJob = "build-and-test";

    /// <summary>The env entry the gate test step must set.</summary>
    public const string JournalEnvironment = "OPANET_ACCEPTANCE_JOURNAL: TestResults/acceptance-executed.jsonl";

    /// <summary>The identity check that must follow the gate test step.</summary>
    public const string VerifyCommand = "pwsh scripts/verify-acceptance-run.ps1 -ResultsDirectory TestResults";

    /// <summary>Baselines are captured on a workstation only (architecture 9.5); no workflow may switch capture on.</summary>
    public const string CaptureBaselinesVariable = "OPANET_CAPTURE_BASELINES";

    /// <summary>The job that runs the opted-in E2E suite (Stage 5.7, D-28 (3)).</summary>
    public const string E2EJob = "e2e";

    /// <summary>The E2E project.</summary>
    public const string E2EProject = "tests/OpaNet.E2E.Tests/OpaNet.E2E.Tests.csproj";

    /// <summary>The command-line opt-in of the E2E project.</summary>
    public const string E2EOptIn = "-p:OpaNetRunE2E=true";

    /// <summary>The MSBuild property of the E2E opt-in.</summary>
    public const string E2EProperty = "OpaNetRunE2E";

    /// <summary>Gets every packable library plus the <c>OpaNet.Cli</c> tool package (architecture.md 1.2).</summary>
    public static IReadOnlyList<string> PackageIds { get; } =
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

    /// <summary>The gate job runs one TRX-logging, journaling test step followed by the identity check (HC-6).</summary>
    /// <param name="yaml">The workflow text.</param>
    /// <returns>The violations.</returns>
    public static IReadOnlyList<string> GateIdentityFindings(string yaml)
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

    /// <summary>No workflow sets <see cref="CaptureBaselinesVariable"/>; comment lines are ignored.</summary>
    /// <param name="yaml">The workflow text.</param>
    /// <returns>One <c>line N: text</c> per violation.</returns>
    public static IReadOnlyList<string> CaptureBaselinesFindings(string yaml) =>
        Normalize(yaml).Split('\n')
            .Select((line, i) => (Line: line, Number: i + 1))
            .Where(l => !l.Line.TrimStart().StartsWith('#'))
            .Where(l => Regex.IsMatch(l.Line, CaptureBaselinesVariable + @"\s*[:=]"))
            .Select(l => $"line {l.Number}: {l.Line.Trim()}")
            .ToList();

    /// <summary>The e2e job gates and runs the opted-in E2E suite in one test step; the gate job never opts in.</summary>
    /// <param name="yaml">The workflow text.</param>
    /// <returns>The violations, each naming its rule.</returns>
    public static IReadOnlyList<string> E2EJobFindings(string yaml)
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

    /// <summary>
    /// Every direct <c>dotnet test</c> of the E2E project (the <c>e2e-*.yml</c> phase workflows included) passes
    /// <see cref="E2EOptIn"/> on its command line (Stage 5.7 step 7); the opt-in target would otherwise skip the run.
    /// </summary>
    /// <param name="yaml">The workflow text.</param>
    /// <returns>The number of direct runs and the violations.</returns>
    public static (int Runs, IReadOnlyList<string> Findings) DirectE2ERunFindings(string yaml)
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

    /// <summary>The workflow has a step running <see cref="PushCommand"/>, and each such step is gated on <see cref="PublishGate"/>.</summary>
    /// <param name="yaml">The workflow text.</param>
    /// <returns>The violations.</returns>
    public static IReadOnlyList<string> PublishGateFindings(string yaml)
    {
        var pushSteps = SplitSteps(yaml).Where(s => s.Body.Contains(PushCommand, StringComparison.Ordinal)).ToList();
        if (pushSteps.Count == 0)
        {
            return [$"no step runs '{PushCommand}' (rule: publish gate)"];
        }

        var findings = new List<string>();
        foreach (var step in pushSteps)
        {
            var condition = step.Lines.Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("if:", StringComparison.Ordinal));
            if (condition is null || !condition.Contains(PublishGate, StringComparison.Ordinal))
            {
                findings.Add($"step '{step.Name}' pushes packages without 'if: {PublishGate}' (rule: publish gate)");
            }
        }

        return findings;
    }

    /// <summary>One step packs exactly <see cref="PackageIds"/>, and one <c>verify-packages.ps1</c> step expects exactly that set.</summary>
    /// <param name="yaml">The workflow text.</param>
    /// <returns>The violations.</returns>
    public static IReadOnlyList<string> PackSetFindings(string yaml)
    {
        var steps = SplitSteps(yaml).ToList();
        var packSteps = steps.Where(s => s.Body.Contains("dotnet pack", StringComparison.Ordinal)).ToList();
        if (packSteps.Count != 1)
        {
            return [$"{packSteps.Count} steps run 'dotnet pack'; expected exactly one (rule: pack set)"];
        }

        var findings = new List<string>();
        var packed = PackedIds(packSteps[0].Body);
        if (!SameSet(packed, PackageIds))
        {
            findings.Add($"the pack step packs [{string.Join(", ", packed)}]; expected [{string.Join(", ", PackageIds)}] (rule: pack set)");
        }

        var verify = steps.Where(s => s.Body.Contains("scripts/verify-packages.ps1", StringComparison.Ordinal)).ToList();
        if (verify.Count != 1)
        {
            findings.Add($"{verify.Count} steps run scripts/verify-packages.ps1; expected exactly one (rule: pack set)");
            return findings;
        }

        var expected = VerifiedIds(verify[0].Body);
        if (!SameSet(expected, PackageIds))
        {
            findings.Add($"verify-packages.ps1 expects [{string.Join(", ", expected)}]; expected [{string.Join(", ", PackageIds)}] (rule: pack set)");
        }

        return findings;
    }

    /// <summary>The ids of the <c>src/&lt;id&gt;/&lt;id&gt;.csproj</c> projects a pack step names.</summary>
    /// <param name="body">The step text.</param>
    /// <returns>The ids, in order.</returns>
    public static IReadOnlyList<string> PackedIds(string body) =>
        Regex.Matches(body, @"src/(?<id>[A-Za-z.]+)/\k<id>\.csproj").Select(m => m.Groups["id"].Value).ToList();

    /// <summary>The ids a <c>verify-packages.ps1 -ExpectedPackageId a,b</c> step names.</summary>
    /// <param name="body">The step text.</param>
    /// <returns>The ids, in order.</returns>
    public static IReadOnlyList<string> VerifiedIds(string body) =>
        Regex.Match(body, @"-ExpectedPackageId\s+(?<ids>[A-Za-z.,]+)").Groups["ids"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Normalizes line endings to <c>\n</c>.</summary>
    /// <param name="yaml">The text.</param>
    /// <returns>The normalized text.</returns>
    public static string Normalize(string yaml) => yaml.Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>The lines of job <paramref name="name"/>: its key line up to the next line indented no deeper than that key.</summary>
    /// <param name="yaml">The workflow text.</param>
    /// <param name="name">The job name.</param>
    /// <returns>The lines after the key, or <see langword="null"/> when there is no such job.</returns>
    public static List<string>? JobBlock(string yaml, string name)
    {
        var lines = Normalize(yaml).Split('\n');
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

    /// <summary>Splits workflow text into steps, one per <c>- name:</c> entry.</summary>
    /// <param name="yaml">The workflow (or job) text.</param>
    /// <returns>The steps, in order.</returns>
    public static IEnumerable<WorkflowStep> SplitSteps(string yaml)
    {
        WorkflowStep? current = null;
        foreach (var line in Normalize(yaml).Split('\n'))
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

    private static bool SameSet(IReadOnlyList<string> actual, IReadOnlyList<string> expected) =>
        actual.Count == expected.Count && actual.Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal), StringComparer.Ordinal);
}

/// <summary>One workflow step: the lines from its <c>- name:</c> entry to the next one.</summary>
/// <param name="name">The step name.</param>
public sealed class WorkflowStep(string name)
{
    /// <summary>Gets the step name.</summary>
    public string Name { get; } = name;

    /// <summary>Gets the step's lines.</summary>
    public List<string> Lines { get; } = [];

    /// <summary>Gets the step text.</summary>
    public string Body => string.Join('\n', this.Lines);

    /// <summary>Gets the step without its comment lines, so a comment that mentions a command does not count as running it.</summary>
    public string Code => string.Join('\n', this.Lines.Where(l => !l.TrimStart().StartsWith('#')));
}
