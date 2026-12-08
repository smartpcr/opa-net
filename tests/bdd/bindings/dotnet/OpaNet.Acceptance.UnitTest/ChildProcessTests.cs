// -----------------------------------------------------------------------
// <copyright file="ChildProcessTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Diagnostics;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// <see cref="ChildProcess"/> enforces its deadline on a child that never ends, and kills it rather than leaving it
/// behind. The child is <c>dotnet msbuild</c> on a throwaway project whose inline task sleeps forever: only the
/// <c>dotnet</c> host is needed (not ci-only, HC-9).
/// </summary>
[TestClass]
public sealed class ChildProcessTests
{
    private const string HangingProject = """
        <Project>
          <UsingTask TaskName="Hang" TaskFactory="RoslynCodeTaskFactory" AssemblyFile="$(MSBuildToolsPath)/Microsoft.Build.Tasks.Core.dll">
            <Task>
              <Code Type="Fragment" Language="cs">System.Threading.Thread.Sleep(System.Threading.Timeout.Infinite);</Code>
            </Task>
          </UsingTask>
          <Target Name="Build">
            <Hang />
          </Target>
        </Project>
        """;

    private static readonly TimeSpan HelperDeadline = TimeSpan.FromSeconds(5);

    // The test's own bound, independent of the helper under test: a helper that ignores its deadline fails here
    // instead of hanging the gate.
    private static readonly TimeSpan TestDeadline = TimeSpan.FromMinutes(1);

    [TestMethod]
    public async Task RunAsync_ChildThatNeverEnds_TimesOutAndIsKilled()
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "opanet-childprocess-" + Guid.NewGuid().ToString("N")));
        var processId = 0;
        var startedAt = default(DateTime);
        try
        {
            var project = Path.Combine(directory.FullName, "hang.proj");
            await File.WriteAllTextAsync(project, HangingProject);
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet");
            foreach (var argument in new[] { "msbuild", project, "-nologo", "-nodeReuse:false", "-maxCpuCount:1" })
            {
                start.ArgumentList.Add(argument);
            }

            var run = ChildProcess.RunAsync(start, HelperDeadline, process => (processId, startedAt) = (process.Id, process.StartTime));
            using (var testDeadline = new CancellationTokenSource())
            {
                var first = await Task.WhenAny(run, Task.Delay(TestDeadline, testDeadline.Token));
                testDeadline.Cancel();
                (first == run).Should().BeTrue("the helper's {0} deadline, not the child, ends the run within {1}", HelperDeadline, TestDeadline);
            }

            await FluentActions.Awaiting(() => run).Should().ThrowAsync<TimeoutException>();
            processId.Should().NotBe(0);
            IsStillRunning(processId, startedAt).Should().BeFalse("the timed-out child is killed and reaped");
        }
        finally
        {
            // Whatever the helper did, the deliberately endless child must not outlive the test.
            KillIfStillRunning(processId, startedAt);
            try
            {
                directory.Delete(recursive: true);
            }
            catch (IOException)
            {
                // A child that survived both kills still holds the folder; the assertions above report that.
            }
        }
    }

    private static bool IsStillRunning(int processId, DateTime startedAt)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited && process.StartTime == startedAt;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static void KillIfStillRunning(int processId, DateTime startedAt)
    {
        if (processId == 0)
        {
            return;
        }

        try
        {
            using var process = Process.GetProcessById(processId);
            if (!process.HasExited && process.StartTime == startedAt)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(TestDeadline);
            }
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone.
        }
    }
}
