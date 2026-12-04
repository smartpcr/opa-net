// -----------------------------------------------------------------------
// <copyright file="VarVisitor.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/visit.go (VarVisitor, VarVisitorParams), v1/ast/varset.go (VarSet) and
// v1/ast/unify.go (Unify, isRefSafe, isCallSafe) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline;

using System.Collections;
using OpaNet.Rego.Ast;

/// <summary>varset.go VarSet: variable names, each with the location of an occurrence when one is known.</summary>
internal sealed class VarSet : IEnumerable<string>
{
    private readonly Dictionary<string, Location?> vars = new(StringComparer.Ordinal);

    public VarSet()
    {
    }

    public VarSet(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            this.Add(name);
        }
    }

    public int Count => this.vars.Count;

    public void Add(string name) => this.vars.TryAdd(name, null);

    public void AddLocation(string name, Location? location)
    {
        if (this.vars.ContainsKey(name))
        {
            this.vars[name] = location;
        }
    }

    public bool Contains(string name) => this.vars.ContainsKey(name);

    public void Remove(string name) => this.vars.Remove(name);

    public void Clear() => this.vars.Clear();

    public Location? LocationOf(string name) => this.vars.GetValueOrDefault(name);

    public VarSet Copy() => new(this.vars.Keys);

    public VarSet Diff(VarSet other)
    {
        var result = new VarSet();
        foreach (var (name, location) in this.vars)
        {
            if (!other.Contains(name))
            {
                result.vars[name] = location;
            }
        }

        return result;
    }

    public int DiffCount(VarSet other) => this.vars.Keys.Count(n => !other.Contains(n));

    public VarSet Intersect(VarSet other) => new(this.vars.Keys.Where(other.Contains));

    public void Update(IEnumerable<string> other)
    {
        foreach (var name in other)
        {
            this.Add(name);
        }
    }

    public bool SetEquals(VarSet other) => this.Count == other.Count && this.vars.Keys.All(other.Contains);

    public IReadOnlyList<string> Sorted() => [.. this.vars.Keys.Order(StringComparer.Ordinal)];

    public IEnumerator<string> GetEnumerator() => this.vars.Keys.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
}

/// <summary>visit.go VarVisitorParams.</summary>
internal sealed record VarVisitorParams
{
    /// <summary>compile.go SafetyCheckVisitorParams.</summary>
    public static readonly VarVisitorParams Safety = new() { SkipRefCallHead = true, SkipClosures = true };

    /// <summary>The parameters upstream uses to find the vars a call or unification can bind.</summary>
    public static readonly VarVisitorParams Outputs = new() { SkipClosures = true, SkipSets = true, SkipObjectKeys = true, SkipRefHead = true };

    public bool SkipRefHead { get; init; }

    public bool SkipRefCallHead { get; init; }

    public bool SkipObjectKeys { get; init; }

    public bool SkipClosures { get; init; }

    public bool SkipWithTarget { get; init; }

    public bool SkipSets { get; init; }

    public bool SkipTemplateStrings { get; init; }

    public bool SkipWildcardVars { get; init; }

    public Func<VarVisitor, object, bool>? CustomVisit { get; init; }
}

/// <summary>visit.go VarVisitor: collects the vars under a node, as controlled by <see cref="VarVisitorParams"/>.</summary>
internal sealed class VarVisitor(VarVisitorParams? parameters = null, VarSet? vars = null)
{
    private readonly VarVisitorParams p = parameters ?? new VarVisitorParams();

    public VarSet Vars { get; } = vars ?? new VarSet();

    public static VarSet Collect(object node, VarVisitorParams? parameters = null)
    {
        var vis = new VarVisitor(parameters);
        vis.Walk(node);
        return vis.Vars;
    }

    public void Add(string name) => this.Vars.Add(name);

    public void WalkBody(Body body)
    {
        foreach (var e in body.Exprs)
        {
            this.Walk(e);
        }
    }

    public void WalkTerms(IEnumerable<Term> terms)
    {
        foreach (var t in terms)
        {
            this.WalkTerm(t);
        }
    }

    public void WalkRef(Ref r) => this.WalkTerms(this.p.SkipRefHead ? r.Terms.Skip(1) : r.Terms);

