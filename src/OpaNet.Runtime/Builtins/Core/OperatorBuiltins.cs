// -----------------------------------------------------------------------
// <copyright file="OperatorBuiltins.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/topdown/eq.go, comparison.go and aggregates.go (member builtins) at
// commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Runtime;

/// <summary>Operators: unification/assignment, comparison and the <c>in</c> membership builtins.</summary>
internal static class OperatorBuiltins
{
    public static void Register(IBuiltinRegistryBuilder builder)
    {
        // The evaluator unifies `eq`/`assign` expressions itself; these bodies serve the call-as-value form.
        builder.Add(Compare("assign", c => c == 0));
        builder.Add(Compare("eq", c => c == 0));
        builder.Add(Compare("equal", c => c == 0));
        builder.Add(Compare("neq", c => c != 0));
        builder.Add(Compare("lt", c => c < 0));
        builder.Add(Compare("lte", c => c <= 0));
        builder.Add(Compare("gt", c => c > 0));
        builder.Add(Compare("gte", c => c >= 0));
        builder.Add(new FuncBuiltin("internal.member_2", (_, a) => RegoBoolean.Of(Member(a[0], a[1]))));
        builder.Add(new FuncBuiltin("internal.member_3", (_, a) => RegoBoolean.Of(MemberWithKey(a[0], a[1], a[2]))));
    }

    private static FuncBuiltin Compare(string name, Func<int, bool> predicate) =>
        new(name, (_, a) => RegoBoolean.Of(predicate(RegoValue.Compare(a[0], a[1]))));

    private static bool Member(RegoValue item, RegoValue collection) => collection switch
    {
        RegoSet set => set.Contains(item),
        RegoArray array => array.Items.Contains(item),
        RegoObject obj => obj.Values.Contains(item),
        _ => false,
    };

    private static bool MemberWithKey(RegoValue key, RegoValue value, RegoValue collection) => collection switch
    {
        RegoObject obj => obj.TryGetValue(key, out var found) && found == value,
        RegoSet set => set.Contains(key) && key == value,
        RegoArray array => key is RegoNumber index && index.TryGetInt64(out var i) && i >= 0 && i < array.Count
                           && array[(int)i] == value,
        _ => false,
    };
}
