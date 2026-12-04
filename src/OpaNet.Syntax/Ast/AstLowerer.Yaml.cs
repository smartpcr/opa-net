// -----------------------------------------------------------------------
// <copyright file="AstLowerer.Yaml.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Ast;

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OpaNet.Rego.Syntax;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

/// <content>The YAML of a <c># METADATA</c> block (parser.go metadataParser.Parse).</content>
public static partial class AstLowerer
{
    private sealed class RawAnnotation
    {
        public string? Scope { get; set; }

        public string? Title { get; set; }

        public bool Entrypoint { get; set; }

        public string? Description { get; set; }

        public List<string> Organizations { get; } = [];

        public List<RelatedResourceAnnotation> RelatedResources { get; } = [];

        public List<AuthorAnnotation> Authors { get; } = [];

        public List<SchemaAnnotation> Schemas { get; } = [];

        public JsonObject? Custom { get; set; }
    }

    // Line is the 1-based YAML line the error refers to (the block's comment index); 0 means the METADATA line.
    private sealed class MetadataException(string message, long line = 0) : Exception(message)
    {
        public long Line { get; } = line;
    }

    private sealed partial class MetadataBinder
    {
        private RawAnnotation? Parse(List<(Comment Comment, int Row, int Col, string Text)> block)
        {
            var location = block[0].Comment.Location!;
            var yaml = new StringBuilder();
            foreach (var line in block.Skip(1))
            {
                yaml.Append(line.Text.StartsWith(' ') ? line.Text[1..] : line.Text).Append('\n');
            }

            if (string.IsNullOrWhiteSpace(yaml.ToString()))
            {
                this.Report(location, "expected METADATA block, found whitespace");
                return null;
            }

            try
            {
                var stream = new YamlStream();
                stream.Load(new StringReader(yaml.ToString()));
                var root = stream.Documents.Count == 0 ? null : stream.Documents[0].RootNode;
                return root switch
                {
                    YamlMappingNode map => ParseFields(map),
                    YamlScalarNode { Style: ScalarStyle.Plain, Value: "" or "~" or "null" } => new RawAnnotation(),
                    _ => throw new MetadataException("yaml: unmarshal errors: cannot unmarshal into annotations"),
                };
            }
            catch (YamlException e)
            {
                // The YAML's line N is the block's comment N (the METADATA line is line 0).
                var line = (int)Math.Min(e.Start.Line, block.Count - 1);
                var at = line > 0 ? block[line].Comment.Location! : location;
                this.Report(at, $"yaml: line {e.Start.Line}: {e.InnerException?.Message ?? e.Message}");
                return null;
            }
            catch (MetadataException e)
            {
                var line = (int)Math.Min(e.Line, block.Count - 1);
                this.Report(line > 0 ? block[line].Comment.Location! : location, e.Message);
                return null;
            }
        }

        private static RawAnnotation ParseFields(YamlMappingNode map)
        {
            var raw = new RawAnnotation();
            foreach (var (keyNode, value) in map.Children)
            {
                switch (Scalar(keyNode))
                {
                    case "scope":
                        raw.Scope = Scalar(value);
                        break;
                    case "title":
                        raw.Title = Scalar(value);
                        break;
                    case "description":
                        raw.Description = Scalar(value);
                        break;
                    case "entrypoint":
                        raw.Entrypoint = ToJson(value) is JsonValue v && v.TryGetValue<bool>(out var b)
                            ? b
                            : throw new MetadataException("yaml: unmarshal errors: cannot unmarshal entrypoint into bool");
                        break;
                    case "organizations":
                        raw.Organizations.AddRange(Sequence(value).Select(Scalar).OfType<string>());
                        break;
                    case "related_resources":
                        raw.RelatedResources.AddRange(Sequence(value).Select(ParseRelatedResource));
                        break;
                    case "authors":
                        raw.Authors.AddRange(Sequence(value).Select(ParseAuthor));
                        break;
                    case "schemas":
                        raw.Schemas.AddRange(Sequence(value).Select(ParseSchema));
                        break;
                    case "custom":
                        // gopkg.in/yaml rejects anything but a mapping (or null) for the map[string]any field.
                        raw.Custom = ToJson(value) switch
                        {
                            JsonObject obj => obj,
                            null => null,
                            _ => throw new MetadataException(
                                $"yaml: unmarshal errors:\n  line {value.Start.Line}: cannot unmarshal {Describe(value)} into map[string]interface {{}}",
                                value.Start.Line),
                        };
                        break;
                }
            }

            return raw;
        }

