// -----------------------------------------------------------------------
// <copyright file="InMemoryBundleSource.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Bundles;

using System.Text;

/// <summary>A bundle held as an in-memory file map; used by tests and by callers that assemble bundles in code.</summary>
public sealed class InMemoryBundleSource : IBundleSource
{
    private readonly BundleEntry[] entries;

    /// <summary>Initializes a new instance of the <see cref="InMemoryBundleSource"/> class from files and their bytes.</summary>
    /// <param name="entries">The files; the sequence is copied.</param>
    public InMemoryBundleSource(IEnumerable<BundleEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        this.entries = entries.ToArray();
    }

    /// <summary>Initializes a new instance of the <see cref="InMemoryBundleSource"/> class from files and their text, stored as UTF-8.</summary>
    /// <param name="files">The files as (path, text) pairs.</param>
    public InMemoryBundleSource(IEnumerable<KeyValuePair<string, string>> files)
        : this((files ?? throw new ArgumentNullException(nameof(files)))
            .Select(f => new BundleEntry(f.Key, Encoding.UTF8.GetBytes(f.Value))))
    {
    }

    /// <inheritdoc/>
    public IEnumerable<BundleEntry> Enumerate() => this.entries;
}
