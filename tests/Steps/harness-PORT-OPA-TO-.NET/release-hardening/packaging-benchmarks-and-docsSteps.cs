// -----------------------------------------------------------------------
// <copyright file="packaging-benchmarks-and-docsSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.release_hardening;

using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BenchmarkDotNet.Attributes;
using FluentAssertions;
using Forge.Tests.Stories.harness_PORT_OPA_TO_NET.web_designer;
using OpaNet.Benchmarks;
using OpaNet.Conformance;
using OpaNet.Rego;
using OpaNet.Rego.Runtime;
using OpaNet.TestFixtures;
using Reqnroll;
using Reqnroll.UnitTestProvider;

/// <summary>
/// Step definitions for <c>packaging-benchmarks-and-docs.feature</c> (Stage 9.2). Benchmarks, workflow guard and
/// exclusions are proven in-process; the packaging scenarios run the real <c>dotnet pack</c>,
/// <c>scripts/verify-packages.ps1</c>, <c>dotnet tool install</c> and the installed <c>opanet</c> against a
/// <see cref="TempDirFixture"/> directory (service:local-fs). The pack runs once per test run and is shared.
/// </summary>
[Binding]
public sealed class PackagingBenchmarksAndDocsSteps
{
    private const string FsRootVariable = "OPANET_E2E_FS_ROOT";
    private const string E2eLaneVariable = "OPANET_E2E_BROWSER_LANE";
    private const string HostUrlVariable = "OPANET_DESIGNER_HOST_URL";
    private const string PushCommand = "dotnet nuget push";
    private const string PublishGate = "vars.OPANET_PUBLISH_ENABLED == 'true'";
    private const string ToolPackageId = "OpaNet.Cli";
    private const string TargetFramework = "net10.0";

    private static readonly TimeSpan PackTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ScriptTimeout = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan InstallTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ToolRunTimeout = TimeSpan.FromMinutes(2);

    private static readonly Regex PackedProject = new(@"src/(?<id>[A-Za-z.]+)/\k<id>\.csproj", RegexOptions.CultureInvariant);
    private static readonly Regex ExpectedIds = new(@"-ExpectedPackageId\s+(?<ids>[A-Za-z.,]+)", RegexOptions.CultureInvariant);
    private static readonly Regex JobHeader = new(@"^  (?<job>[A-Za-z0-9_-]+):\s*$", RegexOptions.CultureInvariant);

    private static readonly SemaphoreSlim PackGate = new(1, 1);
    private static TempDirFixture? packFixture;
    private static PackedSet? packed;

    private static readonly string[] PackagingScenarioTags = ["E2E-P9-09", "E2E-P9-10"];

    private readonly IReqnrollOutputHelper output;
    private readonly IUnitTestRuntimeProvider runtime;
    private readonly ScenarioContext scenarioContext;
    private readonly List<TempDirFixture> scenarioFixtures = [];

    // benchmarks
    private PolicyBenchmarks? benchmarks;
    private Dictionary<string, object?>? benchmarkResults;

    // packaging
    private IReadOnlyList<string>? packableProjects;
    private List<WorkflowBlock>? buildSteps;
    private PackedSet? packSet;
    private RunResult? verifyResult;
    private TempDirFixture? toolFixture;
    private string? toolNuGetConfig;
    private RunResult? installResult;
    private RunResult? opanetResult;

    // workflow guard
    private Dictionary<string, List<WorkflowBlock>>? workflows;

    // exclusions
    private IReadOnlyList<Exclusion>? exclusions;
    private IReadOnlySet<string>? caseIds;
    private IReadOnlyList<string>? auditProblems;

    public PackagingBenchmarksAndDocsSteps(IReqnrollOutputHelper output, IUnitTestRuntimeProvider runtime, ScenarioContext scenarioContext)
    {
        this.output = output;
        this.runtime = runtime;
        this.scenarioContext = scenarioContext;
    }

    private static string RepoRoot => DesignerVitest.RepoRoot;

