// -----------------------------------------------------------------------
// <copyright file="GoldenSidecar.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures;

using System.Diagnostics.CodeAnalysis;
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

    /// <summary>
    /// <c>stderr</c> when the golden itself is <c>opa</c>'s stderr (the JSON report of <c>opa check</c>); <c>all</c> when it
    /// is the exit code, stdout and stderr in the <c>.error.txt</c> layout (<see cref="FormatAll"/>); otherwise
    /// <see langword="null"/>, and the golden is stdout.
    /// </summary>
    [JsonPropertyName("stream")]
    public string? Stream { get; init; }

    /// <summary>
    /// Directory, relative to the sidecar's <see cref="GoldenSidecar.InputRoot"/>, <c>opa</c> ran in; <see langword="null"/>
    /// for the input root. The arguments' relative paths (and the file names <c>opa</c> reports) resolve against it.
    /// </summary>
    [JsonPropertyName("cwd")]
    public string? Cwd { get; init; }

    /// <summary>
    /// When set, <c>opa</c> ran in an otherwise empty directory holding a copy of the input subdirectory
    /// <see cref="GoldenStage.From"/> named <see cref="GoldenStage.To"/>.
    /// </summary>
    [JsonPropertyName("stage")]
    public GoldenStage? Stage { get; init; }

    /// <summary>
    /// The <c>"stream": "all"</c> golden layout <c>scripts/regen-goldens.ps1</c> writes (<c>Format-OpaFailure</c>):
    /// <c>exit: N</c>, <c>--- stdout</c>, stdout, <c>--- stderr</c>, stderr, with CRLF written as LF.
    /// </summary>
    /// <param name="exitCode">The exit code.</param>
    /// <param name="stdout">The text written to stdout.</param>
    /// <param name="stderr">The text written to stderr.</param>
    /// <returns>The outcome in the golden's layout.</returns>
    public static string FormatAll(int exitCode, string stdout, string stderr) =>
        $"exit: {exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture)}\n--- stdout\n{stdout}\n--- stderr\n{stderr}".Replace("\r\n", "\n", StringComparison.Ordinal);
}

/// <summary>The <c>stage</c> of a <see cref="GoldenEntry"/>: an input subdirectory copied under another name.</summary>
public sealed record GoldenStage
{
    /// <summary>Input subdirectory, relative to the sidecar's <see cref="GoldenSidecar.InputRoot"/>.</summary>
    [JsonPropertyName("from")]
    public required string From { get; init; }

    /// <summary>Name of the copy in the directory <c>opa</c> ran in.</summary>
    [JsonPropertyName("to")]
    public required string To { get; init; }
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

    /// <summary>
    /// Module inventory (<see cref="CorpusModuleLayout"/> only): per corpus input, the module count of each case.
    /// Exactly one golden is expected per module, so a dropped output is detected (completeness).
    /// </summary>
    [JsonPropertyName("modules")]
    public IReadOnlyDictionary<string, IReadOnlyList<int>>? Modules { get; init; }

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

        if (sidecar.Layout == CorpusModuleLayout && sidecar.Modules is null)
        {
            throw new InvalidDataException($"Golden sidecar for '{sidecar.Kind}' has a corpus-module layout but no 'modules' inventory.");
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
    /// recorded input (and, for explicit sidecars, every listed golden exists; for corpus sidecars, every
    /// module in <see cref="Modules"/> has exactly one golden and no golden lies outside it).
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

        if (this.Modules is not null)
        {
            this.FindInventoryProblems(names, problems);
        }

        problems.Sort(StringComparer.Ordinal);
        return problems;
    }

    /// <summary>Golden name without its extension (<c>a/b/0/1.error.txt</c> to <c>a/b/0/1</c>).</summary>
    private static string ModuleOf(string goldenName)
    {
        var slash = goldenName.LastIndexOf('/');
        var dot = goldenName.IndexOf('.', slash + 1);
        return dot < 0 ? goldenName : goldenName[..dot];
    }

