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
        this.compiledFileVersions ??= this.FileRegoVersions
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => (GlobToRegex(p.Key.TrimStart('/')), p.Value))
            .ToArray();
        foreach (var (glob, version) in this.compiledFileVersions)
        {
            if (glob.IsMatch(normalized))
            {
                return version;
            }
        }

        return this.RegoVersion;
    }

    /// <summary>Parses a <c>.manifest</c> file and validates its roots and versions.</summary>
    /// <exception cref="RegoBundleException">The manifest is not valid JSON, has a wrong field type, an unsupported version or overlapping roots.</exception>
    internal static BundleManifest Parse(ReadOnlyMemory<byte> utf8)
    {
        try
        {
            using var document = JsonDocument.Parse(utf8);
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

    /// <summary>Rejects unsupported versions and overlapping roots (upstream <c>Manifest.validateAndInjectDefaults</c>).</summary>
    internal void Validate()
    {
        if (this.RegoVersion is { } version && !Enum.IsDefined(version))
        {
            throw new RegoBundleException($"bundle .manifest rego_version {(int)version} is not supported; use 1 or 2");
        }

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

    // gobwas/glob with '/' as separator: * and ? never cross '/', ** does; {a,b} alternates; [..] is a class.
    private static Regex GlobToRegex(string glob)
    {
        var pattern = new StringBuilder("^");
        for (var i = 0; i < glob.Length; i++)
        {
            var c = glob[i];
            switch (c)
            {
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
                    pattern.Append("(?:");
                    break;
                case '}':
                    pattern.Append(')');
                    break;
                case ',':
                    pattern.Append('|');
                    break;
                case '[':
                    var end = glob.IndexOf(']', i + 1);
                    if (end < 0)
                    {
                        goto default;
                    }

                    var body = glob[(i + 1)..end];
                    pattern.Append('[').Append(body.StartsWith('!') ? "^" + body[1..] : body).Append(']');
                    i = end;
                    break;
                default:
                    pattern.Append(Regex.Escape(c.ToString()));
                    break;
            }
        }

        return new Regex(pattern.Append('$').ToString(), RegexOptions.CultureInvariant);
    }

    private static RegoVersion ToVersion(JsonElement element, string field) =>
        element.TryGetInt32(out var value) && Enum.IsDefined((RegoVersion)value)
            ? (RegoVersion)value
            : throw new RegoBundleException($"bundle .manifest {field} {element.GetRawText()} is not supported; use 1 or 2");
}
