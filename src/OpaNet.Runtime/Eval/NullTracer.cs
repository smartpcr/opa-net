// -----------------------------------------------------------------------
// <copyright file="NullTracer.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

/// <summary>A tracer that records nothing; used when <see cref="EvalOptions.Trace"/> is <see cref="TraceLevel.Off"/>.</summary>
public sealed class NullTracer : ITracer
{
    private NullTracer()
    {
    }

    /// <summary>Gets the shared instance.</summary>
    public static NullTracer Instance { get; } = new();

    /// <inheritdoc/>
    public bool Enabled => false;

    /// <inheritdoc/>
    public void Trace(in TraceEvent traceEvent)
    {
    }
}