    private static string BuildConfiguration =>
        typeof(PackagingBenchmarksAndDocsSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    // @ci-only packaging scenarios (E2E-P9-09/10) are non-gating (D10). On CI they run only in the e2e-release-hardening
    // lane (OPANET_E2E_BROWSER_LANE=true) or the compose path (OPANET_DESIGNER_HOST_URL set), never on build.yml's
    // `dotnet test` legs; off CI (a developer machine, the Forge gate) they always run. The tag-scoped hook also fires
    // for the 9.1 browser scenarios, which apply their own lane check, so only the packaging scenarios are handled here.
    [BeforeScenario("ci-only")]
    public void SkipPackagingOutsideE2eLane()
    {
        if (!this.scenarioContext.ScenarioInfo.Tags.Intersect(PackagingScenarioTags, StringComparer.Ordinal).Any() ||
            !SkipOutsideE2eLane(out var reason))
        {
            return;
        }

        this.runtime.TestIgnore(reason);
    }

    [AfterScenario]
    public void DisposeScenarioFixtures()
    {
        foreach (var fixture in this.scenarioFixtures)
        {
            fixture.Dispose();
        }
    }

    [AfterTestRun]
    public static void DisposePackFixture()
    {
        packFixture?.Dispose();
        packFixture = null;
        packed = null;
    }

    // ---------------- E2E-P9-12: benchmark bodies ----------------
    [Given(@"^the PolicyBenchmarks class with its GlobalSetup run once$")]
    public void GivenPolicyBenchmarks()
    {
        typeof(PolicyBenchmarks).GetMethod(nameof(PolicyBenchmarks.Setup))!.GetCustomAttribute<GlobalSetupAttribute>()
            .Should().NotBeNull("Setup is the BenchmarkDotNet [GlobalSetup] the harness would run first");
        this.benchmarks = new PolicyBenchmarks();
        this.benchmarks.Setup();
    }

    [When(@"^each \[Benchmark\] method is invoked once without the BenchmarkDotNet harness$")]
    public async Task WhenEachBenchmarkIsInvoked()
    {
        this.benchmarkResults = [];
        var methods = typeof(PolicyBenchmarks)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.GetCustomAttribute<BenchmarkAttribute>() is not null);
        foreach (var method in methods)
        {
            method.GetParameters().Should().BeEmpty("[Benchmark] {0} is invoked without arguments", method.Name);
            var value = method.Invoke(this.benchmarks, null);
            if (value is Task task)
            {
                await task;
                value = task.GetType().GetProperty("Result")?.GetValue(task);
            }

            this.benchmarkResults[method.Name] = value;
            this.output.WriteLine($"[Benchmark] {method.Name} -> {value?.GetType().Name ?? "null"}");
        }
    }

    [Then(@"^the invoked \[Benchmark\] methods are exactly:$")]
    public void ThenInvokedBenchmarksAre(Table table)
    {
        this.BenchmarkResults.Keys.Should().BeEquivalentTo(
            table.Rows.Select(r => r["method"]),
            "every [Benchmark] needs an asserted expected decision in this scenario, and no listed one may disappear");
    }

    [Then(@"^benchmark ""([^""]+)"" returns a V2 engine whose ""([^""]+)"" is true for the admin input$")]
    public async Task ThenBenchmarkReturnsEngine(string name, string query)
    {
        var engine = this.BenchmarkResults[name].Should().BeOfType<RegoEngine>().Subject;
        engine.DefaultRegoVersion.Should().Be(RegoVersion.V2);
        var result = await engine.Prepare(query).EvaluateAsync(RegoJson.Parse(PolicySet.AdminInput));
        result.Allowed.Should().BeTrue();
    }

    [Then(@"^benchmark ""([^""]+)"" returns allow == true$")]
    public void ThenBenchmarkAllows(string name)
    {
        var result = this.ResultSetOf(name);
        result.IsUndefined.Should().BeFalse();
        result.Allowed.Should().BeTrue();
    }

    [Then(@"^benchmark ""([^""]+)"" returns an undefined decision with allow == false$")]
    public void ThenBenchmarkUndefined(string name)
    {
        var result = this.ResultSetOf(name);
        result.IsUndefined.Should().BeTrue();
        result.Allowed.Should().BeFalse();
    }

    [Then(@"^benchmark ""([^""]+)"" returns the single value (.+)$")]
    public void ThenBenchmarkValue(string name, string json)
    {
        var result = this.ResultSetOf(name);
        result.Results.Should().ContainSingle().Which.Expressions.Should().ContainSingle();
        RegoJson.ToJsonString(result.Results[0].Expressions[0].Value)
            .Should().Be(RegoJson.ToJsonString(RegoJson.Parse(json)));
    }

    // ---------------- E2E-P9-09: every packable project packs ----------------
    [Given(@"^the packable projects under src are the projects marked IsPackable true$")]
    public void GivenPackableProjects()
    {
        this.packableProjects = Directory.EnumerateFiles(Path.Combine(RepoRoot, "src"), "*.csproj", SearchOption.AllDirectories)
            .Where(p => XDocument.Load(p).Descendants("IsPackable").LastOrDefault()?.Value.Trim()
                .Equals("true", StringComparison.OrdinalIgnoreCase) == true)
            .Select(p => Path.GetFileNameWithoutExtension(p))
            .ToList();
        this.packableProjects.Should().Contain(ToolPackageId).And.HaveCountGreaterThan(1);
        this.output.WriteLine($"packable: {string.Join(", ", this.packableProjects)}");
    }

