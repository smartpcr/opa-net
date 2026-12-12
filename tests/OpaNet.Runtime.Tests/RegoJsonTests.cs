// -----------------------------------------------------------------------
// <copyright file="RegoJsonTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Runtime.Tests;

using System.Buffers;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Runtime;

/// <summary>JSON read/write (E2E-P1-13 raw number round trip; sorted keys).</summary>
[TestClass]
public sealed class RegoJsonTests
{
    [TestMethod]
    public void RoundTrip_KeepsRawNumberText()
    {
        var reader = new Utf8JsonReader("{\"n\": 1e400}"u8);

        var value = RegoJson.Read(ref reader);
        var output = Write(value);

        output.Should().Contain("1e400");
        output.Should().Be("{\"n\":1e400}");
        ((RegoObject)value).Get("n").Should().Be(RegoNumber.Parse("10e399"));
    }

    [TestMethod]
    public void Read_ParsesAllKindsExactly()
    {
        var value = (RegoObject)RegoJson.Parse("""
            {"s": "\ud83d\ude00a", "a": [null, true, false, 1.50, -0, 12345678901234567891], "o": {"k": {}}}
            """);

        ((RegoString)value.Get("s")!).CodePointLength.Should().Be(2);
        var array = (RegoArray)value.Get("a")!;
        array.Select(v => v.Kind).Should().Equal(
            RegoValueKind.Null, RegoValueKind.Boolean, RegoValueKind.Boolean, RegoValueKind.Number, RegoValueKind.Number, RegoValueKind.Number);
        ((RegoNumber)array[3]).RawText.Should().Be("1.50");
        array[5].Should().NotBe(RegoNumber.Parse("12345678901234567890"));
        value.Get("o").Should().Be(RegoObject.Empty.SetItem(new RegoString("k"), RegoObject.Empty));
    }

    [TestMethod]
    public void Read_FromPropertyName_AndLeavesReaderOnValueEnd()
    {
        var reader = new Utf8JsonReader("{\"x\": [1, 2], \"y\": 3}"u8);
        reader.Read();
        reader.Read();

        var x = RegoJson.Read(ref reader);

        x.Should().Be(new RegoArray([RegoNumber.FromInt64(1), RegoNumber.FromInt64(2)]));
        reader.TokenType.Should().Be(JsonTokenType.EndArray);
        reader.Read().Should().BeTrue();
        reader.GetString().Should().Be("y");
    }

    [TestMethod]
    public void Read_SegmentedBuffer_KeepsRawNumberText()
    {
        var bytes = Encoding.UTF8.GetBytes("[123456789012345678901234567890e5]");
        var first = new Segment(bytes.AsMemory(0, 10));
        var last = first.Append(bytes.AsMemory(10));
        var reader = new Utf8JsonReader(new ReadOnlySequence<byte>(first, 0, last, last.Memory.Length));

        var value = (RegoArray)RegoJson.Read(ref reader);

        ((RegoNumber)value[0]).RawText.Should().Be("123456789012345678901234567890e5");
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("{\"a\":")]
    [DataRow("[1,]")]
    [DataRow("1 2")]
    [DataRow("1e99999999999999")]
    [DataRow("\"\\ud800\"")]
    [DataRow("{\"\\udc00\": 1}")]
    public void Parse_RejectsInvalidOrTruncatedInput(string json)
    {
        var act = () => RegoJson.Parse(json);
        act.Should().Throw<JsonException>();
    }

    [TestMethod]
    public void Parse_DuplicateKey_LastWins()
    {
        ((RegoObject)RegoJson.Parse("{\"a\":1,\"a\":2}")).Get("a").Should().Be(RegoNumber.FromInt64(2));
    }

    [TestMethod]
    public void Write_SortsKeysByCodePoint_AndSetsAsSortedArrays()
    {
        var obj = RegoObject.Empty
            .SetItem(new RegoString("\U0001F600"), RegoNumber.FromInt64(3))
            .SetItem(new RegoString("\uFF5E"), RegoNumber.FromInt64(2))
            .SetItem(new RegoString("b"), new RegoSet([new RegoString("z"), RegoNumber.FromInt64(1), RegoNull.Instance]))
            .SetItem(new RegoString("a"), RegoNumber.Parse("1.0"));

        // Supplementary-plane characters are escaped by System.Text.Json's encoder; ordering is by code point.
        RegoJson.ToJsonString(obj).Should().Be("{\"a\":1.0,\"b\":[null,1,\"z\"],\"\uFF5E\":2,\"\\uD83D\\uDE00\":3}");
    }

    [TestMethod]
    public void Write_NonStringKeys_UseTheirJsonText()
    {
        var obj = RegoObject.Empty
            .SetItem(new RegoArray([RegoNumber.FromInt64(1)]), RegoBoolean.True)
            .SetItem(RegoNumber.FromInt64(2), RegoBoolean.False);

        RegoJson.ToJsonString(obj).Should().Be("{\"2\":false,\"[1]\":true}");
    }

    [TestMethod]
    public void Write_ComputedNumbers_AreValidJson()
    {
        var big = RegoNumber.Parse("1e400").Add(RegoNumber.FromInt64(0));
        var json = RegoJson.ToJsonString(new RegoArray([big, RegoNumber.Parse("0.1").Add(RegoNumber.Parse("0.2"))]));

        json.Should().Be("[1e+400,0.3]");
        RegoJson.Parse(json).Should().Be(RegoJson.Parse("[1e400, 0.3]"));
    }

    [TestMethod]
    public void Write_IndentedArrayOfNumbers_PutsEachElementOnItsOwnLine()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, IndentSize = 2, NewLine = "\n" }))
        {
            RegoJson.Write(writer, RegoJson.Parse("{\"ys\":[2,3,[4]],\"x\":1}"));
        }

        Encoding.UTF8.GetString(buffer.WrittenSpan).Should().Be(
            "{\n  \"x\": 1,\n  \"ys\": [\n    2,\n    3,\n    [\n      4\n    ]\n  ]\n}");
    }

    [TestMethod]
    public void FromJsonElement_And_WriteJson_MatchReader()
    {
        const string Json = "{\"b\":[1e400,\"x\"],\"a\":{\"c\":null}}";
        using var document = JsonDocument.Parse(Json);

        var fromElement = RegoValue.FromJson(document.RootElement);

        fromElement.Should().Be(RegoJson.Parse(Json));
        Write(fromElement).Should().Be("{\"a\":{\"c\":null},\"b\":[1e400,\"x\"]}");
    }

    [TestMethod]
    [DataRow("\"\\ud800\"")]
    [DataRow("[\"a\\udc00b\"]")]
    [DataRow("{\"\\ud800\": 1}")]
    [DataRow("{\"k\": {\"\\udc00\": null}}")]
    public void FromJsonElement_LoneSurrogateEscape_ThrowsJsonException(string json)
    {
        using var document = JsonDocument.Parse(json);

        var act = () => RegoValue.FromJson(document.RootElement);

        act.Should().Throw<JsonException>();
    }

    private static string Write(RegoValue value)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            value.WriteJson(writer);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(ReadOnlyMemory<byte> memory) => this.Memory = memory;

        public Segment Append(ReadOnlyMemory<byte> memory)
        {
            var next = new Segment(memory) { RunningIndex = this.RunningIndex + this.Memory.Length };
            this.Next = next;
            return next;
        }
    }
}
