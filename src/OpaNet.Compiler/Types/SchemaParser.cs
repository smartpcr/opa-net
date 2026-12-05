// -----------------------------------------------------------------------
// <copyright file="SchemaParser.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Ported from open-policy-agent/opa at commit 7c0ba9d (tag v1.23.0), Apache-2.0: v1/ast/compile.go (schemaParser,
// mergeSchemas). Upstream walks gojsonschema's compiled SubSchema; this port walks the raw schema JSON and resolves
// local `$ref`s itself. A `$ref` met again while its definition is still being parsed becomes a RecursiveType that
// points back at the definition's type once it is complete, as upstream's cachedDef/types.Recursive does. Upstream
// reads tuples only from draft-04..07 `items` arrays (gojsonschema has no later drafts); for a draft 2020-12 schema
// this port reads `prefixItems` as the tuple and `items` as the type of the remaining elements (`false`: none).
namespace OpaNet.Rego.Compiler.Types;

using System.Text.Json.Nodes;

/// <summary>Converts a JSON schema to the type of the documents it describes (<c>schemaParser</c>).</summary>
/// <param name="root">The schema document, against which <c>$ref</c>s resolve.</param>
/// <param name="prefixItems">Whether tuples are <c>prefixItems</c> (draft 2020-12) rather than an <c>items</c> array.</param>
internal sealed class SchemaParser(JsonNode root, bool prefixItems = false)
{
    private readonly Dictionary<string, CachedDefinition> definitions = new(StringComparer.Ordinal);

    private string TupleKeyword => prefixItems ? "prefixItems" : "items";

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

    private bool HasItems(JsonObject schema) =>
        schema["items"] is JsonObject or JsonArray { Count: > 0 } || (prefixItems && schema["prefixItems"] is JsonArray { Count: > 0 });

    private RegoType? Parse(JsonNode? node)
    {
        if (node is not JsonObject schema)
        {
            // true / false schemas (and anything not an object) describe any document.
            return RegoTypes.A;
        }

        if (schema["$ref"] is JsonValue refValue && refValue.TryGetValue<string>(out var reference))
        {
            if (this.definitions.TryGetValue(reference, out var existing))
            {
                return existing.Processing ? existing.Recursive ??= new RecursiveType(reference, null) : existing.Type;
            }

            var definition = new CachedDefinition();
            this.definitions[reference] = definition;
            try
            {
                definition.Type = this.Parse(SchemaSet.Resolve(root, reference));
            }
            finally
            {
                definition.Processing = false;
            }

            if (definition.Recursive is not null)
            {
                definition.Recursive.Type = definition.Type;
            }

            return definition.Type;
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

                if (s is JsonObject so && !(TypesOf(so).Count == 0 && so["anyOf"] is not null && Properties(so) is null && !this.HasItems(so)))
                {
                    parts.Add((JsonObject)so.DeepClone());
                }
            }

            if (parts.Count == 0)
            {
                return RegoTypes.A;
            }

            var merged = this.MergeSchemas(parts);
            if (types.Count > 0)
            {
                var mergedTypes = TypesOf(merged);
                if ((types.Contains("object") && mergedTypes.Contains("object")) || (types.Contains("array") && mergedTypes.Contains("array")))
                {
                    var self = (JsonObject)schema.DeepClone();
                    self.Remove("allOf");
                    return this.Parse(this.MergeSchemas([merged, self]));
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

            if (types.Contains("array") && prefixItems)
            {
                var tuple = schema["prefixItems"] is JsonArray prefix ? prefix.Select(this.Parse).ToList() : [];
                var rest = schema["items"] switch
                {
                    JsonValue v when v.TryGetValue<bool>(out var allowed) => allowed ? RegoTypes.A : null,
                    JsonObject single => this.Parse(single),
                    _ => RegoTypes.A,
                };
                return new ArrayType(tuple, rest);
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

        if (!types.Contains("array") && Properties(schema) is null && this.HasItems(schema))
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
    private JsonObject MergeSchemas(List<JsonObject> schemas)
    {
        for (var i = 0; i < schemas.Count; i++)
        {
            var types = TypesOf(schemas[i]);
            if (Properties(schemas[i]) is not null && !types.Contains("object"))
            {
                schemas[i] = WithType(schemas[i], "object");
            }
            else if (Properties(schemas[i]) is null && this.HasItems(schemas[i]) && !types.Contains("array"))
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
            else if (resultTypes.Contains("array") && result[this.TupleKeyword] is JsonArray { Count: > 0 } myItems && schemas[i][this.TupleKeyword] is JsonArray { Count: > 0 } theirItems)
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
    // cachedDef: a definition being parsed (Processing) hands out one RecursiveType to the $refs that reach it again.
    private sealed class CachedDefinition
    {
        public RegoType? Type { get; set; }

        public RecursiveType? Recursive { get; set; }

        public bool Processing { get; set; } = true;
    }
}
