// -----------------------------------------------------------------------
// <copyright file="ValueOrderPropertyTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Runtime.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Runtime;

/// <summary>
/// Seeded property tests: CompareTo is a total order, Equals agrees with CompareTo == 0, and equal
/// values hash identically even when built through different representations.
/// </summary>
[TestClass]
public sealed class ValueOrderPropertyTests
{
    private static readonly string[] NumberLiterals =
    [
        "0", "-0", "1", "1.0", "10e-1", "-1", "2", "0.5", "5e-1", "1e400", "10e399", "-1e400",
        "12345678901234567890", "12345678901234567891", "9223372036854775807", "9223372036854775808", "1.0000000000000000000001",
    ];

    private static readonly string[] Strings = ["", "a", "b", "ab", "\U0001F600", "\uFF5E", "\U0001F600a", "\uD800"];

    [TestMethod]
    public void CompareTo_IsTotalOrder_ConsistentWithEqualsAndHash()
    {
        var random = new Random(42);
        var values = Enumerable.Range(0, 300).Select(_ => Generate(random, 3)).ToList();

        foreach (var a in values)
        {
            foreach (var b in values)
            {
                var ab = Math.Sign(a.CompareTo(b));
                ab.Should().Be(-Math.Sign(b.CompareTo(a)), $"antisymmetry of {a} and {b}");
                a.Equals(b).Should().Be(ab == 0, $"Equals agrees with CompareTo for {a} and {b}");
                if (ab == 0)
                {
                    a.GetHashCode().Should().Be(b.GetHashCode(), $"{a} equals {b}");
                }
            }
        }

        // A comparison sort only yields a fully ordered list when the order is transitive.
        var sorted = values.Order().ToList();
        for (var i = 0; i < sorted.Count; i++)
        {
            for (var j = i + 1; j < sorted.Count; j++)
            {
                sorted[i].CompareTo(sorted[j]).Should().BeLessThanOrEqualTo(0, $"transitivity: {sorted[i]} before {sorted[j]}");
            }
        }
    }

    [TestMethod]
    public void EqualValues_BuiltDifferently_AreEqualAndHashIdentically()
    {
        var random = new Random(7);
        for (var i = 0; i < 500; i++)
        {
            var value = Generate(random, 3);
            var twin = Rebuild(value);

            twin.Equals(value).Should().BeTrue($"{twin} rebuilt from {value}");
            twin.CompareTo(value).Should().Be(0);
            twin.GetHashCode().Should().Be(value.GetHashCode());
        }
    }

    private static RegoValue Generate(Random random, int depth)
    {
        var kind = (RegoValueKind)random.Next(depth > 0 ? 7 : 4);
        RegoValue[] Children() => Enumerable.Range(0, random.Next(4)).Select(_ => Generate(random, depth - 1)).ToArray();
        return kind switch
        {
            RegoValueKind.Null => RegoNull.Instance,
            RegoValueKind.Boolean => RegoBoolean.Of(random.Next(2) == 0),
            RegoValueKind.Number => RegoNumber.Parse(NumberLiterals[random.Next(NumberLiterals.Length)]),
            RegoValueKind.String => new RegoString(Strings[random.Next(Strings.Length)]),
            RegoValueKind.Array => new RegoArray(Children()),
            RegoValueKind.Object => new RegoObject(Children().Select(k => KeyValuePair.Create(k, Generate(random, 0)))),
            _ => new RegoSet(Children()),
        };
    }

    // Rebuilds with fresh instances, alternate number forms and reversed insertion order.
    private static RegoValue Rebuild(RegoValue value) => value switch
    {
        RegoNumber n => n.Small is { } small && small % 2 == 0
            ? RegoNumber.FromBigDecimal(n.ToBigDecimal())
            : RegoNumber.Parse(n.ToBigDecimal().ToString() + (n.IsInteger ? string.Empty : "0")),
        RegoString s => new RegoString(new string(s.Value.AsSpan())),
        RegoArray a => new RegoArray(a.Items.Select(Rebuild)),
        RegoObject o => new RegoObject(o.Reverse().Select(e => KeyValuePair.Create(Rebuild(e.Key), Rebuild(e.Value)))),
        RegoSet s => new RegoSet(s.Items.Reverse().Select(Rebuild)),
        _ => value,
    };
}
