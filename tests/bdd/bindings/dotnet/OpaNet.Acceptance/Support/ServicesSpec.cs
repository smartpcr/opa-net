// -----------------------------------------------------------------------
// <copyright file="ServicesSpec.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Support;

using System.Collections;
using System.Globalization;
using System.Net;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;

/// <summary>
/// The <c>services</c> parameter of <c>engine.build</c>, <c>cli.run</c> and <c>cli.start</c> (architecture 3.5):
/// <c>{ clock: ISO-8601 | [ISO-8601...], seed: int, dns: { host: [ip...] }, http: &lt;stub&gt; | { stub } | { routes },
/// printSink: bool, timeProvider: fake, advanceTimeMs: int }</c>. Any other key fails the step (HC-17).
/// </summary>
public sealed record ServicesSpec
{
    /// <summary>The keys a <c>services</c> map may hold.</summary>
    public static readonly IReadOnlyList<string> Keys = ["clock", "seed", "dns", "http", "printSink", "timeProvider", "advanceTimeMs"];

    // Exact formats only: a free-form parse completes a partial input ("03:04:05", "Jan 2") from the real calendar
    // and assumes an offset for a missing one, so the instant would depend on when and where the case ran (HC-8).
    // Every format carries Z or an explicit offset; AssumeUniversal only makes the literal 'Z' mean UTC, not local.
    internal static readonly string[] InstantFormats =
    [
        "yyyy'-'MM'-'dd'T'HH':'mm':'ss'Z'",
        "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'FFFFFFF'Z'",
        "yyyy'-'MM'-'dd'T'HH':'mm':'sszzz",
        "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'FFFFFFFzzz",
    ];

    /// <summary>Gets the spec of a step without <c>services</c>: every seam at its deterministic default.</summary>
    public static ServicesSpec None { get; } = new();

    /// <summary>Gets the instants successive clock reads return (the last repeats), or <see langword="null"/> for the default.</summary>
    public IReadOnlyList<DateTimeOffset>? Clock { get; init; }

    /// <summary>Gets the random seed, or <see langword="null"/> for the default.</summary>
    public int? Seed { get; init; }

    /// <summary>Gets the addresses per host name, or <see langword="null"/> for no DNS.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<IPAddress>>? Dns { get; init; }

    /// <summary>Gets the name of the <c>httpstub</c> outbound HTTP goes to, or <see langword="null"/>.</summary>
    public string? HttpStub { get; init; }

    /// <summary>Gets the scripted HTTP routes, or <see langword="null"/>.</summary>
    public IReadOnlyList<ScriptedRoute>? HttpRoutes { get; init; }

    /// <summary>Gets whether <c>print</c> output is captured.</summary>
    public bool PrintSink { get; init; }

    /// <summary>Gets whether the step asked for <c>timeProvider: fake</c> (or <c>advanceTimeMs</c>).</summary>
    public bool FakeTime { get; init; }

    /// <summary>Gets how far to advance the fake time, or <see langword="null"/>.</summary>
    public long? AdvanceTimeMs { get; init; }

    /// <summary>Parses a <c>services</c> map; <see langword="null"/> gives <see cref="None"/>.</summary>
    /// <param name="services">The map.</param>
    /// <param name="where">Names the map in messages, such as <c>engine.build.services</c>.</param>
    /// <exception cref="ActionException">A key is unknown or a value has the wrong shape.</exception>
    public static ServicesSpec Parse(OrderedMap? services, string where)
    {
        ArgumentException.ThrowIfNullOrEmpty(where);
        if (services is null)
        {
            return None;
        }

        var unknown = services.Keys.Where(k => !Keys.Contains(k, StringComparer.Ordinal)).ToArray();
        if (unknown.Length > 0)
        {
            throw ActionException.Failed(
                $"{where}.{unknown[0]}: not supported by the acceptance harness; services may hold: {string.Join(", ", Keys)}");
        }

        var spec = new ServicesSpec
        {
            Clock = ParseClock(services.Value("clock"), $"{where}.clock"),
            Seed = ParseSeed(services.Value("seed"), $"{where}.seed"),
            Dns = ParseDns(services.Value("dns"), $"{where}.dns"),
            PrintSink = services.Value("printSink") switch
            {
                null => false,
                bool b => b,
                var other => throw Bad($"{where}.printSink", other, "a boolean"),
            },
            AdvanceTimeMs = services.Value("advanceTimeMs") switch
            {
                null => null,
                long ms and >= 0 => ms,
                var other => throw Bad($"{where}.advanceTimeMs", other, "a non-negative integer"),
            },
        };
        var fake = services.Value("timeProvider") switch
        {
            null => false,
            "fake" => true,
            var other => throw Bad($"{where}.timeProvider", other, "'fake'"),
        };
        spec = spec with { FakeTime = fake || spec.AdvanceTimeMs is not null };
        return services.Value("http") switch
        {
            null => spec,
            string stub when stub.Length > 0 => spec with { HttpStub = stub },
            OrderedMap map when map.Keys.Count == 1 && map.Value("stub") is string { Length: > 0 } stub => spec with { HttpStub = stub },
            OrderedMap map when map.Keys.Count == 1 && map.Value("routes") is IList routes =>
                spec with { HttpRoutes = routes.Cast<object?>().Select((r, i) => ScriptedRoute.Parse(r, $"{where}.http.routes[{i}]")).ToArray() },
            var other => throw Bad($"{where}.http", other, "a stub name, { stub: <name> } or { routes: [...] }"),
        };
    }