        private static IEnumerable<YamlNode> Sequence(YamlNode node) => node switch
        {
            YamlSequenceNode sequence => sequence.Children,
            YamlScalarNode { Style: ScalarStyle.Plain, Value: "" or "~" or "null" } => [],
            _ => throw new MetadataException("yaml: unmarshal errors: expected a sequence"),
        };

        private static string? Scalar(YamlNode node) => node switch
        {
            YamlScalarNode { Style: ScalarStyle.Plain, Value: "~" or "null" } => null,
            YamlScalarNode scalar => scalar.Value,
            _ => throw new MetadataException("yaml: unmarshal errors: expected a string"),
        };

        private static SchemaAnnotation ParseSchema(YamlNode pair)
        {
            if (pair is not YamlMappingNode { Children.Count: > 0 } map)
            {
                throw new MetadataException("yaml: unmarshal errors: expected a schema map");
            }

            var (key, value) = map.Children.First();
            var path = ParseRef(Scalar(key) ?? string.Empty) ?? throw new MetadataException("invalid document reference");
            return value switch
            {
                YamlScalarNode scalar => new SchemaAnnotation
                {
                    Path = path,
                    Schema = (scalar.Value is { } s ? ParseRef(s) : null) is { Terms: [{ Value: Var { Name: "schema" } }, ..] } schema
                        ? schema
                        : throw new MetadataException("invalid schema reference"),
                },
                YamlMappingNode definition => new SchemaAnnotation { Path = path, Definition = ToJson(definition) },
                _ => throw new MetadataException($"invalid schema declaration for path \"{Scalar(key)}\""),
            };
        }

        private static AuthorAnnotation ParseAuthor(YamlNode node)
        {
            if (node is YamlMappingNode map)
            {
                var name = Field(map, "name");
                var email = Field(map, "email");
                return name.Length > 0 || email.Length > 0
                    ? new AuthorAnnotation(name, email.Length > 0 ? email : null)
                    : throw new MetadataException("invalid author definition: 'name' and/or 'email' values required in object");
            }

            var parts = (Scalar(node) ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                throw new MetadataException("invalid author definition: author is an empty string");
            }

            var trailing = parts[^1];
            if (trailing.Length >= 2 && trailing.StartsWith('<') && trailing.EndsWith('>'))
            {
                var mail = trailing[1..^1];
                return new AuthorAnnotation(string.Join(' ', parts[..^1]), mail.Length > 0 ? mail : null);
            }

            return new AuthorAnnotation(string.Join(' ', parts), null);
        }

        private static RelatedResourceAnnotation ParseRelatedResource(YamlNode node)
        {
            if (node is YamlMappingNode map)
            {
                var reference = Field(map, "ref");
                var description = Field(map, "description");
                return reference.Length > 0
                    ? new RelatedResourceAnnotation(reference, description.Length > 0 ? description : null)
                    : throw new MetadataException("invalid related-resource definition: 'ref' value required in object");
            }

            var url = Scalar(node);
            return string.IsNullOrEmpty(url)
                ? throw new MetadataException("invalid related-resource definition: ref URL may not be empty string")
                : new RelatedResourceAnnotation(url, null);
        }

        private static string Field(YamlMappingNode map, string name) =>
            map.Children.TryGetValue(new YamlScalarNode(name), out var value) && value is YamlScalarNode s ? (s.Value ?? string.Empty).Trim() : string.Empty;

        // A dotted reference such as `input.x` or `schema["a-b"]`, as ast.ParseRef reads it.
        private static Ref? ParseRef(string text)
        {
            var match = RefPattern().Match(text.Trim());
            if (!match.Success)
            {
                return null;
            }

            var terms = new List<Term> { new(new Var(match.Groups["head"].Value)) };
            foreach (Capture segment in match.Groups["seg"].Captures)
            {
                var s = segment.Value;
                AstValue value = s[0] == '.'
                    ? new StringValue(s[1..])
                    : s[1] == '"'
                        ? new StringValue(Lexer.DecodeStringLiteral(s[1..^1]) ?? s[2..^2])
                        : new NumberValue(s[1..^1]);
                terms.Add(new Term(value));
            }

            return new Ref(terms);
        }

