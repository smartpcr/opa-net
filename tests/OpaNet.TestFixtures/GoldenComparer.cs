// -----------------------------------------------------------------------
// <copyright file="GoldenComparer.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures;

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// The normalizations a <c>golden.compare</c> step may list (the catalog <c>normalize</c> enum: <c>paths</c>,
/// <c>newlines</c>, <c>timings</c>, <c>versions</c>, <c>generatedVars</c>, <c>order</c>), declared in catalog order.
/// </summary>
public enum GoldenNormalization
{
    /// <summary>Every run of backslashes becomes one <c>/</c>, so Windows and POSIX path separators compare equal.</summary>
    Paths,

    /// <summary><c>\r\n</c> and a lone <c>\r</c> become <c>\n</c> (the <c>eol</c> normalizer of the scenarios).</summary>
    Newlines,

    /// <summary>Durations (<c>12ms</c>, <c>1m2.5s</c>) and the values of <c>"timer_*"</c> JSON fields become placeholders.</summary>
    Timings,

    /// <summary>Semantic versions (<c>1.23.0</c>, <c>v0.1.5-rc.1+abc</c>) become <c>&lt;version&gt;</c>.</summary>
    Versions,

    /// <summary>Compiler-generated variables (<c>__local12__</c>, <c>$3</c>) lose their sequence number.</summary>
    GeneratedVars,

    /// <summary>Lines are sorted ordinally, so only the multiset of lines is compared.</summary>
    Order,
}

/// <summary>Result of <see cref="GoldenComparer.Compare"/>.</summary>
/// <param name="Match">Whether the (normalized) bytes are equal.</param>
/// <param name="Diff">Empty on a match; otherwise the first differing byte offset, its line and column, and excerpts.</param>
public sealed record GoldenComparison(bool Match, string Diff);

/// <summary>
/// Compares a golden with produced output (architecture 2.10). Framework-free: it never throws on a mismatch and never
/// references MSTest, so action handlers can turn the result into a capture. With no normalization the comparison is
/// ordinal byte-for-byte equality: no BOM stripping and no line-ending folding.
/// </summary>
public static partial class GoldenComparer
{
    /// <summary>Maximum number of characters of each excerpt in a diff.</summary>
    public const int ExcerptLength = 200;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    /// <summary>
    /// Compares <paramref name="expected"/> with <paramref name="actual"/>. Each listed normalization is applied to both
    /// sides, in catalog order whatever the order of <paramref name="normalize"/>; an empty list compares raw bytes.
    /// </summary>
    public static GoldenComparison Compare(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual, IReadOnlyList<GoldenNormalization> normalize)
    {
        ArgumentNullException.ThrowIfNull(normalize);

        if (normalize.Count == 0)
        {
            return CompareBytes(expected, actual);
        }

        var steps = normalize.Distinct().Order().ToArray();
        var normalizedExpected = Normalize(expected, steps);
        var normalizedActual = Normalize(actual, steps);
        return CompareBytes(normalizedExpected, normalizedActual);
    }

    private static GoldenComparison CompareBytes(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual)
    {
        var offset = expected.CommonPrefixLength(actual);
        if (offset == expected.Length && offset == actual.Length)
        {
            return new(true, string.Empty);
        }

        var lineStart = expected[..offset].LastIndexOf((byte)'\n') + 1;
        var line = expected[..offset].Count((byte)'\n') + 1;
        var column = offset - lineStart + 1;
        var diff = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"first difference at byte {offset} (line {line}, column {column}); ")
            .Append(CultureInfo.InvariantCulture, $"expected {expected.Length} bytes, actual {actual.Length} bytes\n")
            .Append("  expected: ").Append(Excerpt(expected, lineStart)).Append('\n')
            .Append("  actual:   ").Append(Excerpt(actual, lineStart))
            .ToString();
        return new(false, diff);
    }

    // The text from the start of the differing line, at most ExcerptLength characters, with control characters visible.
    private static string Excerpt(ReadOnlySpan<byte> bytes, int start)
    {
        if (start >= bytes.Length)
        {
            return "<end of input>";
        }

        var text = Utf8.GetString(bytes[start..Math.Min(bytes.Length, start + (ExcerptLength * 4))]);
        if (text.Length > ExcerptLength)
        {
            text = text[..ExcerptLength];
        }

        var builder = new StringBuilder("\"");
        foreach (var c in text)
        {
            _ = c switch
            {
                '\r' => builder.Append("\\r"),
                '\n' => builder.Append("\\n"),
                '\t' => builder.Append("\\t"),
                '"' => builder.Append("\\\""),
                '\\' => builder.Append("\\\\"),
                _ when char.IsControl(c) => builder.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:x4}"),
                _ => builder.Append(c),
            };
        }

        return builder.Append('"').ToString();
    }

    private static byte[] Normalize(ReadOnlySpan<byte> bytes, IEnumerable<GoldenNormalization> steps)
    {
        var text = Utf8.GetString(bytes);
        foreach (var step in steps)
        {
            text = step switch
            {
                GoldenNormalization.Paths => Backslashes().Replace(text, "/"),
                GoldenNormalization.Newlines => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'),
                GoldenNormalization.Timings => Durations().Replace(TimerFields().Replace(text, "${field}<n>"), "<duration>"),
                GoldenNormalization.Versions => SemanticVersions().Replace(text, "<version>"),
                GoldenNormalization.GeneratedVars => WildcardVars().Replace(LocalVars().Replace(text, "__local__"), "$$_"),
                GoldenNormalization.Order => SortLines(text),
                _ => throw new ArgumentOutOfRangeException(nameof(steps), step, "Unknown golden normalization."),
            };
        }

        return Utf8.GetBytes(text);
    }

    // Sorts the lines ordinally; a final line terminator stays final so "a\nb\n" and "b\na\n" compare equal.
    private static string SortLines(string text)
    {
        var terminated = text.EndsWith('\n');
        var lines = (terminated ? text[..^1] : text).Split('\n');
        Array.Sort(lines, StringComparer.Ordinal);
        var sorted = string.Join('\n', lines);
        return terminated ? sorted + "\n" : sorted;
    }

    [GeneratedRegex(@"\\+", RegexOptions.CultureInvariant)]
    private static partial Regex Backslashes();

    [GeneratedRegex(@"(?<field>""timer_[A-Za-z0-9_]+""\s*:\s*)\d+", RegexOptions.CultureInvariant)]
    private static partial Regex TimerFields();

    [GeneratedRegex(@"\b(?:\d+(?:\.\d+)?(?:ns|µs|us|ms|s|m|h))+\b", RegexOptions.CultureInvariant)]
    private static partial Regex Durations();

    [GeneratedRegex(@"\bv?\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?\b", RegexOptions.CultureInvariant)]
    private static partial Regex SemanticVersions();

    [GeneratedRegex(@"__local\d+__", RegexOptions.CultureInvariant)]
    private static partial Regex LocalVars();

    [GeneratedRegex(@"\$\d+", RegexOptions.CultureInvariant)]
    private static partial Regex WildcardVars();
}
