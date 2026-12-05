// -----------------------------------------------------------------------
// <copyright file="JsonSchemaBuiltins.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

/// <summary>
/// The <c>OpaNet.Builtins.JsonSchema</c> plug-in package: the home of the <c>json.verify_schema</c> and
/// <c>json.match_schema</c> builtins, kept out of <c>OpaNet.Runtime</c> so embedders can trim the JSON Schema
/// validator dependency (architecture.md 2.4).
/// </summary>
/// <remarks>
/// This story registers no builtins here (tech-spec S-6), so adding the package leaves
/// <c>Capabilities.CreateSupported</c> unchanged. The schema builtins are pure; remote <c>$ref</c> resolution, if ever
/// added, must go through the injected seams (<see cref="BuiltinServices.HttpHandler"/>,
/// <see cref="BuiltinServices.DnsResolver"/> / <see cref="IDnsResolver"/>) and any randomness through
/// <see cref="BuiltinServices.Random"/> (<see cref="IRandom"/>), never the ambient network or a static generator.
/// </remarks>
public static class JsonSchemaBuiltins
{
    /// <summary>Adds the JSON Schema builtins to <paramref name="builder"/>; none in this story.</summary>
    /// <typeparam name="TBuilder">The registry builder type.</typeparam>
    /// <param name="builder">The registry builder.</param>
    /// <returns>The <paramref name="builder"/>, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    public static TBuilder AddJsonSchemaBuiltins<TBuilder>(this TBuilder builder)
        where TBuilder : IBuiltinRegistryBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder;
    }
}
