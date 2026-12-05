// -----------------------------------------------------------------------
// <copyright file="SchemaSet.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Ported from open-policy-agent/opa at commit 7c0ba9d (tag v1.23.0), Apache-2.0: v1/ast/schema.go (SchemaSet,
// loadSchema), compileSchema in v1/ast/compile.go and v1/loader Schemas (the `--schema` file/directory layout).
// gojsonschema is replaced by JsonSchema.Net: a schema is built in the dialect its `$schema` declares and validated
// against that draft's meta-schema. JsonSchema.Net has no draft-04 dialect, so a draft-04 schema is not built; it is
// validated against the draft-04 meta-schema (Draft04MetaSchema, restated in draft-06 keywords). Only local `$ref`s
// (`#` and JSON pointers such as `#/definitions/user`) in schema positions are resolved; `$ref` inside instance data
// (`const`, `enum`, `examples`, `default`) is not a reference. Nothing is fetched over the network.
namespace OpaNet.Rego.Compiler.Types;

using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Pipeline;

/// <summary>Schemas by path (<c>ast.SchemaSet</c>), e.g. <c>schema.input</c>, referenced by <c># METADATA</c> annotations.</summary>
public sealed class SchemaSet
{
    private readonly Dictionary<string, JsonNode> schemas = new(StringComparer.Ordinal);

    /// <summary>Gets <c>schema</c>, the root of schema paths and, as upstream's <c>SchemaRootRef</c>, the path of the input schema.</summary>
    public static Ref RootRef { get; } = new([new Term(new Var("schema"))]);

    /// <summary>
    /// Loads a <c>--schema</c> path as <c>opa</c> does: a file is the input schema (<see cref="RootRef"/>); in a
    /// directory, each <c>.json</c> file is at <c>schema.&lt;relative path without extension&gt;</c>, so
    /// <c>input.json</c> is <c>schema.input</c> and <c>kube/pod.json</c> is <c>schema.kube.pod</c>.
    /// </summary>
    /// <param name="path">A schema file or a directory of schema files.</param>
    /// <returns>The validated set.</returns>
    /// <exception cref="SchemaException">A schema is not valid JSON or not a valid schema.</exception>
    public static SchemaSet Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var set = new SchemaSet();
        if (!Directory.Exists(path))
        {
            set.Add(RootRef, ParseJson(File.ReadAllText(path), path));
            return set;
        }

        foreach (var file in Directory.EnumerateFiles(path, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var rel = Path.ChangeExtension(Path.GetRelativePath(path, file), null)!;
            var parts = rel.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
            set.Add(new Ref([.. RootRef.Terms, .. parts.Select(p => new Term(new StringValue(p)))]), ParseJson(File.ReadAllText(file), file));
        }

        return set;
    }

