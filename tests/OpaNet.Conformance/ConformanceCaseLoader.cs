// -----------------------------------------------------------------------
// <copyright file="ConformanceCaseLoader.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using OpaNet.Rego.Runtime;
using OpaNet.TestFixtures;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

/// <summary>
/// Loads corpus YAML files into <see cref="ConformanceCase"/> records with YamlDotNet's representation model.
/// Every field the corpus uses is mapped; an unknown field fails the load, so corpus drift on a re-vendor is
/// caught instead of silently ignored. Plain scalars are typed by the YAML 1.2 core schema (so <c>on</c> and
/// <c>y</c> stay strings, as the corpus expects); quoted and block scalars are always strings.
/// </summary>
public static partial class ConformanceCaseLoader
{
    private const string CoreTagPrefix = "tag:yaml.org,2002:";

    private static readonly HashSet<string> KnownFields =
    [
        "note", "query", "modules", "data", "input", "input_term", "want_result", "want_error_code",
        "want_error", "strict_error", "sort_bindings", "ignore_generated_vars", "skip",
    ];

    /// <summary>
    /// Loads every <c>.yaml</c>/<c>.yml</c> file of <paramref name="corpus"/> (path -> UTF-8 bytes, as returned by
    /// <see cref="EmbeddedCorpus.Load()"/>) in ordinal path order.
    /// </summary>
    /// <exception cref="InvalidDataException">A file does not deserialize; the message names the file.</exception>
    public static IReadOnlyList<ConformanceCase> LoadAll(IReadOnlyDictionary<string, byte[]> corpus)
    {
        ArgumentNullException.ThrowIfNull(corpus);

        var cases = new List<ConformanceCase>();
        foreach (var file in corpus.Keys.Where(IsYaml).OrderBy(k => k, StringComparer.Ordinal))
        {
            cases.AddRange(Load(file, EmbeddedCorpus.Text(corpus[file])));
        }

        return cases;
    }

    /// <summary>Loads the cases of one corpus file.</summary>
    /// <exception cref="InvalidDataException">The text is not a valid corpus file; the message names the file.</exception>
    public static IReadOnlyList<ConformanceCase> Load(string file, string yaml)
    {
        ArgumentException.ThrowIfNullOrEmpty(file);
        ArgumentNullException.ThrowIfNull(yaml);

        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(yaml));
            if (stream.Documents.Count != 1 || stream.Documents[0].RootNode is not YamlMappingNode root)
            {
                throw new InvalidDataException("expected exactly one document whose root is a mapping");
            }

            YamlSequenceNode? list = null;
            foreach (var (key, value) in root.Children)
            {
                list = ScalarText(key) == "cases"
                    ? value as YamlSequenceNode ?? throw new InvalidDataException("'cases' must be a sequence")
                    : throw new InvalidDataException($"unknown top-level field '{ScalarText(key)}'");
            }

            if (list is null)
            {
                throw new InvalidDataException("missing 'cases'");
            }

