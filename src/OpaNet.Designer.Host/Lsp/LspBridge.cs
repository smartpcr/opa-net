// -----------------------------------------------------------------------
// <copyright file="LspBridge.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer.Lsp;

using System.Net.WebSockets;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.LanguageServer;
using OpaNet.Rego.LanguageServer.Analysis;
using OpaNet.Rego.Runtime;
using StreamJsonRpc;

/// <summary>
/// <c>GET /lsp</c> (architecture.md 4.4, 4.5): upgrades to a WebSocket and runs one <see cref="LanguageServerSession"/>
/// over it with StreamJsonRpc's <see cref="WebSocketMessageHandler"/>, one JSON-RPC message per frame. At most
/// <see cref="LspSessionLimiter.MaxSessions"/> sessions run at once; a session that faults is closed with 1011
/// (architecture.md 1.1.1).
/// </summary>
internal static class LspBridge
{
    /// <summary>The error code of a refused upgrade when every session slot is taken (tech-spec 7.1).</summary>
    public const string SessionLimitCode = "opanet_session_limit";

    /// <summary>The error code of a <c>/lsp</c> request that is not a WebSocket upgrade.</summary>
    public const string InvalidRequestCode = "opanet_invalid_request";

    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Registers the session limiter, the default workspace loader and the language server options.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The <paramref name="services"/>, for chaining.</returns>
    public static IServiceCollection AddLspBridge(this IServiceCollection services)
    {
        services.AddSingleton<LspSessionLimiter>();
        services.AddSingleton<IWorkspaceLoader, EmptyWorkspaceLoader>();
        services.AddSingleton(sp => new LanguageServerOptions
        {
            Capabilities = SupportedCapabilities(),
            AdditionalTargets = [.. sp.GetServices<LspExtensionTarget>().Select(t => t.Target)],
        });
        return services;
    }

    /// <summary>Maps <c>GET /lsp</c>.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The endpoint convention builder.</returns>
    public static IEndpointConventionBuilder MapLsp(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/lsp", HandleAsync);

    /// <summary>
    /// The engine's supported profile (C-12): every builtin the runtime registry implements, as the facade computes it
    /// for <c>Capabilities.Supported</c>.
    /// </summary>
    internal static Capabilities SupportedCapabilities()
    {
        var registry = BuiltinRegistry.CreateBuilder()
            .AddDefaultBuiltins()
            .AddCryptoBuiltins()
            .AddNetBuiltins()
            .AddGraphQLBuiltins()
            .AddJsonSchemaBuiltins()
            .Build();
        return Capabilities.CreateSupported(registry.Names);
    }

    private static async Task HandleAsync(
        HttpContext context,
        LspSessionLimiter limiter,
        IWorkspaceLoader loader,
        LanguageServerOptions options,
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
            await RunSessionAsync(socket, loader, options, loggerFactory.CreateLogger(typeof(LspBridge)), context.RequestAborted);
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
        var session = LanguageServerSession.Start(
            new WebSocketMessageHandler(socket, LanguageServerSession.CreateMessageFormatter()), loader, options);
        try
        {
            await session.Completion.WaitAsync(aborted);
        }
        catch (OperationCanceledException) when (aborted.IsCancellationRequested)
        {
            // The client went away without a close handshake; there is nobody left to tell.
        }
        catch (Exception ex)
        {
            // A transport or protocol failure ends this session only (architecture.md 1.1.1, session fault).
            fault = ex;
            logger.LogWarning(ex, "LSP session faulted; closing its WebSocket with 1011.");
        }
        finally
        {
            await session.DisposeAsync();
        }

        await CloseAsync(socket, fault);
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
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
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
