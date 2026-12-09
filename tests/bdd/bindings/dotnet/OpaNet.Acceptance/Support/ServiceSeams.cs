// -----------------------------------------------------------------------
// <copyright file="ServiceSeams.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Support;

using System.Net;
using System.Net.Sockets;
using System.Text;
using Bdd.Suite.Actions;
using Microsoft.Extensions.Time.Testing;
using NodaTime;

/// <summary>
/// The deterministic seams a case's engine or CLI runs against (ID-6, HC-8), built from a <see cref="ServicesSpec"/>.
/// Without <c>services</c> every seam has a fixed default: the clock is <see cref="DefaultInstant"/>, the random source
/// is seeded with <see cref="DefaultSeed"/>, and there is no DNS, HTTP or print sink, so a builtin that needs one fails
/// as the product does when the service is absent. The real clock, DNS and random source are never used.
/// </summary>
/// <remarks>
/// Every seam is a harness-owned type with the member shape of the product seam it stands for (<c>IClock</c> is
/// NodaTime's, shared with the product; <see cref="SeededRandomSource"/>, <see cref="MapDnsResolver"/> and
/// <see cref="CapturingPrintSink"/> mirror <c>IRandom</c>, <c>IDnsResolver</c> and <c>IPrintSink</c>), because this
/// assembly cannot reference <c>OpaNet.Runtime</c>: BddSuite pins JsonSchema.Net 7 and the product's closure needs
/// JsonSchema.Net 9 (OpaNet.Acceptance.csproj). The product load context of Stage 2.3 adapts these seams one to one to
/// <c>BuiltinServices</c>.
/// </remarks>
public sealed class ServiceSeams
{
    /// <summary>The instant the default clock returns.</summary>
    public static readonly DateTimeOffset DefaultInstant = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The default random seed.</summary>
    public const int DefaultSeed = 42;

    private ServiceSeams(ServicesSpec spec, IClock clock, SeededRandomSource random, MapDnsResolver? dns, HttpMessageHandler? http, CapturingPrintSink? printSink)
    {
        this.Spec = spec;
        this.Clock = clock;
        this.Random = random;
        this.DnsResolver = dns;
        this.Http = http;
        this.PrintSink = printSink;
        this.TimeProvider = new FakeTimeProvider(spec.Clock?[0] ?? DefaultInstant);
        if (spec.AdvanceTimeMs is { } ms)
        {
            this.TimeProvider.Advance(TimeSpan.FromMilliseconds(ms));
        }
    }

    /// <summary>Gets the spec the seams were built from.</summary>
    public ServicesSpec Spec { get; }

    /// <summary>Gets the clock (<c>time.now_ns</c>).</summary>
    public IClock Clock { get; }

    /// <summary>Gets the random source (<c>rand.intn</c>, <c>uuid.rfc4122</c>).</summary>
    public SeededRandomSource Random { get; }

    /// <summary>Gets the DNS resolver (<c>net.lookup_ip_addr</c>), or <see langword="null"/>.</summary>
    public MapDnsResolver? DnsResolver { get; }

    /// <summary>Gets the outbound HTTP handler (<c>http.send</c>), or <see langword="null"/>.</summary>
    public HttpMessageHandler? Http { get; }

    /// <summary>Gets the sink capturing <c>print</c> output, or <see langword="null"/>.</summary>
    public CapturingPrintSink? PrintSink { get; }

    /// <summary>Gets the fake time provider (timeouts, cache expiry), started at the first clock instant.</summary>
    public FakeTimeProvider TimeProvider { get; }

    /// <summary>Returns the default seams.</summary>
    public static ServiceSeams Default() => From(ServicesSpec.None);

    /// <summary>Builds the seams for <paramref name="spec"/>.</summary>
    /// <param name="spec">The parsed <c>services</c>.</param>
    /// <param name="stubs">Resolves an <c>http</c> stub name to its handler; <see langword="null"/> when the case has none.</param>
    /// <exception cref="ActionException">The spec names an HTTP stub that cannot be resolved.</exception>
    public static ServiceSeams From(ServicesSpec spec, Func<string, HttpMessageHandler?>? stubs = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var clock = new ScriptedClock(spec.Clock ?? [DefaultInstant]);
        var random = new SeededRandomSource(spec.Seed ?? DefaultSeed);
        var dns = spec.Dns is null ? null : new MapDnsResolver(spec.Dns);
        HttpMessageHandler? http = null;
        if (spec.HttpStub is { } stub)
        {
            http = stubs?.Invoke(stub) ?? throw ActionException.Failed($"services.http: no httpstub named '{stub}' is running in this case");
        }
        else if (spec.HttpRoutes is { } routes)
        {
            http = new ScriptedHttpHandler(routes);
        }

        return new ServiceSeams(spec, clock, random, dns, http, spec.PrintSink ? new CapturingPrintSink() : null);
    }
}

/// <summary>A clock returning scripted instants: each read takes the next one, and the last one repeats.</summary>
public sealed class ScriptedClock : IClock
{
    private readonly Instant[] instants;
    private int next;

