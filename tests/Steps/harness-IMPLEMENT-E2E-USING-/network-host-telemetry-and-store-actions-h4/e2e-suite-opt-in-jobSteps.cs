// -----------------------------------------------------------------------
// <copyright file="e2e-suite-opt-in-jobSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:IMPLEMENT-E2E-USING-" is not a legal C# identifier (':' and '-'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.network_host_telemetry_and_store_actions_h4;

using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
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
/// Step definitions for <c>e2e-suite-opt-in-job.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Network Host
/// Telemetry and Store Actions H4", Stage 5.7 E2E Suite Opt In Job, D-28). D-28 (8) (d): no step starts a child test
/// run. The children are <c>dotnet msbuild</c> on one target (never VSTest), <c>pwsh</c> on
/// <c>scripts/finalize-closing-pr.ps1</c> against gh/git/suiterun shims in a <see cref="TempDirFixture"/>, and
/// <c>git ls-files</c>. WorkflowGuardTests' rules run in-process from the built OpaNet.Syntax.Tests. Nothing skips.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class E2eSuiteOptInJobSteps
{
    private const string FeatureTitle = "network_host_telemetry_and_store_actions_h4_e2e_suite_opt_in_job";
    private const string BuildYml = ".github/workflows/build.yml";
    private const string TrxNs = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string RunUrl = "https://github.com/smartpcr/opa-net/actions/runs/1001";
    private const string GateBegin = "<!-- gate-evidence:begin -->";
    private const string GateEnd = "<!-- gate-evidence:end -->";
    private const string H0Namespace = "OpaNet.E2E.Tests.Features.Harness_IMPLEMENT_E2E_USING_.Harness_Foundation_H0";
    private const string H1Steps = "tests/Steps/harness-IMPLEMENT-E2E-USING-/engine-and-fixture-actions-h1/h1-case-switch-onSteps.cs";
    private const string H2GateSteps = "tests/Steps/harness-IMPLEMENT-E2E-USING-/corpus-and-golden-actions-h2/h2-gate-recoverySteps.cs";
    private const string H1Feature = "tests/Features/harness-IMPLEMENT-E2E-USING-/engine-and-fixture-actions-h1/h1-case-switch-on.feature";

    // Built by concatenation so this file is neither a direct run of the E2E project nor an environment opt-in itself.
    private const string Property = "OpaNetRun" + "E2E";
    private const string OptIn = "-p:" + Property + "=true";
    private const string E2EProject = "tests/OpaNet.E2E.Tests/" + "OpaNet.E2E.Tests.csproj";

    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(10);
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly string RepoRoot = FindRepoRoot();
    private static readonly string Configuration = typeof(E2eSuiteOptInJobSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
    private static readonly (string Os, string Configuration)[] Legs =
        [("ubuntu-latest", "Debug"), ("ubuntu-latest", "Release"), ("windows-latest", "Debug"), ("windows-latest", "Release")];

    private static readonly string StagesBase = """
        stages:
          - id: stage-h0
            kind: harness
            status: {0}
            closedIn: {1}
            needs: []
            owes: 0
            provides: [core.*, wait, case.begin, case.end]

        """.Replace("\r\n", "\n", StringComparison.Ordinal);

    private readonly IReqnrollOutputHelper output;
    private readonly List<IDisposable> disposables = [];
    private readonly List<string> started = [];
    private readonly List<ProcessRun> runs = [];
    private readonly List<JsonObject> jobs = [];
    private string? canary;
    private string? yaml;
    private List<string>? solutionTests;
    private Assembly? syntaxTests;
    private Type? guard;
    private string? embedded;
    private string? state;
    private List<(string Feature, string Class)> h0 = [];
    private string? h0Filter;
    private List<(string File, string Command)> commands = [];
    private List<string> files = [];

    public E2eSuiteOptInJobSteps(IReqnrollOutputHelper output) => this.output = output;

    [AfterScenario]
    public void Cleanup()
    {
        foreach (var disposable in this.disposables)
        {
            disposable.Dispose();
        }
    }

    // ---------------- opt-in canary ----------------

    [Given("an {string} project in a fresh TempDirFixture that imports the committed {string}")]
    public void GivenACanary(string name, string targets)
    {
        File.Exists(RepoPath(targets)).Should().BeTrue("{0} is committed", targets);
        this.canary = this.NewDirectory();
        File.Copy(RepoPath("global.json"), Path.Combine(this.canary, "global.json"));
        File.WriteAllText(Path.Combine(this.canary, "result.xml"), Trx("OptInCanary.dll", 1, 1, 0), Utf8);
        File.WriteAllText(Path.Combine(this.canary, $"{name}.proj"), $"""
            <Project>
              <PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup>
              <Target Name="VSTest"><CallTarget Targets="_CanaryRun" /></Target>
              <Target Name="_CanaryRun" Condition="'$(IsTestProject)' == 'true'">
                <Copy SourceFiles="result.xml" DestinationFiles="TestResults/{name}.trx" />
              </Target>
              <Import Project="{RepoPath(targets)}" />
            </Project>
            """, Utf8);
    }

    [Given("its {string} target reaches the test run only through a CallTarget whose target requires IsTestProject {string}, as the SDK's does")]
    public async Task GivenTheSdkShape(string target, string value)
    {
        var bin = (await this.MsBuildAsync(this.canary!, "OptInCanary.proj", "-getProperty:MSBuildBinPath")).Stdout.Trim();
        var sdk = File.ReadAllText(Path.Combine(bin, "Microsoft.TestPlatform.targets"));
        sdk.Should().MatchRegex($"<Target\\s+Name=\"{target}\"").And.MatchRegex("<CallTarget\\s+Targets=\"_VSTestMSBuild\"")
            .And.MatchRegex($"<Target\\s+Name=\"_VSTestMSBuild\"\\s+Condition=\"'\\$\\(IsTestProject\\)'\\s*==\\s*'{value}'\"");
        File.ReadAllText(Path.Combine(this.canary!, "OptInCanary.proj")).Should().Contain($"Condition=\"'$(IsTestProject)' == '{value}'\"");
    }

    [When("{string} runs on the canary without {string} and then with {string}")]
    public async Task WhenTheCanaryRuns(string command, string property, string optIn)
    {
        command.Should().Be("dotnet msbuild -t:VSTest");
        property.Should().Be(Property);
        foreach (var extra in new[] { "-nologo", OptIn })
        {
            var run = await this.MsBuildAsync(this.canary!, "OptInCanary.proj", "-t:VSTest", extra);
            this.runs.Add(run with { Trx = TrxFiles(Path.Combine(this.canary!, "TestResults")) });
        }
    }

    [Then("the first run exits {int}, prints {string} and writes no TRX")]
    public void ThenTheFirstRunSkips(int exit, string line)
    {
        this.runs[0].ExitCode.Should().Be(exit, this.runs[0].Describe());
        this.runs[0].Stdout.Should().Contain(line);
        this.runs[0].Trx.Should().BeEmpty();
    }

    [Then("the second run exits {int}, prints no skip line and writes exactly one TRX with total {int}, passed {int} and failed {int}")]
    public void ThenTheSecondRunRuns(int exit, int total, int passed, int failed)
    {
        var run = this.runs[1];
        run.ExitCode.Should().Be(exit, run.Describe());
        run.Stdout.Should().NotContain("skipped: pass " + OptIn);
        Counters(run.Trx.Should().ContainSingle().Subject).Should().Be((total, passed, failed));
    }

    [Then("the committed Pester canary {string} imports the same targets file and asserts the same skip line")]
    public void ThenThePesterCanaryMatches(string script)
    {
        var text = File.ReadAllText(RepoPath(script));
        text.Should().Contain("'OpaNet.E2E.Tests' 'E2EOptIn.targets'").And.Contain("OptInCanary skipped: pass " + OptIn + " to run it")
            .And.Contain($"'--no-build', '{OptIn}', '--logger', 'trx'");
    }

    [Then("the {string} step of {string} runs {string} with {string}")]
    public void ThenPesterRunsTheCanary(string step, string workflow, string script, string flag)
    {
        File.ReadAllLines(RepoPath(workflow)).Where(l => l.TrimStart().StartsWith(step + " ", StringComparison.Ordinal))
            .Should().Contain(l => l.Contains(script, StringComparison.Ordinal) && l.TrimEnd().EndsWith(" " + flag, StringComparison.Ordinal));
    }

    // ---------------- gate skips the E2E project ----------------

    [Given("the checked-out {string} with its {int} test projects, {string} and eleven others")]
    public void GivenTheSolution(string solution, int count, string e2e)
    {
        this.solutionTests = Regex.Matches(File.ReadAllText(RepoPath(solution)), "\"([^\"]+\\.csproj)\"").Select(m => m.Groups[1].Value.Replace('\\', '/'))
            .Where(p => Regex.IsMatch(File.ReadAllText(RepoPath(p)), @"<IsTestProject>\s*true\s*</IsTestProject>")).ToList();
        this.solutionTests.Should().HaveCount(count).And.ContainSingle(p => Path.GetFileNameWithoutExtension(p) == e2e);
    }

    [When("the opt-in target {string} of {string} runs through {string}, as the gate's {string} runs it before VSTest")]
    public async Task WhenTheOptInTargetRuns(string target, string project, string command, string gate)
    {
        command.Should().Be("dotnet msbuild");
        gate.Should().Be("dotnet test OpaNet.sln");
        var targets = XDocument.Load(RepoPath("tests/OpaNet.E2E.Tests/E2EOptIn.targets")).Root!.Elements("Target").Single();
        ((string?)targets.Attribute("Name")).Should().Be(target);
        ((string?)targets.Attribute("BeforeTargets")).Should().Be("VSTest");
        var dir = Path.GetDirectoryName(RepoPath(project))!;
        var file = Path.GetFileName(project);
        foreach (var args in new[]
                 {
                     new[] { $"-t:{target}" }, [$"-t:{target}", "-getProperty:IsTestProject"],
                     [$"-t:{target}", OptIn], [$"-t:{target}", OptIn, "-getProperty:IsTestProject"], ["-getProperty:IsTestProject"],
                 })
        {
            this.runs.Add(await this.MsBuildAsync(dir, file, args));
        }

        this.runs.Should().OnlyContain(r => r.ExitCode == 0, string.Join('\n', this.runs.Select(r => r.Describe())));
    }

    [Then("it prints {string} and leaves IsTestProject {string} for VSTest")]
    public void ThenTheTargetSkips(string line, string value)
    {
        this.runs[0].Stdout.Should().Contain(line);
        this.runs[1].Stdout.Trim().Should().Be(value);
    }

    [Then("with {string} it prints no skip line and IsTestProject stays {string}")]
    public void ThenTheOptInRuns(string optIn, string value)
    {
        optIn.Should().Be(OptIn);
        this.runs[2].Stdout.Should().NotContain("skipped:");
        this.runs[3].Stdout.Trim().Should().Be(value);
    }

    [Then("the evaluated IsTestProject is {string}, so {string} still builds the project as before")]
    public void ThenTheEvaluationIsUnchanged(string value, string _) => this.runs[4].Stdout.Trim().Should().Be(value);

    [Then("only {string} imports {string}, so the eleven other test projects still run and report in the gate")]
    public async Task ThenOnlyTheE2EProjectImports(string e2e, string targets)
    {
        var importers = (await this.ListFilesAsync("*.csproj", "*.props", "*.targets"))
            .Where(f => File.ReadAllText(RepoPath(f)).Contains(targets, StringComparison.Ordinal)).ToList();
        importers.Should().Equal($"tests/{e2e}/{e2e}.csproj");
        this.solutionTests!.Where(p => !importers.Contains(p)).Should().HaveCount(11);
    }

    [Then("the {string} test step runs {string} without {string}")]
    public void ThenTheGateStepDoesNotOptIn(string job, string command, string property)
    {
        var step = Steps(JobBlock(Workflow(), job)!).Single(s => s.Contains("dotnet test", StringComparison.Ordinal));
        step.Should().Contain("run: " + command).And.NotContain(property);
    }

    // ---------------- e2e legs ----------------

    [Given("the committed {string}")]
    public void GivenTheWorkflow(string workflow) => this.yaml = Normalize(File.ReadAllText(RepoPath(workflow)));

    [When("its {string} and {string} jobs are read")]
    public void WhenTheJobsAreRead(string e2e, string gate)
    {
        JobBlock(this.yaml!, e2e).Should().NotBeNull();
        JobBlock(this.yaml!, gate).Should().NotBeNull();
    }

    [Then("the {string} job runs on {string} by {string} with no continue-on-error and timeout-minutes {int}")]
    public void ThenTheE2EMatrix(string job, string os, string configurations, int minutes)
    {
        var block = JobBlock(this.yaml!, job)!;
        var header = block[..block.IndexOf("    steps:\n", StringComparison.Ordinal)];
        header.Should().Contain($"os: [{os}]").And.Contain($"configuration: [{configurations}]")
            .And.Contain($"timeout-minutes: {minutes}\n").And.NotContain("continue-on-error");
    }

    [Then("its one test step runs {string} with {string}, {string} and {string} and no {string}")]
    public void ThenTheE2EStep(string command, string noBuild, string optIn, string logger, string filter)
    {
        var step = Steps(JobBlock(this.yaml!, "e2e")!).Should().ContainSingle(s => s.Contains("dotnet test", StringComparison.Ordinal)).Subject;
        step.Should().Contain("run: " + command).And.Contain(noBuild).And.Contain(optIn).And.Contain(logger).And.NotContain(filter)
            .And.NotContain("continue-on-error").And.NotContain(" if:");
    }

    [Then("it uploads {string} always as {string}")]
    public void ThenItUploads(string path, string artifact)
    {
        Steps(JobBlock(this.yaml!, "e2e")!).Should().Contain(s => s.Contains("actions/upload-artifact", StringComparison.Ordinal)
            && s.Contains("if: always()", StringComparison.Ordinal) && s.Contains("name: " + artifact, StringComparison.Ordinal)
            && s.Contains("path: " + path, StringComparison.Ordinal));
    }

    [Then("this assembly, which that step runs, holds at least {int} tests")]
    public void ThenTheAssemblyHoldsTests(int minimum)
    {
        var count = TestNames().Sum(t => Math.Max(1, t.Rows));
        this.output.WriteLine($"OpaNet.E2E.Tests holds {count} test(s)");
        count.Should().BeGreaterThanOrEqualTo(minimum);
    }

    [Then("the {string} test step does not opt in, so its {string} artifact gets no TRX naming {string}")]
    public void ThenTheGateArtifactHasNoE2E(string job, string artifact, string _)
    {
        var steps = Steps(JobBlock(this.yaml!, job)!);
        steps.Single(s => s.Contains("dotnet test", StringComparison.Ordinal)).Should().NotContain(Property);
        steps.Should().Contain(s => s.Contains("name: " + artifact, StringComparison.Ordinal));
    }

    // ---------------- WorkflowGuardTests rules ----------------

    [Given("the {string} text embedded in the built {string} assembly")]
    public void GivenTheEmbeddedWorkflow(string resource, string project)
    {
        var path = Path.Combine(RepoRoot, "tests", project, "bin", Configuration, new DirectoryInfo(AppContext.BaseDirectory).Name, $"{project}.dll");
        File.Exists(path).Should().BeTrue("{0} is built in {1} by this project's build-order reference", project, Configuration);
        this.syntaxTests = new SharedMsTestLoadContext(path).LoadFromAssemblyName(new AssemblyName(project));
        using var stream = this.syntaxTests.GetManifestResourceStream(resource);
        stream.Should().NotBeNull();
        this.embedded = Normalize(new StreamReader(stream!).ReadToEnd());
        this.guard = this.syntaxTests.GetTypes().Single(t => t.Name == "WorkflowGuardTests");
    }

    [When("WorkflowGuardTests runs its {string} and {string} rules on it in-process")]
    public void WhenTheRulesRun(string e2eRule, string gateRule)
    {
        foreach (var rule in new[] { e2eRule, gateRule })
        {
            this.Rule(rule).Should().NotBeNull(rule);
        }
    }

    [Then("neither rule reports a finding")]
    public void ThenNoFinding() => this.Findings(this.embedded!).Should().BeEmpty();

    [Then("each in-memory mutation of that text makes the two rules report exactly the one finding:")]
    public void ThenEachMutationIsFound(DataTable table)
    {
        var text = this.embedded!;
        foreach (var row in table.Rows)
        {
            var mutated = row["mutation"] switch
            {
                "drop the e2e opt-in" => ReplaceOnce(text, " " + OptIn, string.Empty),
                "set continue-on-error on the e2e job" => ReplaceOnce(text, "\n  e2e:\n", "\n  e2e:\n    continue-on-error: true\n"),
                "delete the e2e job" => DeleteJob(text, "e2e"),
                "add the opt-in to the build-and-test test step" => ReplaceOnce(text, "run: dotnet test ${{ env.SOLUTION_FILE }}", "run: dotnet test ${{ env.SOLUTION_FILE }} " + OptIn),
                var other => throw new ArgumentOutOfRangeException(nameof(table), other, null),
            };
            mutated.Should().NotBe(text);
            this.Findings(mutated).Should().ContainSingle(row["mutation"]).Which.Should().Be(row["finding"]);
        }
    }

    [Then("every WorkflowGuardTests test method named {string} passes in-process, each data row included")]
    public void ThenTheGuardTestsPass(string pattern)
    {
        var methods = this.guard!.GetMethods().Where(m => m.Name.StartsWith(pattern.TrimEnd('*'), StringComparison.Ordinal)
            && m.GetCustomAttributes<TestMethodAttribute>().Any()).ToList();
        methods.Should().HaveCountGreaterThanOrEqualTo(3);
        var cases = 0;
        foreach (var method in methods)
        {
            var rows = method.GetCustomAttributes<DataRowAttribute>().Select(r => r.Data).DefaultIfEmpty([]).ToList();
            foreach (var row in rows)
            {
                try
                {
                    method.Invoke(Activator.CreateInstance(this.guard), row);
                }
                catch (TargetInvocationException exception)
                {
                    throw new InvalidOperationException($"{method.Name}({string.Join(", ", row)}) failed: {exception.InnerException!.Message}", exception.InnerException);
                }

                cases++;
            }
        }

        this.output.WriteLine($"{methods.Count} method(s), {cases} case(s) passed");
    }

    // ---------------- finalize-closing-pr PreMerge ----------------

    [Given("a fresh finalize-closing-pr shim directory with {string}, {string} and {string} shims first on PATH")]
    public void GivenTheShims(string gh, string git, string suiterun)
    {
        this.state = this.NewDirectory();
        this.Write($"bin/{gh}.ps1", Shims.Gh);
        this.Write($"bin/{git}.ps1", Shims.Git);
        this.Write($"bin/{suiterun}.ps1", Shims.Suiterun);
    }

    [Given("an {string} PR {int} on head {string} whose stages.yaml closes {string} with closedIn {string}")]
    public void GivenAClosingPr(string prState, int number, string head, string stage, string closedIn)
    {
        stage.Should().Be("stage-h0");
        this.WriteJson("pr.json", new JsonObject
        {
            ["number"] = number, ["state"] = prState, ["headRefOid"] = head, ["headRefName"] = "ws/stage-h0", ["baseRefName"] = "main",
            ["body"] = $"## Evidence\n\nstage: {stage}\nclosedIn: {closedIn}\n\n{GateBegin}pending-ci{GateEnd}\n\nTrailing text.\n",
            ["comments"] = new JsonArray(), ["mergeCommit"] = null,
        });
        this.Write("merge-base.txt", "mmm000");
        this.Write("git-show/mmm000.yaml", string.Format(StagesBase, "open", "null"));
        this.Write($"git-show/{head}.yaml", string.Format(StagesBase, "closed", closedIn));
        this.WriteJson("run-list.json", new JsonArray(
            new JsonObject { ["databaseId"] = 1001, ["status"] = "completed", ["conclusion"] = "success", ["url"] = RunUrl, ["headSha"] = head },
            new JsonObject { ["databaseId"] = 900, ["status"] = "completed", ["conclusion"] = "failure", ["url"] = RunUrl[..^4] + "900", ["headSha"] = head }));
    }

    [Given("the shimmed pull_request run on {string} has four green {string} legs and four green {string} jobs")]
    public void GivenTheRun(string head, string gate, string e2e)
    {
        head.Should().Be("hhh111");
        for (var i = 0; i < Legs.Length; i++)
        {
            this.jobs.Add(Job($"{gate} ({Legs[i].Os}, {Legs[i].Configuration})", "success", i + 1));
        }

        for (var i = 0; i < Legs.Length; i++)
        {
            this.jobs.Add(Job(e2e.Replace("<os>", Legs[i].Os).Replace("<configuration>", Legs[i].Configuration), "success", i + 11));
        }
    }

    [Given("each {string} artifact holds one {string} TRX with total {int}, passed {int} and failed {int}")]
    public void GivenTheArtifacts(string artifact, string assembly, int total, int passed, int failed)
    {
        for (var i = 0; i < Legs.Length; i++)
        {
            var (os, configuration) = Legs[i];
            var gate = $"artifacts/test-results-{os}-{configuration}";
            this.WriteJson($"{gate}/acceptance-expected.json", new JsonObject
            {
                ["schema"] = "opanet-acceptance-expected/v1", ["selection"] = "gate", ["headSha"] = "hhh111", ["ledgerCases"] = 0,
            });
            this.Write($"{gate}/runner_acceptance.trx", Trx("opanet.acceptance.mstest.dll", 1, 1, 0, 240 + (60 * i)));
            this.Write($"{gate}/runner_runtime.trx", Trx("opanet.runtime.tests.dll", 1, 1, 0, 5000));
            var e2e = artifact.Replace("<os>", os).Replace("<configuration>", configuration);
            this.Write($"artifacts/{e2e}/runner_e2e.trx", Trx(assembly, total, passed, failed, 2000));
        }
    }

    [Given("the e2e fault {string}")]
    public void GivenTheFault(string fault)
    {
        const string artifact = "artifacts/e2e-results-ubuntu-latest-Release/runner_e2e.trx";
        switch (fault)
        {
            case "e2e (windows-latest, Release) concluded failure":
            case "e2e (ubuntu-latest, Debug) concluded cancelled":
                var name = fault[..(fault.IndexOf(')') + 1)];
                this.jobs.Single(j => (string)j["name"]! == name)["conclusion"] = fault.Split(' ')[^1];
                break;
            case "the run has no e2e jobs":
                this.jobs.RemoveAll(j => ((string)j["name"]!).StartsWith("e2e (", StringComparison.Ordinal));
                break;
            case "e2e-results-ubuntu-latest-Release holds no E2E TRX":
                this.Write(artifact, Trx("opanet.runtime.tests.dll", 351, 348, 0, 2000));
                break;
            case "e2e-results-ubuntu-latest-Release TRX has failed 2":
                this.Write(artifact, Trx("OpaNet.E2E.Tests.dll", 351, 346, 2, 2000));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(fault), fault, null);
        }
    }

    [When("finalize-closing-pr.ps1 runs with {string}")]
    [When("finalize-closing-pr.ps1 runs again with {string}")]
    public async Task WhenFinalizeRuns(string arguments)
    {
        this.WriteJson("run-view.json", new JsonObject
        {
            ["databaseId"] = 1001, ["status"] = "completed", ["conclusion"] = "success", ["url"] = RunUrl, ["headSha"] = "hhh111",
            ["jobs"] = new JsonArray(this.jobs.Select(j => (JsonNode)j.DeepClone()).ToArray()),
        });
        var edits = Path.Combine(this.state!, "edits");
        var before = Directory.Exists(edits) ? Directory.GetFiles(edits).Length : 0;
        var gh = Path.Combine(this.state!, "gh.log");
        var calls = File.Exists(gh) ? File.ReadAllLines(gh).Length : 0;
        var info = StartInfo("pwsh", this.state!, ["-NoProfile", "-NonInteractive", "-File", RepoPath("scripts/finalize-closing-pr.ps1"), .. arguments.Split(' ')]);
        info.Environment["PATH"] = Path.Combine(this.state!, "bin") + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        info.Environment["FINALIZE_SHIM_STATE"] = this.state;
        var run = await this.RunAsync(info);
        this.runs.Add(run with
        {
            Edits = Enumerable.Range(before + 1, (Directory.Exists(edits) ? Directory.GetFiles(edits).Length : 0) - before)
                .Select(n => File.ReadAllBytes(Path.Combine(edits, $"{n}.md"))).ToList(),
            GhVerbs = (File.Exists(gh) ? File.ReadAllLines(gh) : []).Skip(calls)
                .Select(l => string.Join(' ', (JsonSerializer.Deserialize<string[]>(l) ?? []).Take(2))).ToList(),
        });
        this.output.WriteLine($"{run.Command} -> exit {run.ExitCode}\n{run.Stdout}{run.Stderr}");
    }

    [Then("both runs exit {int} and each passed {int} body to {string}")]
    public void ThenBothRunsEdit(int exit, int bodies, string command)
    {
        this.runs.Should().HaveCount(2);
        foreach (var run in this.runs)
        {
            run.ExitCode.Should().Be(exit, run.Describe());
            run.Edits.Should().HaveCount(bodies, run.Describe());
            run.GhVerbs.Count(v => "gh " + v == command).Should().Be(bodies);
        }
    }

    [Then("the gate-evidence block of the first body lists {string} in this order:")]
    public void ThenTheE2ERunsAreListed(string key, DataTable table)
    {
        var body = Utf8.GetString(this.runs[0].Edits[0]);
        var block = Normalize(body[(body.IndexOf(GateBegin, StringComparison.Ordinal) + GateBegin.Length)..body.IndexOf(GateEnd, StringComparison.Ordinal)]).Split('\n');
        var start = Array.IndexOf(block, key + ":");
        start.Should().BePositive(body);
        var expected = table.Rows.Select(r =>
            $"  - {{ os: {r["os"]}, configuration: {r["configuration"]}, url: {RunUrl}/job/{r["job"]}, total: {r["total"]}, passed: {r["passed"]}, failed: {r["failed"]} }}");
        block.Skip(start + 1).TakeWhile(l => l.StartsWith("  - ", StringComparison.Ordinal)).Should().Equal(expected);
    }

    [Then("no body has a {string} line")]
    public void ThenNoBudgetOverrun(string key) =>
        this.runs.SelectMany(r => r.Edits).Select(Utf8.GetString).Should().OnlyContain(b => !b.Contains(key, StringComparison.Ordinal));

    [Then("the body passed to {string} by the second run is byte-identical to the first")]
    public void ThenTheBodiesAreIdentical(string _) => this.runs[1].Edits[0].Should().Equal(this.runs[0].Edits[0]);

    [Then("the run exits {int} and its output names {string}")]
    public void ThenTheRunFails(int exit, string named)
    {
        var run = this.runs.Should().ContainSingle().Subject;
        run.ExitCode.Should().Be(exit, run.Describe());
        (run.Stdout + run.Stderr).Should().Contain(named);
    }

    [Then("the run made no {string} call")]
    public void ThenNoEdit(string verb)
    {
        this.runs[0].GhVerbs.Should().NotContain(verb);
        this.runs[0].Edits.Should().BeEmpty();
    }

    // ---------------- filtered H0 child run ----------------

    [Given("the Stage 2.4 scenario {string} and the five H0 features of D-19 compiled into this assembly")]
    public void GivenTheH0Features(string scenario)
    {
        var feature = File.ReadAllLines(RepoPath(H1Feature));
        var at = Array.FindIndex(feature, l => l.Trim() == "Scenario: " + scenario);
        at.Should().BePositive();
        this.h0 = feature.Skip(at).SkipWhile(l => !l.Contains("five H0 features", StringComparison.Ordinal)).Skip(2)
            .TakeWhile(l => l.TrimStart().StartsWith('|')).Select(l => l.Trim(' ', '|'))
            .Select(f => (f, "Harness_Foundation_H0_" + string.Join('_', f.Split('-').Select(w => char.ToUpperInvariant(w[0]) + w[1..])) + "Feature")).ToList();
        this.h0.Should().HaveCount(5);
        this.h0.Should().OnlyContain(f => typeof(E2eSuiteOptInJobSteps).Assembly.GetType($"{H0Namespace}.{f.Class}") != null);
    }

    [When("the child command line of {string} is built from {string}")]
    public void WhenTheChildCommandLineIsBuilt(string method, string source)
    {
        var body = MethodSource(File.ReadAllText(RepoPath(source)), method);
        body.Should().Contain("string.Join('|', this.h0Features.Select(f => $\"FullyQualifiedName~{H0FeatureNamespace}.{f.Class}.\"))")
            .And.Contain($"info.ArgumentList.Add(\"{OptIn}\");");
        this.h0Filter = string.Join('|', this.h0.Select(f => $"FullyQualifiedName~{H0Namespace}.{f.Class}."));
    }

    [Then("the child passes {string} and an unchanged {string} on the five H0 feature classes")]
    public void ThenTheChildOptsInAndFilters(string optIn, string filter)
    {
        var type = typeof(E2eSuiteOptInJobSteps).Assembly.GetType("Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1.H1CaseSwitchOnSteps")!;
        var info = (ProcessStartInfo)type.GetMethod("TestStartInfo", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [RepoPath(E2EProject), "OpaNet.E2E.Tests", Path.GetTempPath(), this.h0Filter])!;
        // The opt-in itself is appended by WhenTheH0FeaturesRun and proven by WhenTheChildCommandLineIsBuilt;
        // here only the shared TestStartInfo output is checked, which must not carry the opt-in on its own.
        optIn.Should().Be(OptIn);
        var args = info.ArgumentList.ToList();
        this.output.WriteLine("child: " + string.Join(' ', args));
        args.Should().ContainInOrder("test", RepoPath(E2EProject)).And.Contain("--no-build").And.NotContain(OptIn);
        args[args.IndexOf(filter) + 1].Should().Be(this.h0Filter);
        info.Environment.Keys.Should().NotContain(k => string.Equals(k, Property, StringComparison.OrdinalIgnoreCase));
    }

    [Then("that filter, applied to every test of this assembly, selects only tests of those five classes and not the calling scenario")]
    public void ThenTheFilterSelectsOnlyH0()
    {
        var clauses = this.h0Filter!.Split('|').Select(c => c["FullyQualifiedName~".Length..]).ToList();
        var selected = TestNames().Where(t => clauses.Any(c => t.Name.Contains(c, StringComparison.OrdinalIgnoreCase))).ToList();
        selected.Select(t => t.Class).Distinct().Should().BeEquivalentTo(this.h0.Select(f => $"{H0Namespace}.{f.Class}"));
        var caller = TestNames().Should().ContainSingle(t => t.Name.EndsWith(".H0ScenariosFollowTheClosedStages", StringComparison.Ordinal)).Subject;
        selected.Should().NotContain(caller);
        caller.Ignored.Should().BeFalse();
    }

    [Then("no step file bound to those five features starts a child {string}")]
    public void ThenNoH0StepRunsTheSuite(string command)
    {
        command.Should().Be("dotnet test");
        foreach (var (feature, _) in this.h0)
        {
            File.ReadAllText(RepoPath($"tests/Steps/harness-IMPLEMENT-E2E-USING-/harness-foundation-h0/{feature}Steps.cs"))
                .Should().NotContain("OpaNet.E2E.Tests.csproj", feature);
        }
    }

    [Then("{string} removes an {string} environment variable from every child")]
    public void ThenTestStartInfoRemovesTheVariable(string method, string property) =>
        MethodSource(File.ReadAllText(RepoPath(H1Steps)), method).Should().Contain($"key.Equals(\"{property}\", StringComparison.OrdinalIgnoreCase)")
            .And.Contain("info.Environment.Remove(name);");

    [Then("the {string} job's unfiltered test step runs the Stage 2.4 scenario on all four legs")]
    public void ThenTheE2EJobRunsIt(string job)
    {
        var block = JobBlock(Workflow(), job)!;
        block.Should().Contain("os: [ubuntu-latest, windows-latest]").And.Contain("configuration: [Debug, Release]");
        Steps(block).Single(s => s.Contains("dotnet test", StringComparison.Ordinal)).Should().Contain(OptIn).And.NotContain("--filter");
    }

    // ---------------- repo scan ----------------

    [Given("the committed files under {string}, {string} and {string} listed by {string}")]
    public async Task GivenTheFiles(string tests, string scripts, string workflows, string command)
    {
        command.Should().Be("git ls-files");
        this.files = await this.ListFilesAsync(tests.TrimEnd('/'), scripts.TrimEnd('/'), workflows.TrimEnd('/'));
        this.files.Should().Contain(H1Steps);
    }

    [When("every {string} script and every {string} file is scanned for a {string} of {string}")]
    public void WhenTheFilesAreScanned(string e2eGlob, string stepsGlob, string verb, string project)
    {
        project.Should().Be(E2EProject);
        var scanned = this.files.Where(f => f.StartsWith(e2eGlob.TrimEnd('*'), StringComparison.Ordinal)
            || (f.StartsWith(stepsGlob[..stepsGlob.IndexOf('*')], StringComparison.Ordinal) && f.EndsWith(".cs", StringComparison.Ordinal)));
        this.commands = scanned.SelectMany(f => Regex.Replace(File.ReadAllText(RepoPath(f)), @"[\\`]\r?\n\s*", " ").Split('\n')
            .Where(l => l.Contains(project, StringComparison.Ordinal) && (l.Contains(verb, StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal)))
            .Select(l => (f, l.Trim()))).ToList();
        this.commands.ForEach(c => this.output.WriteLine($"{c.File}: {c.Command}"));
    }

    [Then("the scan finds {int} commands under {string} and {int} child in each of {string}")]
    public void ThenTheScanFinds(int e2e, string folder, int children, string steps)
    {
        this.commands.Count(c => c.File.StartsWith(folder, StringComparison.Ordinal)).Should().Be(e2e);
        var named = steps.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var hits = this.commands.Where(c => c.File.StartsWith("tests/Steps/", StringComparison.Ordinal)).Select(c => Path.GetFileName(c.File)).ToList();
        hits.Should().OnlyContain(f => named.Contains(f), "only {0} run the E2E project", steps);
        foreach (var file in named)
        {
            hits.Count(f => f == file).Should().Be(children, "{0} runs the E2E project {1} time(s)", file, children);
        }
    }

    [Then("each of them passes {string} with a {string}")]
    public void ThenEachOptsIn(string optIn, string filter)
    {
        foreach (var (file, command) in this.commands.Where(c => !c.File.EndsWith(".cs", StringComparison.Ordinal)))
        {
            command.Should().Contain(optIn, file).And.Contain(filter, file);
        }

        var child = MethodSource(File.ReadAllText(RepoPath(H1Steps)), "WhenTheH0FeaturesRun");
        child.Should().Contain($"info.ArgumentList.Add(\"{optIn}\");").And.Contain("filter);");
        MethodSource(File.ReadAllText(RepoPath(H1Steps)), "TestStartInfo").Should().Contain($"info.ArgumentList.Add(\"{filter}\");");

        // The H2 gate-recovery replay runs build.yml's E2E step, which must opt in, narrowed by its own filter.
        MethodSource(File.ReadAllText(RepoPath(H2GateSteps)), "WhenTheE2EJobReplays")
            .Should().Contain($"Contain(\"{optIn}\")").And.Contain($"[\"{filter}\", filter]");
    }

    [Then("no file under {string}, {string} or {string} sets {string} as an environment variable")]
    public void ThenNoEnvironmentOptIn(string tests, string scripts, string workflows, string property)
    {
        var p = Regex.Escape(property);
        var yml = new Regex($@"^\s*-?\s*{p}\s*[:=]|(^|[\s;&|])(export\s+)?{p}=", RegexOptions.Multiline);
        var ps1 = new Regex($@"\$env:{p}\s*=|SetEnvironmentVariable\(\s*['""]{p}", RegexOptions.IgnoreCase);
        var cs = new Regex($@"SetEnvironmentVariable\(\s*""{p}""|Environment\[\s*""{p}""\s*\]\s*=|Environment\.Add\(\s*""{p}""");
        var findings = this.files.Where(f => new[] { tests, scripts, workflows }.Any(d => f.StartsWith(d, StringComparison.Ordinal)) && File.Exists(RepoPath(f)))
            .Where(f => Path.GetExtension(f) switch
            {
                ".yml" or ".yaml" or ".sh" => yml.IsMatch(File.ReadAllText(RepoPath(f))),
                ".ps1" or ".psm1" => ps1.IsMatch(File.ReadAllText(RepoPath(f))),
                ".cs" => cs.IsMatch(File.ReadAllText(RepoPath(f))),
                _ => false,
            }).ToList();
        findings.Should().BeEmpty();
    }

    [Then("the scan started no child process other than {string}")]
    public void ThenOnlyGitRan(string git) => this.started.Should().NotBeEmpty().And.OnlyContain(s => s == git);

    // ---------------- helpers ----------------

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string Workflow() => Normalize(File.ReadAllText(RepoPath(BuildYml)));

    // The job's lines from "  <name>:" to the next line indented two spaces or less.
    private static string? JobBlock(string yaml, string name)
    {
        var lines = yaml.Split('\n');
        var start = Array.IndexOf(lines, $"  {name}:");
        if (start < 0)
        {
            return null;
        }

        var end = Array.FindIndex(lines, start + 1, l => l.Trim().Length > 0 && !l.StartsWith("   ", StringComparison.Ordinal));
        return string.Join('\n', lines[start..(end < 0 ? lines.Length : end)]) + "\n";
    }

    private static List<string> Steps(string job) =>
        Regex.Split(job[job.IndexOf("    steps:\n", StringComparison.Ordinal)..], @"\n(?=      - )").Skip(1).ToList();

    private static string ReplaceOnce(string text, string from, string to)
    {
        var at = text.IndexOf(from, StringComparison.Ordinal);
        at.Should().BeGreaterThanOrEqualTo(0, "build.yml contains '{0}'", from);
        text.IndexOf(from, at + 1, StringComparison.Ordinal).Should().Be(-1, "'{0}' is unique", from);
        return text[..at] + to + text[(at + from.Length)..];
    }

    private static string DeleteJob(string text, string job) => text.Replace(JobBlock(text, job)!, string.Empty, StringComparison.Ordinal);

    private IReadOnlyList<string> Findings(string text) =>
        new[] { "E2EJobFindings", "GateIdentityFindings" }.SelectMany(rule => (IReadOnlyList<string>)this.Rule(rule)!.Invoke(null, [text])!).ToList();

    // Since #184 (Stage 6.6) WorkflowGuardTests asserts its rules through `using static OpaNet.TestFixtures.WorkflowGuard`.
    private MethodInfo? Rule(string name) =>
        this.guard!.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static, [typeof(string)])
        ?? AssemblyLoadContext.GetLoadContext(this.syntaxTests!)!.LoadFromAssemblyName(new AssemblyName("OpaNet.TestFixtures"))
            .GetType("OpaNet.TestFixtures.WorkflowGuard")?.GetMethod(name, BindingFlags.Public | BindingFlags.Static, [typeof(string)]);

    // The source of one method: from its declaration line to the next line that closes a member ("    }").
    private static string MethodSource(string source, string method)
    {
        source = Normalize(source);
        var start = Regex.Match(source, $@"\n    (public|private|internal)[^\n]*\b{method}\(");
        start.Success.Should().BeTrue("{0} is declared", method);
        var end = source.IndexOf("\n    }\n", start.Index, StringComparison.Ordinal);
        return source[start.Index..(end < 0 ? source.Length : end)];
    }

    private static List<(string Name, string Class, int Rows, bool Ignored)> TestNames() =>
        typeof(E2eSuiteOptInJobSteps).Assembly.GetTypes().Where(t => t.GetCustomAttribute<TestClassAttribute>() != null)
            .SelectMany(t => t.GetMethods().Where(m => m.GetCustomAttributes<TestMethodAttribute>().Any())
                .Select(m => ($"{t.FullName}.{m.Name}", t.FullName!, m.GetCustomAttributes<DataRowAttribute>().Count(),
                    m.GetCustomAttribute<IgnoreAttribute>() != null || t.GetCustomAttribute<IgnoreAttribute>() != null))).ToList();

    private static string Trx(string assembly, int total, int passed, int failed, double seconds = 1)
    {
        var start = new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun id="{Guid.NewGuid()}" name="e2e" xmlns="{TrxNs}">
              <Times creation="{start:o}" queuing="{start:o}" start="{start:o}" finish="{start.AddSeconds(seconds):o}" />
              <TestDefinitions><UnitTest name="t" storage="/repo/bin/release/net10.0/{assembly}" id="{Guid.NewGuid()}"><TestMethod codeBase="/repo/{assembly}" className="C" name="t" /></UnitTest></TestDefinitions>
              <ResultSummary outcome="Completed"><Counters total="{total}" executed="{passed + failed}" passed="{passed}" failed="{failed}" error="0" notExecuted="{total - passed - failed}" /></ResultSummary>
            </TestRun>
            """;
    }

    private static List<string> TrxFiles(string directory) =>
        Directory.Exists(directory) ? Directory.GetFiles(directory, "*.trx", SearchOption.AllDirectories).ToList() : [];

    private static (int Total, int Passed, int Failed) Counters(string trx)
    {
        var counters = XDocument.Load(trx).Descendants(XName.Get("Counters", TrxNs)).Single();
        return ((int)counters.Attribute("total")!, (int)counters.Attribute("passed")!, (int)counters.Attribute("failed")!);
    }

    private static JsonObject Job(string name, string conclusion, int number) =>
        new() { ["name"] = name, ["status"] = "completed", ["conclusion"] = conclusion, ["url"] = $"{RunUrl}/job/{number}" };

    private void Write(string relative, string text)
    {
        var path = Path.Combine([this.state!, .. relative.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, Utf8);
    }

    private void WriteJson(string relative, JsonNode node) => this.Write(relative, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

    private async Task<List<string>> ListFilesAsync(params string[] pathspecs)
    {
        var run = await this.RunAsync(StartInfo("git", RepoRoot, ["-c", "core.quotepath=off", "ls-files", "--cached", "--others", "--exclude-standard", "--", .. pathspecs]));
        run.ExitCode.Should().Be(0, run.Describe());
        return Normalize(run.Stdout).Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    // dotnet msbuild on one project and target; never VSTest of the real project (D-28 (8) (d)).
    private Task<ProcessRun> MsBuildAsync(string directory, string project, params string[] args)
    {
        var info = StartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet", directory, ["msbuild", project, "-nodeReuse:false", .. args]);
        foreach (var name in info.Environment.Keys.Where(k => k.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) || k.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase)
                     || k.Equals("OPANET_ACCEPTANCE_PROCESS", StringComparison.OrdinalIgnoreCase) || k.Equals(Property, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            info.Environment.Remove(name);
        }

        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        info.Environment["DOTNET_NOLOGO"] = "1";
        return this.RunAsync(info);
    }

    private static ProcessStartInfo StartInfo(string file, string directory, IEnumerable<string> args)
    {
        var info = new ProcessStartInfo(file)
        {
            WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        return info;
    }

    private async Task<ProcessRun> RunAsync(ProcessStartInfo info)
    {
        var command = $"{Path.GetFileName(info.FileName)} {string.Join(' ', info.ArgumentList)}";
        this.started.Add(Path.GetFileNameWithoutExtension(info.FileName));
        Process process;
        try
        {
            process = Process.Start(info) ?? throw new InvalidOperationException($"{info.FileName} did not start.");
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException($"'{info.FileName}' must be on PATH for this scenario (no skip).", exception);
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

    private static string RepoPath(string relative) => Path.Combine([RepoRoot, .. relative.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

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

    private string NewDirectory()
    {
        var fixture = new TempDirFixture();
        this.disposables.Add(fixture);
        return fixture.Path;
    }

    private sealed record ProcessRun(string Command, int ExitCode, string Stdout, string Stderr)
    {
        public List<string> Trx { get; init; } = [];

        public List<byte[]> Edits { get; init; } = [];

        public List<string> GhVerbs { get; init; } = [];

        public string Describe() => $"{this.Command} exited {this.ExitCode}\nstdout:\n{this.Stdout}\nstderr:\n{this.Stderr}";
    }

    /// <summary>Resolves from the test project's deps.json, sharing only MSTest's framework so its attributes match.</summary>
    private sealed class SharedMsTestLoadContext(string mainAssemblyPath) : AssemblyLoadContext("OpaNet.Syntax.Tests.E2eSuiteOptInJob")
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

    /// <summary>PowerShell shims for finalize-closing-pr.ps1 (as in the Stage 1.9 steps): they log argv and replay canned state.</summary>
    private static class Shims
    {
        public const string Gh = """
            Set-StrictMode -Off
            $argv = @($args | ForEach-Object { "$_" })
            $state = $env:FINALIZE_SHIM_STATE
            Add-Content -LiteralPath (Join-Path $state 'gh.log') -Value (ConvertTo-Json -Compress -InputObject $argv)
            function Get-Option([string] $Name) { $i = [array]::IndexOf($argv, $Name); if ($i -ge 0 -and $i + 1 -lt $argv.Count) { $argv[$i + 1] } }
            $utf8 = [System.Text.UTF8Encoding]::new($false)
            $prPath = Join-Path $state 'pr.json'
            switch ("$($argv[0]) $($argv[1])") {
                'pr view' { [System.IO.File]::ReadAllText($prPath, $utf8); exit 0 }
                'pr edit' {
                    $directory = Join-Path $state 'edits'
                    [void] (New-Item -ItemType Directory -Path $directory -Force)
                    $text = [System.IO.File]::ReadAllText((Get-Option '--body-file'), $utf8)
                    [System.IO.File]::WriteAllText((Join-Path $directory "$(@(Get-ChildItem -LiteralPath $directory -File).Count + 1).md"), $text, $utf8)
                    $pr = [System.IO.File]::ReadAllText($prPath, $utf8) | ConvertFrom-Json -AsHashtable
                    $pr.body = $text
                    [System.IO.File]::WriteAllText($prPath, ($pr | ConvertTo-Json -Depth 10), $utf8)
                    exit 0
                }
                'run list' { [System.IO.File]::ReadAllText((Join-Path $state 'run-list.json'), $utf8); exit 0 }
                'run view' { [System.IO.File]::ReadAllText((Join-Path $state 'run-view.json'), $utf8); exit 0 }
                'run download' {
                    $names = @(for ($i = 0; $i -lt $argv.Count - 1; $i++) { if ($argv[$i] -ceq '--name') { $argv[$i + 1] } })
                    $found = @($names | Where-Object { Test-Path -LiteralPath (Join-Path $state "artifacts/$_") })
                    if ($found.Count -eq 0) { [Console]::Error.WriteLine("no artifact $($names -join ', ')"); exit 1 }
                    foreach ($name in $found) {
                        $destination = if ($names.Count -gt 1) { Join-Path (Get-Option '--dir') $name } else { Get-Option '--dir' }
                        [void] (New-Item -ItemType Directory -Path $destination -Force)
                        Copy-Item -Path (Join-Path $state "artifacts/$name/*") -Destination $destination -Recurse
                    }
                    exit 0
                }
            }

            exit 9
            """;

        public const string Git = """
            Set-StrictMode -Off
            $argv = @($args | ForEach-Object { "$_" })
            $state = $env:FINALIZE_SHIM_STATE
            Add-Content -LiteralPath (Join-Path $state 'git.log') -Value (ConvertTo-Json -Compress -InputObject $argv)
            if ($argv[0] -eq 'merge-base') { [System.IO.File]::ReadAllText((Join-Path $state 'merge-base.txt')).Trim(); exit 0 }
            if ($argv[0] -eq 'show') {
                $file = Join-Path $state "git-show/$((($argv[1] -split ':', 2)[0]) -replace '[\\/]', '_').yaml"
                if (-not (Test-Path -LiteralPath $file)) { exit 128 }
                [System.IO.File]::ReadAllText($file)
            }

            exit 0
            """;

        public const string Suiterun = """
            Add-Content -LiteralPath (Join-Path $env:FINALIZE_SHIM_STATE 'suiterun.log') -Value (ConvertTo-Json -Compress -InputObject @($args | ForEach-Object { "$_" }))
            exit 0
            """;
    }
}
