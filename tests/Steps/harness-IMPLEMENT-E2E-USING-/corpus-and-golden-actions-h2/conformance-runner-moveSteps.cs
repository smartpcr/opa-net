// -----------------------------------------------------------------------
// <copyright file="conformance-runner-moveSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.corpus_and_golden_actions_h2;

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
using OpaNet.Conformance;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>conformance-runner-move.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Corpus and
/// Golden Actions H2", Stage 3.2 Conformance Runner Move). <see cref="HarnessBaselineTests"/> runs in-process against the
/// baselines embedded in <c>OpaNet.Conformance</c>; <c>tests/OpaNet.Conformance</c> and the
/// <c>HarnessDependencyClosureTests</c> of <c>OpaNet.Acceptance.UnitTest</c> run as child <c>dotnet test --no-build</c>
/// processes (built in this configuration by this project's references) whose TRX lands in a <see cref="TempDirFixture"/>.
/// The harness roots are read with <see cref="MetadataReader"/>, so nothing extra loads in this process. The author's
/// off-gate replay verdict is read from the committed PR evidence beside the feature and checked against the committed
/// baselines and git.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class ConformanceRunnerMoveSteps
{
    private const string FeatureTitle = "corpus_and_golden_actions_h2_conformance_runner_move";
    private const string CoreAssemblyName = "OpaNet.Conformance.Core";
    private const string TestAssemblyName = "OpaNet.Conformance";
    private const string UnitTestProject = "OpaNet.Acceptance.UnitTest";
    private const string ClosureTests = "OpaNet.Acceptance.UnitTest.HarnessDependencyClosureTests";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string InconclusivePrefix = "Assert.Inconclusive failed. ";
    private const string PlaceholderBlock = "<!-- baseline-replay:begin -->pending-review<!-- baseline-replay:end -->";
    private const string EvidenceFile = "tests/Features/harness-IMPLEMENT-E2E-USING-/corpus-and-golden-actions-h2/conformance-runner-move.pr-evidence.md";

    private static readonly TimeSpan RunTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan GitTimeout = TimeSpan.FromMinutes(1);
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly Regex CommitId = new("^(?:[0-9a-f]{40}|[0-9a-f]{64})$", RegexOptions.CultureInvariant);

    // Variables a child run must not inherit: the capture redirect, the acceptance journal and the ci-only switch.
    private static readonly string[] AlwaysUnset = ["OPANET_CAPTURE_BASELINES", "OPANET_ACCEPTANCE_JOURNAL", "OPANET_ACCEPTANCE_PROCESS"];

    // The three roots of HarnessDependencyClosureTests, by the type that names each, and the file the root is built to.
    private static readonly Dictionary<string, string> RootFiles = new(StringComparer.Ordinal)
    {
        ["OpaNetExtension"] = "OpaNet.Acceptance.dll",
        ["Suite_RegoLanguage"] = "OpaNet.Acceptance.MsTest.dll",
        ["AcceptanceExpected"] = "suiterun.dll",
    };

    private static readonly ConcurrentDictionary<string, Lazy<Task<TrxRun>>> Runs = new(StringComparer.Ordinal);
    private static readonly object RunFixtureLock = new();
    private static TempDirFixture? runFixture;

    private readonly IReqnrollOutputHelper output;
    private readonly Dictionary<string, Exception?> testOutcomes = new(StringComparer.Ordinal);

    private string? baselineFile;
    private byte[] expectedBytes = [];
    private byte[] actualBytes = [];
    private GoldenComparison? comparison;
    private string? captureCommit;

    private List<string> apiBaseline = [];
    private List<string> apiAdditions = [];
    private List<string> apiActual = [];

    private string inventoryBaseline = string.Empty;
    private string inventoryFresh = string.Empty;
    private IReadOnlyList<string> inventoryMissing = [];
    private IReadOnlyList<string> inventoryAdded = [];
    private string inventoryLog = string.Empty;

    private TrxRun? conformanceRun;
    private TrxRun? closureRun;

    private Assembly? testAssembly;
    private List<string> markedByInventory = [];
    private List<string> markedByReflection = [];
    private List<string> libraryMarked = [];

    private Dictionary<string, string> rootPaths = new(StringComparer.Ordinal);
    private List<string> rootReferences = [];

    private string? productFolder;
    private List<string> productAssemblies = [];

    private string? baselineDirectory;
    private JsonElement meta;
    private List<string> captureCommits = [];
    private string evidence = string.Empty;
    private JsonElement replay;

    public ConformanceRunnerMoveSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private static string RepoRoot { get; } = FindRepoRoot();

    private static string BuildConfiguration { get; } =
        typeof(ConformanceRunnerMoveSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static string TargetFramework { get; } = new DirectoryInfo(AppContext.BaseDirectory).Name;

    private static Assembly ConformanceTestAssembly => typeof(HarnessBaselineTests).Assembly;

    private static Assembly RunnerAssembly => typeof(ConformanceRunner).Assembly;

    private static string UnitTestOutput =>
        RepoPath($"{BindingsDirectory}/{UnitTestProject}/bin/{BuildConfiguration}/{TargetFramework}");

    [AfterTestRun]
    public static void DisposeRunFixture()
    {
        lock (RunFixtureLock)
        {
            runFixture?.Dispose();
            runFixture = null;
        }
    }

    // ---------------- Conformance outcomes are byte-identical after the move ----------------

    [Given("the embedded {string} captured at the capture commit C")]
    public void GivenTheEmbeddedBaselineCapturedAtC(string file)
    {
        this.baselineFile = file;
        this.expectedBytes = EmbeddedBaseline(file);
        this.captureCommit = CheckAgainstMeta(file, this.expectedBytes);
        this.output.WriteLine($"{file}: {this.expectedBytes.Length} bytes, capturedAtCommit {this.captureCommit}");
    }

    [When("HarnessBaselineTests.CompareOutcomes reruns the moved runner over the embedded corpus")]
    public void WhenCompareOutcomesReruns()
    {
        RunnerAssembly.GetName().Name.Should().Be(CoreAssemblyName, "the runner moved out of the test assembly");
        ConformanceCorpus.Cases.Should().NotBeEmpty("the corpus is embedded in the runner library");

        this.actualBytes = Utf8NoBom.GetBytes(HarnessBaselineCapture.DescribeOutcomes());
        this.comparison = GoldenComparer.Compare(this.expectedBytes, this.actualBytes, []);
        this.RunBaselineTest(nameof(HarnessBaselineTests.CompareOutcomes), t => t.CompareOutcomes());
    }

    [Then("GoldenComparer reports match true with no normalizer")]
    public void ThenGoldenComparerReportsMatch()
    {
        this.comparison.Should().NotBeNull();
        this.comparison!.Match.Should().BeTrue("the moved runner's outcomes equal {0} byte for byte: {1}", this.baselineFile, this.comparison.Diff);
        this.comparison.Diff.Should().BeEmpty();
        Sha256(this.actualBytes).Should().Be(Sha256(this.expectedBytes));
    }

    [Then("^(CompareOutcomes|CompareApi|InventoryContainsBaseline) passes$")]
    public void ThenTheBaselineTestPasses(string method)
    {
        this.testOutcomes.Should().ContainKey(method, "{0} ran in this scenario", method);
        this.testOutcomes[method].Should().BeNull("HarnessBaselineTests.{0} must pass: {1}", method, this.testOutcomes[method]?.Message);
    }

    // ---------------- Public surface changes only by the declared additions ----------------

    [Given("the embedded {string} and {string}")]
    public void GivenTheEmbeddedApiBaselineAndAdditions(string apiFile, string additionsFile)
    {
        apiFile.Should().Be(HarnessBaselineCapture.ApiFile);
        additionsFile.Should().Be(HarnessBaselineTests.AdditionsFile);
        var baselineBytes = EmbeddedBaseline(apiFile);
        this.captureCommit = CheckAgainstMeta(apiFile, baselineBytes);
        this.apiBaseline = Lines(Utf8NoBom.GetString(baselineBytes));
        this.apiAdditions = Lines(Utf8NoBom.GetString(EmbeddedBaseline(additionsFile)));

        this.apiBaseline.Should().NotBeEmpty();
        this.apiAdditions.Should().NotBeEmpty("{0} declares the additions", additionsFile);
        this.apiAdditions.Should().OnlyHaveUniqueItems();
        this.apiAdditions.Intersect(this.apiBaseline, StringComparer.Ordinal).Should().BeEmpty("a declared addition is not already in the baseline");
    }

    [When("CompareApi describes the moved types")]
    public void WhenCompareApiDescribesTheMovedTypes()
    {
        HarnessBaselineCapture.MovedTypes.Should().OnlyContain(t => t.Assembly == RunnerAssembly, "every moved type lives in {0}", CoreAssemblyName);
        typeof(ConformanceSource).Assembly.Should().BeSameAs(RunnerAssembly);
        this.apiActual = Lines(ApiSurface.Describe(HarnessBaselineCapture.MovedTypes.Append(typeof(ConformanceSource))));
        this.RunBaselineTest(nameof(HarnessBaselineTests.CompareApi), t => t.CompareApi());
    }

    [Then("the new surface equals the baseline plus exactly the declared lines")]
    public void ThenTheSurfaceEqualsBaselinePlusAdditions()
    {
        this.apiBaseline.Except(this.apiActual, StringComparer.Ordinal).Should().BeEmpty("no baseline member disappears");
        this.apiActual.Except(this.apiBaseline, StringComparer.Ordinal).Should().BeEquivalentTo(this.apiAdditions, "only the declared lines are added");

        var expected = string.Concat(this.apiBaseline.Concat(this.apiAdditions).Order(StringComparer.Ordinal).Select(l => l + "\n"));
        var actual = string.Concat(this.apiActual.Select(l => l + "\n"));
        var result = GoldenComparer.Compare(Utf8NoBom.GetBytes(expected), Utf8NoBom.GetBytes(actual), []);
        result.Match.Should().BeTrue("the described surface is byte-equal to baseline plus additions: {0}", result.Diff);
    }

    [Then("the declared lines are only {string} and the {string} enum")]
    public void ThenTheDeclaredLinesAreOnly(string method, string enumName)
    {
        var call = Regex.Match(method, @"^(?<type>\w+)\.(?<name>\w+)\((?<parameter>\w+)\)$");
        call.Success.Should().BeTrue("'{0}' names Type.Method(ParameterType)", method);
        var methodPrefix = $"OpaNet.Conformance.{call.Groups["type"].Value}: method ";
        var signature = $" {call.Groups["name"].Value}(OpaNet.Conformance.{call.Groups["parameter"].Value} ";
        var enumPrefix = $"OpaNet.Conformance.{enumName}: ";

        var methods = this.apiAdditions.Where(l => l.StartsWith(methodPrefix, StringComparison.Ordinal)).ToList();
        methods.Should().ContainSingle().Which.Should().Contain(signature);
        var enumLines = this.apiAdditions.Where(l => l.StartsWith(enumPrefix, StringComparison.Ordinal)).ToList();
        enumLines.Should().Contain($"{enumPrefix}type public enum System.Int32");
        enumLines.Where(l => !l.Contains(": type ", StringComparison.Ordinal))
            .Should().OnlyContain(l => l.StartsWith($"{enumPrefix}field public const OpaNet.Conformance.{enumName} ", StringComparison.Ordinal));
        (methods.Count + enumLines.Count).Should().Be(this.apiAdditions.Count, "nothing else is declared");
        Enum.GetNames<ConformanceSource>().Should().Equal("Corpus", "CompileCases", "Scheduler", "Authz");
    }

    // ---------------- No original conformance test disappears ----------------

    [Given("the embedded {string}")]
    public void GivenTheEmbeddedInventory(string file)
    {
        file.Should().Be(HarnessBaselineCapture.InventoryFile);
        var bytes = EmbeddedBaseline(file);
        this.captureCommit = CheckAgainstMeta(file, bytes);
        this.inventoryBaseline = Utf8NoBom.GetString(bytes);
        Lines(this.inventoryBaseline).Should().NotBeEmpty();
    }

    [When("InventoryContainsBaseline describes the moved test assembly")]
    public void WhenInventoryContainsBaselineDescribes()
    {
        this.inventoryFresh = TestInventory.Describe(ConformanceTestAssembly);
        this.inventoryMissing = TestInventory.Missing(this.inventoryBaseline, this.inventoryFresh);
        this.inventoryAdded = TestInventory.Added(this.inventoryBaseline, this.inventoryFresh);
        this.inventoryLog = this.RunBaselineTest(nameof(HarnessBaselineTests.InventoryContainsBaseline), t => t.InventoryContainsBaseline());
    }

    [Then("every baseline line is present")]
    public void ThenEveryBaselineLineIsPresent()
    {
        var fresh = Lines(this.inventoryFresh).ToHashSet(StringComparer.Ordinal);
        Lines(this.inventoryBaseline).Where(line => !fresh.Contains(line)).Should().BeEmpty("no original conformance test disappears");
        this.inventoryMissing.Should().BeEmpty();
        fresh.Should().NotContain(l => l.StartsWith("OpaNet.Conformance.HarnessBaselineTests.", StringComparison.Ordinal), "infrastructure stays out of the inventory");
    }

    [Then("added tests are only logged")]
    public void ThenAddedTestsAreOnlyLogged()
    {
        // The move added ConformanceCorpusLoadTests; it is reported, never counted as a failure.
        this.inventoryAdded.Should().Contain(l => l.StartsWith("OpaNet.Conformance.ConformanceCorpusLoadTests.", StringComparison.Ordinal));
        var logged = Lines(this.inventoryLog);
        logged.Should().Equal(this.inventoryAdded.Select(a => $"inventory.added={a}"), "each added test is logged once and nothing else is");
    }

    // ---------------- Existing conformance tests still pass ----------------

    [Given("the moved runner in {string} referenced by {string}")]
    public void GivenTheMovedRunnerReferencedBy(string core, string project)
    {
        RunnerAssembly.GetName().Name.Should().Be(core);
        ConformanceTestAssembly.GetName().Name.Should().Be(TestAssemblyName);
        ConformanceTestAssembly.GetReferencedAssemblies().Select(r => r.Name).Should().Contain(core);

        var csproj = File.ReadAllText(RepoPath($"{project}/{TestAssemblyName}.csproj"));
        csproj.Should().Contain($@"..\{core}\{core}.csproj");
        foreach (var moved in new[] { "ConformanceRunner.cs", "ConformanceCorpus.cs", "ConformanceCase.cs", "ResultComparer.cs" })
        {
            File.Exists(RepoPath($"{project}/{moved}")).Should().BeFalse("{0} moved out of {1}", moved, project);
            File.Exists(RepoPath($"tests/{core}/{moved}")).Should().BeTrue("{0} moved into {1}", moved, core);
        }
    }

    [When("^tests/OpaNet\\.Conformance runs on the gate$")]
    public async Task WhenTestsOpaNetConformanceRuns()
    {
        this.conformanceRun = await this.RunAsync($"tests/{TestAssemblyName}/{TestAssemblyName}.csproj", filter: null);
    }

    [Then("0 tests fail and at least one test passes")]
    public void ThenZeroTestsFail()
    {
        var run = this.conformanceRun!;
        run.ExitCode.Should().Be(0, run.Describe());
        run.Counter("failed").Should().Be(0, run.Describe());
        run.Counter("error").Should().Be(0, run.Describe());
        run.Counter("timeout").Should().Be(0, run.Describe());
        run.Counter("aborted").Should().Be(0, run.Describe());
        run.Counter("passed").Should().BePositive(run.Describe());
        run.Results.Should().NotContain(r => r.Outcome == "Failed" || r.Outcome == "Error" || r.Outcome == "Timeout");
        run.Results.Should().Contain(r => r.ClassName == "OpaNet.Conformance.HarnessBaselineTests" && r.Outcome == "Passed");
    }

    [Then("skipped tests are only the rows classified by {string} or {string}")]
    public void ThenSkippedTestsAreOnlyClassifiedRows(string exclusionsFile, string unsupportedPrefix)
    {
        exclusionsFile.Should().Be("exclusions.json");
        ExclusionsFile.Resource.Should().EndWith("/" + exclusionsFile);
        unsupportedPrefix.Should().Be(ConformanceActual.UnsupportedBuiltinPrefix);

        var run = this.conformanceRun!;
        var skipped = run.Results.Where(r => r.Outcome != "Passed").ToList();
        // MSTest's TRX counts an Assert.Inconclusive row as not executed (total - executed), not under notExecuted.
        run.Results.Count.Should().Be(run.Counter("total"), run.Describe());
        skipped.Should().OnlyContain(r => r.Outcome == "NotExecuted" || r.Outcome == "Inconclusive", run.Describe());
        skipped.Count.Should().Be(run.Counter("total") - run.Counter("executed"), run.Describe());
        skipped.Should().NotBeEmpty("the embedded corpus carries exclusions.json and unsupported_builtin rows");

        var problems = new List<string>();
        int excluded = 0, unsupported = 0;
        foreach (var row in skipped)
        {
            var message = row.Message.StartsWith(InconclusivePrefix, StringComparison.Ordinal) ? row.Message[InconclusivePrefix.Length..] : row.Message;
            if (row.ClassName != "OpaNet.Conformance.ConformanceTests" || !ConformanceCorpus.ById.TryGetValue(row.TestName, out var testCase))
            {
                problems.Add($"{row.ClassName}.{row.TestName} ({row.Outcome}) is not a conformance corpus row: {message}");
                continue;
            }

            var outcome = ConformanceRunner.Run(testCase, ConformanceCorpus.Target, ConformanceCorpus.Exclusions);
            if (ConformanceCorpus.Exclusions.TryGetValue(row.TestName, out var exclusion))
            {
                var expected = $"excluded: {exclusion.Reason} (owner: {exclusion.Owner})";
                if (outcome.Kind != ConformanceOutcomeKind.Excluded || message != expected || string.IsNullOrWhiteSpace(exclusion.Reason) || string.IsNullOrWhiteSpace(exclusion.Owner))
                {
                    problems.Add($"{row.TestName}: excluded row reports '{message}', expected '{expected}' ({outcome.Kind})");
                }

                excluded++;
            }
            else if (outcome.Kind == ConformanceOutcomeKind.Unsupported && message.StartsWith(unsupportedPrefix + ": ", StringComparison.Ordinal) && message == outcome.Message)
            {
                unsupported++;
            }
            else
            {
                problems.Add($"{row.TestName}: skipped as '{message}' ({outcome.Kind}), neither excluded nor {unsupportedPrefix}");
            }
        }

        this.output.WriteLine($"skipped={skipped.Count} excluded={excluded} unsupported_builtin={unsupported}");
        problems.Should().BeEmpty();
    }

    // ---------------- The infrastructure marker cannot hide tests ----------------

    [Given("the moved test assembly {string}")]
    public void GivenTheMovedTestAssembly(string name)
    {
        this.testAssembly = ConformanceTestAssembly;
        this.testAssembly.GetName().Name.Should().Be(name);
        this.testAssembly.Should().NotBeSameAs(RunnerAssembly, "the runner moved into its own library");
    }

    [When("InfrastructureMarkerIsClosed reflects over it")]
    public void WhenInfrastructureMarkerIsClosedReflects()
    {
        this.markedByInventory = TestInventory.InfrastructureTypes(this.testAssembly!).Select(t => t.FullName!).ToList();
        this.markedByReflection = Marked(this.testAssembly!);
        this.libraryMarked = Marked(RunnerAssembly).Concat(TestInventory.InfrastructureTypes(RunnerAssembly).Select(t => t.FullName!)).ToList();
        this.RunBaselineTest(nameof(HarnessBaselineTests.InfrastructureMarkerIsClosed), t => t.InfrastructureMarkerIsClosed());
    }

    [Then("exactly {string} and {string} carry BaselineInfrastructure")]
    public void ThenExactlyTheseCarryTheMarker(string first, string second)
    {
        this.markedByInventory.Should().Equal(first, second);
        this.markedByReflection.Should().BeEquivalentTo([first, second], "an independent attribute scan finds the same two classes");
        this.testOutcomes[nameof(HarnessBaselineTests.InfrastructureMarkerIsClosed)].Should().BeNull(
            "InfrastructureMarkerIsClosed must pass: {0}", this.testOutcomes[nameof(HarnessBaselineTests.InfrastructureMarkerIsClosed)]?.Message);
    }

    [Then("no type of the runner library carries BaselineInfrastructure")]
    public void ThenNoRunnerTypeCarriesTheMarker()
    {
        this.libraryMarked.Should().BeEmpty();
    }

    // ---------------- The harness roots do not reference Core ----------------

    [Given("the three harness roots {string}, {string} and {string} built into the OpaNet.Acceptance.UnitTest output")]
    public void GivenTheThreeHarnessRoots(string first, string second, string third)
    {
        this.rootPaths = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var root in new[] { first, second, third })
        {
            RootFiles.Should().ContainKey(root);
            var path = Path.Combine(UnitTestOutput, RootFiles[root]);
            File.Exists(path).Should().BeTrue("{0} is built in {1} before the E2E tests run", path, BuildConfiguration);
            using var stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            var reader = pe.GetMetadataReader();
            reader.TypeDefinitions.Select(h => reader.GetString(reader.GetTypeDefinition(h).Name))
                .Should().Contain(root, "{0} defines the root type {1}", RootFiles[root], root);
            this.rootPaths[root] = path;
        }
    }

    [When("TheHarnessRoots_DoNotReferenceConformanceCore reads each root's referenced assemblies")]
    public async Task WhenTheHarnessRootsTestReads()
    {
        this.rootReferences = [];
        foreach (var (root, path) in this.rootPaths)
        {
            using var stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            var reader = pe.GetMetadataReader();
            var references = reader.AssemblyReferences.Select(h => reader.GetString(reader.GetAssemblyReference(h).Name)).ToList();
            references.Should().NotBeEmpty("{0} references assemblies", root);
            this.rootReferences.AddRange(references.Select(r => $"{Path.GetFileNameWithoutExtension(path)} -> {r}"));
        }

        this.closureRun = await this.ClosureRunAsync();
    }

    [Then("it passes")]
    public void ThenItPasses()
    {
        this.ClosureOutcome("TheHarnessRoots_DoNotReferenceConformanceCore").Should().Be("Passed", this.closureRun!.Describe());
    }

    [Then("no reference of the three roots is {string}")]
    public void ThenNoRootReferences(string name)
    {
        this.rootReferences.Should().NotContain(edge => edge.EndsWith(" -> " + name, StringComparison.Ordinal));
    }

    // ---------------- Core ships and loads in the product folder ----------------

    [Given("the {string} folder that AcceptanceProduct.targets copies beside the OpaNet.Acceptance.UnitTest output")]
    public void GivenTheProductFolder(string folder)
    {
        this.productFolder = Path.Combine(UnitTestOutput, folder);
        Directory.Exists(this.productFolder).Should().BeTrue("AcceptanceProduct.targets writes {0}", this.productFolder);
        File.Exists(Path.Combine(this.productFolder, "OpaNet.Acceptance.ProductBridge.dll")).Should().BeTrue();
        File.ReadAllText(RepoPath($"{BindingsDirectory}/OpaNet.Acceptance.ProductBridge/OpaNet.Acceptance.ProductBridge.csproj"))
            .Should().Contain($@"OpaNet.Conformance.Core\OpaNet.Conformance.Core.csproj", "ProductBridge references Core (D-26 (d))");
    }

    [When("^TheProductClosure_LoadsInTheProductContext enumerates its OpaNet\\*\\.dll files and loads each in ProductLoadContext$")]
    public async Task WhenTheProductClosureTestLoads()
    {
        this.productAssemblies = Directory.EnumerateFiles(this.productFolder!, "OpaNet*.dll")
            .Select(path => AssemblyName.GetAssemblyName(path).Name!)
            .Order(StringComparer.Ordinal)
            .ToList();
        this.output.WriteLine("product: " + string.Join(", ", this.productAssemblies));
        this.closureRun = await this.ClosureRunAsync();
    }

    [Then("{string} is among them and loads in the product context")]
    public void ThenCoreIsAmongThemAndLoads(string name)
    {
        this.productAssemblies.Should().Contain(name);
        var shipped = Path.Combine(this.productFolder!, name + ".dll");
        var built = RepoPath($"{BindingsDirectory}/OpaNet.Acceptance.ProductBridge/bin/{BuildConfiguration}/{TargetFramework}/{name}.dll");
        File.Exists(built).Should().BeTrue("ProductBridge's build output carries {0}", name);
        File.ReadAllBytes(shipped).Should().Equal(File.ReadAllBytes(built), "the product folder is copied from ProductBridge's build output");
        this.ClosureOutcome("TheProductClosure_LoadsInTheProductContext").Should().Be("Passed", this.closureRun!.Describe());
    }

    [Then("TheHarness_ReferencesNoProductAssembly still passes")]
    public void ThenTheHarnessReferencesNoProductAssemblyPasses()
    {
        this.ClosureOutcome("TheHarness_ReferencesNoProductAssembly").Should().Be("Passed", this.closureRun!.Describe());
        this.closureRun!.Results.Where(r => r.ClassName == ClosureTests).Should().OnlyContain(r => r.Outcome == "Passed", this.closureRun.Describe());
    }

    // ---------------- The author's replay passes before review ----------------

    [Given("the branch head with {string} and the capture commit C as its ancestor")]
    public async Task GivenTheBranchHeadWithBaselines(string directory)
    {
        this.baselineDirectory = directory;
        var metaBytes = File.ReadAllBytes(RepoPath($"{directory}/{HarnessBaselineTests.MetaFile}"));
        metaBytes.Should().Equal(EmbeddedBaseline(HarnessBaselineTests.MetaFile), "the gate embeds the committed meta file");
        this.meta = JsonDocument.Parse(metaBytes).RootElement.Clone();
        this.meta.GetProperty("move").GetString().Should().Be(HarnessBaselineTests.Move);

        var commits = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var entry in this.meta.GetProperty("entries").EnumerateArray())
        {
            var file = entry.GetProperty("file").GetString()!;
            var commit = entry.GetProperty("capturedAtCommit").GetString()!;
            CommitId.IsMatch(commit).Should().BeTrue("{0}: capturedAtCommit is a full commit id", file);
            var bytes = File.ReadAllBytes(RepoPath($"{directory}/{file}"));
            Sha256(bytes).Should().Be(entry.GetProperty("sha256").GetString(), "{0} hashes to its recorded sha256", file);
            bytes.Should().Equal(EmbeddedBaseline(file), "{0} is embedded unchanged", file);
            commits.Add(commit);
        }

        this.captureCommits = [.. commits];
        this.captureCommits.Should().NotBeEmpty();
        foreach (var commit in this.captureCommits)
        {
            (await Git("cat-file", "-e", commit + "^{commit}")).ExitCode.Should().Be(0, "C {0} exists in the clone", commit);
            (await Git("merge-base", "--is-ancestor", commit, "HEAD")).ExitCode.Should().Be(0, "C {0} is an ancestor of the branch head", commit);
        }
    }

    [When("the stage owner's off-gate run of {string} is read from the PR evidence")]
    public void WhenTheAuthorReplayIsRead(string command)
    {
        this.evidence = File.ReadAllText(RepoPath(EvidenceFile)).Replace("\r\n", "\n", StringComparison.Ordinal);
        this.evidence.Should().Contain("pwsh scripts/" + command, "the evidence names the command the stage owner ran");
        var block = Regex.Match(this.evidence, "(?m)^authorReplay:\\n\\n```json\\n(?<json>.*?)\\n```\\n", RegexOptions.Singleline);
        block.Success.Should().BeTrue("{0} holds an authorReplay JSON block", EvidenceFile);
        this.replay = JsonDocument.Parse(block.Groups["json"].Value).RootElement.Clone();
    }

    [Then("the verdict is {string} with commit equal to capturedAtCommit and testsExecuted greater than 0")]
    public async Task ThenTheVerdictPasses(string verdict)
    {
        this.replay.GetProperty("schema").GetString().Should().Be("opanet-baseline-replay/v1");
        this.replay.GetProperty("verdict").GetString().Should().Be(verdict);
        this.replay.GetProperty("directory").GetString().Should().Be(this.baselineDirectory);
        this.replay.GetProperty("move").GetString().Should().Be(this.meta.GetProperty("move").GetString());
        this.replay.GetProperty("commandAllowlist").GetString().Should().Be("recorded-shape", "only a real replay may be recorded");

        var results = this.replay.GetProperty("results").EnumerateArray().ToList();
        results.Select(r => r.GetProperty("commit").GetString()).Should().BeEquivalentTo(this.captureCommits, "one result per capturedAtCommit");
        foreach (var result in results)
        {
            result.GetProperty("verdict").GetString().Should().Be(verdict);
            result.GetProperty("testsExecuted").GetInt32().Should().BePositive();
            result.GetProperty("testsPassed").GetInt32().Should().Be(result.GetProperty("testsExecuted").GetInt32());
            foreach (var check in new[] { "ancestorOfMain", "toolingPresent", "movedPathsUnchanged", "commandAllowed", "worktreeRemoved" })
            {
                result.GetProperty(check).GetBoolean().Should().BeTrue("{0} is true", check);
            }

            result.GetProperty("commandExitCode").GetInt32().Should().Be(0);
            result.GetProperty("problems").GetArrayLength().Should().Be(0);
        }

        // The moved paths the replay compared stay reproducible on the gate: unchanged between C and the pre-move commit.
        var preMove = this.replay.GetProperty("preMoveCommit").GetString()!;
        CommitId.IsMatch(preMove).Should().BeTrue();
        (await Git("merge-base", "--is-ancestor", preMove, "HEAD")).ExitCode.Should().Be(0, "the pre-move commit is in the branch history");
        var movedPaths = this.meta.GetProperty("movedPaths").EnumerateArray().Select(p => p.GetString()!).ToList();
        foreach (var commit in this.captureCommits)
        {
            (await Git(["diff", "--quiet", commit, preMove, "--", .. movedPaths])).ExitCode.Should().Be(0, "movedPaths are unchanged between C and {0}", preMove);
        }
    }

    [Then("every file of the baseline directory matched")]
    public void ThenEveryFileMatched()
    {
        var entries = this.meta.GetProperty("entries").EnumerateArray().ToList();
        entries.Select(e => e.GetProperty("file").GetString()).Should().BeEquivalentTo(HarnessBaselineCapture.Files);
        foreach (var result in this.replay.GetProperty("results").EnumerateArray())
        {
            var commit = result.GetProperty("commit").GetString();
            var expected = entries.Count(e => e.GetProperty("capturedAtCommit").GetString() == commit);
            result.GetProperty("filesExpected").GetInt32().Should().Be(expected);
            result.GetProperty("filesProduced").GetInt32().Should().Be(expected);
            result.GetProperty("filesMatched").GetInt32().Should().Be(expected);
        }
    }

    [Then("it is recorded as {string} next to the {string} placeholder block")]
    public void ThenItIsRecordedNextToThePlaceholder(string record, string placeholder)
    {
        record.Should().Be("authorReplay");
        placeholder.Should().Be("baseline-replay");
        Regex.Matches(this.evidence, "(?m)^" + Regex.Escape(record) + ":$").Should().ContainSingle();
        var begin = $"<!-- {placeholder}:begin -->";
        Regex.Matches(this.evidence, Regex.Escape(begin)).Should().ContainSingle();
        this.evidence.Should().Contain("reproducedBy: " + PlaceholderBlock, "the review crew's replay fills the placeholder in after the PR is created");
        this.evidence.IndexOf(record + ":", StringComparison.Ordinal).Should().BeLessThan(this.evidence.IndexOf(begin, StringComparison.Ordinal));
    }

    // ---------------- helpers ----------------

    private static byte[] EmbeddedBaseline(string file)
    {
        using var stream = EmbeddedResources.Open(ConformanceTestAssembly, HarnessBaselineTests.ResourcePrefix + file);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    // Checks the embedded file against its baselines.meta.json entry and the committed copy; returns capturedAtCommit.
    private static string CheckAgainstMeta(string file, byte[] bytes)
    {
        bytes.Should().NotBeEmpty("{0} is embedded and non-empty", file);
        using var meta = JsonDocument.Parse(EmbeddedBaseline(HarnessBaselineTests.MetaFile));
        meta.RootElement.GetProperty("move").GetString().Should().Be(HarnessBaselineTests.Move);
        var entry = meta.RootElement.GetProperty("entries").EnumerateArray().Single(e => e.GetProperty("file").GetString() == file);
        var commit = entry.GetProperty("capturedAtCommit").GetString()!;
        CommitId.IsMatch(commit).Should().BeTrue("capturedAtCommit is a full commit id, never a ref");
        entry.GetProperty("captureTest").GetString().Should().Be("OpaNet.Conformance.HarnessBaselineCapture.CaptureConformanceBaselines");
        Sha256(bytes).Should().Be(entry.GetProperty("sha256").GetString(), "{0} hashes to its recorded sha256", file);
        File.ReadAllBytes(RepoPath($"testdata/harness-baselines/conformance/{file}")).Should().Equal(bytes, "the embedded {0} is the committed file", file);
        return commit;
    }

    private static List<string> Marked(Assembly assembly) =>
        assembly.GetTypes()
            .Where(t => t.GetCustomAttributes(inherit: false).Any(a => a.GetType().Name == nameof(BaselineInfrastructureAttribute)))
            .Select(t => t.FullName!)
            .Order(StringComparer.Ordinal)
            .ToList();

    private static List<string> Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();

    private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static string RepoPath(string relative) => Path.Combine([RepoRoot, .. relative.Split('/')]);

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
        var (exitCode, console) = await RunProcessAsync(info, GitTimeout);
        return (exitCode, console);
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

    // Exit and both output pipes share one budget: a grandchild (MSBuild node or server, compiler server) that outlives
    // the process and holds its pipes fails the scenario within the limit instead of stalling the whole test run.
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
            // stdin is closed at once, so no child can wait on the gate's own console or pipe.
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

    // Runs a HarnessBaselineTests method in-process with an in-memory TestContext; records its failure, returns its log.
    private string RunBaselineTest(string name, Action<HarnessBaselineTests> test)
    {
        var context = new LogTestContext();
        try
        {
            test(new HarnessBaselineTests { TestContext = context });
            this.testOutcomes[name] = null;
        }
        catch (Exception ex)
        {
            this.testOutcomes[name] = ex;
        }

        this.output.WriteLine($"HarnessBaselineTests.{name}: {(this.testOutcomes[name] is null ? "passed" : "failed: " + this.testOutcomes[name]!.Message)}");
        return context.Log;
    }

    private Task<TrxRun> ClosureRunAsync() =>
        this.RunAsync($"{BindingsDirectory}/{UnitTestProject}/{UnitTestProject}.csproj", $"FullyQualifiedName~{ClosureTests}");

    private string ClosureOutcome(string method)
    {
        var results = this.closureRun!.Results.Where(r => r.ClassName == ClosureTests && r.TestName == method).ToList();
        results.Should().ContainSingle("{0} ran once.\n{1}", method, this.closureRun.Describe());
        return results[0].Outcome;
    }

    private async Task<TrxRun> RunAsync(string project, string? filter)
    {
        var run = await Runs.GetOrAdd($"{project}|{filter}", _ => new Lazy<Task<TrxRun>>(() => ExecuteAsync(project, filter))).Value;
        this.output.WriteLine($"{run.Command} -> exit {run.ExitCode}, counters {run.CounterSummary}");
        return run;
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

        // No MSBuild node, MSBuild server or compiler server may outlive the nested run and hold its output pipes.
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        var command = $"dotnet {string.Join(' ', info.ArgumentList.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))}";

        var (exitCode, console) = await RunProcessAsync(info, RunTimeout);
        var trx = Path.Combine(resultsDirectory, "run.trx");
        File.Exists(trx).Should().BeTrue("the TRX logger writes {0}.\n{1}", trx, Tail(console));
        return TrxRun.Parse(command, exitCode, console, XDocument.Load(trx));
    }

    private static string Tail(string text) => text.Length <= 4000 ? text : "..." + text[^4000..];

    private sealed record TrxResult(string ClassName, string TestName, string Outcome, string Message);

    private sealed record TrxRun(string Command, int ExitCode, string Console, IReadOnlyDictionary<string, int> Counters, IReadOnlyList<TrxResult> Results)
    {
        public string CounterSummary => string.Join(' ', this.Counters.Where(c => c.Value != 0).Select(c => $"{c.Key}={c.Value}"));

        public static TrxRun Parse(string command, int exitCode, string console, XDocument trx)
        {
            XNamespace ns = TrxNamespace;
            var counters = trx.Descendants(ns + "Counters").Single().Attributes()
                .ToDictionary(a => a.Name.LocalName, a => int.Parse(a.Value, CultureInfo.InvariantCulture), StringComparer.Ordinal);
            var classes = trx.Descendants(ns + "UnitTest").ToDictionary(
                unitTest => (string)unitTest.Attribute("id")!,
                unitTest => (string?)unitTest.Element(ns + "TestMethod")?.Attribute("className") ?? string.Empty,
                StringComparer.OrdinalIgnoreCase);
            var results = trx.Descendants(ns + "UnitTestResult")
                .Select(result => new TrxResult(
                    classes.GetValueOrDefault((string)result.Attribute("testId")!, string.Empty),
                    (string)result.Attribute("testName")!,
                    (string)result.Attribute("outcome")!,
                    (string?)result.Element(ns + "Output")?.Element(ns + "ErrorInfo")?.Element(ns + "Message") ?? string.Empty))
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
