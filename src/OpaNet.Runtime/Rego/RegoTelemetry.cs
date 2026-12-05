// -----------------------------------------------------------------------
// <copyright file="RegoTelemetry.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego;

/// <summary>
/// The names of the spans and instruments the engine emits through <see cref="System.Diagnostics.ActivitySource"/>
/// and <see cref="System.Diagnostics.Metrics.Meter"/> (architecture.md 6.2). The engine takes no OpenTelemetry
/// dependency (C-26); a host subscribes with <c>AddSource(RegoTelemetry.ActivitySourceName)</c> and
/// <c>AddMeter(RegoTelemetry.MeterName)</c>.
/// </summary>
public static class RegoTelemetry
{
    /// <summary>The <see cref="System.Diagnostics.ActivitySource"/> name.</summary>
    public const string ActivitySourceName = "OpaNet.Rego";

    /// <summary>The <see cref="System.Diagnostics.Metrics.Meter"/> name.</summary>
    public const string MeterName = "OpaNet.Rego";

    /// <summary>The span covering <c>RegoEngineBuilder.Build</c>.</summary>
    public const string CompileActivityName = "rego.compile";

    /// <summary>The span covering one <c>PreparedQuery.EvaluateAsync</c>.</summary>
    public const string EvalActivityName = "rego.eval";

    /// <summary>Histogram (ms) of policy compilation latency; tags <see cref="OutcomeTag"/> and <see cref="RegoVersionTag"/>.</summary>
    public const string CompileDurationInstrument = "opanet.compile.duration";

    /// <summary>Histogram (ms) of evaluation latency; tag <see cref="OutcomeTag"/>.</summary>
    public const string EvalDurationInstrument = "opanet.eval.duration";

    /// <summary>Counter of builtin calls that failed; tag <see cref="BuiltinTag"/>.</summary>
    public const string BuiltinErrorsInstrument = "opanet.builtin.errors";

    /// <summary>
    /// Tag holding the outcome: <c>ok</c> or <c>error</c> for compilation; <c>ok</c>, <c>undefined</c>,
    /// <c>error</c> or <c>cancelled</c> for evaluation.
    /// </summary>
    public const string OutcomeTag = "outcome";

    /// <summary>Tag holding the engine's default Rego version as its number (<c>1</c> or <c>2</c>).</summary>
    public const string RegoVersionTag = "rego_version";

    /// <summary>Tag holding the failing builtin's name, e.g. <c>json.unmarshal</c>.</summary>
    public const string BuiltinTag = "builtin";
}