    [Given(@"^the pack step of the committed build\.yml$")]
    public void GivenBuildPackStep()
    {
        this.buildSteps = GateJobSteps();
        PackStepProjects(this.buildSteps).Should().NotBeEmpty();
    }

    [When(@"^dotnet pack runs for each project of the build\.yml pack step into a fresh packages directory$")]
    [Given(@"^the packages directory packed from the build\.yml pack step$")]
    public async Task WhenPacked()
    {
        this.packSet = await EnsurePackedAsync(this.output);
    }

    [Then(@"^the build\.yml pack step packs exactly the packable projects under src$")]
    public void ThenPackStepMatchesPackable()
    {
        PackStepProjects(this.buildSteps!).Should().BeEquivalentTo(this.packableProjects);
    }

    [Then(@"^the packages directory holds exactly one \.nupkg per packable project and nothing else$")]
    public void ThenOnePackagePerProject()
    {
        var ids = this.PackSet.Packages.Select(p => p.Id).ToList();
        ids.Should().OnlyHaveUniqueItems().And.BeEquivalentTo(this.packableProjects);
        Directory.EnumerateFileSystemEntries(this.PackSet.Directory).Select(Path.GetFullPath)
            .Should().BeEquivalentTo(this.PackSet.Packages.Select(p => Path.GetFullPath(p.File)), "pack must write only the .nupkg files (no .snupkg, .symbols.nupkg or other entries)");
    }

    [Then(@"^the build\.yml verify step expects exactly the packed package ids$")]
    public void ThenVerifyStepIdsMatch()
    {
        VerifyStepIds(this.buildSteps!).Should().BeEquivalentTo(this.PackSet.Packages.Select(p => p.Id));
    }

    [Then(@"^the release\.yml pack step packs the same projects as the build\.yml pack step$")]
    public void ThenReleaseMatchesBuild()
    {
        var release = PackingJobs(ReadEmbedded("workflows/release.yml")).Should().ContainSingle("release.yml packs in one job").Which.Steps;
        PackStepProjects(release).Should().BeEquivalentTo(PackStepProjects(this.buildSteps!));
        VerifyStepIds(release).Should().BeEquivalentTo(VerifyStepIds(this.buildSteps!));
    }

    // ---------------- E2E-P9-09: packages carry binaries ----------------
    [When(@"^scripts/verify-packages\.ps1 runs over it with the build\.yml expected package ids$")]
    public async Task WhenVerifyRuns()
    {
        var ids = VerifyStepIds(GateJobSteps());
        this.verifyResult = await RunVerifyAsync(this.PackSet.Directory, ["-ExpectedPackageId", string.Join(',', ids)]);
    }

    [When(@"^scripts/verify-packages\.ps1 runs over a library package ""([^""]+)"" that has no assembly$")]
    public async Task WhenVerifyRunsOverEmptyLibrary(string id)
    {
        var dir = this.NewScenarioFixture().Path;
        WritePackage(Path.Combine(dir, $"{id}.1.0.0.nupkg"), id, new Dictionary<string, string>
        {
            ["readme.txt"] = "no assembly",
            [$"lib/{TargetFramework}/_._"] = string.Empty,
        });
        this.verifyResult = await RunVerifyAsync(dir, []);
    }

    [When(@"^scripts/verify-packages\.ps1 runs over a tool package whose Command attributes are reordered$")]
    public async Task WhenVerifyRunsOverReorderedTool()
    {
        const string id = "Forge.ReorderedTool";
        const string command = "forge-tool";
        var dir = this.NewScenarioFixture().Path;
        WritePackage(Path.Combine(dir, $"{id}.1.0.0.nupkg"), id, new Dictionary<string, string>
        {
            [$"tools/{TargetFramework}/any/{id}.dll"] = "MZ",
            [$"tools/{TargetFramework}/any/DotnetToolSettings.xml"] =
                $"""<?xml version="1.0" encoding="utf-8"?><DotNetCliTool Version="1"><Commands><Command Runner="dotnet" EntryPoint="{id}.dll" Name="{command}" /></Commands></DotNetCliTool>""",
        });
        this.verifyResult = await RunVerifyAsync(dir, ["-ToolPackageId", id, "-ToolCommandName", command, "-ExpectedPackageId", id]);
    }

    [Then(@"^verify-packages exits 0 and reports every package as verified$")]
    public void ThenVerifyPasses()
    {
        this.VerifyResult.ExitCode.Should().Be(0, this.VerifyResult.Combined);
        this.VerifyResult.StdOut.Should().MatchRegex(@"verify-packages: \d+ package\(s\) verified").And.NotContain("::error::");
    }

    [Then(@"^verify-packages exits 1 naming ""([^""]+)"" as missing$")]
    public void ThenVerifyFails(string entry)
    {
        this.VerifyResult.ExitCode.Should().Be(1, this.VerifyResult.Combined);
        this.VerifyResult.StdOut.Should().Contain("::error::").And.Contain($"is missing {entry}");
    }

