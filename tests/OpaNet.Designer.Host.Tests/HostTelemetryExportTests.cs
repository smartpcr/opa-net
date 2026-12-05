// -----------------------------------------------------------------------
// <copyright file="HostTelemetryExportTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Designer.Host.Tests;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.LanguageServer;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

/// <summary>
/// Stage 7.3: the host's own OpenTelemetry providers (not a test listener) collect the engine, language server, host
/// and ASP.NET Core signals (architecture.md 6.2). An in-process processor and metric reader are added to the host's
/// providers, so nothing leaves the process; without the host's <c>AddSource</c>/<c>AddMeter</c> subscriptions they
/// would see nothing.
/// </summary>
[TestClass]
public sealed class HostTelemetryExportTests
{
    private const string AuthzPolicy = "package authz\n\nallow if input.user.admin == true\n";

    [TestMethod]
    public async Task TracerProvider_CollectsHttpCompileEvalAndLspSpans_InTheCallersTrace()
    {
        var spans = new CollectingProcessor();
        await using var factory = new DesignerHostFactory(
            configureTestServices: services => services.ConfigureOpenTelemetryTracerProvider(b => b.AddProcessor(spans)));
        var evalTrace = ActivityTraceId.CreateRandom();
        var lspTrace = ActivityTraceId.CreateRandom();

        using (var client = factory.CreateClient())
        {
            client.DefaultRequestHeaders.Add("traceparent", Traceparent(evalTrace));
            using var response = await client.PostAsJsonAsync("/api/v1/eval", new
            {
                query = "data.authz.allow",
                modules = new[] { new { path = "authz.rego", text = AuthzPolicy } },
                input = new { user = new { admin = true } },
            });
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var socketClient = factory.Server.CreateWebSocketClient();
        socketClient.ConfigureRequest = request => request.Headers["traceparent"] = Traceparent(lspTrace);
        using (var cts = new CancellationTokenSource(LspSocketClient.Timeout))
        {
            var socket = await socketClient.ConnectAsync(new UriBuilder(factory.Server.BaseAddress) { Scheme = "ws", Path = "lsp" }.Uri, cts.Token);
            await using var lsp = LspSocketClient.Attach(socket);
            await lsp.InitializeAsync();
        }

        // http.server spans end after the response (or the WebSocket session) completes; wait for both.
        await spans.WaitForAsync(a => a.TraceId == evalTrace && a.Source.Name == "Microsoft.AspNetCore");
        await spans.WaitForAsync(a => a.TraceId == lspTrace && a.Source.Name == "Microsoft.AspNetCore");

        var eval = spans.Ended.Where(a => a.TraceId == evalTrace).ToList();
        var http = eval.Single(a => a.Source.Name == "Microsoft.AspNetCore");
        eval.Should().Contain(a => a.Source.Name == RegoTelemetry.ActivitySourceName && a.OperationName == RegoTelemetry.CompileActivityName);
        eval.Single(a => a.Source.Name == RegoTelemetry.ActivitySourceName && a.OperationName == RegoTelemetry.EvalActivityName)
            .ParentSpanId.Should().Be(http.SpanId, "rego.eval runs under the request's http.server span");

        var upgrade = spans.Ended.Single(a => a.TraceId == lspTrace && a.Source.Name == "Microsoft.AspNetCore");
        spans.Ended.Single(a => a.TraceId == lspTrace && a.Source.Name == LanguageServerMetrics.ActivitySourceName)
            .ParentSpanId.Should().Be(upgrade.SpanId, "lsp.request is a child of the WebSocket upgrade");
    }

    [TestMethod]
    public async Task MeterProvider_CollectsEngineLanguageServerAndHostMetrics()
    {
        var exporter = new CollectingMetricExporter();
        await using var factory = new DesignerHostFactory(
            configureTestServices: services => services.ConfigureOpenTelemetryMeterProvider(b => b.AddReader(new BaseExportingMetricReader(exporter))));

        using (var client = factory.CreateClient())
        {
            using var response = await client.PostAsJsonAsync("/api/v1/eval", new
            {
                query = "data.authz.allow",
                modules = new[] { new { path = "authz.rego", text = AuthzPolicy } },
            });
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        await using (var lsp = await LspSocketClient.ConnectAsync(factory))
        {
            await lsp.InitializeAsync();
        }

        factory.Services.GetRequiredService<MeterProvider>().ForceFlush(10_000).Should().BeTrue();

        exporter.Names.Should().Contain(
            [RegoTelemetry.CompileDurationInstrument, RegoTelemetry.EvalDurationInstrument, LanguageServerMetrics.RequestDuration, "opanet.lsp.sessions.active"]);
    }

    private static string Traceparent(ActivityTraceId traceId) => $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01";

    /// <summary>Records every span the host's tracer provider ends.</summary>
    private sealed class CollectingProcessor : BaseProcessor<Activity>
    {
        private readonly ConcurrentQueue<Activity> ended = new();

        public IReadOnlyCollection<Activity> Ended => this.ended;

        public override void OnEnd(Activity data) => this.ended.Enqueue(data);

        public async Task WaitForAsync(Func<Activity, bool> match)
        {
            using var cts = new CancellationTokenSource(LspSocketClient.Timeout);
            while (!this.ended.Any(match))
            {
                await Task.Delay(10, cts.Token);
            }
        }
    }

    /// <summary>Records the names of the metrics the host's meter provider exports.</summary>
    private sealed class CollectingMetricExporter : BaseExporter<Metric>
    {
        private readonly ConcurrentDictionary<string, bool> names = new(StringComparer.Ordinal);

        public IReadOnlyCollection<string> Names => [.. this.names.Keys];

        public override ExportResult Export(in Batch<Metric> batch)
        {
            foreach (var metric in batch)
            {
                this.names[metric.Name] = true;
            }

            return ExportResult.Success;
        }
    }
}
