// -----------------------------------------------------------------------
// <copyright file="LspBridgeTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Designer.Host.Tests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Designer.Lsp;
using OpaNet.Rego.LanguageServer.Protocol;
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
    }

    [TestMethod]
    public async Task ThrowingHandler_FailsOneRequest_AndTheSessionKeepsServing()
    {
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
    }

    [TestMethod]
    public async Task SessionFault_ClosesThatSocketWith1011_AndOtherSessionsContinue()
    {
        await using var factory = new DesignerHostFactory();
        using var faulted = await factory.ConnectLspAsync();
        await using var healthy = await LspSocketClient.ConnectAsync(factory);

        // A frame that is not JSON-RPC breaks the transport of that session only.
        await faulted.SendAsync(Encoding.UTF8.GetBytes("this is not json"), WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);
        using var cts = new CancellationTokenSource(LspSocketClient.Timeout);
        var received = await faulted.ReceiveAsync(new byte[1024], cts.Token);

        received.MessageType.Should().Be(WebSocketMessageType.Close);
        faulted.CloseStatus.Should().Be(WebSocketCloseStatus.InternalServerError);
        (await healthy.InitializeAsync()).GetProperty("capabilities").ValueKind.Should().Be(JsonValueKind.Object);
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

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var cts = new CancellationTokenSource(LspSocketClient.Timeout);
        while (!condition())
        {
            await Task.Delay(10, cts.Token);
        }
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

    /// <summary>A host extension method that always throws, registered via <c>ConfigureTestServices</c>.</summary>
    private sealed class ThrowingTarget
    {
        public const string Method = "test/throw";

        [JsonRpcMethod(Method, UseSingleObjectParameterDeserialization = true)]
        public object Throw(object? request) => throw new InvalidOperationException("test handler failure");
    }
}
