// -----------------------------------------------------------------------
// <copyright file="SourceTextTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests.Text;

using System.Text;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Syntax;

[TestClass]
public sealed class SourceTextTests
{
    [TestMethod]
    public void ByteVsUtf16Columns_LspPositionConvertsToCodePointColumnAndByteOffsetAndBack()
    {
        // Scenario "byte vs UTF-16 columns": U+00E9 is one UTF-16 unit and one rune but two UTF-8 bytes. Upstream's
        // scanner increments col once per decoded rune, so only the offset counts bytes.
        var source = SourceText.From("x := \"\u00e9\" + y");
        var lsp = new LinePosition(0, 11);
        source.Text[source.GetOffset(lsp)].Should().Be('y');

        var location = source.ToLocation(lsp);

        location.Row.Should().Be(1);
        location.Col.Should().Be(12);
        location.Offset.Should().Be(12);
        source.ToLinePosition(location).Should().Be(lsp);
    }

    [TestMethod]
    public void GetLocation_SecondLine_ReportsRowCodePointColumnByteOffsetAndText()
    {
        var source = SourceText.From("p := 1\n\u00e9 := \"\u00e9\"\n", uri: "policy.rego");
        var start = source.Text.IndexOf('"', StringComparison.Ordinal);

        var location = source.GetLocation(new TextSpan(start, 3));

        location.Should().Be(new Location("policy.rego", 2, 6, 13, "\"\u00e9\""));
    }

    [TestMethod]
    public void SupplementaryCharacter_CountsTwoUtf16UnitsFourBytesAndOneColumn()
    {
        var source = SourceText.From("s := \"\U0001F600\" + z");
        var z = source.Text.IndexOf('z');
        z.Should().Be(12);

        var location = source.GetLocation(new TextSpan(z, 1));

        location.Col.Should().Be(12);
        location.Offset.Should().Be(14);
        source.ToLinePosition(location).Should().Be(new LinePosition(0, 12));
    }

    [TestMethod]
    public void ToLinePosition_CodePointColumnAfterMultiUnitCharacters_ResolvesToUtf16Character()
    {
        var source = SourceText.From("\u00e9x\U0001F600y");

        source.ToLinePosition(new Location(string.Empty, 1, 1, 0, string.Empty)).Should().Be(new LinePosition(0, 0));
        source.ToLinePosition(new Location(string.Empty, 1, 2, 2, string.Empty)).Should().Be(new LinePosition(0, 1));
        source.ToLinePosition(new Location(string.Empty, 1, 4, 7, string.Empty)).Should().Be(new LinePosition(0, 4));
    }

    [TestMethod]
    public void ColumnsPastEndOfLine_ClampToLineEndBeforeTerminator()
    {
        var source = SourceText.From("ab\r\ncd");

        source.GetOffset(new LinePosition(0, 99)).Should().Be(2);
        source.ToLinePosition(new Location(string.Empty, 1, 99, 0, string.Empty)).Should().Be(new LinePosition(0, 2));
    }

    [TestMethod]
    public void LineStarts_SplitOnLfAndCrLfButNotLoneCr()
    {
        var source = SourceText.From("a\nb\r\nc\rd\n");

        source.LineStarts.Should().Equal(0, 2, 5, 9);
        source.LineCount.Should().Be(4);
        source.GetLinePosition(7).Should().Be(new LinePosition(2, 2));
        source.GetLineSpan(1).Should().Be(new TextSpan(2, 1));
        source.GetLocation(new TextSpan(7, 1)).Should().Be(new Location(string.Empty, 3, 3, 7, "d"));
    }

    [TestMethod]
    public void ToLinePosition_UnknownRow_Throws()
    {
        var source = SourceText.From("a");

        var act = () => source.ToLinePosition(new Location(string.Empty, 2, 1, 0, string.Empty));

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [TestMethod]
    public void WithChanges_AppliesNonOverlappingChangesRelativeToOriginal()
    {
        var original = SourceText.From("allow if x\ndeny if y", uri: "a.rego", version: 3);

        var changed = original.WithChanges(
            new TextChange(new TextSpan(19, 1), "z"),
            new TextChange(new TextSpan(0, 5), "permit"));

        changed.Text.Should().Be("permit if x\ndeny if z");
        changed.LineStarts.Should().Equal(0, 12);
        changed.Uri.Should().Be("a.rego");
        changed.Version.Should().Be(3);
        original.Text.Should().Be("allow if x\ndeny if y", "SourceText is immutable");
    }

    [TestMethod]
    public void WithChanges_InsertionsAtSameOffsetKeepArgumentOrder()
    {
        var changed = SourceText.From("ac").WithChanges(
            new TextChange(new TextSpan(1, 0), "b"),
            new TextChange(new TextSpan(1, 0), "B"));

        changed.Text.Should().Be("abBc");
    }

    [TestMethod]
    public void WithChanges_OverlappingOrOutOfRange_Throws()
    {
        var source = SourceText.From("abcdef");

        var overlap = () => source.WithChanges(new TextChange(new TextSpan(0, 3), "x"), new TextChange(new TextSpan(2, 2), "y"));
        var outside = () => source.WithChanges(new TextChange(new TextSpan(5, 3), "x"));

        overlap.Should().Throw<ArgumentException>();
        outside.Should().Throw<ArgumentOutOfRangeException>();
    }

    [TestMethod]
    public void FromUtf8_KeepsByteOrderMarkSoBytesRoundTrip()
    {
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("p := \"\u00e9\"")).ToArray();

        var source = SourceText.From(bytes);

        source.Text[0].Should().Be('\uFEFF');
        source.ToUtf8Bytes().Should().Equal(bytes);
        source.GetByteOffset(1).Should().Be(3);
    }
}
