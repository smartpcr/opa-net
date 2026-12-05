// -----------------------------------------------------------------------
// <copyright file="LspBridge.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer.Lsp;

using System.Diagnostics.Metrics;
using System.Net.WebSockets;
using Microsoft.Extensions.Options;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.LanguageServer;
using OpaNet.Rego.LanguageServer.Analysis;
using OpaNet.Rego.Runtime;
using StreamJsonRpc;

/// <summary>
/// <c>GET /lsp</c> (architecture.md 4.4, 4.5): upgrades to a WebSocket and runs one <see cref="LanguageServerSession"/>
/// over it with StreamJsonRpc's <see cref="WebSocketMessageHandler"/>, one JSON-RPC message per frame. At most
/// <see cref="LspSessionLimiter.MaxSessions"/> sessions run at once; a session that faults (protocol failure or
/// <see cref="LanguageServerSession.Fault"/>) is closed with 1011 (architecture.md 1.1.1). A client that drops without
/// a close frame is a disconnect, not a fault.
/// </summary>
internal static class LspBridge
{
    /// <summary>The error code of a refused upgrade when every session slot is taken (tech-spec 7.1).</summary>
    public const string SessionLimitCode = "opanet_session_limit";

    /// <summary>The error code of a <c>/lsp</c> request that is not a WebSocket upgrade.</summary>
    public const string InvalidRequestCode = "opanet_invalid_request";

    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(5);

    private static readonly Lazy<Capabilities> SupportedCapabilities = new(RegoEngineBuilder.SupportedCapabilities);

    /// <summary>Registers the session limiter, the default workspace loader and the per-session language server options.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The <paramref name="services"/>, for chaining.</returns>
    public static IServiceCollection AddLspBridge(this IServiceCollection services)
    {
        services.AddSingleton<LspSessionLimiter>();
        services.AddSingleton<IWorkspaceLoader, StoreSchemaWorkspaceLoader>();

        // Transient so each /lsp session reads the current Designer:CanvasEnabled kill switch (architecture.md 6.2).
        // The meter comes from IMeterFactory, which caches it by name for the host's lifetime: every session records on
        // one shared meter, so closing a session cannot complete (and drop from export) the instruments of open ones.
        services.AddTransient(sp => new LanguageServerOptions
        {
            Capabilities = SupportedCapabilities.Value,
            Meter = sp.GetRequiredService<IMeterFactory>().Create(LanguageServerMetrics.MeterName),
            AdditionalTargets = [.. sp.GetServices<LspExtensionTarget>().Select(t => t.Target)],
            CanvasEnabled = sp.GetRequiredService<IOptionsMonitor<DesignerOptions>>().CurrentValue.CanvasEnabled,
        });
        return services;
    }

    /// <summary>Maps <c>GET /lsp</c>.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The endpoint convention builder.</returns>
    public static IEndpointConventionBuilder MapLsp(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/lsp", HandleAsync);

    private static async Task HandleAsync(
        HttpContext context,
        LspSessionLimiter limiter,
        IWorkspaceLoader loader,
        LanguageServerOptions options,
        HostTelemetry telemetry,
        ILoggerFactory loggerFactory)
    {
        if (!IsUpgradeAttempt(context))
        {
            await WriteErrorAsync(context, StatusCodes.Status400BadRequest, InvalidRequestCode, "/lsp requires a WebSocket upgrade.");
            return;
        }

        // The slot is taken before the upgrade so a 17th client is refused with a readable HTTP response.
        if (!limiter.TryAcquire())
        {
            await WriteErrorAsync(
                context,
                StatusCodes.Status503ServiceUnavailable,
                SessionLimitCode,
                $"The designer host already serves {LspSessionLimiter.MaxSessions} language server sessions; close one and retry.");
            return;
        }

        try
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, InvalidRequestCode, "The WebSocket upgrade request is malformed.");
                return;
            }

            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            telemetry.SessionOpened();
            try
            {
                // Runs under the upgrade request's activity, which the session adopts as the parent of its lsp.request spans.
                await RunSessionAsync(socket, loader, options, loggerFactory.CreateLogger(typeof(LspBridge)), context.RequestAborted);
            }
            finally
            {
                telemetry.SessionClosed();
            }
        }
        finally
        {
            limiter.Release();
        }
    }

    private static async Task RunSessionAsync(
        WebSocket socket, IWorkspaceLoader loader, LanguageServerOptions options, ILogger logger, CancellationToken aborted)
    {
        Exception? fault = null;
        var disconnected = false;
        var session = LanguageServerSession.Start(
            new WebSocketMessageHandler(socket, LanguageServerSession.CreateMessageFormatter()), loader, options);
        try
        {
            await session.Completion.WaitAsync(aborted);
        }
        catch (OperationCanceledException) when (aborted.IsCancellationRequested)
        {
            // The client went away without a close handshake; there is nobody left to tell.
            disconnected = true;
        }
        catch (Exception ex) when (IsDisconnect(ex, socket))
        {
            disconnected = true;
            logger.LogDebug(ex, "LSP client disconnected without a close handshake.");
        }
        catch (Exception ex)
        {
            // A protocol failure, or a SessionFaultException / LanguageServerSession.Fault (for example a corrupt
            // DocumentState), ends this session only (architecture.md 1.1.1, session fault).
            fault = ex;
            logger.LogWarning(ex, "LSP session faulted; closing its WebSocket with 1011.");
        }
        finally
        {
            await session.DisposeAsync();
        }

        if (!disconnected)
        {
            await CloseAsync(socket, fault);
        }
    }

    // A peer that drops without a close frame is a disconnect, not a session fault: nobody is left to receive 1011.
    // Kestrel reports the drop as ConnectionLostException or WebSocketException on a socket that is no longer Open;
    // an IOException means the underlying stream ended (TestServer reports a drop that way, its socket still Open).
    private static bool IsDisconnect(Exception ex, WebSocket socket)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (current is IOException
                || (current is ConnectionLostException or WebSocketException && socket.State is not WebSocketState.Open))
            {
                return true;
            }
        }

        return false;
    }

    private static async Task CloseAsync(WebSocket socket, Exception? fault)
    {
        if (socket.State is not (WebSocketState.Open or WebSocketState.CloseReceived))
        {
            return;
        }

        var (status, description) = fault is null
            ? (WebSocketCloseStatus.NormalClosure, "Session ended.")
            : (WebSocketCloseStatus.InternalServerError, "Session fault; reconnect and reopen documents.");
        using var timeout = new CancellationTokenSource(CloseTimeout);
        try
        {
            await socket.CloseOutputAsync(status, description, timeout.Token);
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException)
        {
            // The peer is already gone.
        }
    }

    private static bool IsUpgradeAttempt(HttpContext context) =>
        context.WebSockets.IsWebSocketRequest
        || string.Equals(context.Request.Headers.Upgrade, "websocket", StringComparison.OrdinalIgnoreCase);

    private static Task WriteErrorAsync(HttpContext context, int status, string code, string message) =>
        Results.Json(new ErrorResponse(code, message), statusCode: status).ExecuteAsync(context);

    /// <summary>The body of a refused <c>/lsp</c> request (tech-spec 7.1).</summary>
    /// <param name="Code">The catalog code.</param>
    /// <param name="Message">A human-readable explanation.</param>
    internal sealed record ErrorResponse(string Code, string Message);
}
