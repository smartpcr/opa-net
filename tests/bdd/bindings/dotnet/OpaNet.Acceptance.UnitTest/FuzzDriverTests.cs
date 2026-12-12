// -----------------------------------------------------------------------
// <copyright file="FuzzDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Text.Json;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 6.3: <see cref="FuzzDriver"/> through <c>fuzz.run</c> on the product's <c>OpaNet.Fuzz</c> targets - parameters,
/// error results, the catalog's capture shape, the committed seeds (<c>service:repo-tree</c>), regression replay,
/// saved findings and <c>hostApi</c> against the in-memory designer host (<c>service:designer-host</c>).
/// </summary>
[TestClass]
public sealed class FuzzDriverTests
{
    private static readonly Dictionary<string, Func<ActionRequest, object?>> Handlers = new(StringComparer.Ordinal)
    {
        ["case.begin"] = OpaNetActions.CaseBegin,
        ["case.end"] = OpaNetActions.CaseEnd,
        ["fixture.workspace"] = OpaNetActions.FixtureWorkspace,
        ["fixture.copy"] = OpaNetActions.FixtureCopy,
        ["fs.list"] = OpaNetActions.FileSystemList,
        ["host.start"] = OpaNetActions.HostStart,
        ["fuzz.run"] = OpaNetActions.FuzzRun,
    };

    private TempDirFixture root = null!;
    private AcceptanceRun run = null!;

    [TestInitialize]
    public void Initialize()
    {
        this.root = new TempDirFixture();
        this.UseRepoRoot(RepoPath.Root);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (!this.run.Cases.IsEmpty)
        {
            this.Step("case.end");
        }

        this.root.Dispose();
    }

    [TestMethod]
    public void UnregisteredTarget_FailsNamingIt_WithNoCapture()
    {
        this.Step("case.begin");
        this.Failing("target: nosuch\nbudget: 10").Message.Should().Contain("'nosuch'");
        // Since #201 the driver runs 'differential' itself (scripts/fuzz-differential.ps1), never through the product's
        // IFuzzTarget registry; with no tool.install in the case its prerequisite check fails on every host.
        var failure = this.Failing("target: differential\nbudget: 10");
        failure.Message.Should().Contain("target 'differential' needs pwsh, opa 1.23.0 and the installed opanet tool")
            .And.Contain("the case has 0 tool installs")
            .And.NotContain("no IFuzzTarget is registered");
    }

    [TestMethod]
    public void Registry_MatchesTheCatalogTargetEnum_ApartFromDifferential()
    {
        var catalog = (OrderedMap)SuiteDocument.Load(EmbeddedResources.ReadText(typeof(FuzzDriverTests).Assembly, "schema/actions.catalog.yaml")).Value!;
        var fuzzRun = catalog.List("actions")!.OfType<OrderedMap>().Single(a => a.Text("name") == "fuzz.run");
        var targets = fuzzRun.List("params")!.OfType<OrderedMap>().Single(p => p.Text("name") == "target").List("enum")!.Cast<string>().ToArray();

        targets.Should().Contain("differential", "Stage 6.5 registers it");
        ProductLoadContext.Host.FuzzTargetNames.Should().Equal(targets.Where(t => t != "differential"));
    }

    [TestMethod]
    public void Replay_RunsThroughEveryRegisteredTarget()
    {
        var repo = Path.Combine(this.root.Path, "repo");
        foreach (var target in ProductLoadContext.Host.FuzzTargetNames)
        {
            var regressions = Directory.CreateDirectory(Path.Combine(repo, "testdata", "fuzz", target, "regressions")).FullName;
            File.WriteAllText(Path.Combine(regressions, "a.input"), "{}");
        }

        this.UseRepoRoot(repo);
        this.Step("case.begin");

        foreach (var target in ProductLoadContext.Host.FuzzTargetNames)
        {
            var replay = this.Step("fuzz.run", $"target: {target}\nreplay: true");
            replay.Value("iterations").Should().Be(1L, target);
            replay.Value("crashes").Should().Be(0L, target);
            replay.Value("timeouts").Should().Be(0L, target);
        }
    }

