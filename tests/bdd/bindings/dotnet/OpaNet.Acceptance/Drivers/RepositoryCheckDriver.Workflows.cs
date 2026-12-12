// -----------------------------------------------------------------------
// <copyright file="RepositoryCheckDriver.Workflows.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Text.RegularExpressions;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <content>The <c>workflowGuard</c> check.</content>
public sealed partial class RepositoryCheckDriver
{
    /// <summary>The folder of the workflows <c>workflowGuard</c> reads.</summary>
    public const string WorkflowsPath = ".github/workflows";

    /// <summary>The workflows <c>workflowGuard</c> requires when no <c>args.workflow</c> narrows it.</summary>
    public static readonly IReadOnlyList<string> RequiredWorkflows = ["build.yml", "release.yml"];

    // The args that describe one job (args.job, else build.yml's gate job).
    private static readonly string[] JobArgs = ["os", "configurations", "docker", "opaOnPath", "networkAfterRestore", "leg", "sdk", "artifact"];

    private static readonly Regex DockerUse = new(
        @"^\s*(?:services|container)\s*:|\buses:\s*docker/|\bdocker(?:-compose)?\s+[a-z]",
        RegexOptions.CultureInvariant | RegexOptions.Multiline);

    private static readonly Regex OpaUse = new(
        @"\bsetup-opa\b|openpolicyagent\.org|(?:^|[\s;&|(=""'])opa(?:\.exe)?(?=\s|$|[;&|)""'])",
        RegexOptions.CultureInvariant | RegexOptions.Multiline);

    private static readonly Regex ReRestore = new(@"\bdotnet\s+(?:build|test|pack|publish|run)\b", RegexOptions.CultureInvariant);

    private static readonly Regex Fetch = new(
        @"\bnpm\s+(?:ci|install|i)\b|\bcurl\b|\bwget\b|\bInvoke-(?:WebRequest|RestMethod)\b|\bgit\s+(?:clone|fetch|pull)\b|\bpip\s+install\b|\bInstall-Module\b",
        RegexOptions.CultureInvariant);

    private static readonly Regex PackageFetch = new(@"\bdotnet\s+(?:tool\s+install|add\s+package|restore)\b", RegexOptions.CultureInvariant);

    // workflowGuard: the WorkflowGuard rules over each workflow (or the one args.workflow names), build.yml and release.yml
    // required; the job args check args.job (default: build.yml's gate job) in the workflows that define it.
    private List<OrderedMap> WorkflowGuardCheck(StepReader step, OrderedMap args)
    {
        OnlyArgs(step, "workflowGuard", args, ["workflow", "job", .. JobArgs]);
        var directory = RepoPath.Resolve(this.root, WorkflowsPath);
        var present = Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "*.yml").Select(f => Path.GetFileName(f)).ToList()
            : [];
        var named = ArgText(step, args, "workflow");
        var job = ArgText(step, args, "job");
        var jobChecked = job is not null || JobArgs.Any(k => args.Value(k) is not null);
        var findings = new List<OrderedMap>();
        if (named is null && present.Count == 0)
        {
            findings.Add(Finding(("workflow", WorkflowsPath), ("message", "the folder holds no workflow (*.yml)")));
        }

        var names = named is not null ? [named] : present.Union(RequiredWorkflows, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var read = 0;
        var jobFound = false;
        foreach (var name in names)
        {
            var file = WorkflowsPath + "/" + name;
            var path = RepoPath.Resolve(this.root, file);
            if (!File.Exists(path))
            {
                findings.Add(Finding(("workflow", file), ("message", "the workflow is missing")));
                continue;
            }

            read++;
            var text = File.ReadAllText(path);
            var messages = new List<string>(WorkflowGuard.CaptureBaselinesFindings(text));
            messages.AddRange(WorkflowGuard.DirectE2ERunFindings(text).Findings);
            if (name is "build.yml" or "release.yml")
            {
                messages.AddRange(WorkflowGuard.PublishGateFindings(text));
                messages.AddRange(WorkflowGuard.PackSetFindings(text));
            }

            if (name == "build.yml")
            {
                messages.AddRange(WorkflowGuard.GateIdentityFindings(text));
                messages.AddRange(WorkflowGuard.E2EJobFindings(text));
                messages.AddRange(WorkflowGuard.AcceptanceProcessFindings(text));
            }
            else
            {
                // build.yml's AcceptanceProcessFindings already report the override outside its job.
                messages.AddRange(WorkflowGuard.AcceptanceProcessVariableFindings(text));
            }

            // Without args.job and args.workflow the job args describe build.yml's gate job.
            if (jobChecked && (job is not null || named is not null || name == "build.yml")
                && WorkflowGuard.JobBlock(text, job ?? WorkflowGuard.GateJob) is { } block)
            {
                jobFound = true;
                messages.AddRange(JobFindings(step, args, job ?? WorkflowGuard.GateJob, block));
            }

            findings.AddRange(messages.Select(m => Finding(("workflow", file), ("message", m))));
        }

        if (jobChecked && !jobFound && read > 0)
        {
            var where = named is not null ? named : job is not null ? "any workflow" : "build.yml";
            findings.Add(Finding(("workflow", named is null ? WorkflowsPath : WorkflowsPath + "/" + named), ("job", job ?? WorkflowGuard.GateJob), ("message", $"{where} defines no job '{job ?? WorkflowGuard.GateJob}'")));
        }

        return findings;
    }

