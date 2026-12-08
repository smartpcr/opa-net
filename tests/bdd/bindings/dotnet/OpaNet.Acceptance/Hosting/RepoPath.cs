// -----------------------------------------------------------------------
// <copyright file="RepoPath.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Hosting;

/// <summary>
/// Resolves repository-relative paths (<c>tests/bdd/stages.yaml</c>, <c>testdata/...</c>) against the checkout that
/// holds <see cref="AcceptanceRun.RootMarker"/>, read-only, and rejects a path that leaves the repository.
/// </summary>
public static class RepoPath
{
    private static readonly Lazy<string> LazyRoot = new(() => AcceptanceRun.FindRepositoryRoot(AppContext.BaseDirectory));

    /// <summary>Gets the repository root: the nearest folder at or above the test binaries that holds <c>OpaNet.sln</c>.</summary>
    public static string Root => LazyRoot.Value;

    /// <summary>Resolves a repository-relative path under <see cref="Root"/>.</summary>
    /// <param name="relative">A path relative to the repository root, with <c>/</c> or <c>\</c> separators.</param>
    /// <returns>The absolute path.</returns>
    /// <exception cref="ArgumentException">The path is rooted or leaves the repository.</exception>
    public static string Resolve(string relative) => Resolve(Root, relative);

    /// <summary>Resolves a repository-relative path under <paramref name="root"/>.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="relative">A path relative to <paramref name="root"/>.</param>
    /// <returns>The absolute path.</returns>
    /// <exception cref="ArgumentException">The path is rooted or leaves the repository.</exception>
    public static string Resolve(string root, string relative)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        ArgumentException.ThrowIfNullOrEmpty(relative);
        if (Path.IsPathRooted(relative))
        {
            throw new ArgumentException($"'{relative}' must be relative to the repository root", nameof(relative));
        }

        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var full = Path.GetFullPath(Path.Combine(fullRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(full, fullRoot, comparison) && !full.StartsWith(fullRoot + Path.DirectorySeparatorChar, comparison))
        {
            throw new ArgumentException($"'{relative}' resolves outside the repository", nameof(relative));
        }

        return full;
    }

    /// <summary>Returns whether a repository-relative path exists as a file or a directory.</summary>
    /// <param name="relative">A path relative to the repository root.</param>
    /// <returns>True when it exists.</returns>
    public static bool Exists(string relative)
    {
        var full = Resolve(relative);
        return File.Exists(full) || Directory.Exists(full);
    }
}
