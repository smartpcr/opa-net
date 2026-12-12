// -----------------------------------------------------------------------
// <copyright file="HostApiTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Targets;

using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

/// <summary>
/// FUZ-006: sends seeded requests to the designer host through the <see cref="HttpClient"/> of the host the case
/// started (<c>host.start mode: testServer</c>). A 5xx status or an exception out of the host is a finding.
/// </summary>
/// <remarks>
/// An input is a request spec, <c>{"method", "path", "body" | "bodyBase64", "contentType", "repeat"}</c>, where
/// <c>repeat</c> repeats the body (2 MiB bodies without 2 MiB inputs); any other text is sent as a POST /api/v1/eval body.
/// </remarks>
public sealed class HostApiTarget(HttpClient client) : IFuzzTarget
{
    /// <summary>The expected-error code of a spec the client cannot turn into a request for this host.</summary>
    public const string InvalidRequest = "invalid_request";

    private const string Eval = "/api/v1/eval";

    // The largest body a spec's repeat may build (the 2 MiB request-limit cases need a little more than 2 MiB).
    private const int MaxBodyBytes = 4 * 1024 * 1024;

    private static readonly string[] EvalBodies =
    [
        "{\"query\": \"data.authz.allow\", \"input\": {\"user\": {\"admin\": true}}, \"workspaceId\": \"w1\"}",
        "{\"query\": 1}", "{}", "{\"query\": \"x := 1\", \"timeoutMs\": -1}", "{\"query\": \"x := 1\", \"timeoutMs\": 999999999}",
        "{\"query\": \"x := 1\", \"regoVersion\": 0}", "{\"query\": \"x := 1\", \"trace\": \"bogus\"}",
        "{\"query\": \"data.authz.allow\", \"workspaceId\": \"../w1\"}", "{\"query\": \"x := input\", \"input\": [1, {\"a\": null}]}",
        "{\"query\": \"data\", \"data\": 7}", "{\"query\": \"data.p\", \"modules\": [{\"path\": \"p.rego\", \"text\": 3}]}", "null", "[]",
    ];

    private static readonly string[] FilePaths = ["authz.rego", "../x.rego", "%2e%2e/x.rego", "a%00b.rego", "dir/new.rego", "%2fetc%2fpasswd"];

    /// <inheritdoc/>
    public string Name => "hostApi";

    /// <inheritdoc/>
    public string Generate(Random random, int iteration) => random.Next(12) switch
    {
        0 => Spec("GET", "/healthz"),
        1 => Spec("GET", "/api/v1/workspaces"),
        2 => Spec("GET", $"/api/v1/workspaces/w1/files/{FilePaths[random.Next(FilePaths.Length)]}"),
        3 => Spec("PUT", $"/api/v1/workspaces/w1/files/{FilePaths[random.Next(FilePaths.Length)]}", RegoProgramGenerator.Generate(random)),
        4 => Spec("POST", Eval, bodyBase64: Convert.ToBase64String([0x7B, 0xFF, 0xFE, 0x7D])),
        5 => random.Next(50) == 0 ? Spec("POST", Eval, "a", repeat: 2 * 1024 * 1024) : Spec("POST", Eval, "{\"query\": \"x := 1\"}"),
        6 => Spec("POST", Eval, JsonSerializer.Serialize(new { query = "data.fuzz", modules = new[] { new { path = "fuzz.rego", text = RegoProgramGenerator.Generate(random) } }, input = JsonDocument.Parse(RegoProgramGenerator.GenerateInput(random)).RootElement })),
        7 => Spec("POST", Eval, FuzzMutator.Mutate(random, EvalBodies[random.Next(EvalBodies.Length)])),
        8 => Spec("POST", Eval, EvalBodies[random.Next(EvalBodies.Length)], contentType: "text/plain"),
        _ => Spec("POST", Eval, EvalBodies[random.Next(EvalBodies.Length)]),
    };

