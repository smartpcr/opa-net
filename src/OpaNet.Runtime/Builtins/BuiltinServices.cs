// -----------------------------------------------------------------------
// <copyright file="BuiltinServices.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

using NodaTime;

/// <summary>
/// The per-engine external services builtins may use (C-43): clock, random source and the optional network seams.
/// <see cref="EvalOptions.Now"/> and <see cref="EvalOptions.Seed"/> override the clock and random source for one
/// evaluation.
/// </summary>
/// <param name="Clock">The clock read once per evaluation for <c>time.now_ns</c>.</param>
/// <param name="Random">The random source.</param>
/// <param name="HttpHandler">The handler for <c>http.send</c>; <see langword="null"/> disables outbound HTTP.</param>
/// <param name="DnsResolver">The resolver for <c>net.lookup_ip_addr</c>; <see langword="null"/> disables DNS.</param>
/// <param name="PrintSink">The receiver of <c>print</c> output; <see langword="null"/> discards it.</param>
public sealed record BuiltinServices(IClock Clock, IRandom Random,
                                     HttpMessageHandler? HttpHandler = null, IDnsResolver? DnsResolver = null,
                                     IPrintSink? PrintSink = null) // additive
{
    /// <summary>Gets the defaults: <see cref="SystemClock.Instance"/>, <see cref="SystemRandom"/>, no network.</summary>
    public static BuiltinServices Default { get; } = new(SystemClock.Instance, SystemRandom.Instance);
}
