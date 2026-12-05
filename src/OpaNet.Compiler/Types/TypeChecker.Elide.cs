// -----------------------------------------------------------------------
// <copyright file="TypeChecker.Elide.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Ported from open-policy-agent/opa v1/ast/check_elide.go at commit 7c0ba9d (tag v1.23.0), Apache-2.0, with
// ArgErrDetail.Lines/diffArg and UnificationErrDetail.Lines from check.go: detail lines wider than 80 runes are
// re-rendered keeping only the structure that shows how the two types differ. Upstream's NamedType (a builtin
// parameter name) is modelled as a (name, type) pair.
namespace OpaNet.Rego.Compiler.Types;

/// <content>Type error detail elision.</content>
public sealed partial class TypeChecker
{
    private const string TypeElision = "...";
    private const int MaxTypeErrLineWidth = 80;
    private const int MaxElidedTypeWidth = 32;
    private const int MaxTypeDiffDepth = 8;

    internal static bool TooWideForTypeErr(params string[] lines) => lines.Any(l => RuneCount(l) > MaxTypeErrLineWidth);

    // utf8.RuneCountInString: widths are in code points, not UTF-16 units or grapheme clusters.
    internal static int RuneCount(string s) => s.EnumerateRunes().Count();

    private static string Named(string? name, string text) => string.IsNullOrEmpty(name) ? text : name + ": " + text;

    // ArgErrDetail.Lines.
    private static List<string> ArgLines(List<RegoType?> have, List<(string? Name, RegoType? Type)> want, RegoType? variadic)
    {
        var wantText = want.Select(w => Named(w.Name, RegoType.Sprint(w.Type))).ToList();
        if (variadic is not null)
        {
            wantText.Add(RegoType.Sprint(variadic) + "...");
        }

        var haveLine = "have: (" + string.Join(", ", have.Select(RegoType.Sprint)) + ")";
        var wantLine = "want: (" + string.Join(", ", wantText) + ")";
        if (!TooWideForTypeErr(haveLine, wantLine))
        {
            return [haveLine, wantLine];
        }

        // Positions that only exist on one side have nothing to be compared against and are collapsed.
        var haveArgs = have.Select(ElideType).ToList();
        var wantArgs = want.Select(w => Named(w.Name, ElideNamedType(w.Name, w.Type))).ToList();
        for (var i = 0; i < Math.Min(have.Count, want.Count); i++)
        {
            // diffArg: an argument the function would have accepted is not what the error is about.
            if (have[i] is not null && want[i].Type is not null && Unifies(have[i], want[i].Type))
            {
                (haveArgs[i], wantArgs[i]) = (ElideType(have[i]), Named(want[i].Name, ElideNamedType(want[i].Name, want[i].Type)));
            }
            else
            {
                var (l, r) = DiffTypes(have[i], want[i].Type, 0);
                (haveArgs[i], wantArgs[i]) = (l, Named(want[i].Name, r));
            }
        }

        if (variadic is not null)
        {
            wantArgs.Add(ElideType(variadic) + "...");
        }

        return ["have: (" + string.Join(", ", haveArgs) + ")", "want: (" + string.Join(", ", wantArgs) + ")"];
    }

    // UnificationErrDetail.Lines.
    private static List<string> UnificationLines(RegoType? left, RegoType? right)
    {
        var leftLine = "left  : " + RegoType.Sprint(left);
        var rightLine = "right : " + RegoType.Sprint(right);
        if (TooWideForTypeErr(leftLine, rightLine))
        {
            var (l, r) = DiffTypes(left, right, 0);
            (leftLine, rightLine) = ("left  : " + l, "right : " + r);
        }

        List<string> lines = [leftLine, rightLine];
        var kind = (left, right) switch
        {
            (ObjectType, ObjectType) => "objects",
            (ArrayType, ArrayType) => "arrays",
            (SetType, SetType) => "sets",
            _ => null,
        };
        if (kind is not null)
        {
            lines.Add("hint  : both sides are " + kind + " but their types differ, so they can never be equal (see " + MatchErrorDocsUrl + ")");
        }

        return lines;
    }

    // elideType over a NamedType: the name is part of the width but not a level of nesting.
    internal static string ElideNamedType(string? name, RegoType? t) =>
        string.IsNullOrEmpty(name) || RuneCount(Named(name, RegoType.Sprint(t))) <= MaxElidedTypeWidth
            ? RegoType.Sprint(t)
            : SprintElided(t, 0);

