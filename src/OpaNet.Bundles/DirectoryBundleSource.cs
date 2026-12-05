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
    /// <remarks>
    /// Like <see cref="BundleWriter"/>, the reader refuses symlinks and junctions below the root so a bundle cannot pull
    /// in content from outside it. The root itself may be a link; the caller chose it.
    /// </remarks>
    /// <exception cref="RegoBundleException">An entry below the root is a symlink, junction or other reparse point.</exception>
    public IEnumerable<BundleEntry> Enumerate()
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = 0,
            IgnoreInaccessible = false,
            ReturnSpecialDirectories = false,
        };

        // Every entry is checked before any file is read; a link is reported, not silently skipped, so a bundle never
        // loads with policy or data quietly missing.
        var files = new List<(string Full, string Relative)>();
        foreach (var entry in new DirectoryInfo(this.root).EnumerateFileSystemInfos("*", options))
        {
            var relative = Path.GetRelativePath(this.root, entry.FullName).Replace('\\', '/');
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new RegoBundleException($"bundle file path '{relative}' is a link; bundle directories must not contain links");
            }

            if (entry is FileInfo)
            {
                files.Add((entry.FullName, relative));
            }
        }

        files.Sort((a, b) => StringComparer.Ordinal.Compare(a.Relative, b.Relative));
        foreach (var (full, relative) in files)
        {
            yield return new BundleEntry(relative, File.ReadAllBytes(full));
        }
    }
}