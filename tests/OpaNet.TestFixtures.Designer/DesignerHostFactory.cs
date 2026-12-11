// -----------------------------------------------------------------------
// <copyright file="DesignerHostFactory.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures.Designer;

using System.Net.WebSockets;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpaNet.Rego.Designer;

/// <summary>
/// The real designer host pipeline on <see cref="TestServer"/>: in-memory transport, no socket (architecture.md 9,
/// <c>service:designer-host</c>). <c>/lsp</c> is reached through <see cref="TestServer.CreateWebSocketClient"/>.
/// </summary>
public sealed class DesignerHostFactory : WebApplicationFactory<Program>
{
    private readonly string? webRootPath;
    private readonly Action<IServiceCollection>? configureTestServices;
    private readonly IReadOnlyDictionary<string, string?>? settings;

    /// <summary>Initializes a new instance of the <see cref="DesignerHostFactory"/> class.</summary>
    /// <param name="webRootPath">The static-file root, or <see langword="null"/> for the project's <c>wwwroot</c>.</param>
    /// <param name="configureTestServices">Test-only service overrides, applied after the host's own registrations.</param>
    /// <param name="settings">In-memory configuration overrides, for example <c>Workspace:Root</c>.</param>
    public DesignerHostFactory(
        string? webRootPath = null,
        Action<IServiceCollection>? configureTestServices = null,
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        this.webRootPath = webRootPath;
        this.configureTestServices = configureTestServices;
        this.settings = settings;
    }

    /// <summary>Opens a WebSocket to <c>/lsp</c>; the upgrade is refused with an exception when the host returns non-101.</summary>
    /// <param name="cancellationToken">Cancels the upgrade.</param>
    /// <returns>The connected client socket.</returns>
    public Task<WebSocket> ConnectLspAsync(CancellationToken cancellationToken = default) =>
        this.Server.CreateWebSocketClient().ConnectAsync(new UriBuilder(this.Server.BaseAddress) { Scheme = "ws", Path = "lsp" }.Uri, cancellationToken);

    /// <inheritdoc/>
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        if (this.webRootPath is not null)
        {
            builder.UseWebRoot(this.webRootPath);

            // In Development the host also overlays the project's wwwroot through the static web assets manifest; once
            // the designer bundle is built there, it would shadow the test's own root. Point the manifest elsewhere.
            builder.UseSetting(WebHostDefaults.StaticWebAssetsKey, Path.Combine(this.webRootPath, "no.staticwebassets.runtime.json"));
        }

        if (this.settings is not null)
        {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(this.settings));
        }

        if (this.configureTestServices is not null)
        {
            builder.ConfigureTestServices(this.configureTestServices);
        }
    }
}
