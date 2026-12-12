// -----------------------------------------------------------------------
// <copyright file="BundleTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Targets;

using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using OpaNet.Rego;
using OpaNet.Rego.Bundles;

/// <summary>
/// Generated and mutated bundle archives read through <see cref="BundleReader"/> from a <see cref="TarGzBundleSource"/>.
/// An input is <c>{"files": {"&lt;path&gt;": "&lt;text&gt;", ...}}</c> (written as a deterministic <c>.tar.gz</c>),
/// <c>{"tarGzBase64": "..."}</c> (the archive bytes themselves, for mutated archives), or any other text, whose UTF-8
/// bytes are read as the archive. The outcome is <c>ok</c> or the <see cref="RegoException.Code"/> the reader rejects
/// the archive with; a spec that cannot be written as an archive is <see cref="InvalidSpec"/>.
/// </summary>
public sealed class BundleTarget : IFuzzTarget
{
    /// <summary>The expected-error code of a <c>files</c> or <c>tarGzBase64</c> spec that is not an archive spec.</summary>
    public const string InvalidSpec = "invalid_archive_spec";

    private static readonly DateTimeOffset Modified = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly string[] Paths =
    [
        ".manifest", "data.json", "a/data.json", "a/b/data.yaml", "policy.rego", "x/y.rego", "../escape.rego", "/abs.rego", "a//b.rego",
        "README.md", "data.json/", ".signatures.json",
    ];

    private static readonly string[] Texts =
    [
        "{\"roots\": [\"a\"]}", "{\"roots\": [\"\"], \"rego_version\": 0}", "{\"revision\": 1}", "{\"x\": 1}", "[1]", "{",
        "package a\n\nallow := true\n", "package x.y\n\np if { input.n > 1 }\n", "package a\n\np := ", "b: [1, 2]\n", "", "\u0000",
    ];

    /// <inheritdoc/>
    public string Name => "bundle";

    /// <inheritdoc/>
    public string Generate(Random random, int iteration)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = random.Next(1, 5); i > 0; i--)
        {
            files[Paths[random.Next(Paths.Length)]] = Texts[random.Next(Texts.Length)];
        }

        var spec = JsonSerializer.Serialize(new { files });
        switch (random.Next(4))
        {
            case 0:
                var archive = Archive(files);
                for (var flips = random.Next(1, 4); flips > 0; flips--)
                {
                    archive[random.Next(archive.Length)] = (byte)random.Next(256);
                }

                return JsonSerializer.Serialize(new { tarGzBase64 = Convert.ToBase64String(archive) });
            case 1:
                return FuzzMutator.Mutate(random, spec);
            default:
                return spec;
        }
    }

    /// <inheritdoc/>
    public FuzzResult Execute(string input, CancellationToken cancellationToken)
    {
        byte[] archive;
        try
        {
            archive = ToArchive(input);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException or InvalidOperationException)
        {
            return FuzzResult.Error(InvalidSpec);
        }

        try
        {
            BundleReader.Read(new TarGzBundleSource(new MemoryStream(archive)));
            return FuzzResult.Ok;
        }
        catch (RegoException ex)
        {
            return FuzzResult.Error(ex.Code);
        }
    }

    /// <summary>Writes <paramref name="files"/> as a <c>.tar.gz</c> with fixed entry times, so the bytes are deterministic.</summary>
    public static byte[] Archive(IReadOnlyDictionary<string, string> files)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
        using (var tar = new TarWriter(gzip, TarEntryFormat.Ustar, leaveOpen: true))
        {
            foreach (var (path, text) in files.OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                var entry = new UstarTarEntry(path.EndsWith('/') ? TarEntryType.Directory : TarEntryType.RegularFile, path)
                {
                    ModificationTime = Modified,
                };
                if (entry.EntryType == TarEntryType.RegularFile)
                {
                    entry.DataStream = new MemoryStream(Encoding.UTF8.GetBytes(text));
                }

                tar.WriteEntry(entry);
            }
        }

        return buffer.ToArray();
    }

    private static byte[] ToArchive(string input)
    {
        using var document = TryParse(input);
        if (document?.RootElement is not { ValueKind: JsonValueKind.Object } root)
        {
            return Encoding.UTF8.GetBytes(input);
        }

        if (root.TryGetProperty("tarGzBase64", out var raw))
        {
            return Convert.FromBase64String(raw.GetString() ?? throw new FormatException("tarGzBase64 is null"));
        }

        if (root.TryGetProperty("files", out var files))
        {
            return Archive(files.EnumerateObject().ToDictionary(f => f.Name, f => f.Value.GetString() ?? string.Empty, StringComparer.Ordinal));
        }

        return Encoding.UTF8.GetBytes(input);
    }

    private static JsonDocument? TryParse(string input)
    {
        try
        {
            return JsonDocument.Parse(input);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
