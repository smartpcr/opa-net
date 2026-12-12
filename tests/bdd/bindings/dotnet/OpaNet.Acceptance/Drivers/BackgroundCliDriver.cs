// -----------------------------------------------------------------------
// <copyright file="BackgroundCliDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Diagnostics;
using System.Text.RegularExpressions;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <summary>
/// <c>cli.start</c>, <c>cli.output</c> and <c>cli.stop</c> (architecture 4.4): <c>CliApp.Run(args, CliRunContext)</c>
/// on a <see cref="Task"/>, as <c>cli.run</c> runs it (workspace or in-memory view, <c>env</c>, <c>services</c>,
/// <c>customBuiltins</c>), with a <see cref="SynchronizedConsole"/>, its own <see cref="CancellationTokenSource"/> and
/// the case's <c>FakeTimeProvider</c>. Each run is a <see cref="BackgroundCliRun"/> on the case's
/// <c>ResourceStack</c> under <c>cli &lt;name&gt;</c>, so a run nobody stopped is cancelled and reported by
/// <c>case.end</c>.
/// </summary>
public sealed class BackgroundCliDriver : AcceptanceDriver
{
    /// <summary>The prefix of a run's key in <see cref="AcceptanceCase.Items"/>.</summary>
    public const string ItemPrefix = "cli:";

    /// <summary>The <c>exitCode</c> <c>cli.stop</c> captures when the command did not end within <c>waitSec</c>.</summary>
    public const long NotStoppedExitCode = -1;

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(2);

    private readonly IProductHost product;

    /// <summary>Initializes a new instance of the <see cref="BackgroundCliDriver"/> class.</summary>
    /// <param name="context">The case.</param>
    /// <param name="seams">The deterministic services; <c>cli.start</c> builds its own from <c>services</c>.</param>
    /// <param name="product">The product; <see cref="ProductLoadContext.Host"/> when <see langword="null"/>.</param>
    public BackgroundCliDriver(AcceptanceCase context, ServiceSeams seams, IProductHost? product = null)
        : base(context, seams)
    {
        this.product = product ?? ProductLoadContext.Host;
    }

