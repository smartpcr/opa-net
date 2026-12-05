// -----------------------------------------------------------------------
// <copyright file="DefaultBuiltins.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

/// <summary>The built-in implementations shipped with the runtime (the architecture.md 2.3.1 skeleton set).</summary>
public static class DefaultBuiltins
{
    private static readonly Lazy<BuiltinRegistry> LazyRegistry =
        new(() => BuiltinRegistry.CreateBuilder().AddDefaultBuiltins().Build());

    /// <summary>Gets a registry holding every default implementation.</summary>
    public static BuiltinRegistry Registry => LazyRegistry.Value;

    /// <summary>Adds every default implementation to <paramref name="builder"/>.</summary>
    /// <returns>The <paramref name="builder"/>, for chaining.</returns>
    public static TBuilder AddDefaultBuiltins<TBuilder>(this TBuilder builder)
        where TBuilder : IBuiltinRegistryBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        OperatorBuiltins.Register(builder);
        NumberBuiltins.Register(builder);
        AggregateBuiltins.Register(builder);
        StringBuiltins.Register(builder);
        ArrayObjectBuiltins.Register(builder);
        EncodingBuiltins.Register(builder);
        MiscBuiltins.Register(builder);
        return builder;
    }
}
