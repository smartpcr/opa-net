// -----------------------------------------------------------------------
// <copyright file="LoopbackHttpFixture.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures;

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

/// <summary>How a <see cref="StubResponse"/> misbehaves.</summary>
public enum StubFault
{
    /// <summary>The response is sent as scripted.</summary>
    None,

    /// <summary>The connection is reset (linger 0, then aborted) before any response byte.</summary>
    Reset,

    /// <summary>No response is ever sent; the request waits until the client gives up or the fixture stops.</summary>
    Timeout,

    /// <summary>
    /// The headers announce the full body (at least one byte, so an empty body is still cut short), half of it is sent,
    /// then the connection is aborted.
    /// </summary>
    Truncated,
}

/// <summary>One scripted response of a <see cref="StubRoute"/>.</summary>
/// <param name="Status">The status code.</param>
/// <param name="Headers">The response headers (<c>Content-Type</c> included), or <see langword="null"/>.</param>
/// <param name="Body">The body bytes, or <see langword="null"/> for none.</param>
/// <param name="Delay">How long to wait, on the fixture's <see cref="TimeProvider"/>, before answering.</param>
/// <param name="Fault">How the response misbehaves.</param>
public sealed record StubResponse(
    int Status = 200,
    IReadOnlyDictionary<string, string>? Headers = null,
    byte[]? Body = null,
    TimeSpan Delay = default,
    StubFault Fault = StubFault.None);

/// <summary>A route of a <see cref="LoopbackHttpFixture"/>: its responses are served in order, and the last one repeats.</summary>
/// <param name="Method">The HTTP method (case-insensitive), or <see langword="null"/> for any.</param>
/// <param name="Path">The exact path; when it contains <c>?</c>, the exact path and query.</param>
/// <param name="Responses">The responses; at least one.</param>
public sealed record StubRoute(string? Method, string Path, IReadOnlyList<StubResponse> Responses);

/// <summary>A request a <see cref="LoopbackHttpFixture"/> received, journaled in arrival order (when its headers arrive).</summary>
/// <param name="Method">The method.</param>
/// <param name="Path">The path.</param>
/// <param name="Query">The query string with its leading <c>?</c>, or empty.</param>
/// <param name="Url">The URL as the client addressed it (from the <c>Host</c> header).</param>
/// <param name="Headers">The request headers, multiple values joined with <c>", "</c>.</param>
/// <param name="Matched">Whether a route answered it (an unmatched request gets 404).</param>
public sealed record RecordedRequest(
    string Method,
    string Path,
    string Query,
    string Url,
    IReadOnlyDictionary<string, string> Headers,
    bool Matched)
{
    private byte[] body = [];

    /// <summary>Gets the request body; empty until the whole body has arrived, which is before the response starts.</summary>
    public byte[] Body
    {
        get => Volatile.Read(ref this.body);
        internal set => Volatile.Write(ref this.body, value);
    }

    /// <summary>Gets a value indicating whether the client gave up (or the fixture stopped) before the response completed.</summary>
    public bool Cancelled { get; internal set; }
}

/// <summary>Options of <see cref="LoopbackHttpFixture.StartAsync"/>.</summary>
public sealed class LoopbackHttpOptions
{
    /// <summary>Gets the initial routes.</summary>
    public IReadOnlyList<StubRoute> Routes { get; init; } = [];

    /// <summary>Gets the clock response delays wait on; a <c>FakeTimeProvider</c> in tests, never a real wait.</summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>Gets the server certificate (with its private key) for HTTPS, or <see langword="null"/> for plain HTTP.</summary>
    public X509Certificate2? Certificate { get; init; }
}

/// <summary>
/// An in-process Kestrel server bound to <c>127.0.0.1:0</c> (architecture 2.x, S5): the OS assigns the port, which is
/// read back into <see cref="BaseAddress"/>. It answers scripted <see cref="StubRoute"/>s, journals every request, waits
/// on the given <see cref="TimeProvider"/> for delays, injects faults, and optionally serves HTTPS with a generated
/// certificate. This is the only test source allowed to bind a socket (hygiene rule <c>socket-bind</c>).
/// </summary>
public sealed class LoopbackHttpFixture : IAsyncDisposable
{
    private readonly object gate = new();
    private readonly List<RecordedRequest> requests = [];
    private readonly List<HttpMessageHandler> handlers = [];
    private readonly CancellationTokenSource stopping = new();
    private readonly TimeProvider time;
    private readonly X509Certificate2? certificate;
    private IHost? host;
    private IReadOnlyList<StubRoute> routes;
    private Dictionary<StubRoute, int> served = new(ReferenceEqualityComparer.Instance);
    private int active;
    private int disposed;

    private LoopbackHttpFixture(LoopbackHttpOptions options)
    {
        this.time = options.TimeProvider;
        this.certificate = options.Certificate;
        this.routes = Validate(options.Routes);
    }

