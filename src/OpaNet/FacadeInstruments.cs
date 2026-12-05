// -----------------------------------------------------------------------
// <copyright file="FacadeInstruments.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego;

using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;

/// <summary>The span source and latency histograms the facade records (architecture.md 6.2, C-26).</summary>
internal static class FacadeInstruments
{
    private static readonly Meter Meter = new(RegoTelemetry.MeterName);

    /// <summary>Gets the <see cref="RegoTelemetry.ActivitySourceName"/> source.</summary>
    public static ActivitySource Source { get; } = new(RegoTelemetry.ActivitySourceName);

    /// <summary>Gets the <see cref="RegoTelemetry.CompileDurationInstrument"/> histogram.</summary>
    public static Histogram<double> CompileDuration { get; } =
        Meter.CreateHistogram<double>(RegoTelemetry.CompileDurationInstrument, unit: "ms", description: "Policy compilation latency.");

    /// <summary>Gets the <see cref="RegoTelemetry.EvalDurationInstrument"/> histogram.</summary>
    public static Histogram<double> EvalDuration { get; } =
        Meter.CreateHistogram<double>(RegoTelemetry.EvalDurationInstrument, unit: "ms", description: "Query evaluation latency.");

    /// <summary>Formats <paramref name="version"/> as the <see cref="RegoTelemetry.RegoVersionTag"/> value.</summary>
    public static string VersionTag(RegoVersion version) => ((int)version).ToString(CultureInfo.InvariantCulture);

    /// <summary>Sets the outcome on <paramref name="activity"/>, marking it failed unless the outcome is a success.</summary>
    public static void Complete(Activity? activity, string outcome, Exception? error)
    {
        if (activity is null)
        {
            return;
        }

        activity.SetTag(RegoTelemetry.OutcomeTag, outcome);
        if (error is not null)
        {
            activity.SetStatus(ActivityStatusCode.Error, error is RegoException rego ? rego.Code : error.GetType().Name);
        }
    }
}
