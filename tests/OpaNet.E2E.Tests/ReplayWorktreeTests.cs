// -----------------------------------------------------------------------
// <copyright file="ReplayWorktreeTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.E2E.Tests;

using System.Diagnostics;
using System.Text;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 3.7 (D-37 (c)): <see cref="ReplayWorktree"/> removes a replay checkout that holds a path past 260 characters,
/// falls back to deleting and pruning when <c>git worktree remove</c> fails, and throws while git still lists it.
/// Each test owns a temp repository under the OS temp dir.
/// </summary>
[TestClass]
public sealed class ReplayWorktreeTests
{
    [TestMethod]
    public void Remove_ACheckoutWithAnUntrackedLongPath_IsDeletedAndUnlisted()
    {
        using var temp = new TempRepository();
        var repo = temp.Repository;
        var worktree = ReplayWorktree.Add(repo, temp.Combine("s"), "HEAD");
        var file = LongPathFile(worktree.Path);
        file.Length.Should().BeGreaterThan(260);
        File.Exists(file).Should().BeTrue();
        Listed(repo, worktree.Path).Should().BeTrue("the added checkout is registered");

        FluentActions.Invoking(worktree.Remove).Should().NotThrow();

        Directory.Exists(worktree.Path).Should().BeFalse();
        Listed(repo, worktree.Path).Should().BeFalse("git worktree list --porcelain no longer lists the checkout");
        FluentActions.Invoking(worktree.Dispose).Should().NotThrow("a removed worktree is removed once");
    }

    [TestMethod]
    public void Remove_WhenGitCannotRemoveTheCheckout_DeletesItAndPrunes()
    {
        using var temp = new TempRepository();
        var repo = temp.Repository;
        var worktree = ReplayWorktree.Add(repo, temp.Combine("s"), "HEAD");
        LongPathFile(worktree.Path);

        // Without its .git file the checkout fails git's validation, so `worktree remove --force` exits non-zero.
        File.Delete(Path.Combine(worktree.Path, ".git"));

        FluentActions.Invoking(worktree.Remove).Should().NotThrow();

        Directory.Exists(worktree.Path).Should().BeFalse();
        Listed(repo, worktree.Path).Should().BeFalse();
    }

    [TestMethod]
    public void Remove_WhenGitStillListsTheCheckout_ThrowsNamingThePathAndGitsOutput()
    {
        using var temp = new TempRepository();
        var repo = temp.Repository;
        var worktree = ReplayWorktree.Add(repo, temp.Combine("s"), "HEAD");

        // A locked worktree survives both `worktree remove --force` (one --force) and `worktree prune`.
        Git(repo, "worktree", "lock", "--reason", "replay-worktree-test", worktree.Path);

        FluentActions.Invoking(worktree.Remove).Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain(worktree.Path)
            .And.Contain("still lists")
            .And.Contain("git -c core.quotepath=off -c core.longpaths=true worktree remove --force")
            .And.Contain("locked");
        Listed(repo, worktree.Path).Should().BeTrue();
    }

    [TestMethod]
    public void Add_AnUnknownCommit_ThrowsWithGitsOutput()
    {
        using var temp = new TempRepository();
        var repo = temp.Repository;
        var path = temp.Combine("s");

        FluentActions.Invoking(() => ReplayWorktree.Add(repo, path, "0000000000000000000000000000000000000000"))
            .Should().Throw<InvalidOperationException>().WithMessage($"*{path}*");
        Listed(repo, path).Should().BeFalse();
    }

    // A seeded repository in a TempDirFixture. git writes its object files read-only, which blocks a recursive delete on
    // Windows, so the flags are cleared before the fixture deletes the tree.
    private sealed class TempRepository : IDisposable
    {
        private readonly TempDirFixture fixture = new();

        public TempRepository()
        {
            this.Repository = this.fixture.Combine("repo");
            Directory.CreateDirectory(this.Repository);
            Git(this.Repository, "init", "-q");
            File.WriteAllText(Path.Combine(this.Repository, "README.md"), "replay\n");
            Git(this.Repository, "add", "README.md");
            Git(this.Repository, "-c", "user.name=OpaNet Tests", "-c", "user.email=tests@opanet.invalid", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "seed");
        }

        public string Repository { get; }

        public string Combine(string relativePath) => this.fixture.Combine(relativePath);

        public void Dispose()
        {
            if (Directory.Exists(this.fixture.Path))
            {
                foreach (var file in Directory.EnumerateFiles(this.fixture.Path, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
            }

            this.fixture.Dispose();
        }
    }

    // An untracked file below the checkout whose absolute path is longer than 260 characters, as a replay's build output is.
    private static string LongPathFile(string checkout)
    {
        var directory = Path.Combine(checkout, "bin");
        while (directory.Length <= 260)
        {
            directory = Path.Combine(directory, new string('d', 48));
        }

        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "untracked-build-output.txt");
        File.WriteAllText(file, "build output\n");
        return file;
    }

    private static bool Listed(string repo, string path)
    {
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return Git(repo, "worktree", "list", "--porcelain").ReplaceLineEndings("\n").Split('\n')
            .Where(line => line.StartsWith("worktree ", StringComparison.Ordinal))
            .Any(line => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(line["worktree ".Length..])), full, comparison));
    }

    private static string Git(string repo, params string[] arguments)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = repo,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info)!;
        var stderr = process.StandardError.ReadToEndAsync();
        var stdout = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.Should().Be(0, $"git {string.Join(' ', arguments)}: {stderr.GetAwaiter().GetResult()}");
        return stdout;
    }
}
