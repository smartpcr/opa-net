// -----------------------------------------------------------------------
// <copyright file="GoldenDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// <c>golden.compare</c> over <see cref="GoldenSet"/> and <see cref="GoldenComparer"/> (architecture 2.10, S3). A
/// string <c>actual</c> is encoded as UTF-8 without BOM and compared with the golden's committed bytes, raw unless the
/// step lists <c>normalize</c>. A <c>cli.run</c> capture compared with a golden of all streams (<c>exit: N</c>, the
/// <c>.error.txt</c> layout) is rendered with <see cref="GoldenEntry.FormatAll"/> and compared the same way. Any
/// other <c>actual</c> is compared as parsed JSON with the parsed golden
/// (<see cref="CompareJson(byte[], string, IReadOnlyList{GoldenNormalization})"/>), and the diff names the first
/// differing JSON pointer. A mismatch is capture data (<c>match: false</c>), never an exception; an
/// unknown kind or name, or a stale sidecar, fails the step. The driver holds no case resources.
/// </summary>
public sealed class GoldenDriver : AcceptanceDriver
{
    private static readonly IReadOnlyDictionary<string, GoldenNormalization> Normalizations = new Dictionary<string, GoldenNormalization>(StringComparer.Ordinal)
    {
        ["paths"] = GoldenNormalization.Paths,
        ["newlines"] = GoldenNormalization.Newlines,
        ["timings"] = GoldenNormalization.Timings,
        ["versions"] = GoldenNormalization.Versions,
        ["generatedVars"] = GoldenNormalization.GeneratedVars,
        ["order"] = GoldenNormalization.Order,
    };

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly Func<string, GoldenSet?> EmbeddedGoldens = FromAssembly(typeof(GoldenDriver).Assembly);

    // A golden kind is loaded and checked for staleness once per loader, then shared by every step.
    private static readonly ConcurrentDictionary<(Func<string, GoldenSet?> Loader, string Kind), Lazy<(GoldenSet? Set, IReadOnlyList<string> Problems)>> Sets = new();

    private readonly Func<string, GoldenSet?> goldens;

    /// <summary>Initializes a new instance of the <see cref="GoldenDriver"/> class.</summary>
    /// <param name="context">The case.</param>
    /// <param name="seams">The deterministic services.</param>
    /// <param name="goldens">
    /// Loads a golden kind, or returns <see langword="null"/> when there are no goldens of that kind; the goldens
    /// embedded in this assembly when <see langword="null"/>. Results are cached per loader instance and kind.
    /// </param>
    public GoldenDriver(AcceptanceCase context, ServiceSeams seams, Func<string, GoldenSet?>? goldens = null)
        : base(context, seams)
    {
        this.goldens = goldens ?? EmbeddedGoldens;
    }