    [Then(@"^every library package contains ""lib/net10\.0/<PackageId>\.dll""$")]
    public void ThenLibrariesCarryAssemblies()
    {
        foreach (var package in this.PackSet.Packages.Where(p => p.Id != ToolPackageId))
        {
            package.Entries.Should().Contain($"lib/{TargetFramework}/{package.Id}.dll", "{0} is a library package", package.File);
        }
    }

    [Then(@"^the ""([^""]+)"" package contains ""([^""]+)""$")]
    public void ThenPackageContains(string id, string entry)
    {
        this.PackSet.Packages.Single(p => p.Id == id).Entries.Should().Contain(entry);
    }

    [Then(@"^the ""([^""]+)"" package's DotnetToolSettings\.xml has one Command with Name ""([^""]+)"", EntryPoint ""([^""]+)"" and Runner ""([^""]+)""$")]
    public void ThenToolSettings(string id, string name, string entryPoint, string runner)
    {
        var package = this.PackSet.Packages.Single(p => p.Id == id);
        using var archive = ZipFile.OpenRead(package.File);
        var settings = archive.GetEntry($"tools/{TargetFramework}/any/DotnetToolSettings.xml");
        settings.Should().NotBeNull();
        using var stream = settings!.Open();
        var command = XDocument.Load(stream).Descendants().Where(e => e.Name.LocalName == "Command").Should().ContainSingle().Subject;
        command.Attribute("Name")?.Value.Should().Be(name);
        command.Attribute("EntryPoint")?.Value.Should().Be(entryPoint);
        command.Attribute("Runner")?.Value.Should().Be(runner);
        command.Attributes().Should().HaveCount(3);
    }

    // ---------------- E2E-P9-10: offline tool install ----------------
    [Given(@"^a nuget\.config whose only package source is that packages directory$")]
    public void GivenOfflineNuGetConfig()
    {
        this.toolFixture = this.NewScenarioFixture();
        var config = new XDocument(
            new XElement(
                "configuration",
                new XElement(
                    "packageSources",
                    new XElement("clear"),
                    new XElement("add", new XAttribute("key", "local"), new XAttribute("value", this.PackSet.Directory))),
                new XElement("disabledPackageSources", new XElement("clear"))));
        this.toolNuGetConfig = this.toolFixture.WriteFile("nuget.config", config.ToString());

        var sources = XDocument.Load(this.toolNuGetConfig).Root!.Element("packageSources")!.Elements().ToList();
        sources.Select(e => e.Name.LocalName).Should().Equal("clear", "add");
        sources[1].Attribute("value")!.Value.Should().Be(this.PackSet.Directory);
    }

    [When(@"^dotnet tool install OpaNet\.Cli runs into a fresh tool path with that nuget\.config and an empty package cache$")]
    public async Task WhenToolInstalls()
    {
        var root = this.toolFixture!.Path;
        var cache = Path.Combine(root, "nuget-packages");
        Directory.CreateDirectory(cache);
        this.installResult = await RunAsync(
            DotnetCommand(),
            ["tool", "install", ToolPackageId, "--tool-path", Path.Combine(root, "tools"), "--configfile", this.toolNuGetConfig!, "--prerelease"],
            root,
            env =>
            {
                ScrubMsBuildEnvironment(env);

                // An empty global packages folder: nothing can come from a cache filled by an earlier restore.
                env["NUGET_PACKAGES"] = cache;
                env["NUGET_HTTP_CACHE_PATH"] = Path.Combine(root, "nuget-http");
            },
            InstallTimeout);
        this.output.WriteLine($"dotnet tool install exited {this.installResult.ExitCode}\n{this.installResult.Combined}");
    }

    [When(@"^the installed ""([^""]+)"" command runs with arguments: eval ""1 \+ 1"" --format json$")]
    public async Task WhenOpanetRuns(string command)
    {
        this.installResult!.ExitCode.Should().Be(0, "the tool must install before it runs:\n{0}", this.installResult.Combined);
        var shim = Path.Combine(this.toolFixture!.Path, "tools", OperatingSystem.IsWindows() ? command + ".exe" : command);
        File.Exists(shim).Should().BeTrue("dotnet tool install puts the {0} shim in the tool path", command);
        this.opanetResult = await RunAsync(
            shim,
            ["eval", "1 + 1", "--format", "json"],
            this.toolFixture.Path,
            env =>
            {
                ScrubMsBuildEnvironment(env);
                var dotnet = DotnetCommand();
                if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DOTNET_ROOT")) && Path.IsPathRooted(dotnet))
                {
                    env["DOTNET_ROOT"] = Path.GetDirectoryName(dotnet);
                }
            },
            ToolRunTimeout);
        this.output.WriteLine($"opanet exited {this.opanetResult.ExitCode}\n{this.opanetResult.Combined}");
    }

