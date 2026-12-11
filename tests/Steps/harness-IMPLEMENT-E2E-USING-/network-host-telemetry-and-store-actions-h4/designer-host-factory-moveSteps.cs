// -----------------------------------------------------------------------
// <copyright file="designer-host-factory-moveSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.network_host_telemetry_and_store_actions_h4;

using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Designer.Host.Tests;
using OpaNet.TestFixtures;
using OpaNet.TestFixtures.Designer;
using Reqnroll;

/// <summary>
/// Step definitions for <c>designer-host-factory-move.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Network
/// Host Telemetry and Store Actions H4", Stage 5.3 Designer Host Factory Move). <see cref="HarnessBaselineTests"/> runs
/// in-process against the baselines embedded in <c>OpaNet.Designer.Host.Tests</c>; <c>tests/OpaNet.Designer.Host.Tests</c>
/// and the closure and fixture-reference tests of <c>OpaNet.Acceptance.UnitTest</c> run as child
/// <c>dotnet test --no-build</c> processes whose TRX lands in a <see cref="TempDirFixture"/>. The Stage 5.2 scenarios are
/// replayed from the committed <c>designer-host-capture-tooling.feature</c> through <see cref="DesignerHostCaptureToolingSteps"/>.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class DesignerHostFactoryMoveSteps
{
    private const string FeatureTitle = "network_host_telemetry_and_store_actions_h4_designer_host_factory_move";
    private const string FsRootVariable = "OPANET_E2E_FS_ROOT";
    private const string FactoryAssemblyName = "OpaNet.TestFixtures.Designer";
    private const string DesignerTestsName = "OpaNet.Designer.Host.Tests";
    private const string DesignerTestsProject = "tests/OpaNet.Designer.Host.Tests/OpaNet.Designer.Host.Tests.csproj";
    private const string BaselineDirectory = "testdata/harness-baselines/designer-host";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string UnitTestProject = "OpaNet.Acceptance.UnitTest";
    private const string MsTestProject = "OpaNet.Acceptance.MsTest";
    private const string ClosureTests = "OpaNet.Acceptance.UnitTest.HarnessDependencyClosureTests";
    private const string FixtureReferenceTests = "OpaNet.Acceptance.UnitTest.FixtureAssemblyReferenceTests";
    private const string ClosureTestsFile = "tests/bdd/bindings/dotnet/OpaNet.Acceptance.UnitTest/HarnessDependencyClosureTests.cs";
    private const string Stage52Feature = "tests/Features/harness-IMPLEMENT-E2E-USING-/network-host-telemetry-and-store-actions-h4/designer-host-capture-tooling.feature";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    private static readonly TimeSpan RunTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan GitTimeout = TimeSpan.FromMinutes(1);
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly Regex CommitId = new("^(?:[0-9a-f]{40}|[0-9a-f]{64})$", RegexOptions.CultureInvariant);

    // Variables a child run must not inherit: the capture redirect, the acceptance journal and the ci-only switch.
    private static readonly string[] AlwaysUnset = ["OPANET_CAPTURE_BASELINES", "OPANET_ACCEPTANCE_JOURNAL", "OPANET_ACCEPTANCE_PROCESS"];

    private static readonly ConcurrentDictionary<string, Lazy<Task<TrxRun>>> Runs = new(StringComparer.Ordinal);
    private static readonly object RunFixtureLock = new();
    private static TempDirFixture? runFixture;

    private readonly IReqnrollOutputHelper output;
    private readonly List<IDisposable> disposables = [];
    private readonly Dictionary<string, Exception?> testOutcomes = new(StringComparer.Ordinal);

    private string? baselineFile;
    private byte[] expectedBytes = [];
    private byte[] actualBytes = [];
    private GoldenComparison? comparison;

    private string? sourceRelative;
    private string expectedSource = string.Empty;
    private string actualSource = string.Empty;

    private TrxRun? designerRun;
    private TrxRun? unitTestRun;

    private List<ReplayedStep> replayed = [];
    private List<FeatureStep> replayScenario = [];

    private JsonElement meta;
    private string? captureCommit;

    private string? productFolder;
    private List<string> fixtureReferences = [];

    public DesignerHostFactoryMoveSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private static string RepoRoot { get; } = FindRepoRoot();

    private static string BuildConfiguration { get; } =
        typeof(DesignerHostFactoryMoveSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static string TargetFramework { get; } = new DirectoryInfo(AppContext.BaseDirectory).Name;

    private static Assembly DesignerTestAssembly => typeof(HarnessBaselineTests).Assembly;

    private static string UnitTestOutput => BindingOutput(UnitTestProject);

    [AfterTestRun]
    public static void DisposeRunFixture()
    {
        lock (RunFixtureLock)
        {
            runFixture?.Dispose();
            runFixture = null;
        }
    }

    [AfterScenario]
    public void DisposeScenarioFixtures()
    {
        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }

        this.disposables.Clear();
    }

    // ---------------- Factory behaviour is byte-identical after the move ----------------

    [Given("the embedded {string} captured at the capture commit C")]
    public void GivenTheEmbeddedBaseline(string file)
    {
        HarnessBaselineCapture.Files.Should().Contain(file);
        this.baselineFile = file;
        this.expectedBytes = EmbeddedBaseline(file);
        this.captureCommit = CheckAgainstMeta(file, this.expectedBytes);
        this.output.WriteLine($"{file}: {this.expectedBytes.Length} bytes, captured at {this.captureCommit}");
    }

    [Given("DesignerHostFactory compiled into {string}, not into {string}")]
    public void GivenTheFactoryMoved(string holder, string formerHolder)
    {
        typeof(DesignerHostFactory).Assembly.GetName().Name.Should().Be(holder);
        DesignerTestAssembly.GetName().Name.Should().Be(formerHolder);
        DesignerTestAssembly.GetTypes().Should().NotContain(t => t.Name == nameof(DesignerHostFactory), "the factory left the test assembly (D-33 (a))");
        typeof(DesignerHostFactory).Namespace.Should().Be(FactoryAssemblyName);
    }

    [When("HarnessBaselineTests reruns the probe against the moved factory under a TempDirFixture root")]
    public async Task WhenTheProbeReruns()
    {
        var root = this.NewFixture();
        var text = await DesignerHostBehaviorProbe.DescribeAsync(root.Path);
        this.actualBytes = Utf8NoBom.GetBytes(text);
        this.comparison = GoldenComparer.Compare(this.expectedBytes, this.actualBytes, []);
        this.output.WriteLine(text.TrimEnd('\n'));
        await this.RunBaselineTestAsync(nameof(HarnessBaselineTests.CompareBehavior), t => t.CompareBehavior());
    }

    [Then("GoldenComparer reports match true with no normalizer")]
    public void ThenGoldenComparerMatches()
    {
        this.comparison.Should().NotBeNull();
        this.comparison!.Match.Should().BeTrue("{0} must match the moved factory's probe: {1}", this.baselineFile, this.comparison.Diff);
        this.actualBytes.Should().Equal(this.expectedBytes, "a match with no normalizer is byte identity");
    }

    [Then("HarnessBaselineTests.CompareBehavior passes")]
    [Then("HarnessBaselineTests.CompareSource passes")]
    public void ThenTheBaselineTestPasses()
    {
        this.testOutcomes.Should().NotBeEmpty();
        foreach (var (name, failure) in this.testOutcomes)
        {
            failure.Should().BeNull("HarnessBaselineTests.{0} must pass: {1}", name, failure?.Message);
        }
    }

    // ---------------- Moved source differs only by namespace ----------------

    [When("the test reads the moved {string} from the checkout and replaces only its namespace line")]
    public void WhenTheMovedSourceIsRead(string relative)
    {
        relative.Should().Be(HarnessBaselineTests.MovedSourcePath).And.Be(HarnessBaselineCapture.CurrentSourcePath);
        this.sourceRelative = relative;
        this.expectedSource = Utf8NoBom.GetString(this.expectedBytes);
        this.actualSource = Utf8NoBom.GetString(File.ReadAllBytes(RepoPath(relative)));

        var expectedLine = SingleNamespaceLine(this.expectedSource);
        var actualLine = SingleNamespaceLine(this.actualSource);
        var replaced = string.Concat(this.actualSource.AsSpan(0, actualLine.Index), expectedLine.Value, this.actualSource.AsSpan(actualLine.Index + actualLine.Length));
        this.comparison = GoldenComparer.Compare(this.expectedBytes, Utf8NoBom.GetBytes(replaced), [GoldenNormalization.Newlines]);

        var log = this.RunBaselineTest(nameof(HarnessBaselineTests.CompareSource), t => t.CompareSource());
        log.Should().Contain($"source.path={relative} ", "CompareSource reads the moved file");
    }

    [Then("the bytes are equal after line-ending normalisation")]
    public void ThenTheBytesAreEqual()
    {
        this.comparison!.Match.Should().BeTrue("{0} differs from {1} by more than its namespace line: {2}", this.sourceRelative, this.baselineFile, this.comparison.Diff);
    }

    [Then("the only line that differs is {string} against {string}")]
    public void ThenTheOnlyLineThatDiffers(string before, string after)
    {
        var expected = Lines(this.expectedSource);
        var actual = Lines(this.actualSource);
        actual.Should().HaveCount(expected.Count);
        var differing = Enumerable.Range(0, expected.Count).Where(i => expected[i] != actual[i]).ToList();
        differing.Should().ContainSingle("only the namespace line moves");
        expected[differing[0]].Should().Be(before);
        actual[differing[0]].Should().Be(after).And.Be($"namespace {typeof(DesignerHostFactory).Namespace};");
    }

    // ---------------- Existing designer tests still pass ----------------

    [Given("the moved factory referenced by {string}")]
    public void GivenTheMovedFactoryReferencedBy(string project)
    {
        project.Should().Be("tests/" + DesignerTestsName);
        File.ReadAllText(RepoPath(DesignerTestsProject)).Should().Contain(@"..\OpaNet.TestFixtures.Designer\OpaNet.TestFixtures.Designer.csproj");
        DesignerTestAssembly.GetReferencedAssemblies().Select(a => a.Name).Should().Contain(FactoryAssemblyName);
        File.Exists(RepoPath($"tests/{DesignerTestsName}/DesignerHostFactory.cs")).Should().BeFalse("the factory source moved out");
    }

    [When(@"^tests/OpaNet\.Designer\.Host\.Tests runs on the gate$")]
    public async Task WhenTheDesignerTestsRun()
    {
        this.designerRun = await this.RunAsync(DesignerTestsProject, filter: null);
    }

    [Then("0 tests fail and at least one test passes")]
    public void ThenNoTestFails()
    {
        var run = this.designerRun!;
        run.Counter("failed").Should().Be(0, run.Describe());
        run.Counter("error").Should().Be(0, run.Describe());
        run.Counter("timeout").Should().Be(0, run.Describe());
        run.Counter("passed").Should().BePositive(run.Describe());
        run.ExitCode.Should().Be(0, run.Describe());
    }

    [Then("InventoryContainsBaseline passes and finds every original test of {string}")]
    public void ThenInventoryContainsBaselinePasses(string file)
    {
        file.Should().Be(HarnessBaselineCapture.InventoryFile);
        var results = this.designerRun!.Results.Where(r => r.ClassName == typeof(HarnessBaselineTests).FullName && r.TestName == nameof(HarnessBaselineTests.InventoryContainsBaseline)).ToList();
        results.Should().ContainSingle(this.designerRun.Describe()).Which.Outcome.Should().Be("Passed", this.designerRun.Describe());

        var baseline = Utf8NoBom.GetString(EmbeddedBaseline(file));
        TestInventory.Missing(baseline, TestInventory.Describe(DesignerTestAssembly)).Should().BeEmpty();
    }

    [Then("every original test of the inventory ran in that run without failing")]
    public void ThenEveryOriginalTestRan()
    {
        var baseline = Lines(Utf8NoBom.GetString(EmbeddedBaseline(HarnessBaselineCapture.InventoryFile))).Where(l => l.Length > 0).ToList();
        baseline.Should().NotBeEmpty();
        // The inventory lists "Class.Method" once and "Class.Method [args]" per data row; the TRX holds one result
        // per data row (named by its DisplayName or arguments), matched here on its TestMethod class and name.
        var methods = baseline
            .Select(line => line.IndexOf(" [", StringComparison.Ordinal) is var bracket and >= 0 ? (Name: line[..bracket], Row: true) : (Name: line, Row: false))
            .GroupBy(entry => entry.Name, StringComparer.Ordinal)
            .Select(group => (Name: group.Key, Rows: group.Count(entry => entry.Row)))
            .ToList();
        var missing = new List<string>();
        foreach (var (name, rows) in methods)
        {
            var dot = name.LastIndexOf('.');
            var (className, method) = (name[..dot], name[(dot + 1)..]);
            var ran = this.designerRun!.Results.Where(r => r.ClassName == className && r.MethodName == method).ToList();
            if (ran.Count < Math.Max(1, rows) || ran.Any(r => r.Outcome is not "Passed"))
            {
                missing.Add($"{name}: {rows} inventory rows, ran {ran.Count} [{string.Join(", ", ran.Select(r => r.Outcome))}]");
            }
        }

        missing.Should().BeEmpty("every original test runs and passes: {0}\n{1}", string.Join("; ", missing), this.designerRun!.Describe());
        this.output.WriteLine($"{methods.Count} original designer test methods ({baseline.Count} inventory lines) ran and passed");
    }

    // ---------------- The Stage 5.2 scenarios hold after the move ----------------

    [Given(@"^the moved factory and the retargeted HarnessBaselineCapture\.SourcePath\(\)$")]
    public void GivenTheRetargetedSourcePath()
    {
        this.GivenTheMovedFactory();
        HarnessBaselineCapture.CurrentSourcePath.Should().Be(HarnessBaselineTests.MovedSourcePath);
        HarnessBaselineCapture.SourcePath().Should().Be(RepoPath(HarnessBaselineCapture.CurrentSourcePath));
    }

    [Given("the moved factory")]
    public void GivenTheMovedFactory()
    {
        typeof(DesignerHostFactory).Assembly.GetName().Name.Should().Be(FactoryAssemblyName);
        typeof(DesignerHostFactory).Assembly.Should().NotBeSameAs(DesignerTestAssembly);
        File.Exists(RepoPath(HarnessBaselineTests.MovedSourcePath)).Should().BeTrue();
    }

    [When("the Stage 5.2 {string} E2E scenario runs on the gate")]
    public async Task WhenTheStage52ScenarioRuns(string title)
    {
        this.replayScenario = ReadScenario(RepoPath(Stage52Feature), title);
        this.replayScenario.Should().NotBeEmpty("{0} holds the scenario '{1}'", Stage52Feature, title);
        this.replayed = [];

        var steps = new DesignerHostCaptureToolingSteps(this.output);
        try
        {
            this.output.WriteLine($"Scenario: {title} (replayed from {Stage52Feature})");
            foreach (var step in this.replayScenario)
            {
                this.output.WriteLine($"  {step.Keyword} {step.Text}");
                var watch = Stopwatch.StartNew();
                try
                {
                    await InvokeStep(steps, step);
                    this.output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  -> done. ({watch.Elapsed.TotalSeconds:0.000}s)"));
                    this.replayed.Add(new ReplayedStep(step, null));
                }
                catch (Exception ex)
                {
                    var message = ex.Message.Split('\n')[0].TrimEnd('\r');
                    this.output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  -> error: {message} ({watch.Elapsed.TotalSeconds:0.000}s)"));
                    this.replayed.Add(new ReplayedStep(step, ex));
                    break;
                }
            }
        }
        finally
        {
            steps.RestoreScenarioState();
        }
    }

    [Then("every step of it passes, in the feature's order")]
    public void ThenEveryStepPasses()
    {
        var failed = this.replayed.FirstOrDefault(r => r.Failure is not null);
        failed.Should().BeNull("the replayed step '{0} {1}' failed: {2}", failed?.Step.Keyword, failed?.Step.Text, failed?.Failure);
        this.replayed.Select(r => r.Step).Should().Equal(this.replayScenario, "every step of the scenario ran, in order");
    }

    [Then("it checked DesignerHostFactory in {string}, none in {string} and the capture in {string}")]
    public void ThenItCheckedTheAssemblies(string holder, string fixtures, string captureHolder)
    {
        this.ReplayedStepText().Should().Contain(
            $"the DesignerHostFactory in \"{holder}\", the capture in \"{captureHolder}\", and no DesignerHostFactory in \"{fixtures}\"");
        typeof(DesignerHostFactory).Assembly.GetName().Name.Should().Be(holder);
        typeof(TempDirFixture).Assembly.GetName().Name.Should().Be(fixtures);
        typeof(TempDirFixture).Assembly.GetTypes().Should().NotContain(t => t.Name == nameof(DesignerHostFactory));
        typeof(HarnessBaselineCapture).Assembly.GetName().Name.Should().Be(captureHolder);
    }

    [Then("it checked the four files non-empty and byte-equal across two runs")]
    public void ThenItCheckedTheFourFiles()
    {
        var texts = this.ReplayedStepText();
        texts.Should().Contain("both runs pass and each directory holds exactly these four non-empty files");
        texts.Should().Contain("each file is byte-equal across the two runs and has the size and SHA-256 the gate run logged");
        var table = this.replayScenario.Single(s => s.Text.StartsWith("both runs pass", StringComparison.Ordinal)).Table;
        table.Should().NotBeNull();
        table!.Skip(1).Select(row => row[0]).Should().Equal(HarnessBaselineCapture.Files);
    }

    [Then("it checked HarnessBaselineCapture.CurrentSourcePath against the feature's {string}")]
    public void ThenItCheckedTheCurrentSourcePath(string path)
    {
        this.ReplayedStepText().Should().Contain(
            $"the source baseline is a byte copy of \"{path}\" and the other three are UTF-8 without a BOM with LF line ends");
        HarnessBaselineCapture.CurrentSourcePath.Should().Be(path);
    }

    [Then("a fresh source baseline equals that moved file byte for byte")]
    public async Task ThenAFreshSourceBaselineEqualsTheMovedFile()
    {
        var directory = this.NewFixture().Combine("capture");
        await HarnessBaselineCapture.WriteBaselinesAsync(directory);
        File.ReadAllBytes(Path.Combine(directory, HarnessBaselineCapture.SourceFile))
            .Should().Equal(File.ReadAllBytes(RepoPath(HarnessBaselineCapture.CurrentSourcePath)));
    }

    [Then("BaselineSentinel is in DesignerHostBehaviorProbe's assembly and not in DesignerHostFactory's")]
    public void ThenTheSentinelStaysBesideTheProbe()
    {
        this.ReplayedStepText().Should().Contain(t => t.StartsWith("the probe's DesignerHostFactory is built with", StringComparison.Ordinal));
        typeof(BaselineSentinel).Assembly.Should().BeSameAs(typeof(DesignerHostBehaviorProbe).Assembly);
        typeof(BaselineSentinel).Assembly.Should().NotBeSameAs(typeof(DesignerHostFactory).Assembly);
        typeof(DesignerHostFactory).Assembly.GetTypes().Should().NotContain(t => t.Name == nameof(BaselineSentinel));
    }

    [Then("the probe still emits all nine keys with {string} {string}")]
    public async Task ThenTheProbeEmitsAllNineKeys(string key, string value)
    {
        this.ReplayedStepText().Should().Contain("it emits all nine keys, each once, as ordinal-sorted key-tab-value lines with LF line ends");
        var table = this.replayScenario.Single(s => s.Text == "the keys carry these values").Table;
        table!.Skip(1).Should().ContainSingle(row => row[0] == key).Which[1].Should().Be(value);

        var text = await DesignerHostBehaviorProbe.DescribeAsync(this.NewFixture().Path);
        var lines = Lines(text).Where(l => l.Length > 0).ToList();
        lines.Select(l => l[..l.IndexOf('\t', StringComparison.Ordinal)]).Should().Equal(DesignerHostBehaviorProbe.Keys).And.HaveCount(9);
        lines.Should().Contain($"{key}\t{value}");
    }

    // ---------------- The committed designer baselines keep their provenance ----------------

    [Given("the branch head with {string} and the capture commit C as its ancestor")]
    public async Task GivenTheBranchHead(string directory)
    {
        directory.Should().Be(BaselineDirectory);
        var metaBytes = File.ReadAllBytes(RepoPath($"{directory}/{HarnessBaselineTests.MetaFile}"));
        metaBytes.Should().Equal(EmbeddedBaseline(HarnessBaselineTests.MetaFile), "the gate embeds the committed meta file");
        this.meta = JsonDocument.Parse(metaBytes).RootElement.Clone();
        this.meta.GetProperty("move").GetString().Should().Be(HarnessBaselineTests.Move);

        var commits = this.meta.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("capturedAtCommit").GetString()!).Distinct().ToList();
        commits.Should().NotBeEmpty();
        foreach (var commit in commits)
        {
            CommitId.IsMatch(commit).Should().BeTrue("capturedAtCommit {0} is a full commit id", commit);
            (await Git("merge-base", "--is-ancestor", commit, "HEAD")).ExitCode.Should().Be(0, "C {0} is an ancestor of the branch head", commit);
        }
    }

    [When("HarnessBaselineTests.MetaMatchesFiles runs")]
    public void WhenMetaMatchesFilesRuns()
    {
        this.RunBaselineTest(nameof(HarnessBaselineTests.MetaMatchesFiles), t => t.MetaMatchesFiles());
    }

    [Then("it passes")]
    public void ThenItPasses() => this.ThenTheBaselineTestPasses();

    [Then(@"^movedPaths equals \[HarnessBaselineTests\.PreMoveSourcePath\], which equals HarnessBaselineCapture\.MovedSourcePath ""([^""]*)""$")]
    public void ThenMovedPathsEquals(string path)
    {
        this.meta.GetProperty("movedPaths").EnumerateArray().Select(p => p.GetString()).Should().Equal(HarnessBaselineTests.PreMoveSourcePath);
        HarnessBaselineTests.PreMoveSourcePath.Should().Be(HarnessBaselineCapture.MovedSourcePath).And.Be(path);
        File.Exists(RepoPath(path)).Should().BeFalse("the pre-move path is provenance only after the move");
    }

    [Then("each entry's captureTest is {string}")]
    public void ThenEachCaptureTestIs(string method)
    {
        var expected = $"{typeof(HarnessBaselineCapture).FullName}.{method}";
        typeof(HarnessBaselineCapture).GetMethod(method)!.GetCustomAttribute<TestMethodAttribute>().Should().NotBeNull();
        var entries = this.meta.GetProperty("entries").EnumerateArray().ToList();
        entries.Select(e => e.GetProperty("file").GetString()).Should().BeEquivalentTo(HarnessBaselineCapture.Files);
        entries.Should().OnlyContain(e => e.GetProperty("captureTest").GetString() == expected);
    }

    [Then("every embedded file's SHA-256 equals its entry's sha256")]
    public void ThenEveryShaMatches()
    {
        foreach (var entry in this.meta.GetProperty("entries").EnumerateArray())
        {
            var file = entry.GetProperty("file").GetString()!;
            var bytes = EmbeddedBaseline(file);
            Sha256(bytes).Should().Be(entry.GetProperty("sha256").GetString(), "{0} hashes to its recorded sha256", file);
            bytes.Should().Equal(File.ReadAllBytes(RepoPath($"{BaselineDirectory}/{file}")), "{0} is embedded unchanged", file);
        }
    }

    // ---------------- The harness closure tests pass unchanged after the move ----------------

    [Given("the gate build of {string} and {string}, which completes with no {string} or {string}")]
    public void GivenTheGateBuild(string unitTest, string msTest, string restoreCode, string buildCode)
    {
        foreach (var project in new[] { unitTest, msTest })
        {
            project.Should().BeOneOf(UnitTestProject, MsTestProject);
            File.Exists(Path.Combine(BindingOutput(project), project + ".dll")).Should().BeTrue("{0} is built in {1} before the E2E tests run", project, BuildConfiguration);

            // MSB3277 is an error in both projects, so a finished build had none; NU1107 is a restore error.
            File.ReadAllText(RepoPath($"{BindingsDirectory}/{project}/{project}.csproj"))
                .Should().MatchRegex($@"<MSBuildWarningsAsErrors>[^<]*\b{buildCode}\b", "{0} turns {1} into an error", project, buildCode);
            using var assets = JsonDocument.Parse(File.ReadAllBytes(RepoPath($"{BindingsDirectory}/{project}/obj/project.assets.json")));
            var codes = assets.RootElement.TryGetProperty("logs", out var logs)
                ? logs.EnumerateArray().Select(l => l.GetProperty("code").GetString()).ToList()
                : [];
            codes.Should().NotContain(restoreCode, "{0} restored without {1}", project, restoreCode);
        }

        this.productFolder = Path.Combine(UnitTestOutput, "product");
        Directory.Exists(this.productFolder).Should().BeTrue("AcceptanceProduct.targets writes {0}", this.productFolder);
    }

    [Given("HarnessDependencyClosureTests unchanged since the capture commit C")]
    public async Task GivenTheClosureTestsUnchanged()
    {
        using var metaDoc = JsonDocument.Parse(EmbeddedBaseline(HarnessBaselineTests.MetaFile));
        var commits = metaDoc.RootElement.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("capturedAtCommit").GetString()!).Distinct().ToList();
        foreach (var commit in commits)
        {
            var (exitCode, console) = await Git("diff", "--quiet", commit, "HEAD", "--", ClosureTestsFile);
            exitCode.Should().Be(0, "{0} is unchanged between C {1} and HEAD: {2}", ClosureTestsFile, commit, console);
        }

        (await Git("diff", "--quiet", "HEAD", "--", ClosureTestsFile)).ExitCode.Should().Be(0, "the working tree keeps the committed closure tests");
    }

    [When("the HarnessDependencyClosureTests class runs, enumerating the {string} folder and loading the referenced assemblies from the build output")]
    public async Task WhenTheClosureTestsRun(string folder)
    {
        folder.Should().Be("product");
        var shipped = Directory.EnumerateFiles(this.productFolder!, "OpaNet*.dll").Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal).ToList();
        shipped.Should().NotBeEmpty();
        this.output.WriteLine("product: " + string.Join(", ", shipped));
        this.unitTestRun = await this.UnitTestRunAsync();
    }

    [Then("every test of the class passes, {string} included")]
    public void ThenEveryClosureTestPasses(string method)
    {
        var run = this.unitTestRun!;
        var declared = ClosureTestMethods();
        declared.Should().Contain(method);
        var results = run.Results.Where(r => r.ClassName == ClosureTests).ToList();
        results.Select(r => r.TestName).Should().BeEquivalentTo(declared, run.Describe());
        results.Should().OnlyContain(r => r.Outcome == "Passed", run.Describe());
    }

    // ---------------- The loaded fixture assembly carries no designer reference ----------------

    [Given("the {string} assembly already loaded in the UnitTest process")]
    public void GivenTheFixtureAssembly(string name)
    {
        typeof(TempDirFixture).Assembly.GetName().Name.Should().Be(name);
        File.Exists(Path.Combine(UnitTestOutput, name + ".dll")).Should().BeTrue();
        ReferencesOf(Path.Combine(UnitTestOutput, UnitTestProject + ".dll")).Should().Contain(name, "the UnitTest process loads it");
    }

    [When(@"^a test reads its GetReferencedAssemblies\(\) metadata$")]
    public async Task WhenATestReadsTheReferences()
    {
        this.unitTestRun = await this.UnitTestRunAsync();
        this.fixtureReferences = ReferencesOf(Path.Combine(UnitTestOutput, "OpaNet.TestFixtures.dll"));
        this.fixtureReferences.Should().NotBeEmpty();
        typeof(TempDirFixture).Assembly.GetReferencedAssemblies().Select(a => a.Name!).Should().BeEquivalentTo(this.fixtureReferences, "the E2E and UnitTest copies are the same build");
        this.output.WriteLine("OpaNet.TestFixtures references: " + string.Join(", ", this.fixtureReferences));
    }

    [Then("it names none of these assemblies")]
    public void ThenItNamesNone(DataTable table)
    {
        var forbidden = table.Rows.Select(r => r["assembly"]).ToList();
        forbidden.Should().HaveCount(4);
        this.fixtureReferences.Should().NotContain(forbidden);
        var results = this.unitTestRun!.Results.Where(r => r.ClassName == FixtureReferenceTests).ToList();
        results.Should().ContainSingle(this.unitTestRun.Describe())
            .Which.Should().Match<TrxResult>(r => r.TestName == "TheLoadedFixtureAssembly_ReferencesNoDesignerAssembly" && r.Outcome == "Passed", this.unitTestRun.Describe());
    }

    // ---------------- helpers ----------------

    private static List<string> ClosureTestMethods()
    {
        var source = File.ReadAllText(RepoPath(ClosureTestsFile));
        return Regex.Matches(source, @"\[TestMethod\]\s+public (?:async Task|void) (?<name>\w+)\(").Select(m => m.Groups["name"].Value).ToList();
    }

    private static List<string> ReferencesOf(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        return reader.AssemblyReferences.Select(h => reader.GetString(reader.GetAssemblyReference(h).Name)).ToList();
    }


    // The steps of one scenario of a committed feature: keyword, text and an optional table (header row first).
    private static List<FeatureStep> ReadScenario(string featurePath, string title)
    {
        var steps = new List<FeatureStep>();
        var inScenario = false;
        foreach (var raw in File.ReadAllLines(featurePath))
        {
            var line = raw.Trim();
            if (line.StartsWith("Scenario:", StringComparison.Ordinal))
            {
                if (inScenario)
                {
                    break;
                }

                inScenario = line["Scenario:".Length..].Trim() == title;
                continue;
            }

            if (!inScenario || line.Length == 0 || line.StartsWith('#') || line.StartsWith('@'))
            {
                continue;
            }

            if (line.StartsWith('|'))
            {
                var cells = line.Trim('|').Split('|').Select(c => c.Trim()).ToArray();
                var last = steps[^1];
                steps[^1] = last with { Table = [.. last.Table ?? [], cells] };
                continue;
            }

            var space = line.IndexOf(' ', StringComparison.Ordinal);
            var keyword = line[..space];
            keyword.Should().BeOneOf("Given", "When", "Then", "And", "But");
            steps.Add(new FeatureStep(keyword, line[(space + 1)..], null));
        }

        return steps;
    }

    // Finds the one binding of DesignerHostCaptureToolingSteps that matches the step text (Cucumber {string} or a
    // ^...$ regex), as Reqnroll would, and invokes it with the step's arguments.
    private static async Task InvokeStep(DesignerHostCaptureToolingSteps steps, FeatureStep step)
    {
        var matches = new List<(MethodInfo Method, string[] Args)>();
        foreach (var method in typeof(DesignerHostCaptureToolingSteps).GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            foreach (var attribute in method.GetCustomAttributes<StepDefinitionBaseAttribute>())
            {
                var expression = attribute.Expression ?? string.Empty;
                var pattern = expression.StartsWith('^')
                    ? expression
                    : "^" + Regex.Escape(expression).Replace(@"\{string}", "\"([^\"]*)\"", StringComparison.Ordinal) + "$";
                var match = Regex.Match(step.Text, pattern, RegexOptions.CultureInvariant);
                if (match.Success)
                {
                    matches.Add((method, match.Groups.Cast<Group>().Skip(1).Select(g => g.Value).ToArray()));
                }
            }
        }

        matches.Should().ContainSingle("exactly one binding matches '{0} {1}'", step.Keyword, step.Text);
        var (target, args) = matches[0];
        var parameters = target.GetParameters();
        var values = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            if (parameters[i].ParameterType == typeof(DataTable))
            {
                step.Table.Should().NotBeNull("'{0}' takes a table", step.Text);
                var table = new DataTable(step.Table![0]);
                foreach (var row in step.Table.Skip(1))
                {
                    table.AddRow(row);
                }

                values[i] = table;
            }
            else
            {
                values[i] = args[i];
            }
        }

        try
        {
            if (target.Invoke(steps, values) is Task task)
            {
                await task;
            }
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw ex.InnerException;
        }
    }

    private static byte[] EmbeddedBaseline(string file)
    {
        using var stream = EmbeddedResources.Open(DesignerTestAssembly, HarnessBaselineTests.ResourcePrefix + file);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    // Checks the embedded file against its baselines.meta.json entry and the committed copy; returns capturedAtCommit.
    private static string CheckAgainstMeta(string file, byte[] bytes)
    {
        bytes.Should().NotBeEmpty("{0} is embedded and non-empty", file);
        using var metaDoc = JsonDocument.Parse(EmbeddedBaseline(HarnessBaselineTests.MetaFile));
        metaDoc.RootElement.GetProperty("move").GetString().Should().Be(HarnessBaselineTests.Move);
        var entry = metaDoc.RootElement.GetProperty("entries").EnumerateArray().Single(e => e.GetProperty("file").GetString() == file);
        var commit = entry.GetProperty("capturedAtCommit").GetString()!;
        CommitId.IsMatch(commit).Should().BeTrue("capturedAtCommit is a full commit id, never a ref");
        Sha256(bytes).Should().Be(entry.GetProperty("sha256").GetString(), "{0} hashes to its recorded sha256", file);
        File.ReadAllBytes(RepoPath($"{BaselineDirectory}/{file}")).Should().Equal(bytes, "the embedded {0} is the committed file", file);
        return commit;
    }

    private static Match SingleNamespaceLine(string text)
    {
        var matches = Regex.Matches(text, @"^namespace [^\r\n]*;(?=\r?$)", RegexOptions.CultureInvariant | RegexOptions.Multiline);
        matches.Should().ContainSingle("the file declares exactly one file-scoped namespace");
        return matches[0];
    }

    private static List<string> Lines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();

    private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static string RepoPath(string relative) => Path.Combine([RepoRoot, .. relative.Split('/')]);

    private static string BindingOutput(string project) =>
        RepoPath($"{BindingsDirectory}/{project}/bin/{BuildConfiguration}/{TargetFramework}");

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OpaNet.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("OpaNet.sln not found above " + AppContext.BaseDirectory);
    }

    private static string DotnetCommand()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return !string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet";
    }

    private static string RunDirectory()
    {
        lock (RunFixtureLock)
        {
            runFixture ??= new TempDirFixture();
            var directory = Path.Combine(runFixture.Path, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            return directory;
        }
    }

    private static async Task<(int ExitCode, string Output)> Git(params string[] args)
    {
        var info = NewStartInfo("git");
        info.ArgumentList.Add("--no-pager");
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        return await RunProcessAsync(info, GitTimeout);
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

    // Exit and both output pipes share one budget, so a grandchild that holds the pipes fails within the limit.
    private static async Task<(int ExitCode, string Console)> RunProcessAsync(ProcessStartInfo info, TimeSpan limit)
    {
        var command = $"{Path.GetFileNameWithoutExtension(info.FileName)} {string.Join(' ', info.ArgumentList.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))}";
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

                throw new TimeoutException($"{command} did not finish within {limit}.");
            }

            return (process.ExitCode, await stdout + await stderr);
        }
    }

    private static async Task<TrxRun> ExecuteAsync(string project, string? filter)
    {
        var resultsDirectory = RunDirectory();
        var projectFile = RepoPath(project);
        File.Exists(projectFile).Should().BeTrue("{0} exists", projectFile);

        // --no-build: built in this configuration by this project's references; a nested build would race the outer
        // gate for obj/. The project's own VSTestTestCaseFilter still applies.
        var info = NewStartInfo(DotnetCommand());
        string[] args =
        [
            "test", projectFile, "--configuration", BuildConfiguration, "--no-build",
            "--logger", "trx;LogFileName=run.trx", "--results-directory", resultsDirectory, "-nodeReuse:false",
        ];
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        if (filter is not null)
        {
            info.ArgumentList.Add("--filter");
            info.ArgumentList.Add(filter);
        }

        foreach (var name in info.Environment.Keys.ToList())
        {
            if (name.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase) ||
                AlwaysUnset.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                info.Environment.Remove(name);
            }
        }

        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        var command = $"dotnet {string.Join(' ', info.ArgumentList.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))}";

        var (exitCode, console) = await RunProcessAsync(info, RunTimeout);
        var trx = Path.Combine(resultsDirectory, "run.trx");
        File.Exists(trx).Should().BeTrue("the TRX logger writes {0}.\n{1}", trx, Tail(console));
        return TrxRun.Parse(command, exitCode, console, XDocument.Load(trx));
    }

    private static string Tail(string text) => text.Length <= 4000 ? text : "..." + text[^4000..];

    private Task<TrxRun> UnitTestRunAsync() =>
        this.RunAsync($"{BindingsDirectory}/{UnitTestProject}/{UnitTestProject}.csproj", $"FullyQualifiedName~{ClosureTests}|FullyQualifiedName~{FixtureReferenceTests}");

    private async Task<TrxRun> RunAsync(string project, string? filter)
    {
        var run = await Runs.GetOrAdd($"{project}|{filter}", _ => new Lazy<Task<TrxRun>>(() => ExecuteAsync(project, filter))).Value;
        this.output.WriteLine($"{run.Command} -> exit {run.ExitCode}, counters {run.CounterSummary}");
        return run;
    }

    private List<string> ReplayedStepText() =>
        this.replayed.Where(r => r.Failure is null).Select(r => r.Step.Text).ToList();

    // Runs a HarnessBaselineTests method in-process with an in-memory TestContext; records its failure, returns its log.
    private string RunBaselineTest(string name, Action<HarnessBaselineTests> test) =>
        this.RunBaselineTestAsync(name, t =>
        {
            test(t);
            return Task.CompletedTask;
        }).GetAwaiter().GetResult();

    private async Task<string> RunBaselineTestAsync(string name, Func<HarnessBaselineTests, Task> test)
    {
        var context = new LogTestContext();
        try
        {
            await test(new HarnessBaselineTests { TestContext = context });
            this.testOutcomes[name] = null;
        }
        catch (Exception ex)
        {
            this.testOutcomes[name] = ex;
        }

        this.output.WriteLine($"HarnessBaselineTests.{name}: {(this.testOutcomes[name] is null ? "passed" : "failed: " + this.testOutcomes[name]!.Message)}");
        return context.Log;
    }

    private TempDirFixture NewFixture()
    {
        var root = Environment.GetEnvironmentVariable(FsRootVariable);
        var fixture = string.IsNullOrWhiteSpace(root) ? new TempDirFixture() : new TempDirFixture(root);
        this.disposables.Add(fixture);
        return fixture;
    }

    private sealed record FeatureStep(string Keyword, string Text, string[][]? Table)
    {
        public bool Equals(FeatureStep? other) =>
            other is not null && this.Keyword == other.Keyword && this.Text == other.Text;

        public override int GetHashCode() => HashCode.Combine(this.Keyword, this.Text);
    }

    private sealed record ReplayedStep(FeatureStep Step, Exception? Failure);

    private sealed record TrxResult(string ClassName, string MethodName, string TestName, string Outcome, string Message);

    private sealed record TrxRun(string Command, int ExitCode, string Console, IReadOnlyDictionary<string, int> Counters, IReadOnlyList<TrxResult> Results)
    {
        public string CounterSummary => string.Join(' ', this.Counters.Where(c => c.Value != 0).Select(c => $"{c.Key}={c.Value}"));

        public static TrxRun Parse(string command, int exitCode, string console, XDocument trx)
        {
            XNamespace ns = TrxNamespace;
            var counters = trx.Descendants(ns + "Counters").Single().Attributes()
                .ToDictionary(a => a.Name.LocalName, a => int.Parse(a.Value, CultureInfo.InvariantCulture), StringComparer.Ordinal);
            var methods = trx.Descendants(ns + "UnitTest").ToDictionary(
                unitTest => (string)unitTest.Attribute("id")!,
                unitTest => unitTest.Element(ns + "TestMethod"),
                StringComparer.OrdinalIgnoreCase);
            var results = trx.Descendants(ns + "UnitTestResult")
                .Select(result => (Result: result, Method: methods.GetValueOrDefault((string)result.Attribute("testId")!)))
                .Select(pair => new TrxResult(
                    (string?)pair.Method?.Attribute("className") ?? string.Empty,
                    (string?)pair.Method?.Attribute("name") ?? string.Empty,
                    (string)pair.Result.Attribute("testName")!,
                    (string)pair.Result.Attribute("outcome")!,
                    (string?)pair.Result.Element(ns + "Output")?.Element(ns + "ErrorInfo")?.Element(ns + "Message") ?? string.Empty))
                .ToList();
            return new TrxRun(command, exitCode, console, counters, results);
        }

        public int Counter(string name) => this.Counters.TryGetValue(name, out var value) ? value : 0;

        public string Describe() =>
            $"{this.Command} exited {this.ExitCode}; counters: {this.CounterSummary}; non-passed: " +
            $"{string.Join(", ", this.Results.Where(r => r.Outcome != "Passed").Take(20).Select(r => $"{r.ClassName}.{r.TestName}={r.Outcome}"))}\n{Tail(this.Console)}";
    }

    /// <summary>A <see cref="TestContext"/> that keeps the log in memory.</summary>
    private sealed class LogTestContext : TestContext
    {
        private readonly StringBuilder log = new();
        private readonly Dictionary<string, object?> properties = new(StringComparer.Ordinal);

        public string Log => this.log.ToString();

        public override IDictionary Properties => this.properties;

        public override void AddResultFile(string fileName)
        {
        }

        public override void Write(string? message) => this.log.Append(message);

        public override void Write(string format, params object?[] args) => this.log.AppendFormat(CultureInfo.InvariantCulture, format, args);

        public override void WriteLine(string? message) => this.log.Append(message).Append('\n');

        public override void WriteLine(string format, params object?[] args) =>
            this.log.AppendFormat(CultureInfo.InvariantCulture, format, args).Append('\n');
    }
}
