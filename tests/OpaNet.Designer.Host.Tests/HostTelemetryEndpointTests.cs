// -----------------------------------------------------------------------
// <copyright file="HostTelemetryEndpointTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Designer.Host.Tests;

using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Designer;
using OpenTelemetry.Exporter;

/// <summary>
/// Stage 7.3: which signals get an OTLP exporter, and the endpoint <c>Telemetry:OtlpEndpoint</c> gives each of them.
/// </summary>
[TestClass]
public sealed class HostTelemetryEndpointTests
{
    [TestMethod]
    public void ExportedSignals_IsOff_WithoutAnyEndpoint()
    {
        HostTelemetry.ExportedSignals(Config()).Should().Be((false, false));
    }

    [TestMethod]
    [DataRow("Telemetry:OtlpEndpoint")]
    [DataRow("OTEL_EXPORTER_OTLP_ENDPOINT")]
    public void ExportedSignals_ExportsBoth_ForABaseEndpoint(string key)
    {
        HostTelemetry.ExportedSignals(Config((key, "http://collector:4317"))).Should().Be((true, true));
    }

    [TestMethod]
    public void ExportedSignals_ExportsTracesOnly_ForTheTracesEndpoint()
    {
        HostTelemetry.ExportedSignals(Config(("OTEL_EXPORTER_OTLP_TRACES_ENDPOINT", "http://collector:4318/v1/traces")))
            .Should().Be((true, false));
    }

    [TestMethod]
    public void ExportedSignals_ExportsMetricsOnly_ForTheMetricsEndpoint()
    {
        HostTelemetry.ExportedSignals(Config(("OTEL_EXPORTER_OTLP_METRICS_ENDPOINT", "http://collector:4318/v1/metrics")))
            .Should().Be((false, true));
    }

    [TestMethod]
    [DataRow("http://collector:4318", "v1/traces", "http://collector:4318/v1/traces")]
    [DataRow("http://collector:4318/otlp/", "v1/metrics", "http://collector:4318/otlp/v1/metrics")]
    public void ApplyEndpoint_AppendsTheSignalPath_ForHttpProtobuf(string endpoint, string signalPath, string expected)
    {
        var options = new OtlpExporterOptions { Protocol = OtlpExportProtocol.HttpProtobuf };

        HostTelemetry.ApplyEndpoint(options, endpoint, signalPath);

        options.Endpoint.Should().Be(new Uri(expected));
    }

    [TestMethod]
    public void ApplyEndpoint_UsesTheBaseUrl_ForGrpc()
    {
        var options = new OtlpExporterOptions { Protocol = OtlpExportProtocol.Grpc };

        HostTelemetry.ApplyEndpoint(options, "http://collector:4317", "v1/traces");

        options.Endpoint.Should().Be(new Uri("http://collector:4317"));
    }

    [TestMethod]
    public void ApplyEndpoint_KeepsTheExportersEndpoint_WhenNoneIsConfigured()
    {
        var signalEndpoint = new Uri("http://collector:4318/v1/traces");
        var options = new OtlpExporterOptions { Protocol = OtlpExportProtocol.HttpProtobuf, Endpoint = signalEndpoint };

        HostTelemetry.ApplyEndpoint(options, null, "v1/traces");

        options.Endpoint.Should().Be(signalEndpoint);
    }

    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();
}
