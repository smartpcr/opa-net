// -----------------------------------------------------------------------
// <copyright file="ToolDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Collections;
using System.Xml.Linq;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 6.2: <c>tool.install</c>, <c>tool.run</c> and <c>tool.uninstall</c> over a recording <see cref="IToolProcessRunner"/>
/// (no child process on the gate): the fail-fast on a missing packages folder or package, the offline <c>nuget.config</c>,
/// the <c>dotnet tool</c> command lines, the explicit environment, the loopback-only arguments and the capture shapes.
/// </summary>
[TestClass]
public sealed class ToolDriverTests
{
    private static readonly IReadOnlyDictionary<string, string> Launch = new Dictionary<string, string>
    {
        ["PATH"] = "launch-path",
        ["DOTNET_ROOT"] = "launch-root",
    };

    [TestMethod]
    public void Install_EmptyPackagesDir_FailsNamingTheDirectoryAndThePackage_WithoutStartingDotnet()
    {
        using var packages = new TempDirFixture();
        using var fs = new TempDirFixture();
        var (run, context) = Begin(packages.Path, fs.Path);
        var runner = new RecordingRunner();

        var install = () => Driver(run, context, runner).Install(Reader(run, "tool.install", string.Empty));

        var failure = install.Should().Throw<ActionException>().Which;
        failure.IsSkip.Should().BeFalse();
        failure.Message.Should().Contain("PackagesDir").And.Contain(packages.Path).And.Contain("OpaNet.Cli");
        runner.Calls.Should().BeEmpty("no dotnet process may start before the package is found");
    }

    [TestMethod]
    public void Install_MissingPackagesDir_OrOnlyOtherPackages_FailsWithoutStartingDotnet()
    {
        using var packages = new TempDirFixture();
        using var fs = new TempDirFixture();
        var missing = Path.Combine(packages.Path, "absent");
        File.WriteAllText(Path.Combine(packages.Path, "OpaNet.1.0.0.nupkg"), string.Empty);
        File.WriteAllText(Path.Combine(packages.Path, "OpaNet.Cli.1.0.0.snupkg"), string.Empty);
        var runner = new RecordingRunner();

        foreach (var directory in new[] { missing, packages.Path })
        {
            var (run, context) = Begin(directory, fs.Path);
            var install = () => Driver(run, context, runner).Install(Reader(run, "tool.install", string.Empty));
            install.Should().Throw<ActionException>().Which.Message.Should().Contain(directory).And.Contain("OpaNet.Cli package is missing");
        }

        runner.Calls.Should().BeEmpty();
    }

    [TestMethod]
    public void Install_WritesAnOfflineConfigWithOnlyThePackagesDir_AndRunsDotnetToolInstall()
    {
        using var packages = Packages("1.2.3", "1.10.0-beta.2", "1.10.0", "1.10.0-beta.10");
        using var fs = new TempDirFixture();
        var (run, context) = Begin(packages.Path, fs.Path);
        var runner = new RecordingRunner();

        var capture = Driver(run, context, runner).Install(Reader(run, "tool.install", string.Empty));

        var toolPath = Path.Combine(context.Workspace!, "tools");
        var state = Path.Combine(context.Workspace!, ToolDriver.StateFolder);
        var config = Path.Combine(state, "nuget.config");
        capture.Keys.Should().Equal(CaptureBuilder.For("tool.install").Keys);
        capture.Value("toolPath").Should().Be(toolPath);
        capture.Value("version").Should().Be("1.10.0", "the newest by SemVer precedence, not by file name order");
        capture.Value("exitCode").Should().Be(0L);

        var spec = runner.Calls.Should().ContainSingle().Which;
        spec.Arguments.Should().Equal(
            "tool", "install", "OpaNet.Cli", "--tool-path", toolPath, "--version", "1.10.0", "--add-source", packages.Path, "--configfile", config);
        spec.WorkingDirectory.Should().Be(context.Workspace);
        spec.Environment.Should().Contain("PATH", "launch-path").And.Contain("NUGET_PACKAGES", Path.Combine(state, "nuget"))
            .And.Contain("DOTNET_CLI_TELEMETRY_OPTOUT", "1");

        var sources = XDocument.Load(config).Root!.Element("packageSources")!.Elements().ToList();
        sources.Select(e => e.Name.LocalName).Should().Equal("clear", "add");
        sources[1].Attribute("value")!.Value.Should().Be(packages.Path);
        context.Resources.Names.Should().Contain($"tool {toolPath}");
    }

