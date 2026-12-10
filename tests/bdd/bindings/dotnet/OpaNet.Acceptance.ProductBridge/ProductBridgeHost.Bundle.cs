// -----------------------------------------------------------------------
// <copyright file="ProductBridgeHost.Bundle.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.ProductBridge;

using System.Text.Json.Nodes;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;
using OpaNet.Rego;
using OpaNet.Rego.Bundles;
using OpaNet.Rego.Runtime;

/// <summary><c>bundle.write</c> of a folder and <c>bundle.read</c> over <see cref="BundleReader"/> and <see cref="BundleWriter"/>.</summary>
public sealed partial class ProductBridgeHost
{
    /// <inheritdoc/>
    public BundlePackOutcome PackBundle(BundlePackSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        try
        {
            var bundle = BundleReader.Read(new DirectoryBundleSource(spec.Source));
            var entries = BundleWriter.ToEntries(bundle).Select(e => e.Path).ToList();
            if (spec.Directory)
            {
                BundleWriter.WriteDirectory(bundle, spec.Output);
            }
            else
            {
                using var file = File.Create(spec.Output);
                BundleWriter.Write(bundle, file);
            }

            return new BundlePackOutcome(entries, null);
        }
        catch (Exception e) when (BundleError(e) is { } error)
        {
            return new BundlePackOutcome([], error);
        }
    }

    /// <inheritdoc/>
    public BundleFilesOutcome WriteBundleFiles(BundleFilesSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);

        // Decided before reading, so a file the writer would drop (a data.yaml alias bomb, FUZ-005) is never parsed here.
        var unkept = spec.Files.Select(f => f.Key).FirstOrDefault(path => !IsWritable(path));
        if (unkept is not null)
        {
            return new BundleFilesOutcome([], $"BundleWriter does not keep '{unkept}'", null);
        }

        Bundle bundle;
        IReadOnlyList<BundleEntry> entries;
        try
        {
            bundle = BundleReader.Read(new InMemoryBundleSource(spec.Files.Select(f => new BundleEntry(f.Key, f.Value))));
            entries = BundleWriter.ToEntries(bundle);
        }
        catch (Exception e) when (BundleError(e) is { } error)
        {
            return new BundleFilesOutcome([], $"BundleReader rejects the files: {error.Code}: {error.Message}", null);
        }

        var written = entries.Select(e => e.Path).ToHashSet(StringComparer.Ordinal);
        var dropped = spec.Files.Select(f => f.Key).FirstOrDefault(path => !written.Contains(path) && !IsJsonData(path));
        if (dropped is not null)
        {
            return new BundleFilesOutcome([], $"BundleWriter does not keep '{dropped}'", null);
        }

        try
        {
            if (spec.Directory)
            {
                BundleWriter.WriteDirectory(bundle, spec.Output);
            }
            else
            {
                using var file = File.Create(spec.Output);
                BundleWriter.Write(bundle, file);
            }
        }
        catch (Exception e) when (BundleError(e) is { } error)
        {
            return new BundleFilesOutcome([], null, error);
        }

        return new BundleFilesOutcome([.. entries.Select(e => e.Path)], null, null);
    }

    /// <inheritdoc/>
    public BundleReadOutcome ReadBundle(BundleReadSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        try
        {
            var bundle = ReadBundle(spec.Path, ToRegoVersion(spec.RegoVersion));
            return new BundleReadOutcome(
                null,
                ManifestJson(bundle.Manifest),
                RegoJson.ToJsonString(bundle.Data),
                [.. bundle.Modules.Select(m => m.Path)]);
        }
        catch (Exception e) when (BundleError(e) is { } error)
        {
            return new BundleReadOutcome(error, null, null, []);
        }
    }

    // BundleWriter writes .manifest, the modules and one root data.json; a data.json anywhere is merged into the latter.
    private static bool IsWritable(string path) =>
        path == ".manifest" || path.EndsWith(".rego", StringComparison.Ordinal) || IsJsonData(path);

    private static bool IsJsonData(string path) => path == "data.json" || path.EndsWith("/data.json", StringComparison.Ordinal);

    // Only what OpaNet.Bundles raises is product evidence (architecture 2.6); anything else fails the step.
    private static ProductError? BundleError(Exception exception) => exception switch
    {
        RegoCompileException { Errors: [var first, ..] } => new ProductError(first.Code, first.Message, first.Location?.File, first.Location?.Row, first.Location?.Col),
        RegoException e => new ProductError(e.Code, e.Message),
        _ => null,
    };

    // The manifest's public fields under their .manifest names; BundleManifest has no public writer.
    private static string ManifestJson(BundleManifest manifest)
    {
        var json = new JsonObject
        {
            ["revision"] = manifest.Revision,
            ["roots"] = new JsonArray([.. manifest.Roots.Select(r => (JsonNode)JsonValue.Create(r))]),
        };
        if (manifest.RegoVersion is { } version)
        {
            json["rego_version"] = (int)version;
        }

        if (manifest.FileRegoVersions.Count > 0)
        {
            var files = new JsonObject();
            foreach (var (glob, fileVersion) in manifest.FileRegoVersions.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                files[glob] = (int)fileVersion;
            }

            json["file_rego_versions"] = files;
        }

        json["metadata"] = JsonNode.Parse(RegoJson.ToJsonString(manifest.Metadata));
        return json.ToJsonString();
    }
}
