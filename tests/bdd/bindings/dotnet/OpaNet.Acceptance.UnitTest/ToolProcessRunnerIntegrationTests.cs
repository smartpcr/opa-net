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
        // The started shell exits at once, leaving a descendant that holds stdin unread (so the 16 MB write blocks)
        // and stdout open. Process.Kill(entireProcessTree) finds no live parent to walk from here.
        var scratch = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "opanet-tree-" + Guid.NewGuid().ToString("N")));
        var pidFile = Path.Combine(scratch.FullName, "descendant.pid");
        var pingsBefore = OperatingSystem.IsWindows() ? PingIds() : [];
        var spec = new ToolProcessSpec(
            OperatingSystem.IsWindows() ? Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe" : "/bin/sh",
            OperatingSystem.IsWindows()
                ? ["/d", "/c", "start /b ping -n 300 127.0.0.1"]
                : ["-c", "exec 3<&0; sleep 300 <&3 3<&- & echo $! > \"$0\"; echo started; exit 0", pidFile],
            scratch.FullName,
            ToolDriver.LaunchEnvironment(Environment.GetEnvironmentVariables()),
            new string('x', 16 * 1024 * 1024));
        var parent = 0;
        var runner = new ToolProcessRunner(pid => Volatile.Write(ref parent, pid));
        using var cancellation = new CancellationTokenSource();
        var run = Task.Run(() => runner.Run(spec, cancellation.Token));
        var descendant = 0;
        try
        {
            var waited = Stopwatch.StartNew();
            while (waited.Elapsed < TimeSpan.FromSeconds(30)
                && !(Volatile.Read(ref parent) != 0 && !IsAlive(parent) && descendant != 0 && IsAlive(descendant)))
            {
                descendant = OperatingSystem.IsWindows() ? NewPing(pingsBefore) : ReadPid(pidFile);
                await Task.Delay(100);
            }

            parent.Should().NotBe(0, "the runner reports the process it starts");
            IsAlive(parent).Should().BeFalse("the started process exits before the run is cancelled");
            descendant.Should().NotBe(0, "the started process leaves a descendant behind");
            IsAlive(descendant).Should().BeTrue("the descendant outlives the started process");
            run.IsCompleted.Should().BeFalse("the descendant holds stdin unread and stdout open");

            var elapsed = Stopwatch.StartNew();
            cancellation.Cancel();
            var result = await run.WaitAsync(TimeSpan.FromSeconds(60)); // the independent watchdog: a hang throws here
            elapsed.Stop();

            result.Cancelled.Should().BeTrue();
            elapsed.Elapsed.Should().BeLessThan(2 * ToolProcessRunner.ReapGrace, "killing the descendant releases the stdin write and the drain");
            var dying = Stopwatch.StartNew();
            while (IsAlive(descendant) && dying.Elapsed < TimeSpan.FromSeconds(10))
            {
                await Task.Delay(100);
            }

            IsAlive(descendant).Should().BeFalse("the cancelled run kills the descendant that outlived its parent");
            result.Stdout.Should().Contain(
                OperatingSystem.IsWindows() ? "127.0.0.1" : "started",
                "stdout reached its end, so the descendant no longer holds it");
        }
        finally
        {
            cancellation.Cancel();
            KillQuietly(descendant);
            await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(30)));
            scratch.Delete(recursive: true);
        }
    }

    private static HashSet<int> PingIds() => Process.GetProcessesByName("ping").Select(Id).ToHashSet();

    private static int NewPing(HashSet<int> before) => PingIds().Except(before).FirstOrDefault();

    private static int ReadPid(string pidFile) =>
        File.Exists(pidFile) && int.TryParse(File.ReadAllText(pidFile).Trim(), out var pid) ? pid : 0;

    private static int Id(Process process)
    {
        using (process)
        {
            return process.Id;
        }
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

    private static void KillQuietly(int pid)
    {
        if (pid == 0)
        {
            return;
        }

        try
        {
            using var process = Process.GetProcessById(pid);
            process.Kill(entireProcessTree: true);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone.
        }
    }
}
