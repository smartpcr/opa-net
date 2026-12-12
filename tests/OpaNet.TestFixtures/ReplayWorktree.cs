// -----------------------------------------------------------------------
// <copyright file="ReplayWorktree.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures;

using System.ComponentModel;
using System.Diagnostics;
using System.Text;

/// <summary>
/// A detached <c>git worktree</c> that a replay builds in (D-37 (c)). It is added and removed with
/// <c>core.longpaths=true</c>, so a checkout under the OS temp dir whose build output passes 260 characters still goes on
/// Windows. When <c>git worktree remove --force</c> fails anyway, the directory is deleted and <c>git worktree prune</c>
/// drops its registration; removal then checks that <c>git worktree list --porcelain</c> no longer lists the checkout and
/// throws, naming the path and git's output, when it does.
/// </summary>
public sealed class ReplayWorktree : IDisposable
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromMinutes(5);

    private readonly string listedPath;
    private bool removed;

    private ReplayWorktree(string repository, string path, string listedPath)
    {
        this.Repository = repository;
        this.Path = path;
        this.listedPath = listedPath;
    }

    /// <summary>Gets the repository the worktree belongs to.</summary>
    public string Repository { get; }

    /// <summary>Gets the absolute path of the checkout.</summary>
    public string Path { get; }

    /// <summary>
    /// Runs <c>git -c core.longpaths=true worktree add --detach <paramref name="path"/> <paramref name="commit"/></c> in
    /// <paramref name="repository"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">git failed, or does not list the new checkout.</exception>
    public static ReplayWorktree Add(string repository, string path, string commit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);
        repository = System.IO.Path.GetFullPath(repository);
        path = System.IO.Path.GetFullPath(path);

        var before = List(repository);
        var add = Git(repository, "-c", "core.longpaths=true", "worktree", "add", "--detach", path, commit);
        if (add.ExitCode != 0)
        {
            throw new InvalidOperationException($"git worktree add --detach {path} {commit} failed in {repository}:\n{add.Describe()}");
        }

        var after = List(repository);
        var listed = after.FirstOrDefault(entry => SamePath(entry, path))
            ?? after.Except(before, StringComparer.Ordinal).SingleOrDefault()
            ?? throw new InvalidOperationException($"git worktree list --porcelain does not list the new worktree {path}:\n{string.Join('\n', after)}");
        return new ReplayWorktree(repository, path, listed);
    }

    /// <summary>The <c>worktree</c> paths of <c>git worktree list --porcelain</c> in <paramref name="repository"/>.</summary>
    public static IReadOnlyList<string> List(string repository)
    {
        var list = Git(repository, "worktree", "list", "--porcelain");
        if (list.ExitCode != 0)
        {
            throw new InvalidOperationException($"git worktree list --porcelain failed in {repository}:\n{list.Describe()}");
        }

        return list.StdOut.ReplaceLineEndings("\n").Split('\n')
            .Where(line => line.StartsWith("worktree ", StringComparison.Ordinal))
            .Select(line => line["worktree ".Length..])
            .ToList();
    }

    /// <summary>
    /// Removes the worktree: <c>git -c core.longpaths=true worktree remove --force</c>, then, when that fails, deletes the
    /// directory and runs <c>git worktree prune</c>. A second call does nothing.
    /// </summary>
    /// <exception cref="InvalidOperationException">The directory remains, or git still lists the checkout.</exception>
    public void Remove()
    {
        if (this.removed)
        {
            return;
        }

        var log = new StringBuilder();
        var remove = Git(this.Repository, "-c", "core.longpaths=true", "worktree", "remove", "--force", this.Path);
        log.AppendLine(remove.Describe());
        if (remove.ExitCode != 0 || Directory.Exists(this.Path))
        {
            if (Directory.Exists(this.Path))
            {
                DeleteDirectory(this.Path);
            }

            var prune = Git(this.Repository, "worktree", "prune");
            log.AppendLine(prune.Describe());
        }

        if (Directory.Exists(this.Path))
        {
            throw new InvalidOperationException($"The replay worktree {this.Path} still exists after its removal:\n{log}");
        }

        var listed = List(this.Repository);
        if (listed.Any(entry => string.Equals(entry, this.listedPath, StringComparison.Ordinal) || SamePath(entry, this.Path)))
        {
            throw new InvalidOperationException(
                $"git worktree list --porcelain still lists the replay worktree {this.Path} after its removal:\n{string.Join('\n', listed)}\n{log}");
        }

        this.removed = true;
    }

    public void Dispose() => this.Remove();

    private static bool SamePath(string listed, string path)
    {
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(
            System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(listed)),
            System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path)),
            comparison);
    }

    private static void DeleteDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (UnauthorizedAccessException)
        {
            // A read-only file (Windows) blocks the recursive delete; clear the attribute and try once more.
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(path, recursive: true);
        }
    }

    private static GitRun Git(string repository, params string[] arguments)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = repository,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add("core.quotepath=off");
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        // Git reads and writes the local repository only; no GitHub token reaches it.
        info.Environment.Remove("GH_TOKEN");
        info.Environment.Remove("GITHUB_TOKEN");

        var command = $"git {string.Join(' ', info.ArgumentList)}";
        Process process;
        try
        {
            process = Process.Start(info) ?? throw new InvalidOperationException("git did not start.");
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException("'git' could not be started; it must be on PATH.", exception);
        }

        using (process)
        {
            process.StandardInput.Close();
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(GitTimeout))
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException($"{command} did not finish within {GitTimeout}.");
            }

            process.WaitForExit();
            return new GitRun(command, process.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult());
        }
    }

    private sealed record GitRun(string Command, int ExitCode, string StdOut, string StdErr)
    {
        public string Describe() => $"{this.Command} exited {this.ExitCode}\n{this.StdOut.TrimEnd()}\n{this.StdErr.TrimEnd()}".TrimEnd();
    }
}
