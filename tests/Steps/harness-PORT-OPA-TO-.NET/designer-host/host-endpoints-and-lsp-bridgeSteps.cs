// -----------------------------------------------------------------------
// <copyright file="host-endpoints-and-lsp-bridgeSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.designer_host;

using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using OpaNet.Rego.Designer.Lsp;
using OpaNet.Rego.LanguageServer;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.TestFixtures;
using Reqnroll;
using StreamJsonRpc;
using DesignerProgram = OpaNet.Rego.Designer.Program;

/// <summary>
/// Step definitions for <c>host-endpoints-and-lsp-bridge.feature</c> (Stage 7.1). With
/// <c>OPANET_DESIGNER_HOST_URL</c> unset (the gate) every scenario runs the real host pipeline on
/// <see cref="DesignerHostFactory"/> (TestServer: in-memory transport, no socket) and reaches <c>/lsp</c> through
/// <see cref="TestServer.CreateWebSocketClient"/>. Only <c>@HostContract</c> scenarios switch to real HTTP and a
/// <see cref="ClientWebSocket"/> when the variable is set (the compose path, e2e-scenarios.md section 0.1); the
/// web-root fixture, the throwing handler and the host-global 16-session limit always use the factory.
/// </summary>
[Binding]
public sealed class HostEndpointsAndLspBridgeSteps
{
    /// <summary>The compose path's connection env-var (e2e-scenarios.md section 0.1).</summary>
    public const string HostUrlVariable = "OPANET_DESIGNER_HOST_URL";

    private const string HostContractTag = "HostContract";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly ScenarioContext scenario;
    private readonly IReqnrollOutputHelper output;
    private readonly Dictionary<string, HttpResponseMessage> responses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> bodies = new(StringComparer.Ordinal);
    private readonly List<LspClient> sessions = [];
    private readonly ConcurrentQueue<string?> throwOutcomes = new();

    private DesignerHostFactory? factory;
    private Uri? remoteBase;
    private HttpClient? http;
    private TempDirFixture? webRoot;
    private MeterListener? listener;
    private LspClient? client;
    private string? documentUri;
    private string? documentText;
    private int documentVersion;
    private JsonElement blockModel;
    private JsonElement blockEditReply;
    private HttpResponseMessage? last;
    private Exception? requestError;
    private JsonElement hover;
    private Exception? refusedUpgrade;

    public HostEndpointsAndLspBridgeSteps(ScenarioContext scenario, IReqnrollOutputHelper output)
    {
        this.scenario = scenario;
        this.output = output;
    }

    private HttpClient Http => this.http ?? throw new InvalidOperationException("No designer host was started.");

    private LspClient Client => this.client ?? throw new InvalidOperationException("No /lsp client is connected.");

    private DesignerHostFactory Factory =>
        this.factory ?? throw new InvalidOperationException("This step needs the in-process DesignerHostFactory.");

    private JsonElement TopGroup => this.blockModel.GetProperty("rules")[0].GetProperty("body");

    // ---------------- host provisioning ----------------
    [Given(@"^the designer host started by DesignerHostFactory$")]
    public void GivenDesignerHost()
    {
        var url = Environment.GetEnvironmentVariable(HostUrlVariable);
        if (!string.IsNullOrWhiteSpace(url) && this.scenario.ScenarioInfo.CombinedTags.Contains(HostContractTag))
        {
            // Host-contract scenario on the compose path: the already-running host, over a real socket.
            this.remoteBase = new Uri(url.TrimEnd('/') + "/");
            this.http = new HttpClient { BaseAddress = this.remoteBase, Timeout = Timeout };
            this.output.WriteLine($"Host contract against {HostUrlVariable}={this.remoteBase}");
            return;
        }

        this.StartFactory(new DesignerHostFactory());
    }

    [Given(@"^a TempDirFixture web root holding ""([^""]+)"" with the body:$")]
    [Given(@"^the web root holds ""([^""]+)"" with the body:$")]
    public void GivenWebRootFile(string relativePath, string body)
    {
        this.webRoot ??= new TempDirFixture();
        this.bodies[relativePath] = body;
        this.webRoot.WriteFile(relativePath, body);
    }