    /// <summary>Put: stores <paramref name="schema"/> at <paramref name="path"/> without validating it, as upstream does.</summary>
    /// <param name="path">The schema path, e.g. <c>schema.input</c>.</param>
    /// <param name="schema">The raw schema.</param>
    public void Put(Ref path, JsonNode schema)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(schema);
        this.schemas[RegoText.Format(path)] = schema;
    }

    /// <summary>Validates <paramref name="schema"/> against its declared draft and stores it at <paramref name="path"/>.</summary>
    /// <param name="path">The schema path, e.g. <c>schema.input</c>.</param>
    /// <param name="schema">The raw schema.</param>
    /// <exception cref="SchemaException">The schema is invalid or has an unresolvable <c>$ref</c>.</exception>
    public void Add(Ref path, JsonNode schema)
    {
        Compile(schema);
        this.Put(path, schema);
    }

    /// <summary>Validates and stores the schema <paramref name="json"/> at <paramref name="path"/> (e.g. <c>schema.input</c>).</summary>
    /// <param name="path">The schema path in Rego syntax.</param>
    /// <param name="json">The schema document.</param>
    /// <exception cref="SchemaException">The schema is invalid.</exception>
    public void Add(string path, string json)
    {
        ArgumentNullException.ThrowIfNull(path);
        var parts = path.Split('.');
        this.Add(new Ref([new Term(new Var(parts[0])), .. parts.Skip(1).Select(p => new Term(new StringValue(p)))]), ParseJson(json, path));
    }

    /// <summary>Get: the raw schema at <paramref name="path"/>, or <see langword="null"/>.</summary>
    /// <param name="path">The schema path.</param>
    /// <returns>The schema.</returns>
    public JsonNode? Get(Ref path) => this.schemas.GetValueOrDefault(RegoText.Format(path));

    /// <summary>loadSchema: validates <paramref name="schema"/> and converts it to the type of the documents it describes.</summary>
    /// <param name="schema">The raw schema.</param>
    /// <returns>The type, e.g. <c>object&lt;user: object&lt;age: number&gt;&gt;</c>.</returns>
    /// <exception cref="SchemaException">The schema is invalid or cannot be converted; the message is upstream's.</exception>
    public static RegoType LoadType(JsonNode? schema)
    {
        Compile(schema);
        try
        {
            return new SchemaParser(schema!, DialectOf(schema!).Dialect == Dialect.Draft202012).Parse();
        }
        catch (SchemaException e)
        {
            throw new SchemaException("type checking: " + e.Message);
        }
    }

    // compileSchema: builds the schema in its declared dialect and checks it against that draft's meta-schema.
    internal static void Compile(JsonNode? schema)
    {
        if (schema is null)
        {
            throw new SchemaException("no schema as input to compile");
        }

        try
        {
            var (dialect, meta) = DialectOf(schema);
            var copy = schema.DeepClone();
            (copy as JsonObject)?.Remove("$schema");
            using var doc = JsonDocument.Parse(copy.ToJsonString());
            if (dialect is not null)
            {
                JsonSchema.Build(doc.RootElement, new BuildOptions { Dialect = dialect, SchemaRegistry = new SchemaRegistry() });
            }

            var result = meta.Evaluate(doc.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });
            if (!result.IsValid)
            {
                var first = (result.Details ?? []).Where(d => d.Errors is { Count: > 0 }).Select(d => $"{d.InstanceLocation}: {d.Errors!.Values.First()}").FirstOrDefault();
                throw new SchemaException(first ?? "schema does not match its meta-schema");
            }

            CheckRefs(schema, schema);
        }
        catch (Exception e) when (e is JsonSchemaException or SchemaException or JsonException or InvalidOperationException)
        {
            throw new SchemaException("unable to compile the schema: " + e.Message);
        }
    }

    // A local $ref: "#" or a JSON pointer into the same document.
    internal static JsonNode? Resolve(JsonNode root, string reference)
    {
        if (reference is not ("#" or ['#', '/', ..]))
        {
            throw new SchemaException($"$ref {reference} is not supported: only local refs (\"#\" or \"#/...\") are resolved");
        }

        var node = root;
        foreach (var raw in reference.Length > 1 ? reference[2..].Split('/') : [])
        {
            var token = Uri.UnescapeDataString(raw).Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
            node = node switch
            {
                JsonObject o when o.TryGetPropertyValue(token, out var child) => child,
                JsonArray a when int.TryParse(token, out var i) && i >= 0 && i < a.Count => a[i],
                _ => throw new SchemaException($"$ref {reference} cannot be resolved: no {token}"),
            };
        }

        return node;
    }

    // The dialect to build the schema in (none for draft-04) and the meta-schema it must satisfy.
    private static (Dialect? Dialect, JsonSchema Meta) DialectOf(JsonNode schema)
    {
        var declared = (schema as JsonObject)?["$schema"]?.GetValue<string>()?.TrimEnd('#');
        return declared switch
        {
            null => (Dialect.Draft07, MetaSchemas.Draft7),
            "http://json-schema.org/draft-04/schema" or "https://json-schema.org/draft-04/schema" => (null, Draft04Meta.Value),
            "http://json-schema.org/draft-06/schema" or "https://json-schema.org/draft-06/schema" => (Dialect.Draft06, MetaSchemas.Draft6),
            "http://json-schema.org/draft-07/schema" or "https://json-schema.org/draft-07/schema" => (Dialect.Draft07, MetaSchemas.Draft7),
            "https://json-schema.org/draft/2019-09/schema" => (Dialect.Draft201909, MetaSchemas.Draft201909),
            "https://json-schema.org/draft/2020-12/schema" => (Dialect.Draft202012, MetaSchemas.Draft202012),
            _ => throw new SchemaException($"unsupported $schema {declared}"),
        };
    }

    // Resolves every $ref of the schema `node` and of its subschemas: only keywords whose values are schemas are
    // walked, so literal data such as {"const": {"$ref": "x"}} is not taken for a reference.
    private static void CheckRefs(JsonNode root, JsonNode? node)
    {
        if (node is not JsonObject schema)
        {
            return;
        }

        if (schema["$ref"] is JsonValue v && v.TryGetValue<string>(out var reference))
        {
            Resolve(root, reference);
        }

        foreach (var (key, value) in schema)
        {
            switch (key, value)
            {
                case ("items" or "allOf" or "anyOf" or "oneOf" or "prefixItems", JsonArray schemas):
                    foreach (var item in schemas)
                    {
                        CheckRefs(root, item);
                    }

                    break;
                case ("properties" or "patternProperties" or "definitions" or "$defs" or "dependentSchemas" or "dependencies", JsonObject map):
                    foreach (var (_, item) in map)
                    {
                        CheckRefs(root, item);
                    }

                    break;
                case ("items" or "additionalItems" or "additionalProperties" or "contains" or "propertyNames" or "if" or "then"
                      or "else" or "not" or "unevaluatedItems" or "unevaluatedProperties" or "contentSchema", JsonObject):
                    CheckRefs(root, value);
                    break;
            }
        }
    }

    // The draft-04 meta-schema (http://json-schema.org/draft-04/schema#), restated for a draft-06 evaluator: its one
    // draft-04-only constraint, multipleOf's boolean exclusiveMinimum, becomes the numeric "exclusiveMinimum": 0.
    // Draft-04 keywords themselves (boolean exclusiveMinimum/exclusiveMaximum, which require minimum/maximum) are
    // described as data, so a draft-06 number there is rejected and a draft-04 boolean is accepted.
    private static readonly Lazy<JsonSchema> Draft04Meta = new(() =>
    {
        const string text = """
        {
          "$schema": "http://json-schema.org/draft-06/schema#",
          "$id": "https://opanet.invalid/draft-04/schema",
          "definitions": {
            "schemaArray": { "type": "array", "minItems": 1, "items": { "$ref": "#" } },
            "positiveInteger": { "type": "integer", "minimum": 0 },
            "positiveIntegerDefault0": { "allOf": [ { "$ref": "#/definitions/positiveInteger" }, { "default": 0 } ] },
            "simpleTypes": { "enum": [ "array", "boolean", "integer", "null", "number", "object", "string" ] },
            "stringArray": { "type": "array", "items": { "type": "string" }, "minItems": 1, "uniqueItems": true }
          },
          "type": "object",
          "properties": {
            "id": { "type": "string" },
            "$schema": { "type": "string" },
            "title": { "type": "string" },
            "description": { "type": "string" },
            "default": {},
            "multipleOf": { "type": "number", "exclusiveMinimum": 0 },
            "maximum": { "type": "number" },
            "exclusiveMaximum": { "type": "boolean", "default": false },
            "minimum": { "type": "number" },
            "exclusiveMinimum": { "type": "boolean", "default": false },
            "maxLength": { "$ref": "#/definitions/positiveInteger" },
            "minLength": { "$ref": "#/definitions/positiveIntegerDefault0" },
            "pattern": { "type": "string", "format": "regex" },
            "additionalItems": { "anyOf": [ { "type": "boolean" }, { "$ref": "#" } ], "default": {} },
            "items": { "anyOf": [ { "$ref": "#" }, { "$ref": "#/definitions/schemaArray" } ], "default": {} },
            "maxItems": { "$ref": "#/definitions/positiveInteger" },
            "minItems": { "$ref": "#/definitions/positiveIntegerDefault0" },
            "uniqueItems": { "type": "boolean", "default": false },
            "maxProperties": { "$ref": "#/definitions/positiveInteger" },
            "minProperties": { "$ref": "#/definitions/positiveIntegerDefault0" },
            "required": { "$ref": "#/definitions/stringArray" },
            "additionalProperties": { "anyOf": [ { "type": "boolean" }, { "$ref": "#" } ], "default": {} },
            "definitions": { "type": "object", "additionalProperties": { "$ref": "#" }, "default": {} },
            "properties": { "type": "object", "additionalProperties": { "$ref": "#" }, "default": {} },
            "patternProperties": { "type": "object", "additionalProperties": { "$ref": "#" }, "default": {} },
            "dependencies": { "type": "object", "additionalProperties": { "anyOf": [ { "$ref": "#" }, { "$ref": "#/definitions/stringArray" } ] } },
            "enum": { "type": "array", "minItems": 1, "uniqueItems": true },
            "type": {
              "anyOf": [
                { "$ref": "#/definitions/simpleTypes" },
                { "type": "array", "items": { "$ref": "#/definitions/simpleTypes" }, "minItems": 1, "uniqueItems": true }
              ]
            },
            "format": { "type": "string" },
            "allOf": { "$ref": "#/definitions/schemaArray" },
            "anyOf": { "$ref": "#/definitions/schemaArray" },
            "oneOf": { "$ref": "#/definitions/schemaArray" },
            "not": { "$ref": "#" }
          },
          "dependencies": { "exclusiveMaximum": [ "maximum" ], "exclusiveMinimum": [ "minimum" ] },
          "default": {}
        }
        """;
        using var doc = JsonDocument.Parse(text);
        return JsonSchema.Build(doc.RootElement.Clone(), new BuildOptions { Dialect = Dialect.Draft06, SchemaRegistry = new SchemaRegistry() });
    });

    private static JsonNode ParseJson(string json, string source)
    {
        try
        {
            return JsonNode.Parse(json) ?? throw new SchemaException($"{source}: schema is null");
        }
        catch (JsonException e)
        {
            throw new SchemaException($"{source}: {e.Message}");
        }
    }
}

/// <summary>A schema could not be loaded, validated or converted to a type.</summary>
/// <param name="message">The upstream-style message, e.g. <c>unable to compile the schema: ...</c>.</param>
public sealed class SchemaException(string message) : Exception(message);
