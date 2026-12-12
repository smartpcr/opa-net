// -----------------------------------------------------------------------
// <copyright file="BackgroundCliDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 6.1: <c>cli.start</c>, <c>cli.output</c> and <c>cli.stop</c> over <c>CliApp.Run(args, CliRunContext)</c> on a
/// task: cancellation and its exit code, output read while the command runs, a forgotten run reported by
/// <c>case.end</c>, a workspace run, the capture shapes and the parameters and states that fail a step.
/// </summary>
[TestClass]
public sealed class BackgroundCliDriverTests
{
    private const long CancelledExitCode = 130;

    private const string BlockingEval =
        "args: [eval, test.block()]\ncustomBuiltins:\n  - { name: test.block, decl: { args: [], result: boolean }, behavior: block }";

    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);

    [TestMethod]
    public void Stop_CancelsARunningCommand_WithTheCancelledExitCode()
    {
        var (run, context) = Begin();
        var started = Step(run, "cli.start", "name: blocked\n" + BlockingEval);
        var background = BackgroundCliDriver.RunOf(context, "blocked")!;
        background.Probe!.WhenEntered("test.block").Wait(Budget).Should().BeTrue("the command reaches the blocking builtin");
        background.StillRunning.Should().BeTrue();

        var stop = Step(run, "cli.stop", "name: blocked");

        CatalogShape.AssertMatches("cli.start", started);
        started.Value("name").Should().Be("blocked");
        CatalogShape.AssertMatches("cli.stop", stop);
        stop.Value("stopped").Should().Be(true);
        stop.Value("exitCode").Should().Be(CancelledExitCode);
        ((double)stop.Value("elapsedMs")!).Should().BeGreaterThanOrEqualTo(0);
        background.Output.Stderr.Should().Be("error: cancelled\n");
        BackgroundCliDriver.RunOf(context, "blocked").Should().BeNull();
        context.Resources.Names.Should().NotContain("cli blocked");
        Leaks(OpaNetActions.CaseEnd(FakeActionRequest.For("case.end", string.Empty, run))).Should().BeEmpty();
    }

    [TestMethod]
    public void Output_IsReadableWhileTheCommandRuns()
    {
        var (run, context) = Begin();
        var driver = new BackgroundCliDriver(context, ServiceSeams.Default(), new ScriptedProduct());
        driver.Start(Reader(run, "cli.start", "args: [watch]"));

        var output = driver.Output(Reader(run, "cli.output", "waitFor: '^ready$'"));

        CatalogShape.AssertMatches("cli.output", output);
        output.Value("stdout").Should().Be("ready\n");
        output.Value("stderr").Should().Be(string.Empty);
        output.Value("matches").Should().Be(1L);
        output.Value("runs").Should().Be(0L);
        BackgroundCliDriver.RunOf(context, "cli")!.StillRunning.Should().BeTrue("the command has not ended");

        var stop = driver.Stop(Reader(run, "cli.stop", string.Empty));
        stop.Value("exitCode").Should().Be(CancelledExitCode);
    }

    [TestMethod]
    public void Output_WaitsForEveryOccurrence_AcrossStdoutAndStderr()
    {
        var (run, context) = Begin();
        var product = new ScriptedProduct { Lines = 3 };
        var driver = new BackgroundCliDriver(context, ServiceSeams.Default(), product);
        driver.Start(Reader(run, "cli.start", "args: [watch]"));

        var output = driver.Output(Reader(run, "cli.output", "waitFor: 'tick'\noccurrences: 3"));

        output.Value("matches").Should().Be(3L);
        output.Value("stdout").Should().Be("ready\ntick 1\ntick 3\n");
        output.Value("stderr").Should().Be("tick 2\n");
        driver.Stop(Reader(run, "cli.stop", string.Empty));
    }

    [TestMethod]
    public void CaseEnd_CancelsAForgottenRun_AndListsItInLeaks()
    {
        var (run, context) = Begin();
        Step(run, "cli.start", "name: forgotten\n" + BlockingEval);
        var background = BackgroundCliDriver.RunOf(context, "forgotten")!;
        background.Probe!.WhenEntered("test.block").Wait(Budget).Should().BeTrue();

        var end = () => OpaNetActions.CaseEnd(FakeActionRequest.For("case.end", string.Empty, run));

        var failure = end.Should().Throw<ActionException>().Which;
        failure.Message.Should().Contain("1 resource(s) leaked").And.Contain("cli forgotten").And.Contain("without cli.stop");
        Leaks(failure.Detail).Should().Equal("cli forgotten");
        background.Exit.IsCompleted.Should().BeTrue("case.end cancelled the run and waited for it");
        background.Exit.Result.ExitCode.Should().Be((int)CancelledExitCode);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(2)]
    public void CaseEnd_ReleasesARunWhoseCommandAlreadyEnded(int exitCode)
    {
        var (run, context) = Begin();
        var driver = new BackgroundCliDriver(context, ServiceSeams.Default(), new ScriptedProduct { EndAfterReady = true, EndExitCode = exitCode });
        driver.Start(Reader(run, "cli.start", "args: [once]"));
        BackgroundCliDriver.RunOf(context, "cli")!.Exit.Wait(Budget).Should().BeTrue();

        Leaks(OpaNetActions.CaseEnd(FakeActionRequest.For("case.end", string.Empty, run))).Should().BeEmpty("a nonzero exit code is data, not a leak");
    }

    [TestMethod]
    public void CaseEnd_ReportsARunWhoseCommandCrashedAfterPrinting()
    {
        var (run, context) = Begin();
        var driver = new BackgroundCliDriver(context, ServiceSeams.Default(), new ScriptedProduct { CrashAfterReady = true });
        driver.Start(Reader(run, "cli.start", "name: crashing\nargs: [once]"));
        var background = BackgroundCliDriver.RunOf(context, "crashing")!;
        ((IAsyncResult)background.Exit).AsyncWaitHandle.WaitOne(Budget).Should().BeTrue();
        background.Exit.IsFaulted.Should().BeTrue();

        var end = () => OpaNetActions.CaseEnd(FakeActionRequest.For("case.end", string.Empty, run));

        var failure = end.Should().Throw<ActionException>().Which;
        failure.Message.Should().Contain("1 resource(s) leaked").And.Contain("crashed before case end")
            .And.Contain("InvalidDataException: the command crashed");
        Leaks(failure.Detail).Should().Equal("cli crashing");
    }

    [TestMethod]
    public void Output_ReflectsTheWorkspaceFileTheCommandReads()
    {
        using var temp = new TempDirFixture();
        File.WriteAllText(Path.Combine(temp.Path, "policy.rego"), "package p\n\nanswer := \"from the workspace file\"\n");
        var (run, context) = Begin();
        context.AddWorkspace(temp.Path, _ => { });
        Step(run, "cli.start", "args: [eval, --format, pretty, -d, policy.rego, data.p.answer]");

        var output = Step(run, "cli.output", "waitFor: 'from the workspace file'");
        var stop = Step(run, "cli.stop", string.Empty);

        output.Value("stdout").Should().Be("\"from the workspace file\"\n");
        output.Value("stderr").Should().Be(string.Empty);
        stop.Value("stopped").Should().Be(true);
        stop.Value("exitCode").Should().Be(0L);
    }

    [TestMethod]
    public void Output_AdvancesTheRunsFakeTime()
    {
        var (run, context) = Begin();
        var driver = new BackgroundCliDriver(context, ServiceSeams.Default(), new ScriptedProduct());
        driver.Start(Reader(run, "cli.start", "args: [watch]"));
        var time = BackgroundCliDriver.RunOf(context, "cli")!.FakeTime;

        driver.Output(Reader(run, "cli.output", "advanceTimeMs: 1500"));

        time.GetUtcNow().Should().Be(ServiceSeams.DefaultInstant.AddMilliseconds(1500));
        driver.Stop(Reader(run, "cli.stop", string.Empty));
    }

    [TestMethod]
    public void Output_FailsWhenTheCommandEndsBeforeTheMatch()
    {
        var (run, context) = Begin();
        var driver = new BackgroundCliDriver(context, ServiceSeams.Default(), new ScriptedProduct { EndAfterReady = true });
        driver.Start(Reader(run, "cli.start", "args: [once]"));

        var act = () => driver.Output(Reader(run, "cli.output", "waitFor: never"));

        act.Should().Throw<ActionException>().Which.Message.Should()
            .Contain("ended (exit code 0) before 'never' matched 0 of 1 time(s)").And.Contain("stdout: \"ready\n\"");
    }

    [TestMethod]
    public void Output_TimesOutWithTheStep()
    {
        var (run, context) = Begin();
        var driver = new BackgroundCliDriver(context, ServiceSeams.Default(), new ScriptedProduct());
        driver.Start(Reader(run, "cli.start", "args: [watch]"));
        using var timeout = new CancellationTokenSource();
        timeout.Cancel();

        var act = () => driver.Output(StepReader.For(FakeActionRequest.For("cli.output", "waitFor: never", run, cancellation: timeout.Token)));

        act.Should().Throw<ActionException>().Which.Message.Should().Contain("timed out").And.Contain("'never' matched 0 of 1");
        driver.Stop(Reader(run, "cli.stop", string.Empty)).Value("stopped").Should().Be(true);
    }

    [TestMethod]
    public void Stop_WhenTheCommandIgnoresCancellation_CapturesNotStoppedAndKeepsTheRun()
    {
        var (run, context) = Begin();
        using var release = new ManualResetEventSlim();
        var driver = new BackgroundCliDriver(context, ServiceSeams.Default(), new ScriptedProduct { Release = release });
        driver.Start(Reader(run, "cli.start", "args: [stubborn]"));

        var first = driver.Stop(Reader(run, "cli.stop", "waitSec: 0"));

        CatalogShape.AssertMatches("cli.stop", first);
        first.Value("stopped").Should().Be(false);
        first.Value("exitCode").Should().Be(BackgroundCliDriver.NotStoppedExitCode);
        context.Resources.Names.Should().Contain("cli cli");
        release.Set();
        var second = driver.Stop(Reader(run, "cli.stop", string.Empty));
        second.Value("stopped").Should().Be(true);
        second.Value("exitCode").Should().Be(CancelledExitCode);
    }

    [TestMethod]
    public void Start_UnderTheNameOfARunningRun_FailsTheStep()
    {
        var (run, context) = Begin();
        var driver = new BackgroundCliDriver(context, ServiceSeams.Default(), new ScriptedProduct());
        driver.Start(Reader(run, "cli.start", "name: w\nargs: [watch]"));

        var again = () => driver.Start(Reader(run, "cli.start", "name: w\nargs: [watch]"));

        again.Should().Throw<ActionException>().Which.Message.Should().Contain("a background run named 'w' is already running");
        context.Resources.Names.Count(n => n == "cli w").Should().Be(1);
        driver.Stop(Reader(run, "cli.stop", "name: w"));
    }

    [TestMethod]
    public void Start_UnderTheNameOfAnEndedRunNotStopped_SaysItEnded()
    {
        var (run, context) = Begin();
        var driver = new BackgroundCliDriver(context, ServiceSeams.Default(), new ScriptedProduct { EndAfterReady = true, EndExitCode = 2 });
        driver.Start(Reader(run, "cli.start", "name: once\nargs: [once]"));
        BackgroundCliDriver.RunOf(context, "once")!.Exit.Wait(Budget).Should().BeTrue();

        var again = () => driver.Start(Reader(run, "cli.start", "name: once\nargs: [once]"));

        again.Should().Throw<ActionException>().Which.Message.Should()
            .Contain("a background run named 'once' (opanet once) already ended (exit code 2) but was not collected with cli.stop")
            .And.NotContain("already running");
        context.Resources.Names.Count(n => n == "cli once").Should().Be(1);
        driver.Stop(Reader(run, "cli.stop", "name: once")).Value("exitCode").Should().Be(2L);
        driver.Start(Reader(run, "cli.start", "name: once\nargs: [once]"));
        driver.Stop(Reader(run, "cli.stop", "name: once")).Value("stopped").Should().Be(true);
    }

    [TestMethod]
    [DataRow("cli.output", "name: nobody")]
    [DataRow("cli.stop", "name: nobody")]
    public void OutputOrStop_OfAnUnknownRun_FailsTheStep(string action, string yaml)
    {
        var (run, _) = Begin();

        var act = () => Step(run, action, yaml);

        act.Should().Throw<ActionException>().Which.Message.Should().Contain("no background run named 'nobody' in this case");
    }

    [TestMethod]
    [DataRow("occurrences: 0", "parameter 'occurrences' is 0")]
    [DataRow("advanceTimeMs: -1", "parameter 'advanceTimeMs' is -1")]
    [DataRow("waitFor: '('", "parameter 'waitFor' is not a valid regular expression")]
    public void Output_WithAnInvalidParameter_FailsTheStep(string yaml, string message)
    {
        var (run, context) = Begin();
        var driver = new BackgroundCliDriver(context, ServiceSeams.Default(), new ScriptedProduct());
        driver.Start(Reader(run, "cli.start", "args: [watch]"));

        var act = () => driver.Output(Reader(run, "cli.output", yaml));

        act.Should().Throw<ActionException>().Which.Message.Should().Contain(message);
        driver.Stop(Reader(run, "cli.stop", string.Empty));
    }

    [TestMethod]
    public void Start_WithoutArgs_FailsTheStep()
    {
        var (run, _) = Begin();

        var act = () => Step(run, "cli.start", "name: x");

        act.Should().Throw<ActionException>().Which.Message.Should().Contain("missing required parameter(s) 'args'");
    }

    private static IEnumerable<object?> Leaks(object? capture) => (IEnumerable<object?>)((OrderedMap)capture!).Value("leaks")!;

    private static (AcceptanceRun Run, AcceptanceCase Case) Begin()
    {
        var run = FakeActionRequest.NewRun();
        return (run, run.Begin(CaseKey.From(FakeActionRequest.For("case.begin", string.Empty, run))));
    }

    private static StepReader Reader(AcceptanceRun run, string action, string yaml) =>
        StepReader.For(FakeActionRequest.For(action, yaml, run));

    private static OrderedMap Step(AcceptanceRun run, string action, string yaml)
    {
        var request = FakeActionRequest.For(action, yaml, run);
        return (OrderedMap)(action switch
        {
            "cli.start" => OpaNetActions.CliStart(request),
            "cli.output" => OpaNetActions.CliOutput(request),
            "cli.stop" => OpaNetActions.CliStop(request),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
        })!;
    }

    /// <summary>
    /// A command that prints <c>ready</c>, then <see cref="Lines"/> <c>tick</c> lines (even ones to stderr), then waits
    /// for its cancellation (or for <see cref="Release"/>, ignoring the cancellation) and exits with 130; or, with
    /// <see cref="EndAfterReady"/>, exits with <see cref="EndExitCode"/> at once; or, with <see cref="CrashAfterReady"/>,
    /// throws.
    /// </summary>
    private sealed class ScriptedProduct : IProductHost
    {
        public int Lines { get; init; }

        public bool EndAfterReady { get; init; }

        public int EndExitCode { get; init; }

        public bool CrashAfterReady { get; init; }

        public ManualResetEventSlim? Release { get; init; }

        public CliOutcome RunCli(CliSpec spec)
        {
            var console = spec.Console!;
            console.Out.WriteLine("ready");
            if (this.CrashAfterReady)
            {
                throw new InvalidDataException("the command crashed");
            }

            if (this.EndAfterReady)
            {
                return new CliOutcome(this.EndExitCode, console.Stdout, console.Stderr);
            }

            for (var i = 1; i <= this.Lines; i++)
            {
                (i % 2 == 0 ? console.Error : console.Out).WriteLine($"tick {i}");
            }

            if (this.Release is { } release)
            {
                release.Wait(Budget);
            }
            else
            {
                spec.Cancellation.WaitHandle.WaitOne(Budget);
            }

            console.Error.WriteLine("error: cancelled");
            return new CliOutcome((int)CancelledExitCode, console.Stdout, console.Stderr);
        }

        public ParseOutcome Parse(ParseSpec spec) => throw new NotSupportedException();

        public FormatOutcome Format(FormatSpec spec) => throw new NotSupportedException();

        public CompileOutcome Compile(CompileSpec spec) => throw new NotSupportedException();

        public EngineBuildOutcome BuildEngine(EngineSpec spec) => throw new NotSupportedException();

        public BundlePackOutcome PackBundle(BundlePackSpec spec) => throw new NotSupportedException();

        public BundleFilesOutcome WriteBundleFiles(BundleFilesSpec spec) => throw new NotSupportedException();

        public BundleReadOutcome ReadBundle(BundleReadSpec spec) => throw new NotSupportedException();

        public IProductStore CreateStore(string dataJson) => throw new NotSupportedException();

        public ConformanceRunOutcome RunConformance(ConformanceRunSpec spec) => throw new NotSupportedException();

        public IProductDesignerHost StartDesignerHost(DesignerHostSpec spec) => throw new NotSupportedException();

        public FuzzRunOutcome RunFuzz(FuzzRunSpec spec) => throw new NotSupportedException();

        public IReadOnlyList<string> FuzzTargetNames => throw new NotSupportedException();

        public IReadOnlyList<FuzzProgram> GenerateFuzzPrograms(int seed, int count) => throw new NotSupportedException();
    }
}