    /// <summary>Returns the background run <paramref name="name"/> of <paramref name="context"/>, or <see langword="null"/>.</summary>
    public static BackgroundCliRun? RunOf(AcceptanceCase context, string name)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Items.TryGetValue(ItemPrefix + name, out var item) ? item as BackgroundCliRun : null;
    }

    /// <summary><c>cli.start</c>: starts the command and captures <c>{ name }</c>.</summary>
    public OrderedMap Start(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var name = step.Text("name")!;
        var args = CliDriver.ReadArgs(step);
        var environment = CliDriver.ReadEnvironment(step);
        var testBuiltins = step.TestBuiltins("customBuiltins");
        var seams = ServiceSeams.From(
            ServicesSpec.Parse(step.Map("services"), $"{step.Action}.services"),
            stub => HttpStubDriver.ClientHandler(this.Case, stub));
        var directory = new CliDriver(this.Case, this.Seams, this.product).WorkingDirectory(step);
        var key = ItemPrefix + name;
        if (this.Case.Items.ContainsKey(key))
        {
            throw this.NameTaken(step, name);
        }

        var probe = testBuiltins.Count > 0 ? new TestBuiltinProbe(testBuiltins.Select(b => b.Name)) : null;
        var spec = new CliSpec(args, directory, null, null, environment, seams, testBuiltins, probe);
        var run = new BackgroundCliRun(name, spec, this.product, probe);
        var added = false;
        try
        {
            if (!this.Case.Items.TryAdd(key, run))
            {
                throw this.NameTaken(step, name);
            }

            added = true;
            this.Case.Resources.Push($"cli {name}", run, () => run.StillRunning, BackgroundCliRun.StopBudget);
        }
        catch
        {
            if (added)
            {
                this.Case.Items.TryRemove(new KeyValuePair<string, object>(key, run));
            }

            run.Cancel();
            _ = run.Exit.ContinueWith(_ => run.Release(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            throw;
        }

        return CaptureBuilder.For(step.Spec).Set("name", name).Build();
    }

    /// <summary>
    /// <c>cli.output</c>: advances the run's fake time by <c>advanceTimeMs</c>, waits until <c>waitFor</c> matched
    /// <c>occurrences</c> times in stdout and stderr together (woken by each write, never polled on a sleep), and
    /// captures <c>{ stdout, stderr, matches, runs }</c>. <c>runs</c> is 1 once the command has ended and 0 while it
    /// runs, until <c>test --watch</c> (PG-19) reports its own runs. Fails when the command ends before the match, and
    /// times out with the step.
    /// </summary>
    public OrderedMap Output(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var run = this.Running(step);
        var occurrences = step.Integer("occurrences") ?? 1;
        if (occurrences < 1)
        {
            throw step.Fail($"parameter 'occurrences' is {occurrences}; it must be at least 1");
        }

        if (step.Integer("advanceTimeMs") is { } ms)
        {
            if (ms < 0)
            {
                throw step.Fail($"parameter 'advanceTimeMs' is {ms}; it must not be negative");
            }

            run.FakeTime.Advance(TimeSpan.FromMilliseconds(ms));
        }

        var pattern = step.Text("waitFor");
        var regex = pattern is null ? null : Compile(step, pattern);
        while (true)
        {
            // Taken before the snapshot, so a write between the snapshot and the wait still wakes the wait; and an
            // ended command's output is final once IsCompleted was read.
            var changed = run.Output.Changed;
            var ended = run.Exit.IsCompleted;
            var (stdout, stderr) = run.Output.Snapshot();
            var matches = regex is null ? 0 : regex.Count(stdout) + regex.Count(stderr);
            if (regex is null || matches >= occurrences)
            {
                return CaptureBuilder.For(step.Spec)
                    .Set("stdout", stdout)
                    .Set("stderr", stderr)
                    .Set("matches", (long)matches)
                    .Set("runs", ended ? 1L : 0L)
                    .Build();
            }

            var progress = $"'{pattern}' matched {matches} of {occurrences} time(s); stdout: {Quote(stdout)}; stderr: {Quote(stderr)}";
            if (ended)
            {
                throw step.Fail($"background run '{run.Name}' ({run.CommandLine}) ended ({run.DescribeExit()}) before {progress}");
            }

            try
            {
                Task.WaitAny([changed, run.Exit], step.Request.Cancellation);
            }
            catch (OperationCanceledException)
            {
                throw HandlerErrors.TimedOut(step.Request, $"background run '{run.Name}': {progress}");
            }
        }
    }

    /// <summary>
    /// <c>cli.stop</c>: cancels the command, waits up to <c>waitSec</c> for it and captures
    /// <c>{ stopped, exitCode, elapsedMs }</c>. A stopped run is taken off the case's resources. A run that did not
    /// end in time captures <c>stopped: false</c> and <see cref="NotStoppedExitCode"/> and stays on them, so
    /// <c>case.end</c> reports it.
    /// </summary>
    public OrderedMap Stop(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var run = this.Running(step);
        var waitSec = step.Integer("waitSec") ?? 5;
        if (waitSec < 0)
        {
            throw step.Fail($"parameter 'waitSec' is {waitSec}; it must not be negative");
        }

        var watch = Stopwatch.StartNew();
        run.Cancel();
        var stopped = ((IAsyncResult)run.Exit).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(waitSec));
        var elapsedMs = watch.Elapsed.TotalMilliseconds;
        var capture = CaptureBuilder.For(step.Spec).Set("stopped", stopped).Set("elapsedMs", elapsedMs);
        if (!stopped)
        {
            return capture.Set("exitCode", NotStoppedExitCode).Build();
        }

        this.Case.Resources.Remove(run);
        this.Case.Items.TryRemove(new KeyValuePair<string, object>(ItemPrefix + run.Name, run));
        run.Release();
        if (run.Exit.Status != TaskStatus.RanToCompletion)
        {
            throw step.Fail($"background run '{run.Name}' ({run.CommandLine}) failed: {run.DescribeExit()}");
        }

        return capture.Set("exitCode", (long)run.Exit.Result.ExitCode).Build();
    }

    private static Regex Compile(StepReader step, string pattern)
    {
        try
        {
            return new Regex(pattern, RegexOptions.CultureInvariant, MatchTimeout);
        }
        catch (ArgumentException e)
        {
            throw step.Fail($"parameter 'waitFor' is not a valid regular expression: {e.Message}");
        }
    }

    private static string Quote(string text) => text.Length == 0 ? "(empty)" : $"\"{text}\"";

    /// <summary>
    /// The failure of a <c>cli.start</c> whose name is still held: a run keeps its name until <c>cli.stop</c> collects
    /// it, even after its command has ended.
    /// </summary>
    private Exception NameTaken(StepReader step, string name)
    {
        if (RunOf(this.Case, name) is { StillRunning: false } ended)
        {
            return step.Fail(
                $"a background run named '{name}' ({ended.CommandLine}) already ended ({ended.DescribeExit()}) but was not collected with cli.stop; stop it with cli.stop before reusing the name");
        }

        return step.Fail($"a background run named '{name}' is already running in this case; stop it with cli.stop first");
    }

    private BackgroundCliRun Running(StepReader step)
    {
        var name = step.Text("name")!;
        return RunOf(this.Case, name)
            ?? throw step.Fail($"no background run named '{name}' in this case; start it with cli.start");
    }
}