    private void FindInventoryProblems(HashSet<string> names, List<string> problems)
    {
        var goldensByModule = names.GroupBy(ModuleOf, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderBy(n => n, StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
        var expected = new HashSet<string>(StringComparer.Ordinal);

        foreach (var input in this.Inputs.Keys.Where(i => !this.Modules!.ContainsKey(i)))
        {
            problems.Add($"{input}: input has no module inventory in {this.Kind}.meta.json; regenerate with scripts/regen-goldens.ps1");
        }

        foreach (var (input, counts) in this.Modules!)
        {
            if (!this.Inputs.ContainsKey(input))
            {
                problems.Add($"{input}: module inventory in {this.Kind}.meta.json names an input it does not record");
            }

            var stem = input.EndsWith(".yaml", StringComparison.Ordinal) ? input[..^".yaml".Length] : input;
            for (var c = 0; c < counts.Count; c++)
            {
                for (var m = 0; m < counts[c]; m++)
                {
                    var module = $"{stem}/{c}/{m}";
                    expected.Add(module);
                    if (!goldensByModule.TryGetValue(module, out var found))
                    {
                        problems.Add($"{module}: {this.Kind} golden for module {m} of case {c} of {input} is missing; regenerate with scripts/regen-goldens.ps1");
                    }
                    else if (found.Count > 1)
                    {
                        problems.Add($"{module}: {found.Count} {this.Kind} goldens ({string.Join(", ", found)}) for one module of {input}");
                    }
                }
            }
        }

        foreach (var (module, found) in goldensByModule.Where(g => !expected.Contains(g.Key)))
        {
            foreach (var golden in found.Where(g => this.InputsOf(g) is { } sources && sources.All(this.Inputs.ContainsKey)))
            {
                problems.Add($"{golden}: golden is not a module in the {this.Kind}.meta.json inventory");
            }
        }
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
            : WithoutNestedCommandRoots(EmbeddedCorpus.LoadDirectory(assembly, $"{EmbeddedCorpus.ResourcePrefix}{sidecar.InputRoot.TrimEnd('/')}/"));
        var goldens = sidecar.Golden.EndsWith(".tar.gz", StringComparison.Ordinal)
            ? EmbeddedCorpus.ReadArchive(assembly, EmbeddedCorpus.GoldensPrefix + sidecar.Golden)
            : EmbeddedCorpus.LoadDirectory(assembly, $"{EmbeddedCorpus.GoldensPrefix}{sidecar.Golden.TrimEnd('/')}/");
        return new GoldenSet(sidecar, inputs, goldens);
    }

    /// <summary>
    /// Drops the files under any subdirectory that holds its own <c>commands.json</c>: that directory is another
    /// kind's input root (<c>cli/compile-errors</c> is the check kind's), so its files are not inputs of the enclosing
    /// kind. scripts/regen-goldens.ps1 applies the same rule, so each kind goes stale and regenerates on its own.
    /// </summary>
    private static IReadOnlyDictionary<string, byte[]> WithoutNestedCommandRoots(IReadOnlyDictionary<string, byte[]> inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        const string Commands = "commands.json";
        var nested = inputs.Keys
            .Where(p => p.EndsWith("/" + Commands, StringComparison.Ordinal))
            .Select(p => p[..^Commands.Length])
            .ToList();
        return nested.Count == 0
            ? inputs
            : inputs.Where(p => !nested.Exists(n => p.Key.StartsWith(n, StringComparison.Ordinal)))
                .ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
    }

    /// <summary>
    /// Gets every reason this set is stale (R-16), empty when it is current; see <see cref="GoldenSidecar.FindProblems"/>.
    /// </summary>
    public IReadOnlyList<string> FindProblems() => this.Sidecar.FindProblems(this.Inputs, this.Goldens.Keys);

    /// <summary>
    /// Resolves the golden <paramref name="name"/> (an archive entry, or a path under the golden directory, with
    /// <c>/</c> separators) to its committed bytes.
    /// </summary>
    /// <param name="name">The golden's name within its kind, such as <c>eval-authz.json</c>.</param>
    /// <param name="golden">The golden's bytes, or <see langword="null"/> when there is no such golden.</param>
    /// <returns>Whether the golden exists.</returns>
    public bool TryResolve(string name, [NotNullWhen(true)] out byte[]? golden)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return this.Goldens.TryGetValue(name, out golden);
    }

    /// <summary>
    /// Fails with every stale input or golden path when this set is stale (R-16); see <see cref="GoldenSidecar.FindProblems"/>.
    /// </summary>
    /// <exception cref="AssertFailedException">At least one problem was found.</exception>
    public void AssertNotStale()
    {
        var problems = this.FindProblems();
        if (problems.Count > 0)
        {
            throw new AssertFailedException(
                $"{this.Sidecar.Kind} goldens are stale ({problems.Count} problem(s)); regenerate off-gate with " +
                $"scripts/regen-goldens.ps1 and review the diff:{Environment.NewLine}  " +
                string.Join($"{Environment.NewLine}  ", problems));
        }
    }
}
