// -----------------------------------------------------------------------
// <copyright file="ValueModelTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Runtime.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Runtime;

/// <summary>Value model behaviour from architecture.md 3.3 and C-8 (E2E-P1-12, E2E-P1-13).</summary>
[TestClass]
public sealed class ValueModelTests
{
    [TestMethod]
    public void TotalOrder_SortsKindsAsOpa()
    {
        RegoValue[] values =
        [
            RegoSet.Empty, RegoObject.Empty, RegoArray.Empty, new RegoString("a"),
            RegoNumber.FromInt64(0), RegoBoolean.True, RegoBoolean.False, RegoNull.Instance,
        ];

        var sorted = values.Order().Select(v => v.ToString());

        sorted.Should().Equal("null", "false", "true", "0", "a", "[]", "{}", "set()");
    }

    [TestMethod]
    public void Numbers_BeyondDoublePrecision_AreUnequal()
    {
        var a = RegoNumber.Parse("12345678901234567890");
        var b = RegoNumber.Parse("12345678901234567891");

        ((double)ulong.Parse("12345678901234567890")).Should().Be((double)ulong.Parse("12345678901234567891"), "the inputs collide as double");
        a.Should().NotBe(b);
        a.CompareTo(b).Should().BeNegative();
        b.CompareTo(a).Should().BePositive();
    }

    [TestMethod]
    [DataRow("1.0", "1")]
    [DataRow("1e2", "100")]
    [DataRow("-0", "0")]
    [DataRow("0.0e5", "0")]
    [DataRow("10E-1", "1")]
    [DataRow("1e400", "10e399")]
    [DataRow("9223372036854775808", "9.223372036854775808e18")]
    public void Numbers_DifferentLiteralsSameValue_AreEqualWithSameHash(string left, string right)
    {
        RegoValue a = RegoNumber.Parse(left);
        RegoValue b = RegoNumber.Parse(right);

        a.Should().Be(b);
        a.CompareTo(b).Should().Be(0);
        a.GetHashCode().Should().Be(b.GetHashCode());
        ((RegoNumber)a).RawText.Should().Be(left);
    }

    [TestMethod]
    public void Numbers_CanonicalForm_UsesLongFastPathWhenInRange()
    {
        RegoNumber.Parse("1.0").Small.Should().Be(1);
        RegoNumber.Parse("9223372036854775807").Small.Should().Be(long.MaxValue);
        RegoNumber.Parse("9223372036854775808").Small.Should().BeNull();
        RegoNumber.Parse("1.5").Big!.Value.ToString().Should().Be("1.5");
    }

    [TestMethod]
    public void Numbers_Arithmetic_OverflowsIntoBigDecimal()
    {
        var max = RegoNumber.FromInt64(long.MaxValue);
        var one = RegoNumber.FromInt64(1);

        max.Add(one).Should().Be(RegoNumber.Parse("9223372036854775808"));
        RegoNumber.FromInt64(long.MinValue).Subtract(one).Should().Be(RegoNumber.Parse("-9223372036854775809"));
        max.Multiply(max).Should().Be(RegoNumber.Parse("85070591730234615847396907784232501249"));
        RegoNumber.Parse("0.1").Add(RegoNumber.Parse("0.2")).Should().Be(RegoNumber.Parse("0.3"));
        RegoNumber.FromInt64(1).Divide(RegoNumber.FromInt64(4)).Should().Be(RegoNumber.Parse("0.25"));
    }

    [TestMethod]
    [DataRow("01")]
    [DataRow("1.")]
    [DataRow(".5")]
    [DataRow("+1")]
    [DataRow("1e")]
    [DataRow("NaN")]
    [DataRow("")]
    public void Numbers_RejectNonJsonLiterals(string text)
    {
        RegoNumber.TryParse(text, out _).Should().BeFalse();
        var act = () => RegoNumber.Parse(text);
        act.Should().Throw<FormatException>();
    }

