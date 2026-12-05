// -----------------------------------------------------------------------
// <copyright file="LspSocketClient.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Designer.Host.Tests;

using System.Net.WebSockets;
using System.Text.Json;
using OpaNet.Rego.LanguageServer;
using OpaNet.Rego.LanguageServer.Protocol;
using StreamJsonRpc;

/// <summary>
/// A JSON-RPC client on a <c>/lsp</c> WebSocket, framed as the designer frames it: one message per WebSocket message
/// (<see cref="WebSocketMessageHandler"/>). Server notifications are ignored.
/// </summary>
internal sealed class LspSocketClient : IAsyncDisposable
{
    /// <summary>The longest a test waits for one exchange.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private LspSocketClient(WebSocket socket)
    {
        this.Socket = socket;
        this.Rpc = new JsonRpc(new WebSocketMessageHandler(socket, LanguageServerSession.CreateMessageFormatter()));
        this.Rpc.StartListening();
    }

    public WebSocket Socket { get; }

    public JsonRpc Rpc { get; }

    public static async Task<LspSocketClient> ConnectAsync(DesignerHostFactory factory)
    {
        using var cts = new CancellationTokenSource(Timeout);
        return new LspSocketClient(await factory.ConnectLspAsync(cts.Token));
    }

    public Task<JsonElement> InitializeAsync() =>
        this.RequestAsync("initialize", new InitializeParams(null, null, new InitializationOptions(null, 2)));

    public Task OpenAsync(string uri, string text, int version) =>
        this.Rpc.NotifyWithParameterObjectAsync("textDocument/didOpen", new DidOpenTextDocumentParams(new TextDocumentItem(uri, "rego", version, text)));

    public Task ReplaceAsync(string uri, string text, int version) =>
        this.Rpc.NotifyWithParameterObjectAsync(
            "textDocument/didChange",
            new DidChangeTextDocumentParams(new VersionedTextDocumentIdentifier(uri, version), [new TextDocumentContentChangeEvent(null, text)]));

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
                // The server answers the close; the client's read loop then ends the connection.
                await this.Socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "test done", cts.Token);
                await this.Rpc.Completion.WaitAsync(cts.Token);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ConnectionLostException or ObjectDisposedException)
        {
            // StreamJsonRpc answers the server's close frame with CloseAsync on a socket that is already closed.
        }

        this.Rpc.Dispose();
        this.Socket.Dispose();
    }
}
