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

    /// <summary>The job that runs the <c>ci-only</c> acceptance selection and harness unit tests (Stage 6.8).</summary>
    public const string AcceptanceProcessJob = "acceptance-process";

    /// <summary>The variable only <see cref="AcceptanceProcessJob"/> sets, to <c>1</c> (<c>CiOnlyFilterCanaryTests</c>).</summary>
    public const string AcceptanceProcessVariable = "OPANET_ACCEPTANCE_PROCESS";

    /// <summary>The wrapper that runs and verifies the <c>ci-only</c> selection by identity (Stage 6.7).</summary>
    public const string CiOnlySelectionCommand = "scripts/run-acceptance-selection.ps1 -Selection ci-only";

    /// <summary>The configuration <see cref="AcceptanceProcessJob"/> runs the selection in (D-40).</summary>
    public const string CiOnlySelectionConfiguration = "-Configuration Release";

    /// <summary>The generated acceptance test project, run in <see cref="AcceptanceProcessJob"/> only through the wrapper.</summary>
    public const string AcceptanceMsTestProject = "OpaNet.Acceptance.MsTest";

    /// <summary>The harness unit test project.</summary>
    public const string AcceptanceUnitTestProject = "OpaNet.Acceptance.UnitTest";

    /// <summary>The exact command-line filter of the <c>ci-only</c> harness unit test step.</summary>
    public const string CiOnlyUnitFilter = "TestCategory=ci-only";

    /// <summary>The results folder of the <c>ci-only</c> harness unit test step.</summary>
    public const string CiOnlyUnitResults = "--results-directory TestResults/ci-only-unit";

    /// <summary>Gets the runners <see cref="AcceptanceProcessJob"/> runs on.</summary>
    public static IReadOnlyList<string> AcceptanceProcessOses { get; } = ["ubuntu-latest", "windows-latest"];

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

    /// <summary>
    /// Every job that packs (the whole text when it names no <c>jobs:</c>) runs one step that packs exactly
    /// <see cref="PackageIds"/> and one <c>verify-packages.ps1</c> step that expects exactly that set; some job packs.
    /// </summary>
    /// <param name="yaml">The workflow text.</param>
    /// <returns>The violations.</returns>
    public static IReadOnlyList<string> PackSetFindings(string yaml)
    {
        var scopes = JobNames(yaml).Select(n => (Job: (string?)n, Steps: SplitSteps(string.Join('\n', JobBlock(yaml, n)!)).ToList())).ToList();
        if (scopes.Count == 0)
        {
            scopes.Add((null, SplitSteps(yaml).ToList()));
        }

        var packing = scopes.Where(s => s.Steps.Any(IsPackStep)).ToList();
        if (packing.Count == 0)
        {
            return ["0 steps run 'dotnet pack'; expected exactly one (rule: pack set)"];
        }

        return packing.SelectMany(s => ScopePackSetFindings(s.Job, s.Steps)).ToList();
    }

    /// <summary>
    /// The <see cref="AcceptanceProcessJob"/> rules (Stage 6.8): the job exists on both <see cref="AcceptanceProcessOses"/>,
    /// sets <see cref="AcceptanceProcessVariable"/> in its env, packs the same list as the <see cref="GateJob"/> pack step
    /// and installs the packed tool offline, checking it with <c>opanet eval "1 + 1" --format json</c> and never with a
    /// version flag (D-43 (b)), runs <see cref="CiOnlySelectionCommand"/> once and never a direct
    /// <c>dotnet test</c> of <see cref="AcceptanceMsTestProject"/>, then runs <see cref="AcceptanceUnitTestProject"/> with
    /// the filter exactly <see cref="CiOnlyUnitFilter"/>; nothing in it sets continue-on-error; and no other job sets the
    /// variable (<see cref="AcceptanceProcessVariableFindings"/>).
    /// </summary>
    /// <param name="yaml">The workflow text.</param>
    /// <returns>The violations, each naming its rule.</returns>
    public static IReadOnlyList<string> AcceptanceProcessFindings(string yaml)
    {
        var findings = new List<string>(AcceptanceProcessVariableFindings(yaml));
        var job = JobBlock(yaml, AcceptanceProcessJob);
        if (job is null)
        {
            findings.Insert(0, $"no '{AcceptanceProcessJob}' job (rule: acceptance-process job exists)");
            return findings;
        }

        var name = AcceptanceProcessJob;
        var code = job.Where(l => !l.TrimStart().StartsWith('#')).Select(l => l.Trim()).ToList();
        var header = code.TakeWhile(l => l != "steps:").ToList();
        var oses = header.FirstOrDefault(l => l.StartsWith("os:", StringComparison.Ordinal)) is { } axis
            ? axis["os:".Length..].Trim().Trim('[', ']').Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
        findings.AddRange(AcceptanceProcessOses.Where(os => !oses.Contains(os, StringComparer.Ordinal))
            .Select(os => $"the '{name}' matrix has no os '{os}' (rule: acceptance-process legs)"));

        if (!header.Any(l => Regex.IsMatch(l, "^" + AcceptanceProcessVariable + @":\s*(?:'1'|""1""|1)$")))
        {
            findings.Add($"the '{name}' job does not set {AcceptanceProcessVariable}: '1' in its env (rule: process override)");
        }

        if (code.Any(l => l.StartsWith("continue-on-error:", StringComparison.Ordinal)))
        {
            findings.Add($"the '{name}' job sets continue-on-error (rule: acceptance-process gates)");
        }

        var steps = SplitSteps(string.Join('\n', job)).ToList();
        string Command(WorkflowStep step) => Regex.Replace(step.Code, @"\\[ \t]*\n", " ");

        var selection = steps.FindAll(s => s.Code.Contains(CiOnlySelectionCommand, StringComparison.Ordinal));
        if (selection.Count != 1)
        {
            findings.Add($"the '{name}' job must run 'pwsh {CiOnlySelectionCommand} {CiOnlySelectionConfiguration}' in exactly one step, found {selection.Count} (rule: ci-only selection)");
        }
        else if (!selection[0].Code.Contains(CiOnlySelectionConfiguration, StringComparison.Ordinal))
        {
            findings.Add($"the '{name}' job's step '{selection[0].Name}' runs {CiOnlySelectionCommand} without {CiOnlySelectionConfiguration} (rule: ci-only selection)");
        }

        foreach (var step in steps.Where(s => Command(s).Split('\n').Any(l => IsTestOf(l, AcceptanceMsTestProject))))
        {
            findings.Add($"the '{name}' job's step '{step.Name}' runs 'dotnet test' of {AcceptanceMsTestProject} directly; run 'pwsh {CiOnlySelectionCommand}' instead (rule: ci-only selection)");
        }

        var units = steps.FindAll(s => Command(s).Split('\n').Any(l => IsTestOf(l, AcceptanceUnitTestProject)));
        if (units.Count != 1)
        {
            findings.Add($"the '{name}' job must run 'dotnet test' of {AcceptanceUnitTestProject} in exactly one step, found {units.Count} (rule: ci-only unit tests)");
        }
        else
        {
            var unit = Command(units[0]).Split('\n').First(l => IsTestOf(l, AcceptanceUnitTestProject));
            var filters = Regex.Matches(unit, @"--filter\s+(?:""(?<f>[^""]*)""|'(?<f>[^']*)'|(?<f>\S+))").Select(m => m.Groups["f"].Value).ToList();
            if (filters.Count != 1 || filters[0] != CiOnlyUnitFilter)
            {
                findings.Add($"the '{name}' job's step '{units[0].Name}' filters [{string.Join(", ", filters)}]; the filter must be exactly \"{CiOnlyUnitFilter}\" (rule: ci-only unit tests)");
            }

            foreach (var required in new[] { "--logger trx", CiOnlyUnitResults })
            {
                if (!unit.Contains(required, StringComparison.Ordinal))
                {
                    findings.Add($"the '{name}' job's step '{units[0].Name}' lacks {required} (rule: ci-only unit tests)");
                }
            }

            if (selection.Count == 1 && steps.IndexOf(units[0]) < steps.IndexOf(selection[0]))
            {
                findings.Add($"the '{name}' job runs '{units[0].Name}' before '{selection[0].Name}' (rule: ci-only unit tests)");
            }
        }

        var gate = JobBlock(yaml, GateJob) is { } gateJob ? SplitSteps(string.Join('\n', gateJob)).Where(IsPackStep).ToList() : [];
        var packs = steps.FindAll(IsPackStep);
        if (packs.Count == 0)
        {
            findings.Add($"the '{name}' job packs nothing; it must pack ./packages as the '{GateJob}' Release/ubuntu leg does (rule: acceptance-process pack set)");
        }
        else if (gate.Count == 1 && packs.Count == 1 && !PackedIds(packs[0].Code).SequenceEqual(PackedIds(gate[0].Code), StringComparer.Ordinal))
        {
            findings.Add($"the '{name}' job packs [{string.Join(", ", PackedIds(packs[0].Code))}]; the '{GateJob}' pack step packs [{string.Join(", ", PackedIds(gate[0].Code))}] (rule: acceptance-process pack set)");
        }

        if (!steps.Any(s => s.Code.Split('\n').Any(l => Regex.IsMatch(l, @"\bdotnet\s+tool\s+install\s+OpaNet\.Cli\b.*\s--configfile\s"))))
        {
            findings.Add($"the '{name}' job does not install the packed OpaNet.Cli offline (dotnet tool install OpaNet.Cli ... --configfile) (rule: acceptance-process tool smoke)");
        }

        // D-43 (b): the installed tool is checked with the eval of 1 + 1, never with a version flag or verb the CLI lacks.
        if (!code.Any(l => Regex.IsMatch(l, @"\beval\s+(['""])1 \+ 1\1\s+--format\s+json\b"))
            || !code.Any(l => l.Contains(".result[0].expressions[0].value", StringComparison.Ordinal) && Regex.IsMatch(l, @"\b2\b")))
        {
            findings.Add($"the '{name}' job does not run the installed opanet eval \"1 + 1\" --format json and check .result[0].expressions[0].value is 2 (rule: acceptance-process tool smoke, D-43 (b))");
        }

        foreach (var line in code.Where(l => Regex.IsMatch(l, @"(?:\bopanet(?:\.exe)?|\$opanet)['""]?\s+(?:--version|version)\b")))
        {
            findings.Add($"the '{name}' job runs opanet's version, which the CLI does not support: {line} (rule: acceptance-process tool smoke, D-43 (b))");
        }

        return findings;
    }

    /// <summary>No line outside the <see cref="AcceptanceProcessJob"/> job sets <see cref="AcceptanceProcessVariable"/>; comment lines are ignored.</summary>
    /// <param name="yaml">The workflow text.</param>
    /// <returns>One <c>line N: text</c> finding per violation.</returns>
    public static IReadOnlyList<string> AcceptanceProcessVariableFindings(string yaml)
    {
        var lines = Normalize(yaml).Split('\n');
        var (start, end) = JobLineRange(lines, AcceptanceProcessJob) ?? (-1, -1);
        return lines
            .Select((line, i) => (Line: line, Index: i))
            .Where(l => l.Index < start || l.Index >= end)
            .Where(l => !l.Line.TrimStart().StartsWith('#'))
            .Where(l => Regex.IsMatch(l.Line, AcceptanceProcessVariable + @"\s*[:=]"))
            .Select(l => $"line {l.Index + 1}: sets {AcceptanceProcessVariable} outside the '{AcceptanceProcessJob}' job: {l.Line.Trim()} (rule: process override)")
            .ToList();
    }

    /// <summary>The names of the jobs under the top-level <c>jobs:</c> key, in order.</summary>
    /// <param name="yaml">The workflow text.</param>
    /// <returns>The job names; empty when the text has no <c>jobs:</c> block.</returns>
    public static IReadOnlyList<string> JobNames(string yaml)
    {
        var lines = Normalize(yaml).Split('\n');
        var start = Array.FindIndex(lines, l => l.TrimEnd() == "jobs:");
        var names = new List<string>();
        if (start < 0)
        {
            return names;
        }

        int? indent = null;
        for (var i = start + 1; i < lines.Length; i++)
        {
            var trimmed = lines[i].TrimStart();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            var depth = lines[i].Length - trimmed.Length;
            if (depth == 0)
            {
                break;
            }

            indent ??= depth;
            if (depth == indent && Regex.Match(trimmed, @"^(?<name>[A-Za-z0-9_-]+):\s*$") is { Success: true } key)
            {
                names.Add(key.Groups["name"].Value);
            }
        }

        return names;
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
        return JobLineRange(lines, name) is var (start, end) ? lines[start..end].ToList() : null;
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

    // The lines after job <name>'s key line, up to the next line indented no deeper than that key: [start, end).
    private static (int Start, int End)? JobLineRange(string[] lines, string name)
    {
        var key = Array.FindIndex(lines, l => l.Trim() == name + ":");
        if (key < 0)
        {
            return null;
        }

        var indent = lines[key].Length - lines[key].TrimStart().Length;
        var end = key + 1;
        for (; end < lines.Length; end++)
        {
            var trimmed = lines[end].TrimStart();
            if (trimmed.Length > 0 && !trimmed.StartsWith('#') && lines[end].Length - trimmed.Length <= indent)
            {
                break;
            }
        }

        return (key + 1, end);
    }

    private static bool IsPackStep(WorkflowStep step) => step.Code.Contains("dotnet pack", StringComparison.Ordinal);

    private static bool IsTestOf(string line, string project) =>
        Regex.IsMatch(line, @"\bdotnet\s+test\b") && line.Contains(project, StringComparison.Ordinal);

    private static IEnumerable<string> ScopePackSetFindings(string? job, List<WorkflowStep> steps)
    {
        var where = job is null ? string.Empty : $"the '{job}' job: ";
        var packSteps = steps.FindAll(IsPackStep);
        if (packSteps.Count != 1)
        {
            yield return $"{where}{packSteps.Count} steps run 'dotnet pack'; expected exactly one (rule: pack set)";
            yield break;
        }

        var packed = PackedIds(packSteps[0].Code);
        if (!SameSet(packed, PackageIds))
        {
            yield return $"{where}the pack step packs [{string.Join(", ", packed)}]; expected [{string.Join(", ", PackageIds)}] (rule: pack set)";
        }

        var verify = steps.FindAll(s => s.Code.Contains("scripts/verify-packages.ps1", StringComparison.Ordinal));
        if (verify.Count != 1)
        {
            yield return $"{where}{verify.Count} steps run scripts/verify-packages.ps1; expected exactly one (rule: pack set)";
            yield break;
        }

        var expected = VerifiedIds(verify[0].Code);
        if (!SameSet(expected, PackageIds))
        {
            yield return $"{where}verify-packages.ps1 expects [{string.Join(", ", expected)}]; expected [{string.Join(", ", PackageIds)}] (rule: pack set)";
        }
    }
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
