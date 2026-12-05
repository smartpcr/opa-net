// -----------------------------------------------------------------------
// <copyright file="ArrayObjectBuiltins.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/topdown/array.go and object.go at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Runtime;

using System.Globalization;

/// <summary><c>array.concat</c>, <c>array.slice</c> and the <c>object.*</c> skeleton builtins.</summary>
internal static class ArrayObjectBuiltins
{
    public static void Register(IBuiltinRegistryBuilder builder)
    {
        builder.Add(new FuncBuiltin("array.concat", (_, a) =>
            new RegoArray(Operands.Array(a[0], 1).Items.AddRange(Operands.Array(a[1], 2).Items))));
        builder.Add(new FuncBuiltin("array.slice", (_, a) => Slice(Operands.Array(a[0], 1), a[1], a[2])));
        builder.Add(new FuncBuiltin("object.get", (_, a) => Get(a[0], a[1], a[2])));
        builder.Add(new FuncBuiltin("object.keys", (_, a) => new RegoSet(Operands.Object(a[0], 1).Keys)));
        builder.Add(new FuncBuiltin("object.remove", (_, a) => Select(Operands.Object(a[0], 1), a[1], keep: false)));
        builder.Add(new FuncBuiltin("object.filter", (_, a) => Select(Operands.Object(a[0], 1), a[1], keep: true)));
        builder.Add(new FuncBuiltin("object.union", (_, a) => Union(Operands.Object(a[0], 1), Operands.Object(a[1], 2))));
    }

    private static RegoArray Slice(RegoArray array, RegoValue startOperand, RegoValue stopOperand)
    {
        var start = Operands.Int(startOperand, 2);
        if (start >= array.Count)
        {
            return RegoArray.Empty;
        }

        var stop = Math.Clamp(Operands.Int(stopOperand, 3), 0, array.Count);
        start = Math.Clamp(start, 0, stop);
        return new RegoArray(array.Items[(int)start..(int)stop]);
    }

    private static RegoValue Get(RegoValue objectOperand, RegoValue path, RegoValue defaultValue)
    {
        var obj = Operands.Object(objectOperand, 1);
        if (path is not RegoArray steps)
        {
            return obj.Get(path) ?? defaultValue;
        }

        RegoValue? current = obj;
        foreach (var step in steps)
        {
            current = current switch
            {
                RegoObject o => o.Get(step),
                RegoArray arr when step is RegoNumber n && long.TryParse(n.ToString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var i)
                    && i >= 0 && i < arr.Count => arr[(int)i],
                RegoSet set when set.Contains(step) => step,
                _ => null,
            };
            if (current is null)
            {
                return defaultValue;
            }
        }

        return current;
    }

    // getObjectKeysParam: an array, set or object (its keys) of keys; remove drops them, filter keeps only them.
    private static RegoObject Select(RegoObject obj, RegoValue keysOperand, bool keep)
    {
        IEnumerable<RegoValue> keys = keysOperand switch
        {
            RegoArray array => array,
            RegoSet set => set,
            RegoObject keyObject => keyObject.Keys,
            _ => throw Operands.TypeError(2, keysOperand, "object", "set", "array"),
        };
        var selected = new RegoSet(keys);
        return new RegoObject(obj.Where(e => selected.Contains(e.Key) == keep));
    }

    // mergeWithOverwrite: b's values win, except that two objects under the same key merge recursively.
    private static RegoObject Union(RegoObject a, RegoObject b)
    {
        var result = a;
        foreach (var (key, value) in b)
        {
            result = result.SetItem(key, a.Get(key) is RegoObject left && value is RegoObject right ? Union(left, right) : value);
        }

        return result;
    }
}