    [TestMethod]
    public void Install_ExplicitVersionAndToolPath_AreUsed_AndAnAbsentVersionListsTheOnesFound()
    {
        using var packages = Packages("1.0.0", "2.0.0");
        using var fs = new TempDirFixture();
        var (run, context) = Begin(packages.Path, fs.Path);
        var runner = new RecordingRunner();
        var driver = Driver(run, context, runner);

        var capture = driver.Install(Reader(run, "tool.install", "version: 1.0.0\ntoolPath: bin/opanet"));

        capture.Value("version").Should().Be("1.0.0");
        capture.Value("toolPath").Should().Be(Path.Combine(context.Workspace!, "bin", "opanet"));
        var absent = () => driver.Install(Reader(run, "tool.install", "version: 3.0.0"));
        absent.Should().Throw<ActionException>().Which.Message.Should().Contain("OpaNet.Cli.3.0.0.nupkg").And.Contain("1.0.0, 2.0.0");
        runner.Calls.Should().ContainSingle();
    }

    [TestMethod]
    public void Install_NonZeroExit_IsCaptureData_AndRegistersNothing()
    {
        using var packages = Packages("1.0.0");
        using var fs = new TempDirFixture();
        var (run, context) = Begin(packages.Path, fs.Path);
        var runner = new RecordingRunner { Result = new ToolProcessResult(1, string.Empty, "NU1101: unable to find package") };

        var capture = Driver(run, context, runner).Install(Reader(run, "tool.install", string.Empty));

        capture.Value("exitCode").Should().Be(1L);
        context.Items.Keys.Should().NotContain(key => key.StartsWith(ToolDriver.ItemPrefix, StringComparison.Ordinal));
        context.Resources.Names.Should().NotContain(name => name.StartsWith("tool ", StringComparison.Ordinal));
    }

    [TestMethod]
    public void CompareVersions_OrdersEveryShuffleBySemVerPrecedence()
    {
        string[] ordered = ["0.9.0", "1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta", "1.0.0-beta.2", "1.0.0-beta.11", "1.0.0-rc.1", "1.0.0", "1.0.1", "1.2.0", "1.10.0"];
        var random = new Random(6_2);
        var comparer = Comparer<string>.Create(ToolDriver.CompareVersions);

        for (var round = 0; round < 50; round++)
        {
            ordered.OrderBy(_ => random.Next()).Order(comparer).Should().Equal(ordered);
        }

        ToolDriver.CompareVersions("1.0.0+build.5", "1.0.0").Should().Be(0, "build metadata does not count");
    }

