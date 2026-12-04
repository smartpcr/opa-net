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
                    return Resolve(scalar).Value;
                default:
                    throw new MetadataException("yaml: unsupported node");
            }
        }

        // go.yaml.in/yaml/v3 decoder.scalar + resolve: the tag and JSON value a scalar decodes to. A quoted or block
        // scalar without a tag is a string; an explicit tag must agree with what the text resolves to (an int may
        // become a float), otherwise decoding fails as upstream does.
        private static (string Tag, JsonNode? Value) Resolve(YamlScalarNode scalar)
        {
            const string Prefix = "tag:yaml.org,2002:";
            var text = scalar.Value ?? string.Empty;
            var tag = scalar.Tag.IsEmpty ? string.Empty
                : scalar.Tag.IsNonSpecific ? "!"
                : scalar.Tag.Value.StartsWith(Prefix, StringComparison.Ordinal) ? "!!" + scalar.Tag.Value[Prefix.Length..]
                : scalar.Tag.Value;
            if (tag == "!!str" || (tag is "" or "!" && scalar.Style != ScalarStyle.Plain))
            {
                return ("!!str", JsonValue.Create(text));
            }

            if (tag is not ("" or "!!bool" or "!!int" or "!!float" or "!!null" or "!!timestamp"))
            {
                return (tag, JsonValue.Create(text));
            }

            var (resolved, value, number) = ResolvePlain(text, tag);
            if (tag.Length == 0 || tag == resolved)
            {
                return (resolved, value);
            }

            if (tag == "!!float" && number is long integer)
            {
                return (tag, GoFloat(integer));
            }

            throw new MetadataException($"yaml: cannot decode {resolved} `{text}` as a {tag}", 1);
        }

        // resolve.go resolve for a plain (or explicitly tagged) scalar. Number is the int64 an !!int resolved to.
        private static (string Tag, JsonNode? Value, long? Number) ResolvePlain(string text, string tag)
        {
            var hint = text.Length == 0 ? 'N' : text[0] switch
            {
                '+' or '-' => 'S',
                >= '0' and <= '9' => 'D',
                'y' or 'Y' or 'n' or 'N' or 't' or 'T' or 'f' or 'F' or 'o' or 'O' or '~' => 'M',
                '.' => '.',
                _ => '\0',
            };
            if (hint == '\0')
            {
                return ("!!str", JsonValue.Create(text), null);
            }

            switch (text)
            {
                case "" or "~" or "null" or "Null" or "NULL":
                    return ("!!null", null, null);
                case "true" or "True" or "TRUE":
                    return ("!!bool", JsonValue.Create(true), null);
                case "false" or "False" or "FALSE":
                    return ("!!bool", JsonValue.Create(false), null);
                case ".nan" or ".NaN" or ".NAN":
                    return ("!!float", JsonValue.Create(double.NaN), null);
                case ".inf" or ".Inf" or ".INF" or "+.inf" or "+.Inf" or "+.INF":
                    return ("!!float", JsonValue.Create(double.PositiveInfinity), null);
                case "-.inf" or "-.Inf" or "-.INF":
                    return ("!!float", JsonValue.Create(double.NegativeInfinity), null);
            }

            if (hint == '.' && DotFloatPattern().IsMatch(text) && ParseFinite(text) is { } dot)
            {
                return ("!!float", GoFloat(dot), null);
            }

            if (hint is 'D' or 'S')
            {
                if (tag is "" or "!!timestamp" && ParseTimestamp(text) is { } timestamp)
                {
                    return ("!!timestamp", JsonValue.Create(timestamp), null);
                }

                var plain = text.Replace("_", string.Empty, StringComparison.Ordinal);
                if (GoParseInt(plain) is { } integer)
                {
                    return ("!!int", JsonValue.Create(integer), integer);
                }

                if (GoParseUint(plain) is { } unsigned)
                {
                    return ("!!int", JsonValue.Create(unsigned), null);
                }

                if (FloatPattern().IsMatch(plain) && ParseFinite(plain) is { } real)
                {
                    return ("!!float", GoFloat(real), null);
                }
            }

            return ("!!str", JsonValue.Create(text), null);
        }

        // strconv.ParseFloat fails (ErrRange) on overflow, so such text stays a string.
        private static double? ParseFinite(string text) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : null;

        // strconv.ParseInt(s, 0, 64).
        private static long? GoParseInt(string text)
        {
            var negative = text.StartsWith('-');
            var magnitude = GoParseUint(text.Length > 0 && text[0] is '+' or '-' ? text[1..] : text);
            return magnitude switch
            {
                null => null,
                { } m when negative && m <= 1UL << 63 => unchecked((long)(0UL - m)),
                { } m when !negative && m <= long.MaxValue => (long)m,
                _ => null,
            };
        }

        // strconv.ParseUint(s, 0, 64): 0b/0o/0x prefixes and a leading 0 for octal.
        private static ulong? GoParseUint(string text)
        {
            if (text.Length == 0)
            {
                return null;
            }

            var (radix, digits) = text[0] != '0' ? (10, text)
                : text.Length >= 3 && text[1] is 'b' or 'B' ? (2, text[2..])
                : text.Length >= 3 && text[1] is 'o' or 'O' ? (8, text[2..])
                : text.Length >= 3 && text[1] is 'x' or 'X' ? (16, text[2..])
                : (8, text[1..]);
            ulong value = 0;
            foreach (var c in digits)
            {
                var digit = c switch
                {
                    >= '0' and <= '9' => c - '0',
                    >= 'a' and <= 'z' => c - 'a' + 10,
                    >= 'A' and <= 'Z' => c - 'A' + 10,
                    _ => int.MaxValue,
                };
                if (digit >= radix || value > (ulong.MaxValue - (ulong)digit) / (ulong)radix)
                {
                    return null;
                }

                value = (value * (ulong)radix) + (ulong)digit;
            }

            return value;
        }

        // A float64 as encoding/json writes it: shortest round-trip digits, exponent form outside [1e-6, 1e21).
        private static JsonNode GoFloat(double value)
        {
            if (!double.IsFinite(value))
            {
                return JsonValue.Create(value);
            }

            var abs = Math.Abs(value);
            var r = abs.ToString("R", CultureInfo.InvariantCulture);
            var e = r.IndexOf('E', StringComparison.Ordinal);
            var mantissa = e < 0 ? r : r[..e];
            var exponent = e < 0 ? 0 : int.Parse(r[(e + 1)..], CultureInfo.InvariantCulture);
            var point = mantissa.IndexOf('.', StringComparison.Ordinal);
            var digits = point < 0 ? mantissa : mantissa.Remove(point, 1);
            var position = (point < 0 ? mantissa.Length : point) + exponent;
            var lead = 0;
            while (lead < digits.Length - 1 && digits[lead] == '0')
            {
                lead++;
            }

            digits = digits[lead..].TrimEnd('0');
            position -= lead;
            if (digits.Length == 0)
            {
                digits = "0";
                position = 1;
            }

            string text;
            if (abs != 0 && (abs < 1e-6 || abs >= 1e21))
            {
                var power = position - 1;
                text = (digits.Length > 1 ? $"{digits[0]}.{digits[1..]}" : digits)
                    + (power < 0 ? "e-" : "e+") + Math.Abs(power).ToString(power < 0 ? "0" : "00", CultureInfo.InvariantCulture);
            }
            else if (position <= 0)
            {
                text = "0." + new string('0', -position) + digits;
            }
            else
            {
                text = position >= digits.Length
                    ? digits + new string('0', position - digits.Length)
                    : $"{digits[..position]}.{digits[position..]}";
            }

            return JsonNode.Parse((double.IsNegative(value) ? "-" : string.Empty) + text)!;
        }

        // resolve.go parseTimestamp: the formats yaml.v3 accepts, as time.Time marshals them (RFC 3339 with
        // nanoseconds, trailing zeros dropped). Dates need four year digits; month, day and time fields one or two.
        private static string? ParseTimestamp(string text)
        {
            var m = TimestampPattern().Match(text);
            if (!m.Success)
            {
                return null;
            }

            int Num(string group) => m.Groups[group].Success ? int.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture) : 0;
            var (year, month, day) = (Num("y"), Num("mo"), Num("d"));
            var (hour, minute, second) = (Num("h"), Num("mi"), Num("s"));
            var hasTime = m.Groups["h"].Success;
            var zoned = m.Groups["zone"].Success;
            var daysInMonth = month == 2 ? (year % 4 == 0 && (year % 100 != 0 || year % 400 == 0) ? 29 : 28)
                : month is >= 1 and <= 12 ? DateTime.DaysInMonth(2001, month) : 0;
            var spaced = m.Groups["sep"].Value.StartsWith(' ');
            if (month is < 1 or > 12 || day < 1 || day > daysInMonth
                || hour > 23 || minute > 59 || second > 59 || (hasTime && spaced == zoned))
            {
                return null;
            }

            var fraction = m.Groups["f"].Value;
            fraction = (fraction.Length > 9 ? fraction[..9] : fraction).TrimEnd('0');
            var zone = m.Groups["zone"].Value;
            var offsetHours = zone is "" or "Z" ? 0 : int.Parse(zone[1..3], CultureInfo.InvariantCulture);
            var offsetMinutes = zone is "" or "Z" ? 0 : int.Parse(zone[4..6], CultureInfo.InvariantCulture);
            if (offsetHours > 24 || offsetMinutes > 60)
            {
                return null;
            }

            var suffix = offsetHours == 0 && offsetMinutes == 0 ? "Z" : zone;
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{year:D4}-{month:D2}-{day:D2}T{hour:D2}:{minute:D2}:{second:D2}{(fraction.Length > 0 ? "." + fraction : string.Empty)}{suffix}");
        }

        // How gopkg.in/yaml names a node in an unmarshal error: "!!int `7`", "!!seq".
        private static string Describe(YamlNode node) => node switch
        {
            YamlScalarNode scalar => $"{Resolve(scalar).Tag} `{scalar.Value}`",
            YamlSequenceNode => "!!seq",
            _ => "!!map",
        };

        [GeneratedRegex(@"^(?<head>[A-Za-z_][A-Za-z0-9_]*)(?<seg>\.[A-Za-z_][A-Za-z0-9_]*|\[""(?:[^""\\]|\\.)*""\]|\[[0-9]+\])*$")]
        private static partial Regex RefPattern();

        // resolve.go yamlStyleFloat.
        [GeneratedRegex(@"^[-+]?(\.[0-9]+|[0-9]+(\.[0-9]*)?)([eE][-+]?[0-9]+)?$")]
        private static partial Regex FloatPattern();

        // What strconv.ParseFloat accepts after a leading '.' (no underscores without a base prefix).
        [GeneratedRegex(@"^\.[0-9]+([eE][-+]?[0-9]+)?$")]
        private static partial Regex DotFloatPattern();

        // yaml.v3 allowedTimestampFormats: 2006-1-2T15:4:5.999999999Z07:00 (T or t), 2006-1-2 15:4:5.999999999, 2006-1-2.
        [GeneratedRegex(@"^(?<y>[0-9]{4})-(?<mo>[0-9]{1,2})-(?<d>[0-9]{1,2})(?:(?<sep>[Tt]| +)(?<h>[0-9]{1,2}):(?<mi>[0-9]{1,2}):(?<s>[0-9]{1,2})(?:[.,](?<f>[0-9]+))?(?<zone>Z|[-+][0-9]{2}:[0-9]{2})?)?$")]
        private static partial Regex TimestampPattern();
    }
}
