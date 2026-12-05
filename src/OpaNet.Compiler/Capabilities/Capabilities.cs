// -----------------------------------------------------------------------
// <copyright file="Capabilities.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Mirrors open-policy-agent/opa v1/ast/capabilities.go (Capabilities, LoadCapabilitiesJSON) at commit 7c0ba9d
// (tag v1.23.0).
namespace OpaNet.Rego.Compiler;

using System.Collections.Immutable;
using System.Text.Json;
using OpaNet.Rego.Compiler.Types;

/// <summary>
/// A capabilities profile in OPA's <c>capabilities.json</c> format (architecture.md 2.3.1, 3.4): the builtins a
/// policy may call, the language features it may use, the future keywords it may import and the hosts network
/// builtins may reach. Instances are immutable and compare by value.
/// </summary>
public sealed class Capabilities : IEquatable<Capabilities>
{
    /// <summary>Logical name of the vendored OPA 1.23.0 <c>capabilities.json</c> embedded in this assembly.</summary>
    internal const string CapabilitiesResource = "OpaNet.Rego.Compiler.opa-1.23.0.capabilities.json";

    /// <summary>Logical name of the vendored OPA 1.23.0 <c>builtin_metadata.json</c> embedded in this assembly.</summary>
    internal const string BuiltinMetadataResource = "OpaNet.Rego.Compiler.opa-1.23.0.builtin_metadata.json";

    // OPA's regoV2ImpliedFeatures.
    private static readonly string[] RegoV2ImpliedFeatures =
        [CapabilityFeatures.KeywordsInRefs, CapabilityFeatures.TemplateStrings];

    private static readonly Lazy<BuiltinMetadata> EmbeddedMetadata =
        new(() => WithResource(BuiltinMetadataResource, BuiltinMetadata.Load));

    private static readonly Lazy<Capabilities> Opa1230 =
        new(() => WithResource(CapabilitiesResource, stream => Load(stream, EmbeddedMetadata.Value)));

    private Capabilities(IReadOnlyList<BuiltinDescriptor> builtins, IEnumerable<string> features,
                         IReadOnlyList<string> futureKeywords, IReadOnlyList<string>? allowNet)
    {
        this.Catalog = BuiltinCatalog.Create(builtins);
        this.Builtins = this.Catalog.Descriptors;
        this.Features = ImmutableSortedSet.CreateRange(StringComparer.Ordinal, features);
        this.FutureKeywords = Snapshot.Of(futureKeywords, nameof(futureKeywords));
        this.AllowNet = allowNet is null ? null : Snapshot.Of(allowNet, nameof(allowNet));
    }

    /// <summary>
    /// Gets the vendored OPA 1.23.0 <c>capabilities.json</c> verbatim (207 builtins, five features), with docs from
    /// the vendored <c>builtin_metadata.json</c>. Opt-in only; the engine default is the supported profile (C-12).
    /// </summary>
    public static Capabilities Opa_1_23_0 => Opa1230.Value;

    /// <summary>
    /// Gets the sentinel that asks <c>RegoEngineBuilder.Build</c> for the supported profile (D12, C-12): it is
    /// replaced, by reference identity, with <see cref="CreateSupported"/> over the configured builtin registry. The
    /// sentinel itself declares no builtins and no features; do not compile against it directly.
    /// </summary>
    public static Capabilities Supported { get; } = new([], [], [], allowNet: null);

    /// <summary>Gets the builtins, in file order (sorted by name for upstream files).</summary>
    public IReadOnlyList<BuiltinDescriptor> Builtins { get; }

    /// <summary>Gets the enabled language features (see <see cref="CapabilityFeatures"/>).</summary>
    public IReadOnlySet<string> Features { get; }

    /// <summary>Gets the keywords importable through <c>future.keywords</c>.</summary>
    public IReadOnlyList<string> FutureKeywords { get; }

    /// <summary>Gets the hosts network builtins may contact; <see langword="null"/> means unrestricted, as in OPA.</summary>
    public IReadOnlyList<string>? AllowNet { get; }

