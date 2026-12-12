// -----------------------------------------------------------------------
// <copyright file="SchemaTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Targets;

using System.Text.Json;
using OpaNet.Rego.Runtime;

/// <summary>
/// The <c>json.verify_schema</c> and <c>json.match_schema</c> builtins of <c>OpaNet.Builtins.JsonSchema</c> over
/// generated schemas (as objects and as JSON text, with bad types, <c>$ref</c> cycles and remote references) and documents.
/// </summary>
public sealed class SchemaTarget : BuiltinCallTarget
{
    private static readonly string[] Schemas =
    [
        "{\"type\": \"object\", \"properties\": {\"a\": {\"type\": \"number\"}}, \"required\": [\"a\"]}",
        "{\"type\": \"array\", \"items\": {\"type\": \"string\"}, \"maxItems\": 2}",
        "{\"$ref\": \"#\"}", "{\"$ref\": \"#/definitions/x\", \"definitions\": {\"x\": {\"$ref\": \"#/definitions/x\"}}}",
        "{\"$ref\": \"https://schemas.invalid/schema.json\"}", "{\"type\": \"nosuch\"}", "{\"pattern\": \"[\"}", "{\"minimum\": \"1\"}",
        "{\"enum\": []}", "true", "false", "{}", "[]", "1",
    ];

    /// <inheritdoc/>
    public override string Name => "schema";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, int> Builtins { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["json.verify_schema"] = 1,
        ["json.match_schema"] = 2,
    };

    /// <inheritdoc/>
    protected override IEnumerable<string> GenerateArgs(Random random, string builtin)
    {
        var schema = Schemas[random.Next(Schemas.Length)];
        var asText = random.Next(2) == 0 ? JsonSerializer.Serialize(schema) : schema;
        return builtin == "json.verify_schema" ? [asText] : [RegoProgramGenerator.GenerateInput(random), asText];
    }

    /// <inheritdoc/>
    protected override void Configure(IBuiltinRegistryBuilder builtins) => builtins.AddJsonSchemaBuiltins();
}
