// -----------------------------------------------------------------------
// <copyright file="AstVisitor.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/visit.go at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline;

using OpaNet.Rego.Ast;

/// <summary>
/// Port of OPA's <c>GenericVisitor</c>: walks an AST node depth-first in upstream order, calling the callback
/// before descending. Returning <see langword="true"/> from the callback skips the node's children. Head names
/// are reported as <see cref="Var"/> values, like upstream; head refs are not walked.
/// </summary>
internal sealed class AstVisitor(Func<object, bool> visit)
{
    /// <summary>Walks every var in <paramref name="node"/>.</summary>
    public static void WalkVars(object node, Action<Var> f) =>
        new AstVisitor(x =>
        {
            if (x is Var v)
            {
                f(v);
            }

            return false;
        }).Walk(node);

    /// <summary>Walks every ref in <paramref name="node"/>, outer refs first; returning true skips the ref's terms.</summary>
    public static void WalkRefs(object node, Func<Ref, bool> f) =>
        new AstVisitor(x => x is Ref r && f(r)).Walk(node);

    /// <summary>Returns the vars of <paramref name="node"/> as a set of names.</summary>
    public static HashSet<string> Vars(object node)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        WalkVars(node, v => set.Add(v.Name));
        return set;
    }

    /// <summary>Walks <paramref name="x"/>.</summary>
    public void Walk(object x)
    {
        if (visit(x))
        {
            return;
        }

        switch (x)
        {
            case Module m:
                this.Walk(m.Package);
                foreach (var i in m.Imports)
                {
                    this.Walk(i);
                }

                foreach (var r in m.Rules)
                {
                    this.Walk(r);
                }

                break;
            case Package p:
                this.Walk(p.Path);
                break;
            case Import i:
                this.Walk(i.Path);
                break;
            case Rule r:
                this.Walk(r.Head);
                this.Walk(r.Body);
                if (r.Else is not null)
                {
                    this.WalkElse(r.Else);
                }

                break;
            case Head h:
                if (h.Name is not null)
                {
                    visit(new Var(h.Name));
                }

                this.WalkAll(h.Args);
                if (h.Key is not null)
                {
                    this.Walk(h.Key);
                }

                if (h.Value is not null)
                {
                    this.Walk(h.Value);
                }

                break;
            case Body b:
                foreach (var e in b.Exprs)
                {
                    this.Walk(e);
                }

                break;
            case Expr e:
                if (e.Terms is CallTerms call)
                {
                    this.WalkAll(call.Terms);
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
                this.Walk(w.Target);
                this.Walk(w.Value);
                break;
            case Term t:
                this.Walk(t.Value);
                break;
            case Ref r:
                this.WalkAll(r.Terms);
                break;
            case ObjectValue o:
                foreach (var item in AstComparer.SortedItems(o))
                {
                    this.Walk(item.Key);
                    this.Walk(item.Value);
                }

                break;
            case ArrayValue a:
                this.WalkAll(a.Elements);
                break;
            case SetValue s:
                this.WalkAll(s.Elements);
                break;
            case ArrayComprehension ac:
                this.Walk(ac.Term);
                this.Walk(ac.Body);
                break;
            case ObjectComprehension oc:
                this.Walk(oc.Key);
                this.Walk(oc.Value);
                this.Walk(oc.Body);
                break;
            case SetComprehension sc:
                this.Walk(sc.Term);
                this.Walk(sc.Body);
                break;
            case Call c:
                this.WalkAll(c.Terms);
                break;
            case Every ev:
                if (ev.Key is not null)
                {
                    this.Walk(ev.Key);
                }

                this.Walk(ev.Value);
                this.Walk(ev.Domain);
                this.Walk(ev.Body);
                break;
            case SomeDecl sd:
                this.WalkAll(sd.Symbols);
                break;
            case TemplateString ts:
                foreach (var part in ts.Parts)
                {
                    this.Walk(part);
                }

                break;
            case Not n:
                this.Walk(n.Body);
                break;
            case LogicalAnd la:
                this.Walk(la.Lhs);
                this.Walk(la.Rhs);
                break;
            case LogicalOr lo:
                this.Walk(lo.Lhs);
                this.Walk(lo.Rhs);
                break;
        }
    }

    // visit.go walkElse: an else clause contributes only its value and body.
    private void WalkElse(Rule x)
    {
        if (visit(x))
        {
            return;
        }

        if (x.Head.Value is not null)
        {
            this.Walk(x.Head.Value);
        }

        this.Walk(x.Body);
        if (x.Else is not null)
        {
            this.WalkElse(x.Else);
        }
    }

    private void WalkAll(IReadOnlyList<Term> terms)
    {
        foreach (var t in terms)
        {
            this.Walk(t);
        }
    }
}
