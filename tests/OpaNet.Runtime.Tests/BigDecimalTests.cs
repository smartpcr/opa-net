// -----------------------------------------------------------------------
// <copyright file="BigDecimalTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Runtime.Tests;

using System.Globalization;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Runtime.Numerics;

[TestClass]
public sealed class BigDecimalTests
{
    [TestMethod]
    [DataRow("0", "0")]
    [DataRow("-0.000", "0")]
    [DataRow("1.2300", "1.23")]
    [DataRow("1e400", "1e+400")]
    [DataRow("-12.5e-10", "-1.25e-9")]
    [DataRow("123E+2", "12300")]
    [DataRow("0.000001", "0.000001")]
    [DataRow("100000000000000000000", "100000000000000000000")]
    public void Parse_NormalizesAndFormatsAsJson(string text, string expected)
    {
        BigDecimal.Parse(text).ToString().Should().Be(expected);
    }

    [TestMethod]
    public void Parse_HugeExponentOnZero_IsZero_ButOverflowsOtherwise()
    {
        BigDecimal.Parse("0e99999999999999").Should().Be(BigDecimal.Zero);
        var act = () => BigDecimal.Parse("1e99999999999999");
        act.Should().Throw<OverflowException>();
    }

    [TestMethod]
    public void Compare_HugeExponentGap_DoesNotMaterializeDigits()
    {
        var huge = BigDecimal.Parse("1e1000000000");
        var tiny = BigDecimal.Parse("1e-1000000000");

        huge.CompareTo(BigDecimal.One).Should().BePositive();
        tiny.CompareTo(BigDecimal.One).Should().BeNegative();
        (-huge).CompareTo(-tiny).Should().BeNegative();
        BigDecimal.Parse("1.5e400").CompareTo(BigDecimal.Parse("1.49999e400")).Should().BePositive();
    }

    [TestMethod]
    [DataRow("1", "3", "0.3333333333333333333333333333333333")]
    [DataRow("2", "3", "0.6666666666666666666666666666666667")]
    [DataRow("-2", "3", "-0.6666666666666666666666666666666667")]
    [DataRow("1e400", "4", "2.5e+399")]
    [DataRow("10", "-4", "-2.5")]
    [DataRow("1", "1e-400", "1e+400")]
    public void Divide_RoundsToPrecisionHalfEven(string a, string b, string expected)
    {
        BigDecimal.Parse(a).Divide(BigDecimal.Parse(b)).ToString().Should().Be(expected);
    }

    [TestMethod]
    public void Divide_ByZero_Throws()
    {
        var act = () => BigDecimal.One.Divide(BigDecimal.Zero);
        act.Should().Throw<DivideByZeroException>();
    }

    [TestMethod]
    [DataRow("2.5", 0, MidpointRounding.ToEven, "2")]
    [DataRow("3.5", 0, MidpointRounding.ToEven, "4")]
    [DataRow("2.5", 0, MidpointRounding.AwayFromZero, "3")]
    [DataRow("-2.5", 0, MidpointRounding.AwayFromZero, "-3")]
    [DataRow("-2.1", 0, MidpointRounding.ToNegativeInfinity, "-3")]
    [DataRow("2.1", 0, MidpointRounding.ToPositiveInfinity, "3")]
    [DataRow("-2.9", 0, MidpointRounding.ToZero, "-2")]
    [DataRow("1.2345", 2, MidpointRounding.ToEven, "1.23")]
    [DataRow("1250", -2, MidpointRounding.ToEven, "1200")]
    [DataRow("1e-1000000000", 0, MidpointRounding.ToPositiveInfinity, "1")]
    [DataRow("1e-1000000000", 0, MidpointRounding.AwayFromZero, "0")]
    [DataRow("-1e-1000000000", 0, MidpointRounding.ToNegativeInfinity, "-1")]
    public void Round_HonoursMode(string value, int decimals, MidpointRounding mode, string expected)
    {
        BigDecimal.Parse(value).Round(decimals, mode).ToString().Should().Be(expected);
    }

    [TestMethod]
    public void Truncate_DropsFraction()
    {
        BigDecimal.Parse("-7.99").Truncate().Should().Be((BigDecimal)(-7));
        BigDecimal.Parse("7.99").Truncate(1).ToString().Should().Be("7.9");
    }

    [TestMethod]
    public void Arithmetic_AgreesWithSystemDecimal_Property()
    {
        var random = new Random(20261203);
        for (var i = 0; i < 2000; i++)
        {
            var a = RandomDecimal(random);
            var b = RandomDecimal(random);
            var x = Parse(a);
            var y = Parse(b);

            x.Add(y).Should().Be(Parse(a + b), $"{a} + {b}");
            x.Subtract(y).Should().Be(Parse(a - b), $"{a} - {b}");
            x.Multiply(y).Should().Be(Parse(a * b), $"{a} * {b}");
            Math.Sign(x.CompareTo(y)).Should().Be(a.CompareTo(b), $"{a} <=> {b}");
            x.Equals(y).Should().Be(a == b);
            Parse(decimal.Round(a, 2, MidpointRounding.ToEven)).Should().Be(x.Round(2, MidpointRounding.ToEven), $"round({a})");
            Parse(decimal.Truncate(a)).Should().Be(x.Truncate(), $"truncate({a})");
        }
    }

    private static BigDecimal Parse(decimal value) => BigDecimal.Parse(value.ToString(CultureInfo.InvariantCulture));

    private static decimal RandomDecimal(Random random)
    {
        var mantissa = random.NextInt64(-10_000_000_000, 10_000_000_000);
        var value = new decimal((int)(Math.Abs(mantissa) & 0xFFFFFFFF), (int)(Math.Abs(mantissa) >> 32), 0, mantissa < 0, (byte)random.Next(0, 7));
        return random.Next(10) == 0 ? decimal.Round(value) : value;
    }
}