    public void Walk(object x)
    {
        if (this.p.CustomVisit is not null && this.p.CustomVisit(this, x))
        {
            return;
        }

        if (this.Visit(x))
        {
            return;
        }

        switch (x)
        {
            case Module m:
                foreach (var r in m.Rules)
                {
                    this.Walk(r);
                }

                break;
            case Package pkg:
                this.WalkRef(pkg.Path);
                break;
            case Rule r:
                this.Walk(r.Head);
                this.WalkBody(r.Body);
                for (var e = r.Else; e is not null; e = e.Else)
                {
                    if (e.Head.Value is not null)
                    {
                        this.WalkTerm(e.Head.Value);
                    }

                    this.WalkBody(e.Body);
                }

                break;
            case Head h:
                this.WalkRef(h.Reference);
                this.WalkTerms(h.Args);
                if (h.Key is not null)
                {
                    this.WalkTerm(h.Key);
                }

                if (h.Value is not null)
                {
                    this.WalkTerm(h.Value);
                }

                break;
            case Body b:
                this.WalkBody(b);
                break;
            case Expr e:
                if (e.Terms is CallTerms c)
                {
                    this.WalkTerms(c.Terms);
                }
                else
                {
                    this.Walk(e.Terms);
                }

                foreach (var w in e.With)
                {
                    this.Walk(w);
                }

                break;
            case With w:
                this.Walk(w.Target.Value);
                this.Walk(w.Value.Value);
                break;
            case Term t:
                this.Walk(t.Value);
                if (t.Value is Var tv)
                {
                    this.Vars.AddLocation(tv.Name, t.Location);
                }

                break;
            case Ref r:
                foreach (var t in r.Terms)
                {
                    this.Walk(t.Value);
                }

                break;
            case ObjectValue o:
                foreach (var item in AstComparer.SortedItems(o))
                {
                    this.Walk(item.Key);
                    this.Walk(item.Value);
                }

                break;
            case ArrayValue a:
                foreach (var t in a.Elements)
                {
                    this.Walk(t);
                }

                break;
            case SetValue s:
                foreach (var t in s.Elements)
                {
                    this.Walk(t);
                }

                break;
            case ArrayComprehension ac:
                this.Walk(ac.Term.Value);
                this.WalkBody(ac.Body);
                break;
            case ObjectComprehension oc:
                this.Walk(oc.Key.Value);
                this.Walk(oc.Value.Value);
                this.WalkBody(oc.Body);
                break;
            case SetComprehension sc:
                this.Walk(sc.Term.Value);
                this.WalkBody(sc.Body);
                break;
            case Call call:
                foreach (var t in call.Terms)
                {
                    this.Walk(t.Value);
                }

                break;
            case Every ev:
                if (ev.Key is not null)
                {
                    this.Walk(ev.Key.Value);
                }

                this.Walk(ev.Value);
                this.Walk(ev.Domain);
                this.WalkBody(ev.Body);
                break;
            case SomeDecl sd:
                foreach (var t in sd.Symbols)
                {
                    this.Walk(t);
                }

                break;
            case TemplateString ts:
                foreach (var part in ts.Parts)
                {
                    this.Walk(part);
                }

                break;
            case Not n:
                this.WalkBody(n.Body);
                break;
            case LogicalAnd la:
                this.WalkBody(la.Lhs);
                this.WalkBody(la.Rhs);
                break;
            case LogicalOr lo:
                this.WalkBody(lo.Lhs);
                this.WalkBody(lo.Rhs);
                break;
        }
    }

    public void WalkTerm(Term t)
    {
        if (this.p.CustomVisit is null)
        {
            switch (t.Value)
            {
                case BooleanValue or NumberValue or StringValue or NullValue:
                    return;
                case Var v:
                    if (!(this.p.SkipWildcardVars && v.IsWildcard))
                    {
                        this.Vars.Add(v.Name);
                    }

                    if (t.Location is not null)
                    {
                        this.Vars.AddLocation(v.Name, t.Location);
                    }

                    return;
            }
        }

        this.Walk(t);
    }