    // elideType: collapses t to its outermost type constructor unless it is short.
    internal static string ElideType(RegoType? t)
    {
        var full = RegoType.Sprint(t);
        return RuneCount(full) <= MaxElidedTypeWidth ? full : SprintElided(t, 0);
    }

    private static string SprintElided(RegoType? t, int depth)
    {
        if (depth < 0)
        {
            return RegoType.Sprint(t);
        }

        switch (t)
        {
            case null:
                return RegoType.Sprint(t);
            case SetType set:
                return set.Of is null ? set.ToString() : depth == 0 ? "set[" + TypeElision + "]" : "set[" + SprintElided(set.Of, depth - 1) + "]";
            case ArrayType arr:
            {
                var stat = depth == 0 && arr.Static.Count > 0 ? [TypeElision] : arr.Static.Select(s => SprintElided(s, depth - 1)).ToList();
                var dyn = arr.Dynamic is null ? string.Empty : depth == 0 ? TypeElision : SprintElided(arr.Dynamic, depth - 1);
                return SprintComposite("array", stat, dyn);
            }

            case ObjectType obj:
            {
                var stat = depth == 0 && obj.Static.Count > 0
                    ? [TypeElision]
                    : obj.Static.Select(p => p.KeyText + ": " + SprintElided(p.Value, depth - 1)).ToList();
                var dyn = obj.Dynamic is null ? string.Empty
                    : depth == 0 ? TypeElision
                    : SprintElided(obj.Dynamic.Key, depth - 1) + ": " + SprintElided(obj.Dynamic.Value, depth - 1);
                return SprintComposite("object", stat, dyn);
            }

            case AnyType any:
                return any.Of.Count == 0 ? any.ToString()
                    : depth == 0 ? SprintAny([TypeElision])
                    : SprintAny(any.Of.Select(m => SprintElided(m, depth - 1)).ToList());
            case FunctionType f:
            {
                var parameters = new List<string>();
                if (depth == 0)
                {
                    if (f.Args.Count > 0 || f.Variadic is not null)
                    {
                        parameters.Add(TypeElision);
                    }

                    return SprintFunction(parameters, f.Result is null ? RegoType.Sprint(null) : TypeElision);
                }

                parameters.AddRange(f.Args.Select(a => SprintElided(a, depth - 1)));
                if (f.Variadic is not null)
                {
                    parameters.Add(SprintElided(f.Variadic, depth - 1) + "...");
                }

                return SprintFunction(parameters, SprintElided(f.Result, depth - 1));
            }

            default:
                return t.ToString();
        }
    }

    private static (string Left, string Right) DiffTypes(RegoType? a, RegoType? b, int depth)
    {
        if (depth >= MaxTypeDiffDepth || a is null || b is null || RegoType.Sprint(a) == RegoType.Sprint(b))
        {
            return (ElideType(a), ElideType(b));
        }

        switch (a, b)
        {
            case (SetType sa, SetType sb) when sa.Of is not null && sb.Of is not null:
            {
                var (l, r) = DiffTypes(sa.Of, sb.Of, depth + 1);
                return ("set[" + l + "]", "set[" + r + "]");
            }

            case (ArrayType aa, ArrayType ab):
                return DiffArrays(aa, ab, depth);
            case (ObjectType oa, ObjectType ob):
                return DiffObjects(oa, ob, depth);
            case (AnyType xa, AnyType xb):
                return DiffAnys(xa, xb);
            case (FunctionType fa, FunctionType fb) when fa.Args.Count == fb.Args.Count:
                return DiffFunctions(fa, fb, depth);
        }

        // The outermost type constructors already differ, which is all the reader needs to see.
        return (ElideType(a), ElideType(b));
    }

    private static (string, string) DiffArrays(ArrayType a, ArrayType b, int depth)
    {
        if (a.Static.Count != b.Static.Count || (a.Dynamic is null) != (b.Dynamic is null))
        {
            return (SprintElided(a, 1), SprintElided(b, 1));
        }

        var (left, right) = (new List<string>(), new List<string>());
        for (var i = 0; i < a.Static.Count; i++)
        {
            var (l, r) = DiffTypes(a.Static[i], b.Static[i], depth + 1);
            left.Add(l);
            right.Add(r);
        }

        var (dynLeft, dynRight) = a.Dynamic is null ? (string.Empty, string.Empty) : DiffTypes(a.Dynamic, b.Dynamic, depth + 1);
        return (SprintComposite("array", left, dynLeft), SprintComposite("array", right, dynRight));
    }

