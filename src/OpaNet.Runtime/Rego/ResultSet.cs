// -----------------------------------------------------------------------
// <copyright file="ResultSet.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego;

using OpaNet.Rego.Runtime;

/// <summary>The value of one query expression, as in <c>opa eval --format json</c> <c>"expressions"</c>.</summary>
/// <param name="Value">The expression value.</param>
/// <param name="Text">The expression source text.</param>
/// <param name="Location">The expression location in the query.</param>
public sealed record ExprValue(RegoValue Value, string Text, Location Location);

/// <summary>One query solution (architecture.md 3.4): the expression values and the query variable bindings.</summary>
/// <param name="Expressions">One entry per query expression, in query order.</param>
/// <param name="Bindings">The user-visible query variables bound by this solution.</param>
public sealed record Result(IReadOnlyList<ExprValue> Expressions, IReadOnlyDictionary<string, RegoValue> Bindings);

/// <summary>Evaluation counters, present when <see cref="EvalOptions.Metrics"/> is set.</summary>
/// <param name="Duration">Wall-clock evaluation time.</param>
/// <param name="RuleEvaluations">Number of rule bodies entered.</param>
/// <param name="BuiltinCalls">Number of builtin invocations.</param>
/// <param name="CacheHits">Number of virtual-document cache hits.</param>
public sealed record EvalMetrics(TimeSpan Duration, long RuleEvaluations, long BuiltinCalls, long CacheHits);

/// <summary>The outcome of one evaluation (architecture.md 3.4).</summary>
public sealed class ResultSet
{
    /// <summary>Initializes a new instance of the <see cref="ResultSet"/> class.</summary>
    /// <param name="results">The query solutions.</param>
    /// <param name="trace">The trace, or <see langword="null"/> when tracing was off.</param>
    /// <param name="metrics">The metrics, or <see langword="null"/> when not requested.</param>
    /// <param name="traceTruncated">Whether the trace hit <see cref="EvalOptions.MaxTraceEvents"/>.</param>
    public ResultSet(IReadOnlyList<Result> results, IReadOnlyList<TraceEvent>? trace = null,
                     EvalMetrics? metrics = null, bool traceTruncated = false)
    {
        ArgumentNullException.ThrowIfNull(results);
        this.Results = results.ToArray();
        this.Trace = trace?.ToArray();
        this.Metrics = metrics;
        this.TraceTruncated = traceTruncated;
    }

    /// <summary>Gets an undefined result set with no trace and no metrics.</summary>
    public static ResultSet Undefined { get; } = new([]); // additive

    /// <summary>Gets the query solutions; empty when the query is undefined.</summary>
    public IReadOnlyList<Result> Results { get; }

    /// <summary>
    /// Gets a value indicating whether there is exactly one result whose single expression value is boolean
    /// <see langword="true"/> (OPA's <c>ResultSet.Allowed</c>).
    /// </summary>
    public bool Allowed =>
        this.Results.Count == 1
        && this.Results[0].Expressions.Count == 1
        && this.Results[0].Expressions[0].Value is RegoBoolean { Value: true };

    /// <summary>Gets the trace; <see langword="null"/> when <see cref="EvalOptions.Trace"/> is <see cref="TraceLevel.Off"/>.</summary>
    public IReadOnlyList<TraceEvent>? Trace { get; }

    /// <summary>Gets the metrics; <see langword="null"/> unless <see cref="EvalOptions.Metrics"/> was set.</summary>
    public EvalMetrics? Metrics { get; }

    /// <summary>Gets a value indicating whether the query is undefined (no results).</summary>
    public bool IsUndefined => this.Results.Count == 0; // additive

    /// <summary>Gets a value indicating whether the trace was cut at <see cref="EvalOptions.MaxTraceEvents"/>.</summary>
    public bool TraceTruncated { get; } // additive
}
