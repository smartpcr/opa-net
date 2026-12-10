// -----------------------------------------------------------------------
// <copyright file="JsonPatch.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Support;

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Bdd.Suite.Model;

/// <summary>
/// Applies RFC 6902 JSON Patch operations (<c>add</c>, <c>remove</c>, <c>replace</c>, <c>move</c>, <c>copy</c>,
/// <c>test</c>) with <see cref="System.Text.Json"/> nodes, in order, to a copy of the document (<c>fixture.patchJson</c>).
/// Paths are RFC 6901 JSON Pointers. The first operation that cannot apply stops the patch with a
/// <see cref="JsonPatchException"/> naming its index; the input document is never changed.
/// </summary>
public static class JsonPatch
{
    /// <summary>Applies <paramref name="operations"/> to a copy of <paramref name="document"/>.</summary>
    /// <param name="document">The document; <see langword="null"/> is JSON <c>null</c>.</param>
    /// <param name="operations">The operations as suite values: maps of <c>op</c>, <c>path</c> and <c>value</c> or <c>from</c>.</param>
    /// <returns>The patched document.</returns>
    /// <exception cref="JsonPatchException">An operation is malformed, its target is missing, or a <c>test</c> failed.</exception>
    public static JsonNode? Apply(JsonNode? document, IReadOnlyList<object?> operations)
    {
        ArgumentNullException.ThrowIfNull(operations);
        var root = document?.DeepClone();
        for (var i = 0; i < operations.Count; i++)
        {
            if (operations[i] is not OrderedMap operation)
            {
                throw new JsonPatchException($"patch[{i}] must be an object {{ op, path, value | from }}");
            }

            var op = operation.Value("op") as string ?? throw new JsonPatchException($"patch[{i}]: 'op' must be a string");
            var path = operation.Value("path") as string ?? throw new JsonPatchException($"patch[{i}] ({op}): 'path' must be a string");
            try
            {
                root = ApplyOne(root, op, path, operation);
            }
            catch (JsonPatchException ex)
            {
                throw new JsonPatchException($"patch[{i}] ({op} {path}): {ex.Message}");
            }
        }

        return root;
    }

    private static JsonNode? ApplyOne(JsonNode? root, string op, string path, OrderedMap operation)
    {
        string[] takes = op switch
        {
            "add" or "replace" or "test" => ["value"],
            "move" or "copy" => ["from"],
            "remove" => [],
            _ => throw new JsonPatchException("op must be one of add, remove, replace, move, copy, test"),
        };
        // RFC 6902 section 4: members other than those an operation defines are ignored, not an error.
        if (takes.Length > 0 && !operation.Has(takes[0]))
        {
            throw new JsonPatchException($"'{takes[0]}' is required");
        }

        var target = Parse(path);
        switch (op)
        {
            case "add":
                return Add(root, target, Node(operation.Value("value")));
            case "remove":
                return Remove(root, target);
            case "replace":
                return Replace(root, target, Node(operation.Value("value")));
            case "test":
                var actual = Get(root, target);
                var expected = Node(operation.Value("value"));
                return JsonNode.DeepEquals(actual, expected)
                    ? root
                    : throw new JsonPatchException($"test failed: the value is {Text(actual)}, expected {Text(expected)}");
            default:
                var fromPath = operation.Value("from") as string ?? throw new JsonPatchException("'from' must be a string");
                var from = Parse(fromPath);
                var value = Get(root, from)?.DeepClone();
                if (op == "move")
                {
                    if (target.Length > from.Length && target.AsSpan(0, from.Length).SequenceEqual(from))
                    {
                        throw new JsonPatchException($"cannot move '{fromPath}' into its own child");
                    }

                    if (target.SequenceEqual(from))
                    {
                        return root;
                    }

                    root = Remove(root, from);
                }

                return Add(root, target, value);
        }
    }

    private static string[] Parse(string pointer)
    {
        if (pointer.Length == 0)
        {
            return [];
        }

        if (pointer[0] != '/')
        {
            throw new JsonPatchException($"'{pointer}' is not a JSON Pointer: it must be empty or start with '/'");
        }

        return [.. pointer[1..].Split('/').Select(t => Unescape(pointer, t))];
    }

