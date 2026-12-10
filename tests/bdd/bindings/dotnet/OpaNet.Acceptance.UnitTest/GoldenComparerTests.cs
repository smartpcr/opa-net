// -----------------------------------------------------------------------
// <copyright file="GoldenComparerTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Text;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 3.1: <see cref="GoldenComparer.Compare"/> (architecture 2.10, in-process). Raw bytes unless a normalization is
/// listed; a mismatch is a result with a diff, never an exception.
/// </summary>
[TestClass]
public sealed class GoldenComparerTests
{
    [TestMethod]
    public void CrlfActual_WithoutNormalizer_ReportsLine1_AndWithNewlines_Matches()
    {
        var expected = Bytes("a\nb\n");
        var actual = Bytes("a\r\nb\n");

        var raw = GoldenComparer.Compare(expected, actual, []);
        var normalized = GoldenComparer.Compare(expected, actual, [GoldenNormalization.Newlines]);

        raw.Match.Should().BeFalse();
        raw.Diff.Should().Contain("byte 1").And.Contain("line 1, column 2").And.Contain("\"a\\r\\nb\\n\"");
        normalized.Should().Be(new GoldenComparison(true, string.Empty));
    }

    [TestMethod]
    public void EqualBytes_Match_WithAnEmptyDiff()
    {
        GoldenComparer.Compare(Bytes("x\ny\n"), Bytes("x\ny\n"), []).Should().Be(new GoldenComparison(true, string.Empty));
    }

    [TestMethod]
    public void Utf8Bom_IsAByteDifference_WhenNoNormalizerIsListed()
    {
        var withBom = new byte[] { 0xEF, 0xBB, 0xBF, (byte)'a' };

        var result = GoldenComparer.Compare(Bytes("a"), withBom, []);

        result.Match.Should().BeFalse();
        result.Diff.Should().Contain("byte 0 (line 1, column 1)");
    }

    [TestMethod]
    public void TruncatedActual_NamesTheLineWhereItEnds()
    {
        var result = GoldenComparer.Compare(Bytes("one\ntwo\nthree\n"), Bytes("one\ntwo\n"), []);

        result.Match.Should().BeFalse();
        result.Diff.Should().Contain("byte 8 (line 3, column 1)").And.Contain("expected 14 bytes, actual 8 bytes").And.Contain("<end of input>");
    }

    [TestMethod]
    public void Excerpt_IsCappedAt200Characters()
    {
        var expected = new string('x', 500);
        var actual = new string('x', 499) + "y";

        var result = GoldenComparer.Compare(Bytes(expected), Bytes(actual), []);

        result.Diff.Should().Contain("\"" + new string('x', GoldenComparer.ExcerptLength) + "\"");
        result.Diff.Should().NotContain(new string('x', GoldenComparer.ExcerptLength + 1));
    }

    [TestMethod]
    [DataRow("dir\\sub\\file.rego:3: error", "dir/sub/file.rego:3: error", GoldenNormalization.Paths)]
    [DataRow("took 12ms then 1m2.5s\n", "took 7ms then 3s\n", GoldenNormalization.Timings)]
    [DataRow("{\"timer_rego_query_eval_ns\": 1234}", "{\"timer_rego_query_eval_ns\": 99}", GoldenNormalization.Timings)]
    [DataRow("opa 1.23.0 / v0.1.5-rc.1", "opa 1.24.1 / v2.0.0", GoldenNormalization.Versions)]
    [DataRow("__local12__ = $3", "__local0__ = $11", GoldenNormalization.GeneratedVars)]
    [DataRow("b\na\n", "a\nb\n", GoldenNormalization.Order)]
    public void EachNormalizer_MakesItsDifferenceEqual(string expected, string actual, GoldenNormalization normalization)
    {
        GoldenComparer.Compare(Bytes(expected), Bytes(actual), []).Match.Should().BeFalse();
        GoldenComparer.Compare(Bytes(expected), Bytes(actual), [normalization]).Match.Should().BeTrue();
    }

    [TestMethod]
    public void Normalizers_RunInCatalogOrder_WhateverTheListedOrder()
    {
        // Order runs after Newlines, so CRLF lines are folded before they are sorted.
        var expected = Bytes("b\r\na\r\n");
        var actual = Bytes("a\nb\n");

        GoldenComparer.Compare(expected, actual, [GoldenNormalization.Order, GoldenNormalization.Newlines]).Match.Should().BeTrue();
    }

    [TestMethod]
    public void Normalizer_DoesNotHideAnUnrelatedDifference()
    {
        var result = GoldenComparer.Compare(Bytes("a\r\nb\n"), Bytes("a\nc\n"), [GoldenNormalization.Newlines]);

        result.Match.Should().BeFalse();
        result.Diff.Should().Contain("line 2, column 1");
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
}
