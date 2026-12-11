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
using OpaNet.TestFixtures.Designer;
using StreamJsonRpc;

/// <summary>
/// A JSON-RPC client on a <c>/lsp</c> WebSocket, framed as the designer frames it: one message per WebSocket message
/// (<see cref="WebSocketMessageHandler"/>). <c>textDocument/publishDiagnostics</c> notifications are collected; other
/// server notifications are ignored.
/// </summary>
internal sealed class LspSocketClient : IAsyncDisposable
{
    /// <summary>The longest a test waits for one exchange.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly DiagnosticsSink diagnostics = new();

    private LspSocketClient(WebSocket socket)
    {
        this.Socket = socket;
        this.Rpc = new JsonRpc(new WebSocketMessageHandler(socket, LanguageServerSession.CreateMessageFormatter()));
        this.Rpc.AddLocalRpcTarget(this.diagnostics);
        this.Rpc.StartListening();
    }

    public WebSocket Socket { get; }

    public JsonRpc Rpc { get; }

    public static async Task<LspSocketClient> ConnectAsync(DesignerHostFactory factory)
    {
        using var cts = new CancellationTokenSource(Timeout);
        return new LspSocketClient(await factory.ConnectLspAsync(cts.Token));
    }

    /// <summary>Wraps a <c>/lsp</c> socket the test connected itself, for example with extra upgrade headers.</summary>
    /// <param name="socket">The connected socket; the client owns it from now on.</param>
    /// <returns>The client.</returns>
    public static LspSocketClient Attach(WebSocket socket) => new(socket);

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

    /// <summary>Waits for the first <c>publishDiagnostics</c> for <paramref name="uri"/> that matches <paramref name="match"/>.</summary>
    /// <param name="uri">The document.</param>
    /// <param name="match">The condition on the published parameters.</param>
    /// <returns>The matching publication.</returns>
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

    /// <summary>Records every <c>textDocument/publishDiagnostics</c> the server sends.</summary>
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
