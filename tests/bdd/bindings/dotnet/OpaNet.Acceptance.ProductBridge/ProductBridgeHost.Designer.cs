// -----------------------------------------------------------------------
// <copyright file="ProductBridgeHost.Designer.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.ProductBridge;

using System.Net.WebSockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;
using OpaNet.Rego;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Designer;
using OpaNet.Rego.Designer.Eval;
using OpaNet.TestFixtures.Designer;

/// <summary><c>host.start</c> <c>mode: testServer</c> over <see cref="DesignerHostFactory"/> (D-33 (d)).</summary>
public sealed partial class ProductBridgeHost
{
    // The builtins the designer profile removes unless Designer:AllowNetworkBuiltins (EvalEndpoints.NetworkBuiltins,
    // internal to the host): read from the host itself, so the declared profile cannot drift from the one it applies.
    private static readonly Lazy<IReadOnlyList<string>> DesignerNetworkBuiltins = new(() =>
        typeof(EvalEngineCustomization).Assembly
            .GetType("OpaNet.Rego.Designer.Eval.EvalEndpoints")?
            .GetField("NetworkBuiltins", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)?
            .GetValue(null) as IReadOnlyList<string>
        ?? throw new InvalidOperationException(
            "OpaNet.Designer.Host has no EvalEndpoints.NetworkBuiltins; update the bridge's services.customBuiltins profile"));
    /// <inheritdoc/>
    public IProductDesignerHost StartDesignerHost(DesignerHostSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var services = SeamsAdapter.ToBuiltinServices(spec.Seams);
        var testBuiltins = spec.TestBuiltins ?? [];
        var probe = testBuiltins.Count > 0
            ? spec.Probe ?? throw new ArgumentException("a host with test builtins needs a probe", nameof(spec))
            : null;
        var factory = new DesignerHostFactory(
            spec.WebRootPath,
            collection =>
            {
                collection.AddSingleton(new EvalEngineCustomization(builder => builder.WithBuiltinServices(services)));
                if (probe is not null)
                {
                    collection.AddSingleton(provider => TestBuiltinCustomization(
                        testBuiltins, probe, provider.GetRequiredService<IOptionsMonitor<DesignerOptions>>()));
                }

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

            // The type is part of the error: suites match it (REL-019 'contains: OptionsValidationException'), and an
            // exception's message does not name its own type.
            var cause = e.GetBaseException();
            throw new InvalidOperationException($"the designer host did not start: {cause.GetType().Name}: {cause.Message}", e);
        }
    }

    // services.customBuiltins (D-44 (c)), as engine.build does it: registered, and declared in a profile that is the
    // Supported one the host would resolve, so the designer profile's removal of the network builtins still validates.
    private static EvalEngineCustomization TestBuiltinCustomization(
        IReadOnlyList<TestBuiltinSpec> testBuiltins, TestBuiltinProbe probe, IOptionsMonitor<DesignerOptions> options) =>
        new(builder =>
        {
            var allowNetwork = options.CurrentValue.AllowNetworkBuiltins;
            var supported = RegoEngineBuilder.SupportedCapabilities().Builtins
                .Select(b => b.Name)
                .Where(name => allowNetwork || !DesignerNetworkBuiltins.Value.Contains(name, StringComparer.Ordinal));
            builder
                .WithCapabilities(TestBuiltins.Declare(null, Capabilities.CreateSupported(supported), testBuiltins))
                .ConfigureBuiltins(TestBuiltins.Register(testBuiltins, probe));
        });

    private sealed class BridgeDesignerHost(DesignerHostFactory factory, Uri baseAddress) : IProductDesignerHost
    {
        public Uri BaseAddress => baseAddress;

        public HttpClient CreateClient() => factory.CreateClient();

        public Task<WebSocket> ConnectLspAsync(CancellationToken cancellationToken) => factory.ConnectLspAsync(cancellationToken);

        public ValueTask DisposeAsync() => factory.DisposeAsync();
    }
}
