// -----------------------------------------------------------------------
// <copyright file="Bundle.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Bundles;

using System.Text;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Runtime;

/// <summary>A read bundle (architecture.md 3.5): its manifest, Rego modules and merged base documents.</summary>
public sealed class Bundle
{
    /// <summary>Initializes a new instance of the <see cref="Bundle"/> class.</summary>
    /// <param name="manifest">The manifest.</param>
    /// <param name="modules">The modules; copied and sorted by path.</param>
    /// <param name="data">The base documents, rooted at <c>data</c>.</param>
    public Bundle(BundleManifest manifest, IEnumerable<BundleModule> modules, RegoObject data)
    {
        this.Manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
        this.Modules = (modules ?? throw new ArgumentNullException(nameof(modules)))
            .OrderBy(m => m.Path, StringComparer.Ordinal)
            .ToArray();
        this.Data = data ?? throw new ArgumentNullException(nameof(data));
    }

    /// <summary>Gets the manifest (the defaults when the bundle has no <c>.manifest</c>).</summary>
    public BundleManifest Manifest { get; }

    /// <summary>Gets the modules, sorted by path.</summary>
    public IReadOnlyList<BundleModule> Modules { get; }

    /// <summary>Gets the merged base documents, rooted at <c>data</c>.</summary>
    public RegoObject Data { get; }
}

/// <summary>A Rego module of a bundle with the Rego version it was parsed at (C-3).</summary>
public sealed class BundleModule
{
    /// <summary>Initializes a new instance of the <see cref="BundleModule"/> class.</summary>
    /// <param name="path">The bundle-relative path, e.g. <c>authz/authz.rego</c>.</param>
    /// <param name="raw">The file's UTF-8 bytes as stored in the bundle.</param>
    /// <param name="effectiveVersion">The effective Rego version.</param>
    /// <param name="parsed">The lowered module.</param>
    public BundleModule(string path, ReadOnlyMemory<byte> raw, RegoVersion effectiveVersion, Module parsed)
    {
        this.Path = BundlePaths.Normalize(path);
        this.Raw = raw;
        this.EffectiveVersion = effectiveVersion;
        this.Parsed = parsed ?? throw new ArgumentNullException(nameof(parsed));
    }

    /// <summary>Gets the bundle-relative path.</summary>
    public string Path { get; }

    /// <summary>Gets the file's bytes as stored in the bundle.</summary>
    public ReadOnlyMemory<byte> Raw { get; }

    /// <summary>Gets the source text: <see cref="Raw"/> decoded as UTF-8 without a byte-order mark.</summary>
    public string Text => Decode(this.Raw.Span);

    /// <summary>
    /// Gets the effective Rego version: the manifest's choice for this file (<c>file_rego_versions</c> glob, then
    /// <c>rego_version</c>), else the engine default, lifted to V2 by an in-module <c>import rego.v2</c>.
    /// </summary>
    public RegoVersion EffectiveVersion { get; }

    /// <summary>Gets the lowered module.</summary>
    public Module Parsed { get; }

    internal static string Decode(ReadOnlySpan<byte> utf8) =>
        Encoding.UTF8.GetString(utf8.StartsWith(Encoding.UTF8.Preamble) ? utf8[Encoding.UTF8.Preamble.Length..] : utf8);
}
