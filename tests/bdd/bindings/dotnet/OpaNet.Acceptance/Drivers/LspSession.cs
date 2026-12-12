// -----------------------------------------------------------------------
// <copyright file="LspSession.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Support;

/// <summary>
/// One <c>host.lsp</c> session: a JSON-RPC client over the designer host's <c>/lsp</c> WebSocket, one message per frame
/// (the host's <c>WebSocketMessageHandler</c>). A background loop reads every frame into an inbox, so a notification
/// that arrives between steps is reported by the next step, and records the close status when the host closes.
/// </summary>
public sealed class LspSession : IAsyncDisposable
{
    private readonly WebSocket socket;
    private readonly Channel<OrderedMap> inbox = Channel.CreateUnbounded<OrderedMap>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource stopping = new();
    private readonly SemaphoreSlim sending = new(1, 1);
    private readonly Task receiving;
    private long nextId;
    private int closeCode = -1;

    /// <summary>Initializes a new instance of the <see cref="LspSession"/> class and starts reading.</summary>
    /// <param name="name">The session name from the step.</param>
    /// <param name="socket">The connected <c>/lsp</c> socket; the session owns it.</param>
    public LspSession(string name, WebSocket socket)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        this.Name = name;
        this.socket = socket ?? throw new ArgumentNullException(nameof(socket));
        this.receiving = Task.Run(this.ReceiveAsync);
    }

    /// <summary>Gets the session name.</summary>
    public string Name { get; }

    /// <summary>Gets the close status the host sent, or <see langword="null"/> while the session is open.</summary>
    public int? CloseCode => Volatile.Read(ref this.closeCode) is var code and >= 0 ? code : null;

    /// <summary>Gets whether the socket has ended, by a close or a dropped connection.</summary>
    public bool Ended => this.receiving.IsCompleted;

    /// <summary>Gets whether an <c>initialize</c> request on this session got a result.</summary>
    public bool Initialized { get; private set; }

    /// <summary>
    /// Sends <paramref name="method"/> as a request (or a notification), and reads until its response arrives and, when
    /// <paramref name="waitFor"/> is given, until <paramref name="waitForCount"/> notifications of that method arrive.
    /// Every notification read on the way is returned, and separately those of <paramref name="waitFor"/> read after the
    /// send, in arrival order. Nothing is sent once the session has ended; the reply then carries only the close code.
    /// </summary>
    /// <returns>
    /// The response (<see langword="null"/> for a notification or an ended session), every notification, and the
    /// <paramref name="waitFor"/> notifications read after the send (empty without <paramref name="waitFor"/>).
    /// </returns>
    public async Task<(OrderedMap? Response, List<object?> Notifications, List<object?> Waited)> SendAsync(
        string method, object? parameters, bool notification, string? waitFor, CancellationToken cancellationToken, int waitForCount = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(waitForCount, 1);
        var notifications = new List<object?>();
        if (this.Ended)
        {
            this.Drain(null, notifications);
            return (null, notifications, []);
        }

        long? id = notification ? null : Interlocked.Increment(ref this.nextId);
        var message = new OrderedMap();
        message.Set("jsonrpc", "2.0");
        if (id is { } value)
        {
            message.Set("id", value);
        }

        message.Set("method", method);
        if (parameters is not null)
        {
            message.Set("params", parameters);
        }

        // Notifications already in the inbox are still reported, but only those read after the send can satisfy
        // `waitFor`; otherwise a stale notification from an earlier step would end the wait early.
        this.Drain(null, notifications);
        var fresh = notifications.Count;
        await this.WriteAsync(message, cancellationToken).ConfigureAwait(false);
        OrderedMap? response = null;
        var seen = waitFor is null;
        while ((id is not null && response is null) || !seen)
        {
            if (!await this.inbox.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                break;
            }

            var drained = this.Drain(id, notifications);
            response ??= drained;
            seen = seen || Waited().Count() >= waitForCount;
        }

        var rest = this.Drain(id, notifications);
        response ??= rest;
        if (id is not null && method == "initialize" && response?.Has("result") == true)
        {
            this.Initialized = true;
        }

        return (response, notifications, waitFor is null ? [] : [.. Waited()]);

        IEnumerable<OrderedMap> Waited() =>
            notifications.Skip(fresh).OfType<OrderedMap>().Where(n => string.Equals(n.Value("method") as string, waitFor, StringComparison.Ordinal));
    }

    /// <summary>Waits until the host closes the socket, or <paramref name="cancellationToken"/> fires.</summary>
    public Task WaitClosedAsync(CancellationToken cancellationToken) => this.receiving.WaitAsync(cancellationToken);

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (this.socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await this.socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "host.lsp session ended", budget.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException)
            {
                // The host is already gone.
            }
        }

        await this.stopping.CancelAsync().ConfigureAwait(false);
        await this.receiving.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        this.socket.Dispose();
        this.stopping.Dispose();
        this.sending.Dispose();
    }

    // Reads what the inbox holds now: notifications are collected, a request from the server is answered with a null
    // result (the harness registers no client capability), and the response to `id` is returned.
    private OrderedMap? Drain(long? id, List<object?> notifications)
    {
        OrderedMap? response = null;
        while (this.inbox.Reader.TryRead(out var message))
        {
            var hasId = message.Has("id");
            if (message.Value("method") is string)
            {
                if (hasId)
                {
                    var reply = new OrderedMap();
                    reply.Set("jsonrpc", "2.0");
                    reply.Set("id", message.Value("id"));
                    reply.Set("result", null);
                    _ = this.WriteAsync(reply, this.stopping.Token);
                }
                else
                {
                    notifications.Add(message);
                }
            }
            else if (hasId && id is { } wanted && message.Value("id") is long got && got == wanted)
            {
                response = message;
            }
        }

        return response;
    }

    private async Task WriteAsync(OrderedMap message, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonText.Write(message, "host.lsp message"));
        await this.sending.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await this.socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this.sending.Release();
        }
    }

    private async Task ReceiveAsync()
    {
        var buffer = new byte[16 * 1024];
        using var frame = new MemoryStream();
        try
        {
            while (true)
            {
                var result = await this.socket.ReceiveAsync(buffer, this.stopping.Token).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    Volatile.Write(ref this.closeCode, (int)(result.CloseStatus ?? WebSocketCloseStatus.Empty));
                    return;
                }

                frame.Write(buffer, 0, result.Count);
                if (!result.EndOfMessage)
                {
                    continue;
                }

                var text = Encoding.UTF8.GetString(frame.GetBuffer(), 0, (int)frame.Length);
                frame.SetLength(0);
                if (JsonText.Read(text) is OrderedMap message)
                {
                    this.inbox.Writer.TryWrite(message);
                }
            }
        }
        catch (Exception e) when (e is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException or System.Text.Json.JsonException)
        {
            // A dropped connection, a frame that is not JSON, or the session's own disposal ends the loop.
        }
        finally
        {
            this.inbox.Writer.TryComplete();
        }
    }
}
