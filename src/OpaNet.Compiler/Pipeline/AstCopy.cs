// -----------------------------------------------------------------------
// <copyright file="AstCopy.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/policy.go (Expr/Body helpers) and v1/ast/transform.go (TransformVars) at
// commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline;

using OpaNet.Rego.Ast;

/// <summary>
/// Copy-with helpers for the immutable AST. Upstream stages mutate nodes in place; the ported stages rebuild the
/// nodes they change instead, preserving locations and flags.
/// </summary>
internal static class AstCopy
{
    public static Term Value(Term term, AstValue value) =>
        ReferenceEquals(term.Value, value) ? term : new Term(value) { Location = term.Location };

    public static Term VarTerm(string name, Location? location = null) => new(new Var(name)) { Location = location };

    public static Term OperatorTerm(string name, Location? location) =>
        new(new Ref([VarTerm(name, location)])) { Location = location };

    public static Expr Expr(Expr e, AstNode? terms = null, IReadOnlyList<With>? with = null, int? index = null, bool? fromAssignment = null) => new()
    {
        Index = index ?? e.Index,
        Negated = e.Negated,
        Generated = e.Generated,
        FromAssignment = fromAssignment ?? e.FromAssignment,
        Terms = terms ?? e.Terms,
        With = with ?? e.With,
        Location = e.Location,
    };

    public static Head Head(Head h, Ref? reference = null, IReadOnlyList<Term>? args = null, Term? key = null, Term? value = null) => new()
    {
        Name = h.Name,
        Reference = reference ?? h.Reference,
        Args = args ?? h.Args,
        Key = key ?? h.Key,
        Value = value ?? h.Value,
        Assign = h.Assign,
        Location = h.Location,
    };

    /// <summary>policy.go isGlobalBuiltin: a call whose operator is the one-var ref <paramref name="name"/>.</summary>
    public static bool IsGlobalCall(Expr e, string name) =>
        e.Terms is CallTerms ct && ct.Terms[0].Value is Ref { Terms.Count: 1 } r && r.Terms[0].Value is Var v && v.Name == name;

    public static bool IsAssignment(Expr e) => IsGlobalCall(e, "assign");

    public static bool IsEquality(Expr e) => IsGlobalCall(e, "eq");

    /// <summary>policy.go validEqAssignArgCount.</summary>
    public static bool HasTwoOperands(Expr e) => e.Terms is CallTerms { Terms.Count: 3 };

    public static Term Operand(Expr e, int i) => ((CallTerms)e.Terms).Terms[i + 1];

    /// <summary>The <c>true</c> body upstream appends to empty bodies.</summary>
    public static Expr TrueExpr(int index) => new() { Index = index, Terms = new Term(new BooleanValue(true)) };

    /// <summary>Reindexes <paramref name="exprs"/> as policy.go Body.Append does.</summary>
    public static Body Body(IEnumerable<Expr> exprs) =>
        new([.. exprs.Select((e, i) => e.Index == i ? e : Expr(e, index: i))]);

    /// <summary>transform.go TransformVars: replaces vars everywhere under <paramref name="term"/>.</summary>
    public static Term MapVars(Term term, Func<string, string?> map) => Value(term, MapVars(term.Value, map));

    public static AstValue MapVars(AstValue value, Func<string, string?> map) => value switch
    {
        Var v => map(v.Name) is { } n && n != v.Name ? new Var(n) : v,
        Ref r => new Ref([.. r.Terms.Select(t => MapVars(t, map))]),
        ArrayValue a => new ArrayValue([.. a.Elements.Select(t => MapVars(t, map))]),
        SetValue s => new SetValue([.. s.Elements.Select(t => MapVars(t, map))]),
        ObjectValue o => new ObjectValue([.. o.Items.Select(i => new ObjectItem(MapVars(i.Key, map), MapVars(i.Value, map)))]),
        Call c => new Call([.. c.Terms.Select(t => MapVars(t, map))]),
        ArrayComprehension ac => new ArrayComprehension(MapVars(ac.Term, map), MapVars(ac.Body, map)),
        SetComprehension sc => new SetComprehension(MapVars(sc.Term, map), MapVars(sc.Body, map)),
        ObjectComprehension oc => new ObjectComprehension(MapVars(oc.Key, map), MapVars(oc.Value, map), MapVars(oc.Body, map)),
        TemplateString ts => new TemplateString([.. ts.Parts.Select(p => p is Term t ? (AstNode)MapVars(t, map) : MapVars((Expr)p, map))], ts.MultiLine),
        _ => value,
    };

    public static Body MapVars(Body body, Func<string, string?> map) => new([.. body.Exprs.Select(e => MapVars(e, map))]);

    public static Expr MapVars(Expr e, Func<string, string?> map)
    {
        AstNode terms = e.Terms switch
        {
            Term t => MapVars(t, map),
            CallTerms ct => new CallTerms([.. ct.Terms.Select(t => MapVars(t, map))]) { Location = ct.Location },
            SomeDecl sd => new SomeDecl { Symbols = [.. sd.Symbols.Select(t => MapVars(t, map))], Location = sd.Location },
            Every ev => new Every
            {
                Key = ev.Key is null ? null : MapVars(ev.Key, map),
                Value = MapVars(ev.Value, map),
                Domain = MapVars(ev.Domain, map),
                Body = MapVars(ev.Body, map),
                Location = ev.Location,
            },
            Not n => new Not { Body = MapVars(n.Body, map), ExplicitBody = n.ExplicitBody, Location = n.Location },
            LogicalAnd la => new LogicalAnd { Lhs = MapVars(la.Lhs, map), Rhs = MapVars(la.Rhs, map), ExplicitLhs = la.ExplicitLhs, ExplicitRhs = la.ExplicitRhs, Location = la.Location },
            LogicalOr lo => new LogicalOr { Lhs = MapVars(lo.Lhs, map), Rhs = MapVars(lo.Rhs, map), ExplicitLhs = lo.ExplicitLhs, ExplicitRhs = lo.ExplicitRhs, Location = lo.Location },
            _ => e.Terms,
        };
        return Expr(e, terms, [.. e.With.Select(w => new With { Target = MapVars(w.Target, map), Value = MapVars(w.Value, map), Location = w.Location })]);
    }
}
