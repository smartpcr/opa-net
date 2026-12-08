// -----------------------------------------------------------------------
// <copyright file="ChildProcess.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Diagnostics;

/// <summary>
/// Runs a child process to completion under one deadline: both redirected streams are drained concurrently (a full pipe
/// cannot stall the child), and on timeout or any failure the whole process tree is killed and reaped.
/// </summary>
internal static class ChildProcess
{
    /// <summary>Runs <paramref name="start"/> and returns its exit code and output.</summary>
    /// <param name="start">The process to start; its output and error are redirected here.</param>
    /// <param name="deadline">How long the process may run, output included.</param>
    /// <param name="started">Called with the started process, before any wait.</param>
    /// <returns>The exit code, standard output and standard error.</returns>
    /// <exception cref="TimeoutException">The process did not finish within <paramref name="deadline"/>; it was killed.</exception>
    public static async Task<(int ExitCode, string Output, string Error)> RunAsync(
        ProcessStartInfo start, TimeSpan deadline, Action<Process>? started = null)
    {
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.UseShellExecute = false;

        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{start.FileName} did not start.");
        using var timeout = new CancellationTokenSource(deadline);
        try
        {
            started?.Invoke(process);
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            await Task.WhenAll(output, error, process.WaitForExitAsync(timeout.Token)).ConfigureAwait(false);
            return (process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw new TimeoutException($"{start.FileName} {string.Join(' ', start.ArgumentList)} did not finish within {deadline}; it was killed.");
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
            }
        }
    }
}
