// -----------------------------------------------------------------------
// <copyright file="ProductBridgeHost.Designer.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.ProductBridge;

using System.Net.WebSockets;
using Microsoft.Extensions.DependencyInjection;
using OpaNet.Acceptance.Product;
using OpaNet.Rego.Designer.Eval;
using OpaNet.TestFixtures.Designer;

/// <summary><c>host.start</c> <c>mode: testServer</c> over <see cref="DesignerHostFactory"/> (D-33 (d)).</summary>
public sealed partial class ProductBridgeHost
{
    /// <inheritdoc/>
    public IProductDesignerHost StartDesignerHost(DesignerHostSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var services = SeamsAdapter.ToBuiltinServices(spec.Seams);
        var factory = new DesignerHostFactory(
            spec.WebRootPath,
            collection =>
            {
                collection.AddSingleton(new EvalEngineCustomization(builder => builder.WithBuiltinServices(services)));
                if (spec.Seams.Spec.FakeTime)
                {
                    collection.AddSingleton<TimeProvider>(spec.Seams.TimeProvider);
                }
            },
            spec.Settings);
        try
        {
            // Server builds and starts the host; a startup failure surfaces here, not on the first request.
            return new BridgeDesignerHost(factory, factory.Server.BaseAddress);
        }
        catch (Exception e)
        {
            factory.Dispose();
            throw new InvalidOperationException($"the designer host did not start: {e.GetBaseException().Message}", e);
        }
    }

    private sealed class BridgeDesignerHost(DesignerHostFactory factory, Uri baseAddress) : IProductDesignerHost
    {
        public Uri BaseAddress => baseAddress;

        public HttpClient CreateClient() => factory.CreateClient();

        public Task<WebSocket> ConnectLspAsync(CancellationToken cancellationToken) => factory.ConnectLspAsync(cancellationToken);

        public ValueTask DisposeAsync() => factory.DisposeAsync();
    }
}
