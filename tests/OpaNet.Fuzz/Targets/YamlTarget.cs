// -----------------------------------------------------------------------
// <copyright file="YamlTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Targets;

using OpaNet.Rego;
using OpaNet.Rego.Bundles;
using OpaNet.Rego.Runtime;

/// <summary>
/// A bundle's <c>data.yaml</c> read through <see cref="BundleReader"/>'s YAML data path. Each input is the YAML text; the
/// outcome is <c>ok</c> or the <see cref="RegoException.Code"/> the reader rejects it with, and an accepted document
/// round-trips through <see cref="RegoJson"/> unchanged.
/// </summary>
public sealed class YamlTarget : IFuzzTarget
{
    private static readonly string[] Lines =
    [
        "a: 1", "b: [1, 2, 3]", "c:\n  d: true", "- x", "e: &anchor {f: 1}", "g: *anchor", "h: !!binary aGVsbG8=", "i: 1e400",
        "j: \"\\u00e9\"", "k: |\n  text", "? complex\n: key", "l: null", "m: ~", "n: 0x1F", "o: .inf", "p: 2026-01-01", "q: 'quoted'",
        "---", "...", "r: {", "\t s: tab", "%YAML 1.2", "t: [", "u: !custom tag",
    ];

    /// <inheritdoc/>
    public string Name => "yaml";

    /// <inheritdoc/>
    public string Generate(Random random, int iteration)
    {
        var text = string.Join("\n", Enumerable.Range(0, random.Next(1, 6)).Select(_ => Lines[random.Next(Lines.Length)])) + "\n";
        return random.Next(3) == 0 ? FuzzMutator.Mutate(random, text) : text;
    }

    /// <inheritdoc/>
    public FuzzResult Execute(string input, CancellationToken cancellationToken)
    {
        Bundle bundle;
        try
        {
            bundle = BundleReader.Read(new InMemoryBundleSource([new KeyValuePair<string, string>("data.yaml", input)]));
        }
        catch (RegoException ex)
        {
            return FuzzResult.Error(ex.Code);
        }

        var json = RegoJson.ToJsonString(bundle.Data);
        if (RegoJson.Parse(json) != bundle.Data)
        {
            throw new FuzzInvariantException($"the data read from data.yaml does not round-trip through JSON: {json}");
        }

        return FuzzResult.Ok;
    }
}