    [Then(@"^the tool install exits 0 and installed the packed OpaNet\.Cli version$")]
    public void ThenToolInstalled()
    {
        this.installResult!.ExitCode.Should().Be(0, this.installResult.Combined);
        var packed = this.PackSet.Packages.Single(p => p.Id == ToolPackageId);
        var id = ToolPackageId.ToLowerInvariant();
        var version = packed.Version.ToLowerInvariant();
        var store = Path.Combine(this.toolFixture!.Path, "tools", ".store", id, version);
        Directory.Exists(store).Should().BeTrue("the tool store holds the packed version {0}", packed.Version);

        // With --tool-path, restore lands in <tool-path>/.store (not NUGET_PACKAGES) and keeps a copy of the
        // installed .nupkg. Byte equality with the file in PackSet.Directory proves the install used the local
        // source's package; any other feed or cache with the same id/version would produce different bytes.
        var installed = Path.Combine(store, id, version, $"{id}.{version}.nupkg");
        File.Exists(installed).Should().BeTrue("the tool store keeps the installed package at {0}", installed);
        Convert.ToBase64String(SHA512.HashData(File.ReadAllBytes(installed)))
            .Should().Be(
                Convert.ToBase64String(SHA512.HashData(File.ReadAllBytes(packed.File))),
                "the installed package must be the one packed into {0}",
                this.PackSet.Directory);
    }

    [Then(@"^the opanet command exits 0$")]
    public void ThenOpanetExitsZero()
    {
        this.opanetResult!.ExitCode.Should().Be(0, this.opanetResult.Combined);
    }

    [Then(@"^the opanet stdout is opa eval JSON whose result\[0\]\.expressions\[0\]\.value is (\d+)$")]
    public void ThenOpanetValue(int expected)
    {
        var json = JsonNode.Parse(this.opanetResult!.StdOut)!.AsObject();
        json["result"]!.AsArray().Should().ContainSingle();
        json["result"]![0]!["expressions"]![0]!["value"]!.GetValue<int>().Should().Be(expected);
    }

    // ---------------- E2E-P9-11: new packages stay unpublished ----------------
    [Given(@"^the committed workflows ""([^""]+)"" and ""([^""]+)"" embedded in the test assembly$")]
    public void GivenWorkflows(string first, string second)
    {
        this.workflows = new() { [first] = [], [second] = [] };
    }

    [When(@"^each workflow is split into ""- name:"" step blocks$")]
    public void WhenWorkflowsSplit()
    {
        foreach (var name in this.Workflows.Keys.ToList())
        {
            this.Workflows[name] = SplitSteps(ReadEmbedded(name));
            this.Workflows[name].Should().NotBeEmpty("{0} has steps", name);
        }
    }

    [Then(@"^at least one step runs ""([^""]+)""$")]
    public void ThenAPushStepExists(string command)
    {
        this.Workflows.Values.SelectMany(s => s).Should().Contain(s => s.Body.Contains(command, StringComparison.Ordinal));
    }

    [Then(@"^every step that runs ""([^""]+)"" has an if: containing ""([^""]+)""$")]
    public void ThenEveryPushIsGated(string command, string gate)
    {
        foreach (var (name, steps) in this.Workflows)
        {
            UngatedSteps(steps, command, gate).Should().BeEmpty("every '{0}' step of {1} must be gated on {2}", command, name, gate);
        }
    }

    [Then(@"^each job that packs, in each workflow, has exactly one pack step and it packs more than one project$")]
    public void ThenOnePackStepMultipleProjects()
    {
        foreach (var name in this.Workflows.Keys)
        {
            var jobs = PackingJobs(ReadEmbedded(name));
            jobs.Should().NotBeEmpty("{0} packs the packable set", name);
            foreach (var (job, steps) in jobs)
            {
                steps.Where(s => s.Body.Contains("dotnet pack", StringComparison.Ordinal)).Should().ContainSingle("the '{0}' job of {1} packs in one step", job, name);
                PackStepProjects(steps).Should().HaveCountGreaterThan(1, "the '{0}' job of {1} must pack more than one project", job, name);
            }
        }
    }

    [Then(@"^each such job's pack step packs exactly these projects:$")]
    public void ThenPackStepProjects(Table table)
    {
        var expected = table.Rows.Select(r => r["project"]).ToList();
        foreach (var name in this.Workflows.Keys)
        {
            foreach (var (job, steps) in PackingJobs(ReadEmbedded(name)))
            {
                PackStepProjects(steps).Should().BeEquivalentTo(expected, "the '{0}' job of {1} packs architecture.md 1.2 plus OpaNet.Cli", job, name);
            }
        }
    }

