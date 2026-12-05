// -----------------------------------------------------------------------
// <copyright file="BundleManifest.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Bundles;

using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OpaNet.Rego.Runtime;

/// <summary>
/// A bundle's <c>.manifest</c> (architecture.md 3.5): <c>revision</c>, <c>roots</c>, <c>rego_version</c>,
/// <c>file_rego_versions</c> and <c>metadata</c>. Other upstream fields (<c>wasm</c>, signing) are ignored.
/// </summary>
public sealed class BundleManifest
{
    private IReadOnlyList<(Regex Glob, RegoVersion Version)>? compiledFileVersions;

    /// <summary>Gets the revision string.</summary>
    public string Revision { get; init; } = string.Empty;

    /// <summary>
    /// Gets the data paths the bundle owns, slash separated without a leading slash (e.g. <c>authz</c>); the default
    /// single empty root owns all of <c>data</c>.
    /// </summary>
    public IReadOnlyList<string> Roots { get; init; } = [string.Empty];

    /// <summary>Gets the bundle-wide Rego version, or <see langword="null"/> when the manifest does not set one.</summary>
    public RegoVersion? RegoVersion { get; init; }

    /// <summary>Gets per-file Rego versions keyed by a glob over bundle paths (e.g. <c>v2/*.rego</c>); they win over <see cref="RegoVersion"/>.</summary>
    public IReadOnlyDictionary<string, RegoVersion> FileRegoVersions { get; init; } = new Dictionary<string, RegoVersion>();

    /// <summary>Gets the free-form metadata object.</summary>
    public RegoObject Metadata { get; init; } = RegoObject.Empty;

    /// <summary>
    /// Gets the version the manifest assigns to <paramref name="path"/>: the first matching
    /// <see cref="FileRegoVersions"/> glob in ordinal pattern order, else <see cref="RegoVersion"/> (C-3).
    /// </summary>
    /// <param name="path">The bundle-relative module path.</param>
    /// <returns>The version, or <see langword="null"/> when the manifest does not decide it.</returns>
    public RegoVersion? RegoVersionFor(string path)
    {
        var normalized = BundlePaths.Normalize(path);
        foreach (var (glob, version) in this.CompileFileVersions())
        {
            if (glob.IsMatch(normalized))
            {
                return version;
            }
        }

        return this.RegoVersion;
    }

    /// <summary>Escapes glob metacharacters so <paramref name="path"/> matches only itself as a <see cref="FileRegoVersions"/> key.</summary>
    /// <param name="path">A bundle-relative path.</param>
    /// <returns>The literal glob.</returns>
    public static string EscapeGlob(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var escaped = new StringBuilder(path.Length);
        foreach (var c in path)
        {
            if (c is '*' or '?' or '[' or ']' or '{' or '}' or ',' or '\\')
            {
                escaped.Append('\\');
            }

            escaped.Append(c);
        }

        return escaped.ToString();
    }

    /// <summary>
    /// Returns a copy whose <see cref="FileRegoVersions"/> also pins each given path the manifest does not already
    /// decide, so the versions survive a write and a read with any engine default.
    /// </summary>
    internal BundleManifest WithPinnedVersions(IEnumerable<(string Path, RegoVersion Version)> modules)
    {
        var pins = modules.Where(m => this.RegoVersionFor(m.Path) is null).ToArray();
        if (pins.Length == 0)
        {
            return this;
        }

        var files = new Dictionary<string, RegoVersion>(this.FileRegoVersions, StringComparer.Ordinal);
        foreach (var (path, version) in pins)
        {
            files[EscapeGlob(BundlePaths.Normalize(path))] = version;
        }

        return new BundleManifest
        {
            Revision = this.Revision,
            Roots = this.Roots,
            RegoVersion = this.RegoVersion,
            FileRegoVersions = files,
            Metadata = this.Metadata,
        };
    }

    /// <summary>Parses a <c>.manifest</c> file and validates its roots and versions.</summary>
    /// <exception cref="RegoBundleException">
    /// The manifest is not valid JSON, repeats a property name in any object, has a wrong field type, an unsupported
    /// version or overlapping roots.
    /// </exception>
    internal static BundleManifest Parse(ReadOnlyMemory<byte> utf8)
    {
        try
        {
            // Duplicate keys (e.g. one glob mapped to two versions) are ambiguous, so reject them as invalid JSON.
            using var document = JsonDocument.Parse(utf8, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new RegoBundleException("bundle .manifest must be a JSON object");
            }

            var manifest = new BundleManifest
            {
                Revision = root.TryGetProperty("revision", out var revision) ? revision.GetString() ?? string.Empty : string.Empty,
                Roots = root.TryGetProperty("roots", out var roots)
                    ? [.. roots.EnumerateArray().Select(r => (r.GetString() ?? string.Empty).Trim('/'))]
                    : [string.Empty],
                RegoVersion = root.TryGetProperty("rego_version", out var version) ? ToVersion(version, "rego_version") : null,
                FileRegoVersions = root.TryGetProperty("file_rego_versions", out var files)
                    ? files.EnumerateObject().ToDictionary(
                        p => p.Name, p => ToVersion(p.Value, $"file_rego_versions[{p.Name}]"), StringComparer.Ordinal)
                    : new Dictionary<string, RegoVersion>(),
                Metadata = !root.TryGetProperty("metadata", out var metadata) ? RegoObject.Empty
                    : RegoValue.FromJson(metadata) as RegoObject ?? throw new RegoBundleException("bundle .manifest metadata must be an object"),
            };

            manifest.Validate();
            return manifest;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw new RegoBundleException($"bundle .manifest is invalid: {ex.Message}", ex);
        }
    }