    /// <summary>Initializes a new instance of the <see cref="ScriptedClock"/> class.</summary>
    public ScriptedClock(IEnumerable<DateTimeOffset> instants)
    {
        ArgumentNullException.ThrowIfNull(instants);
        this.instants = instants.Select(Instant.FromDateTimeOffset).ToArray();
        if (this.instants.Length == 0)
        {
            throw new ArgumentException("at least one instant is required", nameof(instants));
        }
    }

    /// <summary>Gets the number of reads so far.</summary>
    public int Reads => Volatile.Read(ref this.next);

    /// <inheritdoc/>
    public Instant GetCurrentInstant()
    {
        var index = Interlocked.Increment(ref this.next) - 1;
        return this.instants[Math.Min(index, this.instants.Length - 1)];
    }
}

/// <summary>
/// A random source seeded once, with the algorithm and locking of the product's <c>SeededRandom</c> (<c>IRandom</c>):
/// the same seed gives the same sequence on every OS and run.
/// </summary>
public sealed class SeededRandomSource
{
    private readonly Random random;
    private readonly Lock gate = new();

    /// <summary>Initializes a new instance of the <see cref="SeededRandomSource"/> class.</summary>
    /// <param name="seed">The seed.</param>
    public SeededRandomSource(int seed)
    {
        this.random = new Random(seed);
        this.Seed = seed;
    }

    /// <summary>Gets the seed.</summary>
    public int Seed { get; }

    /// <summary>Returns a non-negative integer below <paramref name="maxExclusive"/> (<c>IRandom.NextInt32</c>).</summary>
    /// <param name="maxExclusive">The exclusive upper bound; must be positive.</param>
    /// <returns>The next value.</returns>
    public int NextInt32(int maxExclusive)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxExclusive);
        lock (this.gate)
        {
            return this.random.Next(maxExclusive);
        }
    }

    /// <summary>Fills <paramref name="buffer"/> with random bytes (<c>IRandom.NextBytes</c>).</summary>
    /// <param name="buffer">The buffer to fill.</param>
    public void NextBytes(Span<byte> buffer)
    {
        lock (this.gate)
        {
            this.random.NextBytes(buffer);
        }
    }
}

/// <summary>A DNS resolver answering from a fixed map; any other host is not found (<c>IDnsResolver</c>).</summary>
public sealed class MapDnsResolver
{
    private readonly IReadOnlyDictionary<string, IReadOnlyList<IPAddress>> hosts;

    /// <summary>Initializes a new instance of the <see cref="MapDnsResolver"/> class.</summary>
    public MapDnsResolver(IReadOnlyDictionary<string, IReadOnlyList<IPAddress>> hosts)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        this.hosts = new Dictionary<string, IReadOnlyList<IPAddress>>(hosts, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Returns the addresses of <paramref name="host"/> (<c>IDnsResolver.Resolve</c>).</summary>
    /// <param name="host">The host name, matched case-insensitively.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The mapped addresses.</returns>
    /// <exception cref="SocketException">The host is not in the map (<see cref="SocketError.HostNotFound"/>).</exception>
    public IReadOnlyList<IPAddress> Resolve(string host, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return this.hosts.TryGetValue(host, out var addresses)
            ? addresses
            : throw new SocketException((int)SocketError.HostNotFound);
    }
}

/// <summary>A print sink keeping every line in order (<c>IPrintSink</c>; the source location is not kept).</summary>
public sealed class CapturingPrintSink
{
    private readonly List<string> lines = [];

    /// <summary>Gets the printed lines.</summary>
    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (this.lines)
            {
                return this.lines.ToArray();
            }
        }
    }

    /// <summary>Appends <paramref name="message"/> (<c>IPrintSink.Print</c>).</summary>
    /// <param name="message">The printed line.</param>
    public void Print(string message)
    {
        lock (this.lines)
        {
            this.lines.Add(message);
        }
    }
}

/// <summary>An HTTP handler answering from scripted routes; an unmatched request fails as a connection error.</summary>
public sealed class ScriptedHttpHandler : HttpMessageHandler
{
    private readonly IReadOnlyList<ScriptedRoute> routes;

    /// <summary>Initializes a new instance of the <see cref="ScriptedHttpHandler"/> class.</summary>
    public ScriptedHttpHandler(IReadOnlyList<ScriptedRoute> routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        this.routes = routes;
    }

    /// <inheritdoc/>
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = request.RequestUri?.PathAndQuery;
        var route = this.routes.FirstOrDefault(r =>
            string.Equals(r.Path, path, StringComparison.Ordinal) &&
            (r.Method is null || string.Equals(r.Method, request.Method.Method, StringComparison.OrdinalIgnoreCase)));
        if (route is null)
        {
            return Task.FromException<HttpResponseMessage>(
                new HttpRequestException($"no scripted route for {request.Method} {path}", null, null));
        }

        var response = new HttpResponseMessage((HttpStatusCode)route.Status) { RequestMessage = request };
        if (route.Body is not null)
        {
            response.Content = new StringContent(route.Body, Encoding.UTF8, route.Headers.ContainsKey("Content-Type") ? null : "application/json");
        }

        foreach (var (name, value) in route.Headers)
        {
            if (!response.Headers.TryAddWithoutValidation(name, value))
            {
                response.Content ??= new ByteArrayContent([]);
                response.Content.Headers.Remove(name);
                response.Content.Headers.TryAddWithoutValidation(name, value);
            }
        }

        return Task.FromResult(response);
    }
}