    [Then(@"^the same publish guard flags an ungated ""([^""]+)"" step in a synthetic workflow$")]
    public void ThenGuardFlagsUngated(string command)
    {
        var synthetic = SplitSteps($"""
            jobs:
              publish:
                steps:
                  - name: Gated push
                    if: {PublishGate}
                    run: {command} ./a.nupkg
                  - name: Ungated push
                    if: github.ref == 'refs/heads/main'
                    run: {command} ./b.nupkg
                  - name: No if push
                    run: |
                      {command} ./c.nupkg
            """);
        UngatedSteps(synthetic, command, PublishGate).Should().Equal("Ungated push", "No if push");
    }

    // ---------------- A5: exclusions audited ----------------
    [Given(@"^the final exclusions\.json embedded in the conformance assembly$")]
    public void GivenExclusions()
    {
        this.exclusions = ExclusionsFile.Load(typeof(ExclusionsFile).Assembly);
    }

    [Given(@"^the ids of every embedded conformance case$")]
    public void GivenCaseIds()
    {
        this.caseIds = ConformanceCorpus.Cases.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        this.caseIds.Should().NotBeEmpty();
    }

    [When(@"^the exclusions are audited by ExclusionsFile$")]
    public void WhenAudited()
    {
        this.auditProblems = ExclusionsFile.Validate(this.exclusions!, this.caseIds!);
    }

    [Then(@"^the exclusions file has at least one entry$")]
    public void ThenExclusionsNotEmpty() => this.exclusions.Should().NotBeEmpty("an empty file would make the audit vacuous");

    [Then(@"^the audit reports no problem$")]
    public void ThenNoProblems() => this.auditProblems.Should().BeEmpty();

    [Then(@"^every exclusion has a non-blank reason and owner and names an existing case$")]
    public void ThenEveryEntryAccountable()
    {
        foreach (var entry in this.exclusions!)
        {
            entry.Reason.Should().NotBeNullOrWhiteSpace("exclusion '{0}' needs a reason", entry.Case);
            entry.Owner.Should().NotBeNullOrWhiteSpace("exclusion '{0}' needs an owner", entry.Case);
            this.caseIds.Should().Contain(entry.Case!, "an exclusion must name an existing corpus case");
        }
    }

    [Then(@"^every exclusion reason cites a ""4\.6-FU-<n>"" follow-up$")]
    public void ThenReasonsCiteFollowUp()
    {
        this.exclusions!.Where(e => !Regex.IsMatch(e.Reason ?? string.Empty, @"\b4\.6-FU-\d+\b"))
            .Select(e => e.Case).Should().BeEmpty("CLAUDE.md: an exclusion reason cites its 4.6-FU-<n> follow-up");
    }

    [Then(@"^the audit flags a synthetic entry with a blank reason, a blank owner and an unknown case$")]
    public void ThenAuditFlagsBadEntry()
    {
        var problems = ExclusionsFile.Validate([new Exclusion("forge/no-such-case.yaml#nothing", " ", "")], this.caseIds!);
        problems.Should().BeEquivalentTo(
        [
            "exclusion 'forge/no-such-case.yaml#nothing' has no reason",
            "exclusion 'forge/no-such-case.yaml#nothing' has no owner",
            "exclusion names unknown case 'forge/no-such-case.yaml#nothing'",
        ]);
    }

    // ---------------- helpers ----------------
    private Dictionary<string, object?> BenchmarkResults =>
        this.benchmarkResults ?? throw new InvalidOperationException("The benchmarks have not been invoked.");

    private PackedSet PackSet => this.packSet ?? throw new InvalidOperationException("Nothing has been packed.");

    private RunResult VerifyResult => this.verifyResult ?? throw new InvalidOperationException("verify-packages.ps1 has not run.");

    private Dictionary<string, List<WorkflowBlock>> Workflows =>
        this.workflows ?? throw new InvalidOperationException("No workflows were loaded.");

    private ResultSet ResultSetOf(string name) =>
        this.BenchmarkResults.Should().ContainKey(name).WhoseValue.Should().BeOfType<ResultSet>().Subject;

    private TempDirFixture NewScenarioFixture()
    {
        var fixture = NewFsFixture();
        this.scenarioFixtures.Add(fixture);
        return fixture;
    }

    private static TempDirFixture NewFsFixture()
    {
        var fixture = new TempDirFixture();
        var root = Environment.GetEnvironmentVariable(FsRootVariable);
        if (!string.IsNullOrEmpty(root))
        {
            Path.GetFullPath(fixture.Path).Should().StartWith(Path.GetFullPath(root), $"{FsRootVariable} is set, so TempDirFixture must use it");
        }

        return fixture;
    }

