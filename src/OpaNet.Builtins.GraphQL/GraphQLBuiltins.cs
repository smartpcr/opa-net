// -----------------------------------------------------------------------
// <copyright file="GraphQLBuiltins.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

/// <summary>
/// The <c>OpaNet.Builtins.GraphQL</c> plug-in package: the home of the <c>graphql.*</c> builtins, kept out of
/// <c>OpaNet.Runtime</c> so embedders can trim the GraphQL parser dependency (architecture.md 2.4).
/// </summary>
/// <remarks>
/// This story registers no builtins here (tech-spec S-6), so adding the package leaves
/// <c>Capabilities.CreateSupported</c> unchanged. The GraphQL builtins are pure and need no effectful seam; should one
/// ever need randomness or DNS it must use <see cref="BuiltinServices.Random"/> (<see cref="IRandom"/>) or
/// <see cref="BuiltinServices.DnsResolver"/> (<see cref="IDnsResolver"/>) through <see cref="BuiltinContext"/>.
/// </remarks>
public static class GraphQLBuiltins
{
    /// <summary>Adds the GraphQL builtins to <paramref name="builder"/>; none in this story.</summary>
    /// <typeparam name="TBuilder">The registry builder type.</typeparam>
    /// <param name="builder">The registry builder.</param>
    /// <returns>The <paramref name="builder"/>, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    public static TBuilder AddGraphQLBuiltins<TBuilder>(this TBuilder builder)
        where TBuilder : IBuiltinRegistryBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder;
    }
}
