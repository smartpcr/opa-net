// -----------------------------------------------------------------------
// <copyright file="JsonInteger.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Support;

using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// A JSON integer beyond <see cref="decimal"/> (123456789012345678901234567890 + 1), kept exact. It is written as its
/// digits, also by <see cref="JsonSerializer"/>, so an assertion sees the number rather than the BigInteger's properties.
/// </summary>
/// <param name="Value">The integer.</param>
[JsonConverter(typeof(Converter))]
public sealed record JsonInteger(BigInteger Value)
{
    /// <inheritdoc/>
    public override string ToString() => this.Value.ToString(CultureInfo.InvariantCulture);

    private sealed class Converter : JsonConverter<JsonInteger>
    {
        public override JsonInteger Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            return new(BigInteger.Parse(document.RootElement.GetRawText(), CultureInfo.InvariantCulture));
        }

        public override void Write(Utf8JsonWriter writer, JsonInteger value, JsonSerializerOptions options) =>
            writer.WriteRawValue(value.ToString());
    }
}
