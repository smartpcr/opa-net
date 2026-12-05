// -----------------------------------------------------------------------
// <copyright file="IBundleSource.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Bundles;

/// <summary>One file of a bundle.</summary>
/// <param name="Path">The file's path relative to the bundle root, e.g. <c>authz/data.json</c>.</param>
/// <param name="Content">The file's bytes.</param>
public readonly record struct BundleEntry(string Path, ReadOnlyMemory<byte> Content);

/// <summary>
/// Enumerates the files of a bundle (architecture.md 4.2). Lets <see cref="BundleReader"/> run against a directory,
/// a <c>.tar.gz</c> archive or an in-memory file map alike (A11a).
/// </summary>
public interface IBundleSource
{
    /// <summary>Enumerates every file of the bundle; directories are not listed.</summary>
    /// <returns>The files, in no particular order.</returns>
    IEnumerable<BundleEntry> Enumerate();
}