    [TestMethod]
    public void CommittedRegressions_ReplayCleanThroughEveryRegisteredTarget()
    {
        this.Step("case.begin");

        foreach (var target in ProductLoadContext.Host.FuzzTargetNames)
        {
            var replay = this.Step("fuzz.run", $"target: {target}\nreplay: true");
            replay.Value("iterations").Should().BeOfType<long>().Which.Should().BePositive($"{target}/regressions/ holds inputs");
            replay.Value("crashes").Should().Be(0L, target);
            replay.Value("timeouts").Should().Be(0L, target);
            ((List<object?>)replay.Value("findings")!).Should().BeEmpty(target);
        }
    }

    [TestMethod]
    public void Parameters_BudgetIsRequiredForASeededRunAndNeverNegative()
    {
        this.Step("case.begin");
        this.Failing("target: parser").Message.Should().Contain("give 'budget' or 'replay: true'");
        this.Failing("target: parser\nbudget: -1").Message.Should().Contain("'budget' is -1");
        this.Failing("target: parser\nbudget: 1\nseed: abc").Message.Should().Contain("'seed'");
        this.Step("fuzz.run", "target: parser\nbudget: 0").Value("iterations").Should().Be(0L);
    }

    [TestMethod]
    public void CommittedParserSeeds_Seed1Budget1000_RunWithoutCrashes()
    {
        this.Step("case.begin");
        var fuzz = this.Step("fuzz.run", "target: parser\nseed: 1\nbudget: 1000");

        fuzz.Value("iterations").Should().Be(1000L);
        fuzz.Value("crashes").Should().Be(0L);
        fuzz.Value("timeouts").Should().Be(0L);
        ((List<object?>)fuzz.Value("findings")!).Should().BeEmpty();
    }

    [TestMethod]
    public void Seed_DefaultsTo42_AndSelectsTheInputs()
    {
        this.Step("case.begin");
        string Sha(string yaml) => (string)this.Step("fuzz.run", $"target: compiler\nbudget: 50{yaml}").Value("inputSha256")!;

        Sha(string.Empty).Should().Be(Sha("\nseed: 42")).And.NotBe(Sha("\nseed: 11"));
        Sha("\nseed: 11").Should().Be(Sha("\nseed: 11"));
    }

    [TestMethod]
    public void Replay_RunsTheRegressionInputsInNameOrder_SkippingMetadata()
    {
        var repo = Path.Combine(this.root.Path, "repo");
        var regressions = Directory.CreateDirectory(Path.Combine(repo, "testdata", "fuzz", "json", "regressions")).FullName;
        File.WriteAllText(Path.Combine(regressions, "b.input"), "{\"a\":[1,2]}");
        File.WriteAllText(Path.Combine(regressions, "a.input"), "{\"a\":");
        File.WriteAllText(Path.Combine(regressions, "a.input.meta.json"), "{\"seed\":42}");
        this.UseRepoRoot(repo);
        this.Step("case.begin");

        var replay = this.Step("fuzz.run", "target: json\nreplay: true");

        replay.Value("iterations").Should().Be(2L, "the .meta.json file is not an input");
        replay.Value("crashes").Should().Be(0L);
        this.Step("fuzz.run", "target: parser\nreplay: true").Value("iterations").Should().Be(0L, "parser has no regressions folder here");
    }

