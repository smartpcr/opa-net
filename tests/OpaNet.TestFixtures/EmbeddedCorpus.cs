// -----------------------------------------------------------------------
// <copyright file="EmbeddedCorpus.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures;

using System.Collections.ObjectModel;
using System.Formats.Tar;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// Reads the vendored OPA 1.23.0 corpus and golden archives that <c>testdata/opa-1.23.0/Embedded.props</c>
/// compiles into a test assembly (architecture.md 9.0 rule 5). Archives are decompressed with
/// <see cref="GZipStream"/> and <see cref="TarReader"/> entirely in memory; nothing touches the file system.
/// Every call decodes afresh, so callers own the returned byte arrays and cannot affect each other.
/// </summary>
public static class EmbeddedCorpus
{
    /// <summary>The pinned upstream OPA version (D3, C-1).</summary>
    public const string OpaVersion = "1.23.0";

    /// <summary>Logical-name prefix of every resource embedded by <c>Embedded.props</c>.</summary>
    public const string ResourcePrefix = "opa-1.23.0/";

    /// <summary>The packed conformance corpus (<c>v1/test/cases/testdata/v1/**</c>).</summary>
    public const string CasesResource = ResourcePrefix + "cases.tar.gz";

    /// <summary>Provenance record written by <c>scripts/vendor-opa.ps1</c>.</summary>
    public const string SourceResource = ResourcePrefix + "SOURCE.txt";

    /// <summary>OPA's <c>capabilities.json</c> at the pinned tag.</summary>
    public const string CapabilitiesResource = ResourcePrefix + "capabilities.json";

    /// <summary>OPA's <c>builtin_metadata.json</c> at the pinned tag.</summary>
    public const string BuiltinMetadataResource = ResourcePrefix + "builtin_metadata.json";

    /// <summary>Logical-name prefix of the goldens written by <c>scripts/regen-goldens.ps1</c>.</summary>
    public const string GoldensPrefix = ResourcePrefix + "goldens/";

    /// <summary>
    /// Loads the corpus embedded in the calling test assembly, keyed by path relative to the corpus root
    /// (for example <c>aggregates/test-aggregates-0001.yaml</c>), in ordinal order.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IReadOnlyDictionary<string, byte[]> Load() => Load(Assembly.GetCallingAssembly());

    /// <summary>Loads the corpus embedded in <paramref name="assembly"/>.</summary>
    public static IReadOnlyDictionary<string, byte[]> Load(Assembly assembly) => ReadArchive(assembly, CasesResource);

    /// <summary>Reads the embedded <c>.tar.gz</c> resource <paramref name="resourceName"/> into memory.</summary>
    public static IReadOnlyDictionary<string, byte[]> ReadArchive(Assembly assembly, string resourceName)
    {
        using var stream = EmbeddedResources.Open(assembly, resourceName);
        return ReadArchive(stream);
    }

    /// <summary>
    /// Reads a gzip-compressed tar stream into an ordinal-sorted map of entry name to content.
    /// Directory entries are skipped; any other non-file entry, an unsafe name or a duplicate name is rejected.
    /// </summary>
    /// <exception cref="InvalidDataException">The archive contains an entry that cannot be represented safely.</exception>
    public static IReadOnlyDictionary<string, byte[]> ReadArchive(Stream gzipTar)
    {
        ArgumentNullException.ThrowIfNull(gzipTar);

        var entries = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        using var gzip = new GZipStream(gzipTar, CompressionMode.Decompress, leaveOpen: true);
        using var reader = new TarReader(gzip, leaveOpen: true);
        while (reader.GetNextEntry(copyData: false) is { } entry)
        {
            switch (entry.EntryType)
            {
                case TarEntryType.Directory:
                    continue;
                case TarEntryType.RegularFile:
                case TarEntryType.V7RegularFile:
                    break;
                default:
                    throw new InvalidDataException($"Archive entry '{entry.Name}' has unsupported type {entry.EntryType}; only regular files are allowed.");
            }

            var name = NormalizeEntryName(entry.Name);
            using var content = new MemoryStream();
            entry.DataStream?.CopyTo(content);
            if (!entries.TryAdd(name, content.ToArray()))
            {
                throw new InvalidDataException($"Archive contains duplicate entry '{name}'.");
            }
        }

        return new ReadOnlyDictionary<string, byte[]>(entries);
    }

    /// <summary>
    /// Loads every embedded resource whose logical name starts with <paramref name="prefix"/>, keyed by the
    /// remainder of the name. Separators are normalized to <c>/</c> because MSBuild's <c>%(RecursiveDir)</c>
    /// yields <c>\</c> on Windows.
    /// </summary>
    public static IReadOnlyDictionary<string, byte[]> LoadDirectory(Assembly assembly, string prefix)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrEmpty(prefix);

        var normalizedPrefix = prefix.Replace('\\', '/');
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var resource in assembly.GetManifestResourceNames())
        {
            var normalized = resource.Replace('\\', '/');
            if (!normalized.StartsWith(normalizedPrefix, StringComparison.Ordinal) || normalized.Length == normalizedPrefix.Length)
            {
                continue;
            }

            if (!files.TryAdd(normalized[normalizedPrefix.Length..], ReadBytes(assembly, resource)))
            {
                throw new InvalidOperationException($"Embedded resources map to the same path '{normalized}'.");
            }
        }

        return new ReadOnlyDictionary<string, byte[]>(files);
    }

    /// <summary>Reads the embedded resource <paramref name="resourceName"/> as raw bytes.</summary>
    public static byte[] ReadBytes(Assembly assembly, string resourceName)
    {
        using var stream = EmbeddedResources.Open(assembly, resourceName);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    /// <summary>
    /// Parses <c>SOURCE.txt</c> (<c>key: value</c> lines, <c>#</c> comments) embedded in <paramref name="assembly"/>.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ReadSource(Assembly assembly) =>
        ParseSource(EmbeddedResources.ReadText(assembly, SourceResource));

    /// <summary>Parses <c>key: value</c> lines; blank lines and <c>#</c> comments are ignored.</summary>
    public static IReadOnlyDictionary<string, string> ParseSource(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                throw new FormatException($"SOURCE.txt line '{line}' is not 'key: value'.");
            }

            if (!values.TryAdd(line[..colon].Trim(), line[(colon + 1)..].Trim()))
            {
                throw new FormatException($"SOURCE.txt repeats key '{line[..colon].Trim()}'.");
            }
        }

        return values;
    }

    /// <summary>Lower-case hex SHA-256, the format used by <c>SOURCE.txt</c> and golden sidecars.</summary>
    public static string Sha256Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>Decodes an entry as UTF-8.</summary>
    public static string Text(byte[] bytes) => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetString(bytes);

    private static string NormalizeEntryName(string name)
    {
        var normalized = name.Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        if (normalized.Length == 0 || normalized.StartsWith('/') || Path.IsPathRooted(normalized) ||
            normalized.Split('/').Any(segment => segment is ".." or ""))
        {
            throw new InvalidDataException($"Archive entry name '{name}' is empty, absolute or not normalized.");
        }

        return normalized;
    }
}