    private static IReadOnlyList<DateTimeOffset>? ParseClock(object? value, string where) => value switch
    {
        null => null,
        string one => [Instant(one, where)],
        IList { Count: > 0 } many => many.Cast<object?>().Select((v, i) => v is string s ? Instant(s, $"{where}[{i}]") : throw Bad($"{where}[{i}]", v, "an ISO-8601 time")).ToArray(),
        _ => throw Bad(where, value, "an ISO-8601 time or a non-empty list of them"),
    };

    /// <summary>Parses one exact ISO-8601 instant with a date, a time and a <c>Z</c> or <c>±hh:mm</c> offset.</summary>
    /// <param name="text">The instant.</param>
    /// <param name="where">Names the value in the message, such as <c>engine.eval.now</c>.</param>
    /// <returns>The instant, in UTC.</returns>
    /// <exception cref="ActionException">The text is partial or carries no offset.</exception>
    internal static DateTimeOffset Instant(string text, string where) =>
        DateTimeOffset.TryParseExact(text, InstantFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var instant)
            ? instant
            : throw ActionException.Failed(
                $"{where}: '{text}' is not an ISO-8601 time with a date, a time and a Z or ±hh:mm offset (such as 2024-01-02T03:04:05Z)");

    private static int? ParseSeed(object? value, string where) => value switch
    {
        null => null,
        long seed and >= int.MinValue and <= int.MaxValue => (int)seed,
        _ => throw Bad(where, value, "a 32-bit integer"),
    };

    private static IReadOnlyDictionary<string, IReadOnlyList<IPAddress>>? ParseDns(object? value, string where)
    {
        if (value is null)
        {
            return null;
        }

        if (value is not OrderedMap hosts)
        {
            throw Bad(where, value, "a map of host name to a list of IP addresses");
        }

        var result = new Dictionary<string, IReadOnlyList<IPAddress>>(StringComparer.OrdinalIgnoreCase);
        foreach (var host in hosts.Keys)
        {
            var at = $"{where}.{host}";
            if (hosts.Value(host) is not IList addresses)
            {
                throw Bad(at, hosts.Value(host), "a list of IP addresses");
            }

            result[host] = addresses.Cast<object?>()
                .Select((a, i) => a is string s && IPAddress.TryParse(s, out var ip) ? ip : throw Bad($"{at}[{i}]", a, "an IP address"))
                .ToArray();
        }

        return result;
    }

    private static ActionException Bad(string where, object? value, string expected) =>
        ActionException.Failed($"{where}: {(value is null ? "null" : $"{value.GetType().Name} '{value}'")} is not {expected}");
}

/// <summary>One scripted HTTP route of <c>services.http.routes</c>: <c>{ method, path, status, body, headers }</c>.</summary>
/// <param name="Method">The HTTP method, or <see langword="null"/> for any.</param>
/// <param name="Path">The path and query to match exactly.</param>
/// <param name="Status">The response status.</param>
/// <param name="Body">The response body: text as is, any other value as JSON.</param>
/// <param name="Headers">Response headers.</param>
public sealed record ScriptedRoute(string? Method, string Path, int Status, string? Body, IReadOnlyDictionary<string, string> Headers)
{
    private static readonly string[] RouteKeys = ["method", "path", "status", "body", "headers"];

    internal static ScriptedRoute Parse(object? value, string where)
    {
        if (value is not OrderedMap route || route.Value("path") is not string { Length: > 0 } path)
        {
            throw ActionException.Failed($"{where}: a route is {{ method, path, status, body, headers }} with a path");
        }

        var unknown = route.Keys.FirstOrDefault(k => !RouteKeys.Contains(k, StringComparer.Ordinal));
        if (unknown is not null)
        {
            throw ActionException.Failed($"{where}.{unknown}: not supported by the acceptance harness; a route may hold: {string.Join(", ", RouteKeys)}");
        }

        var status = route.Value("status") switch
        {
            null => 200,
            long s and >= 100 and <= 599 => (int)s,
            var other => throw ActionException.Failed($"{where}.status: '{other}' is not an HTTP status"),
        };
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var headerMap = route.Value("headers") switch
        {
            null => null,
            OrderedMap map => map,
            var other => throw ActionException.Failed($"{where}.headers: {Describe(other)} is not a map of header name to string"),
        };
        foreach (var name in headerMap?.Keys ?? [])
        {
            headers[name] = headerMap!.Value(name) as string
                ?? throw ActionException.Failed($"{where}.headers.{name}: {Describe(headerMap.Value(name))} is not a string header value");
        }

        var method = route.Value("method") switch
        {
            null => null,
            string { Length: > 0 } text when text.All(char.IsAsciiLetter) => text.ToUpperInvariant(),
            var other => throw ActionException.Failed($"{where}.method: {Describe(other)} is not an HTTP method such as GET"),
        };
        var body = route.Value("body") switch
        {
            null => null,
            string text => text,
            var other => JsonText.Write(other, $"{where}.body"),
        };
        return new ScriptedRoute(method, path, status, body, headers);
    }

    private static string Describe(object? value) => value is null ? "null" : $"{value.GetType().Name} '{value}'";
}