    [TestMethod]
    public void Findings_AreCapturedAndSavedUnderTheWorkspace_WithTheirBytes()
    {
        this.Step("case.begin");
        var workspace = (string)this.Step("fixture.workspace").Value("path")!;
        var product = new Mock<IProductHost>(MockBehavior.Strict);
        FuzzRunSpec? seen = null;
        var input = "a\uD800";
        var bytes = new byte[] { 0x61, 0xED, 0xA0, 0x80 };
        product.Setup(p => p.RunFuzz(It.IsAny<FuzzRunSpec>()))
            .Callback<FuzzRunSpec>(s => seen = s)
            .Returns(new FuzzRunOutcome(null, 10, 1, 0, [new FuzzRunFinding(3, "crash", "System.InvalidOperationException", "boom", input, bytes)], "sha"));
        var request = FakeActionRequest.For("fuzz.run", "target: parser\nbudget: 10", this.run);

        var fuzz = new FuzzDriver(this.run.For(request), ServiceSeams.Default(), RepoPath.Root, product.Object).Run(StepReader.For(request));

        seen!.Seed.Should().Be(42);
        seen.SeedsPath.Should().Be(RepoPath.Resolve("testdata/fuzz/parser/seeds.txt"));
        seen.Replay.Should().BeNull();
        seen.Host.Should().BeNull();
        CatalogShape.Check("fuzz.run", fuzz).Should().BeEmpty();
        var finding = (OrderedMap)((List<object?>)fuzz.Value("findings")!).Single()!;
        finding.Value("iteration").Should().Be(3L);
        finding.Value("kind").Should().Be("crash");
        finding.Value("exceptionType").Should().Be("System.InvalidOperationException");
        finding.Value("input").Should().Be(input);
        var saved = Path.Combine(workspace, "TestResults", "fuzz", "parser", "seed42-iter3.input");
        finding.Value("saved").Should().Be(saved);
        File.ReadAllBytes(saved).Should().Equal(bytes);
        this.Step("fs.list", "path: TestResults/fuzz/parser").Value("count").Should().Be(fuzz.Value("crashes"));
    }

    [TestMethod]
    public void CommittedParserSeeds_CopyIntoTheWorkspace_AsJsonStringLiterals()
    {
        this.Step("case.begin");
        this.Step("fixture.workspace");

        var seeds = this.Step("fixture.copy", "from: testdata/fuzz/parser/seeds.txt");

        var path = seeds.Value("path").Should().BeOfType<string>().Subject;
        var lines = File.ReadAllLines(path);
        lines.Should().NotBeEmpty();
        foreach (var line in lines)
        {
            using var literal = JsonDocument.Parse(line);
            literal.RootElement.ValueKind.Should().Be(JsonValueKind.String, line);
        }
    }

    [TestMethod]
    public void HostApi_FuzzesTheInMemoryHostTheCaseStarted()
    {
        this.Step("case.begin");
        this.Failing("target: hostApi\nbudget: 5").Message.Should().Contain("host.start mode: testServer");
        this.Step("host.start", "mode: testServer").Value("started").Should().Be(true);

        var fuzz = this.Step("fuzz.run", "target: hostApi\nbudget: 50\nseed: 42");

        fuzz.Value("iterations").Should().Be(50L);
        var findings = (List<object?>)fuzz.Value("findings")!;
        findings.Should().BeEmpty(JsonSerializer.Serialize(findings.Cast<OrderedMap>().Select(f => f.Keys.ToDictionary(k => k, k => f.Value(k)?.ToString()))));
    }

    [TestMethod]
    public void Differential_WithAnEmptySearchPath_FailsNamingOpa_AndStartsNoProcess()
    {
        this.Step("case.begin");
        var workspace = (string)this.Step("fixture.workspace").Value("path")!;
        using var empty = new TempDirFixture();
        var runner = new Mock<IToolProcessRunner>(MockBehavior.Strict);
        var product = new Mock<IProductHost>(MockBehavior.Strict);
        var request = FakeActionRequest.For("fuzz.run", "target: differential\nseed: 42\nbudget: 5000", this.run);
        var driver = new FuzzDriver(this.run.For(request), ServiceSeams.Default(), RepoPath.Root, product.Object, runner.Object, [empty.Path]);

        var failure = driver.Invoking(d => d.Run(StepReader.For(request))).Should().Throw<ActionException>().Which;

        failure.Reason.Should().Be("action");
        failure.Message.Should().Contain($"opa 1.23.0 (not on the search path {empty.Path})")
            .And.Contain("pwsh (not on the search path")
            .And.Contain("the opanet tool (the case has 0 tool installs");
        runner.VerifyNoOtherCalls();
        product.VerifyNoOtherCalls();
        Directory.Exists(Path.Combine(workspace, FuzzDriver.ProgramsFolder)).Should().BeFalse();
    }

