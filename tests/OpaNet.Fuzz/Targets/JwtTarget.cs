// -----------------------------------------------------------------------
// <copyright file="JwtTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Targets;

using System.Text;
using System.Text.Json;
using OpaNet.Rego.Runtime;

/// <summary>
/// The <c>io.jwt.*</c> builtins of <c>OpaNet.Builtins.Crypto</c> over generated tokens: well-formed and truncated
/// segments, <c>alg: none</c>, bad base64url and JSON, wrong segment counts and constraint objects.
/// </summary>
public sealed class JwtTarget : BuiltinCallTarget
{
    private static readonly string[] Headers =
    [
        "{\"alg\":\"HS256\",\"typ\":\"JWT\"}", "{\"alg\":\"none\"}", "{\"alg\":\"RS256\",\"kid\":\"k1\"}", "{}", "[]", "{\"alg\":1}", "not json",
    ];

    private static readonly string[] Payloads =
    [
        "{\"sub\":\"alice\",\"exp\":1767225600}", "{\"nbf\":1e400}", "{\"aud\":[\"a\",\"b\"],\"iss\":\"x\"}", "{}", "null", "\u0000",
    ];

    /// <inheritdoc/>
    public override string Name => "jwt";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, int> Builtins { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["io.jwt.decode"] = 1,
        ["io.jwt.decode_verify"] = 2,
        ["io.jwt.verify_hs256"] = 2,
        ["io.jwt.verify_rs256"] = 2,
        ["io.jwt.verify_es256"] = 2,
        ["io.jwt.encode_sign"] = 3,
        ["io.jwt.encode_sign_raw"] = 3,
    };

    /// <inheritdoc/>
    protected override IEnumerable<string> GenerateArgs(Random random, string builtin) => builtin switch
    {
        "io.jwt.decode" => [Token(random)],
        "io.jwt.decode_verify" => [Token(random), "{\"secret\": \"s3cret\", \"time\": 1767225600000000000, \"aud\": \"a\"}"],
        "io.jwt.encode_sign" => [Headers[random.Next(3)], Payloads[random.Next(3)], "{\"kty\": \"oct\", \"k\": \"czNjcmV0\"}"],
        "io.jwt.encode_sign_raw" => [JsonSerializer.Serialize(Headers[random.Next(Headers.Length)]), JsonSerializer.Serialize(Payloads[random.Next(Payloads.Length)]), "\"{\\\"kty\\\": \\\"oct\\\", \\\"k\\\": \\\"czNjcmV0\\\"}\""],
        _ => [Token(random), random.Next(2) == 0 ? "\"s3cret\"" : "\"-----BEGIN CERTIFICATE-----\\nMIIB\\n-----END CERTIFICATE-----\""],
    };

    private static string Token(Random random)
    {
        var segments = new List<string>
        {
            Base64Url(Headers[random.Next(Headers.Length)]),
            Base64Url(Payloads[random.Next(Payloads.Length)]),
            Base64Url(new string((char)random.Next(0x21, 0x7F), random.Next(0, 43))),
        };
        if (random.Next(5) == 0)
        {
            segments.RemoveAt(random.Next(segments.Count));
        }

        var token = string.Join('.', segments);
        return JsonSerializer.Serialize(random.Next(4) == 0 ? FuzzMutator.Mutate(random, token) : token);
    }

    private static string Base64Url(string text) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <inheritdoc/>
    protected override void Configure(IBuiltinRegistryBuilder builtins) => builtins.AddCryptoBuiltins();
}
