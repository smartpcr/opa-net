// -----------------------------------------------------------------------
// <copyright file="BundleReader.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Bundles;

using System.Text.Json;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Runtime;
using OpaNet.Rego.Syntax;

/// <summary>
/// Reads a bundle from an <see cref="IBundleSource"/> (architecture.md 2.5): parses <c>.manifest</c>, parses each
/// <c>.rego</c> file at its effective version (C-3), merges every <c>data.json</c> / <c>data.yaml</c> / <c>data.yml</c>
/// at its directory path, and checks data and packages against the manifest roots. Other files are ignored.
/// </summary>
public static class BundleReader
{
    /// <summary>The manifest file name.</summary>
    public const string ManifestFileName = ".manifest";

    /// <summary>Reads a bundle.</summary>
    /// <param name="source">The bundle files.</param>
    /// <param name="defaultVersion">The engine default, used for modules the manifest does not version (default V2, D1).</param>
    /// <returns>The bundle.</returns>
    /// <exception cref="RegoBundleException">The manifest, a data file or a path is invalid, or data or a package lies outside the manifest roots.</exception>
    /// <exception cref="RegoCompileException">A module has syntax errors; every module's errors are reported.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="defaultVersion"/> is not a defined <see cref="RegoVersion"/>.</exception>
    public static Bundle Read(IBundleSource source, RegoVersion defaultVersion = RegoVersion.V2)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!Enum.IsDefined(defaultVersion))
        {
            throw new ArgumentOutOfRangeException(nameof(defaultVersion), defaultVersion, "opanet_invalid_rego_version: use RegoVersion.V1 or RegoVersion.V2.");
        }

        var files = new SortedDictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal);
        foreach (var entry in source.Enumerate())
        {
            var path = BundlePaths.Normalize(entry.Path);
            if (!files.TryAdd(path, entry.Content))
            {
                throw new RegoBundleException($"bundle has more than one file at '{path}'");
            }
        }

        var manifest = files.Remove(ManifestFileName, out var manifestBytes)
            ? BundleManifest.Parse(manifestBytes)
            : new BundleManifest();

        var modules = new List<BundleModule>();
        var errors = new List<Diagnostic>();
        var data = RegoObject.Empty;
        foreach (var (path, content) in files)
        {
            var slash = path.LastIndexOf('/');
            var directory = slash < 0 ? string.Empty : path[..slash];
            switch (path[(slash + 1)..])
            {
                case var name when name.EndsWith(".rego", StringComparison.Ordinal):
                    var baseline = manifest.RegoVersionFor(path) ?? defaultVersion;
                    var tree = Parser.Instance.Parse(SourceText.From(BundleModule.Decode(content.Span), path), new ParserOptions(baseline));
                    var (module, diagnostics) = AstLowerer.Lower(tree);
                    var moduleErrors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
                    errors.AddRange(moduleErrors);
                    if (moduleErrors.Count == 0 && module is not null)
                    {
                        modules.Add(new BundleModule(path, content, tree.EffectiveVersion, module));
                    }

                    break;
                case "data.json":
                    data = Mount(data, directory, ParseJson(content, path), path);
                    break;
                case "data.yaml" or "data.yml":
                    data = Mount(data, directory, YamlData.Parse(BundleModule.Decode(content.Span), path), path);
                    break;
            }
        }

        if (errors.Count > 0)
        {
            throw new RegoCompileException(errors);
        }

        CheckDataRoots(manifest.Roots, data);
        foreach (var module in modules)
        {
            CheckPackageRoot(manifest.Roots, module);
        }

        return new Bundle(manifest, modules, data);
    }

    private static RegoValue ParseJson(ReadOnlyMemory<byte> content, string path)
    {
        try
        {
            return RegoJson.Parse(content.Span);
        }
        catch (JsonException ex)
        {
            throw new RegoBundleException($"bundle file '{path}' is not valid JSON: {ex.Message}", ex);
        }
    }

    private static RegoObject Mount(RegoObject data, string directory, RegoValue value, string path)
    {
        var segments = BundlePaths.Segments(directory);
        for (var i = segments.Length - 1; i >= 0; i--)
        {
            value = RegoObject.Empty.SetItem(new RegoString(segments[i]), value);
        }

        return value is RegoObject mounted
            ? Merge(data, mounted, [], path)
            : throw new RegoBundleException($"bundle file '{path}' at the bundle root must hold a JSON object");
    }

    private static RegoObject Merge(RegoObject target, RegoObject source, List<string> at, string path)
    {
        foreach (var (key, value) in source)
        {
            if (!target.TryGetValue(key, out var existing))
            {
                target = target.SetItem(key, value);
                continue;
            }

            List<string> keyPath = [.. at, ((RegoString)key).Value];
            if (existing is not RegoObject existingObject || value is not RegoObject valueObject)
            {
                throw new RegoBundleException($"bundle file '{path}' conflicts with data already defined at '/{string.Join('/', keyPath)}'");
            }

            target = target.SetItem(key, Merge(existingObject, valueObject, keyPath, path));
        }

        return target;
    }

    // Upstream bundle.go doDFS: data is permitted at or below a root; above a root it must be an object to descend.
    private static void CheckDataRoots(IReadOnlyList<string> roots, RegoObject data)
    {
        var rootSegments = roots.Select(BundlePaths.Segments).ToArray();
        Visit(data, []);

        void Visit(RegoObject node, List<string> parent)
        {
            foreach (var (key, value) in node)
            {
                List<string> path = [.. parent, ((RegoString)key).Value];
                if (rootSegments.Any(r => BundlePaths.IsPrefix(r, path)))
                {
                    continue;
                }

                if (value is RegoObject child && rootSegments.Any(r => BundlePaths.IsPrefix(path, r)))
                {
                    Visit(child, path);
                    continue;
                }

                throw new RegoBundleException(
                    $"manifest roots {BundlePaths.FormatRoots(roots)} do not permit data at path '/{string.Join('/', path)}'");
            }
        }
    }

    private static void CheckPackageRoot(IReadOnlyList<string> roots, BundleModule module)
    {
        var package = module.Parsed.Package.Path.Terms.Skip(1)
            .Select(t => t.Value is StringValue s ? s.Value : t.Value.ToString()!)
            .ToArray();
        if (!roots.Any(r => BundlePaths.IsPrefix(BundlePaths.Segments(r), package)))
        {
            throw new RegoBundleException(
                $"manifest roots {BundlePaths.FormatRoots(roots)} do not permit 'package {string.Join('.', package)}' in module '{module.Path}'");
        }
    }
}
