// -----------------------------------------------------------------------
// <copyright file="host-observability-and-kill-switchesSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.designer_host;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpaNet.Rego;
using OpaNet.Rego.LanguageServer;
using OpaNet.Rego.LanguageServer.Protocol;
using Reqnroll;
using StreamJsonRpc;
using DesignerProgram = OpaNet.Rego.Designer.Program;

/// <summary>
/// Step definitions for <c>host-observability-and-kill-switches.feature</c> (Stage 7.3). Every scenario needs an
/// in-memory configuration override or a listener on the host's own meters, so each one always runs the real host
/// pipeline on an in-process <see cref="WebApplicationFactory{T}"/> (TestServer, no socket), whether or not
/// <c>OPANET_DESIGNER_HOST_URL</c> is set (e2e-scenarios.md section 0.1 routing rule).
/// </summary>
[Binding]
public sealed class HostObservabilityAndKillSwitchesSteps
{
    private const string SessionsActive = "opanet.lsp.sessions.active";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly IReqnrollOutputHelper output;
    private readonly List<KillSwitchHostFactory> factories = [];
    private readonly List<LspSession> sessions = [];
    private readonly ConcurrentQueue<long> deltas = new();

    private KillSwitchHostFactory? factory;
    private HttpClient? http;
    private MeterListener? meterListener;
    private LspSession? session;
    private JsonElement initializeResult;
    private object? evalRequest;
    private HttpResponseMessage? evalResponse;

    public HostObservabilityAndKillSwitchesSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private KillSwitchHostFactory Factory => this.factory ?? throw new InvalidOperationException("No designer host was started.");

    private HttpClient Http => this.http ?? throw new InvalidOperationException("No designer host was started.");

    private LspSession Session => this.session ?? throw new InvalidOperationException("No /lsp session is connected.");

    // ---------------- host provisioning ----------------
    [Given(@"^the designer host started by DesignerHostFactory with the in-memory configuration override ""([^""]+)"" = ""([^""]*)""$")]
    public void GivenHostWithOverride(string key, string value)
    {
        this.output.WriteLine($"DesignerHostFactory with {key}={value} (always in-process: the container takes no overrides)");
        this.factory = this.Start(new Dictionary<string, string?> { [key] = value });
        this.http = this.factory.CreateClient();
    }

    [Given(@"^the designer host started by DesignerHostFactory with default configuration and no overrides$")]
    public void GivenDefaultHost()
    {
        this.factory = this.Start(settings: null);
        this.http = this.factory.CreateClient();
    }

    // ---------------- eval kill switch (E2E-P7-16 row 2) ----------------
    [When(@"^the kill-switch eval request runs ""([^""]+)"" with input (\{.*\}) and the module ""([^""]+)"":$")]
    public async Task WhenEvalRuns(string query, string input, string path, string module)
    {
        this.evalRequest = new
        {
            query,
            modules = new[] { new { path, text = Normalize(module) } },
            input = JsonNode.Parse(input),
        };
        this.evalResponse = await this.Http.PostAsJsonAsync("/api/v1/eval", this.evalRequest);
    }

    [Then(@"^the kill-switch eval response is (\d+) with code ""([^""]+)""$")]
    public async Task ThenEvalResponseIs(int status, string code)
    {
        var response = this.evalResponse ?? throw new InvalidOperationException("No eval request was sent.");
        var text = await response.Content.ReadAsStringAsync();
        ((int)response.StatusCode).Should().Be(status, "body: {0}", text);
        using var body = JsonDocument.Parse(text);
        body.RootElement.GetProperty("code").GetString().Should().Be(code, "body: {0}", text);
    }

