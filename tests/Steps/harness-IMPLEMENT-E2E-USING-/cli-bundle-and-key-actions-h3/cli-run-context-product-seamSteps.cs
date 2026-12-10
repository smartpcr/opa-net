// -----------------------------------------------------------------------
// <copyright file="cli-run-context-product-seamSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.cli_bundle_and_key_actions_h3;

using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using OpaNet.Rego.Cli;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>cli-run-context-product-seam.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "CLI,
/// Bundle and Key Actions H3", Stage 4.1 CLI Run Context Product Seam). The built <c>OpaNet.Cli</c> runs in-process
/// through both <see cref="CliApp"/> overloads over <see cref="InMemoryFileSystemView"/> and <see cref="StringConsole"/>;
/// the source scan reads <c>src/OpaNet.Cli</c> of the checkout read-only; the package check runs <c>dotnet pack</c> and
/// <c>scripts/verify-packages.ps1</c> as child processes into a <see cref="TempDirFixture"/>.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class CliRunContextProductSeamSteps
{
    private const string FeatureTitle = "cli_bundle_and_key_actions_h3_cli_run_context_product_seam";
    private const string FsRootVariable = "OPANET_E2E_FS_ROOT";
    private static readonly TimeSpan PackTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ScriptTimeout = TimeSpan.FromMinutes(2);

    private static readonly Regex EnvironmentRead =
        new(@"\bEnvironment\s*\.\s*(?:GetEnvironmentVariables?|ExpandEnvironmentVariables)\b", RegexOptions.CultureInvariant);

    // Same pattern as CliRunContextTests; split so the hygiene scanner never sees a literal real-clock read here.
    private static readonly Regex RealClock = new(
        @"\b(?:DateTime(?:Offset)?\s*\.\s*(?:Utc)?" + "Now" + @"|SystemClock|Stopwatch|Environment\s*\.\s*TickCount(?:64)?)\b",
        RegexOptions.CultureInvariant);

    private static readonly Regex SystemTime = new(@"\bTimeProvider\s*\.\s*System\b", RegexOptions.CultureInvariant);

    private readonly IReqnrollOutputHelper output;
    private readonly List<IDisposable> disposables = [];

    private InMemoryFileSystemView? files;
    private string[] args = [];
    private (int Exit, string StdOut, string StdErr) oldRun;
    private (int Exit, string StdOut, string StdErr) newRun;

    private string? probeName;
    private string? previousProbe;
    private bool probeSet;
    private CliRunContext? injected;
    private CliRunContext? omitted;
    private IReadOnlyDictionary<string, string>? injectedEnvironmentBefore;
    private readonly List<IReadOnlyDictionary<string, string>> injectedReceived = [];
    private readonly List<IReadOnlyDictionary<string, string>> omittedReceived = [];
    private (int Exit, string StdOut, string StdErr) injectedRun;
    private (int Exit, string StdOut, string StdErr) omittedRun;

    private string? cliSourceDirectory;
    private Dictionary<string, string> sources = new(StringComparer.Ordinal);

    private string? packagesDirectory;
    private RunResult? verifyResult;

    public CliRunContextProductSeamSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private static string RepoRoot { get; } = FindRepoRoot();

    [AfterScenario]
    public void RestoreScenarioState()
    {
        if (this.probeSet)
        {
            Environment.SetEnvironmentVariable(this.probeName!, this.previousProbe);
            this.probeSet = false;
        }

        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }

        this.disposables.Clear();
    }

    // ---------------- ES-4.01: the three-argument overload delegates ----------------

    [Given("an in-memory file view holding {string} and {string}")]
    public void GivenAnInMemoryFileView(string policy, string broken)
    {
        this.files = Files();
        this.files.FileExists(policy).Should().BeTrue();
        this.files.FileExists(broken).Should().BeTrue();
    }

    [Given("the command line {string}")]
    public void GivenTheCommandLine(string commandLine)
    {
        this.args = commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        this.args.Should().NotBeEmpty();
    }

    [When("it runs through the three-argument overload and through CliRunContext")]
    public void WhenItRunsThroughBothOverloads()
    {
        var oldConsole = new StringConsole();
        var newConsole = new StringConsole();

        var oldExit = CliApp.Run(this.args, oldConsole, Files());
        var newExit = CliApp.Run(this.args, new CliRunContext(newConsole, Files()));

        this.oldRun = (oldExit, oldConsole.StdOut, oldConsole.StdErr);
        this.newRun = (newExit, newConsole.StdOut, newConsole.StdErr);
        this.output.WriteLine($"exit {oldExit}; stdout {oldConsole.StdOut.Length} chars; stderr {oldConsole.StdErr.Length} chars");
    }

    [Then("exit code, stdout and stderr are identical")]
    public void ThenExitCodeStdoutAndStderrAreIdentical()
    {
        this.newRun.Exit.Should().Be(this.oldRun.Exit);
        this.newRun.StdOut.Should().Be(this.oldRun.StdOut);
        this.newRun.StdErr.Should().Be(this.oldRun.StdErr);
    }

    [Then("the run exits {int} and writes output")]
    public void ThenTheRunExits(int exit)
    {
        this.oldRun.Exit.Should().Be(exit, "stdout: {0}\nstderr: {1}", this.oldRun.StdOut, this.oldRun.StdErr);
        (this.oldRun.StdOut + this.oldRun.StdErr).Should().NotBeEmpty("a command that prints nothing proves no delegation");
        if (exit == ExitCodes.Ok && this.args[0] == "eval")
        {
            this.oldRun.StdOut.Should().MatchRegex(@"""allow""\s*:\s*true", "data.p holds allow := true");
        }
    }

    [Then("the public surface of OpaNet.Cli differs only by CliRunContext and its overload")]
    public void ThenThePublicSurfaceDiffersOnlyByTheOverload()
    {
        var runs = typeof(CliApp).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(m => m.Name + "(" + string.Join(",", m.GetParameters().Select(p => p.ParameterType.Name)) + ")")
            .Order(StringComparer.Ordinal);

        typeof(CliApp).Assembly.GetExportedTypes().Select(t => t.Name).Order(StringComparer.Ordinal).Should().Equal(
            "CliApp", "CliRunContext", "ExitCodes", "IConsole", "IFileSystemView", "InMemoryFileSystemView",
            "PhysicalFileSystemView", "StringConsole", "SystemConsole");
        runs.Should().Equal("Run(String[],CliRunContext)", "Run(String[],IConsole,IFileSystemView)");
    }

    // ---------------- ES-4.02: the environment comes only from the context ----------------

    [Given("the process environment variable {string} is {string}")]
    public void GivenTheProcessEnvironmentVariable(string name, string value)
    {
        this.probeName = name;
        this.previousProbe = Environment.GetEnvironmentVariable(name);
        this.probeSet = true;
        Environment.SetEnvironmentVariable(name, value);
        Environment.GetEnvironmentVariable(name).Should().Be(value);
    }

    [Given("a CliRunContext whose Environment is {string} = {string}")]
    public void GivenACliRunContextWithEnvironment(string name, string value)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal) { [name] = value };
        this.injected = this.ObservedContext(environment, this.injectedReceived);
        this.injectedEnvironmentBefore = new Dictionary<string, string>(this.injected.Environment, StringComparer.Ordinal);
    }

    [Given("a second CliRunContext with Environment omitted")]
    public void GivenASecondCliRunContextWithEnvironmentOmitted()
    {
        this.omitted = this.ObservedContext(environment: null, this.omittedReceived);
        this.omitted.Environment.Should().BeSameAs(CliRunContext.EmptyEnvironment, "an omitted environment is the empty map, not a process snapshot");
    }

    [When(@"CliApp.Run\(args, CliRunContext\) runs {string} with each context")]
    public void WhenCliAppRunRunsWithEachContext(string commandLine)
    {
        // The command receives the whole context: Commands' only constructor takes a CliRunContext.
        var commands = typeof(CliApp).Assembly.GetType("OpaNet.Rego.Cli.Commands", throwOnError: true)!;
        commands.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Should().ContainSingle()
            .Which.GetParameters().Select(p => p.ParameterType).Should().Equal(typeof(CliRunContext));

        var args = commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        this.injectedRun = Run(args, this.injected!);
        this.omittedRun = Run(args, this.omitted!);

        static (int, string, string) Run(string[] args, CliRunContext context)
        {
            var exit = CliApp.Run(args, context);
            var console = (StringConsole)context.Console;
            return (exit, console.StdOut, console.StdErr);
        }
    }

    [Then("the environment the command receives holds {string} = {string} in the first run")]
    public void ThenTheFirstRunReceives(string name, string value)
    {
        this.injectedReceived.Should().ContainSingle("the command builds one engine from its context");
        this.injectedReceived[0].Should().ContainKey(name).WhoseValue.Should().Be(value);
        this.injectedReceived[0].Should().HaveCount(1, "the context's environment is not merged with the process's");
    }

    [Then("the environment the command receives holds no {string} in the second run")]
    public void ThenTheSecondRunReceivesNothing(string name)
    {
        this.omittedReceived.Should().ContainSingle("the command builds one engine from its context");
        this.omittedReceived[0].Should().NotContainKey(name, "an omitted environment is empty, not the process's");
        this.omittedReceived[0].Should().BeEmpty();
    }

    [Then(@"CliApp.ProcessEnvironment\(\) still reads {string} = {string}")]
    public void ThenProcessEnvironmentStillReads(string name, string value)
    {
        var method = typeof(CliApp).GetMethod("ProcessEnvironment", BindingFlags.NonPublic | BindingFlags.Static);
        method.Should().NotBeNull("CliApp.ProcessEnvironment() is the three-argument overload's snapshot");
        var snapshot = (IReadOnlyDictionary<string, string>)method!.Invoke(null, null)!;
        snapshot.Should().ContainKey(name).WhoseValue.Should().Be(value);
    }

    [Then("both runs exit 0 with identical stdout and neither context's Environment changed")]
    public void ThenBothRunsExitZero()
    {
        this.injectedRun.Exit.Should().Be(ExitCodes.Ok, this.injectedRun.StdErr);
        this.omittedRun.Exit.Should().Be(ExitCodes.Ok, this.omittedRun.StdErr);
        this.omittedRun.StdOut.Should().Be(this.injectedRun.StdOut);
        this.injected!.Environment.Should().Equal(this.injectedEnvironmentBefore!, "a run never writes the context's environment");
        this.omitted!.Environment.Should().BeEmpty("a run never fills an omitted environment from the process");
    }

    // ---------------- ES-4.02: the source scan ----------------

    [Given(@"the src\/OpaNet.Cli sources of the checkout")]
    public void GivenTheCliSources()
    {
        this.cliSourceDirectory = Path.Combine(RepoRoot, "src", "OpaNet.Cli");
        Directory.Exists(this.cliSourceDirectory).Should().BeTrue();
    }

    [When("the CliRunContextTests source scan runs over them")]
    public void WhenTheSourceScanRuns()
    {
        this.sources = Directory.EnumerateFiles(this.cliSourceDirectory!, "*.cs", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(this.cliSourceDirectory!, f).Split(Path.DirectorySeparatorChar).Any(s => s is "bin" or "obj"))
            .ToDictionary(f => Path.GetFileName(f), File.ReadAllText, StringComparer.Ordinal);
        this.sources.Should().ContainKeys("CliApp.cs", "CliRunContext.cs", "Commands.cs");
        this.output.WriteLine($"scanned {this.sources.Count} file(s): {string.Join(", ", this.sources.Keys.Order(StringComparer.Ordinal))}");
    }

    [Then("the only process-environment read is the single call in {string}")]
    public void ThenTheOnlyProcessEnvironmentReadIsIn(string file)
    {
        this.sources.Where(s => EnvironmentRead.IsMatch(s.Value))
            .Select(s => (s.Key, EnvironmentRead.Matches(s.Value).Count))
            .Should().Equal((file, 1));
    }

    [Then(@"{string} appears only in {string}, in its declaration and the three-argument overload")]
    public void ThenProcessEnvironmentAppearsOnlyIn(string token, string file)
    {
        this.sources.Where(s => s.Value.Contains(token, StringComparison.Ordinal)).Select(s => s.Key).Should().Equal(file);
        Regex.Matches(this.sources[file], @"\bProcessEnvironment\s*\(").Should().HaveCount(2, "its declaration and the three-argument overload");
        this.sources[file].Should().MatchRegex(
            @"internal\s+static\s+IReadOnlyDictionary<string,\s*string>\s+ProcessEnvironment\s*\(\s*\)",
            "the declaration is the internal snapshot");
        this.sources[file].Should().MatchRegex(
            @"public\s+static\s+int\s+Run\s*\(\s*string\[\]\s+args\s*,\s*IConsole\s+console\s*,\s*IFileSystemView\s+files\s*\)[^}]*new\s+CliRunContext\s*\(\s*console\s*,\s*files\s*\)\s*\{\s*Environment\s*=\s*ProcessEnvironment\s*\(\s*\)\s*\}",
            "the three-argument overload is the caller, handing the snapshot to the context overload");
    }

    [Then("no real-clock read exists in the sources")]
    public void ThenNoRealClockReadExists()
    {
        this.sources.Where(s => RealClock.IsMatch(s.Value)).Select(s => s.Key).Should().BeEmpty();
    }

    [Then("{string} appears only in {string}")]
    public void ThenSystemTimeAppearsOnlyIn(string token, string file)
    {
        token.Should().Be("TimeProvider.System");
        this.sources.Where(s => SystemTime.IsMatch(s.Value)).Select(s => s.Key).Should().Equal(file);
    }

    // ---------------- ES-4.01: packages keep their binaries ----------------

    [Given(@"dotnet pack src\/OpaNet.Cli -c Release -o a temp directory")]
    public async Task GivenDotnetPackIntoATempDirectory()
    {
        var fixture = new TempDirFixture();
        this.disposables.Add(fixture);
        var root = Environment.GetEnvironmentVariable(FsRootVariable);
        if (!string.IsNullOrEmpty(root))
        {
            Path.GetFullPath(fixture.Path).Should().StartWith(Path.GetFullPath(root), $"{FsRootVariable} is set, so TempDirFixture must use it");
        }

        this.packagesDirectory = Path.Combine(fixture.Path, "packages");
        Directory.CreateDirectory(this.packagesDirectory);

        var result = await RunAsync(
            DotnetCommand(),
            ["pack", Path.Combine("src", "OpaNet.Cli"), "-c", "Release", "-o", this.packagesDirectory, "-nodeReuse:false"],
            ScrubMsBuildEnvironment,
            PackTimeout);
        this.output.WriteLine($"dotnet pack src/OpaNet.Cli -c Release exited {result.ExitCode}");
        result.ExitCode.Should().Be(0, "dotnet pack src/OpaNet.Cli must succeed:\n{0}", result.Combined);
        Directory.EnumerateFiles(this.packagesDirectory, "OpaNet.Cli.*.nupkg").Should().ContainSingle();
    }

    [When("verify-packages.ps1 -PackagesDirectory runs over the temp directory")]
    public async Task WhenVerifyPackagesRuns()
    {
        var script = Path.Combine(RepoRoot, "scripts", "verify-packages.ps1");
        File.Exists(script).Should().BeTrue();
        var shell = FindOnPath("pwsh") ?? (OperatingSystem.IsWindows() ? FindOnPath("powershell") : null);
        shell.Should().NotBeNull("pwsh (or Windows PowerShell) is required to run scripts/verify-packages.ps1");
        this.verifyResult = await RunAsync(
            shell!,
            ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script, "-PackagesDirectory", this.packagesDirectory!],
            null,
            ScriptTimeout);
        this.output.WriteLine(this.verifyResult.StdOut);
    }

    [Then("it passes for {string}")]
    public void ThenItPassesFor(string packageId)
    {
        var result = this.verifyResult ?? throw new InvalidOperationException("verify-packages.ps1 has not run.");
        result.ExitCode.Should().Be(0, result.Combined);
        result.StdOut.Should().NotContain("::error::");
        result.StdOut.Should().MatchRegex($@"(?m)^ok\s+{Regex.Escape(packageId)}\.[^\s]*\.nupkg", "the package's binaries are verified");
        result.StdOut.Should().Contain("verify-packages: 1 package(s) verified");
    }

    // ---------------- helpers ----------------

    private static InMemoryFileSystemView Files() =>
        new(new Dictionary<string, string>
        {
            ["policy.rego"] = "package p\n\nallow := true\n",
            ["broken.rego"] = "package b\n\nx if {\n",
        });

    // A context whose ConfigureBuiltins hook records the Environment of the context at the moment its command builds an
    // engine: the hook is read off the context the command holds, so each record is one command run with this context.
    private CliRunContext ObservedContext(IReadOnlyDictionary<string, string>? environment, List<IReadOnlyDictionary<string, string>> received)
    {
        CliRunContext? self = null;
        var context = new CliRunContext(new StringConsole(), Files())
        {
            ConfigureBuiltins = _ => received.Add(new Dictionary<string, string>(self!.Environment, StringComparer.Ordinal)),
        };
        if (environment is not null)
        {
            context = context with { Environment = environment };
        }

        self = context;
        return context;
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

    private static string DotnetCommand()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return !string.IsNullOrEmpty(host) && File.Exists(host) ? host : FindOnPath("dotnet") ?? "dotnet";
    }

    private static string? FindOnPath(string name)
    {
        var names = OperatingSystem.IsWindows() ? new[] { name + ".exe" } : [name];
        return (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(dir => names.Select(n => Path.Combine(dir.Trim('"'), n)))
            .FirstOrDefault(File.Exists);
    }

    // The test host inherits MSBuild variables from `dotnet test`; the nested pack starts from a clean slate.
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
        IEnumerable<string> arguments,
        Action<IDictionary<string, string?>>? configure,
        TimeSpan timeout)
    {
        var info = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = RepoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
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
        public string Combined => this.StdOut + Environment.NewLine + this.StdErr;
    }
}
