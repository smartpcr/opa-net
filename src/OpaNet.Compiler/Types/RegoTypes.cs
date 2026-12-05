// -----------------------------------------------------------------------
// <copyright file="RegoTypes.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Ported from open-policy-agent/opa v1/types/types.go (NewAny, NewObject, Any.Contains/Merge/Union, Function.Union,
// Compare, Contains, Or, Select, Keys, Values, Nil, TypeOf, Arity, Void) at commit 7c0ba9d (tag v1.23.0), Apache-2.0.
// Upstream's nil Type (an unknown type) is a null RegoType here.
namespace OpaNet.Rego.Compiler.Types;

using System.Globalization;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Pipeline;

/// <summary>The operations of upstream's <c>types</c> package over <see cref="RegoType"/>.</summary>
public static class RegoTypes
{
    [ThreadStatic]
    private static RecursivePairs? comparing;

    /// <summary>types.A: the unconstrained <c>any</c>.</summary>
    public static AnyType A => AnyType.Instance;

    /// <summary>types.S.</summary>
    public static StringType S => StringType.Instance;

    /// <summary>types.N.</summary>
    public static NumberType N => NumberType.Instance;

    /// <summary>types.B.</summary>
    public static BooleanType B => BooleanType.Instance;

    /// <summary>types.Nl.</summary>
    public static NullType Nl => NullType.Instance;

    /// <summary>types.NewAny: the union of <paramref name="of"/>, sorted with <see cref="Compare"/>.</summary>
    public static AnyType NewAny(params IEnumerable<RegoType> of)
    {
        var list = of.ToList();
        list.Sort(Compare);
        return list.Count == 0 ? A : new AnyType(list);
    }

    /// <summary>types.NewObject: static properties are sorted by key.</summary>
    public static ObjectType NewObject(IEnumerable<StaticProperty>? statics, DynamicProperty? dynamic)
    {
        var list = statics?.ToList() ?? [];
        list.Sort((x, y) => ComparePropertyKeys(x.Key, y.Key));
        return new ObjectType(list, dynamic);
    }

    /// <summary>types.Compare: orders by kind, then structurally within a kind; null (unknown) sorts first.</summary>
    public static int Compare(RegoType? a, RegoType? b)
    {
        if (a is not RecursiveType && b is not RecursiveType)
        {
            return CompareUnwrapped(a, b);
        }

        // A pair met again while it is still being compared closes a cycle: equal so far, so equal (coinduction).
        comparing ??= new RecursivePairs();
        if (!comparing.Enter(a, b))
        {
            return 0;
        }

        try
        {
            return CompareUnwrapped(UnwrapRecursive(a), UnwrapRecursive(b));
        }
        finally
        {
            comparing.Exit(a, b);
        }
    }

    private static int CompareUnwrapped(RegoType? a, RegoType? b)
    {
        var rank = Rank(a).CompareTo(Rank(b));
        if (rank != 0)
        {
            return rank;
        }

        switch (a)
        {
            case ArrayType arrayA:
            {
                var arrayB = (ArrayType)b!;
                if (ReferenceEquals(arrayA, arrayB))
                {
                    return 0;
                }

                var dynamic = CompareOptional(arrayA.Dynamic, arrayB.Dynamic);
                return dynamic != 0 ? dynamic : CompareSlices(arrayA.Static, arrayB.Static);
            }

            case ObjectType objectA:
            {
                var objectB = (ObjectType)b!;
                if (ReferenceEquals(objectA, objectB))
                {
                    return 0;
                }

                if (objectA.Dynamic is not null && objectB.Dynamic is null)
                {
                    return 1;
                }

                if (objectA.Dynamic is null && objectB.Dynamic is not null)
                {
                    return -1;
                }

                if (objectA.Dynamic is not null && objectB.Dynamic is not null)
                {
                    var cmp = Compare(objectA.Dynamic.Key, objectB.Dynamic.Key);
                    if (cmp != 0)
                    {
                        return cmp;
                    }

                    cmp = Compare(objectA.Dynamic.Value, objectB.Dynamic.Value);
                    if (cmp != 0)
                    {
                        return cmp;
                    }
                }

                var min = Math.Min(objectA.Static.Count, objectB.Static.Count);
                for (var i = 0; i < min; i++)
                {
                    var cmp = ComparePropertyKeys(objectA.Static[i].Key, objectB.Static[i].Key);
                    if (cmp == 0)
                    {
                        cmp = Compare(objectA.Static[i].Value, objectB.Static[i].Value);
                    }

                    if (cmp != 0)
                    {
                        return cmp;
                    }
                }

                return objectA.Static.Count.CompareTo(objectB.Static.Count);
            }

            case SetType setA:
            {
                var setB = (SetType)b!;
                return (setA.Of, setB.Of) switch
                {
                    (null, null) => 0,
                    (null, _) => -1,
                    (_, null) => 1,
                    _ => Compare(setA.Of, setB.Of),
                };
            }

            case AnyType anyA:
                return CompareSlices(anyA.Of, ((AnyType)b!).Of);

            case FunctionType functionA:
            {
                var functionB = (FunctionType)b!;
                var cmp = functionA.Args.Count.CompareTo(functionB.Args.Count);
                if (cmp != 0)
                {
                    return cmp;
                }

                cmp = CompareSlices(functionA.Args, functionB.Args);
                if (cmp != 0)
                {
                    return cmp;
                }

                cmp = Compare(functionA.Result, functionB.Result);
                return cmp != 0 ? cmp : Compare(functionA.Variadic, functionB.Variadic);
            }

            default:
                return 0;
        }
    }

