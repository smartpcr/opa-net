// -----------------------------------------------------------------------
// <copyright file="repository-check-and-bench-driversSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.packed_tool_fuzz_and_repository_actions_h5;

using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using System.Text.Json;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>repository-check-and-bench-drivers.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase
/// "Packed Tool Fuzz and Repository Actions H5", Stage 6.6 Repository Check and Bench Drivers). The real
/// <c>case.*</c>, <c>fixture.*</c>, <c>repo.check</c> and <c>bench.run</c> handlers run in-process through
/// <see cref="AcceptanceBinding"/>, loaded from <c>OpaNet.Acceptance.UnitTest</c>'s output folder. A temp-tree check runs
/// the real <c>RepositoryCheckDriver</c> rooted at the case's workspace (the <c>repo.check</c> handler itself always
/// reads the checkout). <c>BenchmarkSmokeTests</c> runs from the built <c>OpaNet.Runtime.Tests</c> in its own load context.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class RepositoryCheckAndBenchDriversSteps
{
    private const string FeatureTitle = "packed_tool_fuzz_and_repository_actions_h5_repository_check_and_bench_drivers";

    private const string RepositoryCheckDriver = "OpaNet.Acceptance.Drivers.RepositoryCheckDriver";

    // Split so a reader of this file does not mistake the injected call for one this file makes.
    private const string RealClockCall = "DateTime" + ".Now";

    /// <summary>The <c>OpaNetActions</c> method behind each action this stage implements.</summary>
    private static readonly Dictionary<string, string> StageHandlers = new(StringComparer.Ordinal)
    {
        ["repo.check"] = "RepositoryCheck",
        ["bench.run"] = "BenchRun",
    };

    private readonly IReqnrollOutputHelper output;
    private readonly List<(string Check, object Capture)> checkoutCaptures = [];
    private readonly Dictionary<string, bool> smokeOutcomes = new(StringComparer.Ordinal);

    private object? run;
    private string? caseName;
    private string? workspace;
    private object? capture;
    private Exception? failure;
    private string? trackedStatus;
    private string? restoredPage;
    private string? restoredText;
    private Type? smokeTests;

    public RepositoryCheckAndBenchDriversSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    /// <summary>Safety net: a scenario that failed before <c>case.end</c> still deletes its workspace.</summary>
    [AfterScenario]
    public void EndOpenCases()
    {
        if (this.run is not null && this.caseName is not null && ((IDictionary)AcceptanceBinding.Get(this.run, "Cases")!).Count > 0)
        {
            try
            {
                AcceptanceBinding.Handler("case.end", AcceptanceBinding.FakeRequest("case.end", string.Empty, this.run, this.caseName));
            }
            catch (Exception e) when (AcceptanceBinding.IsActionException(e))
            {
                this.output.WriteLine($"cleanup case.end of a failed scenario: {e.Message}");
            }
        }
    }

    // ---------------- shared: run, case, workspace, captures and case.end ----------------

    [Given("an AcceptanceRun with case {string} begun through {string}")]
    public void GivenACaseBegun(string name, string action)
    {
        action.Should().Be("case.begin");
        var fsRoot = AcceptanceBinding.FsRootVariable;
        this.run = AcceptanceBinding.StartRun(variable => variable == fsRoot ? Environment.GetEnvironmentVariable(variable) : null);
        AcceptanceBinding.Get(this.run, "Journal").Should().BeNull("the scenario's fake cases are not acceptance cases");
        this.caseName = name;
        var begun = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, string.Empty, this.run, name))!;
        AcceptanceBinding.Call(begun, "Value", "case").Should().Be($"fake/{name}");
    }

    [Given("a TempDirFixture workspace from {string} standing in for the repository root")]
    public void GivenAWorkspace(string action)
    {
        action.Should().Be("fixture.workspace");
        var created = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, string.Empty, this.run!, this.caseName!))!;
        this.workspace = (string)AcceptanceBinding.Call(created, "Value", "path")!;
        var root = Environment.GetEnvironmentVariable(AcceptanceBinding.FsRootVariable) is { Length: > 0 } fsRoot ? fsRoot : Path.GetTempPath();
        Path.GetFullPath(this.workspace).Should().StartWith(Path.GetFullPath(root), "the workspace is a TempDirFixture under {0}", root);
        Directory.EnumerateFileSystemEntries(this.workspace).Should().BeEmpty("the fake repository root starts empty");
        File.Exists(Path.Combine(this.workspace, "OpaNet.sln")).Should().BeFalse("the workspace is not the checkout");
    }

    [When("{string} runs {string} rooted at the workspace")]
    public void WhenRepoCheckRunsRooted(string action, string check)
    {
        action.Should().Be("repo.check");
        this.capture = this.CheckRooted(check);
    }

    [When("{string} runs {string} with args {string} rooted at the workspace")]
    public void WhenRepoCheckRunsRootedWithArgs(string action, string check, string args)
    {
        action.Should().Be("repo.check");
        this.capture = this.CheckRooted($"{check}\nargs: {args}");
    }

    [When("{string} runs {string} with args {string}")]
    public void WhenRepoCheckRunsWithArgs(string action, string check, string args) =>
        this.capture = this.Step(action, $"{check}\nargs: {args}");

    [Then("the capture has ok {word} and findingCount {int}")]
    public void ThenTheCaptureHas(string ok, int findingCount)
    {
        this.capture.Should().NotBeNull("the check returned a capture");
        AcceptanceBinding.Call(this.capture!, "Value", "findingCount").Should().Be((long)findingCount, "findings: {0}", Describe(Findings(this.capture!)));
        AcceptanceBinding.Call(this.capture!, "Value", "ok").Should().Be(bool.Parse(ok));
        Findings(this.capture!).Should().HaveCount(findingCount);
    }

    [Then("{string} reports no leaks")]
    public void ThenCaseEndReportsNoLeaks(string action)
    {
        action.Should().Be("case.end");
        var end = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, string.Empty, this.run!, this.caseName!))!;
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", action, end);
        Strings(AcceptanceBinding.Call(end, "Value", "leaks")).Should().BeEmpty("repo.check and bench.run hold no resource past their step");
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Count.Should().Be(0, "every begun case has ended");
    }

    [Then("{string} reports no leaks and deletes the workspace")]
    public void ThenCaseEndDeletesTheWorkspace(string action)
    {
        this.workspace.Should().NotBeNull("the case owns a workspace");
        Directory.Exists(this.workspace).Should().BeTrue();
        this.ThenCaseEndReportsNoLeaks(action);
        Directory.Exists(this.workspace).Should().BeFalse("case.end deletes the case's workspace");
    }

    // ---------------- Scenario: Hygiene check finds an injected violation ----------------

    [Given("{string} writes a test project whose {string} reads the real clock on line {int}")]
    public void GivenARealClockTestFile(string action, string file, int line)
    {
        action.Should().Be("fixture.writeFiles");
        var lines = new List<string> { "namespace Demo;", string.Empty, "using System;", string.Empty, "public static class Clock", "{" };
        while (lines.Count < line - 1)
        {
            lines.Add(string.Empty);
        }

        lines.Add($"    public static DateTime Read() => {RealClockCall};");
        lines.Add("}");
        var source = string.Join('\n', lines) + "\n";
        var project = Path.ChangeExtension(Path.Combine(Path.GetDirectoryName(file)!, "Demo"), ".csproj").Replace('\\', '/');
        this.WriteFiles(action, (project, "<Project Sdk=\"Microsoft.NET.Sdk\" />\n"), (file, source));
        File.ReadAllLines(Path.Combine(this.workspace!, file))[line - 1].Should().Contain(RealClockCall);
    }

    [Then("the only finding names file {string}, line {int} and the real-clock rule")]
    public void ThenTheOnlyFindingIsTheRealClock(string file, int line)
    {
        var finding = Findings(this.capture!).Should().ContainSingle().Subject;
        AcceptanceBinding.Call(finding, "Value", "file").Should().Be(file);
        AcceptanceBinding.Call(finding, "Value", "line").Should().Be((long)line);
        AcceptanceBinding.Call(finding, "Value", "rule").Should().Be(HygieneRules.RealClock);
    }

    // ---------------- Scenario: Checkout passes every repository check ----------------

    [Given("the checked-out repository, whose working tree is read and never written")]
    public void GivenTheCheckout()
    {
        File.Exists(Path.Combine(AcceptanceBinding.RepoRoot, "OpaNet.sln")).Should().BeTrue();
        this.trackedStatus = TrackedStatus();
    }

    [When("{string} runs each of {string} on the checkout")]
    public void WhenEachCheckRunsOnTheCheckout(string action, string checks)
    {
        foreach (var check in checks.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            this.checkoutCaptures.Add((check, this.Step(action, $"check: {check}")));
        }

        this.checkoutCaptures.Should().HaveCount(4);
    }

    [Then("each capture has ok true and findingCount 0")]
    public void ThenEachCheckoutCapturePasses()
    {
        foreach (var (check, result) in this.checkoutCaptures)
        {
            AcceptanceBinding.Call(result, "Value", "findingCount").Should().Be(0L, "{0} passes on the checkout, but found {1}", check, Describe(Findings(result)));
            AcceptanceBinding.Call(result, "Value", "ok").Should().Be(true, "{0} passes on the checkout", check);
        }
    }

    [Then("the checkout's tracked files are unchanged")]
    public void ThenTrackedFilesAreUnchanged() =>
        TrackedStatus().Should().Be(this.trackedStatus, "repo.check reads the working tree and never writes it");

    // ---------------- Scenarios: bench.run ----------------

    [When("{string} runs {string} with job {string}")]
    public void WhenBenchRuns(string action, string filter, string job)
    {
        action.Should().Be("bench.run");
        this.capture = this.Step(action, $"{filter}\njob: {job}");
        this.workspace ??= (string?)AcceptanceBinding.Get(this.Case(), "Workspace");
    }

    [When("{string} runs {string} with job {string} captured as {string}")]
    public void WhenBenchRunsCapturedAs(string action, string filter, string job, string captureAs)
    {
        action.Should().Be("bench.run");
        this.TryStep(action, $"{filter}\njob: {job}\ncaptureAs: {captureAs}");
        this.workspace ??= (string?)AcceptanceBinding.Get(this.Case(), "Workspace");
    }

    [Then("the step succeeds with one benchmark {string} of {int} invocation")]
    public void ThenOneBenchmark(string name, int invocations)
    {
        var benchmark = Benchmarks(this.capture!).Should().ContainSingle().Subject;
        AcceptanceBinding.Call(benchmark, "Value", "name").Should().Be(name);
        AcceptanceBinding.Call(benchmark, "Value", "invocations").Should().Be((long)invocations);
        AcceptanceBinding.Call(benchmark, "Value", "error").Should().BeNull();
    }

    [Then("its meanNs is a non-negative number in the capture and in the report at reportPath")]
    public void ThenMeanNsIsNumeric()
    {
        var benchmark = Benchmarks(this.capture!).Single();
        var mean = AcceptanceBinding.Call(benchmark, "Value", "meanNs").Should().BeOfType<double>().Subject;
        mean.Should().BeGreaterThanOrEqualTo(0d);
        this.output.WriteLine($"bench.run meanNs: {mean.ToString(System.Globalization.CultureInfo.InvariantCulture)} (informational, NG-8)");
        using var report = JsonDocument.Parse(File.ReadAllText(this.ReportPath()));
        var reported = report.RootElement.GetProperty("benchmarks")[0].GetProperty("meanNs");
        reported.ValueKind.Should().Be(JsonValueKind.Number);
        reported.GetDouble().Should().Be(mean);
    }

    [Then("decisionsCorrect is true, decided by the benchmark's decision {string} and not by its time")]
    public void ThenDecisionsCorrect(string decision)
    {
        var benchmark = Benchmarks(this.capture!).Single();
        AcceptanceBinding.Call(benchmark, "Value", "decision").Should().Be(decision);
        AcceptanceBinding.Call(benchmark, "Value", "stable").Should().Be(true);
        AcceptanceBinding.Call(this.capture!, "Value", "decisionsCorrect").Should().Be(true);
        AcceptanceBinding.Get(this.capture!, "Keys").Should().BeAssignableTo<IEnumerable<string>>().Which
            .Should().Equal(new[] { "reportPath", "benchmarks", "decisionsCorrect" }, "no capture field turns a time into a failure");
    }

    [Then("the step fails with {string}")]
    public void ThenTheStepFailsWith(string message)
    {
        this.failure.Should().NotBeNull("the step fails");
        AcceptanceBinding.IsActionException(this.failure!).Should().BeTrue("{0}", this.failure);
        AcceptanceBinding.Get(this.failure!, "Reason").Should().Be(AcceptanceBinding.FailedReason);
        this.failure!.Message.Should().Be(message);
    }

    [Then("no bench capture was returned and the case's workspace holds no report")]
    public void ThenNoBenchCapture()
    {
        this.capture.Should().BeNull("a filter that matches nothing returns no capture (D-42 (a))");
        this.workspace.Should().NotBeNull();
        Directory.EnumerateFileSystemEntries(this.workspace!, "*", SearchOption.AllDirectories).Should().BeEmpty("no report is written");
    }

    [Then("bench.benchmarks has {int} entries {string} each deciding {string}")]
    public void ThenLoadLargeDataEntries(int count, string methods, string decision)
    {
        var benchmarks = Benchmarks(this.capture!);
        benchmarks.Should().HaveCount(count);
        benchmarks.Select(b => (string)AcceptanceBinding.Call(b, "Value", "method")!).Should()
            .BeEquivalentTo(methods.Split(',', StringSplitOptions.TrimEntries));
        foreach (var benchmark in benchmarks)
        {
            AcceptanceBinding.Call(benchmark, "Value", "decision").Should().Be(decision);
            AcceptanceBinding.Call(benchmark, "Value", "error").Should().BeNull();
            AcceptanceBinding.Call(benchmark, "Value", "meanNs").Should().BeOfType<double>();
        }
    }

    [Then("bench.reportPath names an existing report in the workspace")]
    public void ThenReportInWorkspace()
    {
        var report = this.ReportPath();
        Path.GetFullPath(report).Should().StartWith(Path.GetFullPath(this.workspace!) + Path.DirectorySeparatorChar, "the report goes to the step's workspace");
        File.Exists(report).Should().BeTrue();
        using var json = JsonDocument.Parse(File.ReadAllText(report));
        json.RootElement.GetProperty("benchmarks").GetArrayLength().Should().Be(Benchmarks(this.capture!).Count);
    }

    [Then("bench.decisionsCorrect is true")]
    public void ThenBenchDecisionsCorrect() =>
        AcceptanceBinding.Call(this.capture!, "Value", "decisionsCorrect").Should().Be(true);

    // ---------------- Scenarios: apiBaseline ----------------

    [Then("the only finding names type {string} and interface {string}")]
    public void ThenTheOnlyFindingNamesTypeAndInterface(string type, string contract)
    {
        var finding = Findings(this.capture!).Should().ContainSingle().Subject;
        AcceptanceBinding.Call(finding, "Value", "type").Should().Be(type);
        AcceptanceBinding.Call(finding, "Value", "interface").Should().Be(contract);
    }

    [Then("the only finding names the unresolved type {string}")]
    public void ThenTheOnlyFindingNamesTheUnresolvedType(string name)
    {
        var finding = Findings(this.capture!).Should().ContainSingle().Subject;
        AcceptanceBinding.Call(finding, "Value", "name").Should().Be(name);
    }

    [When("{string} runs {string} with args {string} captured as {string}")]
    public void WhenRepoCheckRunsCapturedAs(string action, string check, string args, string captureAs) =>
        this.TryStep(action, $"{check}\nargs: {args}\ncaptureAs: {captureAs}");

    [Then("the step fails with ActionException.Failed naming {string}")]
    public void ThenTheStepFailsNaming(string followUp)
    {
        var message = (string)AcceptanceBinding.Constant(RepositoryCheckDriver, "SnapshotModeMessage")!;
        message.Should().Contain(followUp);
        this.failure.Should().NotBeNull("snapshot mode fails the step");
        AcceptanceBinding.IsActionException(this.failure!).Should().BeTrue("{0}", this.failure);
        AcceptanceBinding.Get(this.failure!, "Reason").Should().Be(AcceptanceBinding.FailedReason);
        this.failure!.Message.Should().Contain(message);
    }

    [Then("no capture was returned, so no ok false result is fabricated")]
    public void ThenNoCaptureWasReturned() =>
        this.capture.Should().BeNull("the step failed instead of returning ok: false");

    // ---------------- Scenario: requireMeta finds an input without meta ----------------

    [Given("{string} writes {string} without {string}, and {string} with its meta")]
    public void GivenRegressionInputs(string action, string input, string meta, string covered)
    {
        action.Should().Be("fixture.writeFiles");
        var folder = input[..(input.LastIndexOf('/') + 1)];
        this.WriteFiles(action, (input, "{}"), (folder + covered, "{}"), (folder + covered + ".meta.json", "{}"));
        File.Exists(Path.Combine(this.workspace!, folder + meta)).Should().BeFalse();
    }

    [Then("the only finding names file {string} and asks for {string}")]
    public void ThenTheOnlyFindingNamesFile(string file, string meta)
    {
        var finding = Findings(this.capture!).Should().ContainSingle().Subject;
        AcceptanceBinding.Call(finding, "Value", "file").Should().Be(file);
        ((string)AcceptanceBinding.Call(finding, "Value", "message")!).Should().Contain(meta);
    }

    // ---------------- Scenario: parityMap reads the Markdown pages ----------------

    [Given("the workspace holds a copy of the three parity pages and {string} from the checkout")]
    public void GivenAParityCopy(string suites)
    {
        suites.Should().Be((string)AcceptanceBinding.Constant(RepositoryCheckDriver, "SuitesPath")!);
        var pages = ParityPages();
        pages.Should().HaveCount(3);
        foreach (var page in pages)
        {
            CopyFile(Path.Combine(AcceptanceBinding.RepoRoot, page), Path.Combine(this.workspace!, page));
        }

        var source = Path.Combine(AcceptanceBinding.RepoRoot, suites);
        var copied = 0;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            CopyFile(file, Path.Combine(this.workspace!, suites, Path.GetRelativePath(source, file)));
            copied++;
        }

        copied.Should().BeGreaterThan(0, "the checkout has suites");
    }

    [Given("the workspace's {string} is unreadable JSON")]
    public void GivenAPoisonedUpstreamFeatures(string file)
    {
        var path = Path.Combine(this.workspace!, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{ this is not JSON: parityMap must not read it (D-42 (d))");
    }

    [When("the parity page {string} is deleted and {string} runs {string} again")]
    public void WhenAPageIsDeleted(string page, string action, string check)
    {
        action.Should().Be("repo.check");
        ParityPages().Should().Contain(page);
        var path = Path.Combine(this.workspace!, page);
        this.restoredPage = path;
        this.restoredText = File.ReadAllText(path);
        File.Delete(path);
        this.capture = this.CheckRooted(check);
    }

    [When("the page is restored, the id heading {string} is duplicated and {string} runs {string} again")]
    public void WhenAnIdIsDuplicated(string id, string action, string check)
    {
        action.Should().Be("repo.check");
        File.WriteAllText(this.restoredPage!, this.restoredText!);
        var definitions = (IReadOnlyList<string>)AcceptanceBinding.Constant(RepositoryCheckDriver, "ParityDefinitionPages")!;
        var page = Path.Combine(this.workspace!, definitions[0]);
        File.ReadAllText(page).Should().Contain(id, "{0} is defined on {1}", id, definitions[0]);
        File.AppendAllText(page, $"\n#### {id} duplicated\n");
        this.capture = this.CheckRooted(check);
    }

    [Then("the only finding is a {string} finding naming {string}")]
    public void ThenTheOnlyFindingIs(string rule, string name)
    {
        var finding = Findings(this.capture!).Should().ContainSingle("findings: {0}", Describe(Findings(this.capture!))).Subject;
        AcceptanceBinding.Call(finding, "Value", "rule").Should().Be(rule);
        AcceptanceBinding.Call(finding, "Value", rule == "missing" ? "file" : "id").Should().Be(name);
        AcceptanceBinding.Call(this.capture!, "Value", "ok").Should().Be(false);
    }

    // ---------------- Scenario: The benchmark smoke guard covers every benchmark class ----------------

    [Given("the built OpaNet.Runtime.Tests with the widened BenchmarkSmokeTests inventory")]
    public void GivenTheBuiltRuntimeTests()
    {
        this.smokeTests = RuntimeTests.Load().GetTypes().Should().ContainSingle(t => t.Name == "BenchmarkSmokeTests").Subject;
        SmokeTestNames(this.smokeTests).Should().Contain(new[] { "EveryBenchmarkMethod_IsCoveredBySmokeTest", "LoadLargeDataEngine", "LoadLargeDataFile", "LoadLargeDataBundle" });
    }

    [Given("the benchmark project {string} with {string} and {string}")]
    public void GivenTheBenchmarkProject(string project, string first, string second)
    {
        Directory.Exists(Path.Combine(AcceptanceBinding.RepoRoot, project)).Should().BeTrue();
        BenchmarkClasses().Select(t => t.Name).Should().BeEquivalentTo(new[] { first, second });
        File.Exists(Path.Combine(AcceptanceBinding.RepoRoot, project, $"{second}.cs")).Should().BeTrue();
    }

    [When("{string} run from BenchmarkSmokeTests")]
    public void WhenSmokeTestsRun(string names)
    {
        foreach (var name in names.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            this.smokeOutcomes[name] = this.RunSmokeTest(name);
        }
    }

    [Then("all {int} pass")]
    public void ThenAllPass(int count)
    {
        this.smokeOutcomes.Should().HaveCount(count);
        this.smokeOutcomes.Where(o => !o.Value).Select(o => o.Key).Should().BeEmpty("every smoke test passes");
    }

    [Then("reflection over the OpaNet.Benchmarks assembly finds {int} {string} methods in {int} classes, each with a smoke test of the same name")]
    public void ThenEveryBenchmarkHasASmokeTest(int methods, string attribute, int classes)
    {
        var benchmarks = BenchmarkClasses()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => HasAttribute(m, attribute + "Attribute")))
            .ToList();
        benchmarks.Should().HaveCount(methods);
        benchmarks.Select(m => m.DeclaringType).Distinct().Should().HaveCount(classes);
        SmokeTestNames(this.smokeTests!).Should().Contain(benchmarks.Select(m => m.Name), "each [Benchmark] method has a smoke test of the same name");
    }

    // ---------------- helpers ----------------

    private static IReadOnlyList<Type> BenchmarkClasses() =>
        typeof(OpaNet.Benchmarks.LoadLargeDataBenchmarks).Assembly.GetExportedTypes()
            .Where(t => t.IsClass && !t.IsAbstract && t.GetMethods().Any(m => HasAttribute(m, "BenchmarkAttribute")))
            .ToList();

    private static IReadOnlyList<string> SmokeTestNames(Type type) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => HasAttribute(m, "TestMethodAttribute")).Select(m => m.Name).ToList();

    private static bool HasAttribute(MethodInfo method, string name) =>
        method.GetCustomAttributesData().Any(a => a.AttributeType.Name == name);

    private static IReadOnlyList<string> ParityPages() =>
        [.. (IReadOnlyList<string>)AcceptanceBinding.Constant(RepositoryCheckDriver, "ParityDefinitionPages")!,
            (string)AcceptanceBinding.Constant(RepositoryCheckDriver, "ParityMapPath")!];

    private static void CopyFile(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Copy(from, to);
    }

    private static IReadOnlyList<object> Findings(object capture) =>
        ((IList)AcceptanceBinding.Call(capture, "Value", "findings")!).Cast<object>().ToList();

    private static IReadOnlyList<object> Benchmarks(object capture) =>
        ((IList)AcceptanceBinding.Call(capture, "Value", "benchmarks")!).Cast<object>().ToList();

    private static string Describe(IEnumerable<object> findings) =>
        string.Join("; ", findings.Select(f => string.Join(", ", ((IEnumerable<string>)AcceptanceBinding.Get(f, "Keys")!).Select(k => $"{k}={AcceptanceBinding.Call(f, "Value", k)}"))));

    private static IReadOnlyList<string> Strings(object? list) => ((IEnumerable)list!).Cast<object>().Select(o => (string)o).ToList();

    /// <summary>The tracked-file status of the checkout (<c>git status</c> without untracked files).</summary>
    private static string TrackedStatus()
    {
        var start = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in new[] { "-C", AcceptanceBinding.RepoRoot, "status", "--porcelain=v1", "--untracked-files=no" })
        {
            start.ArgumentList.Add(arg);
        }

        using var git = Process.Start(start)!;
        var stderr = git.StandardError.ReadToEndAsync();
        var stdout = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        git.ExitCode.Should().Be(0, "git status succeeds on the checkout: {0}", stderr.GetAwaiter().GetResult());
        return stdout;
    }

    private object Case() =>
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Values.Cast<object>().Should().ContainSingle().Which;

    private string ReportPath()
    {
        var report = (string)AcceptanceBinding.Call(this.capture!, "Value", "reportPath")!;
        report.Replace('\\', '/').Should().EndWith((string)AcceptanceBinding.Constant("OpaNet.Acceptance.Drivers.BenchDriver", "ReportFile")!);
        File.Exists(report).Should().BeTrue();
        return report;
    }

    private void WriteFiles(string action, params (string Path, string Text)[] files)
    {
        var yaml = "files:\n" + string.Concat(files.Select(f => $"  {AcceptanceBinding.Quote(f.Path)}: {AcceptanceBinding.Quote(f.Text)}\n"));
        AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, yaml, this.run!, this.caseName!));
        foreach (var (path, text) in files)
        {
            File.ReadAllText(Path.Combine(this.workspace!, path)).Should().Be(text, "{0} is on disk in the workspace", path);
        }
    }

    /// <summary>Runs a stage handler, which must be implemented, and checks its capture against the catalog.</summary>
    private object Step(string action, string yaml)
    {
        ((IEnumerable<string>)AcceptanceBinding.Type("OpaNet.Acceptance.OpaNetActions").GetProperty("Implemented")!.GetValue(null)!)
            .Should().Contain(action, "{0} is implemented, not a stub", action);
        var request = AcceptanceBinding.FakeRequest(action, yaml, this.run!, this.caseName!);
        var result = AcceptanceBinding.CallStatic("OpaNet.Acceptance.OpaNetActions", StageHandlers[action], request)!;
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", action, result);
        return result;
    }

    /// <summary>Runs a stage handler expected to fail, keeping its <c>ActionException</c> and any capture it returned.</summary>
    private void TryStep(string action, string yaml)
    {
        try
        {
            this.capture = this.Step(action, yaml);
        }
        catch (Exception e) when (AcceptanceBinding.IsActionException(e))
        {
            this.failure = e;
        }
    }

    /// <summary>
    /// Runs the real <c>RepositoryCheckDriver</c> of the case on a <c>repo.check</c> step, rooted at the workspace that
    /// stands in for the repository (the handler always roots at the checkout), and checks the capture's shape.
    /// </summary>
    private object CheckRooted(string yaml)
    {
        const string Action = "repo.check";
        this.workspace.Should().NotBeNull("a temp tree stands in for the repository");
        var request = AcceptanceBinding.FakeRequest(Action, yaml, this.run!, this.caseName!);
        var context = AcceptanceBinding.Call(this.run!, "For", request)!;
        var seams = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.ServiceSeams", "Default")!;
        var driver = AcceptanceBinding.New(RepositoryCheckDriver, context, seams, this.workspace!);
        var result = AcceptanceBinding.Call(driver, "Check", AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.StepReader", "For", request))!;
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", Action, result);
        return result;
    }

    /// <summary>Runs one <c>BenchmarkSmokeTests</c> method as MSTest would: a fresh instance, <c>[TestInitialize]</c>, then the test.</summary>
    private bool RunSmokeTest(string name)
    {
        var method = this.smokeTests!.GetMethod(name, BindingFlags.Public | BindingFlags.Instance)!;
        method.Should().NotBeNull("BenchmarkSmokeTests has {0}", name);
        var instance = Activator.CreateInstance(this.smokeTests)!;
        try
        {
            foreach (var initialize in this.smokeTests.GetMethods().Where(m => HasAttribute(m, "TestInitializeAttribute")))
            {
                Await(initialize.Invoke(instance, null));
            }

            Await(method.Invoke(instance, null));
            this.output.WriteLine($"BenchmarkSmokeTests.{name}: passed");
            return true;
        }
        catch (Exception e)
        {
            var cause = e is TargetInvocationException { InnerException: { } inner } ? inner : e;
            this.output.WriteLine($"BenchmarkSmokeTests.{name}: failed: {cause}");
            return false;
        }
    }

    private static void Await(object? result)
    {
        if (result is Task task)
        {
            task.GetAwaiter().GetResult();
        }
    }

    /// <summary><c>OpaNet.Runtime.Tests</c>, loaded once per test run from its own output folder.</summary>
    private static class RuntimeTests
    {
        private const string Project = "OpaNet.Runtime.Tests";
        private static readonly Lazy<Assembly> Loaded = new(LoadAssembly);

        public static Assembly Load() => Loaded.Value;

        private static Assembly LoadAssembly()
        {
            var configuration = typeof(RepositoryCheckAndBenchDriversSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
            var targetFramework = new DirectoryInfo(AppContext.BaseDirectory).Name;
            var path = Path.Combine(AcceptanceBinding.RepoRoot, "tests", Project, "bin", configuration, targetFramework, $"{Project}.dll");
            File.Exists(path).Should().BeTrue("{0} is built in {1} by this project's build-order reference", Project, configuration);
            return new SharedMsTestLoadContext(path).LoadFromAssemblyName(new AssemblyName(Project));
        }
    }

    /// <summary>Resolves from the test project's deps.json, sharing only MSTest's framework so its attributes match.</summary>
    private sealed class SharedMsTestLoadContext(string mainAssemblyPath) : AssemblyLoadContext("OpaNet.Runtime.Tests.RepositoryCheckAndBenchDrivers")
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