    /// <summary>A golden loader over the goldens embedded in <paramref name="assembly"/>.</summary>
    /// <param name="assembly">The assembly the goldens are embedded in.</param>
    /// <returns>A loader returning <see langword="null"/> for a kind with no embedded <c>&lt;kind&gt;.meta.json</c>.</returns>
    public static Func<string, GoldenSet?> FromAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return kind => assembly.GetManifestResourceNames().Contains($"{EmbeddedCorpus.GoldensPrefix}{kind}.meta.json", StringComparer.Ordinal)
            ? GoldenSet.Load(assembly, kind)
            : null;
    }

    /// <summary>Runs <c>golden.compare</c>.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The capture: <c>match, diff</c>.</returns>
    public OrderedMap Compare(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var kind = step.RequiredText("kind");
        var name = step.RequiredText("name");
        var normalize = ReadNormalize(step);
        var actual = step.Request.Step!.Value("actual");
        step.Request.Cancellation.ThrowIfCancellationRequested();
        var golden = this.Resolve(step, kind, name);
        var comparison = actual switch
        {
            string text => GoldenComparer.Compare(golden, Utf8.GetBytes(text), normalize),
            OrderedMap outcome when IsAllStreams(golden) => GoldenComparer.Compare(golden, Utf8.GetBytes(FormatOutcome(step, outcome)), normalize),
            _ => CompareJson(step, name, golden, actual, normalize),
        };
        return CaptureBuilder.For(step.Action)
            .Set("match", comparison.Match)
            .Set("diff", comparison.Diff)
            .Build();
    }

    // A "stream": "all" golden (GoldenEntry.FormatAll) starts with its exit line; JSON and text goldens never do.
    private static bool IsAllStreams(byte[] golden) => golden.AsSpan().StartsWith("exit: "u8);

    private static string FormatOutcome(StepReader step, OrderedMap outcome)
    {
        if (outcome.Value("exitCode") is not long exitCode
            || outcome.Value("stdout") is not string stdout
            || outcome.Value("stderr") is not string stderr)
        {
            throw step.Fail("parameter 'actual': a golden of all streams (exit: N) compares a cli.run capture with an integer 'exitCode' and string 'stdout' and 'stderr'");
        }

        return GoldenEntry.FormatAll(checked((int)exitCode), stdout, stderr);
    }

    private static IReadOnlyList<GoldenNormalization> ReadNormalize(StepReader step)
    {
        var names = step.TextList("normalize") ?? [];
        var result = new List<GoldenNormalization>(names.Count);
        foreach (var name in names)
        {
            result.Add(Normalizations.TryGetValue(name, out var normalization)
                ? normalization
                : throw step.Fail($"parameter 'normalize': unknown normalization '{name}'; expected {string.Join(", ", Normalizations.Keys)}"));
        }

        return result;
    }

    /// <summary>
    /// Compares a JSON golden with produced JSON as values: object member order never matters, array order unless
    /// <paramref name="normalize"/> lists <see cref="GoldenNormalization.Order"/>, numbers are equal only when their
    /// decimal values are exactly equal, and the other normalizations apply as <see cref="GoldenComparer"/> applies
    /// them to text: to string values and, for <see cref="GoldenNormalization.Timings"/>, to the integer part of a
    /// <c>"timer_*"</c> member's number.
    /// </summary>
    /// <param name="golden">The golden's bytes.</param>
    /// <param name="actualJson">The produced value as JSON text.</param>
    /// <param name="normalize">The normalizations the step lists.</param>
    /// <returns>The comparison; its diff names the first differing JSON pointer.</returns>
    /// <exception cref="JsonException">The golden or <paramref name="actualJson"/> is not JSON.</exception>
    public static GoldenComparison CompareJson(byte[] golden, string actualJson, IReadOnlyList<GoldenNormalization> normalize)
    {
        ArgumentNullException.ThrowIfNull(normalize);
        var expected = JsonNode.Parse(golden);
        var produced = JsonNode.Parse(actualJson);
        var leaf = normalize.Where(n => n != GoldenNormalization.Order).Distinct().ToArray();
        var diff = FirstDifference(expected, produced, string.Empty, !normalize.Contains(GoldenNormalization.Order), leaf);
        return new GoldenComparison(diff is null, diff ?? string.Empty);
    }

    private static GoldenComparison CompareJson(StepReader step, string name, byte[] golden, object? actual, IReadOnlyList<GoldenNormalization> normalize)
    {
        var produced = JsonText.Write(actual, $"{step.Action}.actual");
        try
        {
            return CompareJson(golden, produced, normalize);
        }
        catch (JsonException e)
        {
            throw step.Fail($"golden '{name}' is not JSON, so a non-string 'actual' cannot be compared with it: {e.Message}");
        }
    }

    // The first difference between two JSON trees, or null when they are equal (see CompareJson).
    private static string? FirstDifference(JsonNode? expected, JsonNode? actual, string pointer, bool ordered, IReadOnlyList<GoldenNormalization> leaf)
    {
        switch (expected, actual)
        {
            case (null, null):
                return null;
            case (JsonObject e, JsonObject a):
                foreach (var (key, value) in e)
                {
                    if (!a.TryGetPropertyValue(key, out var other))
                    {
                        return $"first difference at JSON pointer '{Pointer(pointer, key)}': expected {Excerpt(value)}, actual has no such member";
                    }

                    if (SameTimer(key, value, other, leaf))
                    {
                        continue;
                    }

                    if (FirstDifference(value, other, Pointer(pointer, key), ordered, leaf) is { } inner)
                    {
                        return inner;
                    }
                }

                return a.Select(m => m.Key).FirstOrDefault(k => !e.ContainsKey(k)) is { } extra
                    ? $"first difference at JSON pointer '{Pointer(pointer, extra)}': expected no such member, actual {Excerpt(a[extra])}"
                    : null;
            case (JsonArray e, JsonArray a) when ordered:
                for (var i = 0; i < Math.Min(e.Count, a.Count); i++)
                {
                    if (FirstDifference(e[i], a[i], Pointer(pointer, i.ToString(CultureInfo.InvariantCulture)), ordered, leaf) is { } inner)
                    {
                        return inner;
                    }
                }

                return e.Count == a.Count ? null : $"first difference at JSON pointer '{pointer}': expected {e.Count} element(s), actual {a.Count}";
            case (JsonArray e, JsonArray a):
                var unmatched = a.ToList();
                foreach (var element in e)
                {
                    var match = unmatched.FindIndex(other => FirstDifference(element, other, pointer, ordered, leaf) is null);
                    if (match < 0)
                    {
                        return $"first difference at JSON pointer '{pointer}' (array order ignored): expected element {Excerpt(element)} is not in actual";
                    }

                    unmatched.RemoveAt(match);
                }

                return unmatched.Count == 0 ? null : $"first difference at JSON pointer '{pointer}' (array order ignored): actual element {Excerpt(unmatched[0])} is not expected";
            case (JsonValue e, JsonValue a) when SameValue(e, a, leaf):
                return null;
            default:
                return $"first difference at JSON pointer '{pointer}': expected {Excerpt(expected)}, actual {Excerpt(actual)}";
        }
    }

    private static bool SameValue(JsonValue expected, JsonValue actual, IReadOnlyList<GoldenNormalization> leaf)
    {
        var kind = expected.GetValueKind();
        if (kind != actual.GetValueKind())
        {
            return false;
        }

        return kind switch
        {
            JsonValueKind.String => GoldenComparer.Compare(Utf8.GetBytes(expected.GetValue<string>()), Utf8.GetBytes(actual.GetValue<string>()), leaf).Match,
            JsonValueKind.Number => CanonicalNumber(expected.ToJsonString()) == CanonicalNumber(actual.ToJsonString()),
            _ => true,
        };
    }

    // GoldenComparer's timings rule on text ("timer_*": <digits> becomes a placeholder) applied to one member: equal
    // when the member and both numbers, so normalized, have the same text. Anything else is compared as usual.
    private static bool SameTimer(string key, JsonNode? expected, JsonNode? actual, IReadOnlyList<GoldenNormalization> leaf)
    {
        if (!leaf.Contains(GoldenNormalization.Timings) ||
            expected is not JsonValue e || e.GetValueKind() != JsonValueKind.Number ||
            actual is not JsonValue a || a.GetValueKind() != JsonValueKind.Number)
        {
            return false;
        }

        return GoldenComparer.Compare(
            Utf8.GetBytes($"\"{key}\":{e.ToJsonString()}"),
            Utf8.GetBytes($"\"{key}\":{a.ToJsonString()}"),
            [GoldenNormalization.Timings]).Match;
    }

    // A JSON number's exact decimal value as sign, significant digits without trailing zeros and a power of ten, so
    // 1, 1.0 and 10e-1 are equal and no two different values are (no rounding through double or decimal).
    private static (bool Negative, string Digits, BigInteger Exponent) CanonicalNumber(string json)
    {
        var negative = json.StartsWith('-');
        var text = negative ? json[1..] : json;
        var e = text.IndexOfAny(['e', 'E']);
        var exponent = e < 0 ? BigInteger.Zero : BigInteger.Parse(text[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var mantissa = e < 0 ? text : text[..e];
        var dot = mantissa.IndexOf('.', StringComparison.Ordinal);
        if (dot >= 0)
        {
            exponent -= mantissa.Length - dot - 1;
            mantissa = mantissa.Remove(dot, 1);
        }

        mantissa = mantissa.TrimStart('0');
        if (mantissa.Length == 0)
        {
            return (false, "0", BigInteger.Zero);
        }

        var digits = mantissa.TrimEnd('0');
        return (negative, digits, exponent + (mantissa.Length - digits.Length));
    }

    // RFC 6901: '~' and '/' in a member name are escaped.
    private static string Pointer(string parent, string token) =>
        $"{parent}/{token.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal)}";

    private static string Excerpt(JsonNode? node)
    {
        var json = node?.ToJsonString() ?? "null";
        return json.Length <= GoldenComparer.ExcerptLength ? json : json[..GoldenComparer.ExcerptLength] + "...";
    }

    private byte[] Resolve(StepReader step, string kind, string name)
    {
        var (set, problems) = Sets.GetOrAdd((this.goldens, kind), key => new Lazy<(GoldenSet?, IReadOnlyList<string>)>(() =>
        {
            var loaded = key.Loader(key.Kind);
            return (loaded, loaded?.FindProblems() ?? []);
        })).Value;
        if (set is null)
        {
            throw step.Fail($"no opa 1.23.0 goldens of kind '{kind}' are embedded; generate them off-gate with scripts/regen-goldens.ps1");
        }

        if (problems.Count > 0)
        {
            throw step.Fail(
                $"{kind} goldens are stale ({problems.Count} problem(s)); regenerate off-gate with scripts/regen-goldens.ps1: " +
                string.Join("; ", problems.Take(5)));
        }

        return set.TryResolve(name, out var golden)
            ? golden
            : throw step.Fail($"kind '{kind}' has no golden '{name}'");
    }
}
