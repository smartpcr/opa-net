// -----------------------------------------------------------------------
// <copyright file="ITracer.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/topdown/trace.go (QueryTracer) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Runtime;

/// <summary>Receives the evaluator's trace events (OPA <c>topdown.QueryTracer</c>; architecture.md 3.4).</summary>
public interface ITracer
{
    /// <summary>
    /// Gets a value indicating whether the tracer still accepts events. The evaluator checks it before building an
    /// event, so a disabled tracer costs nothing per event.
    /// </summary>
    bool Enabled { get; }

    /// <summary>Records one event. Synchronous; must not throw.</summary>
    /// <param name="traceEvent">The event.</param>
    void Trace(in TraceEvent traceEvent);
}
