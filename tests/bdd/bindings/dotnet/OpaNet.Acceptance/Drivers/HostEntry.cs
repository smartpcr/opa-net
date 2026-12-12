// -----------------------------------------------------------------------
// <copyright file="HostEntry.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Time.Testing;
using OpaNet.Acceptance.Product;

/// <summary>
/// The designer host a case started with <c>host.start</c>: an in-memory <see cref="IProductDesignerHost"/>
/// (<c>mode: testServer</c>) or a published <see cref="DesignerHostProcess"/> (<c>mode: process</c>), with its open
/// <c>host.lsp</c> sessions. Disposing it closes the sessions, then stops the host (a process is killed).
/// </summary>
public sealed class HostEntry : IAsyncDisposable
{
    private int stopped;

    /// <summary>Initializes a new instance of the <see cref="HostEntry"/> class over an in-memory host.</summary>
    /// <param name="server">The host.</param>
    /// <param name="workspaceRoot">The workspace root the host was given, if any.</param>
    /// <param name="probe">The probe of the host's <c>services.customBuiltins</c>, disposed with the host.</param>
    /// <param name="advancingClock">The host's fake clock when it was started with <c>services.autoAdvanceMs</c>.</param>
    /// <param name="advanceStep">The <c>services.autoAdvanceMs</c> step <c>host.request</c> advances that clock by.</param>
    public HostEntry(IProductDesignerHost server, string? workspaceRoot, TestBuiltinProbe? probe = null, FakeTimeProvider? advancingClock = null, TimeSpan advanceStep = default)
    {
        this.Server = server ?? throw new ArgumentNullException(nameof(server));
        this.BaseAddress = server.BaseAddress;
        this.WorkspaceRoot = workspaceRoot;
        this.Probe = probe;
        this.AdvancingClock = advancingClock;
        this.AdvanceStep = advanceStep;
    }

    /// <summary>Initializes a new instance of the <see cref="HostEntry"/> class over a listening host process.</summary>
    public HostEntry(DesignerHostProcess process, Uri baseAddress, string? workspaceRoot)
    {
        this.Process = process ?? throw new ArgumentNullException(nameof(process));
        this.BaseAddress = baseAddress ?? throw new ArgumentNullException(nameof(baseAddress));
        this.WorkspaceRoot = workspaceRoot;
    }

    /// <summary>Gets the in-memory host, or <see langword="null"/> for a process.</summary>
    public IProductDesignerHost? Server { get; }

    /// <summary>Gets the host process, or <see langword="null"/> for an in-memory host.</summary>
    public DesignerHostProcess? Process { get; }

    /// <summary>Gets the address the host serves on.</summary>
    public Uri BaseAddress { get; }

    /// <summary>Gets the workspace root the host was given, if any.</summary>
    public string? WorkspaceRoot { get; }

    /// <summary>Gets the probe of the host's test builtins, or <see langword="null"/>.</summary>
    public TestBuiltinProbe? Probe { get; }

    /// <summary>
    /// Gets the fake clock <c>host.request</c> advances while a request is in flight (D-46 (b)), or <see langword="null"/>
    /// on a host started without <c>services.autoAdvanceMs</c>.
    /// </summary>
    public FakeTimeProvider? AdvancingClock { get; }

    /// <summary>Gets the step each in-flight advance of <see cref="AdvancingClock"/> moves it by.</summary>
    public TimeSpan AdvanceStep { get; }

    /// <summary>Gets the open <c>host.lsp</c> sessions by name.</summary>
    public ConcurrentDictionary<string, LspSession> Sessions { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets whether the host still runs: a process that has not exited, or an in-memory host not yet stopped.</summary>
    public bool StillRunning => this.Process is { } process ? !process.HasExited : Volatile.Read(ref this.stopped) == 0;

    /// <summary>Returns a client for the host; the caller disposes it.</summary>
    public HttpClient CreateClient() =>
        this.Server?.CreateClient() ?? new HttpClient(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = this.BaseAddress };

    /// <summary>Opens a WebSocket to the host's <c>/lsp</c>.</summary>
    public async Task<WebSocket> ConnectLspAsync(CancellationToken cancellationToken)
    {
        if (this.Server is { } server)
        {
            return await server.ConnectLspAsync(cancellationToken).ConfigureAwait(false);
        }

        var client = new ClientWebSocket();
        try
        {
            await client.ConnectAsync(new UriBuilder(this.BaseAddress) { Scheme = "ws", Path = "lsp" }.Uri, cancellationToken).ConfigureAwait(false);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    /// <summary>Closes the sessions and stops the host; returns its exit code (0 for an in-memory host).</summary>
    /// <param name="kill">Whether to kill a process rather than ask it to stop.</param>
    /// <param name="budget">How long a graceful stop may take before the process is killed.</param>
    public async Task<int> StopAsync(bool kill, TimeSpan budget)
    {
        foreach (var name in this.Sessions.Keys)
        {
            if (this.Sessions.TryRemove(name, out var session))
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }
        }

        if (this.Process is { } process)
        {
            // Idempotent: a repeat (host.stop, then case.end) gets the first stop's exit code.
            Volatile.Write(ref this.stopped, 1);
            return await process.StopAsync(kill, budget).ConfigureAwait(false);
        }

        if (Interlocked.Exchange(ref this.stopped, 1) != 0)
        {
            return 0;
        }

        await this.Server!.DisposeAsync().ConfigureAwait(false);
        this.Probe?.Dispose();
        return 0;
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync() => await this.StopAsync(kill: true, TimeSpan.Zero).ConfigureAwait(false);
}

/// <summary>
/// The published designer host (<c>dotnet OpaNet.Designer.Host.dll --urls http://127.0.0.1:0</c>), with its output
/// collected. <see cref="Listening"/> completes from the <c>Now listening on:</c> line as it is written, never on a
/// poll, and fails when the process exits first.
/// </summary>
public sealed partial class DesignerHostProcess
{
    private const int SigTerm = 15;

    private readonly Process process;
    private readonly StringBuilder output = new();
    private readonly TaskCompletionSource<Uri> listening = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Guards the hand-over from the live Process to the recorded exit code: once StopAsync disposes the Process,
    // HasExited and ExitCode answer from `exitCode`, so ResourceStack's running check after case.end stays valid.
    private readonly object gate = new();
    private int? exitCode;
    private Task<int>? stopping;

    private DesignerHostProcess(Process process)
    {
        this.process = process;
    }

    /// <summary>Gets the address from the first <c>Now listening on:</c> line; faults when the process exits first.</summary>
    public Task<Uri> Listening => this.listening.Task;

    /// <summary>Gets the process id, recorded when the process started.</summary>
    public int Pid { get; private set; }

    /// <summary>Gets whether the process has exited; stays <see langword="true"/> once <see cref="StopAsync"/> released it.</summary>
    public bool HasExited
    {
        get
        {
            lock (this.gate)
            {
                return this.exitCode is not null || this.process.HasExited;
            }
        }
    }

    /// <summary>Gets the exit code; valid once <see cref="HasExited"/>, also after <see cref="StopAsync"/> released the process.</summary>
    public int ExitCode
    {
        get
        {
            lock (this.gate)
            {
                return this.exitCode ?? this.process.ExitCode;
            }
        }
    }

    /// <summary>Gets the output written so far, standard output and error interleaved.</summary>
    public string Output
    {
        get
        {
            lock (this.output)
            {
                return this.output.ToString();
            }
        }
    }

    /// <summary>Starts <c>dotnet <paramref name="hostDll"/> --urls http://127.0.0.1:0 <paramref name="args"/></c>.</summary>
    /// <param name="hostDll">The full path of the published <c>OpaNet.Designer.Host.dll</c>.</param>
    /// <param name="args">Further arguments, such as <c>--Designer:EvalEnabled=false</c>.</param>
    /// <param name="environment">Variables set on the child only.</param>
    public static DesignerHostProcess Start(string hostDll, IEnumerable<string> args, IReadOnlyDictionary<string, string> environment)
    {
        ArgumentException.ThrowIfNullOrEmpty(hostDll);
        var start = new ProcessStartInfo(DotnetHost())
        {
            WorkingDirectory = Path.GetDirectoryName(hostDll)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(hostDll);
        start.ArgumentList.Add("--urls");
        start.ArgumentList.Add("http://127.0.0.1:0");
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        foreach (var (name, value) in environment)
        {
            start.Environment[name] = value;
        }

        var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        var host = new DesignerHostProcess(process);
        process.OutputDataReceived += (_, e) => host.OnLine(e.Data);
        process.ErrorDataReceived += (_, e) => host.OnLine(e.Data);
        process.Exited += (_, _) => host.listening.TrySetException(
            new InvalidOperationException($"the designer host exited with code {ExitCodeOf(process)} before it listened"));
        process.Start();
        host.Pid = process.Id;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return host;
    }

    /// <summary>Stops the process: SIGTERM and up to <paramref name="budget"/> on Unix, then a kill.</summary>
    /// <param name="kill">Whether to kill at once. Windows has no console interrupt for a child, so it always kills.</param>
    /// <param name="budget">How long a graceful stop may take.</param>
    /// <returns>The exit code. A second call, concurrent or later, returns the first call's result.</returns>
    public Task<int> StopAsync(bool kill, TimeSpan budget)
    {
        lock (this.gate)
        {
            if (this.stopping is null || this.stopping.IsFaulted)
            {
                this.stopping = this.StopCoreAsync(kill, budget);
            }

            return this.stopping;
        }
    }

    // `dotnet test` and the SDK set DOTNET_HOST_PATH to the muxer that runs them; any other runner finds it on PATH.
    private static string DotnetHost() =>
        Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } path && File.Exists(path) ? path : "dotnet";

    [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static extern int Kill(int pid, int signal);

    [GeneratedRegex(@"Now listening on: (?<url>http://127\.0\.0\.1:[0-9]+)", RegexOptions.CultureInvariant)]
    private static partial Regex ListeningLine();

    private async Task<int> StopCoreAsync(bool kill, TimeSpan budget)
    {
        await Task.Yield();
        if (!this.process.HasExited)
        {
            if (!kill && !OperatingSystem.IsWindows() && budget > TimeSpan.Zero && Kill(this.Pid, SigTerm) == 0)
            {
                using var wait = new CancellationTokenSource(budget);
                try
                {
                    await this.process.WaitForExitAsync(wait.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Did not stop in time; killed below.
                }
            }

            if (!this.process.HasExited)
            {
                this.process.Kill(entireProcessTree: true);
            }
        }

        await this.process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        var code = this.process.ExitCode;
        lock (this.gate)
        {
            // Record the exit code before releasing the handle, so a reader holding the gate never sees a disposed
            // Process without it; a failure above keeps the live Process for a retry.
            this.exitCode = code;
        }

        this.process.Dispose();
        return code;
    }

    // The Exited event runs under the Process's own lock, so it reads the code directly rather than through the gate.
    private static string ExitCodeOf(Process process)
    {
        try
        {
            return process.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (InvalidOperationException)
        {
            return "(unknown)";
        }
    }

    private void OnLine(string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (this.output)
        {
            this.output.AppendLine(line);
        }

        if (ListeningLine().Match(line) is { Success: true } match)
        {
            this.listening.TrySetResult(new Uri(match.Groups["url"].Value + "/"));
        }
    }
}
