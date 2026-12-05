// -----------------------------------------------------------------------
// <copyright file="SchemaParser.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Ported from open-policy-agent/opa at commit 7c0ba9d (tag v1.23.0), Apache-2.0: v1/ast/compile.go (schemaParser,
// mergeSchemas). Upstream walks gojsonschema's compiled SubSchema; this port walks the raw schema JSON and resolves
// local `$ref`s itself. A recursive `$ref` is typed `any` (upstream builds a types.Recursive, which is not ported).
namespace OpaNet.Rego.Compiler.Types;

using System.Text.Json.Nodes;

/// <summary>Converts a JSON schema to the type of the documents it describes (<c>schemaParser</c>).</summary>
/// <param name="root">The schema document, against which <c>$ref</c>s resolve.</param>
internal sealed class SchemaParser(JsonNode root)
{
    private readonly Dictionary<string, RegoType?> definitions = new(StringComparer.Ordinal);
    private readonly HashSet<string> processing = new(StringComparer.Ordinal);

    /// <summary>parseSchema: the type of <see cref="SchemaParser"/>'s root schema.</summary>
    /// <returns>The type.</returns>
    public RegoType Parse() => this.Parse(root) ?? RegoTypes.A;

    private static HashSet<string> TypesOf(JsonObject schema) => schema["type"] switch
    {
        JsonValue v when v.TryGetValue<string>(out var s) => [s],
        JsonArray a => [.. a.Select(t => t?.GetValue<string>() ?? string.Empty)],
        _ => [],
    };

    private static string TypesText(HashSet<string> types) => string.Join(",", types.Order(StringComparer.Ordinal));

    private static JsonObject? Properties(JsonObject schema) => schema["properties"] as JsonObject is { Count: > 0 } p ? p : null;

    private static bool HasItems(JsonObject schema) => schema["items"] is JsonObject or JsonArray { Count: > 0 };

    private RegoType? Parse(JsonNode? node)
    {
        if (node is not JsonObject schema)
        {
            // true / false schemas (and anything not an object) describe any document.
            return RegoTypes.A;
        }

        if (schema["$ref"] is JsonValue refValue && refValue.TryGetValue<string>(out var reference))
        {
            if (this.definitions.TryGetValue(reference, out var cached))
            {
                return cached;
            }

            if (!this.processing.Add(reference))
            {
                return RegoTypes.A;
            }

            var resolved = this.Parse(SchemaSet.Resolve(root, reference));
            this.processing.Remove(reference);
            this.definitions[reference] = resolved;
            return resolved;
        }

        var types = TypesOf(schema);
        if (schema["anyOf"] is JsonArray anyOf)
        {
            RegoType? orType = null;
            if (types.Count > 0)
            {
                var core = (JsonObject)schema.DeepClone();
                core.Remove("anyOf");
                if (this.Parse(core) is ObjectType { Static.Count: > 0, Dynamic: null } obj)
                {
                    orType = RegoTypes.Or(orType, obj);
                }
            }

            foreach (var alternative in anyOf)
            {
                orType = RegoTypes.Or(this.Parse(alternative), orType);
            }

            return orType;
        }

        if (schema["allOf"] is JsonArray allOf)
        {
            var parts = new List<JsonObject>();
            foreach (var part in allOf)
            {
                var s = part;
                while (s is JsonObject o && o["$ref"] is JsonValue r && r.TryGetValue<string>(out var target))
                {
                    s = SchemaSet.Resolve(root, target);
                }

                if (s is JsonObject so && !(TypesOf(so).Count == 0 && so["anyOf"] is not null && Properties(so) is null && !HasItems(so)))
                {
                    parts.Add((JsonObject)so.DeepClone());
                }
            }

            if (parts.Count == 0)
            {
                return RegoTypes.A;
            }

            var merged = MergeSchemas(parts);
            if (types.Count > 0)
            {
                var mergedTypes = TypesOf(merged);
                if ((types.Contains("object") && mergedTypes.Contains("object")) || (types.Contains("array") && mergedTypes.Contains("array")))
                {
                    var self = (JsonObject)schema.DeepClone();
                    self.Remove("allOf");
                    return this.Parse(MergeSchemas([merged, self]));
                }

                if (TypesText(types) != TypesText(mergedTypes))
                {
                    throw new SchemaException("unable to merge these schemas");
                }
            }

            return this.Parse(merged);
        }

        if (types.Count > 0)
        {
            if (types.Contains("boolean"))
            {
                return RegoTypes.B;
            }

            if (types.Contains("string"))
            {
                return RegoTypes.S;
            }

            if (types.Contains("integer") || types.Contains("number"))
            {
                return RegoTypes.N;
            }

            if (types.Contains("object"))
            {
                return Properties(schema) is { } properties
                    ? RegoTypes.NewObject(properties.Select(p => new StaticProperty(p.Key, this.Parse(p.Value))), null)
                    : RegoTypes.NewObject(null, new DynamicProperty(RegoTypes.A, RegoTypes.A));
            }

            if (types.Contains("array"))
            {
                return schema["items"] switch
                {
                    JsonObject single => new ArrayType([], this.Parse(single)),
                    JsonArray { Count: > 0 } items => new ArrayType([.. items.Select(this.Parse)], null),
                    _ => new ArrayType([], RegoTypes.A),
                };
            }
        }

        // Assume types if not specified in the schema.
        if (!types.Contains("object") && Properties(schema) is not null)
        {
            return this.Parse(WithType(schema, "object"));
        }

        if (!types.Contains("array") && Properties(schema) is null && HasItems(schema))
        {
            return this.Parse(WithType(schema, "array"));
        }

        return RegoTypes.A;
    }