    [Then(@"^the same eval request against a default-configured DesignerHostFactory returns 200 with results\[0\] true$")]
    public async Task ThenDefaultHostEvaluates()
    {
        // The control: the identical request succeeds without the switch, so the 503 is the switch's doing.
        using var client = this.Start(settings: null).CreateClient();
        using var response = await client.PostAsJsonAsync("/api/v1/eval", this.evalRequest);
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, "body: {0}", text);
        using var body = JsonDocument.Parse(text);
        body.RootElement.GetProperty("results")[0].ValueKind.Should().Be(JsonValueKind.True, "body: {0}", text);
    }

    // ---------------- canvas kill switch (E2E-P7-14) ----------------
    [Given(@"^a kill-switch LSP session connected to ""/lsp""$")]
    public async Task GivenLspSession() => this.session = await this.ConnectAsync(this.Factory);

    [When(@"^the kill-switch LSP session sends initialize$")]
    public async Task WhenInitialize() => this.initializeResult = await this.Session.InitializeAsync();

    [Then(@"^the initialize result's experimental capabilities report canvasEnabled (true|false)$")]
    public void ThenCanvasEnabled(bool expected) =>
        CanvasEnabled(this.initializeResult).Should().Be(expected, "initialize result: {0}", this.initializeResult.GetRawText());

    [Then(@"^after didOpen of ""([^""]+)"" the kill-switch LSP session's rego/blockModel is refused with RequestFailed$")]
    public async Task ThenBlockModelRefused(string uri)
    {
        await this.Session.Rpc.NotifyWithParameterObjectAsync(
            "textDocument/didOpen",
            new DidOpenTextDocumentParams(new TextDocumentItem(uri, "rego", 1, "package authz\n\nallow if input.user.admin == true\n")));
        var blockModel = () => this.Session.RequestAsync("rego/blockModel", new BlockModelParams(new TextDocumentIdentifier(uri)));
        (await blockModel.Should().ThrowAsync<RemoteInvocationException>("a client that ignores the capability still cannot use the canvas"))
            .Which.ErrorCode.Should().Be(LspErrorCodes.RequestFailed);
    }

    [Then(@"^a default-configured DesignerHostFactory advertises canvasEnabled true$")]
    public async Task ThenDefaultHostAdvertisesCanvas()
    {
        var control = await this.ConnectAsync(this.Start(settings: null));
        var result = await control.InitializeAsync();
        CanvasEnabled(result).Should().BeTrue("initialize result: {0}", result.GetRawText());
    }

    // ---------------- A18 host metrics (E2E-P7-15) ----------------
    [Given(@"^a MeterListener on the host's ""([^""]+)"" instrument$")]
    public void GivenMeterListener(string instrumentName)
    {
        // Each host owns its meters through its IMeterFactory, so parallel scenarios' hosts cannot leak in here.
        var meterFactory = this.Factory.Services.GetRequiredService<IMeterFactory>();
        this.meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Meter.Scope == meterFactory && instrument.Name == instrumentName)
                {
                    l.EnableMeasurementEvents(instrument);
                }
            },
        };
        this.meterListener.SetMeasurementEventCallback<long>((_, delta, _, _) => this.deltas.Enqueue(delta));
        this.meterListener.Start();
    }

    [When(@"^a kill-switch LSP session opens on ""/lsp"" and initializes$")]
    public async Task WhenSessionOpens()
    {
        this.session = await this.ConnectAsync(this.Factory);
        this.initializeResult = await this.session.InitializeAsync();
    }

    [Then(@"^""([^""]+)"" has recorded exactly \+1$")]
    public void ThenRecordedPlusOne(string instrumentName)
    {
        instrumentName.Should().Be(SessionsActive);
        this.deltas.Should().Equal([1L], "the gauge rises once the upgrade is accepted");
    }

    [When(@"^the kill-switch LSP session closes$")]
    public async Task WhenSessionCloses()
    {
        var closing = this.Session;
        this.sessions.Remove(closing);
        this.session = null;
        await closing.DisposeAsync();
    }

    [Then(@"^""([^""]+)"" records \+1 then -1$")]
    public async Task ThenRecordsPlusOneThenMinusOne(string instrumentName)
    {
        instrumentName.Should().Be(SessionsActive);

        // The server records -1 when its session loop ends, just after the close handshake.
        // Poll until a deadline rather than cancelling, so a missing -1 fails with the recorded deltas.
        var deadline = Stopwatch.StartNew();
        while (this.deltas.Count < 2 && deadline.Elapsed < Timeout)
        {
            await Task.Delay(10);
        }

        this.deltas.Should().Equal([1L, -1L], "the gauge must fall when the session closes");
    }

    [Then(@"^a traced eval request with a traceparent header yields a ""([^""]+)"" activity on the same trace id$")]
    public async Task ThenTraceFlowsIntoEval(string activityName)
    {
        activityName.Should().Be(RegoTelemetry.EvalActivityName);
        var traceId = ActivityTraceId.CreateRandom();
        var stopped = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == RegoTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a =>
            {
                // Parallel scenarios share the static source; keep only this scenario's trace.
                if (a.TraceId == traceId)
                {
                    stopped.Enqueue(a);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/eval")
        {
            Content = JsonContent.Create(new
            {
                query = "data.authz.allow",
                modules = new[] { new { path = "authz.rego", text = "package authz\n\nallow if input.user.admin == true\n" } },
                input = new { user = new { admin = true } },
            }),
        };
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01");
        using var response = await this.Http.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK, "body: {0}", await response.Content.ReadAsStringAsync());
        var eval = stopped.Should().Contain(a => a.OperationName == activityName).Which;
        eval.TraceId.Should().Be(traceId);
        eval.ParentSpanId.Should().NotBe(default(ActivitySpanId));
    }

    // ---------------- teardown ----------------
    [AfterScenario]
    public async Task TearDownAsync()
    {
        foreach (var open in this.sessions)
        {
            await open.DisposeAsync();
        }

        this.evalResponse?.Dispose();
        this.meterListener?.Dispose();
        this.http?.Dispose();
        foreach (var host in this.factories)
        {
            await host.DisposeAsync();
        }
    }

    private static bool CanvasEnabled(JsonElement initializeResult) =>
        initializeResult.GetProperty("capabilities").GetProperty("experimental").GetProperty("canvasEnabled").GetBoolean();

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n') + "\n";

    private KillSwitchHostFactory Start(IReadOnlyDictionary<string, string?>? settings)
    {
        var host = new KillSwitchHostFactory(settings);
        this.factories.Add(host);
        return host;
    }

    private async Task<LspSession> ConnectAsync(KillSwitchHostFactory host)
    {
        using var cts = new CancellationTokenSource(Timeout);
        var socket = await host.Server.CreateWebSocketClient().ConnectAsync(
            new UriBuilder(host.Server.BaseAddress) { Scheme = "ws", Path = "lsp" }.Uri, cts.Token);
        var opened = new LspSession(socket);
        this.sessions.Add(opened);
        return opened;
    }

    /// <summary>
    /// The real designer host pipeline on <see cref="TestServer"/> (in-memory transport, no socket) with in-memory
    /// configuration overrides (<c>service:designer-host</c>).
    /// </summary>
    private sealed class KillSwitchHostFactory(IReadOnlyDictionary<string, string?>? settings) : WebApplicationFactory<DesignerProgram>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            if (settings is not null)
            {
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(settings));
            }
        }
    }

    /// <summary>A JSON-RPC client framed as the designer frames it: one message per WebSocket message.</summary>
    private sealed class LspSession : IAsyncDisposable
    {
        public LspSession(WebSocket socket)
        {
            this.Socket = socket;
            this.Rpc = new JsonRpc(new WebSocketMessageHandler(socket, LanguageServerSession.CreateMessageFormatter()));
            this.Rpc.StartListening();
        }

        public WebSocket Socket { get; }

        public JsonRpc Rpc { get; }

        public Task<JsonElement> InitializeAsync() =>
            this.RequestAsync("initialize", new InitializeParams(null, null, new InitializationOptions(null, 2)));

        public async Task<JsonElement> RequestAsync(string method, object request)
        {
            using var cts = new CancellationTokenSource(Timeout);
            return (await this.Rpc.InvokeWithParameterObjectAsync<JsonElement>(method, request, cts.Token)).Clone();
        }

        public async ValueTask DisposeAsync()
        {
            using var cts = new CancellationTokenSource(Timeout);
            try
            {
                if (this.Socket.State == WebSocketState.Open)
                {
                    await this.Socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "scenario done", cts.Token);
                    await this.Rpc.Completion.WaitAsync(cts.Token);
                }
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ConnectionLostException or ObjectDisposedException or IOException)
            {
                // StreamJsonRpc answers the server's close frame on a socket that is already closed.
            }

            this.Rpc.Dispose();
            this.Socket.Dispose();
        }
    }
}
