// -----------------------------------------------------------------------
// <copyright file="ToolProcess.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Diagnostics;
using System.Text;

/// <summary>A child process <see cref="ToolDriver"/> starts: <c>dotnet tool ...</c> or the installed <c>opanet</c> shim.</summary>
/// <param name="FileName">The executable.</param>
/// <param name="Arguments">The arguments, passed one by one (never joined into a command line).</param>
/// <param name="WorkingDirectory">The working directory.</param>
/// <param name="Environment">The whole environment of the child: nothing is inherited beyond it.</param>
/// <param name="Stdin">The text written to standard input before it is closed; nothing when <see langword="null"/>.</param>
public sealed record ToolProcessSpec(
    string FileName,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    IReadOnlyDictionary<string, string> Environment,
    string? Stdin = null);

/// <summary>The outcome of a <see cref="ToolProcessSpec"/>.</summary>
/// <param name="ExitCode">The exit code; meaningless when <paramref name="Cancelled"/>.</param>
/// <param name="Stdout">Everything written to standard output.</param>
/// <param name="Stderr">Everything written to standard error.</param>
/// <param name="Cancelled">The process was killed because the token was cancelled.</param>
public sealed record ToolProcessResult(int ExitCode, string Stdout, string Stderr, bool Cancelled = false);

/// <summary>Starts a <see cref="ToolProcessSpec"/> and waits for it; the seam the gate tests replace.</summary>
public interface IToolProcessRunner
{
    /// <summary>Runs the process to its end, or kills its tree when <paramref name="cancellation"/> fires.</summary>
    /// <param name="spec">The process.</param>
    /// <param name="cancellation">Cancels the run: the process tree is killed and the result is <c>Cancelled</c>.</param>
    /// <returns>The exit code and both streams.</returns>
    ToolProcessResult Run(ToolProcessSpec spec, CancellationToken cancellation);
}

/// <summary>
/// The real <see cref="IToolProcessRunner"/>: a <see cref="Process"/> with all three streams redirected (UTF-8, no
/// byte order mark), the environment cleared and set from <see cref="ToolProcessSpec.Environment"/>, stdout and stderr
/// drained concurrently so neither pipe fills, and the whole tree killed as soon as the token is cancelled, whether the
/// run is writing stdin, waiting for the exit or draining the output. The tree is a <see cref="ProcessTree"/> (a job
/// object the process joins before it runs on Windows, a <c>setsid</c> process group on Linux), so the kill also
/// reaches descendants that outlived the started process and still hold its pipes. A cancelled run returns within about
/// four times <see cref="ReapGrace"/>.
/// </summary>
public sealed class ToolProcessRunner : IToolProcessRunner
{
    /// <summary>How long a killed process tree may take to exit and close its pipes before a cancelled run returns without it.</summary>
    public static readonly TimeSpan ReapGrace = TimeSpan.FromSeconds(10);

    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly Action<int>? started;

    /// <summary>Initializes a new instance of the <see cref="ToolProcessRunner"/> class.</summary>
    /// <param name="started">
    /// Told the id of each process this runner starts once it exists, before its streams are touched; on Windows the
    /// process is still suspended and not yet in its job, so a slow observer widens the start window a test probes.
    /// </param>
    public ToolProcessRunner(Action<int>? started = null)
    {
        this.started = started;
    }

    /// <summary>Gets the shared instance.</summary>
    public static ToolProcessRunner Instance { get; } = new();

    /// <inheritdoc/>
    public ToolProcessResult Run(ToolProcessSpec spec, CancellationToken cancellation) =>
        this.RunAsync(spec, cancellation).GetAwaiter().GetResult();

    private async Task<ToolProcessResult> RunAsync(ToolProcessSpec spec, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var info = new ProcessStartInfo(spec.FileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            WorkingDirectory = spec.WorkingDirectory,
        };
        foreach (var argument in spec.Arguments)
        {
            info.ArgumentList.Add(argument);
        }

        info.Environment.Clear();
        foreach (var (name, value) in spec.Environment)
        {
            info.Environment[name] = value;
        }

        using var tree = ProcessTree.Start(info, this.started);
        var process = tree.Process;
        var stdout = tree.Output.ReadToEndAsync(CancellationToken.None);
        var stderr = tree.Error.ReadToEndAsync(CancellationToken.None);

        // Every await is bounded by the token on its own, so cancellation returns whichever one is pending even when
        // nothing can be killed (a stdin write blocked by a descendant that escaped the tree). Killing the tree, which
        // reaches descendants that outlived the started process, is what then releases the abandoned stdin write, the
        // exit and the drain. A run whose tree was killed is Cancelled even when it then exited before an await saw the
        // token.
        var killed = false;
        ToolProcessResult? finished = null;
        var input = Task.CompletedTask;
        using (cancellation.Register(() => killed = tree.Kill()))
        {
            try
            {
                input = Task.Run(() => WriteStdinAsync(tree.Input, spec.Stdin), CancellationToken.None);
                await input.WaitAsync(cancellation).ConfigureAwait(false);
                await process.WaitForExitAsync(cancellation).ConfigureAwait(false);
                await Task.WhenAll(stdout, stderr).WaitAsync(cancellation).ConfigureAwait(false);
                finished = new ToolProcessResult(process.ExitCode, stdout.Result, stderr.Result);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                // Reaped below.
            }
        }

        if (finished is not null && !killed)
        {
            return finished;
        }

        _ = tree.Kill();
        await SettleAsync(input).ConfigureAwait(false);
        await SettleAsync(Task.Run(() => CloseQuietly(tree.Input), CancellationToken.None)).ConfigureAwait(false);
        await SettleAsync(process.WaitForExitAsync(CancellationToken.None)).ConfigureAwait(false);
        await SettleAsync(Task.WhenAll(stdout, stderr)).ConfigureAwait(false);
        return new ToolProcessResult(-1, Completed(stdout), Completed(stderr), Cancelled: true);
    }

    // Bytes straight to the pipe, so nothing is left buffered in a writer for a later close to block on.
    private static async Task WriteStdinAsync(Stream input, string? stdin)
    {
        try
        {
            if (stdin is not null)
            {
                await input.WriteAsync(Utf8.GetBytes(stdin)).ConfigureAwait(false);
                await input.FlushAsync().ConfigureAwait(false);
            }

            input.Close();
        }
        catch (IOException)
        {
            // The child exited, closed stdin or was killed before reading it all; its exit code and output tell the story.
            CloseQuietly(input);
        }
    }

    private static void CloseQuietly(Stream input)
    {
        try
        {
            input.Close();
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The pipe is already broken.
        }
    }

    // Waits at most ReapGrace: a killed tree that does not exit, or a pipe still held open, cannot hold the run.
    private static async Task SettleAsync(Task task)
    {
        _ = task.ContinueWith(static done => done.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        try
        {
            await task.WaitAsync(ReapGrace).ConfigureAwait(false);
        }
        catch (Exception error) when (error is TimeoutException or IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Returned without it.
        }
    }

    private static string Completed(Task<string> stream) => stream.IsCompletedSuccessfully ? stream.Result : string.Empty;
}