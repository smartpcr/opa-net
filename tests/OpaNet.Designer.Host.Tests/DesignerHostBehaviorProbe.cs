// -----------------------------------------------------------------------
// <copyright file="DesignerHostBehaviorProbe.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Designer.Host.Tests;

using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpaNet.TestFixtures.Designer;

/// <summary>
/// The behaviour probe of the <c>DesignerHostFactory</c> move (architecture 9.5, move <c>H4-designer-host-factory</c>):
/// it exercises every branch of <see cref="DesignerHostFactory"/>'s <c>ConfigureWebHost</c> and
/// <see cref="DesignerHostFactory.ConnectLspAsync"/> on <c>TestServer</c> (in memory, no socket) and describes the result
/// as ordinal-sorted <c>key\tvalue</c> lines. Paths are written relative to the probe root as <c>&lt;root&gt;/...</c>, so
/// two runs under different roots produce the same bytes. Called by <c>HarnessBaselineCapture</c> before the move and
/// by <c>HarnessBaselineTests</c> after it. It avoids LSP payloads and product configuration defaults, so a designer
/// product change does not change its text.
/// </summary>
public static class DesignerHostBehaviorProbe
{
    /// <summary>The placeholder that replaces the probe root in every reported path.</summary>
    public const string RootToken = "<root>";

    /// <summary>The value reported for an absent setting, service or path.</summary>
    public const string NullValue = "<null>";

    /// <summary>The in-memory setting key passed through the factory's <c>settings</c> parameter.</summary>
    public const string SentinelSettingKey = "Harness:Sentinel";

    /// <summary>The value of <see cref="SentinelSettingKey"/>.</summary>
    public const string SentinelSettingValue = "s-1";

    /// <summary>The workspace-root setting key passed through the factory's <c>settings</c> parameter.</summary>
    public const string WorkspaceRootKey = "Workspace:Root";

    /// <summary>The static file the probe writes into <c>&lt;root&gt;/web</c> and fetches.</summary>
    public const string ProbeFileName = "probe.txt";

    /// <summary>The content of <see cref="ProbeFileName"/>, written as UTF-8 without a BOM.</summary>
    public const string ProbeFileContent = "opanet designer host behaviour probe\n";

    /// <summary>The keys the probe emits, ordinal-sorted (architecture 9.5).</summary>
    public static IReadOnlyList<string> Keys { get; } = new[]
    {
        "webRoot",
        "staticWebAssets",
        "settings." + SentinelSettingKey,
        "settings." + WorkspaceRootKey,
        "services.sentinel",
        "static.probe",
        "lsp.connect",
        "default.webRootIsProjectWwwroot",
        "default.settings." + SentinelSettingKey,
    }.Order(StringComparer.Ordinal).ToArray();

    /// <summary>The longest the probe waits for one request, upgrade or close handshake.</summary>
    public static TimeSpan Timeout { get; } = TimeSpan.FromSeconds(30);

    /// <summary>Runs the probe under <paramref name="root"/> and returns its text (UTF-8, <c>\n</c> line ends).</summary>
    /// <param name="root">An existing directory owned by the caller, typically a <c>TempDirFixture</c>; the probe writes <c>web</c> and <c>ws</c> under it.</param>
    /// <returns>One <c>key\tvalue</c> line per entry of <see cref="Keys"/>, ordinal-sorted.</returns>
    public static async Task<string> DescribeAsync(string root) => Format(await ProbeAsync(root));

