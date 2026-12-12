// -----------------------------------------------------------------------
// <copyright file="JsonText.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Support;

using System.Collections;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;

/// <summary>Writes a suite value (<see cref="OrderedMap"/>, list, scalar) as compact JSON, keeping map key order.</summary>
public static class JsonText
{
    /// <summary>Returns <paramref name="value"/> as JSON text.</summary>
    /// <param name="value">The value.</param>
    /// <param name="what">Names the value in the error message.</param>
    /// <exception cref="ActionException">The value holds something JSON cannot represent.</exception>
    public static string Write(object? value, string what)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            WriteValue(writer, value, what);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// Returns <paramref name="json"/> as a suite value: objects as <see cref="OrderedMap"/> in document order, arrays
    /// as lists, integers as <see cref="long"/>, integers beyond it as <see cref="decimal"/> while that holds them
    /// exactly and as <see cref="JsonInteger"/> past that (other numbers as <see cref="double"/>, or as
    /// <see cref="JsonNumber"/> beyond its range).
    /// </summary>
    /// <param name="json">The JSON text.</param>
    public static object? Read(string json) => ReadDeep(json, maxDepth: 0);

    /// <summary>As <see cref="Read(string)"/>, accepting nesting up to <paramref name="maxDepth"/> levels.</summary>
    /// <param name="json">The JSON text.</param>
    /// <param name="maxDepth">The deepest nesting accepted; 0 keeps <see cref="JsonDocument"/>'s default of 64.</param>
    public static object? ReadDeep(string json, int maxDepth)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = maxDepth });
        return ReadValue(document.RootElement);
    }

    private static object? ReadValue(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var map = new OrderedMap();
                foreach (var property in element.EnumerateObject())
                {
                    map.Set(property.Name, ReadValue(property.Value));
                }

                return map;
            case JsonValueKind.Array:
                return element.EnumerateArray().Select(ReadValue).ToList();
            case JsonValueKind.String:
                return element.GetString();
            case JsonValueKind.Number:
                // Two returns, not a conditional: `?:` would promote the long branch to double and lose digits.
                if (element.TryGetInt64(out var integer))
                {
                    return integer;
                }

                // An integer beyond long (json.unmarshal("12345678901234567890") + 1) stays exact as a decimal, which is
                // IConvertible like the other number captures; a double would round it to 17 significant digits.
                var raw = element.GetRawText();
                if (IsIntegerLiteral(raw) && element.TryGetDecimal(out var big))
                {
                    return big;
                }

                // Past decimal (123456789012345678901234567890 + 1) the integer stays exact as a JsonInteger.
                if (IsIntegerLiteral(raw) && BigInteger.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var huge))
                {
                    return new JsonInteger(huge);
                }

                return element.GetDouble() is var number && double.IsFinite(number) ? number : new JsonNumber(raw);
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            default:
                return null;
        }
    }

    private static bool IsIntegerLiteral(string raw) => raw.AsSpan().IndexOfAny('.', 'e', 'E') < 0;

    private static void WriteValue(Utf8JsonWriter writer, object? value, string what)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case string s:
                writer.WriteStringValue(s);
                break;
            case bool b:
                writer.WriteBooleanValue(b);
                break;
            case long or int or short or byte or sbyte or ushort or uint:
                writer.WriteNumberValue(Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture));
                break;
            case ulong u:
                writer.WriteNumberValue(u);
                break;
            case double d when double.IsFinite(d):
                writer.WriteNumberValue(d);
                break;
            case float f when float.IsFinite(f):
                writer.WriteNumberValue(f);
                break;
            case decimal m:
                writer.WriteNumberValue(m);
                break;
            case JsonInteger huge:
                writer.WriteRawValue(huge.ToString());
                break;
            case JsonNumber literal:
                writer.WriteRawValue(literal.Text);
                break;
            case OrderedMap map:
                writer.WriteStartObject();
                foreach (var key in map.Keys)
                {
                    writer.WritePropertyName(key);
                    WriteValue(writer, map.Value(key), $"{what}.{key}");
                }

                writer.WriteEndObject();
                break;
            case IList list:
                writer.WriteStartArray();
                for (var i = 0; i < list.Count; i++)
                {
                    WriteValue(writer, list[i], $"{what}[{i}]");
                }

                writer.WriteEndArray();
                break;
            default:
                throw ActionException.Failed($"{what}: {value.GetType().Name} {value} has no JSON form");
        }
    }
}
