// -----------------------------------------------------------------------
// <copyright file="TarGzBundleSource.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Bundles;

using System.Formats.Tar;
using System.IO.Compression;

/// <summary>
/// A bundle archive (<c>.tar.gz</c>, as <c>opa build</c> writes). The whole archive is read by the constructor, so the
/// source can be enumerated any number of times; directory and link entries are skipped.
/// </summary>
public sealed class TarGzBundleSource : IBundleSource
{
    private readonly BundleEntry[] entries;

    /// <summary>Initializes a new instance of the <see cref="TarGzBundleSource"/> class and reads the archive.</summary>
    /// <param name="stream">The gzip-compressed tar stream, e.g. <c>File.OpenRead("bundle.tar.gz")</c>.</param>
    /// <param name="leaveOpen"><see langword="true"/> to leave <paramref name="stream"/> open; by default it is disposed after reading.</param>
    /// <exception cref="RegoBundleException">The stream is not a valid gzip-compressed tar archive.</exception>
    public TarGzBundleSource(Stream stream, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        try
        {
            this.entries = ReadAll(stream);
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException or EndOfStreamException)
        {
            throw new RegoBundleException($"bundle archive is not a valid .tar.gz: {ex.Message}", ex);
        }
        finally
        {
            if (!leaveOpen)
            {
                stream.Dispose();
            }
        }
    }

    /// <inheritdoc/>
    public IEnumerable<BundleEntry> Enumerate() => this.entries;

    private static BundleEntry[] ReadAll(Stream stream)
    {
        var result = new List<BundleEntry>();
        using var gzip = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
        using var reader = new TarReader(gzip, leaveOpen: true);
        while (reader.GetNextEntry() is { } entry)
        {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
            {
                continue;
            }

            using var content = new MemoryStream();
            entry.DataStream?.CopyTo(content);
            result.Add(new BundleEntry(entry.Name, content.ToArray()));
        }

        return [.. result];
    }
}
