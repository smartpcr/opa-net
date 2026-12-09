// -----------------------------------------------------------------------
// <copyright file="JsonText.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Support;

using System.Collections;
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
