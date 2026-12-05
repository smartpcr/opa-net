// -----------------------------------------------------------------------
// <copyright file="BufferedTracer.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/topdown/trace.go (BufferTracer) at commit 7c0ba9d (v1.23.0), Apache-2.0, plus the
// OpaNet event cap (architecture.md 4.5, C-63).

namespace OpaNet.Rego.Runtime;

/// <summary>
/// Buffers trace events in memory for <see cref="ResultSet.Trace"/> (OPA <c>topdown.BufferTracer</c>), keeping at most
/// <see cref="MaxEvents"/> of them. The first event beyond the cap sets <see cref="Truncated"/> and disables the tracer,
/// so the evaluator stops building events it would drop.
/// </summary>
public sealed class BufferedTracer : ITracer
{
    private readonly List<TraceEvent> events = [];

    /// <summary>Initializes a new instance of the <see cref="BufferedTracer"/> class.</summary>
    /// <param name="maxEvents">The cap; <see cref="EvalOptions.MaxTraceEvents"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxEvents"/> is negative.</exception>
    public BufferedTracer(int maxEvents = EvalOptions.DefaultMaxTraceEvents)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxEvents);
        this.MaxEvents = maxEvents;
    }

    /// <summary>Gets the maximum number of events kept.</summary>
    public int MaxEvents { get; }

    /// <summary>Gets the events kept, in emission order.</summary>
    public IReadOnlyList<TraceEvent> Events => this.events;

    /// <summary>Gets a value indicating whether at least one event was dropped because of <see cref="MaxEvents"/>.</summary>
    public bool Truncated { get; private set; }

    /// <inheritdoc/>
    public bool Enabled => !this.Truncated;

    /// <inheritdoc/>
    public void Trace(in TraceEvent traceEvent)
    {
        if (this.events.Count >= this.MaxEvents)
        {
            this.Truncated = true;
            return;
        }

        this.events.Add(traceEvent);
    }
}
