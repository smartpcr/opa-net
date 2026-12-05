// -----------------------------------------------------------------------
// <copyright file="EvalOptions.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego;

/// <summary>How much trace an evaluation records (<c>/api/v1/eval</c> <c>"trace": "off" | "notes" | "full"</c>).</summary>
public enum TraceLevel
{
    /// <summary>No trace; <see cref="ResultSet.Trace"/> is <see langword="null"/>.</summary>
    Off,

    /// <summary>Only <c>trace(...)</c> notes.</summary>
    Notes,

    /// <summary>Every evaluation event.</summary>
    Full,
}

/// <summary>Per-evaluation options (architecture.md 3.4, tech-spec 7.0.4).</summary>
public sealed record EvalOptions
{
    /// <summary>Default value of <see cref="MaxTraceEvents"/> (architecture.md 4.5, C-63).</summary>
    public const int DefaultMaxTraceEvents = 50_000;

    /// <summary>Gets the options used when none are given.</summary>
    public static EvalOptions Default { get; } = new(); // additive

    /// <summary>Gets the trace level.</summary>
    public TraceLevel Trace { get; init; } = TraceLevel.Off;

    /// <summary>Gets the evaluation deadline, linked with the caller's token; <see langword="null"/> means none.</summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>Gets a value indicating whether builtin errors abort evaluation (OPA <c>--strict-builtin-errors</c>).</summary>
    public bool StrictBuiltinErrors { get; init; }

    /// <summary>Gets a value indicating whether <see cref="ResultSet.Metrics"/> is collected.</summary>
    public bool Metrics { get; init; }

    /// <summary>Gets the instant <c>time.now_ns</c> returns; overrides the engine clock for this evaluation.</summary>
    public DateTimeOffset? Now { get; init; }

    /// <summary>Gets the seed of <c>rand.*</c> / <c>uuid.*</c>; overrides the engine random source for this evaluation.</summary>
    public int? Seed { get; init; }

    /// <summary>Gets the trace cap; <see cref="ResultSet.TraceTruncated"/> is set when it is exceeded.</summary>
    public int MaxTraceEvents { get; init; } = DefaultMaxTraceEvents; // additive
}
