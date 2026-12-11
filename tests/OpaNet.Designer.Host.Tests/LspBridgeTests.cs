// -----------------------------------------------------------------------
// <copyright file="LspBridgeTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Designer.Host.Tests;

using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Designer;
using OpaNet.Rego.Designer.Lsp;
using OpaNet.Rego.LanguageServer;
using OpaNet.Rego.LanguageServer.Analysis;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.TestFixtures.Designer;
using StreamJsonRpc;

/// <summary>
/// Stage 7.1 <c>GET /lsp</c>: the WebSocket bridge to <c>LanguageServerSession</c>, the S4 exchange end to end (A15a),
/// request and session failure isolation (architecture.md 1.1.1) and the 16-session limit (tech-spec 7.1).
/// </summary>
[TestClass]
public sealed class LspBridgeTests
{
    private const string Uri = "file:///workspace/roles.rego";

    private const string Roles =
        "package roles\n\nimport rego.v2\n\nallow if {\n    input.user.role == \"admin\"\n    input.method == \"GET\" or input.method == \"HEAD\"\n}\n";

    [TestMethod]
    public async Task S4_CanvasEditExchange_OverTheWebSocket()
    {
        await using var factory = new DesignerHostFactory();
        await using var client = await LspSocketClient.ConnectAsync(factory);

        (await client.InitializeAsync()).GetProperty("capabilities").ValueKind.Should().Be(JsonValueKind.Object);
        await client.OpenAsync(Uri, Roles, version: 7);
        var model = await client.RequestAsync("rego/blockModel", new BlockModelParams(new TextDocumentIdentifier(Uri)));
        var body = model.GetProperty("rules")[0].GetProperty("body");
        body.GetProperty("children").GetArrayLength().Should().Be(2);

        var edit = JsonDocument.Parse($$"""
            {
              "uri": "{{Uri}}", "version": 7, "op": "insert", "parent": "{{body.GetProperty("id").GetString()}}", "index": 2,
              "payload": { "kind": "compare", "op": "==", "left": { "kind": "ref", "text": "input.user.role" }, "right": { "kind": "empty" } }
            }
            """).RootElement;
        var applied = await client.RequestAsync("rego/applyBlockEdit", edit);
        applied.GetProperty("kind").GetString().Should().Be("applied", "reply {0}", applied.GetRawText());
        var edits = JsonSerializer.Deserialize<List<TextEdit>>(applied.GetProperty("edits").GetRawText(), LspJson.Options)!;
        await client.ReplaceAsync(Uri, ApplyEdits(Roles, edits), version: 8);

        var after = await client.RequestAsync("rego/blockModel", new BlockModelParams(new TextDocumentIdentifier(Uri)));
        after.GetProperty("version").GetInt32().Should().Be(8);
        var children = after.GetProperty("rules")[0].GetProperty("body").GetProperty("children");
        children.GetArrayLength().Should().Be(3);
        var inserted = children[2];
        inserted.GetProperty("kind").GetString().Should().Be("compare");
        inserted.GetProperty("op").GetString().Should().Be("==");
        inserted.GetProperty("left").GetProperty("text").GetString().Should().Be("input.user.role");
        inserted.GetProperty("right").GetProperty("kind").GetString().Should().Be("empty");

        var published = await client.WaitForDiagnosticsAsync(Uri, p => p.Version == 8 && p.Diagnostics.Count > 0);
        published.Diagnostics.Should().Contain(d => d.Message == DiagnosticMapper.EmptySlotMessage, "diagnostics {0}", JsonSerializer.Serialize(published, LspJson.Options));
    }

    [TestMethod]
    [DataRow("""{ "type": "object", "properties": { "user": { "type": "object", "properties": { "role": { "type": "string" } } } } }""", true, DisplayName = "valid schema")]
    [DataRow("""{ "type": 42 }""", false, DisplayName = "invalid schema is ignored")]
    public async Task SchemaTree_ListsInputFieldsFromTheWorkspaceSchemaFile(string schema, bool expectFields)
    {
        var store = new InMemoryWorkspaceStore();
        await store.WriteAsync("w1", StoreSchemaWorkspaceLoader.InputSchemaPath, schema, null, CancellationToken.None);
        await using var factory = new DesignerHostFactory(configureTestServices: s => s.AddSingleton<IWorkspaceStore>(store));
        await using var client = await LspSocketClient.ConnectAsync(factory);

        await client.RequestAsync("initialize", new InitializeParams(null, null, new InitializationOptions("w1", 2)));
        var roots = await client.RequestAsync("rego/schemaTree", new SchemaTreeParams("w1"));

        var input = roots[0];
        input.GetProperty("path").GetString().Should().Be("input");
        var paths = Flatten(input).ToList();
        if (expectFields)
        {
            paths.Should().Contain(["input.user", "input.user.role"]);
        }
        else
        {
            paths.Should().Equal(["input"], "an invalid schema file leaves input untyped instead of failing initialize");
        }
    }

