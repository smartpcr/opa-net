// -----------------------------------------------------------------------
// <copyright file="CapabilitiesTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Targets;

using System.IO;
using System.Text;
using OpaNet.Rego;
using OpaNet.Rego.Compiler;

/// <summary>
/// Capabilities JSON loading in <c>OpaNet.Compiler</c> (<see cref="Capabilities.Load(Stream)"/>), then an engine built
/// with the loaded profile over a fixed module that calls <c>count</c>, <c>concat</c> and <c>startswith</c>. The outcome is
/// <c>ok</c>, <see cref="Rejected"/> for a file <see cref="Capabilities.Load(Stream)"/> rejects, or the
/// <see cref="RegoException.Code"/> the build fails with (<c>opanet_missing_builtins</c>, or a compile error when the
/// profile leaves out a builtin or feature the module uses).
/// </summary>
public sealed class CapabilitiesTarget : IFuzzTarget
{
    /// <summary>The expected-error code of a capabilities file <see cref="Capabilities.Load(Stream)"/> rejects.</summary>
    public const string Rejected = nameof(InvalidDataException);

    private const string Module = "package fuzz\n\nn := count(input.items)\n\ns := concat(\",\", [\"a\", \"b\"])\n\np if startswith(\"ab\", \"a\")\n";

    private static readonly (string Name, string Decl)[] Builtins =
    [
        ("count", "{\"type\": \"function\", \"args\": [{\"type\": \"any\"}], \"result\": {\"type\": \"number\"}}"),
        ("concat", "{\"type\": \"function\", \"args\": [{\"type\": \"string\"}, {\"type\": \"any\"}], \"result\": {\"type\": \"string\"}}"),
        ("startswith", "{\"type\": \"function\", \"args\": [{\"type\": \"string\"}, {\"type\": \"string\"}], \"result\": {\"type\": \"boolean\"}}"),
        ("plus", "{\"type\": \"function\", \"args\": [{\"type\": \"number\"}, {\"type\": \"number\"}], \"result\": {\"type\": \"number\"}}"),
        ("abs", "{\"type\": \"function\", \"args\": [{\"type\": \"number\"}], \"result\": {\"type\": \"number\"}}"),
        ("nosuch.builtin", "{\"type\": \"function\", \"args\": [], \"result\": {\"type\": \"any\"}}"),
        ("count", "{\"type\": \"function\", \"args\": [{\"type\": \"nosuch\"}], \"result\": {\"type\": \"any\"}}"),
        ("abs", "{\"type\": \"function\"}"),
        ("abs", "[]"),
    ];

    private static readonly string[] Features = ["rego_v1", "keywords_in_refs", "rego_v2", "rego_v2_import", "template_strings", "nosuch"];

    /// <inheritdoc/>
    public string Name => "capabilities";

    /// <inheritdoc/>
    public string Generate(Random random, int iteration)
    {
        var builtins = new List<string>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, decl) in Builtins)
        {
            if (random.Next(4) != 0 && (names.Add(name) || random.Next(8) == 0))
            {
                builtins.Add($"{{\"name\": \"{name}\", \"decl\": {decl}}}");
            }
        }

        var features = Features.Where(_ => random.Next(3) != 0).Select(f => $"\"{f}\"");
        var text = $"{{\"builtins\": [{string.Join(", ", builtins)}], \"features\": [{string.Join(", ", features)}], \"future_keywords\": [\"in\", \"if\"]}}";
        return random.Next(4) == 0 ? FuzzMutator.Mutate(random, text) : text;
    }

    /// <inheritdoc/>
    public FuzzResult Execute(string input, CancellationToken cancellationToken)
    {
        Capabilities capabilities;
        try
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(input));
            capabilities = Capabilities.Load(stream);
        }
        catch (InvalidDataException)
        {
            return FuzzResult.Error(Rejected);
        }

        try
        {
            new RegoEngineBuilder().WithCapabilities(capabilities).AddModule("fuzz.rego", Module).Build();
            return FuzzResult.Ok;
        }
        catch (RegoException ex)
        {
            return FuzzResult.Error(ex.Code);
        }
    }
}
