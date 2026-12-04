// -----------------------------------------------------------------------
// <copyright file="AstRebuilder.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/transform.go (Transform traversal order) at commit 7c0ba9d (v1.23.0),
// Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline;

using OpaNet.Rego.Ast;

/// <summary>
/// Rebuilds an immutable AST bottom-up so a stage can replace nodes, standing in for upstream's in-place
/// mutation. Unchanged subtrees keep their identity where the AST allows it. Override <see cref="Body"/> to
/// rewrite every body (rule, comprehension, <c>every</c>, <c>not</c>, <c>and</c>/<c>or</c> operands).
/// </summary>
internal class AstRebuilder
{
    public Rule Rule(Rule r)
    {
        var h = r.Head;
        var head = AstCopy.Head(
            h,
            reference: new Ref([.. h.Reference.Terms.Select(this.Term)]),
            args: [.. h.Args.Select(this.Term)],
            key: h.Key is null ? null : this.Term(h.Key),
            value: h.Value is null ? null : this.Term(h.Value));
        return Stages.ResolveRefsStage.CopyRule(r, head, this.Body(r.Body), r.Else is null ? null : this.Rule(r.Else));
    }

    public virtual Body Body(Body body) => new([.. body.Exprs.Select(this.Expr)]);

    public virtual Expr Expr(Expr e)
    {
        AstNode terms = e.Terms switch
        {
            Term t => this.Term(t),
            CallTerms ct => new CallTerms([.. ct.Terms.Select(this.Term)]) { Location = ct.Location },
            SomeDecl sd => new SomeDecl { Symbols = [.. sd.Symbols.Select(this.Term)], Location = sd.Location },
            Every ev => new Every
            {
                Key = ev.Key is null ? null : this.Term(ev.Key),
                Value = this.Term(ev.Value),
                Domain = this.Term(ev.Domain),
                Body = this.Body(ev.Body),
                Location = ev.Location,
            },
            Not n => new Not { Body = this.Body(n.Body), ExplicitBody = n.ExplicitBody, Location = n.Location },
            LogicalAnd la => new LogicalAnd { Lhs = this.Body(la.Lhs), Rhs = this.Body(la.Rhs), ExplicitLhs = la.ExplicitLhs, ExplicitRhs = la.ExplicitRhs, Location = la.Location },
            LogicalOr lo => new LogicalOr { Lhs = this.Body(lo.Lhs), Rhs = this.Body(lo.Rhs), ExplicitLhs = lo.ExplicitLhs, ExplicitRhs = lo.ExplicitRhs, Location = lo.Location },
            _ => e.Terms,
        };
        return AstCopy.Expr(e, terms, [.. e.With.Select(w => new With { Target = this.Term(w.Target), Value = this.Term(w.Value), Location = w.Location })]);
    }

    public virtual Term Term(Term t)
    {
        AstValue value = t.Value switch
        {
            ArrayComprehension ac => new ArrayComprehension(this.Term(ac.Term), this.Body(ac.Body)),
            SetComprehension sc => new SetComprehension(this.Term(sc.Term), this.Body(sc.Body)),
            ObjectComprehension oc => new ObjectComprehension(this.Term(oc.Key), this.Term(oc.Value), this.Body(oc.Body)),
            Ref r => new Ref([.. r.Terms.Select(this.Term)]),
            ArrayValue a => new ArrayValue([.. a.Elements.Select(this.Term)]),
            SetValue s => new SetValue([.. s.Elements.Select(this.Term)]),
            ObjectValue o => new ObjectValue([.. o.Items.Select(i => new ObjectItem(this.Term(i.Key), this.Term(i.Value)))]),
            Call c => new Call([.. c.Terms.Select(this.Term)]),
            TemplateString ts => new TemplateString([.. ts.Parts.Select(p => p is Term pt ? (AstNode)this.Term(pt) : this.Expr((Expr)p))], ts.MultiLine),
            _ => t.Value,
        };
        return AstCopy.Value(t, value);
    }
}
