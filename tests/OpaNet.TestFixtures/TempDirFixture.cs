// -----------------------------------------------------------------------
// <copyright file="TempDirFixture.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures;

/// <summary>
/// <c>service:local-fs</c> fixture (architecture.md 9.0): creates a unique directory under
/// <c>Path.GetTempPath()/opanet-tests/&lt;guid&gt;</c>, or under a caller-given root, and deletes it, recursively, on
/// dispose.
/// </summary>
public sealed class TempDirFixture : IDisposable
{
    /// <summary>Name of the shared parent directory under the OS temp directory.</summary>
    public const string RootDirectoryName = "opanet-tests";

    private bool disposed;

    public TempDirFixture()
        : this(System.IO.Path.Combine(System.IO.Path.GetTempPath(), RootDirectoryName))
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TempDirFixture"/> class whose directory is a unique child of
    /// <paramref name="root"/> (such as <c>OPANET_E2E_FS_ROOT</c>, F-11). The root is created when missing and is never
    /// deleted; only the fixture's own child directory is.
    /// </summary>
    /// <param name="root">The parent directory; a relative path is resolved against the current directory.</param>
    public TempDirFixture(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        this.Root = System.IO.Path.GetFullPath(root);
        this.Path = System.IO.Path.Combine(this.Root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this.Path);
    }

    /// <summary>Gets the absolute path of the parent directory the fixture directory was created under.</summary>
    public string Root { get; }

    /// <summary>Gets the absolute path of the fixture directory.</summary>
    public string Path { get; }

    /// <summary>
    /// Returns the absolute path of <paramref name="relativePath"/> inside the fixture directory.
    /// </summary>
    /// <exception cref="ArgumentException">The path is rooted or escapes the fixture directory.</exception>
    public string Combine(string relativePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativePath);
        if (System.IO.Path.IsPathRooted(relativePath))
        {
            throw new ArgumentException($"Path '{relativePath}' must be relative to the fixture directory.", nameof(relativePath));
        }

        var root = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(this.Path));
        var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, relativePath));
        if (!full.StartsWith(root + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Path '{relativePath}' escapes the fixture directory.", nameof(relativePath));
        }

        return full;
    }

    /// <summary>
    /// Writes <paramref name="content"/> as UTF-8 to <paramref name="relativePath"/>, creating parent directories.
    /// </summary>
    /// <returns>The absolute path of the written file.</returns>
    public string WriteFile(string relativePath, string content)
    {
        var full = this.Combine(relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    public void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;
        if (Directory.Exists(this.Path))
        {
            Directory.Delete(this.Path, recursive: true);
        }
    }
}
