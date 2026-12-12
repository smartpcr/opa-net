// -----------------------------------------------------------------------
// <copyright file="JsonPatchTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Targets;

using System.Text.Json;

/// <summary><c>json.patch</c> over generated documents and RFC 6902 operation lists (bad ops, paths and indexes).</summary>
public sealed class JsonPatchTarget : BuiltinCallTarget
{
    private static readonly string[] Ops = ["add", "remove", "replace", "move", "copy", "test", "bogus"];

    private static readonly string[] Paths = ["", "/", "/a", "/a/0", "/a/-", "/items/1", "/name", "/~0", "/~1x", "/a/b/c", "/n/01", "x"];

    /// <inheritdoc/>
    public override string Name => "jsonPatch";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, int> Builtins { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["json.patch"] = 2,
    };

    /// <inheritdoc/>
    protected override IEnumerable<string> GenerateArgs(Random random, string builtin)
    {
        var patches = Enumerable.Range(0, random.Next(4)).Select(_ =>
        {
            var op = Ops[random.Next(Ops.Length)];
            var from = op is "move" or "copy" ? $", \"from\": {JsonSerializer.Serialize(Paths[random.Next(Paths.Length)])}" : string.Empty;
            var value = random.Next(3) == 0 ? string.Empty : $", \"value\": {RegoProgramGenerator.GenerateInput(random)}";
            return $"{{\"op\": \"{op}\", \"path\": {JsonSerializer.Serialize(Paths[random.Next(Paths.Length)])}{from}{value}}}";
        });
        return [RegoProgramGenerator.GenerateInput(random), $"[{string.Join(", ", patches)}]"];
    }
}