    [TestMethod]
    public void Differential_WritesTheSeededPrograms_RunsTheScript_AndCapturesItsSummary()
    {
        this.Step("case.begin");
        var workspace = (string)this.Step("fixture.workspace").Value("path")!;
        var (bin, opanet, request) = this.DifferentialCase("target: differential\nseed: 7\nbudget: 3");
        var product = new Mock<IProductHost>(MockBehavior.Strict);
        product.Setup(p => p.GenerateFuzzPrograms(7, 3))
            .Returns([new FuzzProgram("package fuzz\n\nr0 := 1\n", "{\"a\": 1}"), new FuzzProgram("package fuzz\n\nr0 := 2\n", "{}"), new FuzzProgram("package fuzz\n", "[]")]);
        ToolProcessSpec? seen = null;
        var summary = "{\"iterations\":3,\"crashes\":0,\"findings\":[{\"program\":\"00001.rego\",\"reason\":\"stdout\",\"opaExitCode\":0,\"opanetExitCode\":0,\"fixture\":\"f\"}],\"missingBuiltins\":1}";
        var runner = new Mock<IToolProcessRunner>(MockBehavior.Strict);
        runner.Setup(r => r.Run(It.IsAny<ToolProcessSpec>(), It.IsAny<CancellationToken>()))
            .Callback<ToolProcessSpec, CancellationToken>((s, _) => seen = s)
            .Returns(new ToolProcessResult(1, "progress\n" + summary + "\n", string.Empty));

        var fuzz = new FuzzDriver(this.run.For(request), ServiceSeams.Default(), RepoPath.Root, product.Object, runner.Object, [bin])
            .Run(StepReader.For(request));

        var programs = Path.Combine(workspace, FuzzDriver.ProgramsFolder);
        seen!.FileName.Should().Be(Path.Combine(bin, Exe("pwsh")));
        seen.Arguments.Should().Equal(
            "-NoProfile", "-NonInteractive", "-File", RepoPath.Resolve("scripts/fuzz-differential.ps1"),
            "-ProgramsDir", programs, "-Opanet", opanet, "-Opa", Path.Combine(bin, Exe("opa")),
            "-OutDir", Path.Combine(workspace, "TestResults", "fuzz", "differential"));
        seen.WorkingDirectory.Should().Be(workspace);
        seen.Environment.Single(e => e.Key.Equals("PATH", StringComparison.OrdinalIgnoreCase)).Value.Should().Be(bin);
        Directory.GetFiles(programs).Select(Path.GetFileName).Should().BeEquivalentTo(
            "00000.rego", "00000.input.json", "00001.rego", "00001.input.json", "00002.rego", "00002.input.json");
        File.ReadAllText(Path.Combine(programs, "00001.rego")).Should().Be("package fuzz\n\nr0 := 2\n");
        File.ReadAllText(Path.Combine(programs, "00000.input.json")).Should().Be("{\"a\": 1}");
        CatalogShape.Check("fuzz.run", fuzz).Should().BeEmpty();
        fuzz.Value("iterations").Should().Be(3L);
        fuzz.Value("crashes").Should().Be(0L);
        fuzz.Value("timeouts").Should().Be(0L);
        fuzz.Value("missingBuiltins").Should().Be(1L);
        fuzz.Value("exitCode").Should().Be(1L);
        var finding = (OrderedMap)((List<object?>)fuzz.Value("findings")!).Single()!;
        finding.Value("program").Should().Be("00001.rego");
        finding.Value("reason").Should().Be("stdout");
    }