    /// <summary>Gets the base address, <c>http(s)://127.0.0.1:&lt;port&gt;/</c>.</summary>
    public Uri BaseAddress { get; private set; } = null!;

    /// <summary>Gets the OS-assigned port.</summary>
    public int Port => this.BaseAddress.Port;

    /// <summary>Gets the requests received so far, in arrival order.</summary>
    public IReadOnlyList<RecordedRequest> Requests
    {
        get
        {
            lock (this.gate)
            {
                return [.. this.requests];
            }
        }
    }

    /// <summary>Gets the number of requests whose handling has not finished.</summary>
    public int ActiveRequests => Volatile.Read(ref this.active);

    /// <summary>Starts a fixture on <c>127.0.0.1:0</c>.</summary>
    /// <param name="options">The routes, clock and optional certificate.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The started fixture.</returns>
    public static async Task<LoopbackHttpFixture> StartAsync(LoopbackHttpOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var fixture = new LoopbackHttpFixture(options);
        var host = new HostBuilder()
            .ConfigureWebHost(
                web => web
                    .UseKestrel(kestrel =>
                    {
                        kestrel.AddServerHeader = false;
                        kestrel.Listen(IPAddress.Loopback, 0, listen =>
                        {
                            if (fixture.certificate is { } certificate)
                            {
                                listen.UseHttps(certificate);
                            }
                        });
                    })
                    .Configure(app => app.Run(fixture.HandleAsync)),
                web => web.SuppressEnvironmentConfiguration = true)
            .ConfigureServices(services => services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(5)))
            .Build();
        fixture.host = host;
        try
        {
            await host.StartAsync(cancellationToken).ConfigureAwait(false);
            var address = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            fixture.BaseAddress = new Uri(new Uri(address), "/");
            return fixture;
        }
        catch
        {
            await fixture.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Creates a self-signed ECDSA certificate for <c>127.0.0.1</c> (subject alternative name IP 127.0.0.1, server
    /// authentication), valid 2000-01-01 to 2999-12-31 so no real clock is read, usable by Kestrel on every OS.
    /// </summary>
    /// <returns>The certificate with its private key.</returns>
    public static X509Certificate2 CreateCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], critical: false));
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, critical: true));
        using var created = request.CreateSelfSigned(
            new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2999, 12, 31, 0, 0, 0, TimeSpan.Zero));
        return Usable(created);
    }

    /// <summary>Loads a PEM certificate and key into a certificate Kestrel can serve on every OS.</summary>
    /// <param name="certPath">The PEM certificate file.</param>
    /// <param name="keyPath">The PEM private key file.</param>
    /// <returns>The certificate with its private key.</returns>
    public static X509Certificate2 LoadCertificate(string certPath, string keyPath)
    {
        using var loaded = X509Certificate2.CreateFromPemFile(certPath, keyPath);
        return Usable(loaded);
    }

    /// <summary>Replaces the routes; each route's response sequence starts over.</summary>
    /// <param name="replacement">The new routes.</param>
    public void ReplaceRoutes(IReadOnlyList<StubRoute> replacement)
    {
        var validated = Validate(replacement);
        lock (this.gate)
        {
            this.routes = validated;
            this.served = new(ReferenceEqualityComparer.Instance);
        }
    }

    /// <summary>
    /// Creates a handler that sends every request to this fixture whatever its URL (scheme, host and port are rewritten,
    /// path and query kept, <c>Host</c> set to the original authority), so a product under test can use any URL. Over
    /// HTTPS it trusts exactly this fixture's certificate. The fixture disposes it.
    /// </summary>
    /// <returns>The handler.</returns>
    public HttpMessageHandler CreateClientHandler()
    {
        var inner = new SocketsHttpHandler { UseProxy = false, UseCookies = false, AllowAutoRedirect = false };
        if (this.certificate is { } pinned)
        {
            var raw = pinned.RawData;
            inner.SslOptions.RemoteCertificateValidationCallback = (_, presented, _, _) =>
                presented is not null && presented.GetRawCertData().AsSpan().SequenceEqual(raw);
        }

        var handler = new RedirectingHandler(this.BaseAddress, inner);
        lock (this.gate)
        {
            this.handlers.Add(handler);
        }

        return handler;
    }

    /// <summary>Cancels requests still waiting, stops the server (releasing the port) and disposes the created handlers.</summary>
    /// <returns>A task that completes when the port is released.</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this.disposed, 1) != 0)
        {
            return;
        }

        await this.stopping.CancelAsync().ConfigureAwait(false);
        if (this.host is { } started)
        {
            try
            {
                await started.StopAsync(CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                started.Dispose();
            }
        }

        lock (this.gate)
        {
            this.handlers.ForEach(h => h.Dispose());
            this.handlers.Clear();
        }

        this.stopping.Dispose();
    }

    private static X509Certificate2 Usable(X509Certificate2 certificate) =>
        // SChannel cannot serve an ephemeral key, so the certificate round-trips through PKCS#12.
        X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.Exportable);

    private static IReadOnlyList<StubRoute> Validate(IReadOnlyList<StubRoute> routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        foreach (var route in routes)
        {
            if (!route.Path.StartsWith('/') || route.Responses.Count == 0)
            {
                throw new ArgumentException($"route '{route.Path}' needs a path starting with '/' and at least one response", nameof(routes));
            }
        }

        return [.. routes];
    }

    private static Dictionary<string, string> HeadersOf(IHeaderDictionary headers)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in headers)
        {
            map[name] = string.Join(", ", (IEnumerable<string?>)values);
        }

        return map;
    }

    private async Task HandleAsync(HttpContext context)
    {
        Interlocked.Increment(ref this.active);
        try
        {
            // Kestrel runs this as soon as the headers arrive: the response is chosen and the request journaled in one
            // step, before the (possibly slow) body is read, so journal order and response-sequence order are both
            // arrival order.
            var (scripted, recorded) = this.Arrive(context.Request);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, this.stopping.Token);
            try
            {
                using var body = new MemoryStream();
                await context.Request.Body.CopyToAsync(body, linked.Token).ConfigureAwait(false);
                recorded.Body = body.ToArray();
                await this.RespondAsync(context, scripted ?? new StubResponse(StatusCodes.Status404NotFound), linked.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (linked.IsCancellationRequested && e is OperationCanceledException or IOException or BadHttpRequestException)
            {
                recorded.Cancelled = true;
                context.Abort();
            }
        }
        finally
        {
            Interlocked.Decrement(ref this.active);
        }
    }

    private (StubResponse? Scripted, RecordedRequest Recorded) Arrive(HttpRequest request)
    {
        var path = request.Path.Value ?? "/";
        var withQuery = path + request.QueryString.Value;
        var headers = HeadersOf(request.Headers);
        var url = request.GetDisplayUrl();
        lock (this.gate)
        {
            var route = this.routes.FirstOrDefault(r =>
                (r.Method is null || string.Equals(r.Method, request.Method, StringComparison.OrdinalIgnoreCase))
                && string.Equals(r.Path, r.Path.Contains('?', StringComparison.Ordinal) ? withQuery : path, StringComparison.Ordinal));
            StubResponse? scripted = null;
            if (route is not null)
            {
                this.served.TryGetValue(route, out var count);
                this.served[route] = count + 1;
                scripted = route.Responses[Math.Min(count, route.Responses.Count - 1)];
            }

            var recorded = new RecordedRequest(request.Method, path, request.QueryString.Value ?? string.Empty, url, headers, route is not null);
            this.requests.Add(recorded);
            return (scripted, recorded);
        }
    }

    private async Task RespondAsync(HttpContext context, StubResponse scripted, CancellationToken cancellationToken)
    {
        if (scripted.Delay > TimeSpan.Zero)
        {
            await Task.Delay(scripted.Delay, this.time, cancellationToken).ConfigureAwait(false);
        }

        switch (scripted.Fault)
        {
            case StubFault.Reset:
                if (context.Features.Get<IConnectionSocketFeature>()?.Socket is { } socket)
                {
                    socket.LingerState = new LingerOption(true, 0);
                }

                context.Abort();
                return;
            case StubFault.Timeout:
                await Task.Delay(Timeout.InfiniteTimeSpan, this.time, cancellationToken).ConfigureAwait(false);
                return;
        }

        var response = context.Response;
        response.StatusCode = scripted.Status;
        foreach (var (name, value) in scripted.Headers ?? new Dictionary<string, string>())
        {
            response.Headers[name] = value;
        }

        var body = scripted.Body ?? [];
        if (scripted.Fault == StubFault.Truncated)
        {
            // Announce at least one byte so an empty body still leaves the client short of what it was promised.
            response.ContentLength = Math.Max(body.Length, 1);
            await response.Body.WriteAsync(body.AsMemory(0, body.Length / 2), cancellationToken).ConfigureAwait(false);
            await response.Body.FlushAsync(cancellationToken).ConfigureAwait(false);
            context.Abort();
            return;
        }

        response.ContentLength = body.Length;
        await response.Body.WriteAsync(body, cancellationToken).ConfigureAwait(false);
    }

    // Sends every request to the fixture, keeping path, query and (in the Host header) the authority the caller used.
    private sealed class RedirectingHandler(Uri target, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri is { IsAbsoluteUri: true } original)
            {
                request.Headers.Host ??= original.Authority;
                request.RequestUri = new UriBuilder(original) { Scheme = target.Scheme, Host = target.Host, Port = target.Port }.Uri;
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}