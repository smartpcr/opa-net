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
/// drained concurrently so neither pipe fills, and the whole tree killed on cancellation.
/// </summary>
public sealed class ToolProcessRunner : IToolProcessRunner
{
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
        try
        {
            if (spec.Stdin is not null)
            {
                await process.StandardInput.WriteAsync(spec.Stdin).ConfigureAwait(false);
            }
        }
        catch (IOException)
        {
            // The child exited (or closed stdin) before reading it all; its exit code and output tell the story.
        }
        finally
        {
            process.StandardInput.Close();
        }

        try
        {
            await process.WaitForExitAsync(cancellation).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // It exited between the cancellation and the kill.
            }

            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            return new ToolProcessResult(-1, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false), Cancelled: true);
        }

        return new ToolProcessResult(process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
    }
}