    // RFC 6901 section 3: '~' is only valid as "~0" ('~') or "~1" ('/'); anything else is malformed.
    private static string Unescape(string pointer, string token)
    {
        if (!token.Contains('~', StringComparison.Ordinal))
        {
            return token;
        }

        var decoded = new StringBuilder(token.Length);
        for (var i = 0; i < token.Length; i++)
        {
            if (token[i] != '~')
            {
                decoded.Append(token[i]);
                continue;
            }

            decoded.Append(i + 1 < token.Length ? token[++i] switch
            {
                '0' => '~',
                '1' => '/',
                _ => throw new JsonPatchException($"'{pointer}' is not a JSON Pointer: '~' must be followed by 0 or 1"),
            } : throw new JsonPatchException($"'{pointer}' is not a JSON Pointer: '~' must be followed by 0 or 1"));
        }

        return decoded.ToString();
    }

    private static JsonNode? Get(JsonNode? root, string[] tokens)
    {
        var current = root;
        for (var i = 0; i < tokens.Length; i++)
        {
            current = current switch
            {
                JsonObject obj when obj.TryGetPropertyValue(tokens[i], out var child) => child,
                JsonArray array when Index(tokens[i], array.Count, allowEnd: false) is { } index => array[index],
                _ => throw new JsonPatchException($"'{Pointer(tokens, i + 1)}' does not exist"),
            };
        }

        return current;
    }

    private static JsonNode? Replace(JsonNode? root, string[] tokens, JsonNode? value)
    {
        Get(root, tokens);
        if (tokens.Length == 0)
        {
            return value;
        }

        switch (Get(root, tokens[..^1]))
        {
            case JsonObject obj:
                obj[tokens[^1]] = value;
                break;
            case JsonArray array:
                array[Index(tokens[^1], array.Count, allowEnd: false)!.Value] = value;
                break;
        }

        return root;
    }

    private static JsonNode? Add(JsonNode? root, string[] tokens, JsonNode? value)
    {
        if (tokens.Length == 0)
        {
            return value;
        }

        var parent = Get(root, tokens[..^1]);
        var last = tokens[^1];
        switch (parent)
        {
            case JsonObject obj:
                obj[last] = value;
                break;
            case JsonArray array:
                var index = Index(last, array.Count, allowEnd: true)
                    ?? throw new JsonPatchException($"'{last}' is not an index of the array at '{Pointer(tokens, tokens.Length - 1)}' (0..{array.Count} or -)");
                array.Insert(index, value);
                break;
            default:
                throw new JsonPatchException($"'{Pointer(tokens, tokens.Length - 1)}' is not an object or array");
        }

        return root;
    }

    private static JsonNode? Remove(JsonNode? root, string[] tokens)
    {
        if (tokens.Length == 0)
        {
            throw new JsonPatchException("cannot remove the whole document");
        }

        Get(root, tokens);
        switch (Get(root, tokens[..^1]))
        {
            case JsonObject obj:
                obj.Remove(tokens[^1]);
                break;
            case JsonArray array:
                array.RemoveAt(Index(tokens[^1], array.Count, allowEnd: false)!.Value);
                break;
        }

        return root;
    }

    // An array index: "-" (the end, for add only) or a decimal without leading zeros below the bound.
    private static int? Index(string token, int count, bool allowEnd)
    {
        if (token == "-")
        {
            return allowEnd ? count : null;
        }

        if (token.Length == 0 || (token.Length > 1 && token[0] == '0') || !token.All(char.IsAsciiDigit) ||
            !int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
        {
            return null;
        }

        return index < count || (allowEnd && index == count) ? index : null;
    }

    private static string Pointer(string[] tokens, int length) =>
        string.Concat(tokens.Take(length).Select(t => "/" + t.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal)));

    private static JsonNode? Node(object? value) => JsonNode.Parse(JsonText.Write(value, "fixture.patchJson.patch.value"));

    private static string Text(JsonNode? node) => node?.ToJsonString() ?? "null";
}

/// <summary>A JSON Patch operation that could not apply; the message names the operation's index.</summary>
public sealed class JsonPatchException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="JsonPatchException"/> class.</summary>
    /// <param name="message">The message.</param>
    public JsonPatchException(string message)
        : base(message)
    {
    }
}