    /// <summary>Any.Contains: whether the union <paramref name="any"/> is a superset of <paramref name="other"/>.</summary>
    public static bool AnyContains(AnyType any, RegoType? other) =>
        other is not FunctionType && (any.Of.Count == 0 || any.Of.Any(t => Compare(t, other) == 0));

    /// <summary>types.Contains: whether <paramref name="a"/> is a superset of, or equal to, <paramref name="b"/>.</summary>
    public static bool Contains(RegoType? a, RegoType? b) =>
        a is AnyType any ? AnyContains(any, b) : Compare(a, b) == 0;

    /// <summary>types.Or: the union of <paramref name="a"/> and <paramref name="b"/>; a superset is returned unchanged.</summary>
    public static RegoType? Or(RegoType? a, RegoType? b)
    {
        if (a is null)
        {
            return b;
        }

        if (b is null)
        {
            return a;
        }

        if (a is FunctionType fa && b is FunctionType fb)
        {
            return Union(fa, fb);
        }

        if (a is FunctionType || b is FunctionType)
        {
            return null;
        }

        if (a is AnyType anyA)
        {
            return Merge(anyA, b);
        }

        if (b is AnyType anyB)
        {
            return Merge(anyB, a);
        }

        return Compare(a, b) == 0 ? a : NewAny(a, b);
    }

    /// <summary>Function.Union: argument-wise <see cref="Or"/> of two functions of equal arity, else null.</summary>
    public static FunctionType? Union(FunctionType? a, FunctionType? b)
    {
        if (b is null)
        {
            return a;
        }

        if (a is null)
        {
            return b;
        }

        if (a.Args.Count != b.Args.Count || (a.Variadic is null) != (b.Variadic is null))
        {
            return null;
        }

        var args = a.Args.Select((t, i) => Or(t, b.Args[i])).ToList();
        return new FunctionType(args, Or(a.Result, b.Result), Or(a.Variadic, b.Variadic));
    }

    /// <summary>types.Select: the type of the property or item <paramref name="key"/> (a constant) of <paramref name="a"/>.</summary>
    public static RegoType? Select(RegoType? a, AstValue key)
    {
        switch (UnwrapRecursive(a))
        {
            case ArrayType array:
                return key is NumberValue n && long.TryParse(n.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var pos)
                    ? SelectIndex(array, pos)
                    : null;

            case ObjectType obj:
                return SelectProperty(obj, key);

            case SetType set:
            {
                var tpe = TypeOf(key);
                if (Compare(set.Of, tpe) == 0)
                {
                    return set.Of;
                }

                return set.Of is AnyType anyOf && AnyContains(anyOf, tpe) ? tpe : null;
            }

            case AnyType any:
            {
                if (any.Of.Count == 0)
                {
                    return A;
                }

                RegoType? tpe = null;
                foreach (var member in any.Of)
                {
                    tpe = Or(Select(member, key), tpe);
                }

                return tpe;
            }

            default:
                return null;
        }
    }

    /// <summary>Array.Select: the type of the element at <paramref name="pos"/>.</summary>
    public static RegoType? SelectIndex(ArrayType array, long pos) =>
        pos < 0 ? null : pos < array.Static.Count ? array.Static[(int)pos] : array.Dynamic;

