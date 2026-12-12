// -----------------------------------------------------------------------
// <copyright file="JsonNumber.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Support;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// A JSON number beyond <see cref="double"/>'s range (<c>1e400</c>), kept as its literal text: a double would turn it
/// into infinity, which JSON cannot write (PAR-FUZZ-04). Like <see cref="JsonInteger"/> it is written as that text,
/// also by <see cref="JsonSerializer"/>, so an assertion sees the number.
/// </summary>
/// <param name="Text">The number's JSON literal.</param>
[JsonConverter(typeof(Converter))]
public sealed record JsonNumber(string Text)
{
    /// <inheritdoc/>
    public override string ToString() => this.Text;

    private sealed class Converter : JsonConverter<JsonNumber>
    {
        public override JsonNumber Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            return new(document.RootElement.GetRawText());
        }

        public override void Write(Utf8JsonWriter writer, JsonNumber value, JsonSerializerOptions options) =>
            writer.WriteRawValue(value.Text);
    }
}