    private static IEnumerable<string> JobFindings(StepReader step, OrderedMap args, string job, List<string> block)
    {
        var lines = block.Where(l => !l.TrimStart().StartsWith('#')).ToList();
        var code = string.Join('\n', lines);
        IReadOnlyList<string> Axis(string key) => lines.Select(l => l.Trim())
            .FirstOrDefault(l => l.StartsWith(key + ":", StringComparison.Ordinal)) is { } line
                ? line[(key.Length + 1)..].Trim().Trim('[', ']').Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : [];

        if (ArgText(step, args, "os") is { } os && !Axis("os").Contains(os, StringComparer.Ordinal))
        {
            yield return $"the '{job}' matrix has no os '{os}' (rule: leg)";
        }

        foreach (var configuration in (ArgList(step, args, "configurations") ?? []).Where(c => !Axis("configuration").Contains(c, StringComparer.Ordinal)))
        {
            yield return $"the '{job}' matrix has no configuration '{configuration}' (rule: leg)";
        }

        if (ArgText(step, args, "leg") is { } leg && !Regex.IsMatch(code, @"(?<![\w.-])" + Regex.Escape(leg) + @"(?![\w.-])", RegexOptions.CultureInvariant))
        {
            yield return $"the '{job}' job has no leg '{leg}' (rule: leg)";
        }

        if (ArgText(step, args, "sdk") is { } sdk
            && !Regex.IsMatch(code, @"^\s*global-json-file:\s*['""]?(?:\./)?" + Regex.Escape(sdk) + @"['""]?\s*$", RegexOptions.CultureInvariant | RegexOptions.Multiline))
        {
            yield return $"the '{job}' job does not pin the SDK with global-json-file: {sdk} (rule: sdk)";
        }

        if (ArgText(step, args, "artifact") is { } artifact
            && !WorkflowGuard.SplitSteps(code).Any(s => s.Code.Contains("actions/upload-artifact", StringComparison.Ordinal)
                && Regex.IsMatch(s.Code, @"^\s*name:\s*['""]?" + Regex.Escape(artifact) + @"['""]?\s*$", RegexOptions.CultureInvariant | RegexOptions.Multiline)))
        {
            yield return $"the '{job}' job uploads no artifact '{artifact}' (rule: artifact)";
        }

        if (ArgBool(step, args, "docker") is { } docker && DockerUse.IsMatch(code) != docker)
        {
            yield return docker ? $"the '{job}' job uses no docker (rule: docker)" : $"the '{job}' job uses docker (rule: docker)";
        }

        if (ArgBool(step, args, "opaOnPath") is { } opa && OpaUse.IsMatch(code) != opa)
        {
            yield return opa ? $"the '{job}' job puts no opa on PATH (rule: opaOnPath)" : $"the '{job}' job installs or runs opa (rule: opaOnPath)";
        }

        if (ArgBool(step, args, "networkAfterRestore") == false)
        {
            foreach (var message in NetworkAfterRestore(job, code))
            {
                yield return message;
            }
        }
    }

    // The test run, from the dotnet restore step through the last dotnet test step, fetches nothing: no second restore
    // (each dotnet command carries --no-restore or --no-build), no package from a remote source and no download.
    private static IEnumerable<string> NetworkAfterRestore(string job, string code)
    {
        var steps = WorkflowGuard.SplitSteps(code).ToList();
        var restore = steps.FindIndex(s => s.Code.Contains("dotnet restore", StringComparison.Ordinal));
        if (restore < 0)
        {
            yield return $"the '{job}' job has no dotnet restore step (rule: networkAfterRestore)";
            yield break;
        }

        var lastTest = steps.FindLastIndex(s => Regex.IsMatch(s.Code, @"\bdotnet\s+test\b", RegexOptions.CultureInvariant));
        for (var i = restore + 1; i <= Math.Max(lastTest, restore); i++)
        {
            foreach (var command in Regex.Replace(steps[i].Code, @"\\[ \t]*\n", " ").Split('\n').Select(l => l.Trim()))
            {
                var local = command.Contains("--configfile", StringComparison.Ordinal) || command.Contains("--add-source", StringComparison.Ordinal);
                if ((ReRestore.IsMatch(command) && !command.Contains("--no-restore", StringComparison.Ordinal) && !command.Contains("--no-build", StringComparison.Ordinal))
                    || Fetch.IsMatch(command)
                    || (PackageFetch.IsMatch(command) && !local))
                {
                    yield return $"step '{steps[i].Name}' of the '{job}' job reaches the network after the restore: {command} (rule: networkAfterRestore)";
                }
            }
        }
    }

    private static bool? ArgBool(StepReader step, OrderedMap args, string name) => args.Value(name) switch
    {
        null => null,
        bool value => value,
        var other => throw step.Fail($"args.{name} must be true or false, not {other}"),
    };
}
