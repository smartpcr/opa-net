// -----------------------------------------------------------------------
// <copyright file="RegoJson.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

/// <summary>
/// JSON conversion for <see cref="RegoValue"/>. Reading keeps each number's literal text
/// (<see cref="RegoNumber.RawText"/>) so <c>1e400</c> round-trips unchanged; writing emits object keys
/// in sorted order and sets as sorted arrays.
/// </summary>
public static class RegoJson
{
    /// <summary>Maximum nesting depth accepted by <see cref="Parse(ReadOnlySpan{byte})"/>.</summary>
    public const int DefaultMaxDepth = 512;

    private static readonly JsonWriterOptions CompactWriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        SkipValidation = false,
    };

    /// <summary>
    /// Reads one complete JSON value. The reader is advanced first if it has not read a token yet (or sits on a
    /// property name); on return it is positioned on the value's last token. The reader must hold the whole value.
    /// </summary>
    /// <exception cref="JsonException">The input is not valid JSON, is truncated, or has an out-of-range number.</exception>
    public static RegoValue Read(ref Utf8JsonReader reader)
    {
        if (reader.TokenType is JsonTokenType.None or JsonTokenType.PropertyName)
        {
            Advance(ref reader);
        }

        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return RegoNull.Instance;
            case JsonTokenType.True:
                return RegoBoolean.True;
            case JsonTokenType.False:
                return RegoBoolean.False;
            case JsonTokenType.String:
                return new RegoString(ReadString(ref reader));
            case JsonTokenType.Number:
                return ReadNumber(ref reader);
            case JsonTokenType.StartArray:
                var items = new List<RegoValue>();
                for (Advance(ref reader); reader.TokenType != JsonTokenType.EndArray; Advance(ref reader))
                {
                    items.Add(Read(ref reader));
                }

                return new RegoArray(items);
            case JsonTokenType.StartObject:
                var entries = new List<KeyValuePair<RegoValue, RegoValue>>();
                for (Advance(ref reader); reader.TokenType != JsonTokenType.EndObject; Advance(ref reader))
                {
                    var key = new RegoString(ReadString(ref reader));
                    entries.Add(KeyValuePair.Create<RegoValue, RegoValue>(key, Read(ref reader)));
                }

                // Duplicate keys: the later one wins, as in Go's encoding/json.
                return new RegoObject(entries);
            default:
                throw new JsonException($"Unexpected JSON token {reader.TokenType}.");
        }
    }

    // System.Text.Json reads a lone-surrogate escape ("\ud800") as a valid token but throws InvalidOperationException
    // when decoding it; surface it as the documented JsonException (FUZ-004). JsonElement.GetString and
    // JsonProperty.Name behave the same way, so FromJsonElement goes through DecodeString.
    private static string ReadString(ref Utf8JsonReader reader)
    {
        try
        {
            return reader.GetString()!;
        }
        catch (InvalidOperationException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    private static string DecodeString<T>(T source, Func<T, string> decode)
    {
        try
        {
            return decode(source);
        }
        catch (InvalidOperationException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    /// <summary>Parses a UTF-8 JSON document holding exactly one value.</summary>
    /// <exception cref="JsonException">The input is not a single valid JSON value.</exception>
    public static RegoValue Parse(ReadOnlySpan<byte> utf8Json)
    {
        var reader = new Utf8JsonReader(utf8Json, new JsonReaderOptions { MaxDepth = DefaultMaxDepth });
        var value = Read(ref reader);
        if (reader.Read())
        {
            throw new JsonException($"Unexpected trailing JSON token {reader.TokenType}.");
        }

        return value;
    }

    /// <summary>Parses a JSON document holding exactly one value.</summary>
    /// <exception cref="JsonException">The input is not a single valid JSON value.</exception>
    public static RegoValue Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return Parse(Encoding.UTF8.GetBytes(json));
    }

    /// <summary>Converts a <see cref="JsonElement"/>, keeping raw number text.</summary>
    /// <exception cref="JsonException">A string or property name holds a lone-surrogate escape, or a number is out of range.</exception>
    public static RegoValue FromJsonElement(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Null => RegoNull.Instance,
        JsonValueKind.True => RegoBoolean.True,
        JsonValueKind.False => RegoBoolean.False,
        JsonValueKind.String => new RegoString(DecodeString(element, static e => e.GetString()!)),
        JsonValueKind.Number => ParseNumber(element.GetRawText()),
        JsonValueKind.Array => new RegoArray(element.EnumerateArray().Select(FromJsonElement)),
        JsonValueKind.Object => new RegoObject(element.EnumerateObject()
            .Select(p => KeyValuePair.Create<RegoValue, RegoValue>(
                new RegoString(DecodeString(p, static q => q.Name)),
                FromJsonElement(p.Value)))),
        _ => throw new ArgumentException($"JSON value kind {element.ValueKind} has no Rego value.", nameof(element)),
    };

    /// <summary>
    /// Writes <paramref name="value"/>. Numbers keep their raw text; object keys are emitted in sorted order;
    /// sets become sorted arrays; a non-string key is written as its compact JSON text (as OPA does).
    /// </summary>
    public static void Write(Utf8JsonWriter writer, RegoValue value)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        switch (value)
        {
            case RegoNull:
                writer.WriteNullValue();
                break;
            case RegoBoolean boolean:
                writer.WriteBooleanValue(boolean.Value);
                break;
            case RegoNumber number:
                writer.WriteRawValue(number.ToString());
                break;
            case RegoString text:
                writer.WriteStringValue(text.Value);
                break;
            case RegoArray array:
                WriteArray(writer, array.Items);
                break;
            case RegoSet set:
                WriteArray(writer, set.Items);
                break;
            case RegoObject obj:
                WriteObject(writer, obj);
                break;
            default:
                throw new ArgumentException($"Unsupported value type {value.GetType()}.", nameof(value));
        }
    }

    /// <summary>Returns the compact JSON text of <paramref name="value"/> (BMP non-ASCII characters are not escaped).</summary>
    public static string ToJsonString(RegoValue value)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, CompactWriterOptions))
        {
            Write(writer, value);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void WriteArray(Utf8JsonWriter writer, IEnumerable<RegoValue> items)
    {
        writer.WriteStartArray();
        foreach (var item in items)
        {
            if (item is RegoNumber number && writer.Options.Indented)
            {
                // WriteRawValue skips the newline and indent an indented array element gets, so write them here.
                var indent = new string(writer.Options.IndentCharacter, writer.CurrentDepth * writer.Options.IndentSize);
                writer.WriteRawValue(writer.Options.NewLine + indent + number.ToString(), skipInputValidation: true);
                continue;
            }

            Write(writer, item);
        }

        writer.WriteEndArray();
    }

    private static void WriteObject(Utf8JsonWriter writer, RegoObject obj)
    {
        // Keys are visited in Rego order, so when two keys render to the same text (1 and "1") the later wins,
        // matching OPA's map[string]any conversion; output is then sorted by code point (= UTF-8 byte order).
        var rendered = new SortedDictionary<string, RegoValue>(Comparer<string>.Create(RegoString.CompareCodePoints));
        foreach (var (key, item) in obj)
        {
            rendered[key is RegoString s ? s.Value : ToJsonString(key)] = item;
        }

        writer.WriteStartObject();
        foreach (var (name, item) in rendered)
        {
            writer.WritePropertyName(name);
            Write(writer, item);
        }

        writer.WriteEndObject();
    }

    private static RegoValue ReadNumber(ref Utf8JsonReader reader)
    {
        // ValueSpan is the literal as written (the reader has already validated the JSON number grammar).
        var raw = reader.HasValueSequence
            ? Encoding.UTF8.GetString(reader.ValueSequence.ToArray())
            : Encoding.UTF8.GetString(reader.ValueSpan);
        return ParseNumber(raw);
    }

    private static RegoNumber ParseNumber(string raw)
    {
        try
        {
            return RegoNumber.Parse(raw);
        }
        catch (OverflowException ex)
        {
            throw new JsonException($"JSON number '{raw}' is out of range.", ex);
        }
    }

    private static void Advance(ref Utf8JsonReader reader)
    {
        if (!reader.Read())
        {
            throw new JsonException("Unexpected end of JSON input.");
        }
    }
}
