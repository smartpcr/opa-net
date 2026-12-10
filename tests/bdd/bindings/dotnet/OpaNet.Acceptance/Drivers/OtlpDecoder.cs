// -----------------------------------------------------------------------
// <copyright file="OtlpDecoder.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Bdd.Suite.Model;

/// <summary>
/// Reads the OTLP/HTTP protobuf bodies the <c>telemetry.listen otlp: http</c> collector received
/// (<c>ExportTraceServiceRequest</c>, <c>ExportMetricsServiceRequest</c>, opentelemetry-proto v1) into capture maps,
/// with a minimal wire-format reader: only the fields a capture reports are decoded, every other field is skipped.
/// </summary>
public static class OtlpDecoder
{
    /// <summary>Returns the spans of one <c>ExportTraceServiceRequest</c>, each <c>{ name, traceId, spanId, parentSpanId, kind, tags, resource, resourceTags }</c>.</summary>
    public static IEnumerable<OrderedMap> Spans(byte[] body)
    {
        foreach (var resourceSpans in Messages(body, 1))
        {
            var (resource, text) = Resource(resourceSpans);
            foreach (var scopeSpans in Messages(resourceSpans, 2))
            {
                foreach (var span in Messages(scopeSpans, 2))
                {
                    var map = new OrderedMap();
                    var attributes = new OrderedMap();
                    map.Set("name", string.Empty);
                    foreach (var (field, wire, value, bytes) in Fields(span))
                    {
                        switch (field)
                        {
                            case 1: map.Set("traceId", Convert.ToHexStringLower(bytes)); break;
                            case 2: map.Set("spanId", Convert.ToHexStringLower(bytes)); break;
                            case 4: map.Set("parentSpanId", Convert.ToHexStringLower(bytes)); break;
                            case 5: map.Set("name", Encoding.UTF8.GetString(bytes)); break;
                            case 6 when wire == 0: map.Set("kind", (long)value); break;
                            case 9: AddAttribute(attributes, bytes); break;
                        }
                    }

                    map.Set("tags", attributes);
                    map.Set("resource", text);
                    map.Set("resourceTags", resource);
                    yield return map;
                }
            }
        }
    }

    /// <summary>Returns one measurement per data point of an <c>ExportMetricsServiceRequest</c>, each <c>{ instrument, kind, tags, resource }</c>.</summary>
    public static IEnumerable<OrderedMap> Measurements(byte[] body)
    {
        foreach (var resourceMetrics in Messages(body, 1))
        {
            var (_, text) = Resource(resourceMetrics);
            foreach (var scopeMetrics in Messages(resourceMetrics, 2))
            {
                foreach (var metric in Messages(scopeMetrics, 2))
                {
                    var name = Messages(metric, 1).Select(b => Encoding.UTF8.GetString(b)).LastOrDefault() ?? string.Empty;

                    // Metric.data: gauge 5, sum 7, histogram 9, exponential_histogram 10, summary 11; each has data_points 1,
                    // whose attributes are field 9 for a histogram point, 1 for an exponential one and 7 otherwise.
                    foreach (var (field, kind, attributesField) in new[] { (5, "gauge", 7), (7, "sum", 7), (9, "histogram", 9), (10, "exponentialHistogram", 1), (11, "summary", 7) })
                    {
                        foreach (var data in Messages(metric, field))
                        {
                            foreach (var point in Messages(data, 1))
                            {
                                var attributes = new OrderedMap();
                                foreach (var attribute in Messages(point, attributesField))
                                {
                                    AddAttribute(attributes, attribute);
                                }

                                var map = new OrderedMap();
                                map.Set("instrument", name);
                                map.Set("kind", kind);
                                map.Set("tags", attributes);
                                map.Set("resource", text);
                                yield return map;
                            }
                        }
                    }
                }
            }
        }
    }

    // Resource { repeated KeyValue attributes = 1 } as a map and as "key=value, ..." text, for a contains assertion.
    private static (OrderedMap Map, string Text) Resource(byte[] parent)
    {
        var map = new OrderedMap();
        foreach (var resource in Messages(parent, 1))
        {
            foreach (var attribute in Messages(resource, 1))
            {
                AddAttribute(map, attribute);
            }
        }

        return (map, string.Join(", ", map.Keys.Select(k => $"{k}={Convert.ToString(map.Value(k), CultureInfo.InvariantCulture)}")));
    }

    // KeyValue { string key = 1; AnyValue value = 2 }; AnyValue { string 1, bool 2, int 3, double 4, ... }.
    private static void AddAttribute(OrderedMap attributes, byte[] keyValue)
    {
        var key = Messages(keyValue, 1).Select(b => Encoding.UTF8.GetString(b)).LastOrDefault();
        if (key is null)
        {
            return;
        }

        object? value = null;
        foreach (var any in Messages(keyValue, 2))
        {
            foreach (var (field, wire, number, bytes) in Fields(any))
            {
                value = (field, wire) switch
                {
                    (1, 2) => Encoding.UTF8.GetString(bytes),
                    (2, 0) => number != 0,
                    (3, 0) => (long)number,
                    (4, 1) => BitConverter.UInt64BitsToDouble(number),
                    _ => value,
                };
            }
        }

        attributes.Set(key, value);
    }

    private static IEnumerable<byte[]> Messages(byte[] message, int wanted) =>
        Fields(message).Where(f => f.Field == wanted && f.Wire == 2).Select(f => f.Bytes);

    private static List<(int Field, int Wire, ulong Value, byte[] Bytes)> Fields(byte[] message)
    {
        var fields = new List<(int Field, int Wire, ulong Value, byte[] Bytes)>();
        var position = 0;
        while (position < message.Length)
        {
            var tag = Varint(message, ref position);
            var field = (int)(tag >> 3);
            var wire = (int)(tag & 7);
            fields.Add(wire switch
            {
                0 => (field, wire, Varint(message, ref position), []),
                1 => (field, wire, BinaryPrimitives.ReadUInt64LittleEndian(Slice(message, ref position, 8)), []),
                2 => (field, wire, 0, Slice(message, ref position, checked((int)Varint(message, ref position))).ToArray()),
                5 => (field, wire, BinaryPrimitives.ReadUInt32LittleEndian(Slice(message, ref position, 4)), []),
                _ => throw new FormatException($"OTLP body: unsupported protobuf wire type {wire} for field {field} at byte {position}"),
            });
        }

        return fields;
    }

    private static ReadOnlySpan<byte> Slice(byte[] message, ref int position, int length)
    {
        if (length < 0 || position + length > message.Length)
        {
            throw new FormatException($"OTLP body: a field of {length} bytes at byte {position} runs past the end ({message.Length})");
        }

        var slice = message.AsSpan(position, length);
        position += length;
        return slice;
    }

    private static ulong Varint(byte[] message, ref int position)
    {
        ulong result = 0;
        for (var shift = 0; shift < 64; shift += 7)
        {
            if (position >= message.Length)
            {
                throw new FormatException("OTLP body: a varint runs past the end");
            }

            var b = message[position++];
            result |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                return result;
            }
        }

        throw new FormatException("OTLP body: a varint is longer than 10 bytes");
    }
}
