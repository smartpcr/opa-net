// -----------------------------------------------------------------------
// <copyright file="SeamsAdapter.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.ProductBridge;

using System.Collections.Concurrent;
using System.Net;
using OpaNet.Acceptance.Support;
using OpaNet.Rego;
using OpaNet.Rego.Runtime;

/// <summary>
/// Adapts the harness's <see cref="ServiceSeams"/> one to one to the product's <see cref="BuiltinServices"/>
/// (architecture 2.6): the scripted clock, the seeded random source, the HTTP handler, the DNS map and the print sink.
/// No product default (system clock, OS random, real network) is left in place.
/// </summary>
internal static class SeamsAdapter
{
    public static BuiltinServices ToBuiltinServices(ServiceSeams seams)
    {
        ArgumentNullException.ThrowIfNull(seams);
        return new BuiltinServices(
            seams.Clock,
            new RandomAdapter(seams.Random),
            seams.Http,
            seams.DnsResolver is { } dns ? new DnsAdapter(dns) : null,
            seams.PrintSink is { } print ? new PrintAdapter(print) : null);
    }

    private sealed class RandomAdapter(SeededRandomSource source) : IRandom
    {
        public int NextInt32(int maxExclusive) => source.NextInt32(maxExclusive);

        public void NextBytes(Span<byte> buffer) => source.NextBytes(buffer);
    }

    private sealed class DnsAdapter(MapDnsResolver resolver) : IDnsResolver
    {
        public IReadOnlyList<IPAddress> Resolve(string host, CancellationToken cancellationToken) =>
            resolver.Resolve(host, cancellationToken);
    }

    // print() output is the message alone, as opa eval writes it.
    private sealed class PrintAdapter(CapturingPrintSink sink) : IPrintSink
    {
        public void Print(Location? location, string message) => sink.Print(message);
    }
}

/// <summary>
/// Counts builtin calls per evaluation for <c>engine.eval</c>'s <c>builtinCalls</c>: every registered builtin is
/// replaced by a counting decorator that adds to the counter of the engine's open counting window.
/// </summary>
/// <remarks>
/// The window is per engine, not per flow, so <see cref="BridgeEngine"/> runs one evaluation of an engine at a time.
/// The product's pooled evaluation workers run each evaluation under its caller's <see cref="ExecutionContext"/>, so an
/// <see cref="AsyncLocal{T}"/> window would now reach each evaluation's own builtins. Follow-up: move the window to an
/// <see cref="AsyncLocal{T}"/> and drop <see cref="BridgeEngine"/>'s gate.
/// </remarks>
internal sealed class BuiltinCallCounters
{
    private ConcurrentDictionary<string, long>? current;

    /// <summary>Opens the counting window for the next evaluation of this engine.</summary>
    public ConcurrentDictionary<string, long> Begin()
    {
        var counts = new ConcurrentDictionary<string, long>(StringComparer.Ordinal);
        Volatile.Write(ref this.current, counts);
        return counts;
    }

    /// <summary>Closes the counting window.</summary>
    public void End() => Volatile.Write(ref this.current, null);

    /// <summary>The <c>ConfigureBuiltins</c> callback.</summary>
    public void Wrap(IBuiltinRegistryBuilder builder)
    {
        var snapshot = ((BuiltinRegistry.Builder)builder).Build();
        foreach (var name in snapshot.Names)
        {
            if (!snapshot.TryGet(name, out var implementation))
            {
                continue;
            }

            // A relation builtin (walk) keeps its many-results interface: RelationCounting emits a decorator for it.
            builder.Remove(name).Add(RelationCounting.IsRelation(implementation)
                ? RelationCounting.Wrap(implementation, () => this.Count(implementation.Name))
                : new Counting(implementation, this));
        }
    }

    private void Count(string name) => Volatile.Read(ref this.current)?.AddOrUpdate(name, 1, (_, n) => n + 1);

    private sealed class Counting(IBuiltinImplementation inner, BuiltinCallCounters owner) : IBuiltinImplementation
    {
        public string Name => inner.Name;

        public RegoValue? Invoke(BuiltinContext context, ReadOnlySpan<RegoValue> args)
        {
            owner.Count(inner.Name);
            return inner.Invoke(context, args);
        }
    }
}