    /// <summary>Gets the name-indexed declaration table over <see cref="Builtins"/>.</summary>
    public BuiltinCatalog Catalog { get; } // additive

    /// <summary>
    /// Reads a profile in OPA's <c>capabilities.json</c> format. Builtins named in the vendored OPA 1.23.0
    /// <c>builtin_metadata.json</c> get its categories and documentation.
    /// </summary>
    /// <exception cref="InvalidDataException">The document is not a valid capabilities file.</exception>
    public static Capabilities Load(Stream capabilitiesJson) => Load(capabilitiesJson, EmbeddedMetadata.Value);

    /// <summary>
    /// Creates the supported profile (D12, C-12): all five OPA 1.23.0 features and exactly the
    /// <see cref="Opa_1_23_0"/> builtins whose names appear in <paramref name="implementedNames"/>. Names that are not
    /// OPA 1.23.0 builtins are ignored.
    /// </summary>
    public static Capabilities CreateSupported(IEnumerable<string> implementedNames)
    {
        ArgumentNullException.ThrowIfNull(implementedNames);
        var implemented = implementedNames.ToHashSet(StringComparer.Ordinal);
        var pinned = Opa_1_23_0;
        return new Capabilities(
            pinned.Builtins.Where(b => implemented.Contains(b.Name)).ToList(),
            CapabilityFeatures.All,
            pinned.FutureKeywords,
            allowNet: null);
    }

    /// <summary>
    /// Returns the names of this profile's builtins that <paramref name="registryNames"/> does not contain, sorted
    /// ordinally. A pure query: callers (the Runtime registry, tech-spec 7.0.0) decide whether a gap is an error.
    /// </summary>
    public IReadOnlyList<string> FindMissingBuiltins(IEnumerable<string> registryNames)
    {
        ArgumentNullException.ThrowIfNull(registryNames);
        var registered = registryNames.ToHashSet(StringComparer.Ordinal);
        return this.Builtins
            .Select(b => b.Name)
            .Where(name => !registered.Contains(name))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Returns whether the profile includes the builtin <paramref name="name"/>.</summary>
    public bool ContainsBuiltin(string name) => this.Catalog.Contains(name);

    /// <summary>
    /// Returns whether the profile lists the feature <paramref name="feature"/> verbatim (OPA's
    /// <c>ContainsFeature</c>). Language gates should use <see cref="HasFeatureAt"/>, which applies the
    /// <see cref="CapabilityFeatures.RegoV2"/> implications.
    /// </summary>
    public bool HasFeature(string feature) => this.Features.Contains(feature);

    /// <summary>
    /// Returns whether the profile supports <paramref name="feature"/> for modules at <paramref name="baseline"/>
    /// (OPA's <c>ContainsFeatureAt</c>, C-7): at <see cref="RegoVersion.V2"/>, <see cref="CapabilityFeatures.RegoV2"/>
    /// implies <see cref="CapabilityFeatures.KeywordsInRefs"/> and <see cref="CapabilityFeatures.TemplateStrings"/>.
    /// </summary>
    public bool HasFeatureAt(string feature, RegoVersion baseline) =>
        this.HasFeature(feature)
        || (baseline == RegoVersion.V2
            && this.HasFeature(CapabilityFeatures.RegoV2)
            && RegoV2ImpliedFeatures.Contains(feature));

    /// <inheritdoc/>
    public bool Equals(Capabilities? other) =>
        other is not null
        && (ReferenceEquals(this, other)
            || (this.Builtins.SequenceEqual(other.Builtins)
                && this.Features.SetEquals(other.Features)
                && this.FutureKeywords.SequenceEqual(other.FutureKeywords, StringComparer.Ordinal)
                && (this.AllowNet is null
                    ? other.AllowNet is null
                    : other.AllowNet is not null && this.AllowNet.SequenceEqual(other.AllowNet, StringComparer.Ordinal))));

    /// <inheritdoc/>
    public override bool Equals(object? obj) => this.Equals(obj as Capabilities);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = default(HashCode);
        foreach (var builtin in this.Builtins)
        {
            hash.Add(builtin.Name, StringComparer.Ordinal);
        }

        foreach (var feature in this.Features)
        {
            hash.Add(feature, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }

    internal static Capabilities Load(Stream capabilitiesJson, BuiltinMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(capabilitiesJson);
        using var document = BuiltinMetadata.ParseDocument(capabilitiesJson, "capabilities.json");
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("capabilities.json: the root must be a JSON object.");
        }

        if (!root.TryGetProperty("builtins", out var builtinsElement) || builtinsElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("capabilities.json: missing array property 'builtins'.");
        }

        var builtins = new List<BuiltinDescriptor>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var element in builtinsElement.EnumerateArray())
        {
            var path = $"capabilities.json: builtins[{index++}]";
            var descriptor = ReadBuiltin(element, path, metadata);
            if (!seen.Add(descriptor.Name))
            {
                throw new InvalidDataException($"{path}: duplicate builtin '{descriptor.Name}'.");
            }

            builtins.Add(descriptor);
        }

        return new Capabilities(
            builtins,
            OptionalStrings(root, "features") ?? [],
            OptionalStrings(root, "future_keywords") ?? [],
            OptionalStrings(root, "allow_net"));
    }

