// -----------------------------------------------------------------------
// <copyright file="EvalRequest.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer.Eval;

using System.Text.Json;
using OpaNet.Rego.Runtime;

/// <summary>
/// A parsed <c>POST /api/v1/eval</c> body (architecture.md 4.5): <c>{ workspaceId?, modules?: [{path,text}],
/// data?: object, input?: any, query: string, regoVersion?: 1 | 2, trace?: "off" | "notes" | "full", timeoutMs?: int }</c>.
/// </summary>
/// <param name="WorkspaceId">The workspace whose saved <c>.rego</c> files are compiled, if any.</param>
/// <param name="Modules">Unsaved buffers, keyed by <see cref="CanonicalModulePath"/>; one with the path of a saved file replaces it.</param>
/// <param name="Data">The base document, an object; <see langword="null"/> when absent.</param>
/// <param name="Input">The input value; <see langword="null"/> when absent (a JSON <c>null</c> is <see cref="RegoNull"/>).</param>
/// <param name="Query">The query text.</param>
/// <param name="RegoVersion">The baseline Rego version (default V2).</param>
/// <param name="Trace">The trace level (default off).</param>
/// <param name="TimeoutMs">The requested timeout, or <see langword="null"/> for the configured default.</param>
internal sealed record EvalRequest(
    string? WorkspaceId,
    IReadOnlyList<(string Path, string Text)> Modules,
    JsonDocument? Data,
    RegoValue? Input,
    string Query,
    RegoVersion RegoVersion,
    TraceLevel Trace,
    int? TimeoutMs) : IDisposable
{
    /// <summary>The deepest JSON nesting accepted anywhere in the body; deeper bodies are <c>400 opanet_invalid_request</c>.</summary>
    public const int MaxJsonDepth = 256;

    private static readonly JsonDocumentOptions JsonOptions = new() { MaxDepth = MaxJsonDepth };

    /// <summary>
    /// Returns the module name of an unsaved buffer: the workspace-normalized path when <paramref name="path"/> is a
    /// valid workspace path (so <c>./p.rego</c> and <c>p.rego</c> are the same buffer and overlay the same saved file),
    /// otherwise <paramref name="path"/> unchanged, because unsaved buffers are never written.
    /// </summary>
    /// <param name="path">The raw path.</param>
    /// <returns>The canonical module name.</returns>
    public static string CanonicalModulePath(string path)
    {
        try
        {
            return WorkspacePaths.NormalizeFilePath(path);
        }
        catch (WorkspacePathException)
        {
            return path;
        }
    }

    /// <summary>Parses and validates a request body.</summary>
    /// <param name="body">The UTF-8 JSON body.</param>
    /// <returns>The request.</returns>
    /// <exception cref="EvalRequestException">The body is malformed or a field is invalid.</exception>
    public static EvalRequest Parse(ReadOnlyMemory<byte> body)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw Invalid($"The request body is not valid JSON: {ex.Message}");
        }

        using (document)
        {
            try
            {
                return Parse(document.RootElement);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                // JsonDocument accepts a lone-surrogate escape ("\ud800") but GetString throws InvalidOperationException
                // on it, and RegoJson maps it to JsonException for 'input' (FUZ-004, FUZ-006).
                throw Invalid($"The request body is not valid JSON: {ex.Message}");
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this.Data?.Dispose();

    private static EvalRequest Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw Invalid("The request body must be a JSON object.");
        }

        var query = root.TryGetProperty("query", out var q) && q.ValueKind == JsonValueKind.String ? q.GetString() : null;
        if (string.IsNullOrWhiteSpace(query))
        {
            throw Invalid("'query' is required and must be a non-empty string.");
        }

        JsonDocument? data = null;
        if (root.TryGetProperty("data", out var d) && d.ValueKind != JsonValueKind.Null)
        {
            if (d.ValueKind != JsonValueKind.Object)
            {
                throw Invalid("'data' must be a JSON object.");
            }

            // Same limit as the outer parse: a nested value is always shallower than the body that held it.
            data = JsonDocument.Parse(d.GetRawText(), JsonOptions);
        }

        return new EvalRequest(
            OptionalString(root, "workspaceId"),
            ParseModules(root),
            data,
            root.TryGetProperty("input", out var input) ? RegoValue.FromJson(input) : null,
            query,
            ParseRegoVersion(root),
            ParseTrace(root),
            ParseTimeout(root));
    }

    private static string? OptionalString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : throw Invalid($"'{name}' must be a string.");
    }

    private static List<(string Path, string Text)> ParseModules(JsonElement root)
    {
        var modules = new List<(string Path, string Text)>();
        if (!root.TryGetProperty("modules", out var array) || array.ValueKind == JsonValueKind.Null)
        {
            return modules;
        }

        if (array.ValueKind != JsonValueKind.Array)
        {
            throw Invalid("'modules' must be an array of { path, text }.");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var module in array.EnumerateArray())
        {
            if (module.ValueKind != JsonValueKind.Object
                || !module.TryGetProperty("path", out var path) || path.ValueKind != JsonValueKind.String
                || !module.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(path.GetString()))
            {
                throw Invalid("Each entry of 'modules' must be { path: string, text: string } with a non-empty path.");
            }

            var canonical = CanonicalModulePath(path.GetString()!);
            if (!seen.Add(canonical))
            {
                throw Invalid($"'modules' names '{canonical}' more than once (as '{path.GetString()}').");
            }

            modules.Add((canonical, text.GetString()!));
        }

        return modules;
    }

    private static RegoVersion ParseRegoVersion(JsonElement root)
    {
        if (!root.TryGetProperty("regoVersion", out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return RegoVersion.V2;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var version))
        {
            throw Invalid("'regoVersion' must be 1 or 2.");
        }

        return version switch
        {
            1 => RegoVersion.V1,
            2 => RegoVersion.V2,
            _ => throw new EvalRequestException(
                ApiResults.InvalidRegoVersionCode,
                $"Rego version {version} is not supported; use 1 or 2."),
        };
    }

    private static TraceLevel ParseTrace(JsonElement root) => OptionalString(root, "trace") switch
    {
        null or "off" => TraceLevel.Off,
        "notes" => TraceLevel.Notes,
        "full" => TraceLevel.Full,
        var other => throw Invalid($"'trace' must be \"off\", \"notes\" or \"full\", not \"{other}\"."),
    };

    private static int? ParseTimeout(JsonElement root)
    {
        if (!root.TryGetProperty("timeoutMs", out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var ms) || ms <= 0)
        {
            throw Invalid("'timeoutMs' must be a positive integer.");
        }

        return (int)Math.Min(ms, int.MaxValue);
    }

    private static EvalRequestException Invalid(string message) => new(ApiResults.InvalidRequestCode, message);
}

/// <summary>An eval request that cannot be run: <c>400</c> with <see cref="Code"/>.</summary>
/// <param name="code">The catalog code.</param>
/// <param name="message">Why the request was refused.</param>
internal sealed class EvalRequestException(string code, string message) : Exception(message)
{
    /// <summary>Gets the catalog code.</summary>
    public string Code { get; } = code;
}
