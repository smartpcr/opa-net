// -----------------------------------------------------------------------
// <copyright file="RuntimeInstruments.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

using System.Diagnostics.Metrics;

/// <summary>The instruments the evaluator records (architecture.md 6.2: builtin errors are emitted by Runtime).</summary>
internal static class RuntimeInstruments
{
    private static readonly Meter Meter = new(RegoTelemetry.MeterName);

    /// <summary>Gets the <see cref="RegoTelemetry.BuiltinErrorsInstrument"/> counter.</summary>
    public static Counter<long> BuiltinErrors { get; } =
        Meter.CreateCounter<long>(RegoTelemetry.BuiltinErrorsInstrument, unit: "{error}", description: "Builtin calls that failed.");

    /// <summary>Counts one failed call of the builtin <paramref name="name"/>.</summary>
    public static void BuiltinFailed(string name) =>
        BuiltinErrors.Add(1, new KeyValuePair<string, object?>(RegoTelemetry.BuiltinTag, name));
}
