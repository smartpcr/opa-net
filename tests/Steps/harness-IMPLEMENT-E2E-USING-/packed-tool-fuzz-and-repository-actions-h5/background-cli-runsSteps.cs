// -----------------------------------------------------------------------
// <copyright file="background-cli-runsSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.packed_tool_fuzz_and_repository_actions_h5;

using System.Collections;
using System.Reflection;
using System.Runtime.ExceptionServices;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using OpaNet.Rego.Cli;
using Reqnroll;

/// <summary>
/// Step definitions for <c>background-cli-runs.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Packed Tool
/// Fuzz and Repository Actions H5", Stage 6.1 Background CLI Runs). The real <c>case.*</c>, <c>fixture.*</c> and
/// <c>cli.start</c>/<c>cli.output</c>/<c>cli.stop</c> handlers run in-process through <see cref="AcceptanceBinding"/>,
/// loaded from <c>OpaNet.Acceptance.UnitTest</c>'s output folder, against the real opanet product
/// (<c>ProductLoadContext.Host</c>). Harness objects live in the binding's load context and are read by reflection.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class BackgroundCliRunsSteps
{
    private const string FeatureTitle = "packed_tool_fuzz_and_repository_actions_h5_background_cli_runs";

    /// <summary>The <c>customBuiltins</c> test builtin whose behavior is <c>block</c>: it waits until the run is cancelled.</summary>
    private const string BlockingBuiltin = "test.block";

    /// <summary>Bounds every handler call and every wait on a run, so a hung command fails the step instead of the test run.</summary>
    private static readonly TimeSpan StepBudget = TimeSpan.FromSeconds(60);

    /// <summary>The <c>OpaNetActions</c> method behind each <c>cli.*</c> action this stage implements.</summary>
    private static readonly Dictionary<string, string> CliHandlers = new(StringComparer.Ordinal)
    {
        ["cli.start"] = "CliStart",
        ["cli.output"] = "CliOutput",
        ["cli.stop"] = "CliStop",
    };

    private readonly IReqnrollOutputHelper output;

    /// <summary>Each run <c>cli.stop</c> collected, kept so later steps can still read its console.</summary>
    private readonly Dictionary<string, object> stopped = new(StringComparer.Ordinal);

    private object? run;
    private string? caseName;
    private string? workspace;
    private string? args;
    private object? outputCapture;
    private object? stopCapture;
    private Exception? endFailure;
    private object? forgotten;

    public BackgroundCliRunsSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    /// <summary>Safety net: a scenario that failed before <c>case.end</c> still cancels its runs and deletes its workspace.</summary>
    [AfterScenario]
    public void EndOpenCases()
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
    }

    // ---------------- shared: run, case, cli.start, cli.output, cli.stop and case.end ----------------

    [Given("an AcceptanceRun with case {string} begun through {string}")]
    public void GivenACaseBegun(string name, string action)
    {
        action.Should().Be("case.begin");
        var fsRoot = AcceptanceBinding.FsRootVariable;
        this.run = AcceptanceBinding.StartRun(variable => variable == fsRoot ? Environment.GetEnvironmentVariable(variable) : null);
        AcceptanceBinding.Get(this.run, "Journal").Should().BeNull("the scenario's fake cases are not acceptance cases");
        this.caseName = name;
        var begun = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, string.Empty, this.run, name))!;
        AcceptanceBinding.Call(begun, "Value", "case").Should().Be($"fake/{name}");
    }

    [Given("{string} of a run named {string} evaluating {string} whose custom builtin blocks")]
    public void GivenABlockingRunStarted(string action, string name, string query) =>
        this.StartBlocking(action, name, query, services: null);

    [Given("{string} of a run named {string} evaluating {string} whose custom builtin blocks, with services timeProvider {string}")]
    public void GivenABlockingRunStartedWithServices(string action, string name, string query, string timeProvider) =>
        this.StartBlocking(action, name, query, $"services: {{ timeProvider: {timeProvider} }}\n");

    [Given("the command of {string} has entered the blocking builtin and is still running")]
    public void GivenTheCommandIsBlocked(string name)
    {
        var background = this.RunOf(name);
        var probe = AcceptanceBinding.Get(background, "Probe")!;
        ((Task)AcceptanceBinding.Call(probe, "WhenEntered", BlockingBuiltin)!).Wait(StepBudget)
            .Should().BeTrue("the real opanet eval reaches {0} and waits there", BlockingBuiltin);
        AcceptanceBinding.Get(background, "StillRunning").Should().Be(true, "the command waits inside evaluation until cancelled");
        this.ResourceNames().Should().Contain($"cli {name}", "cli.start registers the run on the case's ResourceStack");
    }

    [When("{string} runs for {string}")]
    public void WhenCliStopRuns(string action, string name)
    {
        action.Should().Be("cli.stop");
        this.stopCapture = this.Step(action, $"name: {name}\nwaitSec: 30");
    }

    [When("{string} waits for {string} on {string}")]
    public void WhenCliOutputWaits(string action, string pattern, string name)
    {
        action.Should().Be("cli.output");
        this.outputCapture = this.Step(action, $"name: {name}\nwaitFor: {AcceptanceBinding.Quote(pattern)}");
        this.output.WriteLine($"cli.output stdout: {AcceptanceBinding.Call(this.outputCapture, "Value", "stdout")}");
    }

    [Then("{string} for {string} captures stopped true and exit code {int}")]
    public void ThenStopCaptures(string action, string name, int exitCode)
    {
        this.WhenCliStopRuns(action, name);
        AcceptanceBinding.Call(this.stopCapture!, "Value", "stopped").Should().Be(true);
        AcceptanceBinding.Call(this.stopCapture!, "Value", "exitCode").Should().Be((long)exitCode);
        this.RunOrNull(name).Should().BeNull("a stopped run is collected from the case");
    }

    [Then("{string} reports no leaks")]
    public void ThenCaseEndReportsNoLeaks(string action)
    {
        action.Should().Be("case.end");
        var end = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, string.Empty, this.run!, this.caseName!))!;
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", action, end);
        Strings(AcceptanceBinding.Call(end, "Value", "leaks")).Should().BeEmpty("every background run was stopped (HC-11)");
        this.ThenTheRunHoldsNoLiveCase();
    }

    [Then("the run holds no live case")]
    public void ThenTheRunHoldsNoLiveCase() =>
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Count.Should().Be(0, "every begun case has ended");

    // ---------------- Scenario: cli.stop cancels a running command ----------------

    [Given("{string} reads a FakeTimeProvider at the default instant that {string} advances by {int} ms while the run goes on")]
    public void GivenTheRunReadsAFakeClock(string name, string action, int ms)
    {
        action.Should().Be("cli.output");
        var background = this.RunOf(name);
        var time = AcceptanceBinding.Get(background, "FakeTime")!;
        time.GetType().FullName.Should().Be("Microsoft.Extensions.Time.Testing.FakeTimeProvider", "the run never reads the real clock (HC-8)");
        var start = (DateTimeOffset)AcceptanceBinding.Constant("OpaNet.Acceptance.Support.ServiceSeams", "DefaultInstant")!;
        AcceptanceBinding.Call(time, "GetUtcNow").Should().Be(start);

        var advanced = this.Step(action, $"name: {name}\nadvanceTimeMs: {ms}");

        AcceptanceBinding.Call(time, "GetUtcNow").Should().Be(start.AddMilliseconds(ms));
        AcceptanceBinding.Call(advanced, "Value", "runs").Should().Be(0L, "advancing the fake clock does not end the blocked command");
        AcceptanceBinding.Get(background, "StillRunning").Should().Be(true);
    }

    [Then("the capture has stopped true and the documented cancellation exit code {int}")]
    public void ThenTheStopCaptureIsCancelled(int exitCode)
    {
        ExitCodes.Cancelled.Should().Be(exitCode, "OpaNet.Cli documents ExitCodes.Cancelled");
        File.ReadAllText(Path.Combine(AcceptanceBinding.RepoRoot, "docs", "stories", "harness-PORT-OPA-TO-.NET", "architecture.md"))
            .Should().Contain($"{exitCode} cancelled", "architecture 2.9 lists the cancellation exit code");
        AcceptanceBinding.Call(this.stopCapture!, "Value", "stopped").Should().Be(true);
        AcceptanceBinding.Call(this.stopCapture!, "Value", "exitCode").Should().Be((long)exitCode);
        ((double)AcceptanceBinding.Call(this.stopCapture!, "Value", "elapsedMs")!).Should().BeGreaterThanOrEqualTo(0);
    }

    [Then("the standard error of {string} reads {string}")]
    public void ThenTheStandardErrorReads(string name, string line)
    {
        var background = this.stopped.TryGetValue(name, out var kept) ? kept : this.RunOf(name);
        AcceptanceBinding.Get(AcceptanceBinding.Get(background, "Output")!, "Stderr").Should().Be(line + "\n");
    }

    [Then("{string} is no longer registered on the case's resources")]
    public void ThenTheRunIsNotRegistered(string resource)
    {
        this.ResourceNames().Should().NotContain(resource, "cli.stop takes a stopped run off the case's ResourceStack");
        this.RunOrNull(resource["cli ".Length..]).Should().BeNull();
    }

    // ---------------- Scenario: Output is readable while running ----------------

    [Given("a background run named {string} that prints the readiness line {string} and then evaluates {string} on the real product")]
    public void GivenAReadinessRun(string name, string line, string query)
    {
        var host = AcceptanceBinding.Type("OpaNet.Acceptance.Product.ProductLoadContext").GetProperty("Host")!.GetValue(null)!;
        host.GetType().FullName.Should().Be("OpaNet.Acceptance.ProductBridge.ProductBridgeHost", "the command is the real opanet product");
        var product = (ReadinessProduct)DispatchProxy.Create(AcceptanceBinding.Type("OpaNet.Acceptance.Product.IProductHost"), typeof(ReadinessProduct));
        product.Inner = host;
        product.Line = line;
        var seams = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.ServiceSeams", "Default")!;
        var driver = AcceptanceBinding.New("OpaNet.Acceptance.Drivers.BackgroundCliDriver", this.Case(), seams, product);
        var request = AcceptanceBinding.FakeRequest("cli.start", BlockingYaml(name, query), this.run, this.caseName!);
        var started = AcceptanceBinding.Call(driver, "Start", AcceptanceBinding.CallStatic("OpaNet.Acceptance.Support.StepReader", "For", request))!;
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", "cli.start", started);
        AcceptanceBinding.Call(started, "Value", "name").Should().Be(name);
        this.ResourceNames().Should().Contain($"cli {name}");
    }

    [Then("the capture's stdout is {string} with {int} match, an empty stderr and runs {int}")]
    public void ThenTheOutputCaptureHasTheLine(string line, int matches, int runs)
    {
        AcceptanceBinding.Call(this.outputCapture!, "Value", "stdout").Should().Be(line + "\n");
        AcceptanceBinding.Call(this.outputCapture!, "Value", "matches").Should().Be((long)matches);
        AcceptanceBinding.Call(this.outputCapture!, "Value", "stderr").Should().Be(string.Empty);
        AcceptanceBinding.Call(this.outputCapture!, "Value", "runs").Should().Be((long)runs, "the command has not ended");
    }

    [Then("{string} has not ended, and its real command goes on into the blocking builtin")]
    public void ThenTheRunGoesOn(string name)
    {
        var background = this.RunOf(name);
        AcceptanceBinding.Get(background, "StillRunning").Should().Be(true, "cli.output returned while the command runs");
        this.GivenTheCommandIsBlocked(name);
        ((Task)AcceptanceBinding.Get(background, "Exit")!).IsCompleted.Should().BeFalse();
    }

    // ---------------- Scenario: A forgotten run is a leak ----------------

    [When("{string} runs without a {string}")]
    public void WhenCaseEndRunsWithoutStop(string action, string stop)
    {
        action.Should().Be("case.end");
        stop.Should().Be("cli.stop");
        this.forgotten = this.RunOf("forgotten");
        var end = () => AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, string.Empty, this.run!, this.caseName!));
        this.endFailure = end.Should().Throw<Exception>().Which;
    }

    [Then("{string} fails listing {string} as its only leak, run {string}")]
    public void ThenCaseEndFailsWithTheLeak(string action, string leak, string reason)
    {
        action.Should().Be("case.end");
        AcceptanceBinding.IsActionException(this.endFailure!).Should().BeTrue("a leak fails the step, not the test run: {0}", this.endFailure);
        this.endFailure!.Message.Should().Contain("1 resource(s) leaked").And.Contain(leak).And.Contain(reason);
        var detail = AcceptanceBinding.Get(this.endFailure, "Detail")!;
        Strings(AcceptanceBinding.Call(detail, "Value", "leaks")).Should().Equal(leak);
    }

    [Then("{string} was cancelled by case.end and ended with exit code {int} and standard error {string}")]
    public void ThenTheForgottenRunWasCancelled(string name, int exitCode, string stderr)
    {
        name.Should().Be("forgotten");
        var exit = (Task)AcceptanceBinding.Get(this.forgotten!, "Exit")!;
        exit.IsCompleted.Should().BeTrue("case.end cancelled the run and waited for it");
        AcceptanceBinding.Get(AcceptanceBinding.Get(exit, "Result")!, "ExitCode").Should().Be(exitCode);
        AcceptanceBinding.Get(AcceptanceBinding.Get(this.forgotten!, "Output")!, "Stderr").Should().Be(stderr + "\n");
    }

    // ---------------- Scenario: Background run reads workspace files ----------------

    [Given("a TempDirFixture workspace from {string} under the OS temp folder, or the file-system root when set")]
    public void GivenAWorkspace(string action)
    {
        action.Should().Be("fixture.workspace");
        var created = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, string.Empty, this.run!, this.caseName!))!;
        this.workspace = (string)AcceptanceBinding.Call(created, "Value", "path")!;
        var root = Environment.GetEnvironmentVariable(AcceptanceBinding.FsRootVariable) is { Length: > 0 } fsRoot ? fsRoot : Path.GetTempPath();
        Path.GetFullPath(this.workspace).Should().StartWith(Path.GetFullPath(root), "the workspace is a TempDirFixture under {0}", root);
        Directory.Exists(this.workspace).Should().BeTrue();
        AcceptanceBinding.Get(this.Case(), "Workspace").Should().Be(this.workspace, "cli.start runs in the case's workspace");
    }

    [Given("{string} writes {string} with package {string} and answer {string}")]
    public void GivenAPolicyWritten(string action, string file, string package, string answer)
    {
        action.Should().Be("fixture.writeFiles");
        var text = $"package {package}\n\nanswer := {System.Text.Json.JsonSerializer.Serialize(answer)}\n";
        AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, $"files:\n  {file}: {AcceptanceBinding.Quote(text)}", this.run!, this.caseName!));
        File.ReadAllText(Path.Combine(this.workspace!, file)).Should().Be(text, "the policy is on disk in the workspace");
    }

    [Given("{string} of a run named {string} with args {string}")]
    public void GivenARunStartedWithArgs(string action, string name, string arguments)
    {
        action.Should().Be("cli.start");
        this.args = arguments;
        var started = this.Step(action, $"name: {name}\nargs: [{string.Join(", ", arguments.Split(' ').Select(AcceptanceBinding.Quote))}]");
        AcceptanceBinding.Call(started, "Value", "name").Should().Be(name);
    }

    [Then("the capture's stdout is the pretty JSON string {string} and stderr is empty")]
    public void ThenTheOutputReflectsTheFile(string answer)
    {
        AcceptanceBinding.Call(this.outputCapture!, "Value", "stdout").Should().Be(System.Text.Json.JsonSerializer.Serialize(answer) + "\n");
        AcceptanceBinding.Call(this.outputCapture!, "Value", "stderr").Should().Be(string.Empty);
        AcceptanceBinding.Call(this.outputCapture!, "Value", "matches").Should().Be(1L);
    }

    [Then("after {string} rewrites the answer to {string}, a run named {string} with the same args outputs {string}")]
    public void ThenARerunReflectsTheEdit(string action, string answer, string name, string expected)
    {
        this.GivenAPolicyWritten(action, "policy.rego", "p", answer);
        this.GivenARunStartedWithArgs("cli.start", name, this.args!);
        this.WhenCliOutputWaits("cli.output", expected, name);
        this.ThenTheOutputReflectsTheFile(expected);
        this.ThenStopCaptures("cli.stop", name, 0);
    }

    [Then("{string} reports no leaks and deletes the workspace")]
    public void ThenCaseEndDeletesTheWorkspace(string action)
    {
        this.ThenCaseEndReportsNoLeaks(action);
        Directory.Exists(this.workspace).Should().BeFalse("case.end deletes the TempDirFixture workspace");
    }

    // ---------------- helpers ----------------

    private static string BlockingYaml(string name, string query) =>
        $"name: {name}\nargs: [eval, {AcceptanceBinding.Quote(query)}]\n" +
        $"customBuiltins:\n  - {{ name: {BlockingBuiltin}, decl: {{ args: [], result: boolean }}, behavior: block }}\n";

    private static IEnumerable<string?> Strings(object? list) => ((IEnumerable)list!).Cast<object?>().Select(o => o as string);

    private void StartBlocking(string action, string name, string query, string? services)
    {
        action.Should().Be("cli.start");
        var started = this.Step(action, BlockingYaml(name, query) + services);
        AcceptanceBinding.Call(started, "Value", "name").Should().Be(name);
    }

    private object Case() =>
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Values.Cast<object>().Should().ContainSingle().Which;

    private IReadOnlyList<string> ResourceNames()
    {
        var resources = AcceptanceBinding.Get(this.Case(), "Resources")!;
        return (IReadOnlyList<string>)AcceptanceBinding.Get(resources, "Names")!;
    }

    private object? RunOrNull(string name) =>
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.Drivers.BackgroundCliDriver", "RunOf", this.Case(), name);

    private object RunOf(string name)
    {
        var background = this.RunOrNull(name) ?? throw new InvalidOperationException($"no background run named '{name}' in the case");
        background.GetType().FullName.Should().Be("OpaNet.Acceptance.Drivers.BackgroundCliRun");
        return background;
    }

    /// <summary>
    /// Runs a <c>cli.*</c> handler, which must be implemented, under <see cref="StepBudget"/> and checks its capture
    /// against the catalog. The wait is bounded here, so a handler that ignores its token fails the step.
    /// </summary>
    private object Step(string action, string yaml)
    {
        ((IEnumerable<string>)AcceptanceBinding.Type("OpaNet.Acceptance.OpaNetActions").GetProperty("Implemented")!.GetValue(null)!)
            .Should().Contain(action, "{0} is implemented, not a stub", action);
        if (action == "cli.stop")
        {
            var name = yaml.Split('\n')[0]["name: ".Length..];
            this.stopped[name] = this.RunOf(name);
        }

        var budget = new CancellationTokenSource(StepBudget);
        var request = AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.FakeActionRequest", "For", action, yaml, this.run!, this.caseName!, budget.Token)!;
        var handler = Task.Run(() => AcceptanceBinding.CallStatic("OpaNet.Acceptance.OpaNetActions", CliHandlers[action], request));
        var finished = Task.WhenAny(handler, Task.Delay(StepBudget + StepBudget)).GetAwaiter().GetResult() == handler;
        _ = handler.ContinueWith(_ => budget.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        finished.Should().BeTrue("{0} finished within its step budget", action);
        var capture = handler.GetAwaiter().GetResult()!;
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", action, capture);
        return capture;
    }

    /// <summary>
    /// A decorator of the real product host (<c>IProductHost</c> in the binding's load context): <c>RunCli</c> writes the
    /// readiness line to the run's <c>SynchronizedConsole</c> and then runs the real command; every other call goes
    /// straight to the real host.
    /// </summary>
    public class ReadinessProduct : DispatchProxy
    {
        internal object Inner { get; set; } = null!;

        internal string Line { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            if (targetMethod.Name == "RunCli")
            {
                var console = AcceptanceBinding.Get(args![0]!, "Console")!;
                ((TextWriter)AcceptanceBinding.Get(console, "Out")!).WriteLine(this.Line);
            }

            try
            {
                return targetMethod.Invoke(this.Inner, args);
            }
            catch (TargetInvocationException e) when (e.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }
    }
}