    private static (string, string) DiffObjects(ObjectType a, ObjectType b, int depth)
    {
        var (aProps, bProps) = (a.Static, b.Static);
        var (left, right) = (new List<string>(), new List<string>());
        var elided = false;
        int i = 0, j = 0;
        while (i < aProps.Count || j < bProps.Count)
        {
            var cmp = j == bProps.Count ? -1 : i == aProps.Count ? 1 : Math.Sign(RegoTypes.ComparePropertyKeys(aProps[i].Key, bProps[j].Key));
            if (cmp < 0)
            {
                left.Add(aProps[i].KeyText + ": " + ElideType(aProps[i].Value));
                i++;
            }
            else if (cmp > 0)
            {
                right.Add(bProps[j].KeyText + ": " + ElideType(bProps[j].Value));
                j++;
            }
            else
            {
                if (RegoType.Sprint(aProps[i].Value) == RegoType.Sprint(bProps[j].Value))
                {
                    elided = true;
                }
                else
                {
                    var (l, r) = DiffTypes(aProps[i].Value, bProps[j].Value, depth + 1);
                    left.Add(aProps[i].KeyText + ": " + l);
                    right.Add(bProps[j].KeyText + ": " + r);
                }

                i++;
                j++;
            }
        }

        var (dynLeft, dynRight) = (string.Empty, string.Empty);
        if (a.Dynamic is not null && b.Dynamic is not null)
        {
            var (kl, kr) = DiffTypes(a.Dynamic.Key, b.Dynamic.Key, depth + 1);
            var (vl, vr) = DiffTypes(a.Dynamic.Value, b.Dynamic.Value, depth + 1);
            (dynLeft, dynRight) = (kl + ": " + vl, kr + ": " + vr);
        }
        else if (a.Dynamic is not null)
        {
            dynLeft = ElideType(a.Dynamic.Key) + ": " + ElideType(a.Dynamic.Value);
        }
        else if (b.Dynamic is not null)
        {
            dynRight = ElideType(b.Dynamic.Key) + ": " + ElideType(b.Dynamic.Value);
        }

        return (SprintComposite("object", WithElision(left, elided), dynLeft), SprintComposite("object", WithElision(right, elided), dynRight));
    }

    // The members of an any are unordered for the reader, so those on both sides are dropped.
    private static (string, string) DiffAnys(AnyType a, AnyType b)
    {
        static bool ContainsType(AnyType haystack, RegoType needle) => haystack.Of.Any(t => RegoType.Sprint(t) == RegoType.Sprint(needle));
        var elided = a.Of.Any(t => ContainsType(b, t));
        var left = a.Of.Where(t => !ContainsType(b, t)).Select(ElideType).ToList();
        var right = b.Of.Where(t => !ContainsType(a, t)).Select(ElideType).ToList();
        return (SprintAny(WithElision(left, elided)), SprintAny(WithElision(right, elided)));
    }

    private static (string, string) DiffFunctions(FunctionType a, FunctionType b, int depth)
    {
        var (left, right) = (new List<string>(), new List<string>());
        for (var i = 0; i < a.Args.Count; i++)
        {
            var (l, r) = DiffTypes(a.Args[i], b.Args[i], depth + 1);
            left.Add(l);
            right.Add(r);
        }

        if (a.Variadic is not null && b.Variadic is not null)
        {
            var (l, r) = DiffTypes(a.Variadic, b.Variadic, depth + 1);
            left.Add(l + "...");
            right.Add(r + "...");
        }
        else if (a.Variadic is not null)
        {
            left.Add(ElideType(a.Variadic) + "...");
        }
        else if (b.Variadic is not null)
        {
            right.Add(ElideType(b.Variadic) + "...");
        }

        var (resLeft, resRight) = DiffTypes(a.Result, b.Result, depth + 1);
        return (SprintFunction(left, resLeft), SprintFunction(right, resRight));
    }

    private static List<string> WithElision(List<string> parts, bool elided) => elided ? [.. parts, TypeElision] : parts;

    private static string SprintComposite(string prefix, List<string> stat, string dynamic) =>
        prefix + (stat.Count > 0 ? "<" + string.Join(", ", stat) + ">" : string.Empty) + (dynamic.Length > 0 ? "[" + dynamic + "]" : string.Empty);

    private static string SprintAny(List<string> of) => of.Count == 0 ? "any" : "any<" + string.Join(", ", of) + ">";

    private static string SprintFunction(List<string> args, string result) => "(" + string.Join(", ", args) + ") => " + result;
}