    private static JsonObject WithType(JsonObject schema, string type)
    {
        var copy = (JsonObject)schema.DeepClone();
        var types = TypesOf(copy);
        types.Add(type);
        copy["type"] = new JsonArray([.. types.Select(t => (JsonNode)JsonValue.Create(t))]);
        return copy;
    }

    // mergeSchemas: the allOf parts must agree on their types; object properties and array items are combined.
    private static JsonObject MergeSchemas(List<JsonObject> schemas)
    {
        for (var i = 0; i < schemas.Count; i++)
        {
            var types = TypesOf(schemas[i]);
            if (Properties(schemas[i]) is not null && !types.Contains("object"))
            {
                schemas[i] = WithType(schemas[i], "object");
            }
            else if (Properties(schemas[i]) is null && HasItems(schemas[i]) && !types.Contains("array"))
            {
                schemas[i] = WithType(schemas[i], "array");
            }
        }

        var result = schemas[0];
        for (var i = 1; i < schemas.Count; i++)
        {
            var (resultTypes, otherTypes) = (TypesOf(result), TypesOf(schemas[i]));
            if (TypesText(resultTypes) != TypesText(otherTypes))
            {
                throw new SchemaException($"unable to merge these schemas: type mismatch: [{TypesText(resultTypes)}] and [{TypesText(otherTypes)}]");
            }

            if (resultTypes.Contains("object") && Properties(result) is { } mine && Properties(schemas[i]) is { } theirs)
            {
                foreach (var (key, value) in theirs)
                {
                    if (!mine.ContainsKey(key))
                    {
                        mine[key] = value?.DeepClone();
                    }
                }
            }
            else if (resultTypes.Contains("array") && result["items"] is JsonArray { Count: > 0 } myItems && schemas[i]["items"] is JsonArray { Count: > 0 } theirItems)
            {
                for (var j = 0; j < theirItems.Count; j++)
                {
                    if (j >= myItems.Count)
                    {
                        myItems.Add(theirItems[j]?.DeepClone());
                    }

                    if (myItems[j] is JsonObject a && theirItems[j] is JsonObject b && TypesText(TypesOf(a)) != TypesText(TypesOf(b)))
                    {
                        throw new SchemaException("unable to merge these schemas");
                    }
                }
            }
        }

        return result;
    }
}