    private static BuiltinDescriptor ReadBuiltin(JsonElement element, string path, BuiltinMetadata metadata)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"{path}: a builtin must be a JSON object.");
        }

        var name = element.TryGetProperty("name", out var nameElement) && nameElement.ValueKind == JsonValueKind.String
            ? nameElement.GetString()!
            : throw new InvalidDataException($"{path}: missing string property 'name'.");
        if (!element.TryGetProperty("decl", out var declElement))
        {
            throw new InvalidDataException($"{path} ('{name}'): missing property 'decl'.");
        }

        FunctionType decl;
        try
        {
            decl = RegoTypeJson.ReadFunction(declElement);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException($"{path} ('{name}') decl: {ex.Message}", ex);
        }

        var infix = element.TryGetProperty("infix", out var infixElement) && infixElement.ValueKind != JsonValueKind.Null
            ? infixElement.ValueKind == JsonValueKind.String
                ? infixElement.GetString()
                : throw new InvalidDataException($"{path} ('{name}'): 'infix' must be a string, found {infixElement.ValueKind}.")
            : null;

        metadata.TryGet(name, out var docs);
        var parameters = docs is not null && docs.Args.Count == decl.Args.Count ? docs.Args : [];
        return new BuiltinDescriptor(
            name,
            decl,
            Flag(element, "nondeterministic", path, name),
            docs?.Categories ?? [],
            docs?.Description,
            infix)
        {
            Deprecated = Flag(element, "deprecated", path, name),
            Relation = Flag(element, "relation", path, name),
            Parameters = parameters,
            ResultParameter = decl.Result is null ? null : docs?.Result,
        };
    }

    // Absent or null reads as false (Go's zero value); any other non-boolean is rejected rather than coerced.
    private static bool Flag(JsonElement element, string flag, string path, string name)
    {
        if (!element.TryGetProperty(flag, out var value))
        {
            return false;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False or JsonValueKind.Null => false,
            _ => throw new InvalidDataException($"{path} ('{name}'): '{flag}' must be a boolean, found {value.ValueKind}."),
        };
    }

    // An absent or null list is "not set": for allow_net that means unrestricted, unlike an empty list (no hosts).
    private static IReadOnlyList<string>? OptionalStrings(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind != JsonValueKind.Null
            ? BuiltinMetadata.StringArray(element, $"capabilities.json: {name}").ToList()
            : null;

    private static T WithResource<T>(string resourceName, Func<Stream, T> read)
    {
        using var stream = typeof(Capabilities).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{resourceName}' is missing from {typeof(Capabilities).Assembly.GetName().Name}.");
        return read(stream);
    }
}
