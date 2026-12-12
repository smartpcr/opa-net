// -----------------------------------------------------------------------
// <copyright file="packed-tool-driverSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.packed_tool_fuzz_and_repository_actions_h5;

using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>packed-tool-driver.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Packed Tool Fuzz
/// and Repository Actions H5", Stage 6.2 Packed Tool Driver). The real <c>tool.install</c> and <c>tool.run</c> handlers,
/// <c>ToolDriver</c> and the ci-only <c>ToolDriverIntegrationTests</c> run in-process through
/// <see cref="AcceptanceBinding"/>, loaded from <c>OpaNet.Acceptance.UnitTest</c>'s output folder. Where a scenario must
/// see every process the driver starts, the driver's runner is the real <c>ToolProcessRunner</c> behind
/// <see cref="RecordingToolRunner"/>, so each process still runs for real. The packages folder is a
/// <see cref="TempDirFixture"/> into which the scenario packs <c>src/OpaNet.Cli</c> from this build's output.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class PackedToolDriverSteps
{
    private const string FeatureTitle = "packed_tool_fuzz_and_repository_actions_h5_packed_tool_driver";
    private const string PackageId = "OpaNet.Cli";
    private const string PackagesVariable = "BDD_SUITE_OPTION_PACKAGES_DIR";
    private const string IntegrationTests = "OpaNet.Acceptance.UnitTest.ToolDriverIntegrationTests";
    private const string IntegrationMethod = "PackedTool_InstallsOffline_EvaluatesOnePlusOne_AndIsListedWithThePackedVersion";

    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(10);

    /// <summary>The <c>OpaNetActions</c> method behind each <c>tool.*</c> action this stage implements.</summary>
    private static readonly Dictionary<string, string> ToolHandlers = new(StringComparer.Ordinal)
    {
        ["tool.install"] = "ToolInstall",
        ["tool.run"] = "ToolRun",
    };

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static string BuildConfiguration { get; } =
        typeof(PackedToolDriverSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static readonly Regex DoneLine = new(@"^  -> done\. \(\d+\.\d{3}s\)$", RegexOptions.CultureInvariant);
    private static readonly Regex FeatureStep = new(@"^(?:Given|When|Then|And|But) .+$", RegexOptions.CultureInvariant);

    private readonly ScenarioContext scenarioContext;
    private readonly IReqnrollOutputHelper output;
    private readonly List<string> trace = [];
    private readonly Stopwatch stepWatch = new();
    private readonly List<IDisposable> disposables = [];
    private readonly List<Exception> failures = [];

    private object? run;
    private string? caseName;
    private string? packages;
    private string? packedVersion;
    private RecordingToolRunner? recorder;
    private object? installCapture;
    private object? runCapture;
    private Exception? integrationFailure;

    public PackedToolDriverSteps(ScenarioContext scenarioContext, IReqnrollOutputHelper output)
    {
        this.scenarioContext = scenarioContext;
        this.output = output;
    }

    // ---------------- step trace: printed as each step runs, then checked against the feature ----------------

    [BeforeScenario]
    public void TraceScenario() => this.Trace($"Scenario: {this.scenarioContext.ScenarioInfo.Title}");

    [BeforeStep]
    public void TraceStepStart()
    {
        var step = this.scenarioContext.StepContext.StepInfo;
        this.Trace($"  {step.StepInstance.Keyword.Trim()} {step.Text}");
        this.stepWatch.Restart();
    }

    [AfterStep]
    public void TraceStepEnd()
    {
        var seconds = this.stepWatch.Elapsed.TotalSeconds;
        var context = this.scenarioContext.StepContext;
        var error = context.StepError ?? this.scenarioContext.TestError;
        this.Trace(context.Status == ScenarioExecutionStatus.OK && error is null
            ? string.Create(CultureInfo.InvariantCulture, $"  -> done. ({seconds:0.000}s)")
            : string.Create(CultureInfo.InvariantCulture, $"  -> error: {FirstLine(error?.Message ?? context.Status.ToString())} ({seconds:0.000}s)"));
    }

    /// <summary>
    /// A passing scenario must have traced every step of its feature scenario, in order, each <c>-> done.</c>: an unbound,
    /// pending or skipped step prints no done line, so it cannot let the scenario through.
    /// </summary>
    [AfterScenario(Order = 0)]
    public void CheckTrace()
    {
        if (this.scenarioContext.TestError is not null)
        {
            return;
        }

        this.scenarioContext.ScenarioExecutionStatus.Should().Be(ScenarioExecutionStatus.OK);
        var title = this.scenarioContext.ScenarioInfo.Title;
        var expected = new List<string> { $"Scenario: {title}" };
        foreach (var step in FeatureSteps(title))
        {
            expected.Add($"  {step}");
            expected.Add("  -> done.");
        }

        this.trace.Select(l => DoneLine.IsMatch(l) ? "  -> done." : l).Should().Equal(
            expected,
            "the trace names every step of '{0}' in the feature's order, each '-> done. (<s.sss>s)':\n{1}",
            title,
            string.Join('\n', this.trace));
    }

    [AfterScenario]
    public void Cleanup()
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

        foreach (var disposable in this.disposables)
        {
            disposable.Dispose();
        }
    }

    // ---------------- shared: packages, run, case, recorded driver and case.end ----------------

    [Given("an AcceptanceRun whose PackagesDir is an empty TempDirFixture directory, with case {string} begun through {string}")]
    public void GivenAnEmptyPackagesDir(string name, string action)
    {
        this.packages = this.NewFixture();
        Directory.EnumerateFileSystemEntries(this.packages).Should().BeEmpty();
        this.BeginCase(name, action);
    }

    [Given("a packages directory holding the {string} package packed from this build's --no-build output")]
    public async Task GivenAPackedPackagesDir(string package)
    {
        package.Should().Be(PackageId);
        this.packages = this.NewFixture();
        var pack = await RunAsync(DotnetStartInfo(
            AcceptanceBinding.RepoRoot,
            ["pack", Path.Combine("src", PackageId, PackageId + ".csproj"), "--configuration", BuildConfiguration, "--no-build", "--output", this.packages]));
        this.output.WriteLine($"{pack.Command} -> {pack.ExitCode}");
        pack.ExitCode.Should().Be(0, pack.Describe());
        var nupkg = Directory.GetFiles(this.packages, "*.nupkg").Select(Path.GetFileName)
            .Should().ContainSingle(n => Regex.IsMatch(n!, "^" + Regex.Escape(PackageId) + @"\.\d.*\.nupkg$", RegexOptions.IgnoreCase)).Subject!;
        this.packedVersion = nupkg[(PackageId.Length + 1)..^".nupkg".Length];
        this.output.WriteLine($"packed {nupkg} into {this.packages}");
    }

    [Given("an AcceptanceRun whose PackagesDir is that directory, with case {string} begun through {string}")]
    public void GivenARunOverThePackagesDir(string name, string action) => this.BeginCase(name, action);

    [Then("{string} reports no leaks")]
    public void ThenCaseEndReportsNoLeaks(string action)
    {
        action.Should().Be("case.end");
        var end = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, string.Empty, this.run!, this.caseName!))!;
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", action, end);
        Strings(AcceptanceBinding.Call(end, "Value", "leaks")).Should().BeEmpty("case.end uninstalls every install and deletes the workspace");
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Count.Should().Be(0, "every begun case has ended");
    }

    // ---------------- Scenario: Missing packages fail fast ----------------

    [When("{string} runs through its OpaNetActions handler")]
    public void WhenTheHandlerRuns(string action) => this.failures.Add(this.Throws(() => this.Handler(action, string.Empty)));

    [When("{string} runs through a ToolDriver whose real process runner records every process it starts")]
    public void WhenTheDriverRuns(string action)
    {
        action.Should().Be("tool.install");
        this.failures.Add(this.Throws(() => this.DriverInstall()));
    }

    [Then("both fail with ActionException.Failed, not a skip, naming the PackagesDir directory and {string}")]
    public void ThenBothFail(string missing)
    {
        this.failures.Should().HaveCount(2);
        foreach (var failure in this.failures)
        {
            AcceptanceBinding.IsActionException(failure).Should().BeTrue(failure.ToString());
            AcceptanceBinding.Get(failure, "Reason").Should().Be(AcceptanceBinding.FailedReason, "a missing package is a failed step");
            AcceptanceBinding.Get(failure, "IsSkip").Should().Be(false, "HC-9: never a skip");
            failure.Message.Should().Contain("PackagesDir").And.Contain(this.packages).And.Contain(missing);
            this.output.WriteLine("tool.install failed: " + failure.Message);
        }
    }

    [Then("no dotnet process was started and the case has no workspace, nuget.config or tool folder")]
    public void ThenNothingStarted()
    {
        this.recorder!.Calls.Should().BeEmpty("the package is checked before any process starts");
        this.recorder.Started.Should().BeEmpty("the real runner started no process");
        AcceptanceBinding.Get(this.Case(), "Workspace").Should().BeNull("tool.install stopped before creating the workspace, its nuget.config or tools folder");
        Directory.EnumerateFileSystemEntries(this.packages!).Should().BeEmpty("nothing was written into the packages directory");
    }

    // ---------------- Scenario: Offline config contains only the local source ----------------

    [When("the driver generates {string} while {string} runs through a ToolDriver whose real process runner records every process it starts")]
    public void WhenTheDriverGeneratesTheConfig(string file, string action)
    {
        file.Should().Be("nuget.config");
        action.Should().Be("tool.install");
        this.installCapture = this.DriverInstall();
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", action, this.installCapture);
    }

    [Then("the one recorded process is {string} whose {string} is that directory and whose {string} is the generated file")]
    public void ThenTheRecordedInstall(string command, string sourceOption, string configOption)
    {
        var install = this.recorder!.Calls.Should().ContainSingle().Subject;
        IsDotnet(install.FileName).Should().BeTrue(install.FileName);
        string.Join(' ', install.Arguments.Take(3)).Should().Be(command["dotnet ".Length..]);
        SamePath(OptionValue(install.Arguments, sourceOption), this.packages!).Should().BeTrue("--add-source is the packages directory");
        var config = OptionValue(install.Arguments, configOption);
        Path.GetFileName(config).Should().Be("nuget.config");
        File.Exists(config).Should().BeTrue();
        SamePath(Path.GetDirectoryName(Path.GetDirectoryName(config))!, (string)AcceptanceBinding.Get(this.Case(), "Workspace")!)
            .Should().BeTrue("the config is generated in the case workspace");
    }

    [Then("the generated file's packageSources is a clear element followed by exactly one source whose value is that directory")]
    public void ThenTheConfigHasOneSource()
    {
        var root = XDocument.Load(this.GeneratedConfig()).Root!;
        root.Name.LocalName.Should().Be("configuration");
        root.Elements().Select(e => e.Name.LocalName).Should().Equal("packageSources");
        var sources = root.Element("packageSources")!.Elements().ToList();
        sources.Select(e => e.Name.LocalName).Should().Equal("clear", "add");
        SamePath(sources[1].Attribute("value")!.Value, this.packages!).Should().BeTrue();
    }

    [Then("{string} over the generated file lists exactly that one enabled source")]
    public async Task ThenNuGetListsOneSource(string command)
    {
        command.Should().Be("dotnet nuget list source --configfile");
        var sources = await ListSourcesAsync(this.NewFixture(), ["--configfile", this.GeneratedConfig()]);
        sources.Should().ContainSingle().Which.Should().Match<(bool Enabled, string Source)>(s => s.Enabled && SamePath(s.Source, this.packages!));
    }

    [Then("next to a decoy parent nuget.config adding {string}, {string} lists only that directory, so the clear drops every other source")]
    public async Task ThenTheClearDropsOtherSources(string decoyKey, string command)
    {
        command.Should().Be("dotnet nuget list source");
        var parent = this.NewFixture();
        var decoy = Directory.CreateDirectory(Path.Combine(parent, decoyKey)).FullName;
        new XDocument(new XElement(
            "configuration",
            new XElement("packageSources", new XElement("add", new XAttribute("key", decoyKey), new XAttribute("value", decoy))))).Save(Path.Combine(parent, "nuget.config"));
        var control = Directory.CreateDirectory(Path.Combine(parent, "control")).FullName;
        var child = Directory.CreateDirectory(Path.Combine(parent, "child")).FullName;
        File.Copy(this.GeneratedConfig(), Path.Combine(child, "nuget.config"));

        (await ListSourcesAsync(control, [])).Should().Contain(s => SamePath(s.Source, decoy), "without the generated config NuGet sees the decoy, so the probe is live");
        (await ListSourcesAsync(child, [])).Should().ContainSingle().Which.Should().Match<(bool Enabled, string Source)>(
            s => s.Enabled && SamePath(s.Source, this.packages!), "<clear /> drops the decoy, user and machine sources");
    }

    [Then("the {string} capture has exitCode 0, installed from that source alone")]
    public void ThenTheInstallSucceeded(string action)
    {
        action.Should().Be("tool.install");
        AcceptanceBinding.Call(this.installCapture!, "Value", "exitCode").Should().Be(0L);
        AcceptanceBinding.Call(this.installCapture!, "Value", "version").Should().Be(this.packedVersion);
        var toolPath = (string)AcceptanceBinding.Call(this.installCapture!, "Value", "toolPath")!;
        File.Exists(Shim(toolPath)).Should().BeTrue("dotnet tool install put the opanet shim into {0}", toolPath);
    }

    // ---------------- Scenario: Packed tool installs and runs offline ----------------

    [When("the ci-only ToolDriverIntegrationTests runs in-process from the built {string} assembly with BDD_SUITE_OPTION_PACKAGES_DIR at that directory")]
    public async Task WhenTheIntegrationTestRuns(string assembly)
    {
        assembly.Should().Be(AcceptanceBinding.HostAssemblyName);
        var type = AcceptanceBinding.Host.GetType(IntegrationTests, throwOnError: true)!;
        type.GetCustomAttributesData().Should().Contain(
            a => a.AttributeType.Name == "TestCategoryAttribute" && Equals(a.ConstructorArguments[0].Value, "ci-only"),
            "the class is ci-only, so only acceptance-process runs it on CI");
        var method = type.GetMethod(IntegrationMethod) ?? throw new InvalidOperationException($"{IntegrationTests}.{IntegrationMethod} is missing.");
        method.GetCustomAttributesData().Should().Contain(a => a.AttributeType.Name == "TestMethodAttribute");

        var previous = Environment.GetEnvironmentVariable(PackagesVariable);
        Environment.SetEnvironmentVariable(PackagesVariable, this.packages);
        try
        {
            await (Task)method.Invoke(Activator.CreateInstance(type), null)!;
        }
        catch (Exception e)
        {
            this.integrationFailure = e is TargetInvocationException { InnerException: { } inner } ? inner : e;
        }
        finally
        {
            Environment.SetEnvironmentVariable(PackagesVariable, previous);
        }
    }

    [When("{string} then {string} with args {string} run through a ToolDriver whose real process runner records every process it starts")]
    public void WhenInstallThenRun(string install, string runAction, string args)
    {
        install.Should().Be("tool.install");
        runAction.Should().Be("tool.run");
        this.installCapture = this.DriverInstall();
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", install, this.installCapture);
        var yaml = $"args: [{string.Join(", ", args.Split('|').Select(AcceptanceBinding.Quote))}]";
        this.runCapture = AcceptanceBinding.Call(this.Driver(), "Run", this.Reader(runAction, yaml));
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", runAction, this.runCapture!);
        this.output.WriteLine($"tool.run stdout: {AcceptanceBinding.Call(this.runCapture!, "Value", "stdout")}");
    }

    [Then("ToolDriverIntegrationTests passed")]
    public void ThenTheIntegrationTestPassed() =>
        this.integrationFailure.Should().BeNull("{0}.{1} passes over the packed folder: {2}", IntegrationTests, IntegrationMethod, this.integrationFailure);

    [Then("the {string} capture has exitCode 0 and the version of the {string} in that directory")]
    public void ThenTheInstallHasThePackedVersion(string action, string nupkg)
    {
        action.Should().Be("tool.install");
        nupkg.Should().Be(PackageId + ".<version>.nupkg");
        AcceptanceBinding.Call(this.installCapture!, "Value", "exitCode").Should().Be(0L);
        AcceptanceBinding.Call(this.installCapture!, "Value", "version").Should().Be(this.packedVersion);
        File.Exists(Path.Combine(this.packages!, $"{PackageId}.{this.packedVersion}.nupkg")).Should().BeTrue();
    }

    [Then("the {string} capture has exitCode 0 and its json {string} is {int}")]
    public void ThenTheRunEvaluates(string action, string path, int value)
    {
        action.Should().Be("tool.run");
        path.Should().Be("result[0].expressions[0].value");
        AcceptanceBinding.Call(this.runCapture!, "Value", "exitCode").Should().Be(0L, "stderr: {0}", AcceptanceBinding.Call(this.runCapture!, "Value", "stderr"));
        var json = AcceptanceBinding.Call(this.runCapture!, "Value", "json");
        json.Should().NotBeNull("stdout is one JSON document");
        var result = ((IList)AcceptanceBinding.Call(json!, "Value", "result")!)[0]!;
        var expression = ((IList)AcceptanceBinding.Call(result, "Value", "expressions")!)[0]!;
        AcceptanceBinding.Call(expression, "Value", "value").Should().Be((long)value);
    }

    [Then("{string} lists {string} with that version and the command {string}")]
    public async Task ThenToolListShowsTheVersion(string command, string id, string name)
    {
        command.Should().Be("dotnet tool list --tool-path <toolPath>");
        var toolPath = (string)AcceptanceBinding.Call(this.installCapture!, "Value", "toolPath")!;
        var list = await RunAsync(DotnetStartInfo(this.NewFixture(), ["tool", "list", "--tool-path", toolPath]));
        list.ExitCode.Should().Be(0, list.Describe());
        this.output.WriteLine(list.Stdout);
        list.Stdout.Should().MatchRegex($@"(?im)^{Regex.Escape(id)}\s+{Regex.Escape(this.packedVersion!)}\s+{Regex.Escape(name)}\s*$");
    }

    [Then("no recorded process ran {string} or {string}")]
    public void ThenNoVersionCommand(string versionFlag, string versionVerb)
    {
        versionFlag.Should().Be("opanet --version");
        versionVerb.Should().Be("opanet version");
        var tools = this.recorder!.Calls.Where(c => Path.GetFileNameWithoutExtension(c.FileName) == "opanet").ToList();
        tools.Should().ContainSingle("tool.run started the installed shim once").Which.Arguments.Should().Equal("eval", "1 + 1", "--format", "json");
        foreach (var call in tools)
        {
            call.Arguments.Should().NotContain("--version", "D-43 (c)").And.NotContain("version", "D-43 (c)");
        }

        // Every other process is dotnet itself (tool install/uninstall), whose own --version selects the package version.
        this.recorder.Calls.Except(tools).Should().OnlyContain(c => IsDotnet(c.FileName) && c.Arguments[0] == "tool");
        this.recorder.Started.Should().HaveCount(this.recorder.Calls.Count, "every recorded process was really started");
    }

    [Then("{string} reports no leaks and the tool path no longer holds the {string} shim")]
    public void ThenCaseEndUninstalls(string action, string shim)
    {
        shim.Should().Be("opanet");
        var toolPath = (string)AcceptanceBinding.Call(this.installCapture!, "Value", "toolPath")!;
        File.Exists(Shim(toolPath)).Should().BeTrue("the tool is installed until case.end");
        this.ThenCaseEndReportsNoLeaks(action);
        this.recorder!.Calls.Should().Contain(
            c => IsDotnet(c.FileName) && c.Arguments.Take(3).SequenceEqual(new[] { "tool", "uninstall", PackageId }) && SamePath(OptionValue(c.Arguments, "--tool-path"), toolPath),
            "case.end uninstalls the case's install");
        File.Exists(Shim(toolPath)).Should().BeFalse();
    }

    // ---------------- helpers ----------------

    private static IEnumerable<string?> Strings(object? list) => ((IEnumerable)list!).Cast<object?>().Select(item => item?.ToString());

    private static string Shim(string toolPath) => Path.Combine(toolPath, OperatingSystem.IsWindows() ? "opanet.exe" : "opanet");

    private static string FirstLine(string text) => text.Split('\n')[0].TrimEnd('\r');

    /// <summary>"Keyword text" of every step of the scenario <paramref name="title"/>, read from the committed feature.</summary>
    private static List<string> FeatureSteps(string title)
    {
        var path = Path.Combine(AcceptanceBinding.RepoRoot, "tests", "Features", "harness-IMPLEMENT-E2E-USING-", "packed-tool-fuzz-and-repository-actions-h5", "packed-tool-driver.feature");
        var lines = File.ReadAllLines(path).Select(l => l.Trim()).ToList();
        var start = lines.IndexOf($"Scenario: {title}");
        start.Should().BeGreaterThanOrEqualTo(0, "the feature has the scenario '{0}'", title);
        var steps = lines.Skip(start + 1)
            .TakeWhile(l => !l.StartsWith("Scenario", StringComparison.Ordinal) && !l.StartsWith('@'))
            .Where(l => FeatureStep.IsMatch(l))
            .ToList();
        steps.Should().NotBeEmpty("the scenario '{0}' has steps", title);
        return steps;
    }

    private static bool IsDotnet(string fileName) => Path.GetFileNameWithoutExtension(fileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase);

    private static string OptionValue(IReadOnlyList<string> args, string option)
    {
        var index = args.ToList().IndexOf(option);
        index.Should().BeGreaterThanOrEqualTo(0, "{0} is passed", option);
        return args[index + 1];
    }

    private static bool SamePath(string left, string right) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)),
            PathComparison);

    // `dotnet nuget list source --format short`: one "<flags> <source>" line per source, E for enabled, D for disabled.
    private static async Task<List<(bool Enabled, string Source)>> ListSourcesAsync(string directory, IEnumerable<string> extra)
    {
        var list = await RunAsync(DotnetStartInfo(directory, ["nuget", "list", "source", "--format", "short", .. extra]));
        list.ExitCode.Should().Be(0, list.Describe());
        return [.. list.Stdout.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')
            .Select(line => Regex.Match(line.Trim(), @"^(?<flags>[A-Z]+)\s+(?<source>.+)$"))
            .Where(match => match.Success)
            .Select(match => (match.Groups["flags"].Value.Contains('E', StringComparison.Ordinal), match.Groups["source"].Value.Trim()))];
    }

    private static ProcessStartInfo DotnetStartInfo(string directory, IEnumerable<string> args)
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        var dotnet = !string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet";
        var info = new ProcessStartInfo(dotnet)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        foreach (var name in info.Environment.Keys.Where(k => k.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase)
                     || k.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase) || k.Equals("OpaNetRunE2E", StringComparison.OrdinalIgnoreCase)
                     || k.Equals("OPANET_ACCEPTANCE_PROCESS", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            info.Environment.Remove(name);
        }

        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        info.Environment["DOTNET_NOLOGO"] = "1";
        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        return info;
    }

    private static async Task<ProcessRun> RunAsync(ProcessStartInfo info)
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

    private void Trace(string line)
    {
        this.trace.Add(line);
        this.output.WriteLine(line);
    }

    private string NewFixture()
    {
        var fixture = new TempDirFixture();
        this.disposables.Add(fixture);
        return fixture.Path;
    }

    private void BeginCase(string name, string action)
    {
        action.Should().Be("case.begin");
        var fsRoot = AcceptanceBinding.FsRootVariable;
        var options = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [(string)AcceptanceBinding.Constant("OpaNet.Acceptance.OpaNetExtension", "PackagesDirOption")!] = this.packages!,
        };
        this.run = AcceptanceBinding.CallStatic(
            "OpaNet.Acceptance.Hosting.AcceptanceRun",
            "Start",
            options,
            (Func<string, string?>)(variable => variable == fsRoot ? Environment.GetEnvironmentVariable(variable) : null),
            AcceptanceBinding.RepoRoot)!;
        SamePath((string)AcceptanceBinding.Get(this.run, "PackagesDir")!, this.packages!).Should().BeTrue("AcceptanceRun.PackagesDir is the scenario's directory");
        this.caseName = name;
        var begun = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, string.Empty, this.run, name))!;
        AcceptanceBinding.Call(begun, "Value", "case").Should().Be($"fake/{name}");
    }

    private object Case() => AcceptanceBinding.Call(this.run!, "For", AcceptanceBinding.FakeRequest("tool.install", string.Empty, this.run, this.caseName!))!;

    private object Reader(string action, string yaml) =>
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.StepReader", "For", AcceptanceBinding.FakeRequest(action, yaml, this.run, this.caseName!))!;

    private object? Handler(string action, string yaml)
    {
        ((IEnumerable<string>)AcceptanceBinding.Type("OpaNet.Acceptance.OpaNetActions").GetProperty("Implemented")!.GetValue(null)!)
            .Should().Contain(action, "{0} is implemented, not a stub", action);
        return AcceptanceBinding.CallStatic("OpaNet.Acceptance.OpaNetActions", ToolHandlers[action], AcceptanceBinding.FakeRequest(action, yaml, this.run, this.caseName!));
    }

    // The ToolDriver tool.install builds, over the real ToolProcessRunner behind the recording proxy.
    private object Driver()
    {
        if (this.recorder is null)
        {
            var started = new List<int>();
            var inner = AcceptanceBinding.New("OpaNet.Acceptance.Drivers.ToolProcessRunner", (Action<int>)(pid => { lock (started) { started.Add(pid); } }));
            this.recorder = (RecordingToolRunner)DispatchProxy.Create(AcceptanceBinding.Type("OpaNet.Acceptance.Drivers.IToolProcessRunner"), typeof(RecordingToolRunner));
            this.recorder.Inner = inner;
            this.recorder.Started = started;
        }

        var seams = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.ServiceSeams", "Default")!;
        return AcceptanceBinding.New("OpaNet.Acceptance.Drivers.ToolDriver", this.run, this.Case(), seams, this.recorder);
    }

    private object DriverInstall() => AcceptanceBinding.Call(this.Driver(), "Install", this.Reader("tool.install", string.Empty))!;

    private string GeneratedConfig() => OptionValue(this.recorder!.Calls.First(c => IsDotnet(c.FileName)).Arguments, "--configfile");

    private Exception Throws(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            return e;
        }

        throw new InvalidOperationException("tool.install succeeded over an empty packages directory.");
    }

    private sealed record ProcessRun(string Command, int ExitCode, string Stdout, string Stderr)
    {
        public string Describe() => $"{this.Command} exited {this.ExitCode}\nstdout:\n{this.Stdout}\nstderr:\n{this.Stderr}";
    }

    /// <summary>One process the driver asked the runner to start.</summary>
    public sealed record RecordedProcess(string FileName, IReadOnlyList<string> Arguments);

    /// <summary>
    /// An <c>IToolProcessRunner</c> (from the binding's load context) that records each spec and forwards it to the real
    /// <c>ToolProcessRunner</c>, whose start callback fills <see cref="Started"/>.
    /// </summary>
    public class RecordingToolRunner : DispatchProxy
    {
        public object Inner { get; set; } = null!;

        public List<int> Started { get; set; } = [];

        public List<RecordedProcess> Calls { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            targetMethod!.Name.Should().Be("Run");
            var spec = args![0]!;
            lock (this.Calls)
            {
                this.Calls.Add(new RecordedProcess((string)AcceptanceBinding.Get(spec, "FileName")!, [.. (IEnumerable<string>)AcceptanceBinding.Get(spec, "Arguments")!]));
            }

            return AcceptanceBinding.Call(this.Inner, "Run", args);
        }
    }
}
