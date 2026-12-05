// -----------------------------------------------------------------------
// <copyright file="ComprehensionTermsStage.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (rewriteComprehensionTerms, requiresEval) and
// v1/ast/transform.go (Transform, TransformComprehensions traversal order) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline.Stages;

using OpaNet.Rego.Ast;

/// <summary>
/// <c>RewriteComprehensionTerms</c>: a comprehension term (or object key/value) that needs evaluation becomes a
/// generated var bound at the end of the comprehension body: <c>[x.y | ...]</c> to
/// <c>[__local0__ | ...; __local0__ = x.y]</c>. Comprehensions are rewritten top-down, outer first, as upstream.
/// </summary>
internal sealed class ComprehensionTermsStage(LocalVarGenerator gen)
{
    public static ICompilerStage Stage { get; } = new CompilerStage(StageNames.RewriteComprehensionTerms, context =>
    {
        var gen = context.LocalVarGen ??= LocalVarGenerator.ForModules(context.SortedModules);
        var xform = new ComprehensionTermsStage(gen);
        foreach (var name in context.SortedNames)
        {
            var module = context.Modules[name];
            if (!ContainsComprehensions(module))
            {
                continue;
            }

            context.SetModule(name, ResolveRefsStage.CopyModule(module, [.. module.Rules.Select(xform.Rule)]));
        }
    });

    /// <summary><c>RewriteRefsInHead</c>: head keys, values and args that need evaluation become generated vars bound in the body.</summary>
    public static ICompilerStage RefsInHead { get; } = new CompilerStage(StageNames.RewriteRefsInHead, context =>
    {
        var xform = new ComprehensionTermsStage(context.LocalVarGen ??= LocalVarGenerator.ForModules(context.SortedModules));
        foreach (var name in context.SortedNames)
        {
            var module = context.Modules[name];
            context.SetModule(name, ResolveRefsStage.CopyModule(module, [.. module.Rules.Select(xform.HeadRefs)]));
        }
    });

    private static bool ContainsComprehensions(object node)
    {
        var found = false;
        new AstVisitor(x => found = found || x is ArrayComprehension or SetComprehension or ObjectComprehension).Walk(node);
        return found;
    }

    // compile.go requiresEval.
    internal static bool RequiresEval(Term t)
    {
        var refs = false;
        AstVisitor.WalkRefs(t, _ => refs = true);
        return refs || ContainsComprehensions(t);
    }

    private Rule Rule(Rule r)
    {
        var h = r.Head;
        var head = AstCopy.Head(
            h,
            reference: new Ref([.. h.Reference.Terms.Select(this.Term)]),
            args: [.. h.Args.Select(this.Term)],
            key: h.Key is null ? null : this.Term(h.Key),
            value: h.Value is null ? null : this.Term(h.Value));
        var body = this.Body(r.Body);
        return ResolveRefsStage.CopyRule(r, head, body, r.Else is null ? null : this.Rule(r.Else));
    }

    internal Body Body(Body body) => new([.. body.Exprs.Select(this.Expr)]);

    private Expr Expr(Expr e)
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

    private Term Term(Term t)
    {
        AstValue value = t.Value switch
        {
            ArrayComprehension ac => this.Array(ac),
            SetComprehension sc => this.Set(sc),
            ObjectComprehension oc => this.Object(oc),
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

    private ArrayComprehension Array(ArrayComprehension ac)
    {
        var (term, body) = this.Lift(ac.Term, ac.Body);
        return new ArrayComprehension(this.Term(term), this.Body(body));
    }

    private SetComprehension Set(SetComprehension sc)
    {
        var (term, body) = this.Lift(sc.Term, sc.Body);
        return new SetComprehension(this.Term(term), this.Body(body));
    }

    private ObjectComprehension Object(ObjectComprehension oc)
    {
        var (key, body) = this.Lift(oc.Key, oc.Body);
        (var value, body) = this.Lift(oc.Value, body);
        return new ObjectComprehension(this.Term(key), this.Term(value), this.Body(body));
    }

    // compile.go rewriteRefsInHead, over one rule and (as WalkRules continues) its else chain.
    private Rule HeadRefs(Rule r)
    {
        var body = r.Body;
        Term? key = null, value = null;
        if (r.Head.Key is not null)
        {
            (key, body) = this.Lift(r.Head.Key, body);
        }

        if (r.Head.Value is not null)
        {
            (value, body) = this.Lift(r.Head.Value, body);
        }

        var args = new List<Term>(r.Head.Args.Count);
        foreach (var arg in r.Head.Args)
        {
            (var a, body) = this.Lift(arg, body);
            args.Add(a);
        }

        var @else = r.Else is null ? null : this.HeadRefs(r.Else);
        if (ReferenceEquals(body, r.Body) && ReferenceEquals(@else, r.Else))
        {
            return r;
        }

        return ResolveRefsStage.CopyRule(r, AstCopy.Head(r.Head, args: args, key: key, value: value), body, @else);
    }

    // equalityFactory.Generate plus appendToBody, when the term requires evaluation.
    private (Term Term, Body Body) Lift(Term term, Body body)
    {
        if (!RequiresEval(term))
        {
            return (term, body);
        }

        var local = AstCopy.VarTerm(gen.Generate(), term.Location);
        var eq = new Expr
        {
            Terms = new CallTerms([AstCopy.OperatorTerm("eq", null), local, term]),
            Generated = true,
            Location = term.Location,
        };
        var exprs = body.Exprs.Count == 1 && ResolveRefsStage.IsEmptyBody(body) ? [eq] : body.Exprs.Append(eq);
        return (local, AstCopy.Body(exprs));
    }
}
