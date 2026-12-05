// -----------------------------------------------------------------------
// <copyright file="RegoTypeJson.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Ported from open-policy-agent/opa v1/types/decode.go (Unmarshal) at commit 7c0ba9d (tag v1.23.0).
namespace OpaNet.Rego.Compiler.Types;

using System.Text.Json;

/// <summary>Reads the JSON type encoding used by <c>capabilities.json</c> builtin declarations.</summary>
public static class RegoTypeJson
{
    /// <summary>Reads one type node, e.g. <c>{"type":"set","of":{"type":"any"}}</c>.</summary>
    /// <exception cref="InvalidDataException">The node is not a valid type encoding.</exception>
    public static RegoType Read(JsonElement element) => Read(element, "$");

    /// <summary>Reads a <c>{"type":"function", ...}</c> node.</summary>
    /// <exception cref="InvalidDataException">The node is not a valid function type encoding.</exception>
    public static FunctionType ReadFunction(JsonElement element) =>
        Read(element, "$") as FunctionType
        ?? throw new InvalidDataException("$: expected a type of kind 'function'.");

    private static RegoType Read(JsonElement element, string path)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"{path}: a type must be a JSON object, found {element.ValueKind}.");
        }

        var kind = element.TryGetProperty("type", out var kindElement) && kindElement.ValueKind == JsonValueKind.String
            ? kindElement.GetString()!
            : throw new InvalidDataException($"{path}: missing string property 'type'.");

        return kind switch
        {
            "null" => NullType.Instance,
            "boolean" => BooleanType.Instance,
            "number" => NumberType.Instance,
            "string" => StringType.Instance,
            "any" => ReadAny(element, path),
            "array" => new ArrayType(ReadList(element, "static", path), ReadOptional(element, "dynamic", path)),
            "set" => new SetType(ReadOptional(element, "of", path) ?? AnyType.Instance),
            "object" => ReadObject(element, path),
            "function" => new FunctionType(
                ReadList(element, "args", path),
                ReadOptional(element, "result", path),
                ReadOptional(element, "variadic", path)),
            _ => throw new InvalidDataException($"{path}: unknown type '{kind}'."),
        };
    }

    // Upstream builds the union through NewAny, which sorts the members with types.Compare.
    private static AnyType ReadAny(JsonElement element, string path)
    {
        var of = ReadList(element, "of", path);
        return of.Count == 0 ? AnyType.Instance : new AnyType(SortTypes(of));
    }

    private static ObjectType ReadObject(JsonElement element, string path)
    {
        var properties = new List<StaticProperty>();
        if (element.TryGetProperty("static", out var statics) && statics.ValueKind != JsonValueKind.Null)
        {
            var index = 0;
            foreach (var property in EnumerateArray(statics, $"{path}.static"))
            {
                var propertyPath = $"{path}.static[{index++}]";
                var key = property.ValueKind == JsonValueKind.Object
                          && property.TryGetProperty("key", out var keyElement)
                          && keyElement.ValueKind == JsonValueKind.String
                    ? keyElement.GetString()!
                    : throw new InvalidDataException($"{propertyPath}: missing string property 'key'.");
                properties.Add(new StaticProperty(key, ReadRequired(property, "value", propertyPath)));
            }
        }

        DynamicProperty? dynamic = null;
        if (element.TryGetProperty("dynamic", out var dynamicElement) && dynamicElement.ValueKind != JsonValueKind.Null)
        {
            var dynamicPath = $"{path}.dynamic";
            if (dynamicElement.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException($"{dynamicPath}: expected an object with 'key' and 'value'.");
            }

            dynamic = new DynamicProperty(
                ReadRequired(dynamicElement, "key", dynamicPath),
                ReadRequired(dynamicElement, "value", dynamicPath));
        }

        // Upstream builds the object through NewObject, which sorts the static properties by key.
        var sorted = properties.OrderBy(p => p.Key, Comparer<string>.Create(RegoTypes.CompareKeys)).ToList();
        return new ObjectType(sorted, dynamic);
    }

    private static RegoType ReadRequired(JsonElement element, string name, string path) =>
        ReadOptional(element, name, path) ?? throw new InvalidDataException($"{path}: missing property '{name}'.");

    private static RegoType? ReadOptional(JsonElement element, string name, string path) =>
        element.TryGetProperty(name, out var child) && child.ValueKind != JsonValueKind.Null
            ? Read(child, $"{path}.{name}")
            : null;

    private static IReadOnlyList<RegoType> ReadList(JsonElement element, string name, string path)
    {
        if (!element.TryGetProperty(name, out var child) || child.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        var listPath = $"{path}.{name}";
        var index = 0;
        return EnumerateArray(child, listPath).Select(item => Read(item, $"{listPath}[{index++}]")).ToList();
    }

    private static JsonElement.ArrayEnumerator EnumerateArray(JsonElement element, string path) =>
        element.ValueKind == JsonValueKind.Array
            ? element.EnumerateArray()
            : throw new InvalidDataException($"{path}: expected an array, found {element.ValueKind}.");

    private static List<RegoType> SortTypes(IEnumerable<RegoType> types) =>
        types.OrderBy(t => t, Comparer<RegoType>.Create(RegoTypes.Compare)).ToList();
}
