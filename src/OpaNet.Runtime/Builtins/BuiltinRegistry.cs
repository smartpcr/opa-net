// -----------------------------------------------------------------------
// <copyright file="BuiltinRegistry.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using OpaNet.Rego.Compiler;

/// <summary>Mutable registry configuration, used by <c>RegoEngineBuilder.ConfigureBuiltins</c>.</summary>
public interface IBuiltinRegistryBuilder
{
    /// <summary>Adds an implementation.</summary>
    /// <exception cref="ArgumentException">An implementation with the same name is already registered.</exception>
    IBuiltinRegistryBuilder Add(IBuiltinImplementation implementation);

    /// <summary>Removes the implementation named <paramref name="name"/>, if present (designer profile, C-61).</summary>
    IBuiltinRegistryBuilder Remove(string name);
}

/// <summary>An immutable, thread-safe map from builtin name to implementation.</summary>
public sealed class BuiltinRegistry
{
    private readonly FrozenDictionary<string, IBuiltinImplementation> implementations;

    private BuiltinRegistry(IEnumerable<KeyValuePair<string, IBuiltinImplementation>> implementations)
    {
        this.implementations = implementations.ToFrozenDictionary(StringComparer.Ordinal);
        this.Names = this.implementations.Keys.Order(StringComparer.Ordinal).ToImmutableArray();
    }

    /// <summary>Gets a registry with no builtins.</summary>
    public static BuiltinRegistry Empty { get; } = new([]);

    /// <summary>Gets the registered names, sorted ordinally.</summary>
    public ImmutableArray<string> Names { get; }

    /// <summary>Gets the number of registered builtins.</summary>
    public int Count => this.implementations.Count;

    /// <summary>Creates an empty builder.</summary>
    public static Builder CreateBuilder() => new();

    /// <summary>Creates a registry holding <paramref name="implementations"/>.</summary>
    /// <exception cref="ArgumentException">Two implementations share a name.</exception>
    public static BuiltinRegistry Create(IEnumerable<IBuiltinImplementation> implementations)
    {
        ArgumentNullException.ThrowIfNull(implementations);
        var builder = CreateBuilder();
        foreach (var implementation in implementations)
        {
            builder.Add(implementation);
        }

        return builder.Build();
    }

    /// <summary>Returns a builder initialized with this registry's implementations.</summary>
    public Builder ToBuilder()
    {
        var builder = new Builder();
        foreach (var name in this.Names)
        {
            builder.Add(this.implementations[name]);
        }

        return builder;
    }

    /// <summary>Returns whether a builtin named <paramref name="name"/> is registered.</summary>
    public bool Contains(string name) => this.implementations.ContainsKey(name);

    /// <summary>Looks up the implementation named <paramref name="name"/>.</summary>
    public bool TryGet(string name, [MaybeNullWhen(false)] out IBuiltinImplementation implementation) =>
        this.implementations.TryGetValue(name, out implementation);

    /// <summary>
    /// Fails fast when <paramref name="capabilities"/> names builtins this registry does not implement (C-12).
    /// </summary>
    /// <exception cref="RegoConfigurationException">Code <c>opanet_missing_builtins</c>; lists every gap.</exception>
    public void ValidateAgainst(Capabilities capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        var missing = capabilities.FindMissingBuiltins(this.implementations.Keys);
        if (missing.Count > 0)
        {
            throw new RegoConfigurationException(missing);
        }
    }

    /// <summary>The <see cref="IBuiltinRegistryBuilder"/> implementation.</summary>
    public sealed class Builder : IBuiltinRegistryBuilder
    {
        private readonly Dictionary<string, IBuiltinImplementation> implementations = new(StringComparer.Ordinal);

        internal Builder()
        {
        }

        /// <inheritdoc/>
        public IBuiltinRegistryBuilder Add(IBuiltinImplementation implementation)
        {
            ArgumentNullException.ThrowIfNull(implementation);
            ArgumentException.ThrowIfNullOrEmpty(implementation.Name, nameof(implementation));
            if (!this.implementations.TryAdd(implementation.Name, implementation))
            {
                throw new ArgumentException(
                    $"A builtin named '{implementation.Name}' is already registered.", nameof(implementation));
            }

            return this;
        }

        /// <inheritdoc/>
        public IBuiltinRegistryBuilder Remove(string name)
        {
            ArgumentNullException.ThrowIfNull(name);
            this.implementations.Remove(name);
            return this;
        }

        /// <summary>Creates the immutable registry.</summary>
        public BuiltinRegistry Build() => new(this.implementations);
    }
}