    /// <summary>Runs the probe under <paramref name="root"/> and returns the value of every key.</summary>
    /// <param name="root">An existing directory owned by the caller.</param>
    /// <returns>The value of each entry of <see cref="Keys"/>.</returns>
    public static async Task<IReadOnlyDictionary<string, string>> ProbeAsync(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        root = Path.GetFullPath(root);
        var webRoot = Path.Combine(root, "web");
        var workspaceRoot = Path.Combine(root, "ws");
        Directory.CreateDirectory(webRoot);
        Directory.CreateDirectory(workspaceRoot);
        await File.WriteAllTextAsync(Path.Combine(webRoot, ProbeFileName), ProbeFileContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var sentinel = new BaselineSentinel();
        var recorder = new UpgradePathRecorder();
        var settings = new Dictionary<string, string?>
        {
            [SentinelSettingKey] = SentinelSettingValue,
            [WorkspaceRootKey] = workspaceRoot,
        };

        await using (var factory = new DesignerHostFactory(
            webRootPath: webRoot,
            configureTestServices: services =>
            {
                services.AddSingleton(sentinel);
                services.AddSingleton<IStartupFilter>(recorder);
            },
            settings: settings))
        {
            var environment = factory.Services.GetRequiredService<IWebHostEnvironment>();
            var configuration = factory.Services.GetRequiredService<IConfiguration>();
            values["webRoot"] = Relativize(environment.WebRootPath, root);
            values["staticWebAssets"] = Relativize(configuration[WebHostDefaults.StaticWebAssetsKey], root);
            values["settings." + SentinelSettingKey] = configuration[SentinelSettingKey] ?? NullValue;
            values["settings." + WorkspaceRootKey] = Relativize(configuration[WorkspaceRootKey], root);
            values["services.sentinel"] = factory.Services.GetService<BaselineSentinel>() switch
            {
                null => NullValue,
                var resolved when ReferenceEquals(resolved, sentinel) => "same-instance",
                _ => "other-instance",
            };
            values["static.probe"] = await FetchProbeFileAsync(factory);
            values["lsp.connect"] = await ConnectAndCloseLspAsync(factory, recorder);
        }

        await using (var factory = new DesignerHostFactory())
        {
            var environment = factory.Services.GetRequiredService<IWebHostEnvironment>();
            var configuration = factory.Services.GetRequiredService<IConfiguration>();
            var isWwwroot = IsProjectWwwroot(configuration[WebHostDefaults.WebRootKey], environment.WebRootPath, environment.ContentRootPath);
            values["default.webRootIsProjectWwwroot"] = isWwwroot ? "true" : "false";
            values["default.settings." + SentinelSettingKey] = configuration[SentinelSettingKey] ?? NullValue;
        }

        return values;
    }

    /// <summary>
    /// Whether a factory left the web root to the host default, the project's <c>wwwroot</c>: no web root was configured,
    /// and the resolved <see cref="IWebHostEnvironment.WebRootPath"/> is <c>&lt;content root&gt;/wwwroot</c>, or
    /// <see langword="null"/> because ASP.NET Core resolves the default only when that directory exists. The answer
    /// is therefore the same whether or not the designer bundle was built into <c>wwwroot</c> on the capturing machine.
    /// </summary>
    /// <param name="configuredWebRoot">The host configuration value of <see cref="WebHostDefaults.WebRootKey"/>.</param>
    /// <param name="webRootPath">The resolved web root.</param>
    /// <param name="contentRootPath">The resolved content root.</param>
    /// <returns><see langword="true"/> when the web root is the project default.</returns>
    public static bool IsProjectWwwroot(string? configuredWebRoot, string? webRootPath, string contentRootPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentRootPath);
        if (!string.IsNullOrEmpty(configuredWebRoot))
        {
            return false;
        }

        return webRootPath is null
            || string.Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(webRootPath)),
                Path.GetFullPath(Path.Combine(contentRootPath, "wwwroot")),
                StringComparison.Ordinal);
    }

    /// <summary>Formats probe values as ordinal-sorted <c>key\tvalue</c> lines, each ending with <c>\n</c>.</summary>
    /// <param name="values">The values to format.</param>
    /// <returns>The probe text.</returns>
    public static string Format(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var builder = new StringBuilder();
        foreach (var key in values.Keys.Order(StringComparer.Ordinal))
        {
            builder.Append(key).Append('\t').Append(values[key]).Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>
    /// Writes <paramref name="path"/> relative to <paramref name="root"/> as <c>&lt;root&gt;/a/b</c> with <c>/</c>
    /// separators; a path outside the root is written in full (with <c>/</c> separators) so the difference shows.
    /// </summary>
    /// <param name="path">The path to describe, or <see langword="null"/>.</param>
    /// <param name="root">The probe root.</param>
    /// <returns>The description; <see cref="NullValue"/> for a <see langword="null"/> or empty path.</returns>
    public static string Relativize(string? path, string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        if (string.IsNullOrEmpty(path))
        {
            return NullValue;
        }

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (string.Equals(full, rootFull, StringComparison.Ordinal))
        {
            return RootToken;
        }

        return full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? RootToken + "/" + full[(rootFull.Length + 1)..].Replace('\\', '/')
            : full.Replace('\\', '/');
    }

    private static async Task<string> FetchProbeFileAsync(DesignerHostFactory factory)
    {
        using var client = factory.CreateClient();
        using var cts = new CancellationTokenSource(Timeout);
        using var response = await client.GetAsync("/" + ProbeFileName, cts.Token);
        var body = await response.Content.ReadAsByteArrayAsync(cts.Token);
        return $"{(int)response.StatusCode} {Convert.ToHexStringLower(SHA256.HashData(body))}";
    }

    private static async Task<string> ConnectAndCloseLspAsync(DesignerHostFactory factory, UpgradePathRecorder recorder)
    {
        using var cts = new CancellationTokenSource(Timeout);
        using var socket = await factory.ConnectLspAsync(cts.Token);
        var afterConnect = socket.State;
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "probe", cts.Token);
        var afterClose = socket.State;
        var paths = recorder.Paths;
        var path = paths.Count == 0 ? NullValue : string.Join(",", paths);
        return $"{afterConnect} {afterClose} {path}";
    }

    /// <summary>Records the request path of every WebSocket upgrade, ahead of the host's own middleware.</summary>
    private sealed class UpgradePathRecorder : IStartupFilter
    {
        private readonly ConcurrentQueue<string> paths = new();

        public IReadOnlyList<string> Paths => this.paths.ToArray();

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                if (context.WebSockets.IsWebSocketRequest
                    || string.Equals(context.Request.Headers.Upgrade, "websocket", StringComparison.OrdinalIgnoreCase))
                {
                    this.paths.Enqueue(context.Request.Path.Value ?? string.Empty);
                }

                await nextMiddleware(context);
            });
            next(app);
        };
    }
}
