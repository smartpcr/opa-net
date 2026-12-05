// -----------------------------------------------------------------------
// <copyright file="DirectoryBundleSource.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Bundles;

/// <summary>A bundle laid out as a directory tree; every file under the root is a bundle file.</summary>
public sealed class DirectoryBundleSource : IBundleSource
{
    private readonly string root;

    /// <summary>Initializes a new instance of the <see cref="DirectoryBundleSource"/> class.</summary>
    /// <param name="root">The bundle's root directory.</param>
    /// <exception cref="DirectoryNotFoundException"><paramref name="root"/> does not exist.</exception>
    public DirectoryBundleSource(string root)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        this.root = Path.GetFullPath(root);
        if (!Directory.Exists(this.root))
        {
            throw new DirectoryNotFoundException($"Bundle directory '{root}' does not exist.");
        }
    }

    /// <inheritdoc/>
    public IEnumerable<BundleEntry> Enumerate()
    {
        var files = Directory.EnumerateFiles(this.root, "*", SearchOption.AllDirectories)
            .Select(f => (Full: f, Relative: Path.GetRelativePath(this.root, f).Replace('\\', '/')))
            .OrderBy(f => f.Relative, StringComparer.Ordinal);
        foreach (var (full, relative) in files)
        {
            yield return new BundleEntry(relative, File.ReadAllBytes(full));
        }
    }
}