    [TestMethod]
    public void Run_StartsTheInstalledShim_WithAnExplicitEnvironmentAndStdin_AndParsesJson()
    {
        using var packages = Packages("1.0.0");
        using var fs = new TempDirFixture();
        var (run, context) = Begin(packages.Path, fs.Path);
        var runner = new RecordingRunner();
        var driver = Driver(run, context, runner);
        var toolPath = (string)driver.Install(Reader(run, "tool.install", string.Empty)).Value("toolPath")!;
        var shim = Shim(toolPath);
        runner.Result = new ToolProcessResult(0, "{\"result\":[{\"expressions\":[{\"value\":2}]}]}", "not json");

        var capture = driver.Run(Reader(run, "tool.run", "args: [eval, 1 + 1, --format, json]\nstdin: '{}'\nenv:\n  DOTNET_GCHeapHardLimit: '0x8000000'\n  PATH: step-path"));

        capture.Keys.Should().Contain(CaptureBuilder.For("tool.run").Keys);
        capture.Value("exitCode").Should().Be(0L);
        capture.Value("stderr").Should().Be("not json");
        capture.Value("stderrJson").Should().BeNull();
        var json = (OrderedMap)capture.Value("json")!;
        var result = (OrderedMap)((IList<object?>)json.Value("result")!)[0]!;
        ((OrderedMap)((IList<object?>)result.Value("expressions")!)[0]!).Value("value").Should().Be(2L);

        var spec = runner.Calls[^1];
        spec.FileName.Should().Be(shim);
        spec.Arguments.Should().Equal("eval", "1 + 1", "--format", "json");
        spec.Stdin.Should().Be("{}");
        spec.WorkingDirectory.Should().Be(context.Workspace);
        spec.Environment.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            ["PATH"] = "step-path",
            ["DOTNET_ROOT"] = "launch-root",
            ["DOTNET_GCHeapHardLimit"] = "0x8000000",
        });
    }

    [TestMethod]
    [DataRow(":8181")]
    [DataRow("--addr=10.1.2.3:8181")]
    [DataRow("--addr=[2001:db8::1]:8181")]
    [DataRow("opa.example.com:443")]
    [DataRow("http://example.com/v1/data")]
    [DataRow("--server=https://10.1.2.3/")]
    [DataRow("--addr=buildserver:8181")]
    [DataRow("--addr=0:8181")]
    [DataRow("--addr=:8181")]
    [DataRow("--diagnostic-addr=10.1.2.3")]
    [DataRow("--bind=db:5432")]
    [DataRow("0:8181")]
    public void Run_NonLoopbackArgument_FailsBeforeStartingTheTool(string argument)
    {
        using var packages = Packages("1.0.0");
        using var fs = new TempDirFixture();
        var (run, context) = Begin(packages.Path, fs.Path);
        var runner = new RecordingRunner();

        var start = () => Driver(run, context, runner).Run(Reader(run, "tool.run", $"args: [run, '{argument}']\ntoolPath: tools"));

        start.Should().Throw<ActionException>().Which.Message.Should().Contain(argument).And.Contain("non-loopback");
        runner.Calls.Should().BeEmpty();
    }

    [TestMethod]
    public void NonLoopbackArgument_AcceptsLoopbackAddressesAndNonAddresses()
    {
        string[] args = ["eval", "1 + 1", "data.p.allow", "x:1", "--addr=localhost:0", "127.0.0.1:0", "http://[::1]:0/v1", "file:///tmp/x", @"C:\policies"];

        ToolDriver.NonLoopbackArgument(args).Should().BeNull();
    }

    [TestMethod]
    public void NonLoopbackArgument_TheValueAfterAnAddressOption_MustBeLoopback()
    {
        ToolDriver.NonLoopbackArgument(["run", "--addr", "buildserver:8181"]).Should().Be("buildserver:8181");
        ToolDriver.NonLoopbackArgument(["run", "-a", "0:8181"]).Should().Be("0:8181");
        ToolDriver.NonLoopbackArgument(["run", "--host", "buildserver"]).Should().Be("buildserver");
        ToolDriver.NonLoopbackArgument(["run", "--addr", "localhost:0", "-a", "[::1]:0", "--listen", "127.0.0.1:0"]).Should().BeNull();
        ToolDriver.NonLoopbackArgument(["eval", "--format", "x:1", "-d", "buildserver:8181"]).Should().BeNull("only an address option's value is an address");
    }

    [TestMethod]
    public void Run_WithoutAnInstallOrShim_FailsNamingWhatIsMissing()
    {
        using var packages = Packages("1.0.0");
        using var fs = new TempDirFixture();
        var (run, context) = Begin(packages.Path, fs.Path);
        var runner = new RecordingRunner();
        var driver = Driver(run, context, runner);

        var noInstall = () => driver.Run(Reader(run, "tool.run", "args: [eval, '1']"));
        var noShim = () => driver.Run(Reader(run, "tool.run", $"args: [eval, '1']\ntoolPath: '{fs.Path}'"));

        noInstall.Should().Throw<ActionException>().Which.Message.Should().Contain("'toolPath' is required").And.Contain("0 tool installs");
        noShim.Should().Throw<ActionException>().Which.Message.Should().Contain(Path.Combine(fs.Path, "opanet")).And.Contain("does not exist");
        runner.Calls.Should().BeEmpty();
    }

    [TestMethod]
    public void Run_CancelledProcess_IsATimedOutStep()
    {
        using var packages = Packages("1.0.0");
        using var fs = new TempDirFixture();
        var (run, context) = Begin(packages.Path, fs.Path);
        var runner = new RecordingRunner();
        var driver = Driver(run, context, runner);
        var toolPath = (string)driver.Install(Reader(run, "tool.install", string.Empty)).Value("toolPath")!;
        Shim(toolPath);
        runner.Result = new ToolProcessResult(-1, string.Empty, string.Empty, Cancelled: true);

        var start = () => driver.Run(Reader(run, "tool.run", "args: [eval, '1']"));

        start.Should().Throw<ActionException>().Which.Message.Should().Contain("timed out").And.Contain("opanet eval 1");
    }

    [TestMethod]
    public async Task Uninstall_TakesTheInstallOffTheCase_AndCaseEndUninstallsWhatIsLeft()
    {
        using var packages = Packages("1.0.0");
        using var fs = new TempDirFixture();
        var (run, context) = Begin(packages.Path, fs.Path);
        var runner = new RecordingRunner();
        var driver = Driver(run, context, runner);
        var first = (string)driver.Install(Reader(run, "tool.install", "toolPath: one")).Value("toolPath")!;
        var second = (string)driver.Install(Reader(run, "tool.install", "toolPath: two")).Value("toolPath")!;
        driver.Install(Reader(run, "tool.install", "toolPath: two"));
        context.Resources.Names.Count(name => name == $"tool {second}").Should().Be(1, "a reinstall into the same path keeps one registration");

        var capture = driver.Uninstall(Reader(run, "tool.uninstall", $"toolPath: '{first}'"));

        capture.Keys.Should().Equal(CaptureBuilder.For("tool.uninstall").Keys);
        capture.Value("removed").Should().Be(true);
        runner.Calls[^1].Arguments.Should().Equal("tool", "uninstall", "OpaNet.Cli", "--tool-path", first);
        context.Resources.Names.Should().NotContain($"tool {first}");

        runner.Calls.Clear();
        (await run.EndAsync(context.Key)).Leaks.Should().BeEmpty();
        runner.Calls.Select(spec => spec.Arguments[^1]).Should().Equal(second);
    }

    [TestMethod]
    public async Task CaseEnd_StalledUninstall_IsKilledAtItsBudget_AndReportedAsALeak_WithoutBlockingDisposal()
    {
        using var packages = Packages("1.0.0");
        using var fs = new TempDirFixture();
        var (run, context) = Begin(packages.Path, fs.Path);
        using var stalled = new StallingUninstallRunner();
        var driver = new ToolDriver(run, context, ServiceSeams.Default(), stalled, Launch, uninstallBudget: TimeSpan.FromMilliseconds(200));
        var toolPath = (string)driver.Install(Reader(run, "tool.install", string.Empty)).Value("toolPath")!;
        var install = context.Items.Values.OfType<ToolInstall>().Should().ContainSingle().Which;

        var disposal = install.DisposeAsync();

        disposal.IsCompleted.Should().BeFalse("the uninstall runs off the caller's thread, so a stop budget can still interrupt it");
        var stop = async () => await disposal;
        (await stop.Should().ThrowAsync<TimeoutException>()).Which.Message.Should().Contain(toolPath).And.Contain("0.2s").And.Contain("killed");
        stalled.SawCancellation.Should().BeTrue("the runner is cancelled at the budget, which kills the uninstall's tree");

        var leak = (await run.EndAsync(context.Key)).Leaks.Should().ContainSingle().Which;
        leak.Name.Should().Be($"tool {toolPath}");
        leak.Reason.Should().Contain("TimeoutException").And.Contain("did not finish within");
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow(200)]
    [DataRow(120_000)]
    public void StopBudget_OutlastsTheUninstallBudgetPlusTheRunnersWorstCaseReap(int? uninstallMilliseconds)
    {
        TimeSpan? budget = uninstallMilliseconds is { } ms ? TimeSpan.FromMilliseconds(ms) : null;
        var install = new ToolInstall("tools", new ToolProcessSpec("dotnet", [], ".", new Dictionary<string, string>()), new RecordingRunner(), budget);

        // A killed run settles four tasks in turn, each for up to ReapGrace; the stack must not abandon it before that.
        var worstCase = (budget ?? ToolInstall.UninstallBudget) + (4 * ToolProcessRunner.ReapGrace);
        install.CaseStopBudget.Should().BeGreaterThan(worstCase, "the uninstall reports its own timeout before the stack gives up on it");
        ToolInstall.StopBudget.Should().BeGreaterThan(ToolInstall.UninstallBudget + (4 * ToolProcessRunner.ReapGrace));
    }

    [TestMethod]
    public async Task Install_AfterCleanupBegan_RollsTheInstallBack_AndFails()
    {
        using var packages = Packages("1.0.0");
        using var fs = new TempDirFixture();
        var (run, context) = Begin(packages.Path, fs.Path);
        run.CreateWorkspace(context);
        await context.Resources.DisposeAllAsync();
        var runner = new RecordingRunner();
        var toolPath = Path.Combine(fs.Path, "outside");

        var install = () => Driver(run, context, runner).Install(Reader(run, "tool.install", $"toolPath: '{toolPath}'"));

        install.Should().Throw<ActionException>().Which.Message.Should().Contain(toolPath).And.Contain("cannot be a case resource")
            .And.Contain("the install was rolled back");
        runner.Calls.Select(spec => spec.Arguments[1]).Should().Equal("install", "uninstall");
        runner.Calls[^1].Arguments.Should().Equal("tool", "uninstall", "OpaNet.Cli", "--tool-path", toolPath);
        context.Items.Keys.Should().NotContain(ToolDriver.ItemPrefix + toolPath);
    }

    [TestMethod]
    public async Task Install_AfterCleanupBegan_ReportsAFailedRollback()
    {
        using var packages = Packages("1.0.0");
        using var fs = new TempDirFixture();
        var (run, context) = Begin(packages.Path, fs.Path);
        run.CreateWorkspace(context);
        await context.Resources.DisposeAllAsync();
        var runner = new RecordingRunner();
        runner.Results.Enqueue(new ToolProcessResult(0, string.Empty, string.Empty));
        runner.Results.Enqueue(new ToolProcessResult(1, string.Empty, "tool is in use"));

        var install = () => Driver(run, context, runner).Install(Reader(run, "tool.install", "toolPath: outside"));

        install.Should().Throw<ActionException>().Which.Message.Should().Contain("rolling the install back failed, so it is still there")
            .And.Contain("exited 1: tool is in use");
    }

    [TestMethod]
    public void Uninstall_NonZeroExit_IsRemovedFalse()
    {
        using var packages = Packages("1.0.0");
        using var fs = new TempDirFixture();
        var (run, context) = Begin(packages.Path, fs.Path);
        var runner = new RecordingRunner { Result = new ToolProcessResult(1, string.Empty, "not installed") };

        var capture = Driver(run, context, runner).Uninstall(Reader(run, "tool.uninstall", $"toolPath: '{fs.Path}'"));

        capture.Value("removed").Should().Be(false);
    }

    [TestMethod]
    public void LaunchEnvironment_KeepsTheAllowListAndDotnetVariablesOnly()
    {
        var host = Path.Combine(Path.GetTempPath(), "dotnet-home", "dotnet");
        var variables = new Hashtable
        {
            ["PATH"] = "p",
            ["DOTNET_HOST_PATH"] = host,
            ["DOTNET_CLI_HOME"] = "h",
            ["MSBuildExtensionsPath"] = "m",
            ["VSTEST_HOST_DEBUG"] = "v",
            ["OPANET_ACCEPTANCE_PROCESS"] = "1",
        };

        var environment = ToolDriver.LaunchEnvironment(variables);

        environment.Keys.Should().BeEquivalentTo("PATH", "DOTNET_HOST_PATH", "DOTNET_CLI_HOME", "DOTNET_ROOT");
        environment["DOTNET_ROOT"].Should().Be(Path.GetDirectoryName(host));
    }

    private static TempDirFixture Packages(params string[] versions)
    {
        var packages = new TempDirFixture();
        foreach (var version in versions)
        {
            File.WriteAllText(Path.Combine(packages.Path, $"OpaNet.Cli.{version}.nupkg"), string.Empty);
        }

        return packages;
    }

    private static string Shim(string toolPath)
    {
        Directory.CreateDirectory(toolPath);
        var shim = Path.Combine(toolPath, OperatingSystem.IsWindows() ? "opanet.exe" : "opanet");
        File.WriteAllText(shim, string.Empty);
        return shim;
    }

    private static (AcceptanceRun Run, AcceptanceCase Case) Begin(string packagesDir, string fsRoot)
    {
        var run = new AcceptanceRun(AcceptanceRun.FindRepositoryRoot(AppContext.BaseDirectory), packagesDir, fsRoot);
        return (run, run.Begin(CaseKey.From(FakeActionRequest.For("case.begin", string.Empty, run))));
    }

    private static ToolDriver Driver(AcceptanceRun run, AcceptanceCase context, IToolProcessRunner runner) =>
        new(run, context, ServiceSeams.Default(), runner, Launch);

    private static StepReader Reader(AcceptanceRun run, string action, string yaml) =>
        StepReader.For(FakeActionRequest.For(action, yaml, run));

    private sealed class RecordingRunner : IToolProcessRunner
    {
        public List<ToolProcessSpec> Calls { get; } = [];

        public ToolProcessResult Result { get; set; } = new(0, string.Empty, string.Empty);

        // Returned in order before Result.
        public Queue<ToolProcessResult> Results { get; } = new();

        public ToolProcessResult Run(ToolProcessSpec spec, CancellationToken cancellation)
        {
            this.Calls.Add(spec);
            return this.Results.TryDequeue(out var next) ? next : this.Result;
        }
    }

    // Installs at once; an uninstall blocks until its token is cancelled, as a hung dotnet tool uninstall would.
    private sealed class StallingUninstallRunner : IToolProcessRunner, IDisposable
    {
        private readonly ManualResetEventSlim never = new();

        public bool SawCancellation { get; private set; }

        public ToolProcessResult Run(ToolProcessSpec spec, CancellationToken cancellation)
        {
            if (spec.Arguments[1] != "uninstall")
            {
                return new ToolProcessResult(0, string.Empty, string.Empty);
            }

            try
            {
                this.never.Wait(TimeSpan.FromMinutes(1), cancellation);
            }
            catch (OperationCanceledException)
            {
                this.SawCancellation = true;
            }

            return new ToolProcessResult(-1, string.Empty, string.Empty, Cancelled: true);
        }

        public void Dispose() => this.never.Dispose();
    }
}