    private static bool SkipOutsideE2eLane(out string reason)
    {
        reason = string.Empty;
        var onCi = IsTrue("GITHUB_ACTIONS") || IsTrue("TF_BUILD");
        if (!onCi || IsTrue(E2eLaneVariable) || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(HostUrlVariable)))
        {
            return false;
        }

        reason = $"@ci-only packaging scenarios (E2E-P9-09/10) run in the non-gating e2e-release-hardening lane ({E2eLaneVariable}=true), " +
                 "not on build.yml test legs (D10); their gate twins are build.yml's Release/ubuntu \"Test verify-packages script\", " +
                 "\"Verify packages\" and \"Install packed opanet tool offline\" steps and E2E-P9-11.";
        return true;

        static bool IsTrue(string variable) =>
            string.Equals(Environment.GetEnvironmentVariable(variable), "true", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<PackedSet> EnsurePackedAsync(IReqnrollOutputHelper output)
    {
        await PackGate.WaitAsync();
        try
        {
            if (packed is not null && Directory.Exists(packed.Directory))
            {
                return packed;
            }

            packFixture?.Dispose();
            packFixture = NewFsFixture();
            var dir = Path.Combine(packFixture.Path, "packages");
            Directory.CreateDirectory(dir);
            var configuration = BuildConfiguration;

            foreach (var project in PackStepProjects(GateJobSteps()))
            {
                var result = await RunAsync(
                    DotnetCommand(),
                    ["pack", Path.Combine("src", project, project + ".csproj"), "--configuration", configuration, "--no-build", "--output", dir, "-nodeReuse:false"],
                    RepoRoot,
                    ScrubMsBuildEnvironment,
                    PackTimeout);
                output.WriteLine($"dotnet pack {project} -c {configuration} exited {result.ExitCode}");
                result.ExitCode.Should().Be(0, "dotnet pack {0} must succeed:\n{1}", project, result.Combined);
            }

            var packages = Directory.EnumerateFiles(dir, "*.nupkg")
                .Select(ReadPackage)
                .ToList();
            foreach (var package in packages)
            {
                output.WriteLine($"packed {package.Id} {package.Version}: {Path.GetFileName(package.File)}");
            }

            packed = new PackedSet(dir, packages);
            return packed;
        }
        finally
        {
            PackGate.Release();
        }
    }

    private static PackageInfo ReadPackage(string file)
    {
        using var archive = ZipFile.OpenRead(file);
        var nuspec = archive.Entries.Single(e => !e.FullName.Contains('/') && e.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase));
        using var stream = nuspec.Open();
        var metadata = XDocument.Load(stream).Root!.Elements().Single(e => e.Name.LocalName == "metadata");
        string Meta(string name) => metadata.Elements().Single(e => e.Name.LocalName == name).Value.Trim();
        return new PackageInfo(file, Meta("id"), Meta("version"), archive.Entries.Select(e => e.FullName).ToHashSet(StringComparer.Ordinal));
    }

