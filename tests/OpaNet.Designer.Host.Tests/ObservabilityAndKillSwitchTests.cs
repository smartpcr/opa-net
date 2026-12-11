// -----------------------------------------------------------------------
// <copyright file="ObservabilityAndKillSwitchTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Designer.Host.Tests;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.LanguageServer;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.TestFixtures.Designer;
using StreamJsonRpc;

/// <summary>
/// Stage 7.3: the <c>Designer</c> kill switches (architecture.md 6.2, tech-spec 7.1), the
/// <c>opanet.lsp.sessions.active</c> gauge and trace context propagation (A18, E2E-P7-14..16).
/// </summary>
[TestClass]
public sealed class ObservabilityAndKillSwitchTests
{
    private const string Uri = "file:///workspace/authz.rego";
    private const string AuthzPolicy = "package authz\n\nallow if input.user.admin == true\n";

    [TestMethod]
    public async Task EvalKillSwitch_Returns503EvalDisabled()
    {
        await using var factory = new DesignerHostFactory(settings: new Dictionary<string, string?> { ["Designer:EvalEnabled"] = "false" });
        using var client = factory.CreateClient();

        using var response = await PostEvalAsync(client);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("code").GetString().Should().Be("opanet_eval_disabled");
    }

    [TestMethod]
    public async Task EvalKillSwitch_DefaultsToEnabled()
    {
        await using var factory = new DesignerHostFactory();
        using var client = factory.CreateClient();

        using var response = await PostEvalAsync(client);

        response.StatusCode.Should().Be(HttpStatusCode.OK, "the same request E2E-P7-16 disables succeeds by default");
    }

    [TestMethod]
    public async Task CanvasKillSwitch_IsAdvertised_AndTheBlockMethodsAreRefused()
    {
        await using var factory = new DesignerHostFactory(settings: new Dictionary<string, string?> { ["Designer:CanvasEnabled"] = "false" });
        await using var client = await LspSocketClient.ConnectAsync(factory);

        var result = await client.InitializeAsync();

        result.GetProperty("capabilities").GetProperty("experimental").GetProperty("canvasEnabled").GetBoolean().Should().BeFalse();
        await client.OpenAsync(Uri, AuthzPolicy, version: 1);
        var blockModel = () => client.RequestAsync("rego/blockModel", new BlockModelParams(new TextDocumentIdentifier(Uri)));
        (await blockModel.Should().ThrowAsync<RemoteInvocationException>())
            .Which.ErrorCode.Should().Be(LspErrorCodes.RequestFailed, "a client that ignores the capability still cannot use the canvas");
        var hover = await client.RequestAsync("textDocument/hover", new TextDocumentPositionParams(new TextDocumentIdentifier(Uri), new Position(2, 10)));
        hover.ValueKind.Should().Be(JsonValueKind.Object, "the text editor keeps working: {0}", hover.GetRawText());
    }

    [TestMethod]
    public async Task CanvasKillSwitch_DefaultsToEnabled()
    {
        await using var factory = new DesignerHostFactory();
        await using var client = await LspSocketClient.ConnectAsync(factory);

        var result = await client.InitializeAsync();

        result.GetProperty("capabilities").GetProperty("experimental").GetProperty("canvasEnabled").GetBoolean().Should().BeTrue();
    }

    [TestMethod]
    public async Task SessionsActive_RecordsPlusOneThenMinusOne()
    {
        await using var factory = new DesignerHostFactory();

        // Each host owns its meters through its IMeterFactory, so other tests' hosts cannot leak into this listener.
        var meterFactory = factory.Services.GetRequiredService<IMeterFactory>();
        var deltas = new ConcurrentQueue<long>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Scope == meterFactory && instrument.Name == "opanet.lsp.sessions.active")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, delta, _, _) => deltas.Enqueue(delta));
        listener.Start();

        await using (var client = await LspSocketClient.ConnectAsync(factory))
        {
            await client.InitializeAsync();
            deltas.Should().Equal([1L], "the gauge rises once the upgrade is accepted");
        }

        // The server records -1 when its session loop ends, just after the close handshake.
        using var cts = new CancellationTokenSource(LspSocketClient.Timeout);
        while (deltas.Count < 2)
        {
            await Task.Delay(10, cts.Token);
        }

        deltas.Should().Equal([1L, -1L]);
    }

    [TestMethod]
    public async Task TraceContext_FlowsFromTheEvalRequestIntoRegoEval()
    {
        var traceId = ActivityTraceId.CreateRandom();
        var stopped = new ConcurrentQueue<Activity>();
        using var listener = Listen(RegoTelemetry.ActivitySourceName, traceId, stopped);
        await using var factory = new DesignerHostFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01");

        using var response = await PostEvalAsync(client);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var eval = stopped.Should().Contain(a => a.OperationName == RegoTelemetry.EvalActivityName).Which;
        eval.TraceId.Should().Be(traceId);
        eval.ParentSpanId.Should().NotBe(default(ActivitySpanId));
    }

    [TestMethod]
    public async Task TraceContext_FlowsFromTheWebSocketUpgradeIntoLspRequests()
    {
        var traceId = ActivityTraceId.CreateRandom();
        var stopped = new ConcurrentQueue<Activity>();
        using var listener = Listen(LanguageServerMetrics.ActivitySourceName, traceId, stopped);
        await using var factory = new DesignerHostFactory();
        var socketClient = factory.Server.CreateWebSocketClient();
        socketClient.ConfigureRequest = request => request.Headers["traceparent"] = $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01";
        using var cts = new CancellationTokenSource(LspSocketClient.Timeout);
        var socket = await socketClient.ConnectAsync(new UriBuilder(factory.Server.BaseAddress) { Scheme = "ws", Path = "lsp" }.Uri, cts.Token);
        await using (var client = LspSocketClient.Attach(socket))
        {
            await client.InitializeAsync();
        }

        var request = stopped.Should().Contain(a => a.OperationName == LanguageServerMetrics.RequestActivityName).Which;
        request.TraceId.Should().Be(traceId);
        request.GetTagItem("rpc.method").Should().Be("initialize");
        request.GetTagItem("outcome").Should().Be(LanguageServerMetrics.OutcomeOk);
    }

    private static ActivityListener Listen(string source, ActivityTraceId traceId, ConcurrentQueue<Activity> stopped)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == source,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a =>
            {
                // Parallel tests share the static sources; keep only this test's trace.
                if (a.TraceId == traceId)
                {
                    stopped.Enqueue(a);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static Task<HttpResponseMessage> PostEvalAsync(HttpClient client) =>
        client.PostAsJsonAsync("/api/v1/eval", new
        {
            query = "data.authz.allow",
            modules = new[] { new { path = "authz.rego", text = AuthzPolicy } },
            input = new { user = new { admin = true } },
        });
}
