// -----------------------------------------------------------------------
// <copyright file="designer-host-capture-toolingSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.network_host_telemetry_and_store_actions_h4;

using System.Collections;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Designer.Host.Tests;
using OpaNet.TestFixtures;
using OpaNet.TestFixtures.Designer;
using Reqnroll;

/// <summary>
/// Step definitions for <c>designer-host-capture-tooling.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Network
/// Host Telemetry and Store Actions H4", Stage 5.2 Designer Host Capture Tooling). <see cref="DesignerHostBehaviorProbe"/>
/// and <see cref="HarnessBaselineCapture"/> run in-process from the built <c>OpaNet.Designer.Host.Tests</c> against
/// <see cref="DesignerHostFactory"/>, which Stage 5.3 moved to <c>OpaNet.TestFixtures.Designer</c> (D-26 (c), D-33), on
/// <see cref="TestServer"/>; every probe root and output directory is a <see cref="TempDirFixture"/>.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class DesignerHostCaptureToolingSteps
{
    private const string FeatureTitle = "network_host_telemetry_and_store_actions_h4_designer_host_capture_tooling";
    private const string FsRootVariable = "OPANET_E2E_FS_ROOT";
    private const string ProbeShaToken = "<sha256 of probe.txt>";

    private static readonly Regex BaselineLog = new(@"^baseline\.(?<file>[^ ]+) bytes=(?<bytes>\d+) sha256=(?<sha>[0-9a-f]{64})$", RegexOptions.CultureInvariant);

    private readonly IReqnrollOutputHelper output;
    private readonly List<IDisposable> disposables = [];
    private readonly List<(string Directory, string Log, Exception? Failure)> persistedRuns = [];

    private TempDirFixture? probeRoot;
    private string probeText = string.Empty;

    private string? captureVariable;
    private string? previousCaptureVariable;
    private bool captureVariableChanged;
    private string gateLog = string.Empty;
    private Exception? gateFailure;

    public DesignerHostCaptureToolingSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    [AfterScenario]
    public void RestoreScenarioState()
    {
        if (this.captureVariableChanged)
        {
            Environment.SetEnvironmentVariable(this.captureVariable!, this.previousCaptureVariable);
            this.captureVariableChanged = false;
        }

        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }

        this.disposables.Clear();
    }

    // ---------------- Probe exercises every factory branch ----------------

    [Given("a TempDirFixture as the probe root")]
    public void GivenATempDirFixtureAsTheProbeRoot()
    {
        this.probeRoot = this.NewFixture();
        Directory.Exists(this.probeRoot.Path).Should().BeTrue();
        Directory.EnumerateFileSystemEntries(this.probeRoot.Path).Should().BeEmpty("the probe root starts empty");
    }

    [Given("the probe's DesignerHostFactory is built with the sentinel setting {string} = {string}, the web root {string}, the workspace root {string} and a BaselineSentinel registered through configureTestServices")]
    public void GivenTheProbeFactorySettings(string key, string value, string webRoot, string workspaceRoot)
    {
        DesignerHostBehaviorProbe.SentinelSettingKey.Should().Be(key);
        DesignerHostBehaviorProbe.SentinelSettingValue.Should().Be(value);
        DesignerHostBehaviorProbe.RootToken.Should().Be("<root>");
        webRoot.Should().Be(DesignerHostBehaviorProbe.RootToken + "/web");
        workspaceRoot.Should().Be(DesignerHostBehaviorProbe.RootToken + "/ws");
        typeof(DesignerHostFactory).GetConstructors().Should().ContainSingle()
            .Which.GetParameters().Select(p => p.Name).Should().Equal("webRootPath", "configureTestServices", "settings");
        typeof(BaselineSentinel).Assembly.Should().BeSameAs(typeof(DesignerHostBehaviorProbe).Assembly, "the sentinel is a test-only service beside the probe");
        typeof(BaselineSentinel).Assembly.Should().NotBeSameAs(typeof(DesignerHostFactory).Assembly, "the test-only sentinel stays out of the moved factory's assembly");
    }

    [When("DesignerHostBehaviorProbe runs under that probe root")]
    public async Task WhenTheProbeRuns()
    {
        this.probeText = await DesignerHostBehaviorProbe.DescribeAsync(this.probeRoot!.Path);
        this.output.WriteLine(this.probeText.TrimEnd('\n'));
    }

    [Then("it emits all nine keys, each once, as ordinal-sorted key-tab-value lines with LF line ends")]
    public void ThenItEmitsAllNineKeys()
    {
        this.probeText.Should().NotContain("\r").And.EndWith("\n");
        var keys = ProbeLines(this.probeText).Select(l => l.Key).ToList();
        keys.Should().HaveCount(9).And.OnlyHaveUniqueItems();
        keys.Should().Equal(DesignerHostBehaviorProbe.Keys);
        keys.Should().Equal(keys.Order(StringComparer.Ordinal), "the lines are ordinal-sorted");
    }

    [Then("the keys carry these values")]
    public void ThenTheKeysCarryTheseValues(DataTable table)
    {
        var probeSha = Convert.ToHexStringLower(SHA256.HashData(new UTF8Encoding(false).GetBytes(DesignerHostBehaviorProbe.ProbeFileContent)));
        var expected = table.Rows.Select(r => (Key: r["key"], Value: r["value"].Replace(ProbeShaToken, probeSha, StringComparison.Ordinal))).ToList();
        ProbeLines(this.probeText).Should().Equal(expected);
    }

    [Then("the probe text names no absolute path of the probe root")]
    public void ThenTheTextNamesNoAbsolutePath()
    {
        var root = this.probeRoot!.Path;
        this.probeText.Should().NotContain(root).And.NotContain(root.Replace('\\', '/'));
        this.probeText.Should().NotContain(TempDirFixture.RootDirectoryName, "every path is written relative to the probe root");
    }

    [Then("a second probe root gives byte-identical text")]
    public async Task ThenASecondProbeRootGivesIdenticalText()
    {
        var second = this.NewFixture();
        second.Path.Should().NotBe(this.probeRoot!.Path);
        var text = await DesignerHostBehaviorProbe.DescribeAsync(second.Path);
        Encoding.UTF8.GetBytes(text).Should().Equal(Encoding.UTF8.GetBytes(this.probeText));
    }

    [Then("DesignerHostFactory serves through an in-memory TestServer, so the probe opened no socket")]
    public async Task ThenTheFactoryServesThroughTestServer()
    {
        var root = this.NewFixture();
        await using var factory = new DesignerHostFactory(webRootPath: root.Path);
        factory.Server.Should().BeOfType<TestServer>();
        factory.Services.GetRequiredService<IServer>().Should().BeSameAs(factory.Server, "the host's IServer is the in-memory TestServer, not Kestrel");
        using var client = factory.CreateClient();
        client.BaseAddress!.Host.Should().Be("localhost", "TestServer's client never resolves or connects to a host");
    }

    // ---------------- Capture is deterministic ----------------

    [Given("the DesignerHostFactory in {string}, the capture in {string}, and no DesignerHostFactory in {string}")]
    public void GivenTheMovedFactory(string holder, string captureHolder, string fixtures)
    {
        var factoryAssembly = typeof(DesignerHostFactory).Assembly;
        var captureAssembly = typeof(HarnessBaselineCapture).Assembly;
        factoryAssembly.GetName().Name.Should().Be(holder);
        captureAssembly.GetName().Name.Should().Be(captureHolder);
        captureAssembly.Should().NotBeSameAs(factoryAssembly, "Stage 5.3 moved the factory out of the capture's test assembly (D-33 (a))");
        typeof(TempDirFixture).Assembly.GetName().Name.Should().Be(fixtures);
        typeof(TempDirFixture).Assembly.GetTypes().Should().NotContain(t => t.Name == nameof(DesignerHostFactory), "the product-side factory never enters the harness-side fixtures");
        HarnessBaselineCapture.MovedTypes.Should().NotBeEmpty().And.OnlyContain(t => t.Assembly == factoryAssembly);
        HarnessBaselineCapture.MovedTypes[0].Should().Be(typeof(DesignerHostFactory));
        var sourcePath = HarnessBaselineCapture.SourcePath();
        File.Exists(sourcePath).Should().BeTrue();
        sourcePath.Replace('\\', '/').Should().EndWith("/" + HarnessBaselineCapture.CurrentSourcePath);
    }

    [Given("{string} unset, as on the gate")]
    public void GivenTheCaptureVariableUnset(string variable)
    {
        HarnessBaselineCapture.CaptureDirectoryVariable.Should().Be(variable);
        this.SetCaptureVariable(variable, null);
    }

    [When("CaptureDesignerHostFactoryBaselines runs on the gate")]
    public async Task WhenTheCaptureRunsOnTheGate()
    {
        Environment.GetEnvironmentVariable(HarnessBaselineCapture.CaptureDirectoryVariable).Should().BeNull();
        (this.gateLog, this.gateFailure) = await RunCapture();
        this.output.WriteLine(this.gateLog.TrimEnd('\n'));
    }

    [Then("it passes and logs each of the four baseline files with a non-zero size, written into a temp directory")]
    public void ThenTheGateRunPasses()
    {
        this.gateFailure.Should().BeNull("CaptureDesignerHostFactoryBaselines must pass: {0}", this.gateFailure?.Message);
        var logged = LoggedBaselines(this.gateLog);
        logged.Keys.Should().BeEquivalentTo(HarnessBaselineCapture.Files);
        HarnessBaselineCapture.Files.Should().HaveCount(4);
        logged.Values.Should().OnlyContain(entry => entry.Bytes > 0);
        this.gateLog.Split('\n').Should().Contain("baseline.directory=<temp>", "with the variable unset the capture writes into a TempDirFixture");
    }

    [When("CaptureDesignerHostFactoryBaselines runs twice more with {string} set to a new TempDirFixture directory each time")]
    public async Task WhenTheCaptureRunsTwiceMore(string variable)
    {
        HarnessBaselineCapture.CaptureDirectoryVariable.Should().Be(variable);
        for (var i = 0; i < 2; i++)
        {
            var directory = this.NewFixture().Combine("capture");
            this.SetCaptureVariable(variable, directory);
            var (log, failure) = await RunCapture();
            this.persistedRuns.Add((directory, log, failure));
            this.output.WriteLine(log.TrimEnd('\n'));
        }

        this.SetCaptureVariable(variable, null);
    }

    [Then("both runs pass and each directory holds exactly these four non-empty files")]
    public void ThenEachDirectoryHoldsTheFourFiles(DataTable table)
    {
        var expected = table.Rows.Select(r => r["file"]).ToList();
        HarnessBaselineCapture.Files.Should().Equal(expected);
        this.persistedRuns.Should().HaveCount(2);
        this.persistedRuns[0].Directory.Should().NotBe(this.persistedRuns[1].Directory);
        foreach (var (directory, log, failure) in this.persistedRuns)
        {
            failure.Should().BeNull("CaptureDesignerHostFactoryBaselines into {0} must pass: {1}", directory, failure?.Message);
            log.Split('\n').Should().Contain($"baseline.directory={directory}");
            Directory.EnumerateFileSystemEntries(directory).Select(p => Path.GetFileName(p)).Should().BeEquivalentTo(expected);
            foreach (var file in expected)
            {
                new FileInfo(Path.Combine(directory, file)).Length.Should().BePositive($"{file} is non-empty");
            }
        }
    }

    [Then("each file is byte-equal across the two runs and has the size and SHA-256 the gate run logged")]
    public void ThenEachFileIsByteEqual()
    {
        var gate = LoggedBaselines(this.gateLog);
        foreach (var file in HarnessBaselineCapture.Files)
        {
            var first = File.ReadAllBytes(Path.Combine(this.persistedRuns[0].Directory, file));
            var second = File.ReadAllBytes(Path.Combine(this.persistedRuns[1].Directory, file));
            var comparison = GoldenComparer.Compare(first, second, []);
            comparison.Match.Should().BeTrue($"{file} must be byte-equal across two runs: {comparison.Diff}");
            second.Should().Equal(first);

            var sha = Convert.ToHexStringLower(SHA256.HashData(first));
            gate[file].Bytes.Should().Be(first.Length, $"{file} has the size the gate run logged");
            gate[file].Sha256.Should().Be(sha, $"{file} has the content the gate run logged");
            foreach (var run in this.persistedRuns)
            {
                LoggedBaselines(run.Log)[file].Sha256.Should().Be(sha);
            }

            this.output.WriteLine($"{file}: {first.Length} bytes, sha256 {sha}");
        }
    }

    [Then("the source baseline is a byte copy of {string} and the other three are UTF-8 without a BOM with LF line ends")]
    public void ThenTheEncodingsHold(string sourcePath)
    {
        HarnessBaselineCapture.CurrentSourcePath.Should().Be(sourcePath);
        var source = File.ReadAllBytes(Path.Combine([FindRepoRoot(), .. sourcePath.Split('/')]));
        this.Baseline(HarnessBaselineCapture.SourceFile).Should().Equal(source);

        var strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        foreach (var file in HarnessBaselineCapture.Files.Where(f => f != HarnessBaselineCapture.SourceFile))
        {
            var bytes = this.Baseline(file);
            bytes.Take(3).Should().NotEqual(new byte[] { 0xEF, 0xBB, 0xBF }, $"{file} is UTF-8 without a BOM");
            bytes.Should().NotContain((byte)'\r', $"{file} uses LF line ends");
            bytes[^1].Should().Be((byte)'\n', $"{file} ends with a line end");
            strict.Invoking(e => e.GetString(bytes)).Should().NotThrow($"{file} is valid UTF-8");
        }
    }

    [Then("the behaviour baseline lists the probe's nine keys with webRoot {string}, services.sentinel {string} and lsp.connect {string}")]
    public void ThenTheBehaviourBaselineListsTheKeys(string webRoot, string sentinel, string lsp)
    {
        var lines = ProbeLines(this.BaselineText(HarnessBaselineCapture.BehaviorFile));
        lines.Select(l => l.Key).Should().Equal(DesignerHostBehaviorProbe.Keys);
        var values = lines.ToDictionary(l => l.Key, l => l.Value, StringComparer.Ordinal);
        values["webRoot"].Should().Be(webRoot);
        values["services.sentinel"].Should().Be(sentinel);
        values["lsp.connect"].Should().Be(lsp);
    }

    [Then("the API baseline writes every moved type as {string}, including {string}")]
    public void ThenTheApiBaselineIsNamespaceNeutral(string pattern, string root)
    {
        pattern.Should().Be(HarnessBaselineCapture.MovedNamespace + ".<name>");
        var text = this.BaselineText(HarnessBaselineCapture.ApiFile);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines.Should().NotBeEmpty().And.OnlyContain(l => l.StartsWith(HarnessBaselineCapture.MovedNamespace + ".", StringComparison.Ordinal));
        lines.Should().Contain(l => l.StartsWith(root + ":", StringComparison.Ordinal));
        lines.Should().Equal(lines.Order(StringComparer.Ordinal), "the API baseline is ordinal-sorted");
        foreach (var ns in HarnessBaselineCapture.MovedTypes.Select(t => t.Namespace).OfType<string>().Distinct())
        {
            text.Should().NotContain(ns + ".", "the moved namespace {0} is written as {1}", ns, HarnessBaselineCapture.MovedNamespace);
        }

        text.Should().Be(HarnessBaselineCapture.DescribeApi(HarnessBaselineCapture.MovedTypes), "the post-move comparison calls the same DescribeApi");
    }

    [Then("the moved-test inventory lists {string} and leaves out the infrastructure class {string}")]
    public void ThenTheInventoryLeavesOutInfrastructure(string test, string infrastructure)
    {
        var lines = this.BaselineText(HarnessBaselineCapture.InventoryFile).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines.Should().Contain(test);
        lines.Should().NotContain(l => l.StartsWith(infrastructure + ".", StringComparison.Ordinal));
        TestInventory.InfrastructureTypes(typeof(HarnessBaselineCapture).Assembly).Select(t => t.FullName).Should().Contain(infrastructure);
        lines.Should().Contain(l => l.StartsWith("OpaNet.Designer.Host.Tests.DesignerHostBehaviorProbeTests.", StringComparison.Ordinal));
    }

    // ---------------- helpers ----------------

    private static async Task<(string Log, Exception? Failure)> RunCapture()
    {
        var context = new LogTestContext();
        var capture = new HarnessBaselineCapture { TestContext = context };
        Exception? failure = null;
        try
        {
            await capture.CaptureDesignerHostFactoryBaselines();
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        return (context.Log, failure);
    }

    private static List<(string Key, string Value)> ProbeLines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line =>
            {
                var tab = line.IndexOf('\t', StringComparison.Ordinal);
                tab.Should().BePositive("'{0}' is a key<TAB>value line", line);
                return (line[..tab], line[(tab + 1)..]);
            })
            .ToList();

    private static Dictionary<string, (long Bytes, string Sha256)> LoggedBaselines(string log)
    {
        var logged = new Dictionary<string, (long, string)>(StringComparer.Ordinal);
        foreach (var line in log.Split('\n'))
        {
            var match = BaselineLog.Match(line.TrimEnd('\r'));
            if (match.Success)
            {
                logged[match.Groups["file"].Value] = (long.Parse(match.Groups["bytes"].Value, CultureInfo.InvariantCulture), match.Groups["sha"].Value);
            }
        }

        return logged;
    }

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

    private byte[] Baseline(string file)
    {
        this.persistedRuns.Should().NotBeEmpty("the persisted capture ran");
        return File.ReadAllBytes(Path.Combine(this.persistedRuns[0].Directory, file));
    }

    private string BaselineText(string file) => new UTF8Encoding(false, true).GetString(this.Baseline(file));

    private void SetCaptureVariable(string variable, string? value)
    {
        if (!this.captureVariableChanged)
        {
            this.captureVariable = variable;
            this.previousCaptureVariable = Environment.GetEnvironmentVariable(variable);
            this.captureVariableChanged = true;
        }

        Environment.SetEnvironmentVariable(variable, value);
    }

    private TempDirFixture NewFixture()
    {
        var root = Environment.GetEnvironmentVariable(FsRootVariable);
        var fixture = string.IsNullOrWhiteSpace(root) ? new TempDirFixture() : new TempDirFixture(root);
        this.disposables.Add(fixture);
        return fixture;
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
