// -----------------------------------------------------------------------
// <copyright file="BackgroundCliRun.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using Microsoft.Extensions.Time.Testing;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <summary>
/// One <c>cli.start</c> run (architecture 4.4): an <c>opanet</c> command running on a <see cref="Task"/> with its own
/// <see cref="CancellationTokenSource"/>, <see cref="SynchronizedConsole"/> and <see cref="FakeTimeProvider"/>. It is
/// pushed on the case's <c>ResourceStack</c>; <c>cli.stop</c> takes it back. Disposing a run that is still alive (a
/// <c>cli.start</c> without <c>cli.stop</c>) cancels it, waits for it and then throws, so <c>case.end</c> lists it in
/// <c>leaks</c>. A run whose command already ended with an exit code is released cleanly; one whose command threw
/// (the task faulted) throws too, so the crash is a leak rather than a passing case.
/// </summary>
public sealed class BackgroundCliRun : IAsyncDisposable
{
    /// <summary>How long <c>case.end</c> waits for a forgotten run to end after cancelling it.</summary>
    public static readonly TimeSpan StopBudget = TimeSpan.FromSeconds(10);

    private readonly CancellationTokenSource cancellation;
    private readonly TestBuiltinProbe? probe;
    private int released;

    /// <summary>Initializes a new instance of the <see cref="BackgroundCliRun"/> class and starts the command.</summary>
    /// <param name="name">The run's name in the case.</param>
    /// <param name="spec">The command; its <see cref="CliSpec.Console"/> and <see cref="CliSpec.Cancellation"/> are set here.</param>
    /// <param name="product">Runs the command.</param>
    /// <param name="probe">The probe of the run's test builtins, released with the run; or <see langword="null"/>.</param>
    public BackgroundCliRun(string name, CliSpec spec, IProductHost product, TestBuiltinProbe? probe = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(product);
        this.Name = name;
        this.Args = spec.Args;
        this.FakeTime = spec.Seams.TimeProvider;
        this.probe = probe;
        this.cancellation = new CancellationTokenSource();
        var running = spec with { Console = this.Output, Cancellation = this.cancellation.Token };

        // Not bound to the token: a cancelled run still runs to its exit code.
        this.Exit = Task.Run(() => product.RunCli(running), CancellationToken.None);
    }

    /// <summary>Gets the run's name in the case.</summary>
    public string Name { get; }

    /// <summary>Gets the command line.</summary>
    public IReadOnlyList<string> Args { get; }

    /// <summary>Gets the console the command writes to, readable while it runs.</summary>
    public SynchronizedConsole Output { get; } = new();

    /// <summary>Gets the fake clock the command's <c>CliRunContext.TimeProvider</c> reads (<c>cli.output advanceTimeMs</c>).</summary>
    public FakeTimeProvider FakeTime { get; }

    /// <summary>Gets the command, completing with its outcome when it ends.</summary>
    public Task<CliOutcome> Exit { get; }

    /// <summary>Gets the probe of the run's test builtins (<c>customBuiltins</c>), or <see langword="null"/>.</summary>
    public TestBuiltinProbe? Probe => this.probe;

    /// <summary>Gets whether the command is still running.</summary>
    public bool StillRunning => !this.Exit.IsCompleted;

    /// <summary>Gets the command line as text, for messages.</summary>
    public string CommandLine => "opanet " + string.Join(' ', this.Args);

    /// <summary>Asks the command to stop (<c>CliRunContext.Cancellation</c>); a no-op once the run is released.</summary>
    public void Cancel()
    {
        if (Volatile.Read(ref this.released) == 0)
        {
            try
            {
                this.cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Released concurrently: the command has ended.
            }
        }
    }

    /// <summary>Describes how the command ended: its exit code, or the exception that escaped it.</summary>
    public string DescribeExit() => this.Exit.Status switch
    {
        TaskStatus.RanToCompletion => $"exit code {this.Exit.Result.ExitCode}",
        TaskStatus.Faulted => $"{this.Exit.Exception!.InnerException!.GetType().Name}: {this.Exit.Exception.InnerException.Message}",
        TaskStatus.Canceled => "cancelled before it started",
        _ => "still running",
    };

    /// <summary>
    /// Cancels the command if it still runs and waits for it; throws when it was still running, so the case reports
    /// the run as a leak.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        var wasRunning = this.StillRunning;
        if (wasRunning)
        {
            this.Cancel();
            try
            {
                await this.Exit.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Reported through DescribeExit below.
            }
        }

        this.Release();
        if (wasRunning)
        {
            throw new InvalidOperationException(
                $"background run '{this.Name}' ({this.CommandLine}) was still running at case end without cli.stop; cancelled it ({this.DescribeExit()})");
        }

        // A nonzero exit code is the command's data; an exception escaping the command is a crash the case must not pass.
        if (this.Exit.Status != TaskStatus.RanToCompletion)
        {
            throw new InvalidOperationException(
                $"background run '{this.Name}' ({this.CommandLine}) crashed before case end: {this.DescribeExit()}");
        }
    }

    /// <summary>Releases the token source and the probe once the command has ended.</summary>
    internal void Release()
    {
        if (Interlocked.Exchange(ref this.released, 1) == 0)
        {
            this.cancellation.Dispose();
            this.probe?.Dispose();
        }
    }
}
