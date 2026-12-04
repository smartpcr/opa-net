// -----------------------------------------------------------------------
// <copyright file="BuiltinMetadata.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Compiler;

using System.Text.Json;

/// <summary>
/// The documentation half of the builtin catalog, read from OPA's <c>builtin_metadata.json</c>: per-builtin
/// description, argument/result names and the <c>_categories</c> index. Types are taken from <c>capabilities.json</c>.
/// </summary>
internal sealed class BuiltinMetadata
{
    private readonly Dictionary<string, Entry> entries;

    private BuiltinMetadata(Dictionary<string, Entry> entries) => this.entries = entries;

    public static BuiltinMetadata Empty { get; } = new(new Dictionary<string, Entry>(StringComparer.Ordinal));

    public int Count => this.entries.Count;

    public static BuiltinMetadata Load(Stream builtinMetadataJson)
    {
        ArgumentNullException.ThrowIfNull(builtinMetadataJson);
        using var document = ParseDocument(builtinMetadataJson, "builtin_metadata.json");
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("builtin_metadata.json: the root must be a JSON object.");
        }

        var categories = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        if (root.TryGetProperty("_categories", out var categoryIndex))
        {
            if (categoryIndex.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("builtin_metadata.json: '_categories' must be an object.");
            }

            foreach (var category in categoryIndex.EnumerateObject())
            {
                foreach (var name in StringArray(category.Value, $"_categories.{category.Name}"))
                {
                    if (!categories.TryGetValue(name, out var set))
                    {
                        categories[name] = set = new SortedSet<string>(StringComparer.Ordinal);
                    }

                    set.Add(category.Name);
                }
            }
        }

        var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
        {
            if (property.Name.StartsWith('_') || property.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var builtin = property.Value;
            var args = builtin.TryGetProperty("args", out var argsElement) && argsElement.ValueKind == JsonValueKind.Array
                ? argsElement.EnumerateArray().Select(ReadParameter).ToList()
                : [];
            var result = builtin.TryGetProperty("result", out var resultElement) && resultElement.ValueKind == JsonValueKind.Object
                ? ReadParameter(resultElement)
                : null;
            var cats = categories.TryGetValue(property.Name, out var set) ? set.ToList() : [];
            entries[property.Name] = new Entry(OptionalString(builtin, "description"), cats, args, result);
        }

        return new BuiltinMetadata(entries);
    }

    public bool TryGet(string name, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out Entry entry) =>
        this.entries.TryGetValue(name, out entry);

    internal static JsonDocument ParseDocument(Stream json, string fileName)
    {
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{fileName}: {ex.Message}", ex);
        }
    }

    internal static IEnumerable<string> StringArray(JsonElement element, string path)
    {
        if (element.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException($"{path}: expected an array of strings.");
        }

        foreach (var item in element.EnumerateArray())
        {
            yield return item.ValueKind == JsonValueKind.String
                ? item.GetString()!
                : throw new InvalidDataException($"{path}: expected an array of strings.");
        }
    }

    private static BuiltinParameter ReadParameter(JsonElement element) =>
        new(OptionalString(element, "name"), OptionalString(element, "description"));

    private static string? OptionalString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    internal sealed record Entry(string? Description, IReadOnlyList<string> Categories,
                                 IReadOnlyList<BuiltinParameter> Args, BuiltinParameter? Result);
}