    /// <summary>Object.Select: a static property by (string) key, else the dynamic value when the key type fits.</summary>
    public static RegoType? SelectProperty(ObjectType obj, AstValue key)
    {
        foreach (var p in obj.Static)
        {
            if (ComparePropertyKeys(p.Key, key) == 0)
            {
                return p.Value;
            }
        }

        return obj.Dynamic is not null && Contains(obj.Dynamic.Key, TypeOf(key)) ? obj.Dynamic.Value : null;
    }

    /// <summary>Object.Select by string key.</summary>
    public static RegoType? SelectProperty(ObjectType obj, string key) => SelectProperty(obj, new StringValue(key));

    /// <summary>types.Keys: the type of the keys that can be enumerated for <paramref name="a"/>.</summary>
    public static RegoType? Keys(RegoType? a)
    {
        switch (UnwrapRecursive(a))
        {
            case ArrayType:
                return N;
            case ObjectType obj:
            {
                RegoType? tpe = null;
                foreach (var p in obj.Static)
                {
                    tpe = Or(tpe, TypeOf(p.Key));
                }

                if (obj.Dynamic is not null)
                {
                    tpe = Or(tpe, obj.Dynamic.Key);
                }

                return tpe;
            }

            case SetType set:
                return set.Of;
            case AnyType any:
            {
                if (any.Of.Count == 0)
                {
                    return A;
                }

                RegoType? tpe = null;
                foreach (var member in any.Of)
                {
                    tpe = Or(Keys(member), tpe);
                }

                return tpe;
            }

            default:
                return null;
        }
    }

    /// <summary>types.Values: the type of the values that can be enumerated for <paramref name="a"/>.</summary>
    public static RegoType? Values(RegoType? a)
    {
        switch (UnwrapRecursive(a))
        {
            case ArrayType array:
            {
                RegoType? tpe = null;
                foreach (var t in array.Static)
                {
                    tpe = Or(tpe, t);
                }

                return Or(tpe, array.Dynamic);
            }

            case ObjectType obj:
            {
                RegoType? tpe = null;
                foreach (var p in obj.Static)
                {
                    tpe = Or(tpe, p.Value);
                }

                return obj.Dynamic is null ? tpe : Or(tpe, obj.Dynamic.Value);
            }

            case SetType set:
                return set.Of;
            case AnyType any:
            {
                if (any.Of.Count == 0)
                {
                    return A;
                }

                RegoType? tpe = null;
                foreach (var member in any.Of)
                {
                    tpe = Or(Values(member), tpe);
                }

                return tpe;
            }

            default:
                return null;
        }
    }

    /// <summary>types.Nil: whether <paramref name="a"/> is, or contains, an unknown type.</summary>
    public static bool Nil(RegoType? a) => Nil(a, null);

    /// <summary>unwrapRecursive: the type a <see cref="RecursiveType"/> stands for; any other type unchanged.</summary>
    public static RegoType? UnwrapRecursive(RegoType? a) => a is RecursiveType r ? r.Type : a;

    // nilRec: arrays and objects already visited are skipped, so a recursive type terminates.
    private static bool Nil(RegoType? a, HashSet<RegoType>? seen)
    {
        a = UnwrapRecursive(a);
        if (a is ArrayType or ObjectType && !(seen ??= new(ReferenceEqualityComparer.Instance)).Add(a))
        {
            return false;
        }

        return a switch
        {
            null => true,
            FunctionType f => f.Args.Any(t => Nil(t, seen)) || Nil(f.Result, seen),
            ArrayType array => array.Static.Any(t => Nil(t, seen)) || (array.Dynamic is not null && Nil(array.Dynamic, seen)),
            ObjectType obj => obj.Static.Any(p => Nil(p.Value, seen))
                              || (obj.Dynamic is not null && (Nil(obj.Dynamic.Key, seen) || Nil(obj.Dynamic.Value, seen))),
            SetType set => Nil(set.Of, seen),
            _ => false,
        };
    }

    /// <summary>types.Arity: the function's arity, 0 for a non-function and -1 for an unknown type.</summary>
    public static int Arity(RegoType? a) => a is null ? -1 : a is FunctionType f ? f.Args.Count : 0;

    /// <summary>types.Void: whether <paramref name="a"/> is a function without a result.</summary>
    public static bool Void(RegoType? a) => a is FunctionType { Result: null };

