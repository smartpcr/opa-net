// -----------------------------------------------------------------------
// <copyright file="GoldenSidecar.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures;

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// One golden output listed explicitly in a sidecar (<c>layout: explicit</c>, used by the eval and cli goldens).
/// </summary>
public sealed record GoldenEntry
{
    /// <summary>Input paths, relative to the sidecar's <see cref="GoldenSidecar.InputRoot"/>, the golden was generated from.</summary>
    [JsonPropertyName("inputs")]
    public required IReadOnlyList<string> Inputs { get; init; }

    /// <summary>Exit code of the <c>opa</c> invocation.</summary>
    [JsonPropertyName("exitCode")]
    public int ExitCode { get; init; }

    /// <summary>Arguments passed to <c>opa</c>.</summary>
    [JsonPropertyName("args")]
    public IReadOnlyList<string> Args { get; init; } = [];

    /// <summary>Name of the companion golden holding stderr, when <c>opa</c> wrote any.</summary>
    [JsonPropertyName("stderr")]
    public string? Stderr { get; init; }
}

/// <summary>
/// The <c>*.meta.json</c> written next to each golden set by <c>scripts/regen-goldens.ps1</c>: the <c>opa</c>
/// version and the SHA-256 of every input (architecture.md 9.3). <see cref="FindProblems"/> is the stale-golden
/// detector (R-16): the gate has no <c>opa</c>, so a changed input must fail loudly instead of comparing against
/// output generated from different bytes.
/// </summary>
public sealed record GoldenSidecar
{
    /// <summary>Layout of corpus goldens: <c>&lt;input without .yaml&gt;/&lt;case index&gt;/&lt;module index&gt;.&lt;ext&gt;</c>.</summary>
    public const string CorpusModuleLayout = "<input without .yaml>/<case index>/<module index>";

    /// <summary>Layout where every golden is listed in <see cref="Goldens"/>.</summary>
    public const string ExplicitLayout = "explicit";

    /// <summary><see cref="InputRoot"/> value meaning inputs are entries of the embedded corpus archive.</summary>
    public const string CorpusInputRoot = "cases.tar.gz";

    private static readonly JsonSerializerOptions SerializerOptions = new() { ReadCommentHandling = JsonCommentHandling.Disallow };

    /// <summary>Sidecar format version.</summary>
    [JsonPropertyName("schema")]
    public required int Schema { get; init; }

    /// <summary>Golden kind: <c>parse</c>, <c>fmt</c>, <c>eval</c> or <c>cli</c>.</summary>
    [JsonPropertyName("kind")]
    public required string Kind { get; init; }

    /// <summary>Version reported by the <c>opa</c> binary that generated the goldens.</summary>
    [JsonPropertyName("opa")]
    public required string Opa { get; init; }

    /// <summary>Golden archive name (<c>parse.tar.gz</c>) or directory (<c>cli/</c>) under <c>goldens/</c>.</summary>
    [JsonPropertyName("golden")]
    public required string Golden { get; init; }

    /// <summary><see cref="CorpusInputRoot"/>, or a directory under <c>testdata/opa-1.23.0/</c>.</summary>
    [JsonPropertyName("inputRoot")]
    public required string InputRoot { get; init; }

    /// <summary><see cref="CorpusModuleLayout"/> or <see cref="ExplicitLayout"/>.</summary>
    [JsonPropertyName("layout")]
    public required string Layout { get; init; }

    /// <summary>Input path to lower-case hex SHA-256 of the bytes the goldens were generated from.</summary>
    [JsonPropertyName("inputs")]
    public required IReadOnlyDictionary<string, string> Inputs { get; init; }

    /// <summary>Explicitly listed goldens (<see cref="ExplicitLayout"/> only).</summary>
    [JsonPropertyName("goldens")]
    public IReadOnlyDictionary<string, GoldenEntry>? Goldens { get; init; }

    /// <summary>Parses sidecar JSON.</summary>
    /// <exception cref="InvalidDataException">The JSON is not a sidecar.</exception>
    public static GoldenSidecar Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        GoldenSidecar? sidecar;
        try
        {
            sidecar = JsonSerializer.Deserialize<GoldenSidecar>(json, SerializerOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Golden sidecar is not valid: {ex.Message}", ex);
        }

        if (sidecar is null)
        {
            throw new InvalidDataException("Golden sidecar is empty.");
        }

        if (sidecar.Layout is not (CorpusModuleLayout or ExplicitLayout))
        {
            throw new InvalidDataException($"Golden sidecar for '{sidecar.Kind}' has unknown layout '{sidecar.Layout}'.");
        }

        if (sidecar.Layout == ExplicitLayout && sidecar.Goldens is null)
        {
            throw new InvalidDataException($"Golden sidecar for '{sidecar.Kind}' has an explicit layout but no 'goldens'.");
        }

        return sidecar;
    }

    /// <summary>Reads <c>goldens/&lt;kind&gt;.meta.json</c> embedded in <paramref name="assembly"/>.</summary>
    public static GoldenSidecar Load(Assembly assembly, string kind) =>
        Parse(EmbeddedResources.ReadText(assembly, $"{EmbeddedCorpus.GoldensPrefix}{kind}.meta.json"));

    /// <summary>
    /// Input paths a golden was generated from, or <see langword="null"/> when the golden name cannot be
    /// mapped (not listed in an explicit sidecar, or not shaped like a corpus-module golden).
    /// </summary>
    public IReadOnlyList<string>? InputsOf(string goldenName)
    {
        ArgumentNullException.ThrowIfNull(goldenName);

        if (this.Layout == ExplicitLayout)
        {
            if (this.Goldens!.TryGetValue(goldenName, out var entry))
            {
                return entry.Inputs;
            }

            var owner = this.Goldens.Values.FirstOrDefault(g => string.Equals(g.Stderr, goldenName, StringComparison.Ordinal));
            return owner?.Inputs;
        }

        var segments = goldenName.Split('/');
        if (segments.Length < 3 || !int.TryParse(segments[^2], out _) || !segments[^1].Contains('.', StringComparison.Ordinal))
        {
            return null;
        }

        return [string.Join('/', segments[..^2]) + ".yaml"];
    }