    private static void WritePackage(string file, string id, IReadOnlyDictionary<string, string> entries)
    {
        using var archive = ZipFile.Open(file, ZipArchiveMode.Create);
        var nuspec = $"""<?xml version="1.0" encoding="utf-8"?><package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata><id>{id}</id><version>1.0.0</version><authors>forge</authors><description>synthetic</description></metadata></package>""";
        foreach (var (name, content) in entries.Prepend(new KeyValuePair<string, string>($"{id}.nuspec", nuspec)))
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
            writer.Write(content);
        }
    }

    private static async Task<RunResult> RunVerifyAsync(string packagesDirectory, IEnumerable<string> extraArgs)
    {
        var script = Path.Combine(RepoRoot, "scripts", "verify-packages.ps1");
        File.Exists(script).Should().BeTrue();
        var shell = FindOnPath("pwsh") ?? (OperatingSystem.IsWindows() ? FindOnPath("powershell") : null);
        shell.Should().NotBeNull("pwsh (or Windows PowerShell) is required to run scripts/verify-packages.ps1");
        return await RunAsync(
            shell!,
            ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script, "-PackagesDirectory", packagesDirectory, .. extraArgs],
            RepoRoot,
            null,
            ScriptTimeout);
    }

    private static string? FindOnPath(string name)
    {
        var names = OperatingSystem.IsWindows() ? new[] { name + ".exe" } : [name];
        return (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(dir => names.Select(n => Path.Combine(dir.Trim('"'), n)))
            .FirstOrDefault(File.Exists);
    }

    private static string ReadEmbedded(string name) =>
        EmbeddedResources.ReadText(typeof(PackagingBenchmarksAndDocsSteps).Assembly, name);

    private static List<string> PackStepProjects(IEnumerable<WorkflowBlock> steps) =>
        steps.Where(s => s.Body.Contains("dotnet pack", StringComparison.Ordinal))
            .SelectMany(s => PackedProject.Matches(s.Body).Select(m => m.Groups["id"].Value))
            .ToList();

    // "The build.yml pack step" is the gate job's (Release / ubuntu leg). Since #188 (Stage 6.8) the
    // acceptance-process job packs the same list too; acceptance-process-ci-job.feature checks that copy.
    private static List<WorkflowBlock> GateJobSteps() =>
        Jobs(ReadEmbedded("workflows/build.yml")).Should().ContainSingle(j => j.Job == "build-and-test").Which.Steps;

    private static List<(string Job, List<WorkflowBlock> Steps)> PackingJobs(string yaml) =>
        Jobs(yaml).Where(j => j.Steps.Any(s => s.Body.Contains("dotnet pack", StringComparison.Ordinal))).ToList();

    // The jobs under the top-level `jobs:` key, each split into its step blocks.
    private static List<(string Job, List<WorkflowBlock> Steps)> Jobs(string yaml)
    {
        var lines = yaml.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var start = Array.FindIndex(lines, l => l.TrimEnd() == "jobs:");
        start.Should().BeGreaterThanOrEqualTo(0, "the workflow has a top-level jobs: key");
        var jobs = new List<(string Job, List<string> Lines)>();
        foreach (var line in lines.Skip(start + 1))
        {
            var header = JobHeader.Match(line);
            if (header.Success)
            {
                jobs.Add((header.Groups["job"].Value, []));
            }
            else if (line.Length > 0 && !char.IsWhiteSpace(line[0]) && line[0] != '#')
            {
                break;
            }
            else if (jobs.Count > 0)
            {
                jobs[^1].Lines.Add(line);
            }
        }

        return [.. jobs.Select(j => (j.Job, SplitSteps(string.Join('\n', j.Lines))))];
    }

    private static List<string> VerifyStepIds(IEnumerable<WorkflowBlock> steps)
    {
        var verify = steps.Where(s => s.Body.Contains("scripts/verify-packages.ps1", StringComparison.Ordinal)).ToList();
        verify.Should().ContainSingle("the workflow verifies the packed set with scripts/verify-packages.ps1");
        var ids = ExpectedIds.Match(verify[0].Body).Groups["ids"].Value;
        ids.Should().NotBeEmpty("the verify step passes -ExpectedPackageId (the CI count assertion)");
        return [.. ids.Split(',', StringSplitOptions.RemoveEmptyEntries)];
    }

    private static IEnumerable<string> UngatedSteps(IEnumerable<WorkflowBlock> steps, string command, string gate) =>
        steps.Where(s => s.Body.Contains(command, StringComparison.Ordinal))
            .Where(s => !(s.Lines.Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("if:", StringComparison.Ordinal))
                ?.Contains(gate, StringComparison.Ordinal) ?? false))
            .Select(s => s.Name);

    private static List<WorkflowBlock> SplitSteps(string yaml)
    {
        const string marker = "- name:";
        var steps = new List<WorkflowBlock>();
        WorkflowBlock? current = null;
        foreach (var line in yaml.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith(marker, StringComparison.Ordinal))
            {
                current = new WorkflowBlock(trimmed[marker.Length..].Trim());
                steps.Add(current);
            }

            current?.Lines.Add(line);
        }

        return steps;
    }

    private static string DotnetCommand()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return !string.IsNullOrEmpty(host) && File.Exists(host) ? host : FindOnPath("dotnet") ?? "dotnet";
    }

    // The test host inherits MSBuild variables from `dotnet test`; nested dotnet commands start from a clean slate.
    private static void ScrubMsBuildEnvironment(IDictionary<string, string?> env)
    {
        foreach (var key in env.Keys.ToList())
        {
            if (key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase))
            {
                env.Remove(key);
            }
        }
    }

    private static async Task<RunResult> RunAsync(
        string fileName,
        IEnumerable<string> args,
        string workingDirectory,
        Action<IDictionary<string, string?>>? configure,
        TimeSpan timeout)
    {
        var info = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";
        configure?.Invoke(info.Environment);

        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{fileName} {string.Join(' ', info.ArgumentList)} did not finish within {timeout}.");
        }

        return new RunResult(process.ExitCode, await stdout, await stderr);
    }

    private sealed record RunResult(int ExitCode, string StdOut, string StdErr)
    {
        public string Combined
        {
            get
            {
                var text = this.StdOut + this.StdErr;
                return text.Length <= 6000 ? text : "..." + text[^6000..];
            }
        }
    }

    private sealed record PackageInfo(string File, string Id, string Version, IReadOnlySet<string> Entries);

    private sealed record PackedSet(string Directory, IReadOnlyList<PackageInfo> Packages);

    private sealed class WorkflowBlock(string name)
    {
        public string Name { get; } = name;

        public List<string> Lines { get; } = [];

        public string Body => string.Join('\n', this.Lines);
    }
}
