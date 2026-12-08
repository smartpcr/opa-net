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

    [TestMethod]
    public async Task RunAsync_ChildThatNeverEnds_TimesOutAndIsKilled()
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "opanet-childprocess-" + Guid.NewGuid().ToString("N")));
        try
        {
            var project = Path.Combine(directory.FullName, "hang.proj");
            await File.WriteAllTextAsync(project, HangingProject);
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet");
            foreach (var argument in new[] { "msbuild", project, "-nologo", "-nodeReuse:false", "-maxCpuCount:1" })
            {
                start.ArgumentList.Add(argument);
            }

            var processId = 0;
            var startedAt = default(DateTime);
            var clock = Stopwatch.StartNew();
            var run = () => ChildProcess.RunAsync(start, TimeSpan.FromSeconds(5), process => (processId, startedAt) = (process.Id, process.StartTime));

            await run.Should().ThrowAsync<TimeoutException>();
            clock.Elapsed.Should().BeLessThan(TimeSpan.FromMinutes(1), "the deadline, not the child, ends the run");
            processId.Should().NotBe(0);
            IsStillRunning(processId, startedAt).Should().BeFalse("the timed-out child is killed and reaped");
        }
        finally
        {
            try
            {
                directory.Delete(recursive: true);
            }
            catch (IOException)
            {
                // A child the deadline failed to kill still holds the folder; the assertions above report that.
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
}