    [TestMethod]
    public void Differential_ScriptRefusal_FailsWithItsStderr()
    {
        this.Step("case.begin");
        this.Step("fixture.workspace");
        var (bin, _, request) = this.DifferentialCase("target: differential\nbudget: 1");
        var product = new Mock<IProductHost>(MockBehavior.Strict);
        product.Setup(p => p.GenerateFuzzPrograms(42, 1)).Returns([new FuzzProgram("package fuzz\n", "{}")]);
        var runner = new Mock<IToolProcessRunner>(MockBehavior.Strict);
        runner.Setup(r => r.Run(It.IsAny<ToolProcessSpec>(), It.IsAny<CancellationToken>()))
            .Returns(new ToolProcessResult(2, string.Empty, "fuzz-differential: requires opa 1.23.0, but 'opa' reports version 1.22.0. No program was run.\n"));
        var driver = new FuzzDriver(this.run.For(request), ServiceSeams.Default(), RepoPath.Root, product.Object, runner.Object, [bin]);

        var failure = driver.Invoking(d => d.Run(StepReader.For(request))).Should().Throw<ActionException>().Which;

        failure.Message.Should().Contain("scripts/fuzz-differential.ps1 exited 2").And.Contain("requires opa 1.23.0");
    }

    [TestMethod]
    public void GenerateFuzzPrograms_OnTheRealProductHost_IsDeterministicPerSeed()
    {
        var host = ProductLoadContext.Host;

        var first = host.GenerateFuzzPrograms(42, 20);
        var second = host.GenerateFuzzPrograms(42, 20);

        first.Should().HaveCount(20);
        first.Should().Equal(second, "FUZ-019 reproduces a finding from its seed");
        first.Should().OnlyContain(p => p.Module.StartsWith("package fuzz", StringComparison.Ordinal));
        host.GenerateFuzzPrograms(43, 20)[0].Should().NotBe(first[0]);
        host.GenerateFuzzPrograms(42, 0).Should().BeEmpty();
        host.Invoking(h => h.GenerateFuzzPrograms(42, -1)).Should().Throw<ArgumentOutOfRangeException>();
    }

    [TestMethod]
    public void Differential_HasNoReplay()
    {
        this.Step("case.begin");
        this.Failing("target: differential\nreplay: true").Message.Should().Contain("target 'differential' has no regression replay");
    }

    private static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    // A search-path folder holding stand-in pwsh and opa files and an installed tool folder holding the opanet shim,
    // registered as the case's tool.install; the runner mock never starts them.
    private (string Bin, string Opanet, ActionRequest Request) DifferentialCase(string yaml)
    {
        var bin = Directory.CreateDirectory(Path.Combine(this.root.Path, "bin")).FullName;
        File.WriteAllText(Path.Combine(bin, Exe("pwsh")), string.Empty);
        File.WriteAllText(Path.Combine(bin, Exe("opa")), string.Empty);
        var tools = Directory.CreateDirectory(Path.Combine(this.root.Path, "tools")).FullName;
        var opanet = Path.Combine(tools, Exe("opanet"));
        File.WriteAllText(opanet, string.Empty);
        var request = FakeActionRequest.For("fuzz.run", yaml, this.run);
        var install = new ToolInstall(tools, new ToolProcessSpec("dotnet", [], tools, new Dictionary<string, string>()), new Mock<IToolProcessRunner>(MockBehavior.Strict).Object);
        this.run.For(request).Items[ToolDriver.ItemPrefix + tools] = install;
        return (bin, opanet, request);
    }

    private void UseRepoRoot(string repoRoot) =>
        this.run = new AcceptanceRun(repoRoot, Path.Combine(this.root.Path, "packages"), this.root.Path, designerHostDir: Path.Combine(this.root.Path, "no-published-host"));

    private OrderedMap Step(string action, string yaml = "")
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var capture = (OrderedMap)Handlers[action](FakeActionRequest.For(action, yaml, this.run, cancellation: timeout.Token))!;
        CatalogShape.Check(action, capture).Where(p => !p.Contains("missing key", StringComparison.Ordinal)).Should().BeEmpty();
        return capture;
    }

    private ActionException Failing(string yaml)
    {
        var act = () => Handlers["fuzz.run"](FakeActionRequest.For("fuzz.run", yaml, this.run));
        var failure = act.Should().Throw<ActionException>().Which;
        failure.Reason.Should().Be("action");
        return failure;
    }
}
