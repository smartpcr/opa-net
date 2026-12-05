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
    /// <c>traceparent</c> included); they are exported only when
    /// <c>Telemetry:OtlpEndpoint</c> (or the standard <c>OTEL_EXPORTER_OTLP_ENDPOINT</c>) is set.
    /// </summary>
    /// <param name="builder">The application builder.</param>
    public static void Configure(WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<HostTelemetry>();
        var endpoint = builder.Configuration[$"{SectionName}:OtlpEndpoint"];
        var export = !string.IsNullOrWhiteSpace(endpoint)
            || !string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);
        if (!string.IsNullOrWhiteSpace(endpoint) && !Uri.TryCreate(endpoint, UriKind.Absolute, out _))
        {
            throw new InvalidOperationException($"{SectionName}:OtlpEndpoint '{endpoint}' is not an absolute URI.");
        }

        void ConfigureOtlp(OtlpExporterOptions options)
        {
            if (!string.IsNullOrWhiteSpace(endpoint))
            {
                options.Endpoint = new Uri(endpoint);
            }
        }

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService("opanet-designer-host"))
            .WithTracing(tracing =>
            {
                tracing.AddSource(RegoTelemetry.ActivitySourceName, LanguageServerMetrics.ActivitySourceName, AspNetCoreSourceName);
                if (export)
                {
                    tracing.AddOtlpExporter(ConfigureOtlp);
                }
            })
            .WithMetrics(metrics =>
            {
                metrics.AddMeter(RegoTelemetry.MeterName, LanguageServerMetrics.MeterName, MeterName);
                if (export)
                {
                    metrics.AddOtlpExporter(ConfigureOtlp);
                }
            });
    }
}