    /// <summary>Writes the manifest as compact JSON with keys in sorted order.</summary>
    internal byte[] ToJson()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            if (this.FileRegoVersions.Count > 0)
            {
                writer.WriteStartObject("file_rego_versions");
                foreach (var (glob, version) in this.FileRegoVersions.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    writer.WriteNumber(glob, (int)version);
                }

                writer.WriteEndObject();
            }

            if (this.Metadata.Count > 0)
            {
                writer.WritePropertyName("metadata");
                RegoJson.Write(writer, this.Metadata);
            }

            if (this.RegoVersion is { } regoVersion)
            {
                writer.WriteNumber("rego_version", (int)regoVersion);
            }

            writer.WriteString("revision", this.Revision);
            writer.WriteStartArray("roots");
            foreach (var root in this.Roots)
            {
                writer.WriteStringValue(root);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// Rejects unsupported versions, malformed <c>file_rego_versions</c> globs and overlapping roots
    /// (upstream <c>Manifest.validateAndInjectDefaults</c>).
    /// </summary>
    internal void Validate()
    {
        if (this.RegoVersion is { } version && !Enum.IsDefined(version))
        {
            throw new RegoBundleException($"bundle .manifest rego_version {(int)version} is not supported; use 1 or 2");
        }

        _ = this.CompileFileVersions();

        var segments = this.Roots.Select(r => BundlePaths.Segments(r.Trim('/'))).ToArray();
        for (var i = 0; i < segments.Length; i++)
        {
            for (var j = i + 1; j < segments.Length; j++)
            {
                if (BundlePaths.IsPrefix(segments[i], segments[j]) || BundlePaths.IsPrefix(segments[j], segments[i]))
                {
                    throw new RegoBundleException($"manifest has overlapped roots: '{this.Roots[i]}' and '{this.Roots[j]}'");
                }
            }
        }
    }

    private IReadOnlyList<(Regex Glob, RegoVersion Version)> CompileFileVersions() =>
        this.compiledFileVersions ??= this.FileRegoVersions
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => (GlobToRegex(p.Key), p.Value))
            .ToArray();

    // gobwas/glob with '/' as separator: * and ? never cross '/', ** does; {a,b} alternates (',' is literal outside
    // braces); [..] and [!..] are classes; '\' escapes the next character. The whole path must match.
    private static Regex GlobToRegex(string key)
    {
        var glob = key.TrimStart('/');
        var pattern = new StringBuilder("^(?:");
        var depth = 0;
        for (var i = 0; i < glob.Length; i++)
        {
            var c = glob[i];
            switch (c)
            {
                case '\\' when i + 1 < glob.Length:
                    pattern.Append(Regex.Escape(glob[++i].ToString()));
                    break;
                case '\\':
                    throw InvalidGlob(key, "it ends with an unescaped '\\'");
                case '*' when i + 1 < glob.Length && glob[i + 1] == '*':
                    pattern.Append(".*");
                    i++;
                    break;
                case '*':
                    pattern.Append("[^/]*");
                    break;
                case '?':
                    pattern.Append("[^/]");
                    break;
                case '{':
                    depth++;
                    pattern.Append("(?:");
                    break;
                case '}' when depth > 0:
                    depth--;
                    pattern.Append(')');
                    break;
                case '}':
                    throw InvalidGlob(key, "it has an unmatched '}'");
                case ',' when depth > 0:
                    pattern.Append('|');
                    break;
                case '[':
                    var end = glob.IndexOf(']', i + 1);
                    if (end <= i + 1)
                    {
                        throw InvalidGlob(key, "it has an unterminated or empty '[' class");
                    }

                    var body = glob[(i + 1)..end];
                    var negated = body.StartsWith('!');
                    pattern.Append(negated ? "[^" : "[");
                    foreach (var member in negated ? body[1..] : body)
                    {
                        pattern.Append(member == '-' ? "-" : Regex.Escape(member.ToString()).Replace("]", "\\]", StringComparison.Ordinal));
                    }

                    pattern.Append(']');
                    i = end;
                    break;
                default:
                    pattern.Append(Regex.Escape(c.ToString()));
                    break;
            }
        }

        if (depth != 0)
        {
            throw InvalidGlob(key, "it has an unmatched '{'");
        }

        try
        {
            return new Regex(pattern.Append(")$").ToString(), RegexOptions.CultureInvariant);
        }
        catch (ArgumentException ex)
        {
            throw new RegoBundleException($"bundle .manifest file_rego_versions glob '{key}' is invalid: {ex.Message}", ex);
        }
    }

    private static RegoBundleException InvalidGlob(string key, string reason) =>
        new($"bundle .manifest file_rego_versions glob '{key}' is invalid: {reason}");

    private static RegoVersion ToVersion(JsonElement element, string field) =>
        element.TryGetInt32(out var value) && Enum.IsDefined((RegoVersion)value)
            ? (RegoVersion)value
            : throw new RegoBundleException($"bundle .manifest {field} {element.GetRawText()} is not supported; use 1 or 2");
}