// -----------------------------------------------------------------------
// <copyright file="HttpStubDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Collections;
using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using Microsoft.Extensions.Time.Testing;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// The driver behind <c>httpstub.start</c>, <c>httpstub.requests</c> and <c>httpstub.update</c> (architecture S5,
/// <c>service:loopback-http</c>). A stub is a <see cref="LoopbackHttpFixture"/> on <c>127.0.0.1:0</c>, kept in the case's
/// <see cref="AcceptanceCase.Items"/> under its name and registered on the case's <see cref="ResourceStack"/>, so
/// <c>case.end</c> stops it and releases its port. Response delays wait on the stub's own <see cref="FakeTimeProvider"/>,
/// never on the real clock. A route is <c>{ method, path, status, headers, body, json, delayMs, fault, abort }</c>, or
/// <c>{ method, path, sequence: [responses] }</c>; any other key fails the step.
/// </summary>
public sealed class HttpStubDriver : AcceptanceDriver
{
    /// <summary>The <see cref="AcceptanceCase.Items"/> key prefix of a running stub.</summary>
    public const string ItemPrefix = "httpstub:";

    private static readonly string[] ResponseKeys = ["status", "headers", "body", "json", "delayMs", "fault", "abort"];

    private static readonly string[] RouteKeys = ["method", "path", "sequence", .. ResponseKeys];

    /// <summary>Initializes a new instance of the <see cref="HttpStubDriver"/> class.</summary>
    /// <param name="context">The case whose stubs the driver uses.</param>
    /// <param name="seams">The deterministic services; a new stub waits on their <see cref="ServiceSeams.TimeProvider"/>.</param>
    public HttpStubDriver(AcceptanceCase context, ServiceSeams seams)
        : base(context, seams)
    {
    }

    /// <summary>Returns the driver for the case <paramref name="request"/>'s step belongs to.</summary>
    /// <exception cref="ActionException">The case has not begun.</exception>
    public static HttpStubDriver For(ActionRequest request)
    {
        var run = AcceptanceRun.Of(request);
        return new HttpStubDriver(run.For(request), ServiceSeams.Default());
    }

    /// <summary>
    /// Returns a handler that sends any URL to the stub <paramref name="name"/> of <paramref name="context"/>
    /// (<c>engine.build</c> <c>services.http: &lt;stub&gt;</c>), or <see langword="null"/> when no such stub runs.
    /// </summary>
    public static HttpMessageHandler? ClientHandler(AcceptanceCase context, string name) =>
        EntryOf(context, name)?.Fixture.CreateClientHandler();

    /// <summary>Returns the fake clock the stub <paramref name="name"/> waits on, or <see langword="null"/>.</summary>
    public static FakeTimeProvider? TimeOf(AcceptanceCase context, string name) => EntryOf(context, name)?.Time;

