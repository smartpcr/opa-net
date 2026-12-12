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
    private const string Eval = "/api/v1/eval";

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
        HttpRequestMessage request;
        try
        {
            request = ToRequest(input);
        }
        catch (Exception ex) when (ex is UriFormatException or ArgumentException or FormatException)
        {
            return FuzzResult.Error("invalid_request"); // the client refused to build it; the host never saw it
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

    private static HttpRequestMessage ToRequest(string input)
    {
        string method = "POST", path = Eval, contentType = "application/json";
        byte[]? body = Encoding.UTF8.GetBytes(input);
        var repeat = 1;
        try
        {
            using var spec = JsonDocument.Parse(input);
            if (spec.RootElement.ValueKind == JsonValueKind.Object && spec.RootElement.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String)
            {
                var root = spec.RootElement;
                path = p.GetString()!;
                method = Text(root, "method") ?? "GET";
                contentType = Text(root, "contentType") ?? contentType;
                body = Text(root, "bodyBase64") is { } b64 ? Convert.FromBase64String(b64) : Text(root, "body") is { } text ? Encoding.UTF8.GetBytes(text) : null;
                repeat = root.TryGetProperty("repeat", out var r) && r.TryGetInt32(out var n) ? Math.Clamp(n, 1, 4 * 1024 * 1024) : 1;
            }
        }
        catch (JsonException)
        {
            // Not a spec: the whole text is the eval body.
        }

        var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        if (body is not null)
        {
            var bytes = repeat == 1 ? body : [.. Enumerable.Repeat(body, repeat).SelectMany(x => x)];
            request.Content = new ByteArrayContent(bytes);
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        }

        return request;
    }

    private static string? Text(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            return value.GetRawText()[1..^1]; // a lone-surrogate escape System.Text.Json will not decode: send it as written
        }
    }
}
