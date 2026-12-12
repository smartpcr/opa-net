// -----------------------------------------------------------------------
// <copyright file="fuzz-harness-and-seedsSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.packed_tool_fuzz_and_repository_actions_h5;

using System.Collections;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using OpaNet.Fuzz;
using Reqnroll;

/// <summary>
/// Step definitions for <c>fuzz-harness-and-seeds.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Packed Tool
/// Fuzz and Repository Actions H5", Stage 6.3 Fuzz Harness and Seeds). The real <c>case.*</c>, <c>fixture.*</c>,
/// <c>host.start</c> and <c>fuzz.run</c> handlers run in-process through <see cref="AcceptanceBinding"/>, loaded from
/// <c>OpaNet.Acceptance.UnitTest</c>'s output folder; <c>fuzz.run</c> reaches <c>OpaNet.Fuzz</c> only through the
/// product bridge. The run's repository root is the checkout (read-only), so a seeded run reads the committed
/// <c>testdata/fuzz/&lt;target&gt;/seeds.txt</c>. The planted-crash scenario and the generator-sequence check call
/// <see cref="FuzzRunner"/> and <see cref="FuzzTargets"/> directly from this test assembly.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class FuzzHarnessAndSeedsSteps
{
    private const string FeatureTitle = "packed_tool_fuzz_and_repository_actions_h5_fuzz_harness_and_seeds";

    private const string HostDriverType = "OpaNet.Acceptance.Drivers.HostDriver";

    /// <summary>The <c>OpaNetActions</c> method behind each action these scenarios drive.</summary>
    private static readonly Dictionary<string, string> StageHandlers = new(StringComparer.Ordinal)
    {
        ["case.begin"] = "CaseBegin",
        ["case.end"] = "CaseEnd",
        ["fixture.workspace"] = "FixtureWorkspace",
        ["fixture.copy"] = "FixtureCopy",
        ["host.start"] = "HostStart",
        ["fuzz.run"] = "FuzzRun",
    };

    private readonly IReqnrollOutputHelper output;
    private readonly List<object> fuzzCaptures = [];

    private object? run;
    private string? caseName;
    private string? workspace;
    private object? capture;
    private (string Target, int Seed, int Budget)? fuzzRun;
    private Exception? failure;
    private IReadOnlyDictionary<string, string>? fuzzTreeBefore;
    private PlantedTarget? planted;
    private FuzzReport? report;

    public FuzzHarnessAndSeedsSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    /// <summary>Safety net: a scenario that failed before <c>case.end</c> still stops its host and deletes its workspace.</summary>
    [AfterScenario]
    public void EndOpenCases()
    {
        if (this.run is not null && this.caseName is not null && ((IDictionary)AcceptanceBinding.Get(this.run, "Cases")!).Count > 0)
        {
            try
            {
                this.Raw("case.end", string.Empty);
            }
            catch (Exception e) when (AcceptanceBinding.IsActionException(e))
            {
                this.output.WriteLine($"cleanup case.end of a failed scenario: {e.Message}");
            }
        }
    }

    // ---------------- shared: run, case, workspace and case.end ----------------

    [Given("an AcceptanceRun with case {string} begun through {string}")]
    public void GivenACaseBegun(string name, string action)
    {
        action.Should().Be("case.begin");
        var fsRoot = AcceptanceBinding.FsRootVariable;
        this.run = AcceptanceBinding.StartRun(variable => variable == fsRoot ? Environment.GetEnvironmentVariable(variable) : null);
        AcceptanceBinding.Get(this.run, "Journal").Should().BeNull("the scenario's fake cases are not acceptance cases");
        Path.GetFullPath((string)AcceptanceBinding.Get(this.run, "RepoRoot")!).Should().Be(Path.GetFullPath(AcceptanceBinding.RepoRoot), "fuzz.run reads the checkout's seeds");
        this.caseName = name;
        Value(this.Step(action, string.Empty), "case").Should().Be($"fake/{name}");
    }

    [Given("a TempDirFixture workspace from {string}")]
    public void GivenAWorkspace(string action)
    {
        action.Should().Be("fixture.workspace");
        this.workspace = (string)Value(this.Step(action, string.Empty), "path")!;
        var root = Environment.GetEnvironmentVariable(AcceptanceBinding.FsRootVariable) is { Length: > 0 } fsRoot ? fsRoot : Path.GetTempPath();
        Path.GetFullPath(this.workspace).Should().StartWith(Path.GetFullPath(root), "the workspace is a TempDirFixture under {0}", root);
        Directory.EnumerateFileSystemEntries(this.workspace).Should().BeEmpty("the workspace starts empty");
    }

    [Then("{string} reports no leaks")]
    public void ThenCaseEndReportsNoLeaks(string action)
    {
        action.Should().Be("case.end");
        var end = this.Step(action, string.Empty);
        Strings(Value(end, "leaks")).Should().BeEmpty("nothing the case started is still running at case end (HC-11)");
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

    // ---------------- fuzz.run ----------------

    [When("{string} runs with target {string}, seed {int} and budget {int}")]
    public void WhenFuzzRuns(string action, string target, int seed, int budget)
    {
        action.Should().Be("fuzz.run");
        this.capture = this.Step(action, $"target: {target}\nseed: {seed}\nbudget: {budget}");
        this.fuzzRun = (target, seed, budget);
        this.output.WriteLine($"fuzz.run {target} seed {seed} budget {budget}: {Describe(this.capture)}");
    }

    [When("{string} runs with target {string}, seed {int} and budget {int}, twice")]
    public void WhenFuzzRunsTwice(string action, string target, int seed, int budget)
    {
        for (var i = 0; i < 2; i++)
        {
            this.WhenFuzzRuns(action, target, seed, budget);
            this.fuzzCaptures.Add(this.capture!);
        }
    }

    [When("{string} runs with target {string} and budget {int}, expecting a failure")]
    public void WhenFuzzRunsExpectingAFailure(string action, string target, int budget)
    {
        action.Should().Be("fuzz.run");
        try
        {
            this.capture = this.Step(action, $"target: {target}\nbudget: {budget}");
        }
        catch (Exception e) when (AcceptanceBinding.IsActionException(e))
        {
            this.failure = e;
        }
    }

    [Then("both captures report {int} iterations and the same 64-hex-digit inputSha256")]
    public void ThenBothCapturesAreEqual(int iterations)
    {
        this.fuzzCaptures.Should().HaveCount(2);
        var hashes = this.fuzzCaptures.Select(c =>
        {
            Value(c, "iterations").Should().Be((long)iterations);
            return (string)Value(c, "inputSha256")!;
        }).ToList();
        hashes[0].Should().MatchRegex("^[0-9a-f]{64}$", "inputSha256 is a lower-case hex SHA-256");
        hashes[1].Should().Be(hashes[0], "the same seed and budget give the same input sequence (HC-8)");
    }

    [Then("the {string} target's generated program sequence for seed {int} and {int} iterations hashes to the same SHA-256 twice, and to another for seed {int}")]
    public void ThenTheGeneratorIsDeterministic(string target, int seed, int iterations, int other)
    {
        var first = GeneratedSha256(target, seed, iterations);
        first.Should().MatchRegex("^[0-9a-f]{64}$");
        GeneratedSha256(target, seed, iterations).Should().Be(first, "the generator reads only the driver-owned Random(seed)");
        GeneratedSha256(target, other, iterations).Should().NotBe(first, "the seed selects the programs");
    }

    [Then("the step fails with ActionException.Failed naming {string}")]
    public void ThenTheStepFailsNaming(string target)
    {
        this.failure.Should().NotBeNull("an unregistered target fails the step");
        AcceptanceBinding.IsActionException(this.failure!).Should().BeTrue("{0}", this.failure);
        AcceptanceBinding.Get(this.failure!, "Reason").Should().Be(AcceptanceBinding.FailedReason);
        this.failure!.Message.Should().Contain($"'{target}'");
        FuzzTargets.IsRegistered(target).Should().BeFalse();
    }

    [Then("no capture was produced")]
    public void ThenNoCaptureWasProduced() =>
        this.capture.Should().BeNull("the step failed instead of returning a capture");

    [Then("the capture reports iterations {int} and crashes {int}")]
    public void ThenIterationsAndCrashes(int iterations, int crashes)
    {
        Value(this.capture!, "iterations").Should().Be((long)iterations);
        Value(this.capture!, "crashes").Should().Be((long)crashes, "findings: {0}", Describe(this.capture!));
        Findings(this.capture!).Where(f => Equals(Value(f, "kind"), "crash")).Should().HaveCount(crashes);
    }

    [Then("the capture's inputSha256 is the sequence drawn from the committed seeds, not the generator-only sequence")]
    public void ThenTheCaptureReadTheCommittedSeeds()
    {
        this.fuzzRun.Should().NotBeNull("fuzz.run ran with a target, seed and budget");
        var (target, seed, budget) = this.fuzzRun!.Value;
        var seeds = FuzzSeeds.Read(Path.Combine(AcceptanceBinding.RepoRoot, FuzzSeeds.RelativePath(target)));
        seeds.Should().NotBeEmpty("the committed seed file has literals");
        var actual = Value(this.capture!, "inputSha256").Should().BeOfType<string>().Subject;
        actual.Should().MatchRegex("^[0-9a-f]{64}$");
        actual.Should().NotBe(GeneratedSha256(target, seed, budget), "a seeded run does not execute the generator-only sequence");

        // Replays the runner's input selection over the committed seeds with a no-op Execute: the same Random(seed)
        // gives the same inputs, so the capture matches only if fuzz.run passed exactly these seeds.
        var expected = FuzzRunner.Run(new SequenceOnlyTarget(FuzzTargets.Create(target)), seed, budget, seeds).InputSha256;
        actual.Should().Be(expected, "fuzz.run executes the {0} committed seeds of {1} first", seeds.Count, FuzzSeeds.RelativePath(target));
    }

    [Then("the capture reports iterations {int} and no findings")]
    public void ThenIterationsAndNoFindings(int iterations)
    {
        Value(this.capture!, "iterations").Should().Be((long)iterations);
        Findings(this.capture!).Should().BeEmpty("findings: {0}", Describe(this.capture!));
    }

    // ---------------- planted crash: FuzzRunner directly ----------------

    [Given("a test-only IFuzzTarget whose Execute throws InvalidOperationException for input {string} and whose generator emits {string} at iteration {int}")]
    public void GivenAPlantedTarget(string crashing, string emitted, int iteration)
    {
        emitted.Should().Be(crashing);
        this.planted = new PlantedTarget(crashing, iteration);
    }

    [When("FuzzRunner runs it with seed {int} and budget {int}")]
    public void WhenFuzzRunnerRuns(int seed, int budget) =>
        this.report = FuzzRunner.Run(this.planted!, seed, budget);

    [Then("the report has {int} iterations and {int} crash")]
    public void ThenTheReportHas(int iterations, int crashes)
    {
        this.report!.Iterations.Should().Be(iterations);
        this.report.Crashes.Should().Be(crashes);
        this.report.Timeouts.Should().Be(0);
        this.planted!.Executed.Should().Be(iterations, "every input ran, the crash did not stop the run");
    }

    [Then("the only finding records iteration {int}, input {string} and exception type {string}")]
    public void ThenTheOnlyFindingRecords(int iteration, string input, string exceptionType)
    {
        var finding = this.report!.Findings.Should().ContainSingle().Subject;
        finding.Iteration.Should().Be(iteration);
        finding.Input.Should().Be(input);
        finding.ExceptionType.Should().Be(exceptionType);
        finding.Kind.Should().Be(FuzzOutcomeKind.Crash);
        finding.Target.Should().Be(this.planted!.Name);
        this.report.Outcomes[iteration].Kind.Should().Be(FuzzOutcomeKind.Crash);
    }

    // ---------------- committed seeds (service:repo-tree) ----------------

    [Given("the checked-out {string}, whose working tree is read and never written")]
    public void GivenTheCheckedOutSeeds(string file)
    {
        var path = Path.Combine(AcceptanceBinding.RepoRoot, file);
        File.Exists(path).Should().BeTrue("{0} is committed", file);
        File.Exists(Path.Combine(AcceptanceBinding.RepoRoot, "OpaNet.sln")).Should().BeTrue("the run's root is the checkout");
        this.fuzzTreeBefore = Snapshot(Path.GetDirectoryName(Path.GetDirectoryName(path))!);
    }

    [Then("the checkout's {string} files are unchanged")]
    public void ThenTheFuzzTreeIsUnchanged(string folder)
    {
        this.fuzzTreeBefore.Should().NotBeNull();
        Snapshot(Path.Combine(AcceptanceBinding.RepoRoot, folder)).Should().BeEquivalentTo(this.fuzzTreeBefore, "the seed tree is read, never written");
    }

    [When("{string} runs with from {string} captured as {string}")]
    public void WhenFixtureCopyRuns(string action, string from, string captureAs)
    {
        action.Should().Be("fixture.copy");
        this.capture = this.Step(action, $"from: {from}\ncaptureAs: {captureAs}");
    }

    [Then("{string} is non-null and inside the workspace")]
    public void ThenSeedsPathIsInTheWorkspace(string reference)
    {
        reference.Should().EndWith(".path");
        var path = Value(this.capture!, "path").Should().BeOfType<string>().Subject;
        Path.GetFullPath(path).Should().StartWith(Path.GetFullPath(this.workspace!), "the copy lands in the case workspace");
        File.Exists(path).Should().BeTrue();
    }

    [Then("the copied file has at least one line, each a valid JSON string literal")]
    public void ThenEachLineIsAJsonString()
    {
        var path = (string)Value(this.capture!, "path")!;
        var lines = File.ReadAllLines(path);
        lines.Should().NotBeEmpty();
        foreach (var line in lines)
        {
            using var literal = JsonDocument.Parse(line);
            literal.RootElement.ValueKind.Should().Be(JsonValueKind.String, "line {0}", line);
        }

        FuzzSeeds.Parse(lines).Should().HaveCount(lines.Length, "FuzzSeeds decodes every line of the copy");
        this.output.WriteLine($"{lines.Length} seed literals in {path}");
    }

    // ---------------- hostApi (service:designer-host) ----------------

    [Given("{string} ran with {string} on an in-memory host")]
    public void GivenTheHostStarted(string action, string yaml)
    {
        action.Should().Be("host.start");
        var started = this.Step(action, yaml);
        Value(started, "started").Should().Be(true, Value(started, "error") as string);
        var items = (IDictionary)AcceptanceBinding.Get(this.Case(), "Items")!;
        var entry = items[AcceptanceBinding.Constant(HostDriverType, "ItemKey")!];
        entry.Should().NotBeNull("host.start registered its host with the case");
        AcceptanceBinding.Get(entry!, "Process").Should().BeNull("mode: testServer starts no process");
        AcceptanceBinding.Get(entry!, "Server").Should().NotBeNull("the host runs on TestServer, in memory");
    }

    // ---------------- helpers ----------------

    private static string GeneratedSha256(string name, int seed, int iterations)
    {
        var target = FuzzTargets.Create(name);
        var random = new Random(seed);
        var programs = Enumerable.Range(0, iterations).Select(i => target.Generate(random, i)).ToList();
        return FuzzInput.Sha256(programs);
    }

    private static IReadOnlyDictionary<string, string> Snapshot(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(
            f => Path.GetRelativePath(folder, f).Replace('\\', '/'),
            f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))),
            StringComparer.Ordinal);

    private static object? Value(object capture, string key) => AcceptanceBinding.Call(capture, "Value", key);

    private static IReadOnlyList<object> Findings(object capture) => ((IList)Value(capture, "findings")!).Cast<object>().ToList();

    private static IReadOnlyList<string> Strings(object? list) => ((IEnumerable)list!).Cast<object>().Select(o => (string)o).ToList();

    private static string Describe(object capture) =>
        string.Join(", ", ((IEnumerable<string>)AcceptanceBinding.Get(capture, "Keys")!).Select(k => $"{k}={Format(Value(capture, k))}"));

    private static string Format(object? value) => value switch
    {
        null => "null",
        string text => text,
        IList list => "[" + string.Join("; ", list.Cast<object>().Select(Describe)) + "]",
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
    };

    private object Case() =>
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Values.Cast<object>().Should().ContainSingle().Which;

    private object? Raw(string action, string yaml) =>
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.OpaNetActions", StageHandlers[action], AcceptanceBinding.FakeRequest(action, yaml, this.run!, this.caseName!));

    /// <summary>Runs an implemented handler and checks its capture against the catalog (open shapes may omit keys).</summary>
    private object Step(string action, string yaml)
    {
        ((IEnumerable<string>)AcceptanceBinding.Type("OpaNet.Acceptance.OpaNetActions").GetProperty("Implemented")!.GetValue(null)!)
            .Should().Contain(action, "{0} is implemented, not a stub", action);
        var result = this.Raw(action, yaml)!;
        var problems = (IEnumerable<string>)AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "Check", action, result)!;
        problems.Where(p => action == "fuzz.run" || !p.Contains("missing key", StringComparison.Ordinal))
            .Should().BeEmpty("the {0} capture matches actions.catalog.yaml", action);
        return result;
    }

    /// <summary>Generates exactly as <paramref name="inner"/> but executes nothing, so a run yields only its input sequence.</summary>
    private sealed class SequenceOnlyTarget(IFuzzTarget inner) : IFuzzTarget
    {
        public string Name => inner.Name;

        public string Generate(Random random, int iteration) => inner.Generate(random, iteration);

        public FuzzResult Execute(string input, CancellationToken cancellationToken) => FuzzResult.Ok;
    }

    /// <summary>A test-only target that emits <c>crashing</c> at one iteration and throws for it (FuzzRunner's crash path).</summary>
    private sealed class PlantedTarget(string crashing, int at) : IFuzzTarget
    {
        private int executed;

        public string Name => "planted";

        public int Executed => this.executed;

        public string Generate(Random random, int iteration) => iteration == at ? crashing : $"in{iteration}-{random.Next(100)}";

        public FuzzResult Execute(string input, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref this.executed);
            return input == crashing ? throw new InvalidOperationException($"planted crash for '{input}'") : FuzzResult.Ok;
        }
    }
}