    // visit.go VarVisitor.visit: true skips the node's children.
    private bool Visit(object v)
    {
        if (this.p.SkipObjectKeys && v is ObjectValue o)
        {
            foreach (var item in AstComparer.SortedItems(o))
            {
                this.WalkTerm(item.Value);
            }

            return true;
        }

        if (this.p.SkipRefHead && v is Ref r)
        {
            this.WalkTerms(r.Terms.Skip(1));
            return true;
        }

        if (this.p.SkipClosures)
        {
            switch (v)
            {
                case ArrayComprehension or ObjectComprehension or SetComprehension or TemplateString or Not or LogicalAnd or LogicalOr:
                    return true;
                case Expr { Terms: Every ev }:
                    this.WalkTerm(ev.Domain);
                    return true;
            }
        }

        if (this.p.SkipWithTarget && v is With with)
        {
            this.Walk(with.Value);
            return true;
        }

        if (this.p.SkipSets && v is SetValue)
        {
            return true;
        }

        if (this.p.SkipRefCallHead)
        {
            switch (v)
            {
                case Expr { Terms: CallTerms ct } e when ct.Terms[0].Value is Ref op:
                    this.WalkTerms(op.Terms.Skip(1));
                    this.WalkTerms(ct.Terms.Skip(1));
                    foreach (var w in e.With)
                    {
                        this.Walk(w);
                    }

                    return true;
                case Call call when call.Terms[0].Value is Ref cop:
                    this.WalkTerms(cop.Terms.Skip(1));
                    this.WalkTerms(call.Terms.Skip(1));
                    return true;
                case With w:
                    if (w.Target.Value is Ref tr)
                    {
                        this.WalkTerms(tr.Terms.Skip(1));
                    }

                    if (w.Value.Value is Ref vr)
                    {
                        this.WalkTerms(vr.Terms.Skip(1));
                    }
                    else
                    {
                        this.WalkTerm(w.Value);
                    }

                    return true;
            }
        }

        if (this.p.SkipTemplateStrings && v is TemplateString)
        {
            return true;
        }

        if (v is Var var)
        {
            if (!(this.p.SkipWildcardVars && var.IsWildcard))
            {
                this.Vars.Add(var.Name);
            }

            return true;
        }

        return false;
    }
}

/// <summary>unify.go: the vars an equality unifies, given the vars already safe.</summary>
internal sealed class Unifier
{
    private static readonly VarVisitorParams AllSafeParams = new() { SkipRefHead = true, SkipObjectKeys = true, SkipClosures = true };

    private readonly VarSet safe;
    private readonly VarSet unified = new();
    private readonly Dictionary<string, VarSet> unknown = new(StringComparer.Ordinal);

    private Unifier(VarSet safe)
    {
        this.safe = safe;
    }

    public static VarSet Unify(VarSet safe, Term a, Term b)
    {
        var u = new Unifier(safe);
        u.UnifyTerms(a, b);
        return u.unified;
    }

    public static bool IsRefSafe(Ref r, VarSet safe) => r.Terms[0].Value switch
    {
        Var head => safe.Contains(head.Name),
        Call call => IsCallSafe(call, safe),
        _ => VarVisitor.Collect(r.Terms[0], VarVisitorParams.Safety).DiffCount(safe) == 0,
    };

    public static bool IsCallSafe(Call call, VarSet safe) => VarVisitor.Collect(call, VarVisitorParams.Safety).DiffCount(safe) == 0;

    private bool IsSafe(string x) => this.safe.Contains(x) || this.unified.Contains(x);

