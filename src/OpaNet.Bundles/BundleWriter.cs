// -----------------------------------------------------------------------
// <copyright file="BundleWriter.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Bundles;

using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using OpaNet.Rego.Runtime;

/// <summary>
/// Writes a bundle deterministically (for <c>opanet build</c>): <c>.manifest</c>, a root <c>data.json</c> with every
/// base document and each module's original bytes, in ordinal path order. Modules whose version the manifest does not
/// decide get an exact-path <c>file_rego_versions</c> entry, so a reader with any default sees the same versions.
/// Archives use fixed timestamps, owners and modes, so writing the same bundle twice yields byte-identical output.
/// </summary>
public static class BundleWriter
{
    private const UnixFileMode FileMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    /// <summary>Gets the files <see cref="Write"/> and <see cref="WriteDirectory"/> produce, in ordinal path order.</summary>
    /// <param name="bundle">The bundle.</param>
    /// <returns>The files.</returns>
    /// <exception cref="RegoBundleException">A module path collides with <c>.manifest</c> or <c>data.json</c>.</exception>
    public static IReadOnlyList<BundleEntry> ToEntries(Bundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        var files = new SortedDictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal)
        {
            [BundleReader.ManifestFileName] = bundle.Manifest
                .WithPinnedVersions(bundle.Modules.Select(m => (m.Path, m.EffectiveVersion)))
                .ToJson(),
            ["data.json"] = Encoding.UTF8.GetBytes(RegoJson.ToJsonString(bundle.Data)),
        };
        foreach (var module in bundle.Modules)
        {
            if (!files.TryAdd(module.Path, module.Raw))
            {
                throw new RegoBundleException($"bundle has more than one file at '{module.Path}'");
            }
        }

        return [.. files.Select(f => new BundleEntry(f.Key, f.Value))];
    }

    /// <summary>Writes the bundle as a <c>.tar.gz</c> archive.</summary>
    /// <param name="bundle">The bundle.</param>
    /// <param name="destination">The stream to write to; left open.</param>
    public static void Write(Bundle bundle, Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var entries = ToEntries(bundle);
        using var gzip = new GZipStream(destination, CompressionLevel.Optimal, leaveOpen: true);
        using var tar = new TarWriter(gzip, TarEntryFormat.Gnu, leaveOpen: true);
        foreach (var (path, content) in entries)
        {
            using var data = new MemoryStream(content.ToArray(), writable: false);
            tar.WriteEntry(new GnuTarEntry(TarEntryType.RegularFile, path)
            {
                ModificationTime = DateTimeOffset.UnixEpoch,
                AccessTime = DateTimeOffset.UnixEpoch,
                ChangeTime = DateTimeOffset.UnixEpoch,
                Mode = FileMode,
                Uid = 0,
                Gid = 0,
                UserName = string.Empty,
                GroupName = string.Empty,
                DataStream = data,
            });
        }
    }

    /// <summary>Writes the bundle as a directory tree, creating <paramref name="directory"/> if needed and overwriting existing files.</summary>
    /// <param name="bundle">The bundle.</param>
    /// <param name="directory">The bundle root directory.</param>
    public static void WriteDirectory(Bundle bundle, string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        var root = Path.GetFullPath(directory);
        foreach (var (path, content) in ToEntries(bundle))
        {
            var full = ResolveInside(root, path);
            EnsureNoLinks(root, full, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, content.ToArray());
        }
    }

    /// <summary>
    /// Rejects writing through a symbolic link, junction or other reparse point below <paramref name="root"/>, because
    /// following one could place the file outside the output directory even though the path text stays inside it.
    /// <paramref name="root"/> itself may be a link; the caller chose it.
    /// </summary>
    /// <exception cref="RegoBundleException">An existing entry between <paramref name="root"/> and the target is a link.</exception>
    internal static void EnsureNoLinks(string root, string full, string path)
    {
        var rootTrimmed = Path.TrimEndingDirectorySeparator(root);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        for (var current = full; current is not null && !string.Equals(Path.TrimEndingDirectorySeparator(current), rootTrimmed, comparison); current = Path.GetDirectoryName(current))
        {
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (info.Exists && (info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new RegoBundleException($"bundle file path '{path}' passes through a link in the output directory");
            }
        }
    }

    /// <summary>
    /// Resolves a bundle path under the absolute directory <paramref name="root"/>, which may be a volume root such as
    /// <c>E:\</c> or <c>/</c>. Defense in depth: <see cref="BundlePaths.Normalize"/> already rejects <c>..</c> and drive
    /// segments, and the resolved path is checked against <paramref name="root"/> with exactly one trailing separator.
    /// </summary>
    /// <exception cref="RegoBundleException">The path resolves outside <paramref name="root"/>.</exception>
    internal static string ResolveInside(string root, string path)
    {
        // TrimEndingDirectorySeparator keeps a volume root's separator ("E:\", "/"), so append one only when missing.
        var trimmed = Path.TrimEndingDirectorySeparator(root);
        var prefix = Path.EndsInDirectorySeparator(trimmed) ? trimmed : trimmed + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var full = Path.GetFullPath(Path.Combine(prefix, BundlePaths.Normalize(path).Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(prefix, comparison) && full.Length > prefix.Length
            ? full
            : throw new RegoBundleException($"bundle file path '{path}' resolves outside the output directory");
    }
}