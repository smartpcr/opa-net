// -----------------------------------------------------------------------
// <copyright file="LocalRequestGuard.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer;

/// <summary>
/// Keeps the unauthenticated designer host (D11) reachable only by pages it served itself. Binding to loopback alone
/// does not stop a hostile web page: through DNS rebinding its own host name resolves to <c>127.0.0.1</c>, and a
/// browser opens a cross-site WebSocket without any same-origin check. Two checks close that:
/// <list type="bullet">
/// <item><c>AllowedHosts</c> defaults to <see cref="LoopbackHosts"/>, so the built-in host filtering answers
/// <c>400</c> to any other <c>Host</c> header. An operator who binds another address sets <c>AllowedHosts</c>
/// explicitly.</item>
/// <item>A state-changing <c>/api/v1</c> request (any method but <c>GET</c>, <c>HEAD</c> and <c>OPTIONS</c>) and the
/// <c>/lsp</c> upgrade are refused with <c>403 opanet_foreign_origin</c> when they carry an <c>Origin</c> that is not
/// the host's own. Non-browser clients send no <c>Origin</c> and are unaffected.</item>
/// </list>
/// </summary>
internal static class LocalRequestGuard
{
    /// <summary>The <c>AllowedHosts</c> value used when the operator configured none.</summary>
    public const string LoopbackHosts = "localhost;127.0.0.1;[::1]";

    /// <summary>The catalog code of a request refused for its <c>Origin</c>.</summary>
    public const string ForeignOriginCode = "opanet_foreign_origin";

    private const string AllowedHostsKey = "AllowedHosts";

    /// <summary>Restricts accepted <c>Host</c> headers to loopback names unless <c>AllowedHosts</c> is configured.</summary>
    /// <param name="builder">The builder.</param>
    public static void RestrictHostsToLoopbackByDefault(WebApplicationBuilder builder)
    {
        if (string.IsNullOrWhiteSpace(builder.Configuration[AllowedHostsKey]))
        {
            builder.Configuration[AllowedHostsKey] = LoopbackHosts;
        }
    }

    /// <summary>Adds the same-origin check for state-changing <c>/api/v1</c> requests and <c>/lsp</c>.</summary>
    /// <param name="app">The application.</param>
    /// <returns>The <paramref name="app"/>, for chaining.</returns>
    public static IApplicationBuilder UseSameOriginForMutations(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var request = context.Request;
            if (RequiresSameOrigin(request) && !IsSameOrigin(request))
            {
                await ApiResults.Error(
                    StatusCodes.Status403Forbidden,
                    ForeignOriginCode,
                    $"Requests from origin '{request.Headers.Origin}' are not accepted; use the designer served by this host.")
                    .ExecuteAsync(context);
                return;
            }

            await next(context);
        });

    private static bool RequiresSameOrigin(HttpRequest request)
    {
        if (request.Path.StartsWithSegments("/lsp", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return request.Path.StartsWithSegments("/api/v1", StringComparison.OrdinalIgnoreCase)
            && !HttpMethods.IsGet(request.Method)
            && !HttpMethods.IsHead(request.Method)
            && !HttpMethods.IsOptions(request.Method);
    }

    private static bool IsSameOrigin(HttpRequest request)
    {
        var origins = request.Headers.Origin;
        if (origins.Count == 0)
        {
            return true;
        }

        // "null" (opaque origins such as sandboxed frames or file://) and malformed values fail to parse.
        if (origins.Count != 1 || !Uri.TryCreate(origins[0], UriKind.Absolute, out var origin) || !request.Host.HasValue)
        {
            return false;
        }

        var requestPort = request.Host.Port ?? (request.IsHttps ? 443 : 80);
        return string.Equals(origin.Scheme, request.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(origin.Host, request.Host.Host, StringComparison.OrdinalIgnoreCase)
            && origin.Port == requestPort;
    }
}
