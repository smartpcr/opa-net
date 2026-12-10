// -----------------------------------------------------------------------
// <copyright file="ProductBridgeHost.Store.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.ProductBridge;

using OpaNet.Acceptance.Product;

/// <summary><c>store.create</c> over <c>InMemoryStore</c>.</summary>
public sealed partial class ProductBridgeHost
{
    /// <inheritdoc/>
    public IProductStore CreateStore(string dataJson) => new BridgeStore(dataJson);
}
