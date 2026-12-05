// -----------------------------------------------------------------------
// <copyright file="NetBuiltins.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

/// <summary>
/// The <c>OpaNet.Builtins.Net</c> plug-in package: the home of <c>http.send</c>, <c>net.lookup_ip_addr</c> and the
/// <c>net.cidr_*</c> builtins, kept out of <c>OpaNet.Runtime</c> so embedders can trim them (architecture.md 2.4).
/// </summary>
/// <remarks>
/// This story registers no builtins here (tech-spec S-6), so adding the package leaves
/// <c>Capabilities.CreateSupported</c> unchanged. Follow-on injection points (C-43): <c>http.send</c> must use the
/// <see cref="HttpMessageHandler"/> and <c>net.lookup_ip_addr</c> the <see cref="IDnsResolver"/> passed to
/// <see cref="AddNetBuiltins{TBuilder}"/> or, when <see langword="null"/>, <see cref="BuiltinServices.HttpHandler"/> and
/// <see cref="BuiltinServices.DnsResolver"/>; a missing seam disables the builtin rather than falling back to the
/// ambient network. Any randomness (request ids, jitter) must use <see cref="BuiltinServices.Random"/>
/// (<see cref="IRandom"/>).
/// </remarks>
public static class NetBuiltins
{
    /// <summary>Adds the network builtins to <paramref name="builder"/>; none in this story.</summary>
    /// <typeparam name="TBuilder">The registry builder type.</typeparam>
    /// <param name="builder">The registry builder.</param>
    /// <param name="httpHandler">
    /// The handler <c>http.send</c> will use; <see langword="null"/> defers to <see cref="BuiltinServices.HttpHandler"/>.
    /// </param>
    /// <param name="dnsResolver">
    /// The resolver <c>net.lookup_ip_addr</c> will use; <see langword="null"/> defers to
    /// <see cref="BuiltinServices.DnsResolver"/>.
    /// </param>
    /// <returns>The <paramref name="builder"/>, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    public static TBuilder AddNetBuiltins<TBuilder>(
        this TBuilder builder, HttpMessageHandler? httpHandler = null, IDnsResolver? dnsResolver = null)
        where TBuilder : IBuiltinRegistryBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder;
    }
}
