// -----------------------------------------------------------------------
// <copyright file="AggregateBuiltins.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/topdown/aggregates.go and sets.go at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Runtime;

/// <summary>Aggregates (<c>count</c>, <c>sum</c>, <c>product</c>, <c>max</c>, <c>min</c>, <c>sort</c>) and set operators.</summary>
internal static class AggregateBuiltins
{
    public static void Register(IBuiltinRegistryBuilder builder)
    {
        builder.Add(new FuncBuiltin("count", (_, a) => RegoNumber.FromInt64(Count(a[0]))));
        builder.Add(new FuncBuiltin("sum", (_, a) => Fold(a[0], RegoNumber.FromInt64(0), (x, y) => x.Add(y))));
        builder.Add(new FuncBuiltin("product", (_, a) => Fold(a[0], RegoNumber.FromInt64(1), (x, y) => x.Multiply(y))));
        builder.Add(new FuncBuiltin("max", (_, a) => Extreme(a[0], 1)));
        builder.Add(new FuncBuiltin("min", (_, a) => Extreme(a[0], -1)));
        builder.Add(new FuncBuiltin("sort", (_, a) => a[0] switch
        {
            RegoArray array => new RegoArray(array.Items.Sort(RegoValue.Compare)),
            RegoSet set => new RegoArray(set.Items),
            _ => throw Operands.TypeError(1, a[0], "set", "array"),
        }));

        builder.Add(new FuncBuiltin("and", (_, a) =>
        {
            var right = Operands.Set(a[1], 2);
            return new RegoSet(Operands.Set(a[0], 1).Items.Where(right.Contains));
        }));
        builder.Add(new FuncBuiltin("or", (_, a) => new RegoSet(Operands.Set(a[0], 1).Items.Concat(Operands.Set(a[1], 2).Items))));
        builder.Add(new FuncBuiltin("intersection", (_, a) =>
        {
            var sets = SetOfSets(a[0]);
            return sets.Count == 0 ? RegoSet.Empty : new RegoSet(sets[0].Items.Where(x => sets.All(s => s.Contains(x))));
        }));
        builder.Add(new FuncBuiltin("union", (_, a) => new RegoSet(SetOfSets(a[0]).SelectMany(s => s.Items))));
    }

    private static long Count(RegoValue value) => value switch
    {
        RegoArray array => array.Count,
        RegoObject obj => obj.Count,
        RegoSet set => set.Count,
        RegoString s => s.CodePointLength,
        _ => throw Operands.TypeError(1, value, "array", "object", "set", "string"),
    };

    private static RegoNumber Fold(RegoValue collection, RegoNumber seed, Func<RegoNumber, RegoNumber, RegoNumber> step)
    {
        var result = seed;
        foreach (var item in Operands.SetOrArray(collection, 1))
        {
            result = step(result, item as RegoNumber ?? throw Operands.ElementError(1, collection, item, "number"));
        }

        return result;
    }

    // Empty collections are undefined, like upstream.
    private static RegoValue? Extreme(RegoValue collection, int sign)
    {
        RegoValue? best = null;
        foreach (var item in Operands.SetOrArray(collection, 1))
        {
            if (best is null || RegoValue.Compare(item, best) * sign > 0)
            {
                best = item;
            }
        }

        return best;
    }

    private static List<RegoSet> SetOfSets(RegoValue value)
    {
        var outer = Operands.Set(value, 1);
        return outer.Items.Select(x => x as RegoSet ?? throw Operands.ElementError(1, outer, x, "set")).ToList();
    }
}
