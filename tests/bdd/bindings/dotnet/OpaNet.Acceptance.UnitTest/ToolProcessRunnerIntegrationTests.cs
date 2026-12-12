// -----------------------------------------------------------------------
// <copyright file="ToolProcessRunnerIntegrationTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Diagnostics;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Drivers;

/// <summary>
/// Stage 6.2: the real <see cref="ToolProcessRunner"/> against a real process tree. ci-only: it starts processes, so the
/// project filter keeps it off the gate and <c>acceptance-process</c> runs it on <c>ubuntu-latest</c> and
/// <c>windows-latest</c>.
/// </summary>
[TestClass]
[TestCategory("ci-only")]
public sealed class ToolProcessRunnerIntegrationTests
{
    [TestMethod]
    public void Cancelled_WhileAChildIgnoresALargeStdin_KillsTheWholeTree_AndReturnsPromptly()
    {
        // A shell that never reads stdin and starts a long-lived child holding stdout: the stdin write blocks once the
        // pipe is full, and stdout is drained only when the grandchild is dead too.
        var spec = new ToolProcessSpec(
            OperatingSystem.IsWindows() ? Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe" : "/bin/sh",
            OperatingSystem.IsWindows() ? ["/d", "/c", "echo started&& ping -n 300 127.0.0.1"] : ["-c", "echo started; sleep 300"],
            Path.GetTempPath(),
            ToolDriver.LaunchEnvironment(Environment.GetEnvironmentVariables()),
            new string('x', 16 * 1024 * 1024));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var elapsed = Stopwatch.StartNew();

        var result = ToolProcessRunner.Instance.Run(spec, cancellation.Token);

        elapsed.Stop();
        result.Cancelled.Should().BeTrue();
        elapsed.Elapsed.Should().BeLessThan(
            TimeSpan.FromSeconds(3) + (2 * ToolProcessRunner.ReapGrace),
            "cancellation ends the stdin write, the wait and the drain, each bounded by the reap grace");
        result.Stdout.Should().StartWith("started", "stdout reached its end, so no process of the tree still holds it");
    }