        // YAML 1.2 core schema scalars become JSON booleans, numbers and nulls; everything else is a string.
        private static JsonNode? ToJson(YamlNode node)
        {
            switch (node)
            {
                case YamlMappingNode map:
                    var obj = new JsonObject();
                    foreach (var (k, v) in map.Children)
                    {
                        obj[Scalar(k) ?? "null"] = ToJson(v);
                    }

                    return obj;
                case YamlSequenceNode sequence:
                    return new JsonArray([.. sequence.Children.Select(ToJson)]);
                case YamlScalarNode scalar:
                    var text = scalar.Value ?? string.Empty;
                    return ResolveTag(scalar) switch
                    {
                        "!!null" => null,
                        "!!bool" => JsonValue.Create(ParseBool(text) ?? throw Unmarshal(scalar, "bool")),
                        "!!int" => ParseInt(text) is { } l ? JsonValue.Create(l) : throw Unmarshal(scalar, "int"),
                        "!!float" => ParseFloat(text) is { } d ? JsonValue.Create(d) : throw Unmarshal(scalar, "float"),
                        _ => JsonValue.Create(text),
                    };
                default:
                    throw new MetadataException("yaml: unsupported node");
            }
        }

        // The YAML tag a scalar resolves to: an explicit `!!tag` wins, a quoted or block scalar (or the
        // non-specific `!` tag) is a string, and a plain scalar is resolved from its text.
        private static string ResolveTag(YamlScalarNode scalar)
        {
            const string Prefix = "tag:yaml.org,2002:";
            if (!scalar.Tag.IsEmpty && !scalar.Tag.IsNonSpecific)
            {
                var tag = scalar.Tag.Value;
                return tag.StartsWith(Prefix, StringComparison.Ordinal) ? "!!" + tag[Prefix.Length..] : tag;
            }

            if (scalar.Style != ScalarStyle.Plain || scalar.Tag.IsNonSpecific)
            {
                return "!!str";
            }

            var text = scalar.Value ?? string.Empty;
            return text is "" or "~" or "null" or "Null" or "NULL" ? "!!null"
                : ParseBool(text) is not null ? "!!bool"
                : ParseInt(text) is not null ? "!!int"
                : ParseFloat(text) is not null ? "!!float"
                : "!!str";
        }

        private static bool? ParseBool(string text) => text switch
        {
            "true" or "True" or "TRUE" => true,
            "false" or "False" or "FALSE" => false,
            _ => null,
        };

        private static long? ParseInt(string text) =>
            IntPattern().IsMatch(text) && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l) ? l : null;

        private static double? ParseFloat(string text) =>
            FloatPattern().IsMatch(text) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

        private static MetadataException Unmarshal(YamlScalarNode scalar, string type) => new(
            $"yaml: unmarshal errors:\n  line {scalar.Start.Line}: cannot unmarshal {Describe(scalar)} into {type}",
            scalar.Start.Line);

        // How gopkg.in/yaml names a node in an unmarshal error: "!!int `7`", "!!seq".
        private static string Describe(YamlNode node) => node switch
        {
            YamlScalarNode scalar => $"{ResolveTag(scalar)} `{scalar.Value}`",
            YamlSequenceNode => "!!seq",
            _ => "!!map",
        };

        [GeneratedRegex(@"^(?<head>[A-Za-z_][A-Za-z0-9_]*)(?<seg>\.[A-Za-z_][A-Za-z0-9_]*|\[""(?:[^""\\]|\\.)*""\]|\[[0-9]+\])*$")]
        private static partial Regex RefPattern();

        [GeneratedRegex(@"^[-+]?[0-9]+$")]
        private static partial Regex IntPattern();

        [GeneratedRegex(@"^[-+]?(\.[0-9]+|[0-9]+(\.[0-9]*)?)([eE][-+]?[0-9]+)?$")]
        private static partial Regex FloatPattern();
    }
}
