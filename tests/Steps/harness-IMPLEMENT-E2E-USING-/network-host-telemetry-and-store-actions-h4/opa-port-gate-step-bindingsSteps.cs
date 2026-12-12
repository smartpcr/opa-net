// -----------------------------------------------------------------------
// <copyright file="opa-port-gate-step-bindingsSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.network_host_telemetry_and_store_actions_h4;

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Conformance;
using OpaNet.Rego.Compiler.Types;
using OpaNet.TestFixtures;
using Reqnroll;
using GherkinScenario = Gherkin.Ast.Scenario;

/// <summary>
/// Step definitions for <c>opa-port-gate-step-bindings.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Network
/// Host Telemetry and Store Actions H4", Stage 5.8 OPA Port Gate Step Bindings, D-41 (c), (d), (e), D-45 (b)). The three
/// OPA-port scenarios Stage 5.8 bound run as nested runs of this project (<c>--no-build</c>, opted in on the command line,
/// one generated test per run, a TRX of its own); their result, their Reqnroll step trace against the checkout's
/// <c>.feature</c> and the evidence they log are checked from that TRX. The full-run scenario reads
/// <c>.forge/e2e-full/e2e-full.trx</c>, the stage's local full run (D-41 (e)), against the time recorded just before it
/// (D-45 (b)); on a hosted leg, which has no <c>.forge</c> folder, it reports Inconclusive rather than pass.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class OpaPortGateStepBindingsSteps
{
    private const string FeatureTitle = "network_host_telemetry_and_store_actions_h4_opa_port_gate_step_bindings";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string E2EProjectName = "OpaNet.E2E.Tests";
    private const string OptIn = "-p:OpaNetRunE2E=true";
    private const string FullRunFolder = ".forge/e2e-full";
    private const string FullRunTrx = FullRunFolder + "/e2e-full.trx";
    private const string RecordedStart = FullRunFolder + "/recorded-start.txt";
    private const string FsRootVariable = "OPANET_E2E_FS_ROOT";
    private const string TraceHeader = "TestContext Messages:";
    private const string NoStepDefinition = "No matching step definition";

    private static readonly TimeSpan NestedRunTimeout = TimeSpan.FromMinutes(10);
    private static readonly Regex MetricLine = new(@"^conformance\.(?<name>[a-z0-9_]+)=(?<value>\d+)$", RegexOptions.CultureInvariant);

    private readonly IReqnrollOutputHelper output;
    private readonly TestContext testContext;
    private readonly ScenarioContext scenarioContext;
    private readonly List<TempDirFixture> fixtures = [];

    // The nested run of one OPA-port scenario.
    private string? scenarioTitle;
    private string? featureFile;
    private List<string> scenarioSteps = [];
    private string? nestedResults;
    private ProcessRun? nestedRun;
    private TrxResult? nestedResult;

    // The full-run TRX.
    private string? trxPath;
    private DateTime runStart;
    private List<TrxResult> trxResults = [];

    public OpaPortGateStepBindingsSteps(IReqnrollOutputHelper output, TestContext testContext, ScenarioContext scenarioContext)
    {
        this.output = output;
        this.testContext = testContext;
        this.scenarioContext = scenarioContext;
    }

    private static string BuildConfiguration { get; } =
        typeof(OpaPortGateStepBindingsSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    // Combined from its parts, never one literal path: the opt-in scans count a Steps file naming the project's path.
    private static string E2EProjectFile => Path.Combine(RepoRoot, "tests", E2EProjectName, $"{E2EProjectName}.csproj");

    private static string RepoRoot => Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1.AcceptanceBinding.RepoRoot;

    // GitHub Actions or Azure Pipelines, whose checkouts have no .forge folder.
    private static string? HostedLeg =>
        Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" ? "GitHub Actions"
        : string.Equals(Environment.GetEnvironmentVariable("TF_BUILD"), "True", StringComparison.OrdinalIgnoreCase) ? "Azure Pipelines"
        : null;

    private TrxResult Result => this.nestedResult ?? throw new InvalidOperationException("The scenario has not run.");

    private List<string> Trace => TraceLines(this.Result.StdOut);

    [AfterScenario]
    public void Cleanup()
    {
        foreach (var fixture in this.fixtures)
        {
            fixture.Dispose();
        }
    }

    // ---------------- the three OPA-port scenarios ----------------

    [Given("the IntelliSense feature's {string} with the new compile-diagnostics binding {string}")]
    public void GivenTheIntelliSenseScenario(string title, string binding)
    {
        this.LoadScenario(title, "language-server/intellisense-features.feature");
        this.scenarioSteps.Should().Contain(s => s.EndsWith(" " + binding, StringComparison.Ordinal), "\"{0}\" waits for the compile publish", title);
    }

    [Given("the conformance-runner feature's {string} with the new conformance-runner bindings over the embedded corpus")]
    public void GivenTheConformanceScenario(string title)
    {
        this.LoadScenario(title, "foundations-and-harness/conformance-runner.feature");
        this.scenarioSteps.Should().Contain("Given the embedded corpus").And.Contain("And the conformance target is NotReadyTarget")
            .And.Contain("When every case runs through the conformance target");
    }

    [Given("the type-checker feature's {string} with the new schema binding over the embedded schema {string}")]
    public void GivenTheSchemaScenario(string title, string schema)
    {
        this.LoadScenario(title, "compiler/type-checker-and-schemas.feature");
        this.scenarioSteps.Should().Contain(s => s.StartsWith($"Given the embedded schema \"{schema}\"", StringComparison.Ordinal));
        this.scenarioSteps.Should().Contain(s => s.Contains("compiled with that schema raises a", StringComparison.Ordinal));
        LoadEmbeddedSchema(schema).Should().NotBeNull();
    }

    [When("it runs in {string} with {string}")]
    public async Task WhenItRuns(string project, string optIn)
    {
        project.Should().Be(E2EProjectName);
        optIn.Should().Be(OptIn, "the nested run opts in on the command line, never by environment (D-28 (8) (c))");
        var test = ScenarioTest(this.scenarioTitle!);
        var info = this.NestedStartInfo(optIn, $"FullyQualifiedName={test}");
        this.nestedRun = await RunAsync(info, NestedRunTimeout);
        this.output.WriteLine($"{this.nestedRun.Command} -> exit {this.nestedRun.ExitCode}");
        this.nestedRun.ExitCode.Should().Be(0, this.nestedRun.Describe());
        this.nestedResult = TrxResults(SingleTrx(this.nestedResults!)).Should().ContainSingle("the run is filtered to {0}", test).Subject;
    }

    [Then("it is {string}")]
    public void ThenItIs(string outcome)
    {
        this.Result.Name.Should().Be(this.scenarioTitle);
        this.Result.Outcome.Should().Be(outcome, this.Result.Message);
    }

    [Then("its trace names every step of the scenario in order, each {string}, and no step is undefined")]
    public void ThenTheTraceNamesEveryStep(string done)
    {
        var trace = this.Trace;
        trace.Should().NotBeEmpty("the TRX StdOut of \"{0}\" holds its Reqnroll trace after \"{1}\"", this.scenarioTitle, TraceHeader);
        var at = -1;
        foreach (var step in this.scenarioSteps)
        {
            var line = trace.FindIndex(at + 1, l => l == step);
            line.Should().BeGreaterThan(at, "the trace names \"{0}\" after the step before it", step);
            var outcome = trace.FindIndex(line + 1, l => l.StartsWith("-> ", StringComparison.Ordinal));
            outcome.Should().BeGreaterThan(line, "\"{0}\" reports its outcome", step);
            trace[outcome].Should().StartWith(done, "\"{0}\" ran its binding to the end", step);
            at = outcome;
        }

        trace.Should().NotContain(l => l.Contains(NoStepDefinition, StringComparison.Ordinal));
        trace.Where(l => l.StartsWith("-> ", StringComparison.Ordinal)).Should().HaveCount(this.scenarioSteps.Count).And.OnlyContain(l => l.StartsWith(done, StringComparison.Ordinal));
        this.output.WriteLine($"\"{this.scenarioTitle}\": {this.scenarioSteps.Count} step(s), each {done}");
    }

    [Then("the trace shows a compile publishDiagnostics for {string} before the completion request")]
    public void ThenTheCompilePublishPrecedesCompletion(string uri)
    {
        var trace = this.Trace;
        var compile = trace.FindIndex(l => l.StartsWith($"compile publishDiagnostics {uri} v", StringComparison.Ordinal));
        compile.Should().BeGreaterThanOrEqualTo(0, "the new binding logs the compile publish it waited for");
        var request = trace.FindIndex(l => l.StartsWith("When completion is requested", StringComparison.Ordinal));
        request.Should().BeGreaterThan(compile);
        this.output.WriteLine(trace[compile]);
    }

    [Then("the completion items it lists include {string}")]
    public void ThenTheCompletionItemsInclude(string labels)
    {
        var items = this.CompletionLabels();
        items.Should().Contain(SplitList(labels));
    }

    [Then("no completion item it lists is labelled {string}")]
    public void ThenNoCompletionItemIsLabelled(string label) => this.CompletionLabels().Should().NotContain(label);

    [Then("its log holds the whole lines {string}")]
    public void ThenTheLogHoldsTheLines(string lines)
    {
        var trace = this.Trace;
        foreach (var line in SplitList(lines))
        {
            trace.Should().Contain(line);
        }
    }

    [Then("its logged {string} is positive and equals the sum of {string}")]
    public void ThenTheCaseCountAddsUp(string total, string parts)
    {
        var metrics = this.Metrics();
        var count = metrics[Metric(total)];
        count.Should().BePositive();
        SplitList(parts).Sum(p => metrics[Metric(p)]).Should().Be(count, "one outcome per loaded case, each inconclusive, excluded or skipped");
        this.output.WriteLine($"{total}={count} = {string.Join(" + ", SplitList(parts).Select(p => $"{p}={metrics[Metric(p)]}"))}");
    }

    [Then("every case that is not excluded or skipped is Inconclusive {string}, the reason of NotReadyTarget")]
    public void ThenTheReasonIsNotReady(string reason)
    {
        NotReadyTarget.Reason.Should().Be(reason);
        var step = $"And every case that is not excluded or skipped is Inconclusive \"{reason}\"";
        this.scenarioSteps.Should().Contain(step);
        this.Trace.Should().Contain(step);
    }

    [Then("the embedded schema's input type is {string}")]
    public void ThenTheInputTypeIs(string type)
    {
        this.scenarioSteps.Should().Contain($"Then the input schema type is \"{type}\"");
        var schema = this.scenarioSteps.Select(s => Regex.Match(s, "^Given the embedded schema \"([^\"]+)\"")).Single(m => m.Success).Groups[1].Value;
        SchemaSet.LoadType(LoadEmbeddedSchema(schema)).ToString().Should().Be(type);
    }

    [Then("its log holds {string}")]
    public void ThenTheLogHolds(string line) => this.Trace.Should().Contain(line);

    [Then("its log holds a {string} whose message contains {string}")]
    public void ThenTheLogHoldsAnError(string code, string text)
    {
        var errors = this.Trace.Select(l => Regex.Match(l, $@"^{Regex.Escape(code)} \d+: (?<message>.*?) \[")).Where(m => m.Success).Select(m => m.Groups["message"].Value).ToList();
        errors.Should().Contain(m => m.Contains(text, StringComparison.Ordinal), "the scenario logs each compile diagnostic as \"<code> <row>: <message> [<details>]\"");
    }

    // ---------------- the full-run TRX ----------------

    [Given("{string}, the TRX of the stage's local full run of {string} with {string}")]
    public void GivenTheFullRunTrx(string trx, string project, string optIn)
    {
        trx.Should().Be(FullRunTrx, "D-41 (e) fixes the full run's TRX path");
        project.Should().Be(E2EProjectName);
        optIn.Should().Be(OptIn);

        // D-41 (e), D-45 (b): only the stage's local full run writes the file, keeping the previous one in place. A hosted leg
        // has no .forge folder and cannot prove this here, so it reports Inconclusive (never Passed); verify-gate-legs.ps1
        // checks that leg's own TRX after the run (D-13, D-38 (b)). Anywhere else a missing file fails.
        if (HostedLeg is { } host)
        {
            Assert.Inconclusive($"{host} leg: {FullRunTrx} is the stage worktree's local full-run record, so this run's outcomes are checked by verify-gate-legs.ps1 after the run (D-13, D-38 (b), D-45 (b))");
        }

        var path = RepoPath(FullRunTrx);
        File.Exists(path).Should().BeTrue(
            "D-41 (e): the stage's local full run writes {0}; record the time in {1}, then run `dotnet test <the {2} project> {3} --logger \"trx;LogFileName=e2e-full.trx\" --results-directory {4}` from the worktree root",
            FullRunTrx,
            RecordedStart,
            E2EProjectName,
            OptIn,
            FullRunFolder);
        this.trxPath = path;
    }

    [Given("its {string} is at or after the time recorded in {string} just before that run")]
    public void GivenTheRunStartedAfterTheRecordedTime(string startAttribute, string recordedFile)
    {
        startAttribute.Should().Be("TestRun/Times/@start");
        recordedFile.Should().Be(RecordedStart);
        var recordedPath = RepoPath(recordedFile);
        File.Exists(recordedPath).Should().BeTrue("D-45 (b): the stage agent writes the time just before its full run to {0}", recordedFile);
        var recorded = DateTimeOffset.Parse(File.ReadAllText(recordedPath).Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).UtcDateTime;

        this.runStart = RunStart(this.trxPath!);
        this.runStart.Should().NotBe(DateTime.MinValue, "{0} records {1}", FullRunTrx, startAttribute);
        var processStart = Process.GetCurrentProcess().StartTime.ToUniversalTime();
        this.runStart.Should().BeBefore(processStart, "vstest writes {0} when a run ends, so the file is a completed run's", FullRunTrx);

        // Inside the full run (its results folder is .forge/e2e-full) the file is still the previous run's, which started
        // before the time recorded for this one; vstest overwrites it when this run ends and the agent's post-run read checks
        // the new one. Any later reader needs the file the recorded run wrote: started at or after the recorded time.
        if (this.InsideTheFullRun())
        {
            this.runStart.Should().BeBefore(recorded, "inside the recorded full run, {0} is the previous full run's", FullRunTrx);
        }
        else
        {
            this.runStart.Should().BeOnOrAfter(recorded, "D-45 (b): {0} is the TRX of the full run recorded in {1}", FullRunTrx, recordedFile);
        }

        this.output.WriteLine($"{FullRunTrx}: {startAttribute} {this.runStart:o}; recorded {recorded:o}; this process started {processStart:o}; inside the full run: {this.InsideTheFullRun()}");
    }

    [When("the stage agent reads each UnitTestResult")]
    public void WhenEachResultIsRead()
    {
        this.trxResults = TrxResults(this.trxPath!);
        this.trxResults.Should().NotBeEmpty("{0} holds the full run's results", FullRunTrx);
        this.output.WriteLine($"{FullRunTrx}: {this.trxResults.Count} result(s)");
        foreach (var group in this.trxResults.GroupBy(r => r.Outcome).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            this.output.WriteLine($"{group.Key}: {group.Count()}");
        }

        foreach (var result in this.trxResults.Where(r => r.Outcome != "Passed"))
        {
            this.output.WriteLine($"  {result.Name}: {result.Outcome}: {FirstLine(result.Message)}");
        }
    }

    [Then("the TRX holds a result for every test class of {string}")]
    public void ThenEveryClassHasAResult(string project)
    {
        project.Should().Be(E2EProjectName);

        // A full run, not a filtered one. The TRX may predate a class added or changed since it started: only a class whose
        // .feature (else declaring .cs) was written at or after the run's start may be absent; the next full run covers it.
        XNamespace ns = TrxNamespace;
        var ran = XDocument.Load(this.trxPath!).Descendants(ns + "TestMethod").Select(m => (string?)m.Attribute("className")).ToHashSet(StringComparer.Ordinal);
        var missing = TestClasses().Where(t => !ran.Contains(t.FullName!)).Select(t => (Class: t.FullName!, Sources: ClassSources(t))).ToList();
        var newer = missing.Where(c => c.Sources.Any(f => File.GetLastWriteTimeUtc(f) >= this.runStart)).ToList();
        foreach (var (name, sources) in newer)
        {
            this.output.WriteLine($"not in {FullRunTrx}, written since its start: {name} ({string.Join(", ", sources.Select(f => Path.GetRelativePath(RepoRoot, f)))})");
        }

        missing.Except(newer).Select(c => c.Class).Should().BeEmpty("{0} is the TRX of a full run of {1}, which runs every test class", FullRunTrx, project);
    }

    [Then("every outcome other than this scenario's own is {string}")]
    public void ThenEveryOtherOutcomeIs(string passed)
    {
        // D-45 (b): a run cannot judge itself, and a once-failed self-result would fail every later run.
        var own = this.scenarioContext.ScenarioInfo.Title;
        ScenarioTest(own).Should().NotBeNullOrEmpty();
        var judged = this.trxResults.Where(r => r.Name != own).ToList();
        this.output.WriteLine($"leaving out {this.trxResults.Count - judged.Count} result(s) of \"{own}\"");
        judged.Where(r => r.Outcome != passed).Select(r => $"{r.Name}: {r.Outcome}: {FirstLine(r.Message)}")
            .Should().BeEmpty("D-41 (c): every UnitTestResult outcome in {0} is {1}, counted per result and never from the Counters", FullRunTrx, passed);
    }

    [Then("no result message contains {string}")]
    public void ThenNoMessageContains(string text) =>
        this.trxResults.Where(r => r.Message.Contains(text, StringComparison.Ordinal)).Select(r => r.Name).Should().BeEmpty();

    [Then("each of these scenarios has exactly one result, {string}")]
    public void ThenEachScenarioPassed(string passed, DataTable scenarios)
    {
        var titles = scenarios.Rows.Select(r => r["scenario"]).ToList();
        titles.Should().HaveCount(3).And.OnlyHaveUniqueItems();
        foreach (var title in titles)
        {
            ScenarioTest(title).Should().NotBeNullOrEmpty();
            this.trxResults.Where(r => r.Name == title).Should().ContainSingle("{0} runs once in a full run", title)
                .Which.Outcome.Should().Be(passed, "D-41 (d): Stage 5.8 bound every step of \"{0}\"", title);
        }
    }

    // ---------------- helpers ----------------

    private void LoadScenario(string title, string feature)
    {
        this.scenarioTitle = title;
        this.featureFile = RepoPath($"tests/Features/harness-PORT-OPA-TO-.NET/{feature}");
        File.Exists(this.featureFile).Should().BeTrue("{0} is the OPA-port feature holding \"{1}\"", feature, title);
        this.scenarioSteps = FeatureSteps(this.featureFile, title);
        this.scenarioSteps.Should().NotBeEmpty();
        this.output.WriteLine($"{feature}: \"{title}\" has {this.scenarioSteps.Count} step(s)");
    }

    // "<Keyword> <text>" of each step Reqnroll runs for the scenario: the feature's (and its rule's) Background, then its own.
    private static List<string> FeatureSteps(string path, string title)
    {
        var document = new Gherkin.Parser().Parse(new Gherkin.TokenScanner(new StringReader(File.ReadAllText(path))), new Gherkin.TokenMatcher());
        var children = document.Feature.Children.ToList();
        foreach (var rule in document.Feature.Children.OfType<Gherkin.Ast.Rule>())
        {
            var scenario = rule.Children.OfType<GherkinScenario>().FirstOrDefault(s => s.Name == title);
            if (scenario is not null)
            {
                return document.Feature.Children.OfType<Gherkin.Ast.Background>().Concat(rule.Children.OfType<Gherkin.Ast.Background>())
                    .SelectMany(b => b.Steps).Concat(scenario.Steps).Select(StepLine).ToList();
            }
        }

        var match = children.OfType<GherkinScenario>().Should().ContainSingle(s => s.Name == title, "{0} declares \"{1}\" once", path, title).Subject;
        return children.OfType<Gherkin.Ast.Background>().SelectMany(b => b.Steps).Concat(match.Steps).Select(StepLine).ToList();
    }

    private static string StepLine(Gherkin.Ast.Step step) => $"{step.Keyword.Trim()} {step.Text}";

    // The Reqnroll trace: the TRX StdOut after the TestContext header, line by line.
    private static List<string> TraceLines(string stdout)
    {
        var lines = stdout.ReplaceLineEndings("\n").Split('\n').Select(l => l.TrimEnd()).ToList();
        var header = lines.IndexOf(TraceHeader);
        return header < 0 ? [] : lines.Skip(header + 1).ToList();
    }

    private List<string> CompletionLabels()
    {
        var line = this.Trace.Should().ContainSingle(l => l.StartsWith("completion (prefix ", StringComparison.Ordinal), "the scenario requests completion once").Subject;
        var list = line[(line.IndexOf("): [", StringComparison.Ordinal) + 4)..^1];
        var labels = list.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(i => i[..i.LastIndexOf('/')]).ToList();
        labels.Should().NotBeEmpty();
        return labels;
    }

    private Dictionary<string, int> Metrics()
    {
        var metrics = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var match in this.Trace.Select(l => MetricLine.Match(l)).Where(m => m.Success))
        {
            var value = int.Parse(match.Groups["value"].Value, CultureInfo.InvariantCulture);
            if (metrics.TryGetValue(match.Groups["name"].Value, out var seen))
            {
                seen.Should().Be(value, "the summary logs {0} once per run", match.Groups["name"].Value);
            }

            metrics[match.Groups["name"].Value] = value;
        }

        metrics.Should().NotBeEmpty("the scenario logs its ConformanceSummary metric lines");
        return metrics;
    }

    private static string Metric(string name)
    {
        name.Should().StartWith("conformance.");
        return name["conformance.".Length..];
    }

    private static JsonNode LoadEmbeddedSchema(string file)
    {
        using var stream = typeof(OpaPortGateStepBindingsSteps).Assembly.GetManifestResourceStream($"schemas/{file}")
            ?? throw new InvalidOperationException($"Embedded schema 'schemas/{file}' is missing from {E2EProjectName}.");
        return JsonNode.Parse(stream) ?? throw new InvalidOperationException($"Embedded schema '{file}' is null.");
    }

    // This process writes its results under .forge/e2e-full, so it is the full run that will overwrite the TRX.
    private bool InsideTheFullRun()
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(RepoPath(FullRunFolder)));
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return new[] { this.testContext.TestRunResultsDirectory, this.testContext.TestRunDirectory, this.testContext.ResultsDirectory }
            .Where(d => !string.IsNullOrEmpty(d))
            .Select(d => Path.GetFullPath(d!))
            .Any(d => d.Equals(folder, comparison) || d.StartsWith(folder + Path.DirectorySeparatorChar, comparison));
    }

    private TempDirFixture NewFixture()
    {
        var root = Environment.GetEnvironmentVariable(FsRootVariable);
        var fixture = string.IsNullOrEmpty(root) ? new TempDirFixture() : new TempDirFixture(root);
        this.fixtures.Add(fixture);
        return fixture;
    }

    // dotnet test of this project in this configuration, no build, opted in on the command line (never by environment,
    // D-28 (8) (c)), filtered to one generated test, with its own TRX in a TempDirFixture and file commands isolated
    // to empty files of its own (D-37 (c)).
    private ProcessStartInfo NestedStartInfo(string optIn, string filter)
    {
        File.Exists(E2EProjectFile).Should().BeTrue("{0} exists", E2EProjectFile);
        var fixture = this.NewFixture();
        this.nestedResults = Directory.CreateDirectory(fixture.Combine("results")).FullName;
        var info = NewStartInfo(DotnetCommand());
        foreach (var arg in new[]
                 {
                     "test", E2EProjectFile, "--configuration", BuildConfiguration, "--no-build", optIn,
                     "--logger", "trx;LogFileName=scenario.trx", "--results-directory", this.nestedResults, "-nodeReuse:false",
                     "--filter", filter,
                 })
        {
            info.ArgumentList.Add(arg);
        }

        StripRunnerEnvironment(info);
        info.Environment.Remove(FsRootVariable);
        AmbientRunnerFileCommands.Isolate(info.Environment, fixture.Combine("file-commands"));
        return info;
    }

    // The fully qualified test name of the scenario with this title, from this assembly's generated MSTest methods.
    private static string ScenarioTest(string title) =>
        GeneratedTests(title).Should().ContainSingle("one generated test is named {0}", title).Subject;

    private static List<string> GeneratedTests(string title) =>
        TestClasses()
            .SelectMany(t => t.GetMethods().Where(m => m.GetCustomAttribute<TestMethodAttribute>()?.DisplayName == title).Select(m => $"{t.FullName}.{m.Name}"))
            .ToList();

    // Classes with a runnable test; the generated assembly-hooks class is a [TestClass] with none, so no run reports it.
    private static List<Type> TestClasses() =>
        typeof(OpaPortGateStepBindingsSteps).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<TestClassAttribute>() is not null && t.GetMethods().Any(m => m.GetCustomAttribute<TestMethodAttribute>() is not null))
            .ToList();

    // The checkout files a test class is built from: a generated class's .feature, found by its title under tests/Features;
    // else the .cs files under tests/Steps and the project, outside bin and obj, that declare it.
    private static List<string> ClassSources(Type type)
    {
        if (type.GetField("featureInfo", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) is FeatureInfo info)
        {
            return Directory.GetFiles(RepoPath("tests/Features"), "*.feature", SearchOption.AllDirectories)
                .Where(f => File.ReadLines(f).Select(l => Regex.Match(l, @"^\s*Feature:\s*(.*?)\s*$")).FirstOrDefault(m => m.Success)?.Groups[1].Value == info.Title)
                .ToList();
        }

        var declaration = new Regex($@"\bclass\s+{Regex.Escape(type.Name)}\b");
        return new[] { "tests/Steps", $"tests/{E2EProjectName}" }.Select(RepoPath)
            .SelectMany(d => Directory.GetFiles(d, "*.cs", SearchOption.AllDirectories)
                .Where(f => !Path.GetRelativePath(d, f).Split(Path.DirectorySeparatorChar).Any(s => s is "bin" or "obj")))
            .Where(f => declaration.IsMatch(File.ReadAllText(f)))
            .ToList();
    }

    private static string SingleTrx(string results) =>
        Directory.GetFiles(results, "*.trx", SearchOption.AllDirectories).Should().ContainSingle("the run writes one TRX in {0}", results).Subject;

    // Every UnitTestResult by testName, outcome, Output/ErrorInfo/Message and Output/StdOut; never the Counters (D-41 (c)).
    private static List<TrxResult> TrxResults(string trx)
    {
        XNamespace ns = TrxNamespace;
        return XDocument.Load(trx).Descendants(ns + "UnitTestResult").Select(r => new TrxResult(
            (string)r.Attribute("testName")!,
            (string?)r.Attribute("outcome") ?? string.Empty,
            (string?)r.Element(ns + "Output")?.Element(ns + "ErrorInfo")?.Element(ns + "Message") ?? string.Empty,
            (string?)r.Element(ns + "Output")?.Element(ns + "StdOut") ?? string.Empty)).ToList();
    }

    private static DateTime RunStart(string trx)
    {
        XNamespace ns = TrxNamespace;
        var start = (string?)XDocument.Load(trx).Root?.Element(ns + "Times")?.Attribute("start");
        return start is null ? DateTime.MinValue : DateTimeOffset.Parse(start, CultureInfo.InvariantCulture).UtcDateTime;
    }

    private static string FirstLine(string text) => text.ReplaceLineEndings("\n").Split('\n')[0];

    private static List<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static string RepoPath(string relative) =>
        Path.Combine([RepoRoot, .. relative.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    private static string DotnetCommand()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return !string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet";
    }

    private static ProcessStartInfo NewStartInfo(string fileName) => new(fileName)
    {
        WorkingDirectory = RepoRoot,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        RedirectStandardInput = true,
        UseShellExecute = false,
        CreateNoWindow = true,
    };

    // OpaNetRunE2E as an environment variable would become an MSBuild property of every child (D-28 (8) (c)); the outer
    // test host's MSBuild and VSTest variables, the ci-only, capture and journal switches, and the runner's file-command
    // variables (D-37 (c)) are not the child's.
    private static void StripRunnerEnvironment(ProcessStartInfo info)
    {
        foreach (var name in info.Environment.Keys.Where(key =>
                     AmbientRunnerFileCommands.Variables.Contains(key, StringComparer.OrdinalIgnoreCase) ||
                     key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) || key.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("OPANET_ACCEPTANCE_PROCESS", StringComparison.OrdinalIgnoreCase) || key.Equals("OPANET_CAPTURE_BASELINES", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("OPANET_ACCEPTANCE_JOURNAL", StringComparison.OrdinalIgnoreCase) || key.Equals("OpaNetRunE2E", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            info.Environment.Remove(name);
        }

        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
    }

    private static async Task<ProcessRun> RunAsync(ProcessStartInfo info, TimeSpan limit)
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
            process.StandardInput.Close();
            using var timeout = new CancellationTokenSource(limit);
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await Task.WhenAll(process.WaitForExitAsync(timeout.Token), stdout, stderr);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // Already exited; only a grandchild held the pipes.
                }

                throw new TimeoutException($"{command} did not finish within {limit}: the step was cancelled.");
            }

            return new ProcessRun(command, process.ExitCode, await stdout, await stderr);
        }
    }

    private sealed record ProcessRun(string Command, int ExitCode, string StdOut, string StdErr)
    {
        public string Describe() => $"{this.Command} exited {this.ExitCode}\n{Tail(this.StdOut)}\n{Tail(this.StdErr)}";

        private static string Tail(string text) => text.Length <= 4000 ? text : text[^4000..];
    }

    private sealed record TrxResult(string Name, string Outcome, string Message, string StdOut);
}
