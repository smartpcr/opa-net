// -----------------------------------------------------------------------
// <copyright file="Program.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer;

using System.Reflection;
using OpaNet.Rego.Designer.Eval;
using OpaNet.Rego.Designer.Lsp;

/// <summary>
/// The designer host (architecture.md 2.8): a local single-user tool bound to <c>127.0.0.1</c> with no authentication
/// (D11), accepting only loopback <c>Host</c> headers and same-origin mutations (<see cref="LocalRequestGuard"/>). Serves the <c>/lsp</c> WebSocket bridge, <c>/api/v1/eval</c>, the <c>/api/v1/workspaces</c> endpoints,
/// <c>/healthz</c> and the static designer bundle from <c>wwwroot</c>. Exports OpenTelemetry traces and metrics when
/// configured (<see cref="HostTelemetry"/>) and honours the <c>Designer</c> kill switches (<see cref="DesignerOptions"/>).
/// Partial and public so <c>WebApplicationFactory&lt;Program&gt;</c> can host it in tests.
/// </summary>
public partial class Program
{
    /// <summary>The address the host listens on when neither <c>urls</c> nor Kestrel endpoints are configured (D11).</summary>
    public const string DefaultUrls = "http://127.0.0.1:5000";

    /// <summary>The OPA release whose capabilities the engine targets, as reported by <c>/healthz</c>.</summary>
    public const string OpaCapabilitiesVersion = "1.23.0";

    private static string HostVersion { get; } =
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(Program).Assembly.GetName().Version?.ToString()
        ?? "0.0.0";

    /// <summary>Runs the host.</summary>
    /// <param name="args">Command-line arguments (for example <c>--urls</c>).</param>
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        BindLoopbackByDefault(builder);
        LocalRequestGuard.RestrictHostsToLoopbackByDefault(builder);
        HostTelemetry.Configure(builder);
        builder.Services.AddLspBridge();
        builder.Services.AddWorkspaceStore();
        builder.Services.AddEvalApi();

        var app = builder.Build();
        app.UseSameOriginForMutations();
        app.UseWebSockets();
        app.UseDefaultFiles();
        app.UseStaticFiles();

        app.MapGet("/healthz", () => Results.Ok(new HealthResponse("ok", HostVersion, OpaCapabilitiesVersion)));
        app.MapLsp();
        app.MapWorkspaceApi();
        app.MapEvalApi();

        // Client-side routes of the single-page designer (for example /workspaces/{id}) load index.html.
        app.MapFallbackToFile("index.html");
        app.Run();
    }

    /// <summary>Binds loopback unless the operator configured <c>urls</c> or Kestrel endpoints explicitly (D11, C-60).</summary>
    /// <param name="builder">The builder.</param>
    internal static void BindLoopbackByDefault(WebApplicationBuilder builder)
    {
        var urls = builder.Configuration[WebHostDefaults.ServerUrlsKey];
        var endpoints = builder.Configuration.GetSection("Kestrel:Endpoints").GetChildren().Any();
        if (string.IsNullOrWhiteSpace(urls) && !endpoints)
        {
            builder.WebHost.UseUrls(DefaultUrls);
        }
    }

    /// <summary>The <c>/healthz</c> body (architecture.md 4.5).</summary>
    /// <param name="Status">Always <c>ok</c> while the host serves requests.</param>
    /// <param name="Version">The host build version.</param>
    /// <param name="OpaCapabilities">The OPA capabilities release the engine targets.</param>
    internal sealed record HealthResponse(string Status, string Version, string OpaCapabilities);
}
