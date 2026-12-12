// -----------------------------------------------------------------------
// <copyright file="DataPathTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Targets;

using System.Text.Json;
using OpaNet.Rego.Runtime;

/// <summary>
/// Data-path reads and writes through <see cref="InMemoryStore"/>. An input is
/// <c>{"data": {...}, "ops": [{"op": "read" | "write", "path": "/a/0", "value": ...}, ...]}</c>; each op runs in its own
/// transaction. The outcome is <c>ok</c>, <see cref="InvalidData"/> for data that is not an object,
/// <see cref="InvalidPath"/> for a path <see cref="StorePath.Parse"/> rejects, a <see cref="StoreException.Code"/>, or
/// <see cref="JsonTarget.RejectedCode"/>; a committed write reads back the value it wrote unless it appended with <c>-</c>.
/// </summary>
public sealed class DataPathTarget : IFuzzTarget
{
    /// <summary>The expected-error code of a spec whose <c>data</c> or <c>ops</c> is not of the documented shape.</summary>
    public const string InvalidData = "invalid_data";

    /// <summary>The expected-error code of an op path <see cref="StorePath.Parse"/> rejects.</summary>
    public const string InvalidPath = "invalid_path";

    private static readonly string[] Paths = ["/", "/a", "/a/b", "/items", "/items/0", "/items/-", "/items/99", "/items/x", "/a//b", "a", "/n/01", "/user/name"];

    /// <inheritdoc/>
    public string Name => "dataPath";

    /// <inheritdoc/>
    public string Generate(Random random, int iteration)
    {
        var ops = Enumerable.Range(0, random.Next(1, 5)).Select(_ =>
        {
            var path = JsonSerializer.Serialize(Paths[random.Next(Paths.Length)]);
            return random.Next(2) == 0
                ? $"{{\"op\": \"read\", \"path\": {path}}}"
                : $"{{\"op\": \"write\", \"path\": {path}, \"value\": {RegoProgramGenerator.GenerateInput(random)}}}";
        });
        var data = random.Next(5) == 0 ? "[]" : "{\"a\": {\"b\": 1}, \"items\": [1, 2], \"n\": 3}";
        var spec = $"{{\"data\": {data}, \"ops\": [{string.Join(", ", ops)}]}}";
        return random.Next(4) == 0 ? FuzzMutator.Mutate(random, spec) : spec;
    }

    /// <inheritdoc/>
    public FuzzResult Execute(string input, CancellationToken cancellationToken)
    {
        RegoValue spec;
        try
        {
            spec = RegoJson.Parse(input);
        }
        catch (JsonException)
        {
            return FuzzResult.Error(JsonTarget.RejectedCode);
        }

        if (spec is not RegoObject root || root.Get("data") is not RegoObject data || root.Get("ops") is not RegoArray ops)
        {
            return FuzzResult.Error(InvalidData);
        }

        using var store = new InMemoryStore(data);
        for (var i = 0; i < ops.Count; i++)
        {
            if (ops[i] is not RegoObject op || op.Get("op") is not RegoString { Value: "read" or "write" } kind || op.Get("path") is not RegoString { Value: var text })
            {
                return FuzzResult.Error(InvalidData);
            }

            IReadOnlyList<string> path;
            try
            {
                path = StorePath.Parse(text);
            }
            catch (FormatException)
            {
                return FuzzResult.Error(InvalidPath);
            }

            try
            {
                if (kind.Value == "read")
                {
                    using var read = store.BeginRead();
                    store.Read(read, path);
                    continue;
                }

                var value = op.Get("value") ?? RegoNull.Instance;
                using (var write = store.BeginWrite(TimeSpan.FromSeconds(2), cancellationToken))
                {
                    store.Write(write, path, value);
                    store.Commit(write);
                }

                if (!path.Contains("-"))
                {
                    using var check = store.BeginRead();
                    var back = store.Read(check, path);
                    if (back != value)
                    {
                        throw new FuzzInvariantException($"wrote {RegoJson.ToJsonString(value)} at {text} but read back {(back is null ? "nothing" : RegoJson.ToJsonString(back))}");
                    }
                }
            }
            catch (StoreException ex)
            {
                return FuzzResult.Error(ex.Code);
            }
        }

        return FuzzResult.Ok;
    }
}