    [TestMethod]
    public void Strings_UseCodePoints()
    {
        var s = new RegoString("\U0001F600a");

        s.Value.Length.Should().Be(3, "the emoji is a surrogate pair");
        s.CodePointLength.Should().Be(2);
        s.Substring(1, 1).Value.Should().Be("a");
        s.Substring(0, 1).Value.Should().Be("\U0001F600");
        s.Substring(1, -1).Value.Should().Be("a");
        s.Substring(5, 1).Value.Should().BeEmpty();
        s.GetCodePoint(0).Value.Should().Be(0x1F600);
        s.GetCodePoint(1).Value.Should().Be('a');
    }

    [TestMethod]
    public void Strings_CompareByCodePointNotUtf16Unit()
    {
        // UTF-16 ordinal puts the surrogate pair (0xD83D...) before U+FF5E; code-point order is the reverse.
        string.CompareOrdinal("\U0001F600", "\uFF5E").Should().BeNegative();

        new RegoString("\U0001F600").CompareTo(new RegoString("\uFF5E")).Should().BePositive();
        new RegoString("ab").CompareTo(new RegoString("abc")).Should().BeNegative();
    }

    [TestMethod]
    public void Objects_EnumerateInSortedKeyOrder_AndIgnoreInsertionOrder()
    {
        var a = RegoObject.FromStringKeys([new("b", RegoNumber.FromInt64(2)), new("a", RegoNumber.FromInt64(1))]);
        var b = RegoObject.Empty.SetItem(new RegoString("a"), RegoNumber.FromInt64(1)).SetItem(new RegoString("b"), RegoNumber.FromInt64(2));
        var mixed = RegoObject.Empty.SetItem(new RegoString("k"), RegoNull.Instance).SetItem(RegoNumber.FromInt64(1), RegoNull.Instance);

        a.Keys.Select(k => k.ToString()).Should().Equal("a", "b");
        mixed.Keys.Select(k => k.Kind).Should().Equal(RegoValueKind.Number, RegoValueKind.String);
        a.Equals(b).Should().BeTrue();
        a.GetHashCode().Should().Be(b.GetHashCode());
        a.Get(RegoNumber.Parse("1.0")).Should().BeNull();
        mixed.Get(RegoNumber.Parse("1.0")).Should().Be(RegoNull.Instance, "1.0 and 1 are the same key");
    }

    [TestMethod]
    public void Sets_EnumerateSorted_AndCollapseEqualNumbers()
    {
        var set = new RegoSet([new RegoString("x"), RegoNumber.Parse("1.0"), RegoNumber.FromInt64(1), RegoNull.Instance]);

        set.Count.Should().Be(3);
        set.Items.Select(v => v.Kind).Should().Equal(RegoValueKind.Null, RegoValueKind.Number, RegoValueKind.String);
        set.Equals(new RegoSet([RegoNull.Instance, new RegoString("x"), RegoNumber.FromInt64(1)])).Should().BeTrue();
    }

    [TestMethod]
    public void Collections_OrderElementWiseThenByLength()
    {
        RegoValue Arr(params long[] xs) => new RegoArray(xs.Select(x => (RegoValue)RegoNumber.FromInt64(x)));
        RegoValue Set(params long[] xs) => new RegoSet(xs.Select(x => (RegoValue)RegoNumber.FromInt64(x)));
        RegoValue Obj(long k, long v) => RegoObject.Empty.SetItem(RegoNumber.FromInt64(k), RegoNumber.FromInt64(v));

        Arr(1, 2).Should().BeLessThan(Arr(1, 2, 0));
        Arr(1, 3).Should().BeGreaterThan(Arr(1, 2, 9));
        Set(3, 1).Should().BeLessThan(Set(2));
        Obj(1, 5).Should().BeLessThan(Obj(2, 0));
        Obj(1, 5).Should().BeGreaterThan(Obj(1, 4));
    }
}
