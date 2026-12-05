// -----------------------------------------------------------------------
// <copyright file="IDnsResolver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

using System.Net;

/// <summary>
/// DNS seam for <c>net.lookup_ip_addr</c> (C-43). There is deliberately no default implementation: an engine without
/// a resolver cannot reach the network.
/// </summary>
public interface IDnsResolver
{
    /// <summary>Resolves <paramref name="host"/> to its addresses.</summary>
    /// <param name="host">The host name.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    IReadOnlyList<IPAddress> Resolve(string host, CancellationToken cancellationToken);
}
