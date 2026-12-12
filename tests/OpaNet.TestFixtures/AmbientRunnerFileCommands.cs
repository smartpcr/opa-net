// -----------------------------------------------------------------------
// <copyright file="AmbientRunnerFileCommands.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures;

/// <summary>
/// Isolates the GitHub Actions runner's file commands from the processes a test starts (D-37 (c)). The runner names a
/// file in each of <see cref="Variables"/>, and a step's processes append to them: a nested build's Nerdbank.GitVersioning
/// (<c>cloudBuild.setVersionVariables</c>) writes <c>GITHUB_ENV</c> whenever <c>GITHUB_ACTIONS</c> is set, and a malformed
/// line there fails the runner's step after every test passed. <see cref="Isolate"/> points each variable at an empty file
/// of its own, so whatever a child writes never reaches the runner.
/// </summary>
public static class AmbientRunnerFileCommands
{
    /// <summary>Name of the per-process isolation directory's parent under the OS temp directory.</summary>
    public const string RootDirectoryName = "opanet-runner-files";

    private static readonly object Gate = new();
    private static string? processDirectory;

    /// <summary>Gets the runner's file-command variables, every one of which is isolated.</summary>
    public static IReadOnlyList<string> Variables { get; } =
        ["GITHUB_ENV", "GITHUB_OUTPUT", "GITHUB_PATH", "GITHUB_STATE", "GITHUB_STEP_SUMMARY"];

    /// <summary>Gets the directory <see cref="IsolateProcess"/> created, or <see langword="null"/> before it ran.</summary>
    public static string? ProcessDirectory
    {
        get
        {
            lock (Gate)
            {
                return processDirectory;
            }
        }
    }

    /// <summary>
    /// Sets every one of <see cref="Variables"/> in <paramref name="environment"/> (such as
    /// <c>ProcessStartInfo.Environment</c>) to a new, empty file in <paramref name="directory"/>, whether or not it was set.
    /// </summary>
    /// <returns>The file each variable now names.</returns>
    public static IReadOnlyDictionary<string, string> Isolate(IDictionary<string, string?> environment, string directory)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var files = CreateFiles(directory);
        foreach (var (name, file) in files)
        {
            environment[name] = file;
        }

        return files;
    }

    /// <summary>
    /// Isolates the current process, once: every one of <see cref="Variables"/> names an empty file in a per-process
    /// directory under <c>Path.GetTempPath()/opanet-runner-files</c>, so every child process started afterwards inherits
    /// the isolated files. Later calls return the same directory and change nothing.
    /// </summary>
    /// <returns>The per-process isolation directory.</returns>
    public static string IsolateProcess()
    {
        lock (Gate)
        {
            if (processDirectory is not null)
            {
                return processDirectory;
            }

            var directory = Path.GetFullPath(Path.Combine(Path.GetTempPath(), RootDirectoryName, $"{Environment.ProcessId}-{Guid.NewGuid():N}"));
            foreach (var (name, file) in CreateFiles(directory))
            {
                Environment.SetEnvironmentVariable(name, file);
            }

            processDirectory = directory;
            AppDomain.CurrentDomain.ProcessExit += (_, _) => TryDelete(directory);
            return directory;
        }
    }

    private static Dictionary<string, string> CreateFiles(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(directory);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in Variables)
        {
            var file = Path.Combine(directory, name.ToLowerInvariant());
            File.WriteAllBytes(file, []);
            files[name] = file;
        }

        return files;
    }

    private static void TryDelete(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // A child process still holds a file; the directory stays under the OS temp dir.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