    [TestMethod]
    public async Task ThrowingHandler_FailsOneRequest_AndTheSessionKeepsServing()
    {
        var outcomes = new ConcurrentQueue<string?>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == LanguageServerMetrics.MeterName && instrument.Name == LanguageServerMetrics.RequestDuration)
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<double>((_, _, tags, _) =>
        {
            // Other tests' sessions share the meter name; keep only this test's method.
            if (Tag(tags, "method") as string == ThrowingTarget.Method)
            {
                outcomes.Enqueue(Tag(tags, "outcome") as string);
            }
        });
        listener.Start();

        await using var factory = new DesignerHostFactory(
            configureTestServices: services => services.AddSingleton(new LspExtensionTarget(new ThrowingTarget())));
        await using var client = await LspSocketClient.ConnectAsync(factory);
        await client.InitializeAsync();
        await client.OpenAsync(Uri, Roles, version: 1);

        var failing = () => client.RequestAsync(ThrowingTarget.Method, new { });
        (await failing.Should().ThrowAsync<RemoteInvocationException>()).Which.Message.Should().Contain("test handler failure");

        var hover = await client.RequestAsync("textDocument/hover", new TextDocumentPositionParams(new TextDocumentIdentifier(Uri), new Position(5, 6)));
        hover.ValueKind.Should().Be(JsonValueKind.Object, "hover over 'input' answers on the same session: {0}", hover.GetRawText());
        client.Socket.State.Should().Be(WebSocketState.Open);
        outcomes.Should().Equal([LanguageServerMetrics.OutcomeError], "opanet.lsp.request.duration records the failed request once");
    }

    [TestMethod]
    [DataRow(FaultTrigger.ProtocolError, DisplayName = "protocol error on the transport")]
    [DataRow(FaultTrigger.CorruptDocumentState, DisplayName = "handler reports a corrupt DocumentState")]
    public async Task SessionFault_ClosesThatSocketWith1011_AndOtherSessionsContinue(FaultTrigger trigger)
    {
        await using var factory = new DesignerHostFactory(
            configureTestServices: services => services.AddSingleton(new LspExtensionTarget(new CorruptStateTarget())));
        await using var healthy = await LspSocketClient.ConnectAsync(factory);
        await healthy.InitializeAsync();
        await healthy.OpenAsync(Uri, Roles, version: 1);

        var closeStatus = trigger == FaultTrigger.ProtocolError
            ? await BreakTransportAsync(factory)
            : await CorruptDocumentStateAsync(factory);

        closeStatus.Should().Be(WebSocketCloseStatus.InternalServerError);
        var hover = await healthy.RequestAsync("textDocument/hover", new TextDocumentPositionParams(new TextDocumentIdentifier(Uri), new Position(5, 6)));
        hover.ValueKind.Should().Be(JsonValueKind.Object, "the other session keeps serving: {0}", hover.GetRawText());
        healthy.Socket.State.Should().Be(WebSocketState.Open);
    }

    [TestMethod]
    public async Task ClientDropWithoutCloseFrame_IsADisconnect_NotASessionFault()
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new DesignerHostFactory(configureTestServices: services => services.AddSingleton<ILoggerProvider>(logs));
        var limiter = factory.Services.GetRequiredService<LspSessionLimiter>();
        await using var client = await LspSocketClient.ConnectAsync(factory);
        await client.InitializeAsync();

        client.Socket.Abort();

        await WaitUntilAsync(() => limiter.Active == 0);
        logs.Entries.Should().NotContain(e => e.Level >= LogLevel.Warning && e.Category == typeof(LspBridge).FullName);
        logs.Entries.Should().NotContain(e => e.Level >= LogLevel.Error, "a dropped client is not an unhandled request failure");
    }

    [TestMethod]
    public async Task SeventeenthUpgrade_IsRefusedWith503SessionLimit_UntilASessionCloses()
    {
        await using var factory = new DesignerHostFactory();
        var limiter = factory.Services.GetRequiredService<LspSessionLimiter>();
        var open = new List<LspSocketClient>();
        try
        {
            for (var i = 0; i < LspSessionLimiter.MaxSessions; i++)
            {
                open.Add(await LspSocketClient.ConnectAsync(factory));
            }

            var upgrade = () => factory.ConnectLspAsync();
            (await upgrade.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("503");

            using var http = factory.CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Get, "/lsp");
            request.Headers.Connection.Add("Upgrade");
            request.Headers.Upgrade.Add(new ProductHeaderValue("websocket"));
            request.Headers.Add("Sec-WebSocket-Version", "13");
            request.Headers.Add("Sec-WebSocket-Key", Convert.ToBase64String(Guid.NewGuid().ToByteArray()));
            using var refused = await http.SendAsync(request);
            refused.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            using var body = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
            body.RootElement.GetProperty("code").GetString().Should().Be("opanet_session_limit");

            await open[0].DisposeAsync();
            open.RemoveAt(0);
            await WaitUntilAsync(() => limiter.Active < LspSessionLimiter.MaxSessions);
            await using var replacement = await LspSocketClient.ConnectAsync(factory);
            (await replacement.InitializeAsync()).GetProperty("capabilities").ValueKind.Should().Be(JsonValueKind.Object);
        }
        finally
        {
            foreach (var client in open)
            {
                await client.DisposeAsync();
            }
        }
    }

    [TestMethod]
    public async Task PlainGet_IsRejectedWithoutTakingASlot()
    {
        await using var factory = new DesignerHostFactory();
        using var http = factory.CreateClient();

        using var response = await http.GetAsync("/lsp");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        factory.Services.GetRequiredService<LspSessionLimiter>().Active.Should().Be(0);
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

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var cts = new CancellationTokenSource(LspSocketClient.Timeout);
        while (!condition())
        {
            await Task.Delay(10, cts.Token);
        }
    }

    // A frame that is not JSON-RPC breaks the transport of that session only.
    private static async Task<WebSocketCloseStatus?> BreakTransportAsync(DesignerHostFactory factory)
    {
        using var socket = await factory.ConnectLspAsync();
        await socket.SendAsync(Encoding.UTF8.GetBytes("this is not json"), WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);
        using var cts = new CancellationTokenSource(LspSocketClient.Timeout);
        var received = await socket.ReceiveAsync(new byte[1024], cts.Token);
        received.MessageType.Should().Be(WebSocketMessageType.Close);
        return socket.CloseStatus;
    }

    // The E2E-P7-06 test hook: a handler finds the session's DocumentState corrupt and throws SessionFaultException.
    private static async Task<WebSocketCloseStatus?> CorruptDocumentStateAsync(DesignerHostFactory factory)
    {
        await using var client = await LspSocketClient.ConnectAsync(factory);
        await client.InitializeAsync();
        await client.OpenAsync(Uri, Roles, version: 1);

        // The error reply races the 1011 close, so the request fails either way.
        var corrupt = () => client.RequestAsync(CorruptStateTarget.Method, new { });
        await corrupt.Should().ThrowAsync<Exception>().Where(e => e is RemoteInvocationException || e is ConnectionLostException);
        try
        {
            await client.Rpc.Completion.WaitAsync(LspSocketClient.Timeout);
        }
        catch (Exception ex) when (ex is ConnectionLostException or WebSocketException or IOException)
        {
            // StreamJsonRpc answers the server's close frame on a socket the server already released.
        }

        return client.Socket.CloseStatus;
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

    /// <summary>The paths of <paramref name="node"/> and its descendants, depth first.</summary>
    private static IEnumerable<string> Flatten(JsonElement node) =>
        [node.GetProperty("path").GetString()!, .. node.GetProperty("children").EnumerateArray().SelectMany(Flatten)];

    /// <summary>A host extension method that always throws, registered via <c>ConfigureTestServices</c>.</summary>
    private sealed class ThrowingTarget
    {
        public const string Method = "test/throw";

        [JsonRpcMethod(Method, UseSingleObjectParameterDeserialization = true)]
        public object Throw(object? request) => throw new InvalidOperationException("test handler failure");
    }

    /// <summary>A host extension method standing in for a handler that detects a corrupt <c>DocumentState</c>.</summary>
    private sealed class CorruptStateTarget
    {
        public const string Method = "test/corruptDocumentState";

        [JsonRpcMethod(Method, UseSingleObjectParameterDeserialization = true)]
        public object Corrupt(object? request) => throw new SessionFaultException("DocumentState for roles.rego is corrupt.");
    }

    /// <summary>Records every log entry the host writes.</summary>
    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<(string Category, LogLevel Level, string Message)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class Logger(CapturingLoggerProvider provider, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                provider.Entries.Enqueue((category, logLevel, formatter(state, exception)));
        }
    }

    /// <summary>How <see cref="SessionFault_ClosesThatSocketWith1011_AndOtherSessionsContinue"/> faults a session.</summary>
    public enum FaultTrigger
    {
        /// <summary>A frame that is not JSON-RPC.</summary>
        ProtocolError,

        /// <summary>A handler throws <see cref="SessionFaultException"/> (architecture.md 1.1.1, corrupt <c>DocumentState</c>).</summary>
        CorruptDocumentState,
    }
}