    /// <summary>
    /// Every reason the goldens are stale, sorted, each naming the offending path. Empty when the sidecar
    /// records <see cref="EmbeddedCorpus.OpaVersion"/>, every current input hashes to its recorded SHA-256,
    /// every recorded input still exists, every current input is recorded, and every golden maps to a
    /// recorded input (and, for explicit sidecars, every listed golden exists).
    /// </summary>
    /// <param name="inputs">The current inputs under <see cref="InputRoot"/>, keyed by relative path.</param>
    /// <param name="goldenNames">The names of the committed golden files of this kind.</param>
    public IReadOnlyList<string> FindProblems(IReadOnlyDictionary<string, byte[]> inputs, IEnumerable<string> goldenNames)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(goldenNames);

        var problems = new List<string>();
        if (!string.Equals(this.Opa, EmbeddedCorpus.OpaVersion, StringComparison.Ordinal))
        {
            problems.Add($"{this.Kind}.meta.json: generated by opa {this.Opa}; goldens must come from opa {EmbeddedCorpus.OpaVersion}");
        }

        foreach (var (path, recorded) in this.Inputs)
        {
            if (!inputs.TryGetValue(path, out var bytes))
            {
                problems.Add($"{path}: input recorded in {this.Kind}.meta.json no longer exists");
                continue;
            }

            var actual = EmbeddedCorpus.Sha256Hex(bytes);
            if (!string.Equals(actual, recorded, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"{path}: input SHA-256 is {actual} but {this.Kind}.meta.json records {recorded}; regenerate with scripts/regen-goldens.ps1");
            }
        }

        foreach (var path in inputs.Keys.Where(p => !this.Inputs.ContainsKey(p)))
        {
            problems.Add($"{path}: input has no entry in {this.Kind}.meta.json; regenerate with scripts/regen-goldens.ps1");
        }

        var names = new HashSet<string>(goldenNames, StringComparer.Ordinal);
        foreach (var golden in names)
        {
            var sources = this.InputsOf(golden);
            if (sources is null)
            {
                problems.Add($"{golden}: golden is not described by {this.Kind}.meta.json");
                continue;
            }

            foreach (var source in sources.Where(s => !this.Inputs.ContainsKey(s)))
            {
                problems.Add($"{golden}: generated from {source}, which {this.Kind}.meta.json does not record");
            }
        }

        if (this.Goldens is not null)
        {
            foreach (var (name, entry) in this.Goldens)
            {
                if (!names.Contains(name))
                {
                    problems.Add($"{name}: golden listed in {this.Kind}.meta.json is missing");
                }

                if (entry.Stderr is not null && !names.Contains(entry.Stderr))
                {
                    problems.Add($"{entry.Stderr}: stderr golden listed in {this.Kind}.meta.json is missing");
                }
            }
        }

        problems.Sort(StringComparer.Ordinal);
        return problems;
    }
}

/// <summary>
/// A golden kind as embedded in a test assembly: its sidecar, the current inputs it covers and its golden files.
/// </summary>
/// <param name="Sidecar">The parsed <c>&lt;kind&gt;.meta.json</c>.</param>
/// <param name="Inputs">Current inputs under the sidecar's input root, keyed by relative path.</param>
/// <param name="Goldens">Golden files keyed by name (archive entry or path under the golden directory).</param>
public sealed record GoldenSet(
    GoldenSidecar Sidecar,
    IReadOnlyDictionary<string, byte[]> Inputs,
    IReadOnlyDictionary<string, byte[]> Goldens)
{
    /// <summary>Loads the golden kind <paramref name="kind"/> embedded in <paramref name="assembly"/>.</summary>
    public static GoldenSet Load(Assembly assembly, string kind)
    {
        var sidecar = GoldenSidecar.Load(assembly, kind);
        var inputs = sidecar.InputRoot == GoldenSidecar.CorpusInputRoot
            ? EmbeddedCorpus.Load(assembly)
            : EmbeddedCorpus.LoadDirectory(assembly, $"{EmbeddedCorpus.ResourcePrefix}{sidecar.InputRoot.TrimEnd('/')}/");
        var goldens = sidecar.Golden.EndsWith(".tar.gz", StringComparison.Ordinal)
            ? EmbeddedCorpus.ReadArchive(assembly, EmbeddedCorpus.GoldensPrefix + sidecar.Golden)
            : EmbeddedCorpus.LoadDirectory(assembly, $"{EmbeddedCorpus.GoldensPrefix}{sidecar.Golden.TrimEnd('/')}/");
        return new GoldenSet(sidecar, inputs, goldens);
    }

    /// <summary>
    /// Fails with every stale input or golden path when this set is stale (R-16); see <see cref="GoldenSidecar.FindProblems"/>.
    /// </summary>
    /// <exception cref="AssertFailedException">At least one problem was found.</exception>
    public void AssertNotStale()
    {
        var problems = this.Sidecar.FindProblems(this.Inputs, this.Goldens.Keys);
        if (problems.Count > 0)
        {
            throw new AssertFailedException(
                $"{this.Sidecar.Kind} goldens are stale ({problems.Count} problem(s)); regenerate off-gate with " +
                $"scripts/regen-goldens.ps1 and review the diff:{Environment.NewLine}  " +
                string.Join($"{Environment.NewLine}  ", problems));
        }
    }
}