    /// <summary>
    /// types.TypeOf over the JSON form of a constant value: scalars map to their type, arrays and objects to
    /// closed composites of their members' types. Scalar object keys are kept as static property keys; other
    /// keys become the dynamic property.
    /// </summary>
    public static RegoType? TypeOf(AstValue value)
    {
        switch (value)
        {
            case NullValue:
                return Nl;
            case BooleanValue:
                return B;
            case NumberValue:
                return N;
            case StringValue:
                return S;
            case ArrayValue array:
                return new ArrayType(array.Elements.Select(e => TypeOf(e.Value)).ToList(), null);
            case SetValue set:
            {
                // ast.JSON renders sets as arrays.
                return new ArrayType(set.Elements.Select(e => TypeOf(e.Value)).ToList(), null);
            }

            case ObjectValue obj:
            {
                var statics = new List<StaticProperty>();
                DynamicProperty? dynamic = null;
                foreach (var item in obj.Items)
                {
                    if (RegoText.IsScalar(item.Key.Value))
                    {
                        statics.Add(new StaticProperty(item.Key.Value, TypeOf(item.Value.Value)));
                    }
                    else
                    {
                        dynamic = new DynamicProperty(
                            Or(dynamic?.Key, TypeOf(item.Key.Value)),
                            Or(dynamic?.Value, TypeOf(item.Value.Value)));
                    }
                }

                return NewObject(statics, dynamic);
            }

            default:
                return null;
        }
    }

    /// <summary>
    /// util.Compare over property keys: two strings compare in code-point order, other constants by upstream's
    /// value order (null, boolean, number, string, ...).
    /// </summary>
    public static int ComparePropertyKeys(AstValue a, AstValue b) =>
        a is StringValue sa && b is StringValue sb ? CompareKeys(sa.Value, sb.Value) : AstComparer.Compare(a, b);
    /// <summary>Go's string comparison: byte-wise over UTF-8, which is code-point order.</summary>
    public static int CompareKeys(string a, string b)
    {
        var runesA = a.EnumerateRunes();
        var runesB = b.EnumerateRunes();
        while (true)
        {
            var hasA = runesA.MoveNext();
            var hasB = runesB.MoveNext();
            if (!hasA || !hasB)
            {
                return hasA.CompareTo(hasB);
            }

            var cmp = runesA.Current.Value.CompareTo(runesB.Current.Value);
            if (cmp != 0)
            {
                return cmp;
            }
        }
    }

    // Any.Merge, with Any.Union when other is a union too.
    private static AnyType Merge(AnyType any, RegoType other)
    {
        if (other is AnyType otherAny)
        {
            if (any.Of.Count == 0)
            {
                return any;
            }

            if (otherAny.Of.Count == 0)
            {
                return otherAny;
            }

            var merged = new List<RegoType>(any.Of);
            foreach (var t in otherAny.Of)
            {
                if (!merged.Any(m => Compare(m, t) == 0))
                {
                    merged.Add(t);
                }
            }

            merged.Sort(Compare);
            return new AnyType(merged);
        }

        if (AnyContains(any, other))
        {
            return any;
        }

        var list = new List<RegoType>(any.Of) { other };
        list.Sort(Compare);
        return new AnyType(list);
    }

    private static int CompareOptional(RegoType? a, RegoType? b) =>
        (a, b) switch
        {
            (not null, null) => 1,
            (null, not null) => -1,
            (not null, not null) => Compare(a, b),
            _ => 0,
        };

    private static int CompareSlices(IReadOnlyList<RegoType?> a, IReadOnlyList<RegoType?> b)
    {
        var min = Math.Min(a.Count, b.Count);
        for (var i = 0; i < min; i++)
        {
            var cmp = Compare(a[i], b[i]);
            if (cmp != 0)
            {
                return cmp;
            }
        }

        return a.Count.CompareTo(b.Count);
    }

    // types.go typeOrder (shifted by one so that nil, -1 upstream, is 0).
    private static int Rank(RegoType? type) =>
        type switch
        {
            null => 0,
            NullType => 1,
            BooleanType => 2,
            NumberType => 3,
            StringType => 4,
            ArrayType => 5,
            ObjectType => 6,
            SetType => 7,
            AnyType => 8,
            FunctionType => 9,
            _ => throw new InvalidOperationException($"Unknown type {type.GetType().Name}."),
        };
}
