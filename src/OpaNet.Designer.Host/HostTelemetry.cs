// -----------------------------------------------------------------------
// <copyright file="HostTelemetry.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer;

using System.Diagnostics.Metrics;
using OpaNet.Rego.LanguageServer;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

/// <summary>
/// The host's own instruments and its OpenTelemetry 1.9.0 wiring (architecture.md 6.2). The engine and the language
/// server emit through <c>System.Diagnostics</c> only; this is the one place that subscribes to them and exports.
/// </summary>
internal sealed class HostTelemetry
{
    /// <summary>The host meter name.</summary>
    public const string MeterName = "OpaNet.Designer.Host";

    /// <summary>The up-down counter of open <c>/lsp</c> sessions.</summary>
    public const string SessionsActive = "opanet.lsp.sessions.active";

    /// <summary>The configuration section that holds the optional exporter settings.</summary>
    public const string SectionName = "Telemetry";

    /// <summary>The ASP.NET Core hosting source; listening to it makes the host continue an incoming <c>traceparent</c>.</summary>
    public const string AspNetCoreSourceName = "Microsoft.AspNetCore";

    private const string TracesEndpointVariable = "OTEL_EXPORTER_OTLP_TRACES_ENDPOINT";

    private const string MetricsEndpointVariable = "OTEL_EXPORTER_OTLP_METRICS_ENDPOINT";

    private const string TracesPath = "v1/traces";

    private const string MetricsPath = "v1/metrics";

    private readonly UpDownCounter<long> sessionsActive;

    /// <summary>Initializes a new instance of the <see cref="HostTelemetry"/> class.</summary>
    /// <param name="meterFactory">The host's meter factory, so each host instance owns its meter.</param>
    public HostTelemetry(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        this.sessionsActive = meter.CreateUpDownCounter<long>(SessionsActive, unit: "{session}", description: "Open /lsp WebSocket sessions.");
    }

    /// <summary>Records a <c>/lsp</c> session opening.</summary>
    public void SessionOpened() => this.sessionsActive.Add(1);

    /// <summary>Records a <c>/lsp</c> session closing.</summary>
    public void SessionClosed() => this.sessionsActive.Add(-1);

    /// <summary>
    /// Registers <see cref="HostTelemetry"/> and OpenTelemetry tracing and metrics for the <c>OpaNet.Rego</c>, language
    /// server, host and ASP.NET Core (<c>http.server</c>) sources. Collection is always on, so <c>rego.eval</c> and
    /// <c>lsp.request</c> spans are recorded under the HTTP request or WebSocket upgrade they run in (its incoming
    /// <c>traceparent</c> included). Each signal is exported only when <c>Telemetry:OtlpEndpoint</c>, the standard
    /// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> or that signal's <c>OTEL_EXPORTER_OTLP_TRACES_ENDPOINT</c> /
    /// <c>OTEL_EXPORTER_OTLP_METRICS_ENDPOINT</c> is set. A signal-specific variable takes precedence over
    /// <c>Telemetry:OtlpEndpoint</c>, which is a base URL: with the <c>http/protobuf</c> protocol the signal path
    /// (<c>v1/traces</c>, <c>v1/metrics</c>) is appended to it, as the exporter does for <c>OTEL_EXPORTER_OTLP_ENDPOINT</c>.
    /// </summary>
    /// <param name="builder">The application builder.</param>
    public static void Configure(WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<HostTelemetry>();
        var configuration = builder.Configuration;
        var endpoint = configuration[$"{SectionName}:OtlpEndpoint"];
        if (!string.IsNullOrWhiteSpace(endpoint) && !Uri.TryCreate(endpoint, UriKind.Absolute, out _))
        {
            throw new InvalidOperationException($"{SectionName}:OtlpEndpoint '{endpoint}' is not an absolute URI.");
        }

        var tracesOverride = !string.IsNullOrWhiteSpace(configuration[TracesEndpointVariable]);
        var metricsOverride = !string.IsNullOrWhiteSpace(configuration[MetricsEndpointVariable]);
        var (exportTraces, exportMetrics) = ExportedSignals(configuration);

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService("opanet-designer-host"))
            .WithTracing(tracing =>
            {
                tracing.AddSource(RegoTelemetry.ActivitySourceName, LanguageServerMetrics.ActivitySourceName, AspNetCoreSourceName);
                if (exportTraces)
                {
                    tracing.AddOtlpExporter(options => ApplyEndpoint(options, tracesOverride ? null : endpoint, TracesPath));
                }
            })
            .WithMetrics(metrics =>
            {
                metrics.AddMeter(RegoTelemetry.MeterName, LanguageServerMetrics.MeterName, MeterName);
                if (exportMetrics)
                {
                    metrics.AddOtlpExporter(options => ApplyEndpoint(options, metricsOverride ? null : endpoint, MetricsPath));
                }
            });
    }

    /// <summary>Decides which signals get an OTLP exporter: a signal is exported when any endpoint that applies to it is set.</summary>
    /// <param name="configuration">The host configuration, including environment variables.</param>
    /// <returns>Whether traces and metrics are exported.</returns>
    internal static (bool Traces, bool Metrics) ExportedSignals(IConfiguration configuration)
    {
        var exportBase = !string.IsNullOrWhiteSpace(configuration[$"{SectionName}:OtlpEndpoint"])
            || !string.IsNullOrWhiteSpace(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);
        return (
            exportBase || !string.IsNullOrWhiteSpace(configuration[TracesEndpointVariable]),
            exportBase || !string.IsNullOrWhiteSpace(configuration[MetricsEndpointVariable]));
    }

    /// <summary>
    /// Applies <c>Telemetry:OtlpEndpoint</c> to one signal's exporter. gRPC takes the base URL as is; <c>http/protobuf</c>
    /// posts to the base URL plus the signal path, which the exporter only appends itself for the environment variable.
    /// </summary>
    /// <param name="options">The signal's exporter options, already bound from the environment.</param>
    /// <param name="endpoint">The configured base endpoint, or <see langword="null"/> to keep the exporter's own.</param>
    /// <param name="signalPath">The OTLP/HTTP signal path, such as <c>v1/traces</c>.</param>
    internal static void ApplyEndpoint(OtlpExporterOptions options, string? endpoint, string signalPath)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return;
        }

        options.Endpoint = options.Protocol == OtlpExportProtocol.HttpProtobuf
            ? new Uri(endpoint.TrimEnd('/') + "/" + signalPath)
            : new Uri(endpoint);
    }
}