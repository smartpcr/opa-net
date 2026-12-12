// -----------------------------------------------------------------------
// <copyright file="AmbientRunnerFileCommandsTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.E2E.Tests;

using System.ComponentModel;
using System.Diagnostics;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 3.7 (D-37 (c)): <see cref="AmbientRunnerFileCommands"/> keeps every runner file command a child process writes
/// out of the runner's own files, and the E2E assembly's module initializer has isolated this process before any test.
/// </summary>
[TestClass]
public sealed class AmbientRunnerFileCommandsTests
{
    private const string Probe = "OPANET_PROBE=1";

    [TestMethod]
    public void Isolate_AChildWritesItsFileCommandsOnlyToTheIsolatedFiles()
    {
        using var temp = new TempDirFixture();
        var sentinel = temp.WriteFile("runner/github_env", "OPANET_SENTINEL=known-line\n");
        var before = File.ReadAllBytes(sentinel);
        var directory = temp.Combine("isolated");
        var info = new ProcessStartInfo("pwsh")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in new[]
                 {
                     "-NoProfile", "-NonInteractive", "-Command",
                     $"Add-Content -LiteralPath $env:GITHUB_ENV -Value '{Probe}'; Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value '{Probe}'",
                 })
        {
            info.ArgumentList.Add(argument);
        }

        info.Environment["GITHUB_ACTIONS"] = "true";
        info.Environment["GITHUB_ENV"] = sentinel;
        info.Environment.Remove("GITHUB_PATH");
        info.Environment.Remove("GITHUB_STEP_SUMMARY");

        var files = AmbientRunnerFileCommands.Isolate(info.Environment, directory);
        var (exitCode, output) = Run(info);

        exitCode.Should().Be(0, output);
        File.ReadAllBytes(sentinel).Should().Equal(before, "the runner's GITHUB_ENV is byte-unchanged");
        File.ReadAllLines(files["GITHUB_ENV"]).Should().Equal(Probe);
        File.ReadAllLines(files["GITHUB_OUTPUT"]).Should().Equal(Probe);
        files.Keys.Should().BeEquivalentTo(AmbientRunnerFileCommands.Variables);
        foreach (var name in AmbientRunnerFileCommands.Variables)
        {
            var file = info.Environment[name];
            file.Should().Be(files[name]);
            Path.GetDirectoryName(file).Should().Be(directory, "{0} names a file in the temp directory", name);
            File.Exists(file).Should().BeTrue(name);
        }

        File.ReadAllBytes(files["GITHUB_PATH"]).Should().BeEmpty("a variable that was not set is isolated too");
    }

    [TestMethod]
    public void IsolateProcess_RanBeforeAnyTest_EveryVariableNamesAFileInThePerProcessDirectory()
    {
        var directory = AmbientRunnerFileCommands.ProcessDirectory;

        directory.Should().NotBeNull("the module initializer isolated this process");
        Path.GetDirectoryName(directory).Should().Be(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(Path.GetTempPath(), AmbientRunnerFileCommands.RootDirectoryName))));
        Path.GetFileName(directory).Should().StartWith($"{Environment.ProcessId}-");
        foreach (var name in AmbientRunnerFileCommands.Variables)
        {
            var file = Environment.GetEnvironmentVariable(name);
            file.Should().NotBeNullOrEmpty(name);
            Path.GetDirectoryName(file).Should().Be(directory, "{0} names a file in the per-process isolation directory", name);
            File.Exists(file).Should().BeTrue(name);
        }

        AmbientRunnerFileCommands.IsolateProcess().Should().Be(directory, "the process is isolated once");
    }

    private static (int ExitCode, string Output) Run(ProcessStartInfo info)
    {
        Process process;
        try
        {
            process = Process.Start(info)!;
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException("'pwsh' could not be started; it must be on PATH for this test (no skip).", exception);
        }

        using (process)
        {
            var stderr = process.StandardError.ReadToEndAsync();
            var stdout = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return (process.ExitCode, $"{stdout}\n{stderr.GetAwaiter().GetResult()}");
        }
    }
}
