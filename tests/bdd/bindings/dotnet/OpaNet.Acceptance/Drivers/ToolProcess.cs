// -----------------------------------------------------------------------
// <copyright file="ToolProcess.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.ComponentModel;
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
/// run is writing stdin, waiting for the exit or draining the output; a cancelled run returns within about twice
/// <see cref="ReapGrace"/>.
/// </summary>
public sealed class ToolProcessRunner : IToolProcessRunner
{
    /// <summary>How long a killed process tree may take to exit and close its pipes before a cancelled run returns without it.</summary>
    public static readonly TimeSpan ReapGrace = TimeSpan.FromSeconds(10);

    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Gets the shared instance.</summary>
    public static ToolProcessRunner Instance { get; } = new();

    /// <inheritdoc/>
    public ToolProcessResult Run(ToolProcessSpec spec, CancellationToken cancellation) =>
        RunAsync(spec, cancellation).GetAwaiter().GetResult();

    private static async Task<ToolProcessResult> RunAsync(ToolProcessSpec spec, CancellationToken cancellation)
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

        using var process = Process.Start(info)
            ?? throw new InvalidOperationException($"{spec.FileName} did not start");
        var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);

        // Killing the tree on cancellation is what ends a stdin write the child never reads, the wait for its exit and
        // a drain a descendant holds open: every await below is released by it, whichever one is pending. A run whose
        // tree was killed is Cancelled even when it then exited before an await saw the token.
        var killed = false;
        ToolProcessResult? finished = null;
        using (cancellation.Register(() => killed = Kill(process)))
        {
            try
            {
                await WriteStdinAsync(process, spec.Stdin).ConfigureAwait(false);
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

        _ = Kill(process);
        CloseQuietly(process.StandardInput);
        await SettleAsync(process.WaitForExitAsync(CancellationToken.None)).ConfigureAwait(false);
        await SettleAsync(Task.WhenAll(stdout, stderr)).ConfigureAwait(false);
        return new ToolProcessResult(-1, Completed(stdout), Completed(stderr), Cancelled: true);
    }

    // Bytes straight to the pipe, so nothing is left buffered in the writer for a later close to block on.
    private static async Task WriteStdinAsync(Process process, string? stdin)
    {
        try
        {
            if (stdin is not null)
            {
                await process.StandardInput.BaseStream.WriteAsync(Utf8.GetBytes(stdin)).ConfigureAwait(false);
                await process.StandardInput.BaseStream.FlushAsync().ConfigureAwait(false);
            }

            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // The child exited, closed stdin or was killed before reading it all; its exit code and output tell the story.
            CloseQuietly(process.StandardInput);
        }
    }

    // True when this call killed it; false when it had already exited.
    private static bool Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                return true;
            }
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // It exited between the check and the kill.
        }

        return false;
    }

    private static void CloseQuietly(StreamWriter writer)
    {
        try
        {
            writer.Close();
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