    [TestMethod]
    public async Task Cancelled_AfterTheChildExited_KillsTheDescendantHoldingStdin_AndReturnsPromptly()
    {
        // The started shell starts a descendant that writes "ready" and then its own id to a pidfile in a scratch
        // directory only this test knows, holds stdin unread (so the 16 MB write blocks) and stdout open, and then the
        // shell exits: Process.Kill(entireProcessTree) finds no live parent to walk from here.
        var scratch = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "opanet-tree-" + Guid.NewGuid().ToString("N")));
        var pidFile = Path.Combine(scratch.FullName, "descendant.pid");
        string fileName;
        string[] arguments;
        if (OperatingSystem.IsWindows())
        {
            var script = Path.Combine(scratch.FullName, "descendant.cmd");
            File.WriteAllText(
                script,
                "@echo off\r\nstart \"\" /b \"%SystemRoot%\\System32\\WindowsPowerShell\\v1.0\\powershell.exe\" -NoLogo -NoProfile -NonInteractive"
                + " -Command \"[Console]::Out.WriteLine('ready'); [Console]::Out.Flush(); Set-Content -LiteralPath '%~dp0descendant.pid' -Value $PID; Start-Sleep -Seconds 300\"\r\n");
            fileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            arguments = ["/d", "/c", script];
        }
        else
        {
            fileName = "/bin/sh";
            arguments = ["-c", "exec 3<&0; echo ready; sleep 300 <&3 3<&- & echo $! > \"$0\"; exit 0", pidFile];
        }

        var spec = new ToolProcessSpec(
            fileName,
            arguments,
            scratch.FullName,
            ToolDriver.LaunchEnvironment(Environment.GetEnvironmentVariables()),
            new string('x', 16 * 1024 * 1024));

        // The launch-order race, held open on purpose: the observer runs between creating the process and adding it to
        // its job (Windows) and blocks long enough for the descendant to start if the process could already run.
        var parent = 0;
        var startedEarly = false;
        var runner = new ToolProcessRunner(pid =>
        {
            Volatile.Write(ref parent, pid);
            using var pause = new ManualResetEventSlim();
            var window = Stopwatch.StartNew();
            while (window.Elapsed < LaunchWindow && !(startedEarly = File.Exists(pidFile)))
            {
                pause.Wait(100);
            }
        });
        using var cancellation = new CancellationTokenSource();
        var run = Task.Run(() => runner.Run(spec, cancellation.Token));
        Process? descendant = null;
        try
        {
            var waited = Stopwatch.StartNew();
            while (waited.Elapsed < TimeSpan.FromSeconds(60)
                && !(Volatile.Read(ref parent) != 0 && !IsAlive(parent) && descendant is not null && !descendant.HasExited))
            {
                descendant ??= OwnedDescendant(pidFile);
                await Task.Delay(100);
            }

            if (OperatingSystem.IsWindows())
            {
                startedEarly.Should().BeFalse("the process runs no code, so starts no descendant, before it is in its job");
            }

            parent.Should().NotBe(0, "the runner reports the process it starts");
            IsAlive(parent).Should().BeFalse("the started process exits before the run is cancelled");
            descendant.Should().NotBeNull("the started process leaves a descendant behind, which writes the test's pidfile");
            descendant!.HasExited.Should().BeFalse("the descendant outlives the started process");
            run.IsCompleted.Should().BeFalse("the descendant holds stdin unread and stdout open");

            var elapsed = Stopwatch.StartNew();
            cancellation.Cancel();
            var result = await run.WaitAsync(TimeSpan.FromSeconds(60)); // the independent watchdog: a hang throws here
            elapsed.Stop();

            result.Cancelled.Should().BeTrue();
            elapsed.Elapsed.Should().BeLessThan(2 * ToolProcessRunner.ReapGrace, "killing the descendant releases the stdin write and the drain");
            var dying = Stopwatch.StartNew();
            while (!descendant.HasExited && dying.Elapsed < TimeSpan.FromSeconds(10))
            {
                await Task.Delay(100);
            }

            descendant.HasExited.Should().BeTrue("the cancelled run kills the descendant that outlived its parent");
            result.Stdout.Should().Contain("ready", "stdout reached its end, so the descendant no longer holds it");
        }
        finally
        {
            cancellation.Cancel();
            if (descendant is not null)
            {
                KillQuietly(descendant);
                descendant.Dispose();
            }

            await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(30)));
            scratch.Delete(recursive: true);
        }
    }

    private static TimeSpan LaunchWindow => TimeSpan.FromSeconds(OperatingSystem.IsWindows() ? 8 : 3);

    // The process whose id the test's own descendant wrote to the test's own pidfile, opened at once (on Windows the
    // open handle pins the id) and kept only when it is the program the test started.
    private static Process? OwnedDescendant(string pidFile)
    {
        string text;
        try
        {
            text = File.Exists(pidFile) ? File.ReadAllText(pidFile).Trim() : string.Empty;
        }
        catch (IOException)
        {
            return null; // Still being written.
        }

        if (!int.TryParse(text, out var pid))
        {
            return null;
        }

        Process process;
        try
        {
            process = Process.GetProcessById(pid);
        }
        catch (ArgumentException)
        {
            return null;
        }

        var expected = OperatingSystem.IsWindows() ? "powershell" : "sleep";
        string name;
        try
        {
            _ = process.HasExited; // Opens the process now.
            name = process.ProcessName;
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            process.Dispose();
            return null;
        }

        if (string.Equals(name, expected, StringComparison.OrdinalIgnoreCase))
        {
            return process;
        }

        process.Dispose();
        throw new AssertFailedException($"pid {pid} in the test's pidfile is {name}, not the {expected} the test started");
    }

    private static bool IsAlive(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private static void KillQuietly(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone.
        }
    }
}