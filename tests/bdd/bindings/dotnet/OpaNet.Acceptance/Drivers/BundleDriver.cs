// -----------------------------------------------------------------------
// <copyright file="BundleDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <summary>
/// <c>bundle.write</c> and <c>bundle.read</c> over <c>OpaNet.Bundles</c> (architecture 2.6). <c>source</c> (a
/// workspace bundle folder) is read with <c>BundleReader</c> and written with <c>BundleWriter</c>. <c>files</c>,
/// <c>manifest</c> and <c>rawEntries</c> are written as given, in <c>BundleWriter</c>'s archive format, because the
/// cases that use them need exactly those entries, including bundles <c>BundleReader</c> rejects (BND-004, BND-008,
/// BND-009). <c>bundle.sign</c>, <c>bundle.applyDelta</c> and a verifying <c>bundle.read</c> fail until PG-21 (R-12).
/// </summary>
public sealed class BundleDriver : AcceptanceDriver
{
    private const UnixFileMode FileMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    private readonly IProductHost product;

    /// <summary>Initializes a new instance of the <see cref="BundleDriver"/> class.</summary>
    /// <param name="context">The case.</param>
    /// <param name="seams">The deterministic services.</param>
    /// <param name="product">The product; <see cref="ProductLoadContext.Host"/> when <see langword="null"/>.</param>
    public BundleDriver(AcceptanceCase context, ServiceSeams seams, IProductHost? product = null)
        : base(context, seams)
    {
        this.product = product ?? ProductLoadContext.Host;
    }

    /// <summary>Fails an action OpaNet does not support yet; it produces no capture and never a fabricated result.</summary>
    /// <param name="action">The action.</param>
    /// <returns>The failure to throw.</returns>
    public static ActionException NotSupported(string action) =>
        ActionException.Failed($"{action}: not supported by OpaNet yet (PG-21)");

    /// <summary>Runs <c>bundle.write</c>.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The capture: <c>path, entries</c>.</returns>
    public OrderedMap Write(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var output = this.ResolvePath(step, "output", step.RequiredText("output"));
        var directory = step.Text("format") switch
        {
            null or "targz" => false,
            "directory" => true,
            var other => throw step.Fail($"parameter 'format' is '{other}'; expected directory or targz"),
        };

        var source = step.Text("source");
        var files = step.Map("files");
        var manifest = step.Map("manifest");
        var raw = step.List("rawEntries");
        if (raw is not null && (source ?? (object?)files ?? manifest) is not null)
        {
            throw step.Fail("parameter 'rawEntries' cannot be combined with 'source', 'files' or 'manifest'");
        }

        if (source is not null && (files ?? manifest) is not null)
        {
            throw step.Fail("parameter 'source' cannot be combined with 'files' or 'manifest'");
        }

        IReadOnlyList<string> entries;
        if (source is not null)
        {
            entries = this.Pack(step, source, output, directory);
        }
        else if (raw is not null)
        {
            if (directory)
            {
                throw step.Fail("parameter 'rawEntries' writes archive entries; it needs format: targz");
            }

            var rawEntries = ReadRawEntries(step, raw);
            WriteArchive(output, rawEntries);
            entries = [.. rawEntries.Select(e => e.Name)];
        }
        else if ((files ?? manifest) is not null)
        {
            var verbatim = ReadFiles(step, files, manifest);
            if (directory)
            {
                WriteDirectory(step, output, verbatim);
            }
            else
            {
                WriteArchive(output, [.. verbatim.Select(f => new RawEntry(f.Key, f.Value, TarEntryType.RegularFile))]);
            }

            entries = [.. verbatim.Keys];
        }
        else
        {
            throw step.Fail("one of 'source', 'files', 'manifest' or 'rawEntries' is required");
        }

        return CaptureBuilder.For(step.Action).Set("path", output).Set("entries", entries.Cast<object?>().ToList()).Build();
    }

    /// <summary>Runs <c>bundle.read</c>; an error <c>OpaNet.Bundles</c> raises is the capture's <c>error</c>.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The capture: <c>ok, error, manifest, data, modules, warnings</c>.</returns>
    public OrderedMap Read(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (step.Text("verificationKey") is not null && step.Bool("skipVerify") != true)
        {
            throw NotSupported(step.Action);
        }

        step.Unsupported("keyId", "PG-21")
            .Unsupported("scope", "PG-21")
            .Unsupported("excludeFiles", "PG-21")
            .Unsupported("sizeLimitBytes", "PG-21");
        var path = this.ResolvePath(step, "path", step.RequiredText("path"));
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            throw step.Fail($"parameter 'path': {path} does not exist");
        }

        var outcome = this.product.ReadBundle(new BundleReadSpec(path, RegoVersion(step)));

