// -----------------------------------------------------------------------
// <copyright file="acceptance-process-ci-jobSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.packed_tool_fuzz_and_repository_actions_h5;

using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>acceptance-process-ci-job.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Packed Tool
/// Fuzz and Repository Actions H5", Stage 6.8 Acceptance Process CI Job). The <see cref="WorkflowGuard"/> rules run in
/// this process over the checked-out <c>.github/workflows/build.yml</c>; the WorkflowGuardTests methods run in-process
/// from the built <c>OpaNet.Syntax.Tests.dll</c> of this configuration, each data row included. The job's committed pack,
/// verify and install steps run as child processes in a <see cref="TempDirFixture"/> workspace, and its ci-only
/// selection step runs the real wrapper on this checkout with a pull_request event set on the child's environment only.
/// Nothing is skipped: a missing <c>pwsh</c>, <c>dotnet</c> or build output fails.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class AcceptanceProcessCiJobSteps
{
    private const string FeatureTitle = "packed_tool_fuzz_and_repository_actions_h5_acceptance_process_ci_job";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string SyntaxTestsProject = "OpaNet.Syntax.Tests";
    private const string CiOnlyResults = "TestResults/ci-only";
    private const string ExpectedFile = "acceptance-expected.json";
    private const string JournalFile = "acceptance-executed.jsonl";
    private const string AcceptanceDll = "OpaNet.Acceptance.MsTest.dll";
    private const string ToolLog = "artifacts/acceptance-process-logs/opanet-tool.log";
    private static readonly string[] GitHubVariables = ["GITHUB_EVENT_NAME", "GITHUB_EVENT_PATH", "GITHUB_SHA", "GITHUB_WORKSPACE", "RUNNER_TEMP"];
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(10);
    private static readonly Lazy<Assembly> SyntaxTests = new(LoadSyntaxTests);

    private readonly IReqnrollOutputHelper output;
    private readonly List<IDisposable> disposables = [];
    private readonly Dictionary<string, string?> ownEnvironment = GitHubVariables.ToDictionary(v => v, Environment.GetEnvironmentVariable, StringComparer.Ordinal);
    private readonly List<GuardRun> guardRuns = [];
    private readonly Dictionary<string, WorkflowStep> steps = new(StringComparer.Ordinal);

    private string? yaml;
    private string? trackedStatus;
    private string? selectionCommand;
    private string? mutated;
    private IReadOnlyList<string>? originalFindings;
    private IReadOnlyList<string>? mutatedFindings;
    private string? workspace;
    private ProcessRun? verifyRun;
    private ProcessRun? installRun;
    private string? prHead;
    private string? mergeSha;
    private string? eventPath;
    private ProcessRun? wrapperRun;
    private JsonObject? manifest;

    public AcceptanceProcessCiJobSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private static string RepoRoot { get; } = FindRepoRoot();

    private static string BuildConfiguration { get; } =
        typeof(AcceptanceProcessCiJobSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
            ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static string TargetFramework { get; } = new DirectoryInfo(AppContext.BaseDirectory).Name;

    [AfterScenario]
    public void Cleanup()
    {
        foreach (var disposable in this.disposables)
        {
            disposable.Dispose();
        }
    }

    // ---------------- Shared: the checked-out workflow and WorkflowGuardTests ----------------

    [Given("the checked-out {string} text in memory")]
    public void GivenTheCheckedOutWorkflow(string path)
    {
        this.trackedStatus = TrackedStatus();
        this.yaml = WorkflowGuard.Normalize(File.ReadAllText(RepoPath(path)));
        WorkflowGuard.JobNames(this.yaml).Should().Contain(WorkflowGuard.AcceptanceProcessJob);
    }

    [Given("the {string} text embedded in the built {string} assembly equals it")]
    public void GivenTheEmbeddedWorkflowEqualsIt(string resource, string project)
    {
        project.Should().Be(SyntaxTestsProject);
        using var stream = SyntaxTests.Value.GetManifestResourceStream(resource);
        stream.Should().NotBeNull("{0} embeds {1}", project, resource);
        var embedded = WorkflowGuard.Normalize(new StreamReader(stream!).ReadToEnd());
        embedded.Should().Be(this.yaml, "the WorkflowGuardTests methods must check the checked-out build.yml, so {0} is rebuilt from this checkout", project);
    }

    [When("WorkflowGuardTests runs in-process from that assembly:")]
    public void WhenWorkflowGuardTestsRuns(DataTable table)
    {
        foreach (var row in table.Rows)
        {
            this.guardRuns.Add(RunGuardMethod(row["method"]));
        }
    }

    [Then("every listed method passes, each data row included")]
    public void ThenEveryListedMethodPasses()
    {
        this.guardRuns.Should().NotBeEmpty();
        foreach (var run in this.guardRuns)
        {
            this.output.WriteLine($"{run.Method}: {run.Cases} case(s), {run.Failures.Count} failed");
            run.Cases.Should().BeGreaterThan(0, run.Method);
            run.Failures.Should().BeEmpty(run.Method);
        }
    }

    [Then("the checkout's tracked files are unchanged")]
    public void ThenTrackedFilesAreUnchanged() =>
        TrackedStatus().Should().Be(this.trackedStatus, "the workflow rules read the working tree and never write it");

    // ---------------- Scenario: Workflow rule rejects a direct MsTest run ----------------

    [Given("the {string} job's {string} step runs {string}")]
    public void GivenTheJobStepRuns(string job, string step, string command)
    {
        var found = JobSteps(this.yaml!, job).Should().ContainSingle(s => s.Name == step).Subject;
        found.Code.Should().Contain("run: " + command);
        this.selectionCommand = command;
    }

    [When("that step's run line is replaced in memory by {string}")]
    public void WhenTheRunLineIsReplaced(string replacement)
    {
        var original = "run: " + this.selectionCommand;
        Regex.Matches(this.yaml!, Regex.Escape(original)).Should().ContainSingle("the run line occurs once in build.yml");
        this.mutated = this.yaml!.Replace(original, "run: " + replacement, StringComparison.Ordinal);
        this.mutated.Should().NotBe(this.yaml);
    }

    [When("the WorkflowGuard acceptance-process rule evaluates the original and the mutated text")]
    public void WhenTheRuleEvaluates()
    {
        this.originalFindings = WorkflowGuard.AcceptanceProcessFindings(this.yaml!);
        this.mutatedFindings = WorkflowGuard.AcceptanceProcessFindings(this.mutated!);
        foreach (var finding in this.mutatedFindings)
        {
            this.output.WriteLine("finding: " + finding);
        }
    }

    [Then("the original text has no finding")]
    public void ThenTheOriginalHasNoFinding() => this.originalFindings.Should().BeEmpty();

    [Then("the mutated text has exactly {int} findings, each naming {string} and {string}")]
    public void ThenTheMutatedTextHasFindings(int count, string wrapper, string rule) =>
        this.mutatedFindings.Should().HaveCount(count)
            .And.OnlyContain(f => f.Contains(wrapper, StringComparison.Ordinal) && f.Contains(rule, StringComparison.Ordinal));

    [Then("one finding says the step {string} runs {string}")]
    public void ThenOneFindingNamesTheStep(string step, string fragment) =>
        this.mutatedFindings.Should().ContainSingle(f => f.Contains($"step '{step}' runs {fragment}", StringComparison.Ordinal));

    [Then("the other finding says the job must run the wrapper {string}")]
    public void ThenTheOtherFindingCountsTheWrapper(string fragment) =>
        this.mutatedFindings.Should().ContainSingle(f => f.Contains($"must run 'pwsh {WorkflowGuard.CiOnlySelectionCommand}", StringComparison.Ordinal)
            && f.Contains(fragment, StringComparison.Ordinal));

    [Then("the WorkflowGuardTests method {string} passes in-process from the built {string} assembly")]
    public void ThenTheGuardMethodPasses(string method, string project)
    {
        project.Should().Be(SyntaxTestsProject);
        var run = RunGuardMethod(method);
        this.output.WriteLine($"{run.Method}: {run.Cases} case(s), {run.Failures.Count} failed");
        run.Failures.Should().BeEmpty();
        run.Cases.Should().Be(1);
    }

    // ---------------- Scenario: Committed workflow keeps the job in sync ----------------

    [Then("the checked-out {string} job has the matrix os {string}")]
    public void ThenTheJobHasTheMatrix(string job, string oses)
    {
        var axis = Header(this.yaml!, job).Select(l => l.Trim()).Should().ContainSingle(l => l.StartsWith("os:", StringComparison.Ordinal)).Subject;
        var actual = axis["os:".Length..].Trim().Trim('[', ']').Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        actual.Should().Equal(oses.Split(',', StringSplitOptions.TrimEntries));
        actual.Should().Equal(WorkflowGuard.AcceptanceProcessOses);
    }

    [Then("its steps run {string} exactly once and never {string} of {string}")]
    public void ThenItsStepsRunTheWrapper(string command, string test, string project)
    {
        var jobSteps = JobSteps(this.yaml!, WorkflowGuard.AcceptanceProcessJob);
        jobSteps.Should().ContainSingle(s => s.Code.Contains("run: " + command, StringComparison.Ordinal));
        jobSteps.SelectMany(s => s.Code.Split('\n'))
            .Should().NotContain(l => l.Contains(test, StringComparison.Ordinal) && l.Contains(project, StringComparison.Ordinal));
    }

    [Then(@"^its pack step packs the same project list, in the same order, as the ""([^""]*)"" job's Release/ubuntu pack step$")]
    public void ThenThePackListMatchesTheGate(string gateJob)
    {
        var gate = JobSteps(this.yaml!, gateJob).Should().ContainSingle(s => IsPackStep(s)).Subject;
        gate.Code.Should().Contain("matrix.configuration == 'Release'").And.Contain("matrix.os == 'ubuntu-latest'");
        var pack = JobSteps(this.yaml!, WorkflowGuard.AcceptanceProcessJob).Should().ContainSingle(s => IsPackStep(s)).Subject;
        var ids = WorkflowGuard.PackedIds(pack.Code);
        this.output.WriteLine("packed: " + string.Join(", ", ids));
        ids.Should().Equal(WorkflowGuard.PackedIds(gate.Code));
        ids.Should().BeEquivalentTo(WorkflowGuard.PackageIds);
    }

    [Then("the WorkflowGuard acceptance-process and pack-set rules report no finding on the checked-out text")]
    public void ThenTheRulesReportNoFinding()
    {
        WorkflowGuard.AcceptanceProcessFindings(this.yaml!).Should().BeEmpty();
        WorkflowGuard.PackSetFindings(this.yaml!).Should().BeEmpty();
    }

    // ---------------- Scenario: Committed workflow sets the UnitTest filter and override ----------------

    [Then("the checked-out {string} job's UnitTest step filter is exactly {string}")]
    public void ThenTheUnitTestFilterIsExact(string job, string filter)
    {
        var line = JobSteps(this.yaml!, job).SelectMany(s => s.Code.Split('\n'))
            .Should().ContainSingle(l => Regex.IsMatch(l, @"\bdotnet\s+test\b") && l.Contains(WorkflowGuard.AcceptanceUnitTestProject, StringComparison.Ordinal)).Subject;
        var filters = Regex.Matches(line, @"--filter\s+(?:""(?<f>[^""]*)""|'(?<f>[^']*)'|(?<f>\S+))").Select(m => m.Groups["f"].Value).ToList();
        this.output.WriteLine(line.Trim());
        filters.Should().Equal(filter);
    }

    [Then("the checked-out {string} job sets {string} in its job-level env")]
    public void ThenTheJobSetsTheOverride(string job, string entry)
    {
        var header = Header(this.yaml!, job);
        var env = header.FindIndex(l => l == "    env:");
        env.Should().BeGreaterThanOrEqualTo(0, "the '{0}' job has a job-level env block", job);
        header.Skip(env + 1).TakeWhile(l => l.Length == 0 || l.StartsWith("      ", StringComparison.Ordinal))
            .Select(l => l.Trim()).Should().Contain(entry);
    }

    [Then("no other job of any checked-out workflow under {string} sets {string}")]
    public void ThenNoOtherJobSetsTheOverride(string directory, string variable)
    {
        variable.Should().Be(WorkflowGuard.AcceptanceProcessVariable);
        var files = Directory.GetFiles(RepoPath(directory), "*.yml").Order(StringComparer.Ordinal).ToList();
        files.Should().Contain(f => Path.GetFileName(f) == "build.yml");
        var sets = 0;
        foreach (var file in files)
        {
            var text = WorkflowGuard.Normalize(File.ReadAllText(file));
            WorkflowGuard.AcceptanceProcessVariableFindings(text).Should().BeEmpty(Path.GetFileName(file));
            sets += text.Split('\n').Count(l => !l.TrimStart().StartsWith('#') && Regex.IsMatch(l, variable + @"\s*[:=]"));
        }

        this.output.WriteLine($"{files.Count} workflow(s); {variable} set on {sets} line(s)");
        sets.Should().Be(1, "only the '{0}' job's env sets {1}", WorkflowGuard.AcceptanceProcessJob, variable);

        var guard = this.guardRuns.Should().ContainSingle(r => r.Method == "NoWorkflow_SetsTheProcessOverrideOutsideTheAcceptanceProcessJob").Subject;
        guard.Cases.Should().Be(files.Count, "the embedded workflows are the checked-out ones");
    }

    // ---------------- Scenario: Job packs and installs the tool offline ----------------

    [Given("a fresh GITHUB_WORKSPACE with its own RUNNER_TEMP and NuGet cache")]
    public void GivenAFreshWorkspace()
    {
        var fixture = new TempDirFixture();
        this.disposables.Add(fixture);
        this.workspace = fixture.Path;
        Directory.CreateDirectory(Path.Combine(this.workspace, "runner-temp"));
        this.output.WriteLine("GITHUB_WORKSPACE " + this.workspace);
    }

    [Given("the {string} job's {string}, {string} and {string} steps from the checked-out build.yml")]
    public void GivenTheJobSteps(string job, string pack, string verify, string install)
    {
        this.yaml = WorkflowGuard.Normalize(File.ReadAllText(RepoPath(".github/workflows/build.yml")));
        var jobSteps = JobSteps(this.yaml, job);
        foreach (var name in new[] { pack, verify, install })
        {
            this.steps[name] = jobSteps.Should().ContainSingle(s => s.Name == name).Subject;
        }

        this.steps[pack].Should().Match<WorkflowStep>(s => IsPackStep(s));
    }

    [When("the pack step's projects are packed with this build's --no-build output into the workspace's {string}")]
    public async Task WhenThePackStepRuns(string packages)
    {
        var pack = this.steps.Values.Single(IsPackStep);
        var command = Regex.Replace(pack.Code, @"\\[ \t]*\n", " ");
        var args = Regex.Match(command, @"dotnet pack ""\$project""(?<args>[^\n]*)").Groups["args"].Value
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        args.Should().Contain("--no-build", "the job packs the Build step's output");
        ReplaceAfter(args, "--configuration", "Release", BuildConfiguration);
        ReplaceAfter(args, "--output", packages, Path.Combine(this.workspace!, "packages"));

        var ids = WorkflowGuard.PackedIds(pack.Code);
        ids.Should().HaveCount(WorkflowGuard.PackageIds.Count);
        foreach (var id in ids)
        {
            var run = await RunAsync(this.DotnetStartInfo(RepoRoot, ["pack", $"src/{id}/{id}.csproj", .. args]));
            this.output.WriteLine($"{run.Command} -> {run.ExitCode}");
            run.ExitCode.Should().Be(0, run.Describe());
        }
    }

    [When("the {string} step's command runs verbatim under pwsh in the workspace")]
    public async Task WhenTheVerifyStepRuns(string name)
    {
        var script = RunBlock(this.steps[name]);
        script.Should().StartWith("./scripts/verify-packages.ps1 ");
        var scripts = Directory.CreateDirectory(Path.Combine(this.workspace!, "scripts"));
        File.Copy(RepoPath("scripts/verify-packages.ps1"), Path.Combine(scripts.FullName, "verify-packages.ps1"));
        this.verifyRun = await this.RunStepScriptAsync(script);
    }

    [When("the {string} step's script runs verbatim under pwsh in the workspace")]
    public async Task WhenTheInstallStepRuns(string name)
    {
        var script = RunBlock(this.steps[name]);
        script.Should().Contain("dotnet tool install OpaNet.Cli");
        this.installRun = await this.RunStepScriptAsync(script);
    }

    [Then(@"^the verify step exits 0 and reports (\d+) package\(s\) verified$")]
    public void ThenTheVerifyStepPasses(int count)
    {
        this.verifyRun!.ExitCode.Should().Be(0, this.verifyRun.Describe());
        this.verifyRun.Stdout.Should().Contain($"verify-packages: {count} package(s) verified");
        Directory.GetFiles(Path.Combine(this.workspace!, "packages"), "*.nupkg").Should().HaveCount(count);
    }

    [Then("the install step exits 0 after installing {string} from the workspace's packages alone")]
    public void ThenTheInstallStepPasses(string package)
    {
        this.installRun!.ExitCode.Should().Be(0, this.installRun.Describe());
        var nupkg = Directory.GetFiles(Path.Combine(this.workspace!, "packages"), package + ".*.nupkg")
            .Select(Path.GetFileNameWithoutExtension)
            .Should().ContainSingle(n => Regex.IsMatch(n!, "^" + Regex.Escape(package) + @"\.\d")).Subject!;
        var version = nupkg[(package.Length + 1)..];
        this.output.WriteLine($"packed {package} {version}");
        var log = File.ReadAllText(Path.Combine(this.workspace!, ToolLog));
        log.Should().Contain(version, "the installed tool is the one packed into the workspace's packages")
            .And.ContainEquivalentOf("successfully installed");
    }

    [Then("the installed opanet's eval {string} --format json output has {string} equal to {int}")]
    public void ThenTheEvalReturns(string expression, string path, int value)
    {
        expression.Should().Be("1 + 1");
        path.Should().Be(".result[0].expressions[0].value");
        var json = ParseLastJsonObject(File.ReadAllText(Path.Combine(this.workspace!, ToolLog)));
        json.Should().NotBeNull(this.installRun!.Describe());
        ((int)json!["result"]![0]!["expressions"]![0]!["value"]!).Should().Be(value);
        ParseLastJsonObject(this.installRun!.Stdout)?.ToJsonString().Should().Be(json.ToJsonString(), "the step prints the output it logs");
    }

    [Then("the install step's log {string} holds that output and its RUNNER_TEMP tool folder is removed")]
    public void ThenTheLogHoldsTheOutput(string log)
    {
        log.Should().Be(ToolLog);
        File.ReadAllText(Path.Combine(this.workspace!, log)).Should().Contain("\"expressions\"");
        Directory.Exists(Path.Combine(this.workspace!, "runner-temp", "opanet-tool")).Should().BeFalse("the step deletes its tool folder in finally");
    }

    // ---------------- Scenario: CI job verifies the ci-only selection on its PR head ----------------

    [Given("a pull_request event whose {string} differs from the checked-out merge commit GITHUB_SHA")]
    public async Task GivenAPullRequestEvent(string field)
    {
        field.Should().Be("pull_request.head.sha");
        var git = await RunAsync(StartInfo("git", RepoRoot, ["rev-parse", "HEAD"]));
        git.ExitCode.Should().Be(0, git.Describe());
        this.mergeSha = git.Stdout.Trim();
        this.prHead = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(this.mergeSha + ":pull_request.head"))).ToLowerInvariant();
        this.prHead.Should().NotBe(this.mergeSha);

        var fixture = new TempDirFixture();
        this.disposables.Add(fixture);
        this.eventPath = fixture.WriteFile("event.json", new JsonObject
        {
            ["pull_request"] = new JsonObject { ["head"] = new JsonObject { ["sha"] = this.prHead } },
        }.ToJsonString());
        this.output.WriteLine($"merge commit (GITHUB_SHA) {this.mergeSha}, pull_request.head.sha {this.prHead}");
    }

    [Given("the {string} job's {string} step from the checked-out build.yml")]
    public void GivenTheSelectionStep(string job, string name)
    {
        this.yaml = WorkflowGuard.Normalize(File.ReadAllText(RepoPath(".github/workflows/build.yml")));
        this.steps[name] = JobSteps(this.yaml, job).Should().ContainSingle(s => s.Name == name).Subject;
        this.selectionCommand = RunBlock(this.steps[name]);
        this.selectionCommand.Should().Be($"pwsh {WorkflowGuard.CiOnlySelectionCommand} {WorkflowGuard.CiOnlySelectionConfiguration}");
    }

    [When("that step's command runs on this checkout in this build's configuration with {string} {string} and that event")]
    public async Task WhenTheSelectionStepRuns(string variable, string value)
    {
        Header(this.yaml!, WorkflowGuard.AcceptanceProcessJob).Select(l => l.Trim()).Should().Contain($"{variable}: '{value}'");
        var script = this.selectionCommand!.Replace(WorkflowGuard.CiOnlySelectionConfiguration, "-Configuration " + BuildConfiguration, StringComparison.Ordinal);
        var step = this.steps.Values.Single();
        var record = step.Code.Split('\n').Select(l => l.Trim()).Single(l => l.StartsWith("BDD_SUITE_RECORD_PATH:", StringComparison.Ordinal));
        var recordPath = record["BDD_SUITE_RECORD_PATH:".Length..].Trim().Replace("${{ github.workspace }}", RepoRoot.Replace('\\', '/'), StringComparison.Ordinal);

        var fixture = new TempDirFixture();
        this.disposables.Add(fixture);
        var info = this.PwshStepStartInfo(RepoRoot, fixture.WriteFile("step.ps1", GitHubPwshScript(script)));
        info.Environment[variable] = value;
        info.Environment["BDD_SUITE_RECORD_PATH"] = recordPath;
        info.Environment["GITHUB_WORKSPACE"] = RepoRoot;
        this.SetEvent(info, withEvent: true);
        this.output.WriteLine("step: " + script);
        this.wrapperRun = await RunAsync(info);
        this.output.WriteLine(Tail(this.wrapperRun.Stdout, 12));
    }

    [Then("the wrapper exits 0 and reports {string}")]
    public void ThenTheWrapperVerifies(string verified)
    {
        this.wrapperRun!.ExitCode.Should().Be(0, this.wrapperRun.Describe());
        this.wrapperRun.Stdout.Should().Contain($"run-acceptance-selection [ci-only]: {verified}");
    }

    [Then("{string} has selection {string} and headSha equal to the event's {string}, not GITHUB_SHA")]
    public void ThenTheManifestHasThePrHead(string path, string selection, string field)
    {
        path.Should().Be($"{CiOnlyResults}/{ExpectedFile}");
        field.Should().Be("pull_request.head.sha");
        this.manifest = JsonNode.Parse(File.ReadAllText(RepoPath(path)))!.AsObject();
        ((string?)this.manifest["selection"]).Should().Be(selection);
        ((string?)this.manifest["headSha"]).Should().Be(this.prHead).And.NotBe(this.mergeSha, "D-12: the PR head, never the merge commit");
    }

    [Then("{string} holds exactly one TRX, of {string}, with every result passed")]
    public void ThenTheTrxPasses(string directory, string dll)
    {
        directory.Should().Be(CiOnlyResults);
        dll.Should().Be(AcceptanceDll);
        var trx = Directory.GetFiles(RepoPath(directory), "*.trx").Should().ContainSingle().Subject;
        var text = File.ReadAllText(trx);
        text.Should().ContainEquivalentOf(dll);
        var xml = XDocument.Parse(text);
        XNamespace ns = TrxNamespace;
        var results = xml.Descendants(ns + "UnitTestResult").ToList();
        var expected = this.manifest!["expectedTrxTests"]!.AsArray().Count;
        this.output.WriteLine($"{Path.GetFileName(trx)}: {results.Count} result(s), manifest expects {expected}");
        results.Should().HaveCount(expected);
        results.Where(r => (string?)r.Attribute("outcome") != "Passed").Should().BeEmpty();
        ((string?)xml.Descendants(ns + "Counters").Single().Attribute("failed")).Should().Be("0");
    }

    [Then("the journal the wrapper set for the run accounts for every expected case row of the manifest")]
    public void ThenTheJournalAccountsForEveryRow()
    {
        var rows = this.manifest!["expectedCaseRows"]!.AsArray().Count;
        var journal = RepoPath($"{CiOnlyResults}/{JournalFile}");
        var verification = ParseLastJsonObject(this.wrapperRun!.Stdout);
        verification.Should().NotBeNull(this.wrapperRun.Describe());
        var lines = File.Exists(journal) ? File.ReadAllLines(journal).Count(l => l.Trim().Length > 0) : 0;
        this.output.WriteLine($"manifest rows {rows}; journal {(File.Exists(journal) ? "present" : "absent")} with {lines} line(s); verifier journalLines {verification!["journalLines"]}");
        ((int)verification["journalLines"]!).Should().Be(lines);
        ((int)verification["ledgerCases"]!).Should().Be((int)this.manifest["ledgerCases"]!);
        verification["caseRows"]!["missing"]!.AsArray().Should().BeEmpty();
        verification["caseRows"]!["unexpected"]!.AsArray().Should().BeEmpty();
        if (rows > 0)
        {
            File.Exists(journal).Should().BeTrue("a ci-only selection with case rows journals them");
            lines.Should().BeGreaterThanOrEqualTo(rows);
        }
        else
        {
            lines.Should().Be(0, "no ci-only case is active yet, so nothing is journaled");
        }
    }

    [Then("{string} with that event exits 0 with passed true and no violations")]
    public async Task ThenTheVerifierPassesWithTheEvent(string command)
    {
        var run = await this.RunVerifierAsync(command, withEvent: true);
        run.ExitCode.Should().Be(0, run.Describe());
        var json = ParseLastJsonObject(run.Stdout);
        json.Should().NotBeNull(run.Describe());
        ((bool)json!["passed"]!).Should().BeTrue();
        json["violations"]!.AsArray().Should().BeEmpty();
        ((string?)json["selection"]).Should().Be("ci-only");
        ((string?)json["headSha"]).Should().Be(this.prHead);
        ((string?)json["expectedHeadSha"]).Should().Be(this.prHead);
    }

    [Then("the same verifier without the event exits non-zero naming both the manifest headSha and GITHUB_SHA")]
    public async Task ThenTheVerifierFailsWithoutTheEvent()
    {
        var run = await this.RunVerifierAsync($"verify-acceptance-run.ps1 -Selection ci-only -ResultsDirectory {CiOnlyResults}", withEvent: false);
        run.ExitCode.Should().NotBe(0, run.Describe());
        var json = ParseLastJsonObject(run.Stdout);
        json.Should().NotBeNull(run.Describe());
        ((bool)json!["passed"]!).Should().BeFalse();
        json["violations"]!.AsArray().Select(v => (string)v!).Should().ContainSingle(v => v.Contains(this.prHead!, StringComparison.Ordinal) && v.Contains(this.mergeSha!, StringComparison.Ordinal));
    }

    [Then("this process's GITHUB_* variables are unchanged")]
    public void ThenOwnVariablesAreUnchanged()
    {
        foreach (var (name, value) in this.ownEnvironment)
        {
            Environment.GetEnvironmentVariable(name).Should().Be(value, name);
        }
    }

    // ---------------- Helpers ----------------

    private static GuardRun RunGuardMethod(string name)
    {
        var type = SyntaxTests.Value.GetTypes().Single(t => t.Name == "WorkflowGuardTests");
        var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance);
        method.Should().NotBeNull("WorkflowGuardTests.{0} exists", name);
        method!.GetCustomAttributes(true).OfType<TestMethodAttribute>().Should().NotBeEmpty("{0} is a test method", name);
        var sources = method.GetCustomAttributes(true).OfType<ITestDataSource>().ToList();
        List<object?[]> rows = sources.Count == 0 ? [[]] : [.. sources.SelectMany(s => s.GetData(method))];
        var failures = new List<string>();
        foreach (var row in rows)
        {
            try
            {
                method.Invoke(Activator.CreateInstance(type), row);
            }
            catch (TargetInvocationException exception)
            {
                failures.Add($"{name}({string.Join(", ", row)}): {exception.InnerException!.Message}");
            }
        }

        return new GuardRun(name, rows.Count, failures);
    }

    private static Assembly LoadSyntaxTests()
    {
        var path = Path.Combine(RepoRoot, "tests", SyntaxTestsProject, "bin", BuildConfiguration, TargetFramework, SyntaxTestsProject + ".dll");
        File.Exists(path).Should().BeTrue("{0} is built in {1} by this project's build-order reference", SyntaxTestsProject, BuildConfiguration);
        return new SharedMsTestLoadContext(path).LoadFromAssemblyName(new AssemblyName(SyntaxTestsProject));
    }

    private static List<WorkflowStep> JobSteps(string text, string job)
    {
        var block = WorkflowGuard.JobBlock(text, job);
        block.Should().NotBeNull("build.yml has a '{0}' job", job);
        return WorkflowGuard.SplitSteps(string.Join('\n', block!)).ToList();
    }

    private static List<string> Header(string text, string job) =>
        WorkflowGuard.JobBlock(text, job)!.TakeWhile(l => l.Trim() != "steps:").ToList();

    private static bool IsPackStep(WorkflowStep step) => step.Code.Contains("dotnet pack", StringComparison.Ordinal);

    private static void ReplaceAfter(List<string> args, string option, string expected, string value)
    {
        var index = args.IndexOf(option);
        index.Should().BeGreaterThanOrEqualTo(0, "the pack step passes {0}", option);
        args[index + 1].Should().Be(expected);
        args[index + 1] = value;
    }

    // The step's `run:` value as GitHub hands it to the shell: a literal block dedented, a folded block joined by spaces.
    private static string RunBlock(WorkflowStep step)
    {
        var index = step.Lines.FindIndex(l => l.TrimStart().StartsWith("run:", StringComparison.Ordinal));
        index.Should().BeGreaterThanOrEqualTo(0, "step '{0}' has a run key", step.Name);
        var key = step.Lines[index];
        var indicator = key.TrimStart()["run:".Length..].Trim();
        if (indicator is not ("|" or ">-" or ">"))
        {
            return indicator;
        }

        var keyIndent = key.Length - key.TrimStart().Length;
        var body = step.Lines.Skip(index + 1)
            .TakeWhile(l => l.Trim().Length == 0 || l.Length - l.TrimStart().Length > keyIndent)
            .ToList();
        while (body.Count > 0 && body[^1].Trim().Length == 0)
        {
            body.RemoveAt(body.Count - 1);
        }

        var indent = body.Where(l => l.Trim().Length > 0).Min(l => l.Length - l.TrimStart().Length);
        var lines = body.Select(l => l.Length >= indent ? l[indent..] : string.Empty).ToList();
        return indicator == "|" ? string.Join('\n', lines) : string.Join(' ', lines.Select(l => l.Trim()).Where(l => l.Length > 0));
    }

    // GitHub's pwsh shell: `pwsh -command ". '{0}'"` over the script with this prologue and epilogue.
    private static string GitHubPwshScript(string script) =>
        "$ErrorActionPreference = 'stop'\n" + script + "\nif ((Test-Path -LiteralPath variable:\\LASTEXITCODE)) { exit $LASTEXITCODE }\n";

    private static void StripBuildEnvironment(ProcessStartInfo info)
    {
        foreach (var name in info.Environment.Keys.Where(k => k.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) || k.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase)
                     || k.Equals("OpaNetRunE2E", StringComparison.OrdinalIgnoreCase) || k.Equals(WorkflowGuard.AcceptanceProcessVariable, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            info.Environment.Remove(name);
        }

        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        info.Environment["DOTNET_NOLOGO"] = "1";
        var dotnet = DotnetCommand();
        if (Path.IsPathRooted(dotnet))
        {
            info.Environment["PATH"] = Path.GetDirectoryName(dotnet) + Path.PathSeparator + info.Environment["PATH"];
        }
    }

    private static ProcessStartInfo StartInfo(string file, string directory, IEnumerable<string> args)
    {
        var info = new ProcessStartInfo(file)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        return info;
    }

    private static async Task<ProcessRun> RunAsync(ProcessStartInfo info)
    {
        var command = $"{Path.GetFileName(info.FileName)} {string.Join(' ', info.ArgumentList.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))}";
        Process process;
        try
        {
            process = Process.Start(info) ?? throw new InvalidOperationException($"{info.FileName} did not start.");
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException($"'{info.FileName}' could not be started; it must be on PATH for this scenario (no skip).", exception);
        }

        using (process)
        {
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(ProcessTimeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException($"{command} did not finish within {ProcessTimeout}.");
            }

            return new ProcessRun(command, process.ExitCode, await stdout, await stderr);
        }
    }

    // The JSON object printed last: from the last line that starts with "{" to the first "}" line after it.
    private static JsonNode? ParseLastJsonObject(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (var i = lines.Length - 1; i >= 0; i--)
        {
            if (!lines[i].StartsWith('{'))
            {
                continue;
            }

            var end = Array.FindIndex(lines, i, l => l.TrimEnd() == "}");
            try
            {
                return JsonNode.Parse(string.Join('\n', end < 0 ? lines[i..] : lines[i..(end + 1)]));
            }
            catch (JsonException)
            {
            }
        }

        return null;
    }

    private static string Tail(string text, int count) =>
        string.Join('\n', text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd().Split('\n').TakeLast(count));

    private static string DotnetCommand()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return !string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet";
    }

    /// <summary>The tracked-file status of the checkout (<c>git status</c> without untracked files).</summary>
    private static string TrackedStatus()
    {
        var start = StartInfo("git", RepoRoot, ["status", "--porcelain=v1", "--untracked-files=no"]);
        using var git = Process.Start(start)!;
        var stderr = git.StandardError.ReadToEndAsync();
        var stdout = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        git.ExitCode.Should().Be(0, "git status succeeds on the checkout: {0}", stderr.GetAwaiter().GetResult());
        return stdout;
    }

    private static string RepoPath(string relative) =>
        Path.Combine([RepoRoot, .. relative.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OpaNet.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"OpaNet.sln was not found above {AppContext.BaseDirectory}.");
    }

    private ProcessStartInfo DotnetStartInfo(string directory, IEnumerable<string> args)
    {
        var info = StartInfo(DotnetCommand(), directory, args);
        StripBuildEnvironment(info);
        return info;
    }

    private ProcessStartInfo PwshStepStartInfo(string directory, string scriptPath)
    {
        var info = StartInfo("pwsh", directory, ["-NoProfile", "-NonInteractive", "-Command", $". '{scriptPath}'"]);
        StripBuildEnvironment(info);
        return info;
    }

    // A workspace step: GITHUB_WORKSPACE, RUNNER_TEMP and the NuGet caches all inside the workspace, so nothing is shared.
    private async Task<ProcessRun> RunStepScriptAsync(string script)
    {
        var temp = Path.Combine(this.workspace!, "runner-temp");
        var file = Path.Combine(temp, $"step-{Guid.NewGuid():N}.ps1");
        await File.WriteAllTextAsync(file, GitHubPwshScript(script));
        var info = this.PwshStepStartInfo(this.workspace!, file);
        info.Environment["GITHUB_WORKSPACE"] = this.workspace;
        info.Environment["RUNNER_TEMP"] = temp;
        info.Environment["NUGET_PACKAGES"] = Path.Combine(this.workspace!, "nuget-cache");
        info.Environment["NUGET_HTTP_CACHE_PATH"] = Path.Combine(this.workspace!, "nuget-http-cache");
        var run = await RunAsync(info);
        this.output.WriteLine($"{run.Command} -> {run.ExitCode}\n{Tail(run.Stdout, 6)}");
        return run;
    }

    private async Task<ProcessRun> RunVerifierAsync(string command, bool withEvent)
    {
        var args = command.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        args[0].Should().Be("verify-acceptance-run.ps1");
        var info = StartInfo("pwsh", RepoRoot, ["-NoProfile", "-NonInteractive", "-File", "scripts/" + args[0], .. args.Skip(1)]);
        StripBuildEnvironment(info);
        this.SetEvent(info, withEvent);
        var run = await RunAsync(info);
        this.output.WriteLine($"{run.Command} ({(withEvent ? "with" : "without")} the event) -> {run.ExitCode}");
        return run;
    }

    private void SetEvent(ProcessStartInfo info, bool withEvent)
    {
        info.Environment["GITHUB_SHA"] = this.mergeSha;
        if (withEvent)
        {
            info.Environment["GITHUB_EVENT_NAME"] = "pull_request";
            info.Environment["GITHUB_EVENT_PATH"] = this.eventPath;
        }
        else
        {
            info.Environment.Remove("GITHUB_EVENT_NAME");
            info.Environment.Remove("GITHUB_EVENT_PATH");
        }
    }

    private sealed record GuardRun(string Method, int Cases, List<string> Failures);

    private sealed record ProcessRun(string Command, int ExitCode, string Stdout, string Stderr)
    {
        public string Describe() => $"{this.Command} exited {this.ExitCode}\nstdout:\n{this.Stdout}\nstderr:\n{this.Stderr}";
    }

    /// <summary>Resolves from the test project's deps.json, sharing only MSTest's framework so its attributes match.</summary>
    private sealed class SharedMsTestLoadContext(string mainAssemblyPath) : AssemblyLoadContext("OpaNet.Syntax.Tests.AcceptanceProcessCiJob")
    {
        private readonly AssemblyDependencyResolver resolver = new(mainAssemblyPath);

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name?.StartsWith("Microsoft.VisualStudio.TestPlatform.TestFramework", StringComparison.Ordinal) == true)
            {
                return null;
            }

            var path = this.resolver.ResolveAssemblyToPath(assemblyName);
            return path is null ? null : this.LoadFromAssemblyPath(path);
        }
    }
}
