// -----------------------------------------------------------------------
// <copyright file="CryptoBuiltins.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

/// <summary>
/// The <c>OpaNet.Builtins.Crypto</c> plug-in package: the home of the <c>crypto.*</c> and <c>io.jwt.*</c> (JWS/JWT,
/// X.509) builtins, kept out of <c>OpaNet.Runtime</c> so embedders can trim their dependencies (architecture.md 2.4).
/// </summary>
/// <remarks>
/// This story registers no builtins here (tech-spec S-6), so adding the package leaves
/// <c>Capabilities.CreateSupported</c> unchanged. Follow-on injection point: builtins that need randomness (key or
/// nonce generation) must read <see cref="BuiltinServices.Random"/> (<see cref="IRandom"/>) through
/// <see cref="BuiltinContext"/> rather than a static generator, so tests can pin it with <see cref="SeededRandom"/>.
/// </remarks>
public static class CryptoBuiltins
{
    /// <summary>Adds the crypto and JWT builtins to <paramref name="builder"/>; none in this story.</summary>
    /// <typeparam name="TBuilder">The registry builder type.</typeparam>
    /// <param name="builder">The registry builder.</param>
    /// <returns>The <paramref name="builder"/>, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    public static TBuilder AddCryptoBuiltins<TBuilder>(this TBuilder builder)
        where TBuilder : IBuiltinRegistryBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder;
    }
}