    /// <summary>Returns the running stub <paramref name="name"/> of <paramref name="context"/>, or <see langword="null"/>.</summary>
    public static HttpStubEntry? EntryOf(AcceptanceCase context, string name)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Items.TryGetValue(ItemPrefix + name, out var item) ? item as HttpStubEntry : null;
    }

    /// <summary><c>httpstub.start</c>: starts a stub and captures <c>{ name, url }</c>.</summary>
    public OrderedMap Start(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var name = step.Text("name")!;
        var routes = ReadRoutes(step, step.List("routes")!);
        var key = ItemPrefix + name;
        if (this.Case.Items.ContainsKey(key))
        {
            throw step.Fail($"an httpstub named '{name}' is already running in this case");
        }

        // From here the driver owns the certificate: the entry takes it over, and every failure path releases it.
        var certificate = this.ReadTls(step);
        HttpStubEntry? entry = null;
        var added = false;
        try
        {
            var time = this.Seams.TimeProvider;
            var options = new LoopbackHttpOptions { Routes = routes, TimeProvider = time, Certificate = certificate };
            var fixture = LoopbackHttpFixture.StartAsync(options, step.Request.Cancellation).GetAwaiter().GetResult();
            entry = new HttpStubEntry(name, fixture, time, certificate);
            if (!this.Case.Items.TryAdd(key, entry))
            {
                throw step.Fail($"an httpstub named '{name}' is already running in this case");
            }

            added = true;
            this.Case.Resources.Push($"httpstub {name}", entry, () => entry.StillRunning);
        }
        catch
        {
            if (added)
            {
                // Only this registration: a concurrent start under the same name keeps its own entry.
                this.Case.Items.TryRemove(new KeyValuePair<string, object>(key, entry!));
            }

            if (entry is not null)
            {
                entry.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            else
            {
                certificate?.Dispose();
            }

            throw;
        }

        return CaptureBuilder.For(step.Spec)
            .Set("name", name)
            .Set("url", entry.Fixture.BaseAddress.GetLeftPart(UriPartial.Authority))
            .Build();
    }

    /// <summary><c>httpstub.requests</c>: captures <c>{ count, requests }</c>, in arrival order, optionally for one path.</summary>
    public OrderedMap Requests(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var fixture = this.Running(step).Fixture;
        var path = step.Text("path");
        var requests = fixture.Requests
            .Where(r => path is null || string.Equals(path.Contains('?', StringComparison.Ordinal) ? r.Path + r.Query : r.Path, path, StringComparison.Ordinal))
            .Select(r => (object?)ToMap(r))
            .ToList();
        return CaptureBuilder.For(step.Spec).Set("count", (long)requests.Count).Set("requests", requests).Build();
    }

    /// <summary><c>httpstub.update</c>: replaces the routes of a running stub and captures <c>{ ok: true }</c>.</summary>
    public OrderedMap Update(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var fixture = this.Running(step).Fixture;
        fixture.ReplaceRoutes(ReadRoutes(step, step.List("routes")!));
        return CaptureBuilder.For(step.Spec).Set("ok", true).Build();
    }

    private static OrderedMap ToMap(RecordedRequest request)
    {
        var headers = new OrderedMap();
        foreach (var (name, value) in request.Headers)
        {
            headers.Set(name, value);
        }

        var map = new OrderedMap();
        map.Set("method", request.Method);
        map.Set("path", request.Path);
        map.Set("query", request.Query);
        map.Set("url", request.Url);
        map.Set("headers", headers);
        map.Set("body", Encoding.UTF8.GetString(request.Body));
        map.Set("matched", request.Matched);
        map.Set("cancelled", request.Cancelled);
        return map;
    }

    private static List<StubRoute> ReadRoutes(StepReader step, IReadOnlyList<object?> raw)
    {
        var routes = new List<StubRoute>();
        for (var i = 0; i < raw.Count; i++)
        {
            var where = $"routes[{i}]";
            var map = raw[i] as OrderedMap ?? throw step.Fail($"parameter '{where}' must be a route object");
            CheckKeys(step, where, map, RouteKeys);
            var path = map.Value("path") as string;
            if (path is null || !path.StartsWith('/'))
            {
                throw step.Fail($"parameter '{where}.path' must be a string starting with '/'");
            }

            string? method = null;
            if (map.Has("method"))
            {
                method = map.Value("method") is string { Length: > 0 } text ? text.ToUpperInvariant() : throw step.Fail($"parameter '{where}.method' must be an HTTP method");
            }

            if (!map.Has("sequence"))
            {
                routes.Add(new StubRoute(method, path, [ReadResponse(step, where, map)]));
                continue;
            }

            if (map.Keys.Any(k => ResponseKeys.Contains(k, StringComparer.Ordinal)))
            {
                throw step.Fail($"parameter '{where}' gives 'sequence' and response keys; put status, body and the rest in each sequence entry");
            }

            if (map.Value("sequence") is not IList { Count: > 0 } sequence)
            {
                throw step.Fail($"parameter '{where}.sequence' must be a non-empty list of responses");
            }

            var responses = new List<StubResponse>();
            for (var j = 0; j < sequence.Count; j++)
            {
                var at = $"{where}.sequence[{j}]";
                var response = sequence[j] as OrderedMap ?? throw step.Fail($"parameter '{at}' must be a response object");
                CheckKeys(step, at, response, ResponseKeys);
                responses.Add(ReadResponse(step, at, response));
            }

            routes.Add(new StubRoute(method, path, responses));
        }

        return routes;
    }

    private static StubResponse ReadResponse(StepReader step, string where, OrderedMap map)
    {
        var status = map.Value("status") switch
        {
            null => 200,
            long l and >= 100 and <= 599 => (int)l,
            int n and >= 100 and <= 599 => n,
            string s when int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed is >= 100 and <= 599 => parsed,
            var other => throw step.Fail($"parameter '{where}.status' is '{other}', expected an HTTP status code"),
        };

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (map.Has("headers"))
        {
            var given = map.Value("headers") as OrderedMap ?? throw step.Fail($"parameter '{where}.headers' must be a map of header to value");
            foreach (var header in given.Keys)
            {
                headers[header] = given.Value(header) switch
                {
                    string text => text,
                    long or int or bool or double => Convert.ToString(given.Value(header), CultureInfo.InvariantCulture)!,
                    var other => throw step.Fail($"parameter '{where}.headers.{header}' is {other?.GetType().Name ?? "null"}, expected a header value"),
                };
            }
        }

        byte[]? body = null;
        if (map.Has("body") && map.Has("json"))
        {
            throw step.Fail($"parameter '{where}' gives both 'body' and 'json'; give one");
        }
        else if (map.Has("body"))
        {
            body = Encoding.UTF8.GetBytes(map.Value("body") as string ?? throw step.Fail($"parameter '{where}.body' must be a string; use 'json' for structured data"));
        }
        else if (map.Has("json"))
        {
            body = Encoding.UTF8.GetBytes(JsonText.Write(map.Value("json"), $"{step.Action}.{where}.json"));
            headers.TryAdd("Content-Type", "application/json");
        }

        var delay = map.Value("delayMs") switch
        {
            null => TimeSpan.Zero,
            long ms and >= 0 => TimeSpan.FromMilliseconds(ms),
            int ms and >= 0 => TimeSpan.FromMilliseconds(ms),
            var other => throw step.Fail($"parameter '{where}.delayMs' is '{other}', expected a non-negative integer"),
        };

        var fault = map.Value("fault") switch
        {
            null => StubFault.None,
            "reset" => StubFault.Reset,
            "timeout" => StubFault.Timeout,
            "truncated" => StubFault.Truncated,
            var other => throw step.Fail($"parameter '{where}.fault' is '{other}', expected one of reset, timeout, truncated"),
        };

        switch (map.Value("abort"))
        {
            case null or false:
                break;
            case true when fault == StubFault.None:
                fault = StubFault.Reset;
                break;
            case true:
                throw step.Fail($"parameter '{where}' gives both 'abort' and 'fault'; give one");
            case var other:
                throw step.Fail($"parameter '{where}.abort' is '{other}', expected a boolean");
        }

        return new StubResponse(status, headers, body, delay, fault);
    }

    private static void CheckKeys(StepReader step, string where, OrderedMap map, string[] allowed)
    {
        var unknown = map.Keys.Where(k => !allowed.Contains(k, StringComparer.Ordinal)).ToArray();
        if (unknown.Length > 0)
        {
            throw step.Fail(
                $"parameter '{where}' has unknown key(s) {string.Join(", ", unknown.Select(k => $"'{k}'"))}; it takes: {string.Join(", ", allowed)}");
        }
    }

    private X509Certificate2? ReadTls(StepReader step)
    {
        if (step.Map("tls") is not { } tls)
        {
            return null;
        }

        CheckKeys(step, "tls", tls, ["cert", "key"]);
        var cert = this.ReadPemPath(step, tls, "cert");
        var key = this.ReadPemPath(step, tls, "key");
        return LoopbackHttpFixture.LoadCertificate(cert, key);
    }

    private string ReadPemPath(StepReader step, OrderedMap tls, string name)
    {
        var path = tls.Value(name) as string ?? throw step.Fail($"parameter 'tls.{name}' must be the path of a PEM file");
        var full = this.ResolvePath(step, $"tls.{name}", path);
        return File.Exists(full) ? full : throw step.Fail($"parameter 'tls.{name}': {full} does not exist");
    }

    private HttpStubEntry Running(StepReader step)
    {
        var name = step.Text("name")!;
        return EntryOf(this.Case, name) ?? throw step.Fail($"no httpstub named '{name}' is running in this case");
    }
}