    /// <inheritdoc/>
    public FuzzResult Execute(string input, CancellationToken cancellationToken)
    {
        // Every failure before SendAsync is the client's, never a host finding: the host never saw the request.
        if (this.TryBuildRequest(input) is not { } request)
        {
            return FuzzResult.Error(InvalidRequest);
        }

        using (request)
        {
            using var response = client.SendAsync(request, cancellationToken).GetAwaiter().GetResult();
            var status = (int)response.StatusCode;
            if (status >= 500)
            {
                throw new FuzzInvariantException($"{request.Method} {request.RequestUri} returned {status}");
            }

            return status < 300 ? FuzzResult.Ok : FuzzResult.Error(status.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static string Spec(string method, string path, string? body = null, string? bodyBase64 = null, string? contentType = null, int repeat = 1) =>
        JsonSerializer.Serialize(new { method, path, body, bodyBase64, contentType, repeat });

    // A spec is an object with a string "path"; any other text is a POST /api/v1/eval body. Null when the spec is
    // malformed: a non-integer repeat, a non-string field or bodyBase64 that is not base64.
    private static RequestSpec? ReadSpec(string input)
    {
        var plain = new RequestSpec("POST", Eval, "application/json", Encoding.UTF8.GetBytes(input), 1);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(input);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // ArgumentException: JsonDocument.Parse(string) cannot transcode a raw lone surrogate; still plain text.
            return plain;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("path", out var p) || p.ValueKind != JsonValueKind.String)
            {
                return plain;
            }

            if (!TryText(root, "path", out var path) || !TryText(root, "method", out var method) ||
                !TryText(root, "contentType", out var contentType) || !TryText(root, "body", out var body) ||
                !TryText(root, "bodyBase64", out var bodyBase64))
            {
                return null;
            }

            var repeat = 1;
            if (root.TryGetProperty("repeat", out var r) && r.ValueKind != JsonValueKind.Null &&
                !(r.ValueKind == JsonValueKind.Number && r.TryGetInt32(out repeat)))
            {
                return null;
            }

            byte[]? bytes = null;
            if (bodyBase64 is not null)
            {
                bytes = new byte[bodyBase64.Length];
                if (!Convert.TryFromBase64String(bodyBase64, bytes, out var written))
                {
                    return null;
                }

                bytes = bytes[..written];
            }
            else if (body is not null)
            {
                bytes = Encoding.UTF8.GetBytes(body);
            }

            return new RequestSpec(method ?? "GET", path!, contentType ?? "application/json", bytes, repeat);
        }
    }

    // A string field, absent or null; false for any other kind. A lone-surrogate escape System.Text.Json will not
    // decode is kept as written.
    private static bool TryText(JsonElement root, string name, out string? text)
    {
        text = null;
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        try
        {
            text = value.GetString();
        }
        catch (InvalidOperationException)
        {
            text = value.GetRawText()[1..^1];
        }

        return true;
    }

    // Null when the client cannot send the spec to this host: a method that is not an HTTP token, a path that is not
    // a URI reference or leaves the host's origin (//elsewhere/, http://elsewhere/), a path whose decoding holds U+0000
    // (ASP.NET Core rejects it while decoding the request line: Kestrel answers 400, and TestServer's client handler
    // throws before the host sees the request), or a content type it cannot parse.
    private HttpRequestMessage? TryBuildRequest(string input)
    {
        if (ReadSpec(input) is not { } spec)
        {
            return null;
        }

        var origin = client.BaseAddress ?? new Uri("http://localhost/");
        if (!Uri.TryCreate(origin, spec.Path, out var uri) ||
            Uri.Compare(uri, origin, UriComponents.SchemeAndServer, UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) != 0 ||
            Uri.UnescapeDataString(uri.AbsolutePath).Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        HttpMethod method;
        try
        {
            method = new HttpMethod(spec.Method);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            return null;
        }

        var request = new HttpRequestMessage(method, uri);
        if (spec.Body is { } body)
        {
            if (!MediaTypeHeaderValue.TryParse(spec.ContentType, out var type))
            {
                request.Dispose();
                return null;
            }

            var repeat = Math.Clamp(spec.Repeat, 1, Math.Max(1, MaxBodyBytes / Math.Max(1, body.Length)));
            request.Content = new ByteArrayContent(repeat == 1 ? body : [.. Enumerable.Repeat(body, repeat).SelectMany(x => x)]);
            request.Content.Headers.ContentType = type;
        }

        return request;
    }

    private sealed record RequestSpec(string Method, string Path, string ContentType, byte[]? Body, int Repeat);
}
