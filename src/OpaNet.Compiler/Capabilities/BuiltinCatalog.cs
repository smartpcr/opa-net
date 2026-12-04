// -----------------------------------------------------------------------
// <copyright file="BuiltinCatalog.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Compiler;

/// <summary>
/// The single builtin declaration table (architecture.md 2.2): types from <c>capabilities.json</c> merged with docs
/// and categories from <c>builtin_metadata.json</c>. The type checker, the runtime registry (by name) and LSP
/// completion read the same <see cref="BuiltinDescriptor"/> instances. Lookup is by exact, case-sensitive name.
/// </summary>
public sealed class BuiltinCatalog
{
    private readonly Dictionary<string, BuiltinDescriptor> byName;

    private BuiltinCatalog(IReadOnlyList<BuiltinDescriptor> descriptors)
    {
        this.Descriptors = descriptors;
        this.byName = new Dictionary<string, BuiltinDescriptor>(descriptors.Count, StringComparer.Ordinal);
        foreach (var descriptor in descriptors)
        {
            if (!this.byName.TryAdd(descriptor.Name, descriptor))
            {
                throw new ArgumentException($"Duplicate builtin '{descriptor.Name}'.", nameof(descriptors));
            }
        }
    }

    /// <summary>Gets the catalog of every OPA 1.23.0 builtin, i.e. <see cref="Capabilities.Opa_1_23_0"/>'s catalog.</summary>
    public static BuiltinCatalog Opa_1_23_0 => Capabilities.Opa_1_23_0.Catalog;

    /// <summary>Gets the descriptors in capabilities order (sorted by name for upstream files).</summary>
    public IReadOnlyList<BuiltinDescriptor> Descriptors { get; }

    /// <summary>Gets the number of builtins.</summary>
    public int Count => this.Descriptors.Count;

    /// <summary>Gets the builtin names, in <see cref="Descriptors"/> order.</summary>
    public IEnumerable<string> Names => this.Descriptors.Select(d => d.Name);

    /// <summary>Gets the descriptor named <paramref name="name"/>.</summary>
    /// <exception cref="KeyNotFoundException">No builtin has that name.</exception>
    public BuiltinDescriptor this[string name] =>
        this.TryGet(name, out var descriptor)
            ? descriptor
            : throw new KeyNotFoundException($"Unknown builtin '{name}'.");

    /// <summary>
    /// Builds a catalog from <c>capabilities.json</c> and <c>builtin_metadata.json</c> streams; builtins absent from
    /// the metadata keep empty categories and no description.
    /// </summary>
    /// <exception cref="InvalidDataException">Either document is malformed.</exception>
    public static BuiltinCatalog Load(Stream capabilitiesJson, Stream builtinMetadataJson) =>
        Capabilities.Load(capabilitiesJson, BuiltinMetadata.Load(builtinMetadataJson)).Catalog;

    /// <summary>Builds a catalog over existing descriptors.</summary>
    /// <exception cref="ArgumentException">Two descriptors share a name.</exception>
    public static BuiltinCatalog Create(IEnumerable<BuiltinDescriptor> descriptors)
    {
        ArgumentNullException.ThrowIfNull(descriptors);
        return new BuiltinCatalog(descriptors.ToList());
    }

    /// <summary>Returns whether a builtin named <paramref name="name"/> exists.</summary>
    public bool Contains(string name) => this.byName.ContainsKey(name);

    /// <summary>Looks up a builtin by name.</summary>
    public bool TryGet(string name, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out BuiltinDescriptor descriptor) =>
        this.byName.TryGetValue(name, out descriptor);
}