    private void UnifyTerms(Term a, Term b)
    {
        switch (a.Value)
        {
            case Var av:
                switch (b.Value)
                {
                    case Var bv:
                        if (this.IsSafe(bv.Name))
                        {
                            this.MarkSafe(av.Name);
                        }
                        else if (this.IsSafe(av.Name))
                        {
                            this.MarkSafe(bv.Name);
                        }
                        else
                        {
                            this.MarkUnknown(av.Name, bv.Name);
                            this.MarkUnknown(bv.Name, av.Name);
                        }

                        break;
                    case ArrayValue or ObjectValue:
                        this.UnifyAll(av.Name, b.Value);
                        break;
                    case Ref br:
                        if (IsRefSafe(br, this.safe))
                        {
                            this.MarkSafe(av.Name);
                        }

                        break;
                    case Call bc:
                        if (IsCallSafe(bc, this.safe))
                        {
                            this.MarkSafe(av.Name);
                        }

                        break;
                    default:
                        this.MarkSafe(av.Name);
                        break;
                }

                break;
            case Ref ar:
                if (IsRefSafe(ar, this.safe))
                {
                    this.MarkSafeTarget(b.Value, true);
                }

                break;
            case Call ac:
                if (IsCallSafe(ac, this.safe))
                {
                    this.MarkSafeTarget(b.Value, true);
                }

                break;
            case ArrayComprehension:
                this.MarkSafeTarget(b.Value, b.Value is ArrayValue);
                break;
            case ObjectComprehension:
                this.MarkSafeTarget(b.Value, b.Value is ObjectValue);
                break;
            case SetComprehension:
                this.MarkSafeTarget(b.Value, false);
                break;
            case ArrayValue arr:
                switch (b.Value)
                {
                    case Var bv:
                        this.UnifyAll(bv.Name, arr);
                        break;
                    case ArrayComprehension or ObjectComprehension or SetComprehension:
                        this.MarkAllSafe(arr);
                        break;
                    case Ref br when IsRefSafe(br, this.safe):
                        this.MarkAllSafe(arr);
                        break;
                    case Call bc when IsCallSafe(bc, this.safe):
                        this.MarkAllSafe(arr);
                        break;
                    case ArrayValue barr when barr.Elements.Count == arr.Elements.Count:
                        for (var i = 0; i < arr.Elements.Count; i++)
                        {
                            this.UnifyTerms(arr.Elements[i], barr.Elements[i]);
                        }

                        break;
                }

                break;
            case ObjectValue obj:
                switch (b.Value)
                {
                    case Var bv:
                        this.UnifyAll(bv.Name, obj);
                        break;
                    case Ref br when IsRefSafe(br, this.safe):
                        this.MarkAllSafe(obj);
                        break;
                    case Call bc when IsCallSafe(bc, this.safe):
                        this.MarkAllSafe(obj);
                        break;
                    case ObjectValue bobj when bobj.Items.Count == obj.Items.Count:
                        foreach (var item in AstComparer.SortedItems(obj))
                        {
                            var other = bobj.Items.FirstOrDefault(i => AstComparer.Compare(i.Key.Value, item.Key.Value) == 0);
                            if (other is not null)
                            {
                                this.UnifyTerms(item.Value, other.Value);
                            }
                        }

                        break;
                }

                break;
            default:
                if (b.Value is Var dv)
                {
                    this.MarkSafe(dv.Name);
                }

                break;
        }
    }

    // A safe ref, call or comprehension makes a var on the other side safe, and a matching collection all safe.
    private void MarkSafeTarget(AstValue b, bool collection)
    {
        if (b is Var v)
        {
            this.MarkSafe(v.Name);
        }
        else if (collection && b is ArrayValue or ObjectValue)
        {
            this.MarkAllSafe(b);
        }
    }

    private void MarkAllSafe(AstValue x)
    {
        foreach (var v in VarVisitor.Collect(x, AllSafeParams))
        {
            this.MarkSafe(v);
        }
    }

    private void MarkSafe(string x)
    {
        this.unified.Add(x);
        if (this.unknown.Remove(x, out var deps))
        {
            foreach (var v in deps)
            {
                this.MarkSafe(v);
            }
        }

        foreach (var (v, vdeps) in this.unknown.ToList())
        {
            if (this.unknown.ContainsKey(v) && vdeps.Contains(x))
            {
                vdeps.Remove(x);
                if (vdeps.Count == 0)
                {
                    this.MarkSafe(v);
                }
            }
        }
    }

    private void MarkUnknown(string a, string b)
    {
        if (!this.unknown.TryGetValue(a, out var set))
        {
            this.unknown[a] = set = new VarSet();
        }

        set.Add(b);
    }

    private void UnifyAll(string a, AstValue b)
    {
        if (this.IsSafe(a))
        {
            this.MarkAllSafe(b);
            return;
        }

        var unsafeVars = VarVisitor.Collect(b, AllSafeParams).Diff(this.safe).Diff(this.unified);
        if (unsafeVars.Count == 0)
        {
            this.MarkSafe(a);
            return;
        }

        foreach (var v in unsafeVars)
        {
            this.MarkUnknown(a, v);
        }
    }
}