        // A read that succeeds has no 'error' key, so a step guarded by 'ifCapture: read.error' skips (FUZ-005).
        var spec = ActionCatalog.Default.Get(step.Action);
        var capture = new CaptureBuilder(spec.Name, spec.CaptureKeys.Where(k => outcome.Error is not null || k != "error"), spec.CapturesClosed)
            .Set("ok", outcome.Error is null)
            .Set("manifest", outcome.ManifestJson is { } manifest ? JsonText.Read(manifest) : null)
            .Set("data", outcome.DataJson is { } data ? JsonText.Read(data) : null)
            .Set("modules", outcome.Modules.Cast<object?>().ToList())
            .Set("warnings", new List<object?>());
        return (outcome.Error is { } error ? capture.Error(error) : capture).Build();
    }

    private static SortedDictionary<string, byte[]> ReadFiles(StepReader step, OrderedMap? files, OrderedMap? manifest)
    {
        var verbatim = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var name in files?.Keys ?? [])
        {
            verbatim[name] = files!.Value(name) is string text
                ? Encoding.UTF8.GetBytes(text)
                : Encoding.UTF8.GetBytes(JsonText.Write(files.Value(name), $"{step.Action}.files.{name}"));
        }

        if (manifest is not null && !verbatim.TryAdd(".manifest", Encoding.UTF8.GetBytes(JsonText.Write(manifest, $"{step.Action}.manifest"))))
        {
            throw step.Fail("parameters 'manifest' and 'files..manifest' both give the manifest");
        }

        return verbatim;
    }

    private static List<RawEntry> ReadRawEntries(StepReader step, IReadOnlyList<object?> raw)
    {
        var entries = new List<RawEntry>();
        foreach (var (item, index) in raw.Select((item, index) => (item, index)))
        {
            if (item is not OrderedMap map || map.Value("name") is not string name || name.Length == 0)
            {
                throw step.Fail($"parameter 'rawEntries[{index}]' must be {{ name, content, type }} with a name");
            }

            var content = map.Value("content") switch
            {
                null => string.Empty,
                string text => text,
                var value => JsonText.Write(value, $"{step.Action}.rawEntries[{index}].content"),
            };
            var type = map.Value("type") switch
            {
                null or "file" => TarEntryType.RegularFile,
                "symlink" => TarEntryType.SymbolicLink,
                "hardlink" => TarEntryType.HardLink,
                var other => throw step.Fail($"parameter 'rawEntries[{index}].type' is '{other}'; expected file, symlink or hardlink"),
            };

            // A link's content is its target.
            entries.Add(new RawEntry(name, Encoding.UTF8.GetBytes(content), type));
        }

        return entries;
    }

    // BundleWriter's format: GNU tar, epoch times, 0644, root owner, so two writes of the same entries are identical.
    private static void WriteArchive(string output, IReadOnlyList<RawEntry> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        using var file = File.Create(output);
        using var gzip = new GZipStream(file, CompressionLevel.Optimal);
        using var tar = new TarWriter(gzip, TarEntryFormat.Gnu);
        foreach (var (name, content, type) in entries)
        {
            var entry = new GnuTarEntry(type, name)
            {
                ModificationTime = DateTimeOffset.UnixEpoch,
                AccessTime = DateTimeOffset.UnixEpoch,
                ChangeTime = DateTimeOffset.UnixEpoch,
                Mode = FileMode,
                Uid = 0,
                Gid = 0,
                UserName = string.Empty,
                GroupName = string.Empty,
            };
            if (type == TarEntryType.RegularFile)
            {
                entry.DataStream = new MemoryStream(content, writable: false);
            }
            else
            {
                entry.LinkName = Encoding.UTF8.GetString(content);
            }

            tar.WriteEntry(entry);
        }
    }

    private static void WriteDirectory(StepReader step, string output, SortedDictionary<string, byte[]> files)
    {
        var root = Path.GetFullPath(output);
        foreach (var (name, content) in files)
        {
            var full = Path.GetFullPath(Path.Combine(root, name));
            var relative = Path.GetRelativePath(root, full);
            if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
            {
                throw step.Fail($"parameter 'files.{name}' is outside the bundle folder");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, content);
        }

        Directory.CreateDirectory(root);
    }

    private List<string> Pack(StepReader step, string source, string output, bool directory)
    {
        var full = this.ResolvePath(step, "source", source);
        if (!Directory.Exists(full))
        {
            throw step.Fail($"parameter 'source': {full} is not a folder");
        }

        if (!directory)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        }

        // The capture has no error key: a folder the product rejects fails the step with the product's error.
        var outcome = this.product.PackBundle(new BundlePackSpec(full, output, directory));
        return outcome.Error is { } error
            ? throw step.Fail($"{error.Code}: {error.Message}")
            : [.. outcome.Entries];
    }

    private sealed record RawEntry(string Name, byte[] Content, TarEntryType Type);
}