    [Given(@"^the designer host started by DesignerHostFactory with that web root$")]
    public void GivenDesignerHostWithWebRoot()
    {
        var root = this.webRoot ?? throw new InvalidOperationException("No web root fixture was written.");
        this.StartFactory(new DesignerHostFactory(webRootPath: root.Path));
    }

    [Given(@"^the designer host started by DesignerHostFactory with a test-only throwing handler ""([^""]+)"" registered via ConfigureTestServices$")]
    public void GivenDesignerHostWithThrowingHandler(string method)
    {
        method.Should().Be(ThrowingTarget.Method);
        this.listener = new MeterListener();
        this.listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == LanguageServerMetrics.MeterName && instrument.Name == LanguageServerMetrics.RequestDuration)
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        this.listener.SetMeasurementEventCallback<double>((_, _, tags, _) =>
        {
            // The meter name is shared with every other session in the process; keep only this scenario's method.
            if (Tag(tags, "method") as string == ThrowingTarget.Method)
            {
                this.throwOutcomes.Enqueue(Tag(tags, "outcome") as string);
            }
        });
        this.listener.Start();

        this.StartFactory(new DesignerHostFactory(
            configureTestServices: services => services.AddSingleton(new LspExtensionTarget(new ThrowingTarget()))));
    }

    // ---------------- HTTP endpoints ----------------
    [When(@"^GET ""([^""]+)"" is called$")]
    public async Task WhenGet(string path) => this.last = await this.GetAsync(path);

    [When(@"^GET ""([^""]+)"", GET ""([^""]+)"" and GET ""([^""]+)"" are requested$")]
    public async Task WhenGetThree(string first, string second, string third)
    {
        foreach (var path in new[] { first, second, third })
        {
            await this.GetAsync(path);
        }
    }

    [Then(@"^the response status is (\d+)$")]
    public void ThenStatus(int status) =>
        ((int)(this.last ?? throw new InvalidOperationException("No request was sent.")).StatusCode).Should().Be(status);

    [Then(@"^the health body has status ""([^""]+)"", a non-empty version and opaCapabilities ""([^""]+)""$")]
    public async Task ThenHealthBody(string status, string opaCapabilities)
    {
        var text = await this.last!.Content.ReadAsStringAsync();
        using var body = JsonDocument.Parse(text);
        body.RootElement.GetProperty("status").GetString().Should().Be(status, "body {0}", text);
        body.RootElement.GetProperty("version").GetString().Should().NotBeNullOrWhiteSpace("body {0}", text);
        body.RootElement.GetProperty("opaCapabilities").GetString().Should().Be(opaCapabilities, "body {0}", text);
    }

    [Then(@"^every one of those responses is 200$")]
    public void ThenAllOk()
    {
        this.responses.Should().HaveCount(3);
        foreach (var (path, response) in this.responses)
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK, "GET {0}", path);
        }
    }

    [Then(@"^""([^""]+)"" and ""([^""]+)"" return the index.html body$")]
    public async Task ThenIndexBody(string first, string second)
    {
        var index = this.bodies["index.html"];
        foreach (var path in new[] { first, second })
        {
            (await this.responses[path].Content.ReadAsStringAsync()).Should().Be(index, "GET {0} serves index.html", path);
        }
    }

    [Then(@"^""([^""]+)"" has content type ""([^""]+)""$")]
    public void ThenContentType(string path, string mediaType) =>
        this.responses[path].Content.Headers.ContentType!.MediaType.Should().Be(mediaType);

    // ---------------- /lsp exchange ----------------
    [Given(@"^a WebSocket client connected to ""/lsp""$")]
    public async Task GivenLspClient() => this.client = await this.ConnectAsync();

    [Given(@"^the client sends initialize$")]
    [When(@"^the client sends initialize$")]
    public async Task WhenInitialize()
    {
        var reply = await this.Client.RequestAsync("initialize", new InitializeParams(null, null, new InitializationOptions(null, 2)));
        reply.GetProperty("capabilities").ValueKind.Should().Be(JsonValueKind.Object, "initialize reply {0}", reply.GetRawText());
    }

    [Given(@"^the client sends didOpen for ""([^""]+)"" at version (\d+) with the text:$")]
    [When(@"^the client sends didOpen for ""([^""]+)"" at version (\d+) with the text:$")]
    public async Task WhenDidOpen(string uri, int version, string text)
    {
        this.documentUri = uri;
        this.documentText = text.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
        this.documentVersion = version;
        await this.Client.Rpc.NotifyWithParameterObjectAsync(
            "textDocument/didOpen", new DidOpenTextDocumentParams(new TextDocumentItem(uri, "rego", version, this.documentText)));
    }

    [When(@"^the client sends rego/blockModel$")]
    public async Task WhenBlockModel() =>
        this.blockModel = await this.Client.RequestAsync("rego/blockModel", new BlockModelParams(new TextDocumentIdentifier(this.documentUri!)));

    [Then(@"^the first rule's top group has (\d+) children$")]
    public void ThenTopGroupChildren(int count) =>
        this.TopGroup.GetProperty("children").GetArrayLength().Should().Be(count, "block model {0}", this.blockModel.GetRawText());

    [When(@"^the client sends rego/applyBlockEdit inserting compare ""([^""]+)"" ""([^""]+)"" an empty slot at index (\d+) of the first rule's top group$")]
    public async Task WhenApplyBlockEdit(string left, string op, int index)
    {
        var edit = new
        {
            uri = this.documentUri,
            version = this.documentVersion,
            op = "insert",
            parent = this.TopGroup.GetProperty("id").GetString(),
            index,
            payload = new { kind = "compare", op, left = new { kind = "ref", text = left }, right = new { kind = "empty" } },
        };
        this.blockEditReply = await this.Client.RequestAsync("rego/applyBlockEdit", edit);
    }

    [Then(@"^the block edit reply is ""([^""]+)""$")]
    public void ThenBlockEditReply(string kind) =>
        this.blockEditReply.GetProperty("kind").GetString().Should().Be(kind, "reply {0}", this.blockEditReply.GetRawText());

    [When(@"^the client applies the returned edits locally and sends didChange for version (\d+)$")]
    public async Task WhenApplyEditsAndDidChange(int version)
    {
        var edits = JsonSerializer.Deserialize<List<TextEdit>>(this.blockEditReply.GetProperty("edits").GetRawText(), LspJson.Options)!;
        edits.Should().NotBeEmpty();
        this.documentText = ApplyEdits(this.documentText!, edits);
        this.documentVersion = version;
        await this.Client.Rpc.NotifyWithParameterObjectAsync(
            "textDocument/didChange",
            new DidChangeTextDocumentParams(
                new VersionedTextDocumentIdentifier(this.documentUri!, version), [new TextDocumentContentChangeEvent(null, this.documentText)]));
    }

    [Then(@"^the block model is at version (\d+)$")]
    public void ThenBlockModelVersion(int version) =>
        this.blockModel.GetProperty("version").GetInt32().Should().Be(version);

    [Then(@"^child (\d+) of the first rule's top group is a ""([^""]+)"" block ""([^""]+)"" ""([^""]+)"" with an ""([^""]+)"" right operand$")]
    public void ThenInsertedChild(int index, string kind, string left, string op, string rightKind)
    {
        var child = this.TopGroup.GetProperty("children")[index];
        child.GetProperty("kind").GetString().Should().Be(kind, "child {0}", child.GetRawText());
        child.GetProperty("op").GetString().Should().Be(op);
        child.GetProperty("left").GetProperty("text").GetString().Should().Be(left);
        child.GetProperty("right").GetProperty("kind").GetString().Should().Be(rightKind);
    }

    [Then(@"^a publishDiagnostics for version (\d+) contains ""([^""]+)""$")]
    public async Task ThenDiagnostics(int version, string message)
    {
        var published = await this.Client.WaitForDiagnosticsAsync(this.documentUri!, p => p.Version == version && p.Diagnostics.Count > 0);
        published.Diagnostics.Should().Contain(
            d => d.Message == message, "diagnostics {0}", JsonSerializer.Serialize(published, LspJson.Options));
    }

    // ---------------- request failure isolation ----------------
    [When(@"^the client sends the request ""([^""]+)""$")]
    public async Task WhenSendRequest(string method)
    {
        try
        {
            await this.Client.RequestAsync(method, new { });
        }
        catch (Exception ex)
        {
            this.requestError = ex;
        }
    }

    [When(@"^the client sends textDocument/hover at line (\d+) character (\d+)$")]
    public async Task WhenHover(int line, int character) =>
        this.hover = await this.Client.RequestAsync(
            "textDocument/hover", new TextDocumentPositionParams(new TextDocumentIdentifier(this.documentUri!), new Position(line, character)));

    [Then(@"^the ""([^""]+)"" request received a JSON-RPC error containing ""([^""]+)""$")]
    public void ThenJsonRpcError(string method, string message)
    {
        this.requestError.Should().BeOfType<RemoteInvocationException>("{0} must fail with a JSON-RPC error, not a transport failure", method);
        this.requestError!.Message.Should().Contain(message);
    }

    [Then(@"^the hover succeeded on the same session$")]
    public void ThenHoverSucceeded() =>
        this.hover.ValueKind.Should().Be(JsonValueKind.Object, "hover over 'input' answers on the same session: {0}", this.hover.GetRawText());

    [Then(@"^the WebSocket is still open$")]
    public void ThenSocketOpen() => this.Client.Socket.State.Should().Be(WebSocketState.Open);

    [Then(@"^""([^""]+)"" recorded exactly one ""([^""]+)"" measurement with outcome ""([^""]+)""$")]
    public void ThenMetric(string instrument, string method, string outcome)
    {
        instrument.Should().Be(LanguageServerMetrics.RequestDuration);
        method.Should().Be(ThrowingTarget.Method);
        this.throwOutcomes.Should().Equal([outcome]);
    }

    // ---------------- session limit ----------------
    [Given(@"^(\d+) open ""/lsp"" sessions$")]
    public async Task GivenOpenSessions(int count)
    {
        _ = this.Factory;
        for (var i = 0; i < count; i++)
        {
            var session = await this.ConnectAsync();
            await session.RequestAsync("initialize", new InitializeParams(null, null, new InitializationOptions(null, 2)));
        }
    }

    [When(@"^a 17th WebSocket upgrade of ""/lsp"" is attempted$")]
    public async Task WhenSeventeenthUpgrade()
    {
        this.sessions.Should().HaveCount(16);
        try
        {
            using var cts = new CancellationTokenSource(Timeout);
            using var socket = await this.ConnectSocketAsync(cts.Token);
        }
        catch (Exception ex)
        {
            this.refusedUpgrade = ex;
        }
    }

    [Then(@"^the upgrade is refused with status (\d+)$")]
    public void ThenUpgradeRefused(int status)
    {
        // TestServer's WebSocket client reports a non-101 answer as "Incomplete handshake, status code: <n>".
        this.refusedUpgrade.Should().BeOfType<InvalidOperationException>("the 17th upgrade must be refused");
        this.refusedUpgrade!.Message.Should().Contain(status.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Then(@"^the same upgrade sent as a raw HTTP request to ""/lsp"" receives (\d+) with code ""([^""]+)""$")]
    public async Task ThenRawUpgradeRefused(int status, string code)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "lsp");
        request.Headers.Connection.Add("Upgrade");
        request.Headers.Upgrade.Add(new ProductHeaderValue("websocket"));
        request.Headers.Add("Sec-WebSocket-Version", "13");
        request.Headers.Add("Sec-WebSocket-Key", Convert.ToBase64String(Guid.NewGuid().ToByteArray()));
        using var refused = await this.Http.SendAsync(request);

        ((int)refused.StatusCode).Should().Be(status);
        var text = await refused.Content.ReadAsStringAsync();
        using var body = JsonDocument.Parse(text);
        body.RootElement.GetProperty("code").GetString().Should().Be(code, "body {0}", text);
    }

    [Then(@"^after one of the 16 sessions closes a new ""/lsp"" session initializes$")]
    public async Task ThenSlotFreed()
    {
        var closing = this.sessions[0];
        this.sessions.RemoveAt(0);
        await closing.DisposeAsync();

        // The slot is released when the server finishes the session; retry the upgrade until it is accepted.
        using var cts = new CancellationTokenSource(Timeout);
        LspClient? replacement = null;
        while (replacement is null)
        {
            try
            {
                replacement = await this.ConnectAsync();
            }
            catch (InvalidOperationException) when (!cts.IsCancellationRequested)
            {
                await Task.Delay(20, cts.Token);
            }
        }

        var reply = await replacement.RequestAsync("initialize", new InitializeParams(null, null, new InitializationOptions(null, 2)));
        reply.GetProperty("capabilities").ValueKind.Should().Be(JsonValueKind.Object);
    }

    // ---------------- teardown ----------------
    [AfterScenario]
    public async Task TearDownAsync()
    {
        foreach (var session in this.sessions)
        {
            await session.DisposeAsync();
        }

        foreach (var response in this.responses.Values)
        {
            response.Dispose();
        }

        this.last?.Dispose();
        this.listener?.Dispose();
        this.http?.Dispose();
        if (this.factory is not null)
        {
            await this.factory.DisposeAsync();
        }

        this.webRoot?.Dispose();
    }

    private static object? Tag(ReadOnlySpan<KeyValuePair<string, object?>> tags, string key)
    {
        foreach (var tag in tags)
        {
            if (tag.Key == key)
            {
                return tag.Value;
            }
        }

        return null;
    }

    private static string ApplyEdits(string source, IEnumerable<TextEdit> edits)
    {
        var result = source;
        foreach (var edit in edits.OrderByDescending(e => OffsetOf(source, e.Range.Start)))
        {
            var start = OffsetOf(source, edit.Range.Start);
            var end = OffsetOf(source, edit.Range.End);
            result = string.Concat(result.AsSpan(0, start), edit.NewText, result.AsSpan(end));
        }

        return result;
    }

    private static int OffsetOf(string text, Position position)
    {
        var offset = 0;
        for (var line = 0; line < position.Line; line++)
        {
            offset = text.IndexOf('\n', offset) + 1;
        }

        return offset + position.Character;
    }

    private void StartFactory(DesignerHostFactory host)
    {
        this.factory = host;
        this.http = host.CreateClient();
    }

    private async Task<HttpResponseMessage> GetAsync(string path)
    {
        var response = await this.Http.GetAsync(path.TrimStart('/'));
        this.responses[path] = response;
        return response;
    }

    private Task<WebSocket> ConnectSocketAsync(CancellationToken cancellationToken)
    {
        if (this.factory is not null)
        {
            return this.factory.ConnectLspAsync(cancellationToken);
        }

        var target = new UriBuilder(new Uri(this.remoteBase!, "lsp")) { Scheme = this.remoteBase!.Scheme == "https" ? "wss" : "ws" }.Uri;
        return ConnectRemoteAsync(target, cancellationToken);

        static async Task<WebSocket> ConnectRemoteAsync(Uri target, CancellationToken cancellationToken)
        {
            var socket = new ClientWebSocket();
            try
            {
                await socket.ConnectAsync(target, cancellationToken);
                return socket;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    }

    private async Task<LspClient> ConnectAsync()
    {
        using var cts = new CancellationTokenSource(Timeout);
        var session = new LspClient(await this.ConnectSocketAsync(cts.Token));
        this.sessions.Add(session);
        return session;
    }

    /// <summary>
    /// The real designer host pipeline on <see cref="TestServer"/>: in-memory transport, no socket
    /// (<c>service:designer-host</c>).
    /// </summary>
    private sealed class DesignerHostFactory : WebApplicationFactory<DesignerProgram>
    {
        private readonly string? webRootPath;
        private readonly Action<IServiceCollection>? configureTestServices;

        public DesignerHostFactory(string? webRootPath = null, Action<IServiceCollection>? configureTestServices = null)
        {
            this.webRootPath = webRootPath;
            this.configureTestServices = configureTestServices;
        }

        /// <summary>Opens a WebSocket to <c>/lsp</c>; a non-101 answer surfaces as <see cref="InvalidOperationException"/>.</summary>
        public Task<WebSocket> ConnectLspAsync(CancellationToken cancellationToken) =>
            this.Server.CreateWebSocketClient().ConnectAsync(
                new UriBuilder(this.Server.BaseAddress) { Scheme = "ws", Path = "lsp" }.Uri, cancellationToken);

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            if (this.webRootPath is not null)
            {
                builder.UseWebRoot(this.webRootPath);

                // In Development the host also overlays the project's wwwroot through the static web assets
                // manifest; once the designer bundle is built there it shadows the fixture root. Point it elsewhere.
                builder.UseSetting(WebHostDefaults.StaticWebAssetsKey, Path.Combine(this.webRootPath, "no.staticwebassets.runtime.json"));
            }

            if (this.configureTestServices is not null)
            {
                builder.ConfigureTestServices(this.configureTestServices);
            }
        }
    }

    /// <summary>A host extension method that always throws, registered via <c>ConfigureTestServices</c>.</summary>
    private sealed class ThrowingTarget
    {
        public const string Method = "test/throw";

        [JsonRpcMethod(Method, UseSingleObjectParameterDeserialization = true)]
        public object Throw(object? request) => throw new InvalidOperationException("test handler failure");
    }

    /// <summary>
    /// A JSON-RPC client framed as the designer frames it: one message per WebSocket message. Every
    /// <c>textDocument/publishDiagnostics</c> is collected.
    /// </summary>
    private sealed class LspClient : IAsyncDisposable
    {
        private readonly DiagnosticsSink diagnostics = new();

        public LspClient(WebSocket socket)
        {
            this.Socket = socket;
            this.Rpc = new JsonRpc(new WebSocketMessageHandler(socket, LanguageServerSession.CreateMessageFormatter()));
            this.Rpc.AddLocalRpcTarget(this.diagnostics);
            this.Rpc.StartListening();
        }

        public WebSocket Socket { get; }

        public JsonRpc Rpc { get; }

        public async Task<JsonElement> RequestAsync(string method, object request)
        {
            using var cts = new CancellationTokenSource(Timeout);
            return (await this.Rpc.InvokeWithParameterObjectAsync<JsonElement>(method, request, cts.Token)).Clone();
        }

        public async Task<PublishDiagnosticsParams> WaitForDiagnosticsAsync(string uri, Func<PublishDiagnosticsParams, bool> match)
        {
            using var cts = new CancellationTokenSource(Timeout);
            while (true)
            {
                var arrived = this.diagnostics.Arrived;
                if (this.diagnostics.Published.FirstOrDefault(p => p.Uri == uri && match(p)) is { } found)
                {
                    return found;
                }

                await arrived.WaitAsync(cts.Token);
            }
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

        private sealed class DiagnosticsSink
        {
            private readonly object gate = new();
            private readonly List<PublishDiagnosticsParams> published = [];
            private TaskCompletionSource arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public IReadOnlyList<PublishDiagnosticsParams> Published
            {
                get
                {
                    lock (this.gate)
                    {
                        return [.. this.published];
                    }
                }
            }

            // Completes on the next publication; read it before Published so no publication is missed.
            public Task Arrived
            {
                get
                {
                    lock (this.gate)
                    {
                        return this.arrived.Task;
                    }
                }
            }

            [JsonRpcMethod("textDocument/publishDiagnostics", UseSingleObjectParameterDeserialization = true)]
            public void OnPublishDiagnostics(PublishDiagnosticsParams request)
            {
                TaskCompletionSource signal;
                lock (this.gate)
                {
                    this.published.Add(request);
                    signal = this.arrived;
                    this.arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
                }

                signal.SetResult();
            }
        }
    }
}
