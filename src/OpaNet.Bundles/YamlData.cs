// -----------------------------------------------------------------------
// <copyright file="YamlData.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Bundles;

using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using OpaNet.Rego.Runtime;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

/// <summary>
/// Converts a <c>data.yaml</c> document to the <see cref="RegoValue"/> OPA's YAML-to-JSON loading produces, resolving
/// plain scalars with the YAML 1.2 core schema and honoring explicit core tags (<c>!!str</c>, <c>!!int</c>, ...).
/// </summary>
internal static partial class YamlData
{
    private const string CoreTagPrefix = "tag:yaml.org,2002:";

    /// <summary>Parses a single-document YAML file; an empty file is <c>null</c>.</summary>
    /// <exception cref="RegoBundleException">The YAML is invalid, has several documents, or holds a value JSON cannot represent.</exception>
    public static RegoValue Parse(string text, string path)
    {
        try
        {
            var stream = new YamlStream();
            try
            {
                stream.Load(new StringReader(text));
            }
            catch (InvalidOperationException ex)
            {
                // YamlDotNet's parser throws this, not a YamlException, for some unclosed flow collections ("r: {\nu: !x y").
                throw new InvalidDataException(ex.Message, ex);
            }

            return stream.Documents.Count switch
            {
                0 => RegoNull.Instance,
                1 => ToValue(stream.Documents[0].RootNode, new Expansion()),
                _ => throw new InvalidDataException("expected a single YAML document"),
            };
        }
        catch (Exception ex) when (ex is YamlException or InvalidDataException)
        {
            throw new RegoBundleException($"bundle file '{path}' is not valid YAML data: {ex.Message}", ex);
        }
    }

    // `expansion.Active` holds the collections on the current traversal path (by reference): an alias back to one of them is a
    // cycle JSON cannot represent, while an alias to a sibling or earlier node is an ordinary shared value. Every shared
    // value is expanded in full, so `expansion` bounds the total: a document without aliases produces exactly one value
    // per distinct node and is never rejected, while an alias bomb fails after about MinBudget values.
    private static RegoValue ToValue(YamlNode node, Expansion expansion)
    {
        expansion.Count(node);
        if (node is YamlScalarNode scalar)
        {
            return ToScalar(scalar);
        }

        if (node is not (YamlMappingNode or YamlSequenceNode))
        {
            throw new InvalidDataException($"unsupported YAML node {node.NodeType} at {node.Start}");
        }

        if (!expansion.Active.Add(node))
        {
            throw new InvalidDataException($"recursive YAML alias at {node.Start}");
        }

        try
        {
            return node switch
            {
                YamlMappingNode mapping => new RegoObject(mapping.Children.Select(e => KeyValuePair.Create<RegoValue, RegoValue>(
                    ToKey(e.Key, expansion), ToValue(e.Value, expansion))).ToArray()),
                _ => new RegoArray(((YamlSequenceNode)node).Children.Select(c => ToValue(c, expansion)).ToArray()),
            };
        }
        finally
        {
            expansion.Active.Remove(node);
        }
    }

    // A mapping key is a value the document produces from its own node, counted like any other.
    private static RegoString ToKey(YamlNode node, Expansion expansion)
    {
        expansion.Count(node);
        return new RegoString(node is YamlScalarNode { Value: { } key } ? key : throw new InvalidDataException($"non-scalar key at {node.Start}"));
    }

    private static RegoValue ToScalar(YamlScalarNode scalar)
    {
        var text = scalar.Value ?? string.Empty;
        var tag = scalar.Tag.IsEmpty ? null : scalar.Tag.Value;
        if (tag is not null && tag.StartsWith(CoreTagPrefix, StringComparison.Ordinal))
        {
            tag = tag[CoreTagPrefix.Length..];
        }

        // An explicit !!str or the non-specific '!' tag, or any quoted/block style without a tag, is a string.
        if (tag is "str" or "!" || (tag is null && scalar.Style is not ScalarStyle.Plain))
        {
            return new RegoString(text);
        }

        var value = ResolvePlain(scalar, text);
        return tag switch
        {
            null => value,
            "null" when value is RegoNull => value,
            "bool" when value is RegoBoolean => value,
            "int" when value is RegoNumber && !text.Contains('.', StringComparison.Ordinal) && !IsDecimalExponent(text) => value,
            "float" when value is RegoNumber => value,
            "null" or "bool" or "int" or "float" => throw new InvalidDataException($"'{text}' at {scalar.Start} is not a valid !!{tag}"),
            _ => throw new InvalidDataException($"unsupported YAML tag '{scalar.Tag.Value}' at {scalar.Start}"),
        };
    }

    private static bool IsDecimalExponent(string text) =>
        !text.Contains("0x", StringComparison.OrdinalIgnoreCase) && text.Contains('e', StringComparison.OrdinalIgnoreCase);

    // YAML 1.2 core schema resolution (https://yaml.org/spec/1.2.2/#1032-tag-resolution).
    private static RegoValue ResolvePlain(YamlScalarNode scalar, string text)
    {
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

        return YamlSpecialFloat().IsMatch(text)
            ? throw new InvalidDataException($"'{text}' at {scalar.Start} has no JSON representation")
            : new RegoString(text);
    }

    [GeneratedRegex(@"^-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][-+]?[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex JsonNumber();

    [GeneratedRegex(@"^[-+]?(?:(?<base>0x)(?<digits>[0-9a-fA-F]+)|(?<base>0o)(?<digits>[0-7]+)|(?<digits>[0-9]+))$", RegexOptions.CultureInvariant)]
    private static partial Regex YamlInteger();

    [GeneratedRegex(@"^[-+]?(?=\.?[0-9])(?<int>[0-9]*)(?:\.(?<frac>[0-9]*))?(?<exp>[eE][-+]?[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex YamlFloat();

    [GeneratedRegex(@"^(?:[-+]?\.(?:inf|Inf|INF)|\.(?:nan|NaN|NAN))$", RegexOptions.CultureInvariant)]
    private static partial Regex YamlSpecialFloat();

    /// <summary>The traversal state of one document: the collections on the current path and the expansion budget.</summary>
    private sealed class Expansion
    {
        /// <summary>Values produced before the budget applies at all.</summary>
        public const int MinBudget = 100_000;

        /// <summary>Values allowed per distinct node seen, once <see cref="MinBudget"/> is exceeded.</summary>
        public const int PerNodeBudget = 10;

        private readonly HashSet<YamlNode> seen = new(ReferenceEqualityComparer.Instance);
        private long produced;

        public HashSet<YamlNode> Active { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>Counts one value produced from <paramref name="node"/>; a node reached again through an alias counts again.</summary>
        /// <exception cref="InvalidDataException">The values produced exceed both budgets.</exception>
        public void Count(YamlNode node)
        {
            this.seen.Add(node);
            this.produced++;
            if (this.produced > MinBudget && this.produced > (long)PerNodeBudget * this.seen.Count)
            {
                throw new InvalidDataException(
                    $"YAML alias expansion at {node.Start} exceeds the limit: {this.produced} values from {this.seen.Count} distinct nodes");
            }
        }
    }
}