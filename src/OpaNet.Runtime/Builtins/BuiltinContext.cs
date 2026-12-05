// -----------------------------------------------------------------------
// <copyright file="BuiltinContext.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

using NodaTime;

/// <summary>
/// What a builtin sees of the evaluation that calls it (OPA's <c>topdown.BuiltinContext</c>): cancellation, the
/// evaluation's fixed instant and random source, the engine's services and a cache shared by every builtin call in
/// one query.
/// </summary>
public sealed class BuiltinContext
{
    /// <summary>Initializes a new instance of the <see cref="BuiltinContext"/> class.</summary>
    /// <param name="services">The engine services.</param>
    /// <param name="cancellationToken">The evaluation's cancellation token.</param>
    /// <param name="now">The evaluation instant; defaults to one read of <see cref="BuiltinServices.Clock"/>.</param>
    /// <param name="random">The evaluation random source; defaults to <see cref="BuiltinServices.Random"/>.</param>
    /// <param name="queryCache">The per-query cache; a new one is created when <see langword="null"/>.</param>
    /// <param name="callSite">The location of the builtin call.</param>
    public BuiltinContext(BuiltinServices services, CancellationToken cancellationToken = default,
                          Instant? now = null, IRandom? random = null,
                          IDictionary<object, object?>? queryCache = null, Location? callSite = null) // additive
    {
        ArgumentNullException.ThrowIfNull(services);
        this.Services = services;
        this.CancellationToken = cancellationToken;
        this.Now = now ?? services.Clock.GetCurrentInstant();
        this.Random = random ?? services.Random;
        this.QueryCache = queryCache ?? new Dictionary<object, object?>();
        this.CallSite = callSite;
    }

    /// <summary>Gets the evaluation's cancellation token; long-running builtins must observe it.</summary>
    public CancellationToken CancellationToken { get; }

    /// <summary>Gets the evaluation instant, constant for the whole query as in OPA.</summary>
    public Instant Now { get; }

    /// <summary>Gets the evaluation random source.</summary>
    public IRandom Random { get; }

    /// <summary>Gets the engine services.</summary>
    public BuiltinServices Services { get; }

    /// <summary>Gets the engine clock.</summary>
    public IClock Clock => this.Services.Clock; // additive

    /// <summary>Gets the handler for outbound HTTP, or <see langword="null"/> when HTTP is disabled.</summary>
    public HttpMessageHandler? HttpHandler => this.Services.HttpHandler; // additive

    /// <summary>Gets the DNS resolver, or <see langword="null"/> when DNS is disabled.</summary>
    public IDnsResolver? DnsResolver => this.Services.DnsResolver; // additive

    /// <summary>Gets the receiver of <c>print</c> output, or <see langword="null"/> when output is discarded.</summary>
    public IPrintSink? PrintSink => this.Services.PrintSink; // additive

    /// <summary>Gets a value indicating whether <c>trace</c> notes are recorded (OPA <c>BuiltinContext.TraceEnabled</c>).</summary>
    public bool TraceEnabled => this.NoteSink is not null; // additive

    /// <summary>Gets the receiver of <c>trace</c> notes; <see langword="null"/> when tracing is off.</summary>
    internal Action<string, Location?>? NoteSink { get; init; }

    /// <summary>Gets the per-query cache, shared by every builtin call in one evaluation.</summary>
    public IDictionary<object, object?> QueryCache { get; }

    /// <summary>Gets the location of the builtin call, if known.</summary>
    public Location? CallSite { get; }

    /// <summary>Returns a context for another call site in the same evaluation.</summary>
    internal BuiltinContext WithCallSite(Location? callSite) =>
        ReferenceEquals(callSite, this.CallSite)
            ? this
            : new BuiltinContext(this.Services, this.CancellationToken, this.Now, this.Random, this.QueryCache, callSite)
            {
                NoteSink = this.NoteSink,
            };
}
