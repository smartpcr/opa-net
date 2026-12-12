// -----------------------------------------------------------------------
// <copyright file="CryptoTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Targets;

using OpaNet.Rego.Runtime;

/// <summary>
/// The <c>crypto.*</c> builtins of <c>OpaNet.Builtins.Crypto</c> over generated text, keys and PEM blocks with broken
/// base64, wrong labels and truncated bodies.
/// </summary>
public sealed class CryptoTarget : BuiltinCallTarget
{
    private static readonly string[] Pieces =
    [
        "-----BEGIN CERTIFICATE-----\n", "-----END CERTIFICATE-----\n", "-----BEGIN RSA PRIVATE KEY-----\n",
        "-----END RSA PRIVATE KEY-----\n", "-----BEGIN PRIVATE KEY-----\n", "MIIB", "MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8A", "====", "%%",
        "\u0000", "\u00e9", "\n",
    ];

    /// <inheritdoc/>
    public override string Name => "crypto";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, int> Builtins { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["crypto.md5"] = 1,
        ["crypto.sha1"] = 1,
        ["crypto.sha256"] = 1,
        ["crypto.hmac.sha256"] = 2,
        ["crypto.hmac.equal"] = 2,
        ["crypto.x509.parse_certificates"] = 1,
        ["crypto.x509.parse_and_verify_certificates"] = 1,
        ["crypto.x509.parse_certificate_request"] = 1,
        ["crypto.x509.parse_rsa_private_key"] = 1,
        ["crypto.parse_private_keys"] = 1,
    };

    /// <inheritdoc/>
    protected override IEnumerable<string> GenerateArgs(Random random, string builtin) =>
        Enumerable.Range(0, this.Builtins[builtin]).Select(_ => random.Next(6) == 0 ? RegoProgramGenerator.GenerateInput(random) : Text(random, Pieces));

    /// <inheritdoc/>
    protected override void Configure(IBuiltinRegistryBuilder builtins) => builtins.AddCryptoBuiltins();
}
