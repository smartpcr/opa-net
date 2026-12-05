// -----------------------------------------------------------------------
// <copyright file="LanguageServerMetrics.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer;

using System.Diagnostics.Metrics;

/// <summary>The language server instruments (architecture.md 6.2).</summary>
public sealed class LanguageServerMetrics
{
    /// <summary>The default meter name.</summary>
    public const string MeterName = "OpaNet.Rego.LanguageServer";

    /// <summary>The handler-duration histogram, in milliseconds, tagged <c>method</c>.</summary>
    public const string RequestDuration = "opanet.lsp.request.duration";

    /// <summary>The edit-to-compile-diagnostics histogram, in milliseconds.</summary>
    public const string DiagnosticsLag = "opanet.lsp.diagnostics.lag";

    /// <summary>The <c>rego/applyBlockEdit</c> rejection counter, tagged <c>code</c> (architecture.md 3.6.3).</summary>
    public const string BlockEditRejections = "opanet.blockedit.rejections";

    private readonly Histogram<double> requestDuration;
    private readonly Counter<long> blockEditRejections;
    private readonly Histogram<double> diagnosticsLag;

    /// <summary>Initializes a new instance of the <see cref="LanguageServerMetrics"/> class.</summary>
    /// <param name="meter">The meter to create the instruments on.</param>
    public LanguageServerMetrics(Meter meter)
    {
        ArgumentNullException.ThrowIfNull(meter);
        this.requestDuration = meter.CreateHistogram<double>(RequestDuration, "ms", "Time an LSP handler took.");
        this.diagnosticsLag = meter.CreateHistogram<double>(
            DiagnosticsLag, "ms", "Time from the first unanalyzed edit to the published compile diagnostics.");
        this.blockEditRejections = meter.CreateCounter<long>(BlockEditRejections, description: "Block edits the planner rejected.");
    }

    /// <summary>Counts one rejected block edit.</summary>
    /// <param name="code">The rejection code.</param>
    public void RecordBlockEditRejection(string code) =>
        this.blockEditRejections.Add(1, new KeyValuePair<string, object?>("code", code));

    /// <summary>Records one handler run.</summary>
    /// <param name="method">The LSP method.</param>
    /// <param name="elapsed">The duration.</param>
    public void RecordRequest(string method, TimeSpan elapsed) =>
        this.requestDuration.Record(elapsed.TotalMilliseconds, new KeyValuePair<string, object?>("method", method));

    /// <summary>Records one compile publication.</summary>
    /// <param name="lag">The lag.</param>
    public void RecordDiagnosticsLag(TimeSpan lag) => this.diagnosticsLag.Record(Math.Max(0, lag.TotalMilliseconds));
}
