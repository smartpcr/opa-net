// -----------------------------------------------------------------------
// <copyright file="differential-fuzz-scriptSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.packed_tool_fuzz_and_repository_actions_h5;

using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>differential-fuzz-script.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Packed Tool
/// Fuzz and Repository Actions H5", Stage 6.5 Differential Fuzz Script). The script scenarios run the committed
/// <c>scripts/fuzz-differential.ps1</c> under <c>pwsh</c> over fake <c>opa</c> and <c>opanet</c> shims and three programs
/// in a <see cref="TempDirFixture"/>, then run the matching Pester test of <c>scripts/tests/fuzz-differential.Tests.ps1</c>
/// in a child <c>pwsh</c>. The FuzzDriver scenario builds the real <c>FuzzDriver</c> through <see cref="AcceptanceBinding"/>
/// with an empty search path and recording proxies as its process runner and product host. Every step prints its trace
/// line and outcome, and a passing scenario must have traced every feature step, each <c>-> done.</c>.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class DifferentialFuzzScriptSteps
{
    private const string FeatureTitle = "packed_tool_fuzz_and_repository_actions_h5_differential_fuzz_script";
    private const string FeatureFile = "differential-fuzz-script.feature";

    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(5);
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly Regex DoneLine = new(@"^  -> done\. \(\d+\.\d{3}s\)$", RegexOptions.CultureInvariant);
    private static readonly Regex FeatureStep = new(@"^(?:Given|When|Then|And|But) .+$", RegexOptions.CultureInvariant);

    private readonly ScenarioContext scenarioContext;
    private readonly IReqnrollOutputHelper output;
    private readonly List<string> trace = [];
    private readonly Stopwatch stepWatch = new();
    private readonly List<IDisposable> disposables = [];
    private readonly Dictionary<string, string> shims = new(StringComparer.Ordinal);

    private string? fixture;
    private string? programs;
    private string[] programNames = [];
    private string? outDir;
    private ProcessRun? scriptRun;
    private JsonElement summary;

    private object? run;
    private string? caseName;
    private string? workspace;
    private object? request;
    private string? searchPath;
    private RecordingProxy? runner;
    private RecordingProxy? product;
    private object? driver;
    private Exception? failure;

    public DifferentialFuzzScriptSteps(ScenarioContext scenarioContext, IReqnrollOutputHelper output)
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

    /// <summary>A passing scenario traced every step of its feature scenario, in order, each <c>-> done.</c>.</summary>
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
                this.Handler("case.end", string.Empty);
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

    // ---------------- the script over fake opa and opanet shims ----------------

    [Given("a TempDirFixture holding the programs {string}, {string} and {string}, with {string} beside {string}")]
    public void GivenThePrograms(string first, string second, string third, string input, string program)
    {
        this.fixture = this.NewFixture();
        var root = Environment.GetEnvironmentVariable(AcceptanceBinding.FsRootVariable) is { Length: > 0 } fsRoot ? fsRoot : Path.GetTempPath();
        Path.GetFullPath(this.fixture).Should().StartWith(Path.GetFullPath(root), "the fixture is a TempDirFixture under {0}", root);
        this.programs = Directory.CreateDirectory(Path.Combine(this.fixture, "programs")).FullName;
        this.programNames = [first, second, third];
        foreach (var name in this.programNames)
        {
            File.WriteAllText(Path.Combine(this.programs, name + ".rego"), $"package fuzz\n\n{name} := true\n", Utf8NoBom);
        }

        program.Should().Be(Path.GetFileNameWithoutExtension(input).Replace(".input", string.Empty, StringComparison.Ordinal) + ".rego");
        File.WriteAllText(Path.Combine(this.programs, input), "{\"a\": 1}", Utf8NoBom);
        File.WriteAllText(Path.Combine(this.programs, "notes.txt"), "not a program", Utf8NoBom);
    }

    [Given("an {string} shim reporting version {string} that prints {string} for every program")]
    public void GivenAShim(string name, string version, string stdout)
    {
        this.fixture.Should().NotBeNull("the programs' fixture holds the shims too");
        var dir = Directory.CreateDirectory(Path.Combine(this.fixture!, $"{name}-shim", "responses")).Parent!.FullName;
        var path = Path.Combine(dir, OperatingSystem.IsWindows() ? name + ".cmd" : name);
        File.WriteAllText(path, ShimText(version), Utf8NoBom);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute);
        }

        this.shims[name] = path;
        foreach (var program in this.programNames)
        {
            this.SetResponse(name, program, stdout, null, 0);
        }
    }

    [Given("the {string} shim prints {string} for {string} instead")]
    public void GivenTheShimPrintsInstead(string name, string stdout, string program) =>
        this.SetResponse(name, program, stdout, null, 0);

    [Given("the {string} shim exits {int} for {string} with no stdout and stderr {string}")]
    public void GivenTheShimExits(string name, int exitCode, string program, string stderr) =>
        this.SetResponse(name, program, string.Empty, stderr, exitCode);

    [When("{string} runs under pwsh over those programs and shims with a fresh -OutDir")]
    public async Task WhenTheScriptRuns(string script)
    {
        script.Should().Be("scripts/fuzz-differential.ps1");
        var path = Path.Combine(AcceptanceBinding.RepoRoot, script);
        File.Exists(path).Should().BeTrue("{0} is committed", script);
        this.outDir = Path.Combine(this.fixture!, "out");
        Directory.Exists(this.outDir).Should().BeFalse("-OutDir starts absent");
        this.scriptRun = await RunAsync(PwshStartInfo(
            this.fixture!,
            ["-NoProfile", "-NonInteractive", "-File", path, "-ProgramsDir", this.programs!, "-Opanet", this.shims["opanet"], "-Opa", this.shims["opa"], "-OutDir", this.outDir]));
        this.output.WriteLine(this.scriptRun.Describe());
    }

    [Then("the script exits non-zero, with exit code {int}")]
    public void ThenTheScriptExitsNonZero(int exitCode)
    {
        this.scriptRun!.ExitCode.Should().NotBe(0, this.scriptRun.Describe());
        this.ThenTheScriptExits(exitCode);
    }

    [Then("the script exits {int}")]
    public void ThenTheScriptExits(int exitCode) =>
        this.scriptRun!.ExitCode.Should().Be(exitCode, this.scriptRun.Describe());

    [Then("the summary is the only stdout line and reports iterations {int}, crashes {int} and missingBuiltins {int}")]
    public void ThenTheSummaryReports(int iterations, int crashes, int missingBuiltins)
    {
        var lines = this.StdoutLines();
        lines.Should().ContainSingle("the summary is the only stdout line: {0}", this.scriptRun!.Describe());
        using (var document = JsonDocument.Parse(lines[0]))
        {
            this.summary = document.RootElement.Clone();
        }

        this.summary.EnumerateObject().Select(p => p.Name).Should().Equal("iterations", "crashes", "findings", "missingBuiltins");
        this.summary.GetProperty("iterations").GetInt32().Should().Be(iterations);
        this.summary.GetProperty("crashes").GetInt32().Should().Be(crashes);
        this.summary.GetProperty("missingBuiltins").GetInt32().Should().Be(missingBuiltins);
        this.summary.GetProperty("findings").ValueKind.Should().Be(JsonValueKind.Array, "findings is always a JSON array");
    }

    [Then("the summary's findings has length {int}: {string} with reason {string}, pointing at its candidate fixture")]
    public void ThenTheSummaryHasOneFinding(int length, string program, string reason)
    {
        var findings = this.summary.GetProperty("findings").EnumerateArray().ToList();
        findings.Should().HaveCount(length);
        var finding = findings.Should().ContainSingle().Subject;
        finding.GetProperty("program").GetString().Should().Be(program);
        finding.GetProperty("reason").GetString().Should().Be(reason);
        finding.GetProperty("opaExitCode").GetInt32().Should().Be(0);
        finding.GetProperty("opanetExitCode").GetInt32().Should().Be(0);
        Path.GetFullPath(finding.GetProperty("fixture").GetString()!).Should().Be(Path.GetFullPath(Path.Combine(this.outDir!, Path.GetFileNameWithoutExtension(program))));
    }

    [Then("the summary's findings is empty")]
    public void ThenTheSummaryHasNoFindings() =>
        this.summary.GetProperty("findings").GetArrayLength().Should().Be(0, this.scriptRun!.Describe());

    [Then("-OutDir holds exactly one candidate fixture {string} with {string}, whose {string} and {string} record stdout {string} and {string}")]
    public void ThenOutDirHoldsOneFixture(string name, string program, string opaRecord, string opanetRecord, string opaStdout, string opanetStdout)
    {
        Directory.EnumerateFileSystemEntries(this.outDir!).Select(Path.GetFileName).Should().Equal([name], "-OutDir holds only this run's candidate");
        var candidate = Path.Combine(this.outDir!, name);
        Directory.EnumerateFiles(candidate).Select(Path.GetFileName).Should().BeEquivalentTo(program, opaRecord, opanetRecord);
        File.ReadAllText(Path.Combine(candidate, program)).Should().Be(File.ReadAllText(Path.Combine(this.programs!, program)), "the candidate holds the program as run");
        AssertRecord(Path.Combine(candidate, opaRecord), program, opaStdout);
        AssertRecord(Path.Combine(candidate, opanetRecord), program, opanetStdout);
    }

    [Then("-OutDir exists and holds no candidate fixture")]
    public void ThenOutDirIsEmpty()
    {
        Directory.Exists(this.outDir).Should().BeTrue("the script creates -OutDir once its guards pass");
        Directory.EnumerateFileSystemEntries(this.outDir!).Should().BeEmpty("nothing differed");
    }

    [Then("both shims evaluated every program once, in name order, {string} with its input")]
    public void ThenBothShimsEvaluatedEveryProgram(string withInput)
    {
        var expected = this.programNames.Order(StringComparer.Ordinal)
            .Select(p => p == withInput ? $"eval --format json -d {p}.rego -i {p}.input.json data" : $"eval --format json -d {p}.rego data")
            .ToList();
        foreach (var name in new[] { "opa", "opanet" })
        {
            this.Calls(name).Should().Equal(expected, "{0} ran each *.rego once, in ordinal order, and nothing else", name);
        }
    }

    [Then("stderr says it requires opa {string} but the shim reports version {string}, and that no program was run")]
    public void ThenStderrNamesTheRequiredVersion(string required, string reported)
    {
        this.scriptRun!.Stderr.Should().MatchRegex(
            $@"requires opa {Regex.Escape(required)}, but '{Regex.Escape(this.shims["opa"])}' reports version {Regex.Escape(reported)}\. No program was run\.");
    }

    [Then("stdout is empty, so no summary was printed")]
    public void ThenStdoutIsEmpty() => this.StdoutLines().Should().BeEmpty(this.scriptRun!.Describe());

    [Then("neither shim evaluated any program")]
    public void ThenNeitherShimRan()
    {
        this.Calls("opa").Should().BeEmpty("only `opa version` ran");
        this.Calls("opanet").Should().BeEmpty("the refusal comes before any program");
    }

    [Then("-OutDir was not created")]
    public void ThenOutDirWasNotCreated() =>
        Directory.Exists(this.outDir).Should().BeFalse("a refused run writes nothing");

    [Then("the Pester test {string} of {string} passes")]
    public Task ThenThePesterTestPasses(string test, string file) => this.RunPesterAsync(test, file, test);

    [Then("the Pester test {string} of {string} passes for version {string}")]
    public Task ThenThePesterTestPassesForVersion(string test, string file, string version) =>
        this.RunPesterAsync(test, file, test.Replace("<version>", version, StringComparison.Ordinal));

    // ---------------- FuzzDriver: differential fails fast without opa ----------------

    [Given("an AcceptanceRun with case {string} begun through {string}")]
    public void GivenACaseBegun(string name, string action)
    {
        action.Should().Be("case.begin");
        var fsRoot = AcceptanceBinding.FsRootVariable;
        this.run = AcceptanceBinding.StartRun(variable => variable == fsRoot ? Environment.GetEnvironmentVariable(variable) : null);
        AcceptanceBinding.Get(this.run, "Journal").Should().BeNull("the scenario's fake case is not an acceptance case");
        this.caseName = name;
        AcceptanceBinding.Call(this.Handler(action, string.Empty)!, "Value", "case").Should().Be($"fake/{name}");
    }

    [Given("a TempDirFixture workspace from {string}")]
    public void GivenAWorkspace(string action)
    {
        action.Should().Be("fixture.workspace");
        this.workspace = (string)AcceptanceBinding.Call(this.Handler(action, string.Empty)!, "Value", "path")!;
        var root = Environment.GetEnvironmentVariable(AcceptanceBinding.FsRootVariable) is { Length: > 0 } fsRoot ? fsRoot : Path.GetTempPath();
        Path.GetFullPath(this.workspace).Should().StartWith(Path.GetFullPath(root), "the workspace is a TempDirFixture under {0}", root);
        Directory.EnumerateFileSystemEntries(this.workspace).Should().BeEmpty();
    }

    [Given("a fake {string} step with {string}, seed {int} and budget {int}")]
    public void GivenAFakeStep(string action, string target, int seed, int budget)
    {
        action.Should().Be("fuzz.run");
        target.Should().Be("target: " + AcceptanceBinding.Constant("OpaNet.Acceptance.Drivers.FuzzDriver", "DifferentialTarget"));
        this.request = AcceptanceBinding.FakeRequest(action, $"{target}\nseed: {seed}\nbudget: {budget}", this.run, this.caseName!);
    }

    [Given("a FuzzDriver over that step whose executable search path is only an empty TempDirFixture directory, and whose process runner and product host record every call")]
    public void GivenAFuzzDriver()
    {
        this.searchPath = this.NewFixture();
        Directory.EnumerateFileSystemEntries(this.searchPath).Should().BeEmpty("the only search-path folder is empty");
        this.runner = RecordingProxy.For("OpaNet.Acceptance.Drivers.IToolProcessRunner");
        this.product = RecordingProxy.For("OpaNet.Acceptance.Product.IProductHost");
        var context = AcceptanceBinding.Call(this.run!, "For", this.request!)!;
        var seams = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.ServiceSeams", "Default")!;
        this.driver = AcceptanceBinding.New(
            "OpaNet.Acceptance.Drivers.FuzzDriver", context, seams, AcceptanceBinding.RepoRoot, this.product, this.runner, new[] { this.searchPath });
    }

    [When("FuzzDriver runs the step")]
    public void WhenFuzzDriverRuns()
    {
        var reader = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.StepReader", "For", this.request!)!;
        object? capture;
        try
        {
            capture = AcceptanceBinding.Call(this.driver!, "Run", reader);
        }
        catch (Exception e)
        {
            this.failure = e;
            this.output.WriteLine($"FuzzDriver.Run failed: {e.Message}");
            return;
        }

        throw new InvalidOperationException($"fuzz.run target: differential succeeded with an empty search path: {capture}");
    }

    [Then("it fails with ActionException.Failed, not a skip, naming {string} as not on that search path")]
    public void ThenItFailsNamingOpa(string opa)
    {
        this.failure.Should().NotBeNull();
        AcceptanceBinding.IsActionException(this.failure!).Should().BeTrue("{0}", this.failure);
        AcceptanceBinding.Get(this.failure!, "Reason").Should().Be(AcceptanceBinding.FailedReason, "a missing opa is a failed step");
        AcceptanceBinding.Get(this.failure!, "IsSkip").Should().Be(false, "HC-9: never a skip");
        this.failure!.Message.Should().Contain($"{opa} (not on the search path {this.searchPath})");
    }

    [Then("the failure also names the missing {string} and the case's missing tool install")]
    public void ThenTheFailureNamesTheRest(string pwsh)
    {
        this.failure!.Message.Should().Contain($"{pwsh} (not on the search path {this.searchPath})")
            .And.Contain("the opanet tool (the case has 0 tool installs; run tool.install first)");
    }

    [Then("the process runner was never called, so no process was started")]
    public void ThenNoProcessStarted() =>
        this.runner!.Calls.Should().BeEmpty("the executables are checked before anything starts (HC-9)");

    [Then("the product host was never called and the workspace has no {string} folder")]
    public void ThenNothingWasGenerated(string folder)
    {
        folder.Should().Be((string)AcceptanceBinding.Constant("OpaNet.Acceptance.Drivers.FuzzDriver", "ProgramsFolder")!);
        this.product!.Calls.Should().BeEmpty("no program was generated");
        Directory.Exists(Path.Combine(this.workspace!, folder)).Should().BeFalse("nothing was written before the check failed");
        Directory.EnumerateFileSystemEntries(this.workspace!).Should().BeEmpty();
    }

    [Then("{string} reports no leaks and deletes the workspace")]
    public void ThenCaseEndDeletesTheWorkspace(string action)
    {
        action.Should().Be("case.end");
        Directory.Exists(this.workspace).Should().BeTrue();
        var end = this.Handler(action, string.Empty)!;
        ((IEnumerable)AcceptanceBinding.Call(end, "Value", "leaks")!).Cast<object>().Should().BeEmpty("nothing the case started is still running");
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Count.Should().Be(0, "every begun case has ended");
        Directory.Exists(this.workspace).Should().BeFalse("case.end deletes the case's workspace");
    }

    // ---------------- helpers ----------------

    // `opa`/`opanet` stand-in: `version` prints `Version: <version>`; any other call appends its arguments to calls.log
    // and answers for the program in its fifth argument (`eval --format json -d <name>.rego ...`) from
    // responses/<name>.out (stdout), .err (stderr) and .exit (exit code). The Pester test's fakes work the same way.
    private static string ShimText(string version) => OperatingSystem.IsWindows()
        ? "@echo off\r\n" +
          "if \"%~1\"==\"version\" (\r\n  echo Version: " + version + "\r\n  exit /b 0\r\n)\r\n" +
          ">>\"%~dp0calls.log\" echo %*\r\n" +
          "set \"r=%~dp0responses\\%~n5\"\r\n" +
          "if exist \"%r%.out\" type \"%r%.out\"\r\n" +
          "if exist \"%r%.err\" type \"%r%.err\" 1>&2\r\n" +
          "set code=0\r\n" +
          "if exist \"%r%.exit\" set /p code=<\"%r%.exit\"\r\n" +
          "exit /b %code%\r\n"
        : "#!/bin/sh\n" +
          "d=$(dirname \"$0\")\n" +
          "if [ \"$1\" = version ]; then echo 'Version: " + version + "'; exit 0; fi\n" +
          "echo \"$*\" >> \"$d/calls.log\"\n" +
          "r=\"$d/responses/$(basename \"$5\" .rego)\"\n" +
          "if [ -f \"$r.out\" ]; then cat \"$r.out\"; fi\n" +
          "if [ -f \"$r.err\" ]; then cat \"$r.err\" >&2; fi\n" +
          "code=0\n" +
          "if [ -f \"$r.exit\" ]; then code=$(cat \"$r.exit\"); fi\n" +
          "exit $code\n";

    private static void AssertRecord(string path, string program, string stdout)
    {
        File.Exists(path).Should().BeTrue();
        using var record = JsonDocument.Parse(File.ReadAllText(path));
        var root = record.RootElement;
        root.GetProperty("program").GetString().Should().Be(program);
        root.GetProperty("reason").GetString().Should().Be("stdout");
        root.GetProperty("exitCode").GetInt32().Should().Be(0);
        root.GetProperty("timedOut").GetBoolean().Should().BeFalse();
        root.GetProperty("stdout").GetString().Should().Be(stdout);
    }

    private static string FirstLine(string text) => text.Split('\n')[0].TrimEnd('\r');

    /// <summary>"Keyword text" of every step of the scenario <paramref name="title"/>, read from the committed feature.</summary>
    private static List<string> FeatureSteps(string title)
    {
        var path = Path.Combine(AcceptanceBinding.RepoRoot, "tests", "Features", "harness-IMPLEMENT-E2E-USING-", "packed-tool-fuzz-and-repository-actions-h5", FeatureFile);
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

    private static ProcessStartInfo PwshStartInfo(string directory, IEnumerable<string> args)
    {
        var info = new ProcessStartInfo("pwsh")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Utf8NoBom,
            StandardErrorEncoding = Utf8NoBom,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        info.Environment["NO_COLOR"] = "1";
        return info;
    }

    private static async Task<ProcessRun> RunAsync(ProcessStartInfo info)
    {
        var command = $"{info.FileName} {string.Join(' ', info.ArgumentList.Select(a => a.Contains(' ', StringComparison.Ordinal) ? $"\"{a}\"" : a))}";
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

    /// <summary>
    /// Runs the Pester 5 test named <paramref name="test"/> (its <c>It</c> name, before <c>-ForEach</c> expansion) of
    /// <paramref name="file"/> in a child pwsh and checks the run passed, with <paramref name="expanded"/> among the
    /// tests that ran and passed.
    /// </summary>
    private async Task RunPesterAsync(string test, string file, string expanded)
    {
        var testsFile = Path.Combine(AcceptanceBinding.RepoRoot, file);
        File.Exists(testsFile).Should().BeTrue("{0} is committed", file);
        var runner = Path.Combine(this.NewFixture(), "run-pester.ps1");
        File.WriteAllText(
            runner,
            """
            param([string] $Path, [string] $FullName)
            $ErrorActionPreference = 'Stop'
            Import-Module Pester -MinimumVersion 5.0
            $configuration = New-PesterConfiguration
            $configuration.Run.Path = $Path
            $configuration.Run.PassThru = $true
            $configuration.Output.Verbosity = 'Detailed'
            $configuration.Filter.FullName = $FullName
            $result = Invoke-Pester -Configuration $configuration
            $tests = @($result.Tests | Where-Object { $_.ShouldRun } | ForEach-Object { [ordered]@{ name = $_.ExpandedName; result = "$($_.Result)" } })
            $summary = [ordered]@{ result = "$($result.Result)"; passed = $result.PassedCount; failed = $result.FailedCount; tests = $tests }
            [Console]::Out.WriteLine('PESTER-SUMMARY ' + ($summary | ConvertTo-Json -Depth 4 -Compress))
            """,
            Utf8NoBom);
        var describe = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(file)) + ".ps1";
        var pester = await RunAsync(PwshStartInfo(AcceptanceBinding.RepoRoot, ["-NoProfile", "-NonInteractive", "-File", runner, "-Path", testsFile, "-FullName", $"{describe}.{test}"]));
        this.output.WriteLine(pester.Describe());
        pester.ExitCode.Should().Be(0, pester.Describe());
        var line = pester.Stdout.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').LastOrDefault(l => l.StartsWith("PESTER-SUMMARY ", StringComparison.Ordinal));
        line.Should().NotBeNull("Pester 5 ran and printed its summary: {0}", pester.Describe());
        using var document = JsonDocument.Parse(line!["PESTER-SUMMARY ".Length..]);
        var root = document.RootElement;
        root.GetProperty("result").GetString().Should().Be("Passed", pester.Describe());
        root.GetProperty("failed").GetInt32().Should().Be(0);
        root.GetProperty("passed").GetInt32().Should().BeGreaterThan(0, "the filter selected the test");
        var tests = root.GetProperty("tests").EnumerateArray().Select(t => (Name: t.GetProperty("name").GetString(), Result: t.GetProperty("result").GetString())).ToList();
        tests.Should().OnlyContain(t => t.Result == "Passed");
        tests.Should().Contain((expanded, "Passed"), "'{0}' ran in {1} and passed", expanded, file);
    }

    private List<string> StdoutLines() =>
        [.. this.scriptRun!.Stdout.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Where(l => l.Trim().Length > 0)];

    private List<string> Calls(string name)
    {
        var log = Path.Combine(Path.GetDirectoryName(this.shims[name])!, "calls.log");
        return File.Exists(log) ? [.. File.ReadAllLines(log).Select(l => l.TrimEnd()).Where(l => l.Length > 0)] : [];
    }

    private void SetResponse(string name, string program, string stdout, string? stderr, int exitCode)
    {
        this.shims.Should().ContainKey(name, "the {0} shim exists", name);
        var responses = Path.Combine(Path.GetDirectoryName(this.shims[name])!, "responses");
        File.WriteAllText(Path.Combine(responses, program + ".out"), stdout, Utf8NoBom);
        var err = Path.Combine(responses, program + ".err");
        if (stderr is null)
        {
            File.Delete(err);
        }
        else
        {
            File.WriteAllText(err, stderr, Utf8NoBom);
        }

        File.WriteAllText(Path.Combine(responses, program + ".exit"), exitCode.ToString(CultureInfo.InvariantCulture), Utf8NoBom);
    }

    private object? Handler(string action, string yaml) =>
        AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, yaml, this.run!, this.caseName!));

    private string NewFixture()
    {
        var created = new TempDirFixture();
        this.disposables.Add(created);
        return created.Path;
    }

    private void Trace(string line)
    {
        this.trace.Add(line);
        this.output.WriteLine(line);
    }

    private sealed record ProcessRun(string Command, int ExitCode, string Stdout, string Stderr)
    {
        public string Describe() => $"{this.Command} exited {this.ExitCode}\nstdout:\n{this.Stdout}\nstderr:\n{this.Stderr}";
    }

    /// <summary>
    /// An implementation of a binding interface (from the binding's load context) that records each call's method name
    /// and fails it, so a driver that reaches it both shows up in <see cref="Calls"/> and cannot carry on.
    /// </summary>
    public class RecordingProxy : DispatchProxy
    {
        public List<string> Calls { get; } = [];

        public static RecordingProxy For(string interfaceName) =>
            (RecordingProxy)Create(AcceptanceBinding.Type(interfaceName), typeof(RecordingProxy));

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            lock (this.Calls)
            {
                this.Calls.Add(targetMethod!.Name);
            }

            throw new InvalidOperationException($"{targetMethod.DeclaringType?.Name}.{targetMethod.Name} was called; the scenario expects no call.");
        }
    }
}