            var cases = new List<ConformanceCase>(list.Children.Count);
            var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var index = 0; index < list.Children.Count; index++)
            {
                var testCase = ReadCase(file, index, list.Children[index]);
                var seen = occurrences[testCase.Note] = occurrences.GetValueOrDefault(testCase.Note) + 1;
                cases.Add(seen == 1 ? testCase : testCase with { Id = $"{testCase.Id} ({seen})" });
            }

            return cases;
        }
        catch (Exception ex) when (ex is YamlException or InvalidDataException or FormatException or OverflowException or ArgumentException)
        {
            throw new InvalidDataException($"{file}: {ex.Message}", ex);
        }
    }

    /// <summary>Converts a YAML node to the <see cref="RegoValue"/> OPA's YAML-to-JSON loading would produce.</summary>
    public static RegoValue ToValue(YamlNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node switch
        {
            YamlMappingNode mapping => new RegoObject(mapping.Children.Select(e =>
                new KeyValuePair<RegoValue, RegoValue>(new RegoString(ScalarText(e.Key)), ToValue(e.Value)))),
            YamlSequenceNode sequence => new RegoArray(sequence.Children.Select(ToValue)),
            YamlScalarNode scalar => ToScalarValue(scalar),
            _ => throw new InvalidDataException($"unsupported YAML node {node.NodeType} at {node.Start}"),
        };
    }

    private static bool IsYaml(string path) =>
        path.EndsWith(".yaml", StringComparison.Ordinal) || path.EndsWith(".yml", StringComparison.Ordinal);

    private static ConformanceCase ReadCase(string file, int index, YamlNode node)
    {
        if (node is not YamlMappingNode mapping)
        {
            throw new InvalidDataException($"case {index} is not a mapping");
        }

        var fields = new Dictionary<string, YamlNode>(StringComparer.Ordinal);
        foreach (var (key, value) in mapping.Children)
        {
            var name = ScalarText(key);
            if (!KnownFields.Contains(name))
            {
                throw new InvalidDataException($"case {index} has unknown field '{name}'");
            }

            fields[name] = value;
        }

        var note = RequiredString(fields, "note", index);
        return new ConformanceCase
        {
            File = file,
            Index = index,
            Id = $"{file}#{note}",
            Note = note,
            Query = RequiredString(fields, "query", index),
            Modules = fields.TryGetValue("modules", out var modules) ? StringList(modules, "modules", index) : [],
            Data = OptionalValue(fields, "data") switch
            {
                null or RegoNull => null,
                RegoObject data => data,
                _ => throw new InvalidDataException($"case {index}: 'data' must be a mapping"),
            },
            Input = OptionalValue(fields, "input"),
            InputTerm = OptionalString(fields, "input_term", index),
            WantResult = fields.TryGetValue("want_result", out var want) ? Rows(want, index) : null,
            WantErrorCode = OptionalString(fields, "want_error_code", index),
            WantError = OptionalString(fields, "want_error", index),
            StrictError = Flag(fields, "strict_error", index),
            SortBindings = Flag(fields, "sort_bindings", index),
            IgnoreGeneratedVars = Flag(fields, "ignore_generated_vars", index),
            Skip = Flag(fields, "skip", index),
        };
    }

    private static string RequiredString(Dictionary<string, YamlNode> fields, string name, int index) =>
        OptionalString(fields, name, index) ?? throw new InvalidDataException($"case {index} is missing '{name}'");

    private static string? OptionalString(Dictionary<string, YamlNode> fields, string name, int index) =>
        !fields.TryGetValue(name, out var node) ? null
        : node is YamlScalarNode scalar ? scalar.Value ?? string.Empty
        : throw new InvalidDataException($"case {index}: '{name}' must be a scalar");

    private static RegoValue? OptionalValue(Dictionary<string, YamlNode> fields, string name) =>
        fields.TryGetValue(name, out var node) ? ToValue(node) : null;

    private static bool Flag(Dictionary<string, YamlNode> fields, string name, int index) =>
        OptionalValue(fields, name) switch
        {
            null => false,
            RegoBoolean flag => flag.Value,
            _ => throw new InvalidDataException($"case {index}: '{name}' must be a boolean"),
        };

    private static IReadOnlyList<string> StringList(YamlNode node, string name, int index) =>
        node is YamlSequenceNode sequence && sequence.Children.All(c => c is YamlScalarNode)
            ? sequence.Children.Select(c => ((YamlScalarNode)c).Value ?? string.Empty).ToArray()
            : throw new InvalidDataException($"case {index}: '{name}' must be a sequence of strings");

    private static IReadOnlyList<RegoObject> Rows(YamlNode node, int index) =>
        ToValue(node) is RegoArray rows && rows.All(r => r is RegoObject)
            ? rows.Cast<RegoObject>().ToArray()
            : throw new InvalidDataException($"case {index}: 'want_result' must be a sequence of mappings");

    private static string ScalarText(YamlNode node) =>
        node is YamlScalarNode { Value: { } text } ? text
        : throw new InvalidDataException($"expected a scalar key at {node.Start}");

    private static RegoValue ToScalarValue(YamlScalarNode scalar)
    {
        var text = scalar.Value ?? string.Empty;
        var tag = scalar.Tag.IsEmpty ? null : scalar.Tag.Value;
        if (tag is not null && tag.StartsWith(CoreTagPrefix, StringComparison.Ordinal))
        {
            tag = tag[CoreTagPrefix.Length..];
        }

        if (tag is "str" || (tag is null && scalar.Style is not ScalarStyle.Plain))
        {
            return new RegoString(text);
        }

        if (tag is not (null or "null" or "bool" or "int" or "float"))
        {
            throw new InvalidDataException($"unsupported YAML tag '{scalar.Tag.Value}' at {scalar.Start}");
        }

        // YAML 1.2 core schema resolution (https://yaml.org/spec/1.2.2/#1032-tag-resolution).
        if (text is "" or "~" or "null" or "Null" or "NULL")
        {
            return RegoNull.Instance;
        }

        if (text is "true" or "True" or "TRUE" or "false" or "False" or "FALSE")
        {
            return RegoBoolean.Of(text[0] is 't' or 'T');
        }

        if (JsonNumber().IsMatch(text))
        {
            return RegoNumber.Parse(text);
        }

        if (YamlInteger().Match(text) is { Success: true } integer)
        {
            var digits = integer.Groups["digits"].Value;
            var value = integer.Groups["base"].Value switch
            {
                "0x" => BigInteger.Parse("0" + digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture),
                "0o" => digits.Aggregate(BigInteger.Zero, (acc, d) => (acc * 8) + (d - '0')),
                _ => BigInteger.Parse(digits, CultureInfo.InvariantCulture),
            };
            return RegoNumber.Parse((text.StartsWith('-') ? -value : value).ToString(CultureInfo.InvariantCulture));
        }

        if (YamlFloat().Match(text) is { Success: true } real)
        {
            var whole = real.Groups["int"].Value.TrimStart('0');
            var fraction = real.Groups["frac"].Value;
            var literal = (whole.Length == 0 ? "0" : whole) + (fraction.Length == 0 ? string.Empty : "." + fraction);
            return RegoNumber.Parse((text.StartsWith('-') ? "-" : string.Empty) + literal + real.Groups["exp"].Value);
        }

        if (YamlSpecialFloat().IsMatch(text))
        {
            throw new InvalidDataException($"'{text}' at {scalar.Start} has no JSON representation");
        }

        return tag is null or "str"
            ? new RegoString(text)
            : throw new InvalidDataException($"'{text}' at {scalar.Start} is not a valid !!{tag}");
    }

    [GeneratedRegex(@"^-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][-+]?[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex JsonNumber();

    [GeneratedRegex(@"^[-+]?(?:(?<base>0x)(?<digits>[0-9a-fA-F]+)|(?<base>0o)(?<digits>[0-7]+)|(?<digits>[0-9]+))$", RegexOptions.CultureInvariant)]
    private static partial Regex YamlInteger();

    [GeneratedRegex(@"^[-+]?(?=\.?[0-9])(?<int>[0-9]*)(?:\.(?<frac>[0-9]*))?(?<exp>[eE][-+]?[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex YamlFloat();

    [GeneratedRegex(@"^(?:[-+]?\.(?:inf|Inf|INF)|\.(?:nan|NaN|NAN))$", RegexOptions.CultureInvariant)]
    private static partial Regex YamlSpecialFloat();
}